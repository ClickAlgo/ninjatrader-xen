(() => {
    const reference = new URLSearchParams(location.search).get("topup");
    const valid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(reference || "");
    const get = id => document.getElementById(id);
    const button = get("refreshStatus");
    let timer;
    let attempts = 0;
    let stopped = false;
    function message(heading, text) { get("statusHeading").textContent = heading; get("statusMessage").textContent = text; }
    function signIn() {
        message("Sign in to check payment", "Sign in with the NinjaTrader Xen account used for payment, then use your browser’s Back button to return here and check this reference.");
        get("signInLink").href = "/login.html";
        get("signInLink").hidden = false;
    }
    async function refresh() {
        if (button.disabled || stopped) return;
        clearTimeout(timer); button.disabled = true;
        try {
            if (!valid) { button.hidden = true; message("Payment reference missing", "Return to your account or contact support with your payment reference."); return; }
            const token = sessionStorage.getItem("nx_access_token");
            if (!token) { signIn(); return; }
            get("signInLink").hidden = true;
            const response = await fetch(`/api/revolut/topups/${reference}/confirm`, {
                method: "POST", cache: "no-store", headers: { Authorization: `Bearer ${token}` }
            });
            if (stopped) return;
            if (response.status === 401) { sessionStorage.removeItem("nx_access_token"); signIn(); return; }
            if (!response.ok) throw new Error(response.status === 403 || response.status === 404
                ? "This payment could not be verified for this NinjaTrader account. Sign in with the account used for payment, or contact support."
                : "Unable to verify your payment yet. Please check again shortly.");
            const data = await response.json();
            if (data.state === "completed" && data.confirmed === true && [1, 5, 10, 15, 25].includes(data.amountGbp)) {
                message(data.sandbox ? "Sandbox payment confirmed" : "Payment confirmed",
                    `Your ${data.sandbox ? "sandbox " : ""}payment is verified. £${data.amountGbp.toFixed(2)} credit has been added to your NinjaTrader Xen account.`);
                button.hidden = true;
            } else if (["failed", "cancelled"].includes(data.state)) {
                message("Payment not completed", "Revolut reports that this payment failed or was cancelled. No credit has been added for this payment.");
            } else {
                message("Awaiting payment confirmation", "A completed payment has not yet been verified. You can check again here shortly.");
                if (++attempts < 12) timer = setTimeout(refresh, 5000);
            }
        } catch { message("Payment status unavailable", "Unable to verify your payment yet. Please check again shortly or contact support."); }
        finally { button.disabled = false; }
    }
    button.addEventListener("click", refresh);
    window.addEventListener("pagehide", () => { stopped = true; clearTimeout(timer); });
    window.addEventListener("pageshow", event => { if (event.persisted) { stopped = false; refresh(); } });
    refresh();
})();
