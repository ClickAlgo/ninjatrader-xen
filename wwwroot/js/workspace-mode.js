// Interface state only. Persistence and workspace content are unchanged.
(() => {
    let mode = "cloud";
    const button = document.getElementById("workspaceModeButton");
    const dialog = document.getElementById("workspaceModeDialog");
    const form = dialog.querySelector("form");

    button.addEventListener("click", () => {
        form.elements.workspaceMode.value = mode;
        dialog.showModal();
        form.querySelector("input:checked").focus();
    });

    form.addEventListener("submit", event => {
        if (event.submitter?.value !== "apply") return;
        const nextMode = form.elements.workspaceMode.value;
        if (nextMode === mode) return;
        mode = nextMode;
        const isPrivate = mode === "private";
        document.body.classList.toggle("workspace-private", isPrivate);
        document.getElementById("workspaceModeLabel").textContent = isPrivate ? "Private" : "Cloud";
        document.getElementById("workspaceModeCloud").toggleAttribute("hidden", isPrivate);
        document.getElementById("workspaceModeShield").toggleAttribute("hidden", !isPrivate);
        document.getElementById("privateWorkspaceNotice").hidden = !isPrivate;
        button.setAttribute("aria-label", `Workspace mode: ${isPrivate ? "Private" : "Cloud"}`);

        // Close saved-work views without clearing their content or eligibility.
        if (isPrivate) {
            document.getElementById("projectsModal").hidden = true;
            document.getElementById("codeWorkspaceModal").hidden = true;
            if (!document.querySelector(".projects-modal:not([hidden])"))
                document.body.classList.remove("modal-open");
        }
    });
})();
