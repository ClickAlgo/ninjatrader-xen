const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const workspace = fs.readFileSync(path.join(__dirname, '../wwwroot/js/workspace.js'), 'utf8');
const downloadCode = workspace.slice(workspace.indexOf('async function downloadNinjaTraderAddon('),
    workspace.indexOf('function confirmStrategyConversionDownload('));

function setup({ projectId = 'project-id', persisted = true, privateWorkspace = false, ok = true } = {}) {
    const calls = [];
    const context = {
        currentProjectId: projectId, currentProjectPersisted: persisted,
        isPrivateWorkspace: () => privateWorkspace,
        unsupportedNinjaScriptType: () => null,
        history: [], isPreflightBuildReport: () => false, currentCheckingSource: () => '',
        confirmStrategyConversionDownload: async () => true,
        status: { textContent: '' }, token: 'test-token', activeTask: 'existing-strategy',
        URL: { createObjectURL: () => 'blob:test', revokeObjectURL() {} },
        document: {
            createElement: () => ({ click() {}, remove() {} }),
            body: { appendChild() {} }
        },
        fetch: async (url, options) => {
            calls.push({ url, payload: JSON.parse(options.body) });
            return { ok, status: ok ? 200 : 409, headers: { get: () => '' },
                blob: async () => ({}), json: async () => ({ message: 'Export unavailable.' }) };
        }
    };
    vm.runInNewContext(downloadCode, context);
    return { calls, context, download: () => context.downloadNinjaTraderAddon('older exact source', { textContent: 'Download', disabled: false }) };
}

test('saved project export submits the actual clicked source to the project route', async () => {
    const app = setup();
    await app.download();
    assert.equal(app.calls.length, 1);
    assert.equal(app.calls[0].url, '/api/projects/project-id/addon');
    assert.equal(app.calls[0].payload.code, 'older exact source');
    assert.equal(app.calls[0].payload.task, 'existing-strategy');
    assert.equal(app.calls[0].payload.version, undefined);
});

test('private and unsaved exports use standalone route without a project lookup', async () => {
    for (const options of [{ privateWorkspace: true }, { persisted: false }, { projectId: null }]) {
        const app = setup(options);
        await app.download();
        assert.equal(app.calls.length, 1);
        assert.equal(app.calls[0].url, '/api/preflight/addon');
    }
});

test('project export errors are reported without silently switching routes', async () => {
    const app = setup({ ok: false });
    await app.download();
    assert.equal(app.calls.length, 1);
    assert.equal(app.context.status.textContent, 'Export unavailable.');
});
