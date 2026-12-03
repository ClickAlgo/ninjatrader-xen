const token = sessionStorage.getItem("nx_access_token");
if (!token)
    location.replace("/login.html");

const amountButtons = [...document.querySelectorAll(".amount-button")];
const checkoutButton = document.getElementById("checkoutButton");
const revolutButton = document.getElementById("revolutButton");
const summary = document.getElementById("topupSummary");
const message = document.getElementById("topupMessage");
// Match StripeEndpoints.AllowedTopUps. Invalid query values retain the £5 default.
const allowedAmounts = [1, 5, 10, 15, 25];
const values = new URLSearchParams(location.search).getAll("amount");
let selectedAmount = values.length === 1 ? allowedAmounts.find(value => String(value) === values[0]) ?? 5 : 5;
function updateAmount() {
    amountButtons.forEach(button => {
        const selected = Number(button.dataset.amount) === selectedAmount;
        button.classList.toggle("selected", selected);
        button.setAttribute("aria-pressed", String(selected));
    });
    summary.textContent = `£${selectedAmount} will be added to your AI credit.`;
}
updateAmount();
revolutButton.addEventListener("click", () => {
    if (!token || checkoutButton.disabled) return;
    location.assign(`/revolut-checkout.html?amount=${selectedAmount}`);
});

if (new URLSearchParams(location.search).has("cancelled"))
    message.textContent = "Checkout was cancelled. No payment was taken.";

for (const button of amountButtons) {
    button.addEventListener("click", () => {
        selectedAmount = Number(button.dataset.amount);
        updateAmount();
        message.textContent = "";
    });
}

checkoutButton.addEventListener("click", async () => {
    if (!token || checkoutButton.disabled)
        return;

    checkoutButton.disabled = true;
    revolutButton.disabled = true;
    checkoutButton.textContent = "Opening Stripe…";
    message.textContent = "";

    try {
        const response = await fetch("/api/payments/create-checkout", {
            method: "POST",
            headers: {
                "Authorization": `Bearer ${token}`,
                "Content-Type": "application/json"
            },
            body: JSON.stringify({ amountGbp: selectedAmount })
        });

        if (response.status === 401) {
            sessionStorage.removeItem("nx_access_token");
            location.replace("/login.html");
            return;
        }

        const result = await response.json();
        if (!response.ok || !result.url)
            throw new Error(result.message || result.detail ||
                "Unable to start checkout.");

        location.assign(result.url);
    } catch (error) {
        message.textContent = error.message;
        message.classList.add("error");
        checkoutButton.disabled = false;
        revolutButton.disabled = false;
        checkoutButton.textContent = "Pay with Stripe";
    }
});
