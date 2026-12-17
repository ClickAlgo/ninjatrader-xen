const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { spawn } = require('node:child_process');
const root = path.resolve(__dirname, '..');
const output = path.join(root, 'obj/mode-checks');
fs.mkdirSync(output, { recursive: true });
let requests = [];
const server = http.createServer((req, res) => {
    const url = new URL(req.url, 'http://localhost');
    if (url.pathname.startsWith('/api/')) {
        requests.push(url.pathname);
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify(url.pathname === '/api/account/summary' ? { balanceGbp: 20 } : {}));
        return;
    }
    const file = path.resolve(root, 'wwwroot', '.' + url.pathname);
    if (!file.startsWith(path.join(root, 'wwwroot') + path.sep) || !fs.existsSync(file)) {
        res.writeHead(404); res.end(); return;
    }
    const type = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css' }[path.extname(file)];
    res.writeHead(200, { 'Content-Type': type || 'application/octet-stream' });
    res.end(fs.readFileSync(file));
});
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
async function until(fn) {
    for (let i = 0; i < 150; i++) { const result = await fn(); if (result) return result; await pause(50); }
    throw new Error('Browser check timed out');
}
(async () => {
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const origin = `http://127.0.0.1:${server.address().port}`;
    const chrome = spawn(process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe', [
        '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
        '--remote-debugging-port=0', `--user-data-dir=${path.join(output, 'chrome-' + Date.now())}`, 'about:blank'
    ], { windowsHide: true, stdio: ['ignore', 'ignore', 'pipe'] });
    let log = '', socket;
    chrome.stderr.on('data', chunk => log += chunk);
    try {
        const wsUrl = await until(() => log.match(/DevTools listening on (ws:\/\/[^\s]+)/)?.[1]);
        const target = await (await fetch('http://' + new URL(wsUrl).host + '/json/new?about:blank', { method: 'PUT' })).json();
        socket = new WebSocket(target.webSocketDebuggerUrl);
        await new Promise(resolve => socket.addEventListener('open', resolve, { once: true }));
        let nextId = 0; const inflight = new Map();
        socket.addEventListener('message', event => {
            const data = JSON.parse(event.data);
            if (data.id) { const call = inflight.get(data.id); inflight.delete(data.id); data.error ? call.reject(new Error(data.error.message)) : call.resolve(data.result); }
        });
        const cdp = (method, params = {}) => new Promise((resolve, reject) => {
            const id = ++nextId; inflight.set(id, { resolve, reject }); socket.send(JSON.stringify({ id, method, params }));
        });
        const evaluate = async expression => {
            const result = await cdp('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
            if (result.exceptionDetails) throw new Error(JSON.stringify(result.exceptionDetails));
            return result.result.value;
        };
        await cdp('Page.enable');
        await cdp('Network.enable');
        await cdp('Network.setBlockedURLs', { urls: ['https://*', 'http://elfsight*'] });
        await cdp('Page.addScriptToEvaluateOnNewDocument', { source: `sessionStorage.setItem('nx_access_token','test'); localStorage.setItem('nx_mobile_workspace_notice_dismissed','1');` });
        const click = selector => evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
        const visible = selector => evaluate(`!!document.querySelector(${JSON.stringify(selector)})?.getClientRects().length`);
        const key = async key => {
            await cdp('Input.dispatchKeyEvent', { type: 'keyDown', key, code: key, text: key === 'Enter' ? '\r' : undefined, windowsVirtualKeyCode: { Escape: 27, ArrowDown: 40, Tab: 9, Enter: 13 }[key] });
            await cdp('Input.dispatchKeyEvent', { type: 'keyUp', key, code: key });
        };
        const open = async () => { await evaluate('document.getElementById("workspaceModeButton").focus()'); await click('#workspaceModeButton'); assert.equal(await evaluate('workspaceModeDialog.open'), true); };
        const apply = async mode => { await open(); await click(`input[name=workspaceMode][value=${mode}]`); await click('.workspace-mode-apply'); };
        const load = async () => {
            await cdp('Page.navigate', { url: origin + '/workspace.html' });
            await until(() => evaluate(`document.readyState === 'complete' && typeof appendIncompleteRecoveryAction === 'function'`));
            await pause(80);
        };
        for (const width of [1440, 375, 320]) {
            await cdp('Emulation.setDeviceMetricsOverride', { width, height: 1000, deviceScaleFactor: 1, mobile: false });
            await load();
            assert.equal(await evaluate('workspaceModeDialog.open'), false);
            assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Cloud');
            assert.equal(await visible('#workspaceModeCloud'), true);
            assert.equal(await visible('#workspaceModeShield'), false);
            assert.equal(await evaluate('[...document.querySelectorAll(".workspace-header-actions > *")].every(e=>!e.getClientRects().length || e.getBoundingClientRect().right <= innerWidth)'), true, 'header fits viewport');
            // Preserve real workspace state, including attachments and saved-project identity.
            await evaluate(`history=[{role:'user',content:'Keep conversation'}]; currentProjectId='fixture-project'; currentProjectTitle='Keep project'; existingCodeState={sources:[{code:'Keep code'}],decisions:[],workingCode:'Keep working code'}; pendingImage={dataUrl:'fixture-image'}; pendingAnalyzerExports=[{name:'fixture.csv'}]; promptInput.value='Keep draft'; appendIncompleteRecoveryAction(messages,'incomplete code');`);
            const state = () => evaluate('JSON.stringify({history,currentProjectId,currentProjectTitle,existingCodeState,pendingImage,pendingAnalyzerExports,draft:promptInput.value,conversation:messages.innerHTML})');
            const before = await state();
            const storage = () => evaluate('JSON.stringify([Object.entries(localStorage),Object.entries(sessionStorage)])');
            const storageBefore = await storage();
            for (const cancel of ['footer button[value=cancel]', '.workspace-mode-close', 'Escape']) {
                await open();
                assert.equal(await evaluate('document.activeElement.value'), 'cloud');
                await click('input[value=private]');
                if (cancel === 'Escape') await key('Escape'); else await click('#workspaceModeDialog ' + cancel);
                assert.equal(await evaluate('workspaceModeDialog.open'), false);
                assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Cloud');
                assert.equal(await evaluate('document.activeElement.id'), 'workspaceModeButton');
            }
            // Native radio arrows and keyboard Apply; focus stays inside the modal.
            await open(); await key('ArrowDown');
            assert.equal(await evaluate('document.querySelector("input[value=private]").checked'), true);
            for (let i = 0; i < 8; i++) { await key('Tab'); assert.equal(await evaluate('workspaceModeDialog.contains(document.activeElement) || document.activeElement === document.body'), true); }
            await evaluate('document.querySelector(".workspace-mode-apply").focus()');
            // Seed open panels to verify mode application closes them without clearing content.
            await evaluate('projectsModal.hidden=false; codeWorkspaceModal.hidden=false; document.body.classList.add("modal-open")');
            const count = requests.length;
            await key('Enter');
            assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Private');
            assert.equal(await visible('#workspaceModeShield'), true);
            assert.equal(await visible('#workspaceModeCloud'), false);
            assert.equal(await visible('#projectsButton'), false);
            assert.equal(await visible('#codeViewButton'), false);
            assert.equal(await visible('.incomplete-recovery-button'), false);
            assert.equal(await evaluate('projectsModal.hidden && codeWorkspaceModal.hidden && !document.body.classList.contains("modal-open")'), true);
            assert.equal(await state(), before);
            assert.equal(await storage(), storageBefore);
            assert.equal(requests.length, count, 'mode change sends no requests');
            for (const cancel of ['footer button[value=cancel]', '.workspace-mode-close', 'Escape']) {
                await open(); await click('input[value=cloud]');
                if (cancel === 'Escape') await key('Escape'); else await click('#workspaceModeDialog ' + cancel);
                assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Private');
                assert.equal(await evaluate('document.activeElement.id'), 'workspaceModeButton');
            }
            assert.equal(await evaluate('privateWorkspaceNotice.parentElement === messages.parentElement && !messages.contains(privateWorkspaceNotice)'), true);
            // Dynamically created controls are hidden before another mode change.
            await evaluate('appendIncompleteRecoveryAction(messages,"new incomplete code"); codeViewButton.disabled=true; projectsButton.hidden=true');
            assert.equal(await evaluate('[...document.querySelectorAll(".incomplete-recovery-button")].every(b=>!b.getClientRects().length)'), true);
            for (const theme of ['dark', 'light']) {
                await evaluate(`document.documentElement.dataset.theme=${JSON.stringify(theme)}`);
                const workspaceShot = await cdp('Page.captureScreenshot');
                fs.writeFileSync(path.join(output, `workspace-${width}-${theme}.png`), Buffer.from(workspaceShot.data, 'base64'));
                if (width > 800) {
                    assert.equal(await evaluate('messages.getBoundingClientRect().height > 100 && messages.getBoundingClientRect().top >= privateWorkspaceNotice.getBoundingClientRect().bottom'), true, 'notice leaves a scrolling conversation area');
                    const top = await evaluate('privateWorkspaceNotice.getBoundingClientRect().top');
                    await evaluate('messages.scrollTop=messages.scrollHeight');
                    assert.equal(await evaluate('privateWorkspaceNotice.getBoundingClientRect().top'), top);
                }
                await open();
                assert.equal(await evaluate('workspaceModeDialog.getBoundingClientRect().width <= innerWidth && workspaceModeDialog.getBoundingClientRect().right <= innerWidth'), true);
                const link = await evaluate('({href:document.querySelector("#workspaceModeNote a").href,target:document.querySelector("#workspaceModeNote a").target,rel:document.querySelector("#workspaceModeNote a").rel})');
                assert.deepEqual(link, { href: 'https://help.clickalgo.com/ninjatrader-xen/cloud-and-privacy-modes/', target: '_blank', rel: 'noopener noreferrer' });
                const shot = await cdp('Page.captureScreenshot');
                fs.writeFileSync(path.join(output, `mode-${width}-${theme}.png`), Buffer.from(shot.data, 'base64'));
                await key('Escape');
                assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Private');
            }
            await apply('cloud');
            assert.equal(await visible('#workspaceModeCloud'), true);
            assert.equal(await visible('#workspaceModeShield'), false);
            assert.equal(await visible('#privateWorkspaceNotice'), false);
            assert.equal(await visible('#projectsButton'), false, 'pre-existing hidden rule survives');
            assert.equal(await evaluate('codeViewButton.disabled'), true);
            assert.equal(await visible('.incomplete-recovery-button'), true);
            await evaluate('projectsButton.hidden=false; codeViewButton.disabled=false');
            await apply('private'); await apply('cloud');
            assert.equal(await visible('#projectsButton'), true);
            assert.equal(await evaluate('codeViewButton.disabled'), false);
            assert.equal(await evaluate('projectsModal.hidden && codeWorkspaceModal.hidden'), true);
            await apply('private'); await load();
            assert.equal(await evaluate('workspaceModeLabel.textContent'), 'Cloud');
            assert.equal(await evaluate('workspaceModeDialog.open'), false);
        }
        console.log('PASS: cancellation/close/Escape, native radio keyboard/focus, icons, panel closure, dynamic snapshot controls, visibility/disabled restoration, content/storage preservation, no mode requests, reload defaults, 1440/375/320px and dark/light themes. Screenshots: obj/mode-checks.');
    } finally { socket?.close(); chrome.kill(); server.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });


