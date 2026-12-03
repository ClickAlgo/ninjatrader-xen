# NinjaTrader Xen Revolut payments

Implemented only in `D:\OneDrive\Working Folder\NinjaTrader Xen`. The TradingView and MetaTrader implementations were read-only references. No payments, production data changes, webhook registration, deployment or commits were performed. New Revolut configuration defaults to disabled Sandbox with empty credentials.

## Owner settings for manual Sandbox testing

Add the **NinjaTrader application's** test keys directly to its `appsettings.json`. Existing configuration values and credentials were preserved. `appsettings.json` is ignored by Git and must be included deliberately in deployment configuration.

| Field | Value |
| --- | --- |
| `Payments:Description` | Already set to `ClickAlgo Xen AI Credit`; customer-facing description for Stripe and Revolut. Missing or blank values block new orders with a configuration error. Stripe's internal product metadata remains `NinjaTrader Xen AI Credit`. |
| `Revolut:Enabled` | Default `false`; change to `true` after the remaining Sandbox settings are complete. |
| `Revolut:Environment` | Default `Sandbox`. Later supports `Production` with the matching environment's keys and webhook signing secret. |
| `Revolut:ReturnBaseUrl` | Empty placeholder. Set this product's public HTTPS address, normally `https://ninja.clickalgo.com`, or its own public development tunnel. No localhost, IP literal, URL credentials, query or fragment. |
| `Revolut:PublicKey` | Empty placeholder. The Sandbox Merchant **checkout public key**, not an uploaded API request-signing public key. |
| `Revolut:SecretKey` | Empty placeholder. The matching Sandbox Merchant Bearer secret key with order read/write permissions. Disable API request signing in Revolut. |
| `Revolut:WebhookSecret` | Empty placeholder. The signing secret for this product's webhook in the selected environment; this is separate from API request signing. |
| `Revolut:VatRates` | All 27 EU standard rates are populated. Non-EU countries have zero VAT under the requested business rule. |
| `Revolut:VatRatesLastReviewed` | `2026-12-02`; update when reviewing the rates. |

Do not paste keys into chat. Widget appearance, payment ordering and address requirements are configured in Revolut Business. Xen has no custom card/address fields and does not send an incomplete `billingAddress` prefill. The quoted billing country is recorded in order metadata and used for VAT; customers must choose the same country in Revolut's own billing details. This integration does not claim that the SDK enforces that match.

## Product isolation and accounting

The owning NinjaTrader source confirms platform ID **2**, `nx_access_token`, verified/active subscriber requirements (`EmailVerified=1`, `Status=1`), permitted net top-ups **£1, £5, £10, £15 and £25**, and a £5 default.

Orders identify themselves with `ninjatrader-xen-sandbox` or `ninjatrader-xen`, platform ID 2, the selected environment and subscriber, net credit, billing country, VAT amount/rate and a server-generated reference. Purchase IDs are `nx_revolut_test_<provider-order-id>` or `nx_revolut_<provider-order-id>`. No other Xen product's identity, credentials or domain is used.

Only independently retrieved, completed GBP orders with exactly matching gross amount and internally consistent product/platform/environment/subscriber/net-credit/VAT metadata can add credit. An authorised/pending/processing/failed/cancelled state never grants credit. A browser success callback only navigates to verification; it cannot grant credit.

Credit allocation uses the existing `dbo.CreditPurchases` table without schema changes. The serializable transaction rechecks subscriber ownership, platform 2, verification and active status. `UPDLOCK,HOLDLOCK` protects duplicate OrderIds; existing references must match subscriber and net amount. Only net usage credit is inserted. Verified developer Sandbox payments may add net credit to the existing account table, as agreed.

Stripe's existing authenticated creation request, automatic tax, cancellation, signed completed/asynchronous-success webhooks and atomic credit allocation remain in place. NinjaTrader's original Stripe implementation has no separate authenticated confirmation endpoint; this change does not add one or change that flow.

## Quotes and retries

Quotes are server-owned, opaque and valid for 20 minutes. They bind subscriber, environment, amount, billing country and the exact server VAT calculation. Missing, stale, altered or unknown quotes fail closed. Rates are read from configuration, with VAT rounded to two decimal places using midpoint rounding away from zero. Historical provider orders retain their recorded VAT rate after configuration changes.

A per-quote semaphore coalesces concurrent create requests. The server reserves a unique reference before calling Revolut and reuses the order on retry. After an uncertain/lost response, it looks up and independently retrieves the original order by reference; it never blindly creates a replacement order. Missing or ambiguous recovery fails closed. Starting a new quote after an uncertain payment requires checking the account first, as explained in the UI.

Quote sessions are in memory. An app restart loses pending quote sessions. Multiple instances require sticky sessions for quote/checkout requests, or a separately designed shared session store before removing that requirement. Webhook and return-page verification retrieve provider orders independently and do not require the quote cache.

`Enabled=false` blocks new Revolut orders. Existing payments remain verifiable while valid server credentials for their environment are available. One configured environment is verified at a time; switching to Production requires retaining access to the matching Sandbox configuration for any earlier Sandbox verification.

## Public return and webhook

NinjaTrader's own configured origin is `https://ninja.clickalgo.com`.

- Return page: `https://ninja.clickalgo.com/revolut-complete.html?topup=<server-reference>`.
- Webhook: **POST `https://ninja.clickalgo.com/api/revolut/webhook`**.
- Required webhook event: **`ORDER_COMPLETED`**. `ORDER_AUTHORISED`, `ORDER_FAILED` and other unsupported events are ignored after signature verification.

The owner must register the webhook; it has not been registered here. The handler verifies the exact raw body using HMAC-SHA256, rotation-compatible signatures and a five-minute timestamp tolerance, then retrieves the order through Revolut's authenticated API. Other products and environments are ignored. Provider-verification or database failures receive retryable responses rather than a false acknowledgement of credit.

A public HTTPS return URL is mandatory. The checkout can be tested locally while `ReturnBaseUrl` points to this product's public address, but session storage is origin-specific and a fresh sign-in may be necessary on return.

NinjaTrader's existing login always returns to `/workspace.html`; it does not support `returnUrl`. This integration preserves that behavior. If the confirmation page requires sign-in, its link opens the existing login page. After signing in, use the browser's **Back** button to return to the same payment-reference URL and check again. This exact flow is covered by the browser mock test. Webhook fulfilment remains independent of the browser return.

## Frontend behavior

Top up offers equally prominent green Stripe/Revolut buttons, retains valid selected amounts on return, and keeps £5 for invalid query values. Existing workspace, credit terms and refund-policy navigation are preserved. The obsolete ClickAlgo payment-help block is replaced with alternative-checkout guidance.

The Revolut widget occupies the left payment column beside the summary. Country selection, exact VAT/gross totals, availability/loading/error states, disabled configuration, SDK-load failures, cancellation, retries and stale callbacks are handled. Payment panel background is `#181818` with `#3B8F89` borders. Desktop and narrow layouts, focus and keyboard navigation were checked with an SDK mock.

As requested in the finished TradingView UX, there is no `Processing payment…` sentence. **Change billing country is a normal link back to `/topup.html?amount=<selected-amount>`**, identical to the existing Change amount or payment method link. It does not introduce authentication checks. Payment requests continue to use NinjaTrader's existing session authentication.

All new asset URLs use product-specific `nx-1.0.0` version strings to avoid stale cross-product cached copies. Publish NinjaTrader files only. If a browser still executes an earlier asset, use Disable cache in browser developer tools and a hard refresh before re-testing.

## Exact affected files

Backend/configuration:

- `Program.cs`
- `Endpoints/StripeEndpoints.cs`
- `Endpoints/RevolutEndpoints.cs`
- `Services/Payments/PaymentDescription.cs`
- `Services/Payments/RevolutMerchantClient.cs`
- `Services/Payments/RevolutPaymentRules.cs`
- `Services/Payments/RevolutCheckoutSessions.cs`
- `Services/Payments/RevolutCreditStore.cs`
- `appsettings.json` (ignored by Git)

Frontend:

- `wwwroot/topup.html`
- `wwwroot/js/topup.js`
- `wwwroot/revolut-checkout.html`
- `wwwroot/css/revolut-checkout.css`
- `wwwroot/js/revolut-checkout.js`
- `wwwroot/revolut-complete.html`
- `wwwroot/js/revolut-complete.js`

Tests/documentation:

- `NinjaTrader Xen.Tests/RevolutPaymentTests.cs`
- `NinjaTrader Xen.Tests/PaymentIsolationTests.cs`
- `NinjaTrader Xen.Tests/revolut-checkout.test.cjs`
- `NinjaTrader Xen.Tests/payment-ux.browser.test.cjs`
- `REVOLUT_PAYMENTS.md`

## Exact publication list

Publish the seven frontend files above, preserving their paths. Publish the rebuilt **`bin/Release/net8.0/NinjaTrader Xen.dll`** into the application root, and merge the new `Payments` and `Revolut` sections into the destination's existing `appsettings.json`. Keep its existing credentials/settings; do not overwrite them with local development values. Restart the application after publishing the assembly/configuration. Matching `NinjaTrader Xen.pdb` symbols are optional; no new dependency packages or assemblies were introduced. Use the normal publish workflow to keep existing runtime/dependency files consistent.

Do not publish C# source, tests, this document, or browser profiles/screenshots in `obj/revolut-checks`.

## Sources and checks

Reviewed on 2 December 2026:

- [Revolut embedded checkout](https://developer.revolut.com/docs/sdks/merchant-web-sdk/payment-methods/embedded-checkout): Merchant public checkout key, explicit Sandbox/Production SDK mode and order token returned as `publicId` by `createOrder`.
- [Merchant API](https://developer.revolut.com/docs/api/merchant/2026-10-06): version `2026-10-06`, Bearer authentication, automatic capture, reference lookup and independent retrieval.
- [Webhook signature verification](https://developer.revolut.com/docs/guides/merchant/monitor-and-observe/webhooks/verify-the-payload-signature): HMAC-SHA256 and five-minute tolerance.
- [Official EU standard VAT table](https://europa.eu/youreurope/business/finance-and-tax/vat/vat-rules-rates/index_en.htm): all 27 configured rates match the published standard-country rates available at review time. Regional/special rates are outside the explicitly requested country-standard business rule.

Passed locally: **63 focused C# tests**, **12 JavaScript tests**, mocked browser tests at 1280/375/320px, JavaScript syntax checks and diff checks. The browser test exercises real NinjaTrader login JavaScript with a mocked login response, verifies the shared `nx_access_token` convention and verifies that the payment reference survives sign-in and browser Back. Release build completed with zero warnings and errors.

Provider requests and credit storage in the focused C# tests are mocked. Concurrency checks prove application behavior against a mock store, not real SQL concurrency; SQL isolation/eligibility/duplicate consistency are additionally checked as source contracts. The browser uses a local static server, mocked Stripe responses and an intercepted mock Revolut SDK. Layout screenshots show that mock, not real provider card fields.

No real Merchant credentials, SDK payment, provider webhook delivery, production database write or real SQL concurrency check has been exercised. After the owner adds the Sandbox keys and return URL and enables Sandbox checkout, connection/widget testing can proceed separately. No production deployment or payment was made during this implementation.
