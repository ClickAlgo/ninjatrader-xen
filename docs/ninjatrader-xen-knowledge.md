# NinjaTrader Xen customer-support knowledge

## What NinjaTrader Xen does

NinjaTrader Xen is an AI development workspace for NinjaTrader 8 strategies and indicators. It creates editable NinjaScript C# source from written requirements, updates existing source, converts source from other platforms, checks compilation, reviews requirements, and analyses exported backtest results.

Open Xen at https://ninja.clickalgo.com. The user guide is at https://help.clickalgo.com/ninjatrader-xen/ and is also available through **User guide** in the workspace.

Xen does not connect to a trading account, place trades, or run strategies or backtests. You run the resulting scripts in NinjaTrader Desktop. AI-generated code can contain errors and requires your own testing.

## Getting started and signing in

1. Open Xen and choose **Create account** if you do not already have a NinjaTrader Xen account.
2. Enter your email address, a password of 10–128 characters, and the matching confirmation. Complete the on-screen verification check and select **Create account**.
3. Open the verification email and follow its link. Then sign in with your NinjaTrader Xen email and password.
4. In the workspace, choose a task and a model. Check the **Credit** balance before requesting AI work.
5. Describe the required behaviour or attach source for an existing-code or conversion task. Select **Send**.

If the email does not arrive, check spam or junk folders and confirm the address you entered. If a verification link is invalid or expired, or you cannot access your account, request help through the contact details on the Xen site. Do not send your password. If an email is already registered, use its existing account rather than creating another one. For an expired session, sign in again.

The workspace initially selects **Build Strategy**. **Projects**, **History**, **Top up**, and **Account** are in the header. **Model** selects the AI for the next request. **Light theme** and **Dark theme** switch the appearance and remember your preference. A desktop-sized screen is easier for source, History, and Build Plans.

## Choose the right workflow

| Task | When to use it |
| --- | --- |
| **Build Strategy** | Create a new automated trading strategy from a description. |
| **Build Indicator** | Create a new chart or analysis indicator from calculations and display requirements. |
| **Existing Strategy** | Review, modify, or repair a NinjaTrader strategy whose source you already have. |
| **Existing Indicator** | Review, modify, or repair an existing NinjaTrader indicator. |
| **Convert Strategy** | Convert complete strategy source from another platform to NinjaTrader 8. |
| **Convert Indicator** | Convert complete indicator source from another platform to NinjaTrader 8. |
| **Analyse Backtest** | Review exported NinjaTrader Strategy Analyzer results. |

Use **Clear Task** to start unrelated work in a clean workspace. Switching task can ask you to confirm closing the current workspace or Build Plan. Saved projects and snapshots remain available. Download important work before leaving a workspace that has not saved successfully.

**Clear** removes an unsent draft and pending composer uploads; it does not delete saved projects or retained source attachments. Remove retained source using the **×** beside its filename. **Cancel** stops the active AI request. While Xen is responding, wait for completion before sending another request.

You can ask explanatory NinjaTrader questions in a relevant project. State explicitly whether you want an explanation, an analysis without changes, or revised code.

## Create strategies and indicators

1. Select **Build Strategy** or **Build Indicator**.
2. Choose a model from **Model**.
3. Describe the smallest useful version of the tool and select **Send**. If Xen asks a question, answer it before proceeding.
4. Review the complete returned source and implementation notes. Use **Check NinjaScript Errors**, then compile and test in NinjaTrader.
5. Continue in the same project with one focused change at a time. State what should change and what should stay the same.

For a strategy, specify entry and exit conditions, long or short direction, position size, protective orders, and whether signals are evaluated on bar close or during the bar. Include sessions, additional timeframes, and position restrictions when required. Do not assume Xen has added risk controls you did not request.

For an indicator, describe the calculation, input data, lookback and smoothing, adjustable inputs, and how it should appear. Explain the panel, plots, colours, levels, and signal markers. An indicator name or screenshot alone may leave the calculation ambiguous.

Example request: “Create a NinjaTrader 8 strategy that enters long when a 10-period EMA crosses above a 30-period EMA, exits on the opposite cross, evaluates on bar close, and allows one position. Add configurable stop-loss and profit-target distances in ticks.” Review the actual implementation before using it.

### Prompt Builder and Build Plans

When a new build request needs clarification, **Clarify your build request** offers **Plan with Prompt Builder**, **Edit original request**, and, when available, **Build in Xen anyway**. Large requests may require planning rather than offering a direct build.

1. Choose **Plan with Prompt Builder**.
2. Answer every clarification question. **Let Xen Answer for Me** fills unanswered questions with editable suggestions; review them before continuing.
3. Select **Create Build Plan** and inspect the proposed stages. Preparing the plan may take up to a minute.
4. Select **Start with Prompt 1**, review the loaded prompt in the composer, and press **Send**. Loading a prompt does not submit it. An existing plan can offer **Reload Prompt …** instead.
5. After complete code is returned, Xen runs an automatic compilation check for that stage. Compile and test the stage in NinjaTrader before selecting **Testing complete - load Prompt …** for the next stage.
6. At the final stage, use **Testing complete - finish plan**. Other plan states can show **Load Prompt …** or **Finish plan**. **View plan** shows the stages; **Exit plan** closes the plan without deleting the saved conversation.

If a stage asks for clarification, answer in the composer; the same stage remains active. If its response is incomplete, recover the last complete code and reduce the request before retrying. If compilation fails, repair the errors before advancing. A **Continue anyway** control does not resolve those errors or prove the stage works.

If Prompt Builder fails, use **Edit request** to revise and retry. **Build original request** is available in some fallback screens. Simplify an oversized request instead of repeatedly submitting it unchanged.

## Upload, review, and update existing code

1. Select **Existing Strategy** or **Existing Indicator** and choose **Add source code**.
2. Enter a filename and paste the complete NinjaScript into **NinjaScript source**, or select **Or upload source file** to load a `.cs` or `.txt` file.
3. The first attachment is **Current codebase**. Select **Add source code** in the dialog to retain it with the project.
4. Use the normal composer for the requested change or exact error message, then select **Send**. You do not need to paste the same retained source into each message.
5. Review, compile, download, and test the complete revised source. Continue from that latest working version.

To inspect code without rewriting it, select **Review strategy** or **Review indicator** beside the retained source. This sends an AI review of the attachments and consumes AI credit. It explains behaviour, possible defects, risks, and unclear requirements. You can also type a narrower request and specify “analysis only; do not change code.”

An existing-code project can retain up to four files, with one current codebase. When adding another file, **How this source is used** offers **Merge functionality into current source**, **Use only as an example**, or **Replace current source**. A reference example is not automatically a request to merge all its features. Explain exactly what to reuse.

Use the **×** beside a retained file to remove it. Remove supporting and reference files before removing the current codebase. To correct the role of a supporting file, remove it and add it with the intended role.

Existing-code uploads accept files up to 512 KB. Each retained source must contain no more than 500,000 characters; all retained sources together must contain no more than 800,000 characters. These storage and upload limits do not guarantee that Xen can return a complete revised file. Full-file response limits can be reached much sooner.

Xen is instructed to preserve class names, public inputs, and unrelated working behaviour during targeted changes. Review the returned code and retest; this is not a guarantee that every change is correct. If you edit a file locally, attach that updated file as **Replace current source** before requesting further changes.

## Convert source from another platform

1. Select **Convert Strategy** or **Convert Indicator**.
2. Select **Share source code**. Enter a filename and paste the complete original source, or choose **Or upload source file (maximum 32 KB)**.
3. Select **Share source code** in the dialog. Conversion retains one source file at a time.
4. Explain the original platform, important behaviour, and any required mappings in the composer. Select **Send**.
5. Review the conversion notes, check the generated NinjaScript, and compare its behaviour with the original inside NinjaTrader.

Conversion uploads accept `.cs`, `.txt`, `.mq4`, `.mq5`, and `.pine` readable source files. Uploads must be no larger than 32 KB; pasted conversion source has a separate maximum of 30,000 characters. Compiled binaries and Add-On archives do not replace readable source. An accepted upload does not guarantee that the converted output will fit in one response.

Supply the full logic and explain dependencies. The conversion workspace retains only one original source attachment, so do not assume an entire multi-file project or unavailable custom library is included. Resolve missing dependencies before relying on the result. Only provide source you have permission to use and modify.

Platforms handle bars, ticks, fills, position sizes, sessions, and orders differently. A converted strategy may compile and still produce different entry times, trades, or performance. Compare equivalent settings and data, inspect protective orders and position handling, and test in simulation. Xen cannot guarantee trade-for-trade equivalence.

## Reference images for indicators

Use **Add image** in **Build Indicator** or **Convert Indicator** with a compatible model. Attach one PNG, JPEG, or WebP image no larger than 3 MB. Inspect the preview, add written instructions, and send. Use the preview's **×** to remove it before sending.

An image helps explain plots, colours, marker placement, and panel layout. It cannot reveal an exact formula or hidden source. Use **Build Indicator** for a new implementation inspired by an image; a true conversion still needs the original source. For existing indicator repairs, provide the complete source and a written description of the visual problem.

If the model does not accept images, choose a compatible model or remove the attachment. Crop or resize an oversized image and use a supported format. Remove personal or account details that the request does not need.

## Compilation checks and repairs

**Check NinjaScript Errors** is the compilation check, also called Build Check or Build Add-On in some status messages. It compiles source against NinjaTrader references available to Xen and checks selected lifecycle rules. It does not execute the script.

1. Select **Check NinjaScript Errors** below the complete generated source, or beside current source in an existing-code task.
2. Wait for the result. Failed source checks show diagnostics with locations and grouped issues. Several errors can come from one underlying mistake.
3. If **Fix errors** appears, select it to submit an AI repair using the current source and diagnostics. It uses the selected model and consumes AI credit.
4. When the repair returns a complete file, Xen automatically checks it again. Compile and test the corrected version in NinjaTrader as well.

The compilation check itself does not consume AI credit. AI generation, review, and repair do. The check accepts a complete source file up to 500,000 characters; dependencies available only on your own computer may prevent a server check from succeeding.

If the report describes compiler availability, setup, or timeout problems, retry the check. Such a failure does not establish that the source is wrong, and automatic source repair may be unavailable. If it persists, report the exact message. Changing trading logic will not fix a compiler-service outage.

If the code passes Xen's check but fails locally, send the exact NinjaTrader compiler or Log message with the latest source. Explain the platform version, custom dependencies, and the action that triggered the problem. Do not repeatedly repair against an obsolete diagnostic: check the latest source again.

## Verify requirements

**Verify requirements** asks AI to compare complete source with your stated requirements. It produces an audit rather than rewriting code and consumes credit using the selected model.

1. Select **Verify requirements** below the relevant generated source. Use the latest complete version.
2. Review and edit **Requirements to verify** so it accurately describes the intended behaviour. This field accepts up to 100,000 characters.
3. Select **Run verification**.
4. Read the Overall Match, implemented, partially implemented, missing, risk, and manual-test sections. Inspect the cited code and assumptions.
5. If offered, select **Repair missing requirements** to submit a focused AI repair. This is another credit-consuming request. Recheck compilation and rerun verification after the revision.

A match percentage is an AI assessment of the explicit requirements. Even 100% does not prove the script compiles, produces correct trades, or is ready for live use. **Manual Test Required** identifies behaviour that source inspection cannot establish.

If verification returns no report, times out, or produces an incomplete report, retry with clearer or shorter requirements or choose another available model. Do not treat a failed or incomplete audit as a pass. If the same gap remains after repair, clarify the requirement and test the cited behaviour instead of repeating repairs indefinitely.

## Copy, download, and install generated files

The action bar for a complete code response offers **Copy**, **Download .cs**, **Download Add-On**, **Check NinjaScript Errors**, and **Verify requirements**. A `.cs` download is editable source. The Add-On is a ZIP containing source for NinjaTrader import; it is not proof of trading readiness.

### Install an Add-On ZIP

1. Use **Download Add-On** on the latest complete source. If that version has not passed its check, Xen runs the check first and downloads only after success.
2. Save the ZIP without extracting or modifying it.
3. In NinjaTrader Control Center, select **Tools > Import > NinjaScript Add-On**, choose the ZIP, and follow the import prompts.
4. When updating existing source, back up local edits before accepting file replacements. Restart NinjaTrader after import.
5. Compile in your NinjaTrader installation. Open an indicator from a chart's Indicators window, or a strategy from Strategies or Strategy Analyzer, and review its inputs before testing.

For converted strategies, a timing notice may appear before downloading. Read it and choose **Continue download** to proceed or **Cancel** to return. Dismissing that notice does not validate the conversion.

If the Add-On download fails, rerun the current source check and retry the download. If import reports an invalid or corrupt ZIP, download a fresh copy and import it without extracting it. If import or local compilation still fails, report NinjaTrader's exact message. Custom dependencies must be installed separately when required.

### Install source manually

1. Select **Copy** or **Download .cs** for the complete source.
2. In NinjaTrader, open **New > NinjaScript Editor**. In NinjaScript Explorer, right-click **Strategies** or **Indicators** and create the matching script type.
3. Use the generated public class name for the script name. Replace the entire template with the complete source. For an update, open the existing script and replace its contents rather than creating a duplicate.
4. Press **F5** to compile. Resolve errors and inspect the NinjaTrader Log before testing.

Ensure any required custom indicators or assemblies are present. If **Copy** fails, try **Download .cs** and open the file in a text editor. Keep a local copy of tested source versions.

## Projects and source history

Xen saves completed work and diagnostic state as projects. New build conversations need complete generated source before they can be saved as a build project. Source attachments are retained separately for existing-code and conversion workflows. Always read the save status; a visible response alone does not confirm successful saving.

Select **Projects** to open saved work. Each project offers **Open**, **Rename**, **Export**, and **Delete**. Opening restores the saved task, model, conversation, and source state. Only the latest compilation diagnostic card remains active.

**Export** downloads a self-contained HTML conversation that opens in a browser. The browser can print it or save it as PDF. It can contain source, trading logic, and personal information from your requests; review it before sharing. It is a readable record, not a project-import file.

### Use History

1. Open the project and select **History**. It becomes available after a source snapshot has been saved.
2. Select a snapshot to preview its source and associated prompt. Use **Copy code** or **Download .cs** to keep that version without restoring it.
3. Select **Restore** and confirm to make an earlier snapshot the current source and restore its saved conversation state. Other snapshots remain available.
4. Use **Pin** to protect a snapshot from history cleanup, or **Unpin** to allow its deletion.

Snapshots are created when complete generated C# changes. History is not an editable code editor or a substitute for your own backups. Merely previewing a snapshot does not make it the active source.

**Delete** removes an individual snapshot; the current and pinned snapshots cannot be deleted. **Delete unpinned history** retains pinned snapshots and the current version and requires typing `DELETE`. **Delete all projects** also requires typing `DELETE` and removes saved projects and their revisions. Project and snapshot deletion cannot be undone; export or download anything needed first. Pinning a snapshot does not protect it from deleting its whole project.

If Xen says **project not saved**, download the latest complete source immediately and keep the workspace open. Check your connection and session, then retry the compilation check where the status requests it to retry saving. Confirm the project appears in **Projects** before closing.

## AI models and Model Settings

Use **Model** to choose the AI for the next request, review, or repair. You can change models within the same project; retained source and conversation provide context for subsequent requests. A different model may help with repeated errors or slow responses, but it does not guarantee a correct result.

**Model Settings** opens **Settings**. Select **Latest models** or **Previous models**, then **Update model selector**. The latest selection offers GPT Sol 6.1, GPT Luna 6, and Claude Opus 5.5. Previous models substitute GPT Sol 6 and GPT Luna 5.6 for the Sol and Luna choices. A saved project can retain its older model until you apply another selection. Use the options actually displayed in your workspace if availability changes.

The **LOW COST** badge identifies a lower-cost choice. Costs vary with the model and the amount of input and output, including retained source and conversation context. There is no fixed number of requests per balance and no guarantee that a costlier model will solve a particular problem. If a provider is unavailable or a saved model no longer works, select an available model and retry a focused request.

## Credits, trial access, payments, and account

Xen uses prepaid AI credit in GBP. The header shows available credit and highlights low or empty balances. **Account** shows your email, subscriber ID, balance, access type and expiry when present, and recent credit transactions. **Return to Xen** returns to the workspace; **Sign out** ends the session. NinjaTrader Xen credit is associated with its platform account; do not assume another Xen product's balance is available here.

Eligible new accounts may receive trial credit. Registration does not guarantee an award. Use the welcome notice for the awarded credit and expiry, and check **Account** for the balance and transactions. Used or expired trial credit is not replenished by signing in again. If trial credit is unavailable, you can purchase credit or ask support to review an account question. Do not infer the reason from the absence of a trial award.

AI generation, code reviews, repairs, backtest analysis, and requirements verification consume credit. Saving, restoring snapshots, downloading available source, and running the compilation check do not themselves call the AI or consume AI credit. A zero balance blocks new AI work while saved projects and account pages remain accessible.

### Add credit

1. Select **Top up** from the workspace or account page.
2. Choose one of the displayed amounts: £1, £5, £10, £15, or £25. Review the linked **Credit Terms** and **Refund Policy**.
3. Select **Continue to secure checkout** and complete payment through Stripe.
4. Return to Xen and wait for confirmation. Check **Account** for the transaction and updated balance.

A return from checkout can show payment confirmation pending. Allow time for processing, then check the account again before making another purchase. If a completed payment is still missing, use the contact details on the top-up page and provide your Xen account email and payment reference. Never send card details, passwords, or secret keys. Do not promise a refund or credit adjustment; use the published policy and account review process.

## Limits and incomplete responses

The normal request composer accepts up to 60,000 characters. This is an input limit, not a promise that a request of that size can be completed. Large or complex builds may need a shorter, staged plan.

AI responses have a maximum allowance of 32,000 output tokens, and a selected model's allowance or available credit can reduce it. Tokens are units of model text, not characters. Source upload limits, retained-source limits, and output capacity are separate restrictions.

When a project approaches output capacity, the workspace can show a **Large project** warning. A change may require reproducing the whole source even when only one feature changes. Do not rely on a universal character cutoff for all rewrites.

If Xen blocks a rewrite before generation and says **No AI credit was used**, that applies to the blocked request. A message about insufficient credit may be resolved by a top-up. A message about the model's complete-response capacity needs simpler requirements, a smaller source design, analysis without rewriting, or developer assistance. Buying more credit does not remove the technical limit. Conversion still has its separate 32 KB upload and 30,000-character source limits.

If generation starts but stops early, the response may still consume credit. Do not treat partial code as an updated usable file. Xen keeps the last complete source and does not advance an incomplete Build Plan stage as finished.

Use **Restore last snapshot** when it appears to recover the last saved complete source without AI credit. Send or clear an unsent draft first. Recovery requires a saved snapshot; otherwise open **History** to select one, or use your local backup. Recheck recovered source before continuing and reduce the failed request's scope. For assistance with larger projects, the guide lists development@clickalgo.com.

## Analyse Strategy Analyzer results

**Analyse Backtest** reviews exported results from any NinjaTrader strategy. The strategy does not need to have been created in Xen, and no source or successful Xen compilation check is required. Xen does not run the backtest or verify the underlying implementation.

1. Run the test in NinjaTrader Strategy Analyzer. Export the **Summary** grid as CSV; optionally export **Trades** for individual-trade analysis.
2. In Xen, select **Analyse Backtest** and **Upload Summary CSV (required)**.
3. Optionally select **Add Trades CSV (optional)**. One Summary and one Trades export can be attached.
4. Enter the instrument, bar type and timeframe, test period, commission, slippage, and other important assumptions. Select the desired model, then **Analyse results**.
5. Read the performance, risk, robustness, and missing-information findings. **Save report as PDF** opens a print view; choose **Save as PDF** in your browser or system print dialog.

Each CSV must be no larger than 256 KB. The combined exports and request must also fit the 60,000-character request limit, so two files below the individual limit can still be too large together. Upload the Summary alone or a smaller Trades export if necessary.

If a file is rejected, use an original Strategy Analyzer CSV and the correct upload button. The expected Summary starts with a `Performance` column and Trades starts with `Trade number`. Localised or differently structured exports may not be recognised. A screenshot, spreadsheet workbook, or renamed non-CSV file is not a substitute. Use **How to export results** beside the controls for the guide.

The report can discuss profit, drawdown, trade count, long/short differences, and test assumptions only as supported by the exports. It does not change a strategy. To act on a finding, open the source separately in **Existing Strategy**, make one controlled change, and rerun testing. Historical profitability is not a forecast or guarantee.

## Testing and live-trading readiness

Compilation, source review, historical testing, and simulation answer different questions.

| Check | What it tells you | What it does not establish |
| --- | --- | --- |
| Xen compilation check | Source compiles against Xen's installed references and passes selected lifecycle checks. | Local dependencies, successful execution, correct signals, or safe order handling. |
| Requirements verification | AI assessment of how the source represents the stated requirements. | Proven runtime behaviour or a guarantee of completeness. |
| NinjaTrader compilation and Log review | Compatibility with your installation and errors observed while loading or running. | Correct trading behaviour in every condition. |
| Strategy Analyzer backtest | Historical results for particular data and settings. | Future profitability or equivalent live fills. |
| Simulation testing | Behaviour observed with the selected settings and simulated execution. | A guarantee of live safety or future results. |

For strategies, review inputs and test entries, exits, position sizing, protective orders, sessions, and data-series behaviour. Include realistic costs and inspect behaviour around startup, real-time transitions, and order events. For indicators, compare calculations, plots, and signals on historical and real-time data. Resolve errors and understand the source before considering live use. Xen does not certify live-trading readiness.

## Troubleshooting and reporting a problem

For a stalled request, keep the workspace open, check your connection and credit, and wait for the displayed status. **Cancel** stops the request. After a timeout or empty response, retry once with a focused request or select another available model if the same provider keeps failing. Do not promise that cancellation or a failed response cannot cost credit.

For missing controls, confirm the task and whether a complete source file exists. **History** needs saved snapshots. Generated-code download and verification actions require recognised complete source. Compilation repair requires actual source diagnostics. Backtest analysis uses CSV uploads in its separate task.

For incorrect trading behaviour, provide the latest complete source, expected and actual behaviour, instrument, timeframe, calculation settings, and whether it happened in Strategy Analyzer, historical chart data, or real time. Include the exact compiler or NinjaTrader Log message for errors. Compile and repeat the original failing test after each repair.

The thumbs-up **Helpful** and thumbs-down **Not helpful** controls rate an AI response. A successful submission shows **Feedback saved**; if it fails, retry after checking the displayed error. Use **Report a problem** when you need to explain an issue in detail.

To submit a report:

1. Select **Report a problem** in the workspace support area.
2. Choose **Report type**: **Feedback or suggestion** or **Bug or code problem**.
3. Describe the issue and reproduction steps in **What would you like us to know?** The limit is 2,000 characters.
4. Review the checkbox that includes the current task, model, latest prompt, Xen response, and generated code. It is selected initially; clear it if those details should not be sent.
5. Remove unnecessary personal information, credentials, and confidential details, then select **Send report**. Keep the confirmation or exact failure message.

## Common customer questions

### Can Xen trade for me?

The Xen website generates and reviews code. It does not connect to your trading account or submit orders. A strategy you install and enable in NinjaTrader can submit orders according to its code and settings.

### Does a successful compilation check mean the strategy is safe or profitable?

No. Compile in your own NinjaTrader installation, review the Log, verify requirements, backtest, and test in simulation. Compilation does not prove correct trading behaviour or live readiness.

### Can I update code without starting again?

Yes. Continue a related saved project, or use **Existing Strategy** or **Existing Indicator** with the latest complete source. Specify a focused change and retest the revised file.

### Can I upload an Add-On ZIP or compiled file for editing?

Editing and conversion need readable source in the supported formats. Obtain the complete original source; a binary or ZIP upload is not the source-editing workflow.

### Can a screenshot reproduce an indicator exactly?

No. It communicates appearance, but exact calculations need source or an explicit formula. Use a reference image with written requirements for a new indicator design.

### Must I keep using the same AI model?

No. Change **Model** before the next request. Keep the related work in the same project so its retained source and context are available.

### Why can Xen analyse a file but refuse to modify it?

Analysis can be a short report. A modification must fit the entire revised source into the response. Additional credit does not remove that technical limit.

### Can I recover an earlier version?

Use **History**, preview the snapshot, and choose **Restore**. **Restore last snapshot** is also offered for some incomplete responses. Recovery needs a saved snapshot or your own downloaded backup.

### Why is my new build missing from Projects?

Check the save status. A new build needs complete generated source before saving as a build project. If saving failed, download the source, keep the page open, and follow the retry guidance before leaving.

### Can I analyse a strategy I did not build in Xen?

Yes. Use **Analyse Backtest** with its Strategy Analyzer Summary CSV and optional Trades CSV. Source is not required for that analysis.

### Will a converted strategy match every original trade?

No guarantee is possible. Market data, bar and tick processing, order models, and historical fills differ. Compare behaviour and test the NinjaTrader implementation separately.

### Why is trial credit missing, or why is payment still pending?

Trial awards are conditional; check the welcome notice and account transactions without assuming a reason. Payment confirmation can take time after checkout. Check **Account** before purchasing again and use the site's contact details if the issue remains.
