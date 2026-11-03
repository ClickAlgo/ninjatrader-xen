# NinjaTrader Xen knowledge-file review

Review date: 2 November 2026. This is a maintainer note, separate from the customer knowledge file. Upload `ninjatrader-xen-knowledge.md` to the support knowledge base; this review is not customer content.

## Scope and verification

The knowledge file describes the local source inspected on this date. It does not establish deployed behaviour. No application behaviour was changed and nothing was published. An existing working-tree modification to `wwwroot/workspace.html` was present before this work and was left untouched.

There was no established knowledge-file directory in the inspected project, so the requested `docs/ninjatrader-xen-knowledge.md` location was used.

This was a documentation review. No live account, email, payment, compiler, browser, or trading execution was tested. Application builds and test suites were not run for these Markdown-only additions.

## Sources inspected

The existing NinjaTrader Xen user guide was located in the cTrader Help project at `D:\OneDrive\Working Folder\cTrader CodePilot\ClickAlgo Help\docs\ninjatrader-xen`. The `mkdocs.yml` navigation identifies it as NinjaTrader Xen. All 19 Markdown pages were read: `index.md`, `workspace.md`, `writing-requests.md`, `build-strategies.md`, `build-indicators.md`, `existing-code.md`, `convert-strategies.md`, `convert-indicators.md`, `image-uploads.md`, `prompt-builder.md`, `build-check.md`, `requirements.md`, `projects-history.md`, `install-code.md`, `using-code.md`, `models.md`, `strategy-analyzer.md`, `credits-account.md`, and `troubleshooting.md`. Video embeds and screenshots were not treated as proof of current control names or behaviour.

The local implementation review covered:

- `wwwroot/workspace.html` and the relevant functions throughout `wwwroot/js/workspace.js`: tasks, actual button text, source roles, uploads, images, planning, generated-code actions, repair, requirements, report export, persistence, snapshots, deletion, models, balance, and feedback.
- Registration and account interfaces: `wwwroot/register.html`, `wwwroot/topup.html`, and `wwwroot/js/register.js`, `login.js`, `account.js`, `topup.js`, and `payment-complete.js`.
- `Endpoints/ChatEndpoints.cs`, `ExistingCodeEndpoints.cs`, `PreflightBuildEndpoints.cs`, `ProjectEndpoints.cs`, `RequirementsEndpoints.cs`, and `PromptBuilderEndpoints.cs`, including their validation and failure paths.
- Relevant authentication, account, payment, and trial sections in `Endpoints/AuthEndpoints.cs`, `AccountEndpoints.cs`, `StripeEndpoints.cs`, and `Services/FreeTrialService.cs`. Internal eligibility/security details were excluded from the customer file.
- `Services/ResponseLimits.cs`, `Services/RequirementsValidationService.cs`, relevant compiler checks in `Services/NinjaTraderPreflightCompiler.cs`, `Options/NinjaTraderCompilerOptions.cs`, `Models/ExistingCodeModels.cs`, `Models/ProjectModels.cs`, `SystemPrompts/v1/core-system.txt`, relevant feedback paths in `Endpoints/FeedbackEndpoints.cs`, and `README.md`.

## Discrepancies and how the knowledge file handles them

### General project-size thresholds have changed

The conversion guide still describes a 24,000-character advisory and a roughly 30,000-character general rewrite block. `ResponseLimits` now caps output at 32,000 tokens. `ChatEndpoints` estimates complete-rewrite capacity using source length, output allowance, framing and edit headroom; `loadProjectSizePolicy` and `updateProjectSizeWarning` use the server policy, with an advisory at 85% of estimated capacity. Model configuration and credit can lower capacity. The customer file therefore avoids those old universal character thresholds and explains the current dynamic limit. The separate conversion controls still enforce a 32 KB file-upload limit and a 30,000-character pasted-source cap; those are documented separately.

### Prompt Builder answers and control names

The guide says answers may be blank and calls controls **Clarify with Xen** and **Suggest baseline answers**. The local UI uses **Plan with Prompt Builder**, **Let Xen Answer for Me**, and **Create Build Plan**. Both client and compose endpoint require every question to have an answer. The customer file follows the local controls and requires reviewing the suggested answers.

### Existing-code source roles and conversion entry

The guide uses **Integrate with current source** and **Use as reference only**. Current select options are **Merge functionality into current source** and **Use only as an example**. Several conversion pages refer to **Upload source file** or pasting into the composer; the task button now reads **Share source code** and uses the retained-source dialog. The customer file gives that dialog procedure. Existing-code uploads also accept `.txt` as well as `.cs`, with up to four retained sources; conversion retains one file.

### Existing Indicator image mismatch

`updateImageUploadUi` exposes images for Existing Indicator, but `ChatEndpoints.ImageTasks` accepts images only for Build Indicator and Convert Indicator. The user guide also documents only those two tasks. The customer file limits instructions to the accepted tasks and directs existing-indicator repair to source and written descriptions. No code was changed to resolve this mismatch.

### Requirements repair label

The guide says **Fix requirements**; `renderRequirementsValidationResult` creates **Repair missing requirements**. The file uses the current label and explains that selecting it submits another AI request.

### Backtest upload labels and effective limits

The guide says **Upload Analyzer CSV**. The current UI separates **Upload Summary CSV (required)** and **Add Trades CSV (optional)**, and changes Send to **Analyse results**. In addition to 256 KB per file, the composed request must fit 60,000 characters. The importer expects English Summary/Trades header names (`Performance` and `Trade number`). The file includes the effective combined limit and format troubleshooting rather than implying any two 256 KB exports will work.

### Model selection and repair retry

The guide discusses models generally and suggests a possible dedicated repair retry. The normal local selector exposes latest Sol/Luna options and Claude Opus, plus previous-generation settings and legacy project options. Other model IDs accepted by endpoints do not establish that those models are selectable for a new project. No dedicated model-switch repair-retry control was found in the workspace. The customer file describes only the visible selector, settings, and manual model change.

### Download and compilation terminology

The guide sometimes says **Build check**, while the action is **Check NinjaScript Errors** and several statuses still say Build Add-On. The file explains the names together. Selecting **Download Add-On** automatically runs the check if the current source has no successful result, then downloads after success. The ZIP endpoint packages source, rather than providing an executed or trading-tested assembly. The customer file distinguishes compilation, source packaging, requirements assessment, local testing, and readiness throughout.

### Saving and history detail

The guide broadly says projects save after completed responses. `saveCurrentProject` skips a new build with no complete source. The customer file explains this exception and the importance of save status. It also covers implemented Pin/Unpin, individual snapshot deletion, bulk unpinned cleanup, and Delete all projects, which the guide does not fully explain. HTML conversation export has no corresponding project-import workflow in the inspected UI; it is described as a readable record only.

### Trial documentation

The guide includes eligibility explanations and retry advice that are inappropriate for this support knowledge file. They were deliberately excluded. Trial settings have defaults of £5 and 48 hours but are configurable; the customer file uses the awarded balance and expiry in the actual welcome/account notices rather than promising a fixed trial. It does not describe eligibility mechanisms or suggest methods for obtaining another award.

## Items requiring confirmation before treating this as deployed support knowledge

Confirm that production uses the inspected workspace/script version, enables the advertised model providers and model settings, and has a working NinjaTrader compilation service. Validate actual model availability and allowances without assuming endpoint-accepted model IDs are offered to customers.

Confirm whether Existing Indicator images should be enabled end to end or removed from its UI. Until resolved, support instructions should remain limited to Build Indicator and Convert Indicator images.

Confirm the desired published trial wording and actual configured award/expiry if a fixed trial offer is to be added. The file intentionally provides no trial-eligibility explanation. Current commercial terms and refunds should remain governed by their published pages; this review does not establish contractual policy.

Verify registration email delivery and the intended customer recovery route for expired verification links or forgotten passwords. No dedicated password-reset or verification-resend control was found in the inspected authentication workflow, so none was invented.

Validate the generated source ZIP import, update/replacement prompts, local NinjaTrader version compatibility, and the documented manual installation procedure on the supported desktop release. The guide's removal advice uses **Tools > Remove NinjaScript**, which may differ for source-only imports versus compiled packages; no removal procedure is promised in the knowledge file pending platform confirmation.

Check localised Strategy Analyzer export support if customers use non-English NinjaTrader. Current header recognition is narrow. Also verify browser printing/PDF, snapshot recovery, save-failure recovery, and payment confirmation against deployed services before describing them as live-tested.

Requirements verification requests a 3,000-token report in the inspected service and retries empty output, but the service does not explicitly reject a nonempty report solely because streaming ended incompletely. Confirm how production presents truncated audits. The customer file advises against treating incomplete verification as a pass and does not claim automatic rejection or complete-report enforcement.

Use the site's current contact links for account/payment support. The development-assistance email is reproduced from both guide and application messages; no support response times, refund guarantees, fixed per-message prices, or trading guarantees were added.
