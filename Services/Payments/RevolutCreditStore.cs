using System.Data;
using Microsoft.Data.SqlClient;
using NinjaTrader_Xen.Options;

namespace NinjaTrader_Xen.Services.Payments;

public enum RevolutPurchaseResult { Credited, AlreadyCredited, Ineligible }
public interface IRevolutCreditStore
{
    Task<bool> IsEligibleAsync(int subscriberId, CancellationToken ct);
    Task<RevolutPurchaseResult> AddOnceAsync(RevolutOrder verifiedOrder, bool sandbox, CancellationToken ct);
}

public sealed class RevolutCreditStore(IConfiguration configuration) : IRevolutCreditStore
{
    internal const string EligibleSql = """
        SELECT COUNT(1) FROM dbo.Subscribers
        WHERE SubscriberId = @SubscriberId AND PlatformId = @PlatformId
          AND EmailVerified = 1 AND Status = 1;
        """;
    private SqlConnection Connect() => new(configuration.GetConnectionString("CodePilot")
        ?? throw new InvalidOperationException("ConnectionStrings:CodePilot is not configured."));
    private static void Subscriber(SqlCommand command, int id)
    {
        command.Parameters.Add("@SubscriberId", SqlDbType.Int).Value = id;
        command.Parameters.Add("@PlatformId", SqlDbType.Int).Value = PlatformIds.NinjaTrader;
    }
    public async Task<bool> IsEligibleAsync(int subscriberId, CancellationToken ct)
    {
        await using var connection = Connect();
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand(EligibleSql, connection);
        Subscriber(command, subscriberId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
    }
    public async Task<RevolutPurchaseResult> AddOnceAsync(RevolutOrder verifiedOrder, bool sandbox, CancellationToken ct)
    {
        var credit = RevolutPaymentRules.ValidateOrder(verifiedOrder, sandbox);
        if (verifiedOrder.State != "completed" || credit is null)
            throw new InvalidOperationException("Only verified completed NinjaTrader payments can add credit.");
        await using var connection = Connect();
        await connection.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            await using (var eligible = new SqlCommand(EligibleSql, connection, transaction))
            {
                Subscriber(eligible, credit.SubscriberId);
                if (Convert.ToInt32(await eligible.ExecuteScalarAsync(ct)) != 1)
                {
                    await transaction.RollbackAsync(ct);
                    return RevolutPurchaseResult.Ineligible;
                }
            }
            // Same table/net-credit accounting as Stripe. Key-range locks serialize
            // webhook and authenticated-return delivery, including a missing OrderId.
            await using (var duplicate = new SqlCommand("""
                SELECT SubscriberId, AmountPaid FROM dbo.CreditPurchases WITH (UPDLOCK, HOLDLOCK)
                WHERE OrderId = @OrderId;
                """, connection, transaction))
            {
                duplicate.Parameters.Add("@OrderId", SqlDbType.NVarChar, 255).Value = RevolutPaymentRules.PurchaseId(verifiedOrder.Id, sandbox);
                await using var reader = await duplicate.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    if (reader.GetInt32(0) != credit.SubscriberId || reader.GetDecimal(1) != credit.CreditGbp)
                        throw new InvalidOperationException("Conflicting purchase reference.");
                    if (await reader.ReadAsync(ct)) throw new InvalidOperationException("Multiple purchases use this reference.");
                    await reader.DisposeAsync();
                    await transaction.RollbackAsync(ct);
                    return RevolutPurchaseResult.AlreadyCredited;
                }
            }
            await using (var insert = new SqlCommand("""
                INSERT INTO dbo.CreditPurchases
                    (SubscriberId, OrderId, AmountPaid, CreditRemainingGbp, CreatedUtc, CreditType)
                VALUES (@SubscriberId, @OrderId, @AmountPaid, @AmountPaid, SYSUTCDATETIME(), 'Purchased');
                """, connection, transaction))
            {
                insert.Parameters.Add("@SubscriberId", SqlDbType.Int).Value = credit.SubscriberId;
                insert.Parameters.Add("@OrderId", SqlDbType.NVarChar, 255).Value = RevolutPaymentRules.PurchaseId(verifiedOrder.Id, sandbox);
                var amount = insert.Parameters.Add("@AmountPaid", SqlDbType.Decimal);
                amount.Precision = 10; amount.Scale = 2; amount.Value = credit.CreditGbp;
                await insert.ExecuteNonQueryAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return RevolutPurchaseResult.Credited;
        }
        catch { await transaction.RollbackAsync(CancellationToken.None); throw; }
    }
}
