// Run with Node 24+: isolated static server and headless Chrome; all Stripe responses are mocked.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { spawn } = require('node:child_process');
const root = path.resolve(__dirname, '..');
const output = path.join(root, 'obj/revolut-checks/browser');
fs.mkdirSync(output, { recursive: true });
let responseMode = 'error', requests = [], pending = null, unexpected = [], confirmations = [];
const server = http.createServer((req, res) => {
    const url = new URL(req.url, 'http://localhost');
    if (url.pathname === '/api/auth/login') {
        req.resume(); req.on('end',()=>{res.writeHead(200,{'Content-Type':'application/json'}); res.end(JSON.stringify({token:'mock-nx-token',platformId:2}));}); return;
    }
    if (url.pathname === '/workspace.html') { res.end('<title>Mock signed-in workspace destination</title>'); return; }
    if (/^\/api\/revolut\/topups\/[0-9a-f-]+\/confirm$/.test(url.pathname)) {
        confirmations.push({path:url.pathname,authorization:req.headers.authorization});
        res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify({state:'pending',confirmed:false,amountGbp:5,sandbox:true}));return;
    }
    if (url.pathname === '/api/payments/create-checkout') {
        let body = '';
        req.on('data', chunk => body += chunk);
        req.on('end', () => {
            requests.push({ mode: responseMode, method: req.method, headers: req.headers, body: JSON.parse(body) });
            const reply = () => {
                if (responseMode === 'network-error') { res.destroy(); return; }
                res.writeHead(responseMode === 'unauthorized' ? 401 : responseMode === 'error' ? 503 : 200, { 'Content-Type': 'application/json' });
                res.end(responseMode === 'malformed' ? 'invalid json' : JSON.stringify(responseMode === 'success' ? { url: '/mock-checkout' } : responseMode === 'missing-url' ? {} : { message: 'Mock checkout unavailable' }));
            };
            if (responseMode === 'loading') pending = reply;
            else reply();
        });
        return;
    }
    if (url.pathname === '/api/revolut/quote') {
        let body=''; req.on('data', chunk=>body+=chunk); req.on('end',()=>{
            const data=JSON.parse(body); res.writeHead(200,{'Content-Type':'application/json'});
            res.end(JSON.stringify({available:true,sandbox:true,publicKey:'mock-public',quoteId:'11111111-2222-3333-4444-555555555555',
                quote:{country:data.country,amountGbp:data.amountGbp,vatRate:0,vatGbp:0,totalGbp:data.amountGbp}}));
        }); return;
    }
    if (url.pathname.startsWith('/api/')) { unexpected.push(url.pathname); res.writeHead(500); res.end(); return; }
    if (url.pathname === '/mock-checkout') { res.end('<title>Mock checkout destination</title>'); return; }
    const file = path.resolve(root, 'wwwroot', '.' + decodeURIComponent(url.pathname));
    if (!file.startsWith(path.join(root, 'wwwroot') + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) { res.writeHead(404); res.end(); return; }
    const type = { '.html':'text/html; charset=utf-8', '.js':'text/javascript; charset=utf-8', '.css':'text/css', '.svg':'image/svg+xml', '.woff2':'font/woff2' }[path.extname(file)] || 'application/octet-stream';
    res.writeHead(200, { 'Content-Type':type, 'Cache-Control':'no-store' }); res.end(fs.readFileSync(file));
});
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
async function until(fn) { for (let i=0;i<100;i++) { const result = await fn(); if(result) return result; await pause(50); } throw new Error('Timed out'); }
(async () => {
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const origin = `http://127.0.0.1:${server.address().port}`;
    const chromePath = process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
    const profile = path.join(output, `chrome-${Date.now()}`);
    const chrome = spawn(chromePath, ['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'], { windowsHide:true, stdio:['ignore','ignore','pipe'] });
    let log = ''; chrome.stderr.on('data', chunk => log += chunk);
    let socket;
    try {
        const wsUrl = await until(() => log.match(/DevTools listening on (ws:\/\/[^\s]+)/)?.[1]);
        const devtoolsOrigin = 'http://' + new URL(wsUrl).host;
        const target = await (await fetch(devtoolsOrigin + '/json/new?about:blank', { method:'PUT' })).json();
        socket = new WebSocket(target.webSocketDebuggerUrl);
        await new Promise(resolve => socket.addEventListener('open', resolve, { once:true }));
        let nextId = 0; const inflight = new Map();
        socket.addEventListener('message', event => { const data = JSON.parse(event.data); if(data.id) { const call=inflight.get(data.id); inflight.delete(data.id); data.error ? call.reject(new Error(data.error.message)) : call.resolve(data.result); } });
        const cdp = (method, params={}) => new Promise((resolve,reject) => { const id=++nextId; inflight.set(id,{resolve,reject}); socket.send(JSON.stringify({id,method,params})); });
        const evaluate = async expression => { const result = await cdp('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true}); if(result.exceptionDetails) throw new Error(JSON.stringify(result.exceptionDetails)); return result.result.value; };
        await cdp('Page.enable');
        await cdp('Fetch.enable',{patterns:[{urlPattern:'*merchant.revolut.com/embed.js',requestStage:'Request'}]});
        socket.addEventListener('message',event=>{
            const data=JSON.parse(event.data);
            if(data.method==='Fetch.requestPaused') {
                const mock='window.RevolutCheckout={embeddedCheckout:async(options)=>{const label=document.createElement("p"); label.textContent="Mock embedded widget — no payment available in this test"; options.target.appendChild(label); return {destroy(){options.target.replaceChildren();}};}};';
                cdp('Fetch.fulfillRequest',{requestId:data.params.requestId,responseCode:200,responseHeaders:[{name:'Content-Type',value:'text/javascript'}],body:Buffer.from(mock).toString('base64')});
            }
        });
        const goto = async route => { await cdp('Page.navigate',{url:origin+route}); await until(() => evaluate(`(location.href === ${JSON.stringify(origin+route)} || location.pathname === "/login.html") && document.readyState === 'complete'`)); };
        const click = id => evaluate(`document.getElementById(${JSON.stringify(id)}).click()`);
        const screenshot = async name => { const shot = await cdp('Page.captureScreenshot',{captureBeyondViewport:true}); fs.writeFileSync(path.join(output,name+'.png'),Buffer.from(shot.data,'base64')); };
        await goto('/topup.html');
        await until(() => evaluate('location.pathname === "/login.html"'));
        assert.equal(await evaluate('location.search'), '');
        // Exercise the real NinjaTrader login JavaScript and its own session key.
        await evaluate('document.getElementById("loginForm").email.value="fixture@example.com"; document.getElementById("loginForm").password.value="mock-password"; document.getElementById("loginForm").requestSubmit()');
        await until(()=>evaluate('location.pathname === "/workspace.html" && document.readyState === "complete"'));
        assert.equal(await evaluate('sessionStorage.getItem("nx_access_token")'),'mock-nx-token');
        for (const amount of [1,5,10,15,25]) {
            await goto('/topup.html?amount='+amount);
            assert.equal(await evaluate('document.querySelector(".selected").dataset.amount'),String(amount));
            await click('revolutButton');
            await until(() => evaluate('location.pathname === "/revolut-checkout.html" && document.readyState === "complete"'));
            assert.equal(await evaluate('document.getElementById("creditAmount").textContent'),`£${amount}.00`);
            await click('backLink');
            await until(() => evaluate('location.pathname === "/topup.html" && document.readyState === "complete"'));
            assert.equal(await evaluate('document.querySelector(".selected").dataset.amount'),String(amount));
        }
        for (const query of ['', '?amount=2', '?amount=-5', '?amount=abc', '?amount=5.0', '?amount=5&amount=10', '?amount=']) {
            await goto('/topup.html'+query);
            assert.equal(await evaluate('document.querySelector(".selected").dataset.amount'),'5');
            await goto('/revolut-checkout.html'+query);
            assert.equal(await evaluate('document.getElementById("amountError").hidden'),false);
            assert.equal(await evaluate('document.getElementById("billingCountry").disabled'),true);
            assert.equal(await evaluate('document.getElementById("paymentPanel").hidden'),true);
        }
        await goto('/revolut-checkout.html?amount=15');
        await evaluate('sessionStorage.removeItem("nx_access_token")');
        await cdp('Page.reload');
        await until(() => evaluate('location.pathname === "/login.html" && document.readyState === "complete"'));
        assert.equal(await evaluate('location.search'),'');
        await goto('/revolut-complete.html?topup=11111111-2222-3333-4444-555555555555');
        assert.equal(await evaluate('document.getElementById("signInLink").hidden'),false);
        await click('signInLink');
        await until(()=>evaluate('location.pathname === "/login.html" && document.readyState === "complete"'));
        await evaluate('document.getElementById("loginForm").email.value="fixture@example.com"; document.getElementById("loginForm").password.value="mock-password"; document.getElementById("loginForm").requestSubmit()');
        await until(()=>evaluate('location.pathname === "/workspace.html" && document.readyState === "complete"'));
        await evaluate('history.back()');
        await until(()=>evaluate('location.pathname === "/revolut-complete.html" && document.readyState === "complete"'));
        await until(()=>confirmations.length>0);
        assert.equal(confirmations[0].authorization,'Bearer mock-nx-token');
        assert.equal(await evaluate('new URLSearchParams(location.search).get("topup")'),'11111111-2222-3333-4444-555555555555');
        assert.equal(await evaluate('document.getElementById("statusHeading").textContent'),'Awaiting payment confirmation');
        await goto('/topup.html?cancelled=1');
        assert.match(await evaluate('document.getElementById("topupMessage").textContent'),/cancelled/);
        await evaluate('document.querySelector(".amount-button:last-child").click()');
        assert.equal(await evaluate('document.querySelector(".selected").getAttribute("aria-pressed")'),'true');
        responseMode='loading'; await click('checkoutButton');
        await until(() => pending);
        assert.equal(await evaluate('document.getElementById("checkoutButton").textContent'),'Opening Stripe…');
        assert.equal(await evaluate('document.getElementById("revolutButton").disabled'),true);
        await click('checkoutButton'); await click('revolutButton'); assert.equal(requests.length,1);
        assert.equal(requests[0].method,'POST'); assert.equal(requests[0].headers.authorization,'Bearer mock-nx-token');
        assert.equal(requests[0].headers['content-type'],'application/json'); assert.deepEqual(requests[0].body,{amountGbp:25});
        responseMode='error'; pending(); pending=null;
        await until(() => evaluate('!document.getElementById("checkoutButton").disabled'));
        assert.equal(await evaluate('document.getElementById("checkoutButton").textContent'),'Pay with Stripe');
        assert.equal(await evaluate('document.getElementById("revolutButton").disabled'),false);
        assert.match(await evaluate('document.getElementById("topupMessage").textContent'),/Mock checkout unavailable/);
        for (const mode of ['malformed','missing-url','network-error']) {
            responseMode=mode; await click('checkoutButton');
            await until(() => evaluate('!document.getElementById("checkoutButton").disabled'));
            assert.equal(await evaluate('document.getElementById("topupMessage").classList.contains("error")'),true);
        }
        responseMode='success'; await click('checkoutButton');
        await until(() => evaluate('location.pathname === "/mock-checkout"'));
        await goto('/topup.html'); responseMode='unauthorized'; await click('checkoutButton');
        await until(() => evaluate('location.pathname === "/login.html"'));
        assert.equal(await evaluate('sessionStorage.getItem("nx_access_token")'),null);
        await evaluate('sessionStorage.setItem("nx_access_token","mock-nx-token")');
        for (const width of [1280,375,320]) {
            await cdp('Emulation.setDeviceMetricsOverride',{width,height:900,deviceScaleFactor:1,mobile:false});
            await goto('/topup.html');
            const rects = await evaluate('[...document.querySelectorAll(".payment-actions button")].map(b=>{const r=b.getBoundingClientRect();return {width:r.width,height:r.height,top:r.top};})');
            assert.equal(rects[0].width,rects[1].width); assert.equal(rects[0].height,rects[1].height);
            if(width>520) assert.equal(rects[0].top,rects[1].top);
            assert.equal(await evaluate('document.documentElement.scrollWidth <= innerWidth'),true);
            await screenshot(`topup-${width}`);
            await goto('/revolut-checkout.html?amount=15');
            assert.equal(await evaluate('document.documentElement.scrollWidth <= innerWidth'),true);
            await screenshot(`country-${width}`);
            await evaluate('document.getElementById("billingCountry").value="GB"; document.getElementById("billingCountry").dispatchEvent(new Event("change"))');
            await until(()=>evaluate('document.activeElement.id === \"selectedCountry\" && document.getElementById(\"revolutWidget\").childNodes.length > 0'));
            assert.equal(await evaluate('getComputedStyle(document.getElementById("paymentPanel")).backgroundColor'),'rgb(24, 24, 24)');


            assert.match(await evaluate('document.querySelector(".order-summary").textContent'),/£0.00[\s\S]*£15.00/);
            assert.equal(await evaluate('document.documentElement.scrollWidth <= innerWidth'),true);
            await screenshot(`preview-${width}`);
            await evaluate('document.getElementById("backLink").focus()');
            assert.equal(await evaluate('document.getElementById("changeBilling")'),null);
            assert.equal(await evaluate('document.activeElement.id'),'backLink');
            await cdp('Input.dispatchKeyEvent',{type:'keyDown',key:'Enter',code:'Enter',text:'\r',windowsVirtualKeyCode:13});
            await cdp('Input.dispatchKeyEvent',{type:'keyUp',key:'Enter',code:'Enter',windowsVirtualKeyCode:13});
            await until(() => evaluate('location.pathname === "/topup.html" && document.readyState === "complete"'));
            assert.equal(await evaluate('new URLSearchParams(location.search).get("amount")'),'15');
            assert.equal(await evaluate('document.querySelector(".selected").dataset.amount'),'15');

        }
        assert.deepEqual(unexpected,[]);
        assert.equal(requests.filter(request => request.mode !== 'network-error').length,5);
        assert.ok(requests.some(request => request.mode === 'network-error'));
        console.log('PASS: amounts, round trips, invalid inputs, authentication, cancellation, mocked Stripe payload/loading/duplicate guard/errors/401/success navigation, embedded SDK mock, keyboard focus, repeat country, real login JavaScript with mock responses, payment reference retained through browser Back, and 1280/375/320px layouts.');
        console.log('Screenshots: '+output);
    } finally { if(socket) socket.close(); chrome.kill(); server.close(); }
})().catch(error => { console.error(error); process.exitCode=1; server.close(); });
