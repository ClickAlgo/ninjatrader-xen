const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { spawn } = require('node:child_process');
const root = path.resolve(process.argv[2]);
const edition=path.basename(root);
const ctrader=edition==='cTrader CodePilot';
const meta=edition==='MetaTrader Xen';
const output = path.resolve(__dirname,'../obj/cross-platform-plan',edition);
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
        await cdp('Page.addScriptToEvaluateOnNewDocument', { source: `sessionStorage.setItem('mtx_access_token','test');sessionStorage.setItem('tvx_access_token','test');localStorage.setItem('cp_token','test');window.marked={parse:t=>t,setOptions:()=>{}};window.DOMPurify={sanitize:t=>t};window.hljs={highlightElement:()=>{},highlight:t=>({value:t}),configure:()=>{}};` });
        const fixture={task:ctrader?'build-cbot':meta?'build-ea':'build-strategy',originalPrompt:'Grid strategy',currentIndex:0,stepStatus:'ready',completed:false,prompts:[{title:'Baseline',prompt:'Build a baseline. '+ 'Requirements. '.repeat(60)},{title:'Add risk',prompt:'Add risk settings.'}]};
        if(ctrader) await cdp('Page.addScriptToEvaluateOnNewDocument',{source:`localStorage.setItem('xen_active_build_plan_v1',${JSON.stringify(JSON.stringify(fixture))});`});
        const load=async()=>{
            await cdp('Page.navigate',{url:origin+(ctrader?'/ctrader/index.html':'/workspace.html')});
            await until(()=>evaluate(ctrader?'!!window.promptQuality':'typeof loadBuildPlanPrompt==="function"'));
            await pause(150);
        };
        const run=async()=>{
            if(ctrader) await evaluate(`sendMessage=async()=>{};promptInput.disabled=false;document.querySelector('[data-plan-action="primary"]').click()`);
            else if(meta) await evaluate(`activeBuildPlan=${JSON.stringify(fixture)};loadBuildPlanPrompt()`);
            else await evaluate(`saveBuildPlan(${JSON.stringify(fixture)});renderActiveBuildPlan();loadBuildPlanPrompt(0)`);
        };
        const geometry=()=>evaluate(`(()=>{
            const header=document.querySelector(${JSON.stringify(ctrader?'.top-bar':meta?'.topbar':'.workspace-header')});
            const footer=document.querySelector(${JSON.stringify(ctrader?'#input-area':meta?'.composer-stack':'#chatForm')});
            const input=document.querySelector(${JSON.stringify(ctrader?'#prompt':'#promptInput')});
            return {windowY:scrollY,headerTop:header.getBoundingClientRect().top,footerBottom:footer.getBoundingClientRect().bottom,inputTop:input.getBoundingClientRect().top,inputBottom:input.getBoundingClientRect().bottom,viewport:innerHeight,height:document.documentElement.scrollHeight,focus:document.activeElement===input};
        })()`);
        for(const [width,height,theme] of [[1440,900,'dark'],[1440,900,'light'],[1024,768,'dark'],[1024,768,'light'],[375,900,'dark']]){
            await cdp('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
            await load();
            await evaluate(ctrader?`document.body.classList.toggle('light',${JSON.stringify(theme==='light')});document.getElementById('theme-link').href='/css/${theme}.css'`:`document.documentElement.dataset.theme=${JSON.stringify(theme)}`);
            await pause(100);
            await evaluate(`{const extra=document.createElement('div');extra.style.height='140px';document.body.appendChild(extra);}`);
            const baseline=await geometry();
            await run();await pause(600);
            const layout=await geometry();

            if(width>800){assert.equal(layout.headerTop,baseline.headerTop,'plan keeps header visible');assert.ok(Math.abs(layout.footerBottom-baseline.footerBottom)<2,'composer remains at its original bottom position');}else{assert.ok(layout.inputTop>=0 && layout.inputBottom<=height,'mobile input remains visible');}assert.equal(layout.focus,true);
            await evaluate(ctrader?`{const message=document.createElement('div');message.className='message bot';const code=document.createElement('pre');code.textContent='public class Strategy {}\\n'.repeat(100);message.appendChild(code);chatDiv.appendChild(message);scrollToEnd(true);}`:`appendMessage('assistant', 'Long strategy response. '.repeat(500))`);
            await pause(600);
            const response=await geometry();

            if(width>800){assert.equal(response.headerTop,baseline.headerTop);assert.ok(Math.abs(response.footerBottom-baseline.footerBottom)<2,'long response keeps composer aligned');}
            await evaluate(ctrader?`{const attempt=window.promptQuality.markPromptSent(promptInput.value);window.promptQuality.markResponseComplete(attempt,true);window.promptQuality.markBuildSucceeded(attempt);document.querySelector('[data-plan-action=primary]').click();}`:meta?'activeBuildPlan.currentIndex=1;loadBuildPlanPrompt()':'loadBuildPlanPrompt(1)');
            await pause(600);
            const advanced=await geometry();
            assert.equal(await evaluate('promptInput.value'),fixture.prompts[1].prompt,'next step loads correctly');
            if(width>800){assert.equal(advanced.headerTop,baseline.headerTop);assert.ok(Math.abs(advanced.footerBottom-baseline.footerBottom)<2,'advancing plan preserves bottom alignment');}else{assert.ok(advanced.inputTop>=0 && advanced.inputBottom<=height);}
            const shot=await cdp('Page.captureScreenshot');fs.writeFileSync(path.join(output,`${width}-${theme}.png`),Buffer.from(shot.data,'base64'));
        }
        console.log('PASS:',edition,'plan load, long responses and next step at 1440/1024px in both themes and 375px mobile; no live API calls.');
    } finally { socket?.close(); chrome.kill(); server.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
