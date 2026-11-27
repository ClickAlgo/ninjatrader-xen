const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const script = fs.readFileSync(path.join(__dirname, '../wwwroot/js/workspace.js'), 'utf8');
function section(start, end) { return script.slice(script.indexOf(start), script.indexOf(end, script.indexOf(start))); }

function workflow(existing = true) {
    const uploaded = 'namespace NinjaTrader.NinjaScript.Strategies { public class Uploaded : Strategy {} }';
    const corrected = uploaded.replace('Uploaded', 'Corrected');
    const check = { sourceCode: uploaded, after(action) { this.fix = action; } };
    const older = { sourceCode: 'old source' };
    let reportRemoved = false;
    const context = {
        history: [], generating: false, activeTask: 'existing-strategy', currentProjectId: 'same-project',
        modelSelect: { value: 'selected-model' }, promptInput: {}, status: {},
        preflightRepairPromptPrefix: 'Repair', existingCodeState: { sources: [{ role: 'current-source', code: uploaded }], workingCode: null },
        isExistingCodeTask: () => existing, getLatestGeneratedCode: () => context.latest || uploaded,
        updateClearInputButton() {}, form: { requestSubmit() { context.submitted = true; } },
        document: { createElement() { return { appendChild(child) { this.firstChild = child; }, addEventListener() {} }; } },
        messages: { querySelectorAll(selector) {
            if (selector === '.preflight-build-button') return [older, check];
            return [{ remove() { delete check.fix; reportRemoved = true; } }];
        } },
        existingCodeAttachments: { querySelector: () => check, querySelectorAll: () => [{ remove() { delete check.fix; } }] }
    };
    vm.createContext(context);
    vm.runInContext([
        section('function appendPreflightRepairActions(', 'function normalizePreflightRepairActions('),
        section('function parsePreflightDiagnostics(', 'function groupPreflightDiagnostics('),
        section('function isPreflightBuildReport(', 'function isBacktestReportSource('),
        section('function startPreflightRepair(', 'function countConsecutivePreflightRepairs('),
        section('function formatPreflightErrors(', 'function highlightCSharp('),
    ].join('\n'), context);
    return { context, check, older, uploaded, corrected, reportRemoved: () => reportRemoved };
}

for (const existing of [true, false]) test(`uploaded/current source → errors → repair → corrected source → stale diagnostics cleared (${existing})`, () => {
    const w = workflow(existing), c = w.context;
    c.history.push({ role: 'assistant', content: '# NinjaTrader Add-On Build\n\n## Build failed\n\n- CS1002 at line 1, column 2: Missing semicolon' });
    c.refreshPreflightControls();
    assert.equal(w.check.fix.firstChild.textContent, 'Fix errors');
    assert.equal(w.older.hidden, true);
    assert.equal(w.check.hidden, existing);
    c.startPreflightRepair(c.parsePreflightDiagnostics(c.history[0].content));
    assert.ok(c.submitted);
    assert.ok(c.promptInput.value.includes('CS1002'));
    assert.equal(c.currentCheckingSource(), w.uploaded);
    assert.equal(c.modelSelect.value, 'selected-model');
    assert.equal(c.currentProjectId, 'same-project');
    c.history.push({ role: 'assistant', content: '```csharp\n' + w.corrected + '\n```' });
    c.existingCodeState.workingCode = c.latest = w.corrected;
    c.clearPreflightDiagnostics();
    w.check.sourceCode = w.corrected;
    c.refreshPreflightControls();
    assert.equal(w.check.fix, undefined);
    assert.equal(c.history.filter(c.isPreflightBuildReport).length, 0);
    assert.equal(c.currentCheckingSource(), w.corrected);
    assert.ok(w.reportRemoved());
});

test('compiler infrastructure and mixed failures never offer automatic source repair', () => {
    for (const diagnostic of ['- TIMEOUT at build: Timed out', '- BUILD at build: No diagnostics',
        '- MSB1009 at line 1: Project missing', '- NU1301 at build: Restore failed',
        '- CS1002 at line 1: Syntax error\n- BUILD at build: Infrastructure failed']) {
        const w = workflow();
        w.context.history.push({ role: 'assistant', content: '# NinjaTrader Add-On Build\n\n## Build failed\n\n' + diagnostic });
        w.context.refreshPreflightControls();
        assert.equal(w.check.fix, undefined, diagnostic);
    }
    assert.equal(workflow().context.isRepairablePreflightDiagnostic({ code: 'NTX1001', line: 3 }), true);
});

test('missing assembly errors never trigger repair, including restored reports', () => {
    for (const code of ['CS0006', 'CS0012', 'CS1068', 'CS1069', 'CS1070']) {
        const w = workflow(), c = w.context;
        const error = { code, line: 19, message: "The type has been forwarded to assembly 'System.Net.Http, Version=4.0.0.0'." };
        assert.equal(c.isRepairablePreflightDiagnostic(error), false);
        assert.match(c.missingAssemblyGuidance([error]), /Required assembly: System.Net.Http\./);
        c.history.push({ role: 'assistant', content: '# NinjaTrader Add-On Build\n\n## Build failed\n\n- ' + code + ' at line 19: ' + error.message });
        c.refreshPreflightControls();
        assert.equal(w.check.fix, undefined);
        c.startPreflightRepair([error]);
        assert.equal(c.submitted, undefined);
    }
});

test('mixed dependency and syntax errors only repair the syntax error and preserve dependencies', () => {
    const w = workflow(), c = w.context;
    const errors = [{ code: 'CS0012', line: 19, message: "Add assembly 'Vendor.Library'" },
        { code: 'CS1002', line: 30, message: 'Missing semicolon' }];
    c.history.push({ role: 'assistant', content: '# NinjaTrader Add-On Build\n\n## Build failed\n\n' + c.formatPreflightErrors(errors) });
    c.refreshPreflightControls();
    assert.equal(w.check.fix.firstChild.textContent, 'Fix errors');
    c.startPreflightRepair(errors);
    assert.match(c.promptInput.value, /CS1002/);
    assert.doesNotMatch(c.promptInput.value, /CS0012/);
    assert.match(c.promptInput.value, /Preserve assembly references/);
});

test('ambiguous missing type or namespace errors remain eligible for code repair', () => {
    const c = workflow().context;
    for (const code of ['CS0234', 'CS0246'])
        assert.equal(c.isRepairablePreflightDiagnostic({ code, line: 4, message: 'Unknown type' }), true);
});

test('dependency report shows local instructions, collapsed diagnostics and a working source download', () => {
    const w = workflow(), c = w.context;
    c.normalizePreflightRepairActions = () => {};
    c.downloadCode = code => { c.downloaded = code; };
    c.document.createElement = tag => ({
        tag, children: [], closest: () => null,
        setAttribute() {},
        append(...children) { this.children.push(...children); },
        appendChild(child) { this.children.push(child); },
        addEventListener(name, handler) { this[name] = handler; }
    });
    vm.runInContext([
        section('function renderPreflightBuildReport(', 'async function downloadNinjaTraderAddon('),
        section('function groupPreflightDiagnostics(', 'function requirementsMatchPercentage(')
    ].join('\n'), c);
    const container = c.document.createElement('div');
    c.renderPreflightBuildReport(container, "# NinjaTrader Add-On Build\n\n## Build failed\n\n- CS1069 at line 19, column 33: Type forwarded to assembly 'System.Net.Http, Version=4.0.0.0'.");
    assert.match(container.children[0].children[0].textContent, /Build blocked/);
    assert.equal(container.children[0].children[1].textContent, 'Assembly required');
    assert.match(container.children[1].textContent, /System.Net.Http/);
    assert.match(container.children[1].textContent, /This strategy remains supported for review and editing/);
    assert.match(container.children[1].textContent, /References, then Add/);
    const details = container.children.find(child => child.tag === 'details');
    assert.equal(details.children[0].textContent, 'Compiler details');
    assert.equal(details.open, undefined);
    const actions = container.children.find(child => child.className === 'code-actions dependency-source-actions');
    actions.children[0].click();
    assert.equal(c.downloaded, w.uploaded);
    assert.match(container.children.at(-1).textContent, /continue reviewing and editing/);
});

test('a successful Share Service check never claims an installable add-on was built', () => {
    const c = workflow().context;
    c.existingCodeState.workingCode = 'namespace NinjaTrader.NinjaScript.ShareServices { public class Telegram : ShareService {} }';
    c.normalizePreflightRepairActions = () => {};
    c.document.createElement = tag => ({
        tag, children: [], closest: () => null,
        append(...children) { this.children.push(...children); },
        appendChild(child) { this.children.push(child); }
    });
    vm.runInContext(section('function renderPreflightBuildReport(', 'async function downloadNinjaTraderAddon('), c);
    const container = c.document.createElement('div');
    c.renderPreflightBuildReport(container, '# NinjaTrader Add-On Built\n\n## Build passed');
    assert.equal(container.children[0].children[0].textContent, 'Source compiled — packaging unavailable');
    assert.match(container.children[1].textContent, /Share Service/);
    assert.doesNotMatch(container.children.map(child => child.textContent || '').join(' '), /ready to download/);
});

test('Share Services cannot request an add-on archive after a successful check', async () => {
    const c = workflow().context;
    vm.runInContext(section('async function downloadNinjaTraderAddon(', 'function confirmStrategyConversionDownload('), c);
    await c.downloadNinjaTraderAddon('namespace NinjaTrader.NinjaScript.ShareServices { public class Telegram : ShareService {} }', { disabled: false });
    assert.match(c.status.textContent, /indicators and strategies only/);
});
