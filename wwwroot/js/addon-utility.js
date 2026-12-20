// Standalone packaging utility: deliberately independent of chat/project state.
(() => {
    const get = id => document.getElementById(id);
    const modal = get("addonUtilityModal");
    const opener = get("addonUtilityButton");
    const form = get("addonUtilityForm");
    const code = get("addonUtilityCode");
    const file = get("addonUtilityFile");
    const versionField = get("addonUtilityVersion");
    const releaseNotes = get("addonUtilityReleaseNotes");
    const detected = get("addonUtilityDetected");
    const status = get("addonUtilityStatus");
    const create = get("createAddonUtilityButton");
    const download = get("downloadAddonUtilityButton");
    const ready = get("addonUtilityReady");
    const guide = get("addonUtilityGuide");
    let controller = null;
    let downloadUrl = null;
    let revision = 0;
    let previousFocus = null;

    function identify(source) {
        if (!source.trim()) throw new Error("Upload or paste your complete NinjaScript source.");
        if (source.length > 500_000) throw new Error("The source exceeds 500,000 characters. Please use a smaller, self-contained script.");
        const unsupported = unsupportedNinjaScriptType(source);
        if (unsupported) {
            const error = new Error(`${unsupported} scripts are not supported by this utility.\n${unsupportedNinjaScriptGuidance(unsupported)}`);
            error.unsupportedType = unsupported;
            throw error;
        }
        // Ignore comments and string literals when detecting public script classes.
        const syntax = source.replace(/\/\/[^\r\n]*|\/\*[\s\S]*?\*\/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'/g, " ");
        const classes = [...syntax.matchAll(/\bpublic\s+(?:(?:sealed|partial|abstract)\s+)*class\s+([A-Za-z_][A-Za-z0-9_]*)\s*:\s*(?:[A-Za-z_][A-Za-z0-9_.]*\.)?(Strategy|Indicator)\b/g)];
        if (classes.length !== 1) throw new Error("Create Add-On supports one public NinjaTrader 8 indicator or strategy class in a single source file. Share Services and other NinjaScript types cannot be packaged here.");
        const [, name, type] = classes[0];
        const folder = type === "Strategy" ? "Strategies" : "Indicators";
        if (!new RegExp(`\\bnamespace\\s+NinjaTrader\\.NinjaScript\\.${folder}\\b`).test(syntax))
            throw new Error(`The ${type.toLowerCase()} must use the NinjaTrader.NinjaScript.${folder} namespace.`);
        return { name, type, task: type === "Strategy" ? "existing-strategy" : "existing-indicator" };
    }

    function message(text, error = false, state = "") {
        status.textContent = text;
        status.classList.toggle("error", error);
        status.setAttribute("data-state", error ? "error" : state);
    }

    function showSourceIssue(error) {
        if (error.unsupportedType) {
            detected.textContent = `Detected: ${error.unsupportedType}`;
            message(error.message, false, "warning");
            create.hidden = true;
            guide.hidden = true;
        } else {
            message(error.message, true);
        }
    }

    function invalidate() {
        revision++;
        controller?.abort();
        controller = null;
        create.disabled = false;
        code.disabled = false;
        file.disabled = false;
        versionField.disabled = false;
        releaseNotes.disabled = false;
        create.textContent = "Create Add-On";
        create.hidden = false;
        create.removeAttribute("aria-busy");
        if (downloadUrl) URL.revokeObjectURL(downloadUrl);
        downloadUrl = null;
        download.removeAttribute("href");
        download.hidden = true;
        ready.hidden = true;
        guide.hidden = false;
        message("");
        try {
            const script = identify(code.value);
            detected.textContent = `${script.type}: ${script.name}`;
        } catch (error) {
            if (error.unsupportedType) showSourceIssue(error);
            else detected.textContent = code.value.trim() ? error.message : "";
        }
    }

    function close() {
        invalidate();
        modal.hidden = true;
        document.body.classList.remove("modal-open");
        (previousFocus || opener).focus();
    }

    opener.addEventListener("click", () => {
        previousFocus = document.activeElement;
        modal.hidden = false;
        document.body.classList.add("modal-open");
        code.focus();
    });
    get("closeAddonUtilityButton").addEventListener("click", close);
    get("cancelAddonUtilityButton").addEventListener("click", close);
    modal.addEventListener("click", event => { if (event.target === modal) close(); });
    modal.addEventListener("keydown", event => {
        if (event.key === "Escape") {
            event.preventDefault();
            event.stopPropagation();
            close();
        } else if (event.key === "Tab") {
            const controls = [...modal.querySelectorAll("button, input, textarea, a[href]")]
                .filter(element => !element.disabled && !element.hidden && element.getClientRects().length);
            const first = controls[0], last = controls.at(-1);
            if (event.shiftKey && document.activeElement === first) {
                event.preventDefault(); last.focus();
            } else if (!event.shiftKey && document.activeElement === last) {
                event.preventDefault(); first.focus();
            }
        }
    });
    code.addEventListener("input", invalidate);
    versionField.addEventListener("input", invalidate);
    releaseNotes.addEventListener("input", invalidate);
    file.addEventListener("change", async () => {
        invalidate();
        const version = revision;
        const selected = file.files[0];
        if (!selected) return;
        // A failed replacement must never leave an older script ready to package.
        code.value = "";
        detected.textContent = "";
        if (!/\.cs$/i.test(selected.name) || selected.size > 2_000_000) {
            message("Choose a .cs source file of up to 500,000 characters (maximum 2 MB).", true);
            file.value = "";
            return;
        }
        create.disabled = true;
        try {
            const text = await selected.text();
            if (revision !== version) return;
            code.value = text;
            invalidate();
            try { identify(text); }
            catch (error) { showSourceIssue(error); }
        } catch (error) {
            if (revision === version) message(error.message || "The file could not be read.", true);
        } finally {
            if (revision === version) create.disabled = false;
        }
    });

    async function request(url, payload, signal) {
        const response = await fetch(url, {
            method: "POST",
            headers: {
                Authorization: `Bearer ${sessionStorage.getItem("nx_access_token")}`,
                "Content-Type": "application/json"
            },
            body: JSON.stringify(payload), signal
        });
        if (response.status === 401) {
            sessionStorage.removeItem("nx_access_token");
            location.replace("/login.html");
            throw new Error("Your session has expired. Please sign in again.");
        }
        if (!response.ok) {
            const error = await response.json().catch(() => ({}));
            throw new Error(error.message || "The ZIP could not be created. Please try again.");
        }
        return response;
    }

    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (controller) return;
        invalidate();
        let script;
        try { script = identify(code.value); }
        catch (error) { showSourceIssue(error); return; }
        const packageVersion = versionField.value.trim() || "v1";
        if (!/^[A-Za-z0-9][A-Za-z0-9._+\-]{0,49}$/.test(packageVersion)) {
            message("Enter a version of up to 50 characters using letters, numbers, dots, hyphens, underscores or + (for example, 1.0.0).", true);
            versionField.focus();
            return;
        }
        if (releaseNotes.value.length > 4000) {
            message("Release notes must be 4,000 characters or fewer.", true);
            releaseNotes.focus();
            return;
        }
        const version = revision;
        const operation = new AbortController();
        controller = operation;
        const timeout = setTimeout(() => operation.abort(), 210_000);
        const payload = { code: code.value, task: script.task, version: packageVersion, releaseNotes: releaseNotes.value.trim() };
        create.disabled = true;
        code.disabled = true;
        file.disabled = true;
        versionField.disabled = true;
        releaseNotes.disabled = true;
        create.setAttribute("aria-busy", "true");
        message("Checking code for errors…", false, "busy");
        try {
            const response = await request("/api/preflight/build", payload, operation.signal);
            const result = await response.json();
            if (revision !== version) return;
            if (!result.success) {
                const errors = Array.isArray(result.errors) ? result.errors : [];
                const dependencies = errors.filter(isMissingAssemblyDiagnostic);
                if (dependencies.length) {
                    const taskName = script.type === "Indicator" ? "Existing Indicator" : "Existing Strategy";
                    message(`Assembly reference required\n${missingAssemblyGuidance(dependencies, payload.code)}\nTo review or edit this ${script.type.toLowerCase()}, close this window and use the ${taskName} task.`, false, "warning");
                    create.hidden = true;
                    guide.hidden = true;
                    get("cancelAddonUtilityButton").focus();
                    return;
                }
                const repairable = errors.length > 0 && errors.every(error =>
                    /^(?:CS\d+|NTX\d+)$/.test(error.code || "") && Boolean(error.line));
                if (repairable) {
                    const taskName = script.type === "Indicator" ? "Existing Indicator" : "Existing Strategy";
                    message(`Code errors found\nYour Add-On cannot be created yet. Close this window and share your source code with the ${taskName} task in Xen to fix the errors.`, false, "warning");
                    create.hidden = true;
                    guide.hidden = true;
                    get("cancelAddonUtilityButton").focus();
                } else {
                    message("The code check could not be completed. Try again, or report the problem using Support.", true);
                }
                return;
            }
            message("Code check passed. Creating Add-On…", false, "busy");
            const archive = await request("/api/preflight/addon", payload, operation.signal);
            const blob = await archive.blob();
            if (revision !== version) return;
            downloadUrl = URL.createObjectURL(blob);
            download.href = downloadUrl;
            download.download = `${script.name}-Addon.zip`;
            download.hidden = false;
            create.hidden = true;
            ready.hidden = false;
            message("Your Add-On is ready to download.", false, "success");
            download.focus();
        } catch (error) {
            if (revision === version)
                message(error.name === "AbortError" ? "The check timed out. Please try again." : error.message, true);
        } finally {
            clearTimeout(timeout);
            if (revision === version) {
                controller = null;
                create.disabled = false;
                code.disabled = false;
                file.disabled = false;
                versionField.disabled = false;
                releaseNotes.disabled = false;
                create.textContent = "Create Add-On";
                create.removeAttribute("aria-busy");
            }
        }
    });
})();
