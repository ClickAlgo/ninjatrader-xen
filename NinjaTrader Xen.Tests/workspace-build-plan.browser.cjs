const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { spawn } = require('node:child_process');
const root = path.resolve(__dirname, '..');
const output = path.join(root, 'obj/build-plan-checks');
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
        const load = async () => {
            await cdp('Page.navigate', { url: origin + '/workspace.html' });
            await until(() => evaluate(`document.readyState === 'complete' && typeof appendIncompleteRecoveryAction === 'function'`));
            await pause(80);
        };
        const fixture = {
            prompts: [
                { title: 'Minimal Grid Strategy', prompt: 'Build a strategy. ' + 'Requirements. '.repeat(60) },
                { title: 'Add risk', prompt: 'Add risk settings.' }
            ]
        };
        const source = '### Overview\nBuild the strategy.\n\n```csharp\nnamespace NinjaTrader.NinjaScript.Strategies { public class Grid : Strategy {\n' + 'public void Example() {}\n'.repeat(100) + '} }\n```';
        const geometry = () => evaluate(`({
            windowY: scrollY,
            headerTop: document.querySelector('.workspace-header').getBoundingClientRect().top,
            toolbarTop: document.querySelector('.chat-toolbar').getBoundingClientRect().top,
            composerBottom: chatForm.getBoundingClientRect().bottom,
            messagesBottom: messages.getBoundingClientRect().bottom,
            planTop: activeBuildPlanPanel.getBoundingClientRect().top,
            viewport: innerHeight
        })`);
        for (const [width, height] of [[1718, 1240], [1440, 900], [1024, 768]]) {
            await cdp('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
            await load();
            // Reproduce page overflow from content outside the fixed-height workspace.
            // overflow:hidden blocks wheel scrolling, but previously did not stop scrollIntoView.
            await evaluate(`const extra=document.createElement('div');extra.style.height='140px';document.body.appendChild(extra);saveBuildPlan(${JSON.stringify(fixture)},'build-strategy','Grid');`);
            for (const [theme, model] of ['dark', 'light'].flatMap(theme => ['gemini-4-hydrogen', 'gpt-6.2-sol', 'claude-opus-5-5'].map(model => [theme, model]))) {
                await evaluate(`document.documentElement.dataset.theme=${JSON.stringify(theme)};modelSelect.value=${JSON.stringify(model)};loadBuildPlanPrompt(0);`);
                await pause(450);
                assert.equal(await evaluate('modelSelect.value'), model);
                let layout = await geometry();
                assert.equal(layout.windowY, 0, 'loading a plan must not scroll the desktop page');
                assert.equal(layout.headerTop, 0, 'top account controls remain visible');
                assert.ok(layout.toolbarTop >= 58, 'model selector and workspace buttons remain visible');
                assert.ok(Math.abs(layout.viewport - layout.composerBottom - 18) < 2, 'no gap below composer');
                assert.ok(layout.messagesBottom <= layout.planTop + 1, 'conversation stays above plan bar');
                assert.equal(await evaluate('document.activeElement===promptInput'), true, 'loaded prompt retains input focus');
                assert.equal(await evaluate('promptInput.value===getBuildPlan().prompts[0].prompt'), true);
                await evaluate(`{ const message=addMessage('assistant',${JSON.stringify(source)});renderStructuredResponse(message.querySelector('.message-content'),${JSON.stringify(source)});const plan=getBuildPlan();plan.stepStatus='response-ready';updateBuildPlan(plan);promptInput.value='';updateClearInputButton(); }`);
                await pause(450);
                assert.equal(await evaluate('!!messages.querySelector(".code-block pre") && messages.querySelector(".code-block pre").scrollHeight>600'),true,'long formatted code is rendered in a scrollable code panel');
                layout = await geometry();
                assert.equal(layout.headerTop, 0, 'rendering long code preserves toolbar position');
                assert.ok(Math.abs(layout.viewport - layout.composerBottom - 18) < 2, 'rendering leaves no bottom gap');
                await evaluate('loadBuildPlanPrompt(1)');
                await pause(450);
                assert.equal((await geometry()).windowY, 0, 'advancing the plan must not scroll the desktop page');
                const shot=await cdp('Page.captureScreenshot');
                fs.writeFileSync(path.join(output, `build-plan-${width}-${theme}-${model}.png`),Buffer.from(shot.data,'base64'));
            }
        }
        await cdp('Emulation.setDeviceMetricsOverride', { width: 375, height: 900, deviceScaleFactor: 1, mobile: false });
        await load();
        await evaluate(`saveBuildPlan(${JSON.stringify(fixture)},'build-strategy','Grid');loadBuildPlanPrompt(0);`);
        await pause(600);
        assert.equal(await evaluate('document.activeElement===promptInput'),true);
        assert.equal(await evaluate('promptInput.getBoundingClientRect().top>=0 && promptInput.getBoundingClientRect().bottom<=innerHeight'),true,'mobile plan loading brings the input into view');
        console.log('PASS: Build Plan load, long code rendering, next prompt, toolbar visibility and bottom alignment at 1718/1440/1024px in both themes; Gemini/OpenAI/Claude selections; mobile input remains reachable.');
    } finally { socket?.close(); chrome.kill(); server.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
