const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const script = fs.readFileSync(path.join(__dirname, '../wwwroot/js/workspace.js'), 'utf8');
const policy = { maximumResponseTokens: 32000, rewriteCharactersPerToken: 2.5,
    rewriteGrowthFactor: 1.25, rewriteOverheadTokens: 1000, rewriteWarningFraction: 0.85 };
function workspace() {
    const warning = {};
    const c = { document: { getElementById: () => warning }, modelSelect: { value: 'test' },
        projectSizePolicy: policy, activeTask: 'build-indicator',
        existingCodeState: { sources: [], workingCode: null }, source: '',
        getLatestGeneratedCode: () => c.source };
    vm.createContext(c);
    vm.runInContext(script.slice(script.indexOf('async function loadProjectSizePolicy()'),
        script.indexOf('// Bound the entire operation')), c);
    return { c, warning };
}
test('85% inclusive advisory, full capacity inclusive, oversized chat-only block', () => {
    const { c, warning } = workspace();
    for (const [length, hidden] of [[20346, true], [52397, true], [52398, false], [62000, false], [62001, true]]) {
        c.source = 'x'.repeat(length); c.updateProjectSizeWarning();
        assert.equal(warning.hidden, hidden, `characters=${length}`);
        assert.equal(warning.textContent, hidden ? '' : 'Large project: further changes may approach the response limit. Your available credit may limit the response sooner.');
    }
    c.source = 'x'.repeat(54000); c.activeTask = 'analyse-backtest'; c.updateProjectSizeWarning();
    assert.equal(warning.hidden, true);
});
test('server policy and selected model define all warning boundaries', async () => {
    const { c, warning } = workspace();
    c.projectSizePolicy = null; c.source = 'x'.repeat(54000); c.updateProjectSizeWarning();
    assert.equal(warning.hidden, true);
    let request;
    c.fetch = async (...args) => { request = args; return { ok: true, json: async () => policy }; };
    await c.loadProjectSizePolicy();
    assert.equal(request[0], '/api/chat/limits'); assert.equal(request[1].cache, 'no-store');
    assert.equal(warning.hidden, false);
    c.projectSizePolicy = { ...policy, modelResponseTokens: { test: 16000 } };
    c.updateProjectSizeWarning(); assert.equal(warning.hidden, true);
    c.source = 'x'.repeat(26000); c.updateProjectSizeWarning(); assert.equal(warning.hidden, false);
    c.fetch = async () => { throw new Error('offline'); };
    await c.loadProjectSizePolicy(); // no client fallback thresholds
});
test('working, generated and uploaded sources follow server precedence and recovery', () => {
    const { c, warning } = workspace();
    c.activeTask = 'existing-strategy';
    c.existingCodeState.sources = [{ role: 'current-source', code: 'x'.repeat(54000) }];
    c.updateProjectSizeWarning(); assert.equal(warning.hidden, false);
    c.source = 'x'.repeat(20000); c.updateProjectSizeWarning(); assert.equal(warning.hidden, false);
    c.existingCodeState.sources = []; c.updateProjectSizeWarning(); assert.equal(warning.hidden, true);
    c.existingCodeState.workingCode = 'x'.repeat(54000); c.updateProjectSizeWarning(); assert.equal(warning.hidden, false);
    c.existingCodeState.workingCode = 'x'.repeat(62001); c.updateProjectSizeWarning(); assert.equal(warning.hidden, true);
});
test('advisory is between chat and plan, sharing responsive composer width', () => {
    const html = fs.readFileSync(path.join(__dirname, '../wwwroot/workspace.html'), 'utf8');
    assert.ok(html.indexOf('id="messages"') < html.indexOf('id="projectSizeWarning"'));
    assert.ok(html.indexOf('id="projectSizeWarning"') < html.indexOf('id="activeBuildPlanPanel"'));
    assert.equal(html.match(/id="projectSizeWarning"/g).length, 1);
    const css = fs.readFileSync(path.join(__dirname, '../wwwroot/css/site.css'), 'utf8');
    assert.match(css, /\.project-size-warning \{[^}]*width: calc\(100% - 44px\);[^}]*max-width: 1140px;/);
    assert.match(css, /@media \(max-width: 800px\) \{\s*\.project-size-warning \{ width: calc\(100% - 40px\);/);
});

test('merge sources count toward rewrite capacity; reference examples do not', () => {
    const { c, warning } = workspace();
    c.source = 'x'.repeat(50000);
    c.existingCodeState.sources = [{ role: 'additional-source', code: 'x'.repeat(4000) }, { role: 'reference-source', code: 'x'.repeat(100000) }];
    c.updateProjectSizeWarning(); assert.equal(warning.hidden, false);
    c.existingCodeState.sources[0].code = 'x'.repeat(14000);
    c.updateProjectSizeWarning(); assert.equal(warning.hidden, true);
});
