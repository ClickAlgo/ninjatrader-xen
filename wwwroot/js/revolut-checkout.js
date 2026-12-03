(() => {
    const permitted = [1, 5, 10, 15, 25];
    const values = new URLSearchParams(location.search).getAll("amount");
    const amount = values.length === 1 ? permitted.find(value => String(value) === values[0]) : undefined;
    const valid = amount !== undefined;
    const signIn = () => location.replace("/login.html");
    if (!sessionStorage.getItem("nx_access_token")) { signIn(); return; }
    const get = id => document.getElementById(id);
    const country = get("billingCountry");
    const billing = get("billingPanel");
    const payment = get("paymentPanel");
    const error = get("paymentError");
    const widgetContainer = get("revolutWidget");
    const money = value => new Intl.NumberFormat("en-GB", { style: "currency", currency: "GBP" }).format(value);
    const codes = "AF AL DZ AS AD AO AI AQ AG AR AM AW AU AT AZ BS BH BD BB BY BE BZ BJ BM BT BO BQ BA BW BV BR IO BN BG BF BI CV KH CM CA KY CF TD CL CN CX CC CO KM CG CD CK CR CI HR CU CW CY CZ DK DJ DM DO EC EG SV GQ ER EE SZ ET FK FO FJ FI FR GF PF TF GA GM GE DE GH GI GR GL GD GP GU GT GG GN GW GY HT HM VA HN HK HU IS IN ID IR IQ IE IM IL IT JM JP JE JO KZ KE KI KP KR KW KG LA LV LB LS LR LY LI LT LU MO MG MW MY MV ML MT MH MQ MR MU YT MX FM MD MC MN ME MS MA MZ MM NA NR NP NL NC NZ NI NE NG NU NF MK MP NO OM PK PW PS PA PG PY PE PH PN PL PT PR QA RE RO RU RW BL SH KN LC MF PM VC WS SM ST SA SN RS SC SL SG SX SK SI SB SO ZA GS SS ES LK SD SR SJ SE CH SY TW TJ TZ TH TL TG TK TO TT TN TR TM TC TV UG UA AE GB US UM UY UZ VU VE VN VG VI WF EH YE ZM ZW AX".split(" ");
    const regions = new Intl.DisplayNames(["en"], { type: "region" });
    codes.map(code => ({ code, name: regions.of(code) })).sort((a, b) => a.name.localeCompare(b.name, "en"))
        .forEach(({ code, name }) => country.add(new Option(name, code)));
    let generation = 0;
    let widget = null;
    let sdkPromise = null;
    let sdkMode = null;

    function showError(text) { error.textContent = text; error.hidden = false; }
    function status(text) { get("availability").textContent = text; get("availability").hidden = !text; }
    function destroyWidget() {
        if (widget) { widget.destroy(); widget = null; }
        widgetContainer.replaceChildren();
    }
    function reset() {
        destroyWidget();
        payment.hidden = true;
        billing.hidden = false;
        country.disabled = !valid;
        error.hidden = true;
        get("retryQuote").hidden = true;
        get("quoteStatus").hidden = true;
        get("connectionNotice").hidden = true;
        get("sandboxNotice").hidden = true;
        get("vatLabel").textContent = "VAT";
        get("vatAmount").textContent = "—";
        get("totalAmount").textContent = "—";
        status("");
    }
    async function api(url, body) {
        const token = sessionStorage.getItem("nx_access_token");
        if (!token) { signIn(); throw new Error("Please sign in again to continue."); }
        const response = await fetch(url, { method: "POST", cache: "no-store",
            headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" }, body: JSON.stringify(body) });
        if (response.status === 401) {
            sessionStorage.removeItem("nx_access_token"); signIn(); throw new Error("Please sign in again to continue.");
        }
        const data = await response.json().catch(() => ({}));
        if (!response.ok) {
            if (response.status === 403) throw new Error("This NinjaTrader Xen account is not eligible to purchase credit.");
            // Only our server's public message is permitted, never provider details or problem bodies.
            throw new Error(typeof data.message === "string" && data.message !== "SERVER_ERROR" ? data.message
                : "Xen could not prepare your payment. Retry this checkout or use Stripe.");
        }
        return data;
    }
    function loadSdk(sandbox) {
        if (sdkPromise) return sdkMode === sandbox ? sdkPromise : Promise.reject(new Error("Payment settings changed. Reload this page."));
        sdkMode = sandbox;
        sdkPromise = new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.src = sandbox ? "https://sandbox-merchant.revolut.com/embed.js" : "https://merchant.revolut.com/embed.js";
            script.async = true;
            const timer = setTimeout(failed, 20000);
            function failed() {
                clearTimeout(timer); script.remove(); sdkPromise = null;
                reject(new Error("Unable to load Revolut checkout. Return to top up to retry, or use Stripe."));
            }
            script.onerror = failed;
            script.onload = () => {
                clearTimeout(timer);
                if (typeof window.RevolutCheckout?.embeddedCheckout !== "function") { failed(); return; }
                resolve(window.RevolutCheckout);
            };
            document.head.appendChild(script);
        });
        return sdkPromise;
    }
    if (!valid) { get("amountError").hidden = false; country.disabled = true; return; }
    get("creditAmount").textContent = money(amount);
    get("backLink").href = `/topup.html?amount=${amount}`;

    async function selectCountry() {
        const version = ++generation;
        const current = () => generation === version;
        reset();
        if (!codes.includes(country.value)) return;
        country.setAttribute("aria-busy", "true");
        get("quoteStatus").textContent = "Calculating VAT and total…";
        get("quoteStatus").hidden = false;
        try {
            const data = await api("/api/revolut/quote", { amountGbp: amount, country: country.value });
            if (!current()) return;
            const quote = data.quote;
            get("vatLabel").textContent = quote.vatRate ? `VAT (${quote.vatRate}%)` : "VAT";
            get("vatAmount").textContent = money(quote.vatGbp);
            get("totalAmount").textContent = money(quote.totalGbp);
            if (!data.available || !data.publicKey || !data.quoteId) {
                get("connectionNotice").textContent = data.message || "Revolut is unavailable. Please use Stripe.";
                get("connectionNotice").hidden = false;
                return;
            }
            get("selectedCountry").textContent = "Use the same billing country in the payment address below.";
            billing.hidden = true; payment.hidden = false;
            get("selectedCountry").focus();
            get("sandboxNotice").hidden = !data.sandbox;
            status("Loading payment options…");
            const sdk = await loadSdk(data.sandbox);
            if (!current()) return;
            const target = document.createElement("div");
            widgetContainer.replaceChildren(target);
            let order = null;
            let creating = null;
            const instance = await sdk.embeddedCheckout({
                publicToken: data.publicKey, mode: data.sandbox ? "sandbox" : "prod", locale: "en", target,
                // Let Revolut collect its required address: incomplete country-only prefill suppresses its form.
                createOrder: async () => {
                    if (!current()) throw new Error("Billing country has changed. Use the current checkout.");
                    country.disabled = true; error.hidden = true;
                    try {
                        if (!order) {
                            creating ||= api("/api/revolut/checkout", { amountGbp: amount, country: quote.country,
                                expectedTotalGbp: quote.totalGbp, quoteId: data.quoteId });
                            order = await creating;
                        }
                        if (!current() || !order.token || !/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(order.reference))
                            throw new Error("Unable to use this checkout. Check your account before retrying.");
                        status("");
                        return { publicId: order.token };
                    } catch (failure) {
                        creating = null; // Retry retains the server quote/reference and recovers uncertain orders.
                        if (current()) { country.disabled = false; showError(failure.message); }
                        throw failure;
                    }
                },
                onSuccess: () => { if (current() && order) location.assign(`/revolut-complete.html?topup=${encodeURIComponent(order.reference)}`); },
                onError: () => {
                    if (!current()) return;
                    country.disabled = false;
                    if (error.hidden) showError("Payment could not be completed. Follow Revolut’s instructions to retry. Check your account before starting a different checkout.");
                    status("Payment not completed");
                },
                onCancel: () => {
                    if (!current()) return;
                    country.disabled = false;
                    status("Payment cancelled. You can retry this checkout. Check your account before starting a different payment.");
                }
            });
            if (!current()) { instance.destroy(); return; }
            widget = instance;
            status("");
        } catch (failure) {
            if (!current()) return;
            destroyWidget(); country.disabled = false;
            showError(failure instanceof Error ? failure.message : "Unable to prepare checkout. Please try again or use Stripe.");
            get("retryQuote").hidden = billing.hidden;
            status("");
        } finally { if (current()) { country.setAttribute("aria-busy", "false"); get("quoteStatus").hidden = true; } }
    }
    country.addEventListener("change", selectCountry);
    get("retryQuote").addEventListener("click", selectCountry);
    window.addEventListener("pagehide", () => { ++generation; reset(); });
    window.addEventListener("pageshow", event => { if (event.persisted) selectCountry(); });
})();
