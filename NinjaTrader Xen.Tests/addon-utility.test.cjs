const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../wwwroot/js/addon-utility.js'), 'utf8');
const script = type => `namespace NinjaTrader.NinjaScript.${type === 'Strategy' ? 'Strategies' : 'Indicators'} { public class Example : ${type} {} }`;

function setup(respond = () => ({ success: true })) {
    const elements = new Map(), calls = [], revoked = [];
    const element = id => {
        if (!elements.has(id)) elements.set(id, {
            value: '', files: [], hidden: true, disabled: false, textContent: '', handlers: {},
            classList: { toggle() {}, add() {}, remove() {} },
            addEventListener(name, handler) { this.handlers[name] = handler; },
            setAttribute(name, value) { this[name] = value; },
            removeAttribute(name) { delete this[name]; },
            focus() {}, querySelectorAll() { return []; }
        });
        return elements.get(id);
    };
    const context = {
        document: { getElementById: element, body: element('body'), activeElement: element('previous') },
        sessionStorage: { getItem: () => 'fixture-token', removeItem() {} },
        location: { replace() {} }, AbortController, setTimeout, clearTimeout,
        URL: { createObjectURL: () => 'blob:fixture', revokeObjectURL: url => revoked.push(url) },
        fetch: async (url, options) => {
            calls.push({ url, payload: JSON.parse(options.body), signal: options.signal });
            const result = await respond(url, options);
            return { ok: true, status: 200, json: async () => result, blob: async () => ({}) };
        }
    };
    const workspace = fs.readFileSync(path.join(__dirname, '../wwwroot/js/workspace.js'), 'utf8');
    const helpers = workspace.slice(workspace.indexOf('function isMissingAssemblyDiagnostic('), workspace.indexOf('function currentCheckingSource('));
    vm.runInNewContext(helpers + '\n' + source, context);
    element('addonUtilityVersion').value = '1.0.0';
    return {
        element, calls, revoked,
        setCode(value) { element('addonUtilityCode').value = value; element('addonUtilityCode').handlers.input(); },
        submit() { return element('addonUtilityForm').handlers.submit({ preventDefault() {} }); }
    };
}

for (const type of ['Strategy', 'Indicator']) test(`${type} packages independently with a download link`, async () => {
    const app = setup();
    app.setCode(script(type));
    await app.submit();
    assert.deepEqual(app.calls.map(x => x.url), ['/api/preflight/build', '/api/preflight/addon']);
    for (const call of app.calls) {
        assert.equal(call.payload.task, type === 'Strategy' ? 'existing-strategy' : 'existing-indicator');
        assert.equal(call.payload.code, script(type));
        assert.equal(call.payload.version, '1.0.0');
        assert.equal(call.payload.releaseNotes, '');
    }
    assert.equal(app.element('downloadAddonUtilityButton').hidden, false);
    assert.equal(app.element('downloadAddonUtilityButton').download, 'Example-Addon.zip');
    assert.equal(app.element('createAddonUtilityButton').hidden, true);
    assert.equal(app.element('addonUtilityStatus')['data-state'], 'success');
    app.setCode(script(type) + '\n// edited');
    assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
    assert.equal(app.element('createAddonUtilityButton').hidden, false);
    assert.equal(app.element('createAddonUtilityButton').textContent, 'Create Add-On');
    assert.deepEqual(app.revoked, ['blob:fixture']);
});

for (const type of ['Indicator', 'Strategy']) test(`${type} source errors show a warning and only Close`, async () => {
    const app = setup(() => ({ success: false, errors: [{ line: 4, code: 'CS0246', message: 'Unknown helper' }] }));
    app.setCode(script(type));
    await app.submit();
    assert.equal(app.calls.length, 1);
    assert.match(app.element('addonUtilityStatus').textContent, new RegExp(`Existing ${type}`));
    assert.doesNotMatch(app.element('addonUtilityStatus').textContent, /CS0246|Unknown helper/);
    assert.equal(app.element('addonUtilityStatus')['data-state'], 'warning');
    assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
    assert.equal(app.element('createAddonUtilityButton').hidden, true);
    assert.equal(app.element('addonUtilityGuide').hidden, true);
    app.setCode(script(type) + '\n// edited');
    assert.equal(app.element('createAddonUtilityButton').hidden, false);
    assert.equal(app.element('addonUtilityGuide').hidden, false);
});

test('infrastructure failures offer retry without blaming the code', async () => {
    const app = setup(() => ({ success: false, errors: [{ code: 'BUILD', message: 'Unavailable' }] }));
    app.setCode(script('Indicator'));
    await app.submit();
    assert.equal(app.element('createAddonUtilityButton').hidden, false);
    assert.match(app.element('addonUtilityStatus').textContent, /Try again/);
    assert.equal(app.element('addonUtilityStatus')['data-state'], 'error');
});

test('rejects oversized, unsupported and ambiguous scripts before requesting a build', async () => {
    for (const code of ['', 'x'.repeat(500001), 'public class Example : Strategy {}', script('Strategy') + script('Indicator')]) {
        const app = setup();
        app.setCode(code);
        await app.submit();
        assert.equal(app.calls.length, 0);
        assert.ok(app.element('addonUtilityStatus').textContent);
    }
});

test('comments and quoted sample classes do not confuse detection', async () => {
    const app = setup();
    app.setCode('// public class Fake : Strategy {}\n' + script('Indicator') + '\n/* public class Fake : Strategy {} */');
    await app.submit();
    assert.equal(app.calls[0].payload.task, 'existing-indicator');
});

test('closing during a build cancels the request and discards late results', async () => {
    let finish;
    const app = setup(() => new Promise(resolve => { finish = resolve; }));
    app.setCode(script('Strategy'));
    const pending = app.submit();
    assert.equal(app.element('addonUtilityStatus')['data-state'], 'busy');
    assert.equal(app.element('addonUtilityStatus').textContent, 'Checking code for errors…');
    assert.equal(app.element('createAddonUtilityButton').textContent, 'Create Add-On');
    app.element('closeAddonUtilityButton').handlers.click();
    assert.equal(app.calls[0].signal.aborted, true);
    finish({ success: true });
    await pending;
    assert.equal(app.calls.length, 1);
    assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
});

test('an invalid upload clears the previous source and download', async () => {
    const app = setup();
    app.setCode(script('Indicator'));
    await app.submit();
    app.element('addonUtilityFile').files = [{ name: 'wrong.dll', size: 20 }];
    await app.element('addonUtilityFile').handlers.change();
    assert.equal(app.element('addonUtilityCode').value, '');
    assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
    assert.match(app.element('addonUtilityStatus').textContent, /Choose a .cs/);
});

test('an older file read cannot replace a more recent paste', async () => {
    let finish;
    const app = setup();
    app.element('addonUtilityFile').files = [{ name: 'source.cs', size: 20, text: () => new Promise(resolve => { finish = resolve; }) }];
    const pending = app.element('addonUtilityFile').handlers.change();
    app.setCode(script('Indicator'));
    finish(script('Strategy'));
    await pending;
    await app.submit();
    assert.equal(app.calls[0].payload.task, 'existing-indicator');
});

for (const type of ['Indicator', 'Strategy']) test(type + ' missing assembly explains local compilation without requesting a ZIP', async () => {
    const app = setup(() => ({ success: false, errors: [{ line: 19, code: 'CS0012', message: "The type is defined in an assembly that is not referenced. Add a reference to assembly 'Vendor.Library, Version=1.0.0.0'." }] }));
    app.setCode(script(type));
    await app.submit();
    assert.equal(app.calls.length, 1);
    assert.match(app.element('addonUtilityStatus').textContent, /Assembly reference required/);
    assert.match(app.element('addonUtilityStatus').textContent, /Vendor.Library/);
    assert.match(app.element('addonUtilityStatus').textContent, new RegExp(`This ${type.toLowerCase()} remains supported for review and editing`));
    assert.match(app.element('addonUtilityStatus').textContent, new RegExp(`Existing ${type} task`));
    assert.match(app.element('addonUtilityStatus').textContent, /References, then Add/);
    assert.doesNotMatch(app.element('addonUtilityStatus').textContent, /Code errors found|to fix the errors/);
    assert.equal(app.element('addonUtilityStatus')['data-state'], 'warning');
    assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
    assert.equal(app.element('createAddonUtilityButton').hidden, true);
});

for (const [base, folder, label] of [['ShareService', 'ShareServices', 'Share Service'],
    ['AddOnBase', 'AddOns', 'Add-On'], ['DrawingTool', 'DrawingTools', 'Drawing Tool']]) {
    test(`${label} shows a warning before build and allows replacement with a supported script`, async () => {
        const app = setup();
        app.setCode(`namespace NinjaTrader.NinjaScript.${folder} { public class Example : ${base} {} }`);
        assert.equal(app.element('addonUtilityDetected').textContent, `Detected: ${label}`);
        assert.equal(app.element('addonUtilityStatus')['data-state'], 'warning');
        assert.match(app.element('addonUtilityStatus').textContent, /indicators and strategies only/);
        assert.match(app.element('addonUtilityStatus').textContent, /manually in NinjaTrader/);
        assert.equal(app.element('createAddonUtilityButton').hidden, true);
        await app.submit();
        assert.equal(app.calls.length, 0);
        assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
        app.setCode(script('Indicator'));
        assert.equal(app.element('createAddonUtilityButton').hidden, false);
        assert.equal(app.element('addonUtilityStatus').textContent, '');
        await app.submit();
        assert.equal(app.calls.length, 2);
    });
}

test('version and multiline release notes are sent and edits invalidate the ZIP', async () => {
    const app = setup();
    app.setCode(script('Strategy'));
    app.element('addonUtilityVersion').value = ' 2.1.0-beta.1 ';
    app.element('addonUtilityReleaseNotes').value = ' Fixed breakout.\nUpdated labels. ';
    await app.submit();
    assert.equal(app.calls[1].payload.version, '2.1.0-beta.1');
    assert.equal(app.calls[1].payload.releaseNotes, 'Fixed breakout.\nUpdated labels.');
    for (const id of ['addonUtilityVersion', 'addonUtilityReleaseNotes']) {
        app.element(id).handlers.input();
        assert.equal(app.element('downloadAddonUtilityButton').hidden, true);
        await app.submit();
    }
});

test('blank optional version defaults to v1 with optional release notes', async () => {
    for (const version of ['', '   ']) {
        const app = setup();
        app.setCode(script('Indicator'));
        app.element('addonUtilityVersion').value = version;
        app.element('addonUtilityReleaseNotes').value = 'First release';
        await app.submit();
        assert.equal(app.calls.length, 2);
        assert.equal(app.calls[1].payload.version, 'v1');
        assert.equal(app.calls[1].payload.releaseNotes, 'First release');
        assert.equal(app.element('downloadAddonUtilityButton').hidden, false);
    }
});

test('invalid version or oversized notes prevents build requests', async () => {
    for (const version of ['1.0\nInjected: value', 'v'.repeat(51)]) {
        const app = setup();
        app.setCode(script('Indicator'));
        app.element('addonUtilityVersion').value = version;
        await app.submit();
        assert.equal(app.calls.length, 0);
        assert.match(app.element('addonUtilityStatus').textContent, /Enter a version/);
    }
    const app = setup();
    app.setCode(script('Indicator'));
    app.element('addonUtilityReleaseNotes').value = 'x'.repeat(4001);
    await app.submit();
    assert.equal(app.calls.length, 0);
    assert.match(app.element('addonUtilityStatus').textContent, /4,000/);
});

test('comments and strings mentioning Share Services do not block indicator packaging', async () => {
    const app = setup();
    app.setCode('// namespace NinjaTrader.NinjaScript.ShareServices { public class Example : ShareService {} }\n' +
        script('Indicator') + '\nclass Helper { string example = "namespace NinjaTrader.NinjaScript.ShareServices"; }');
    await app.submit();
    assert.equal(app.calls.length, 2);
});
