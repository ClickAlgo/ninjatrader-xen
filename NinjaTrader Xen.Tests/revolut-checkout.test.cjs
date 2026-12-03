const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const reference = '11111111-2222-3333-4444-555555555555';
const source = fs.readFileSync(path.join(__dirname, '../wwwroot/js/revolut-checkout.js'), 'utf8');
const tick = () => new Promise(resolve => setImmediate(resolve));
function checkout({ sandbox = false, available = true, search = '?amount=5', token = 'mock-nx-token', failSdk = false, fetchQuote, fetchOrder, mountDelay } = {}) {
    const elements = {}, requests = [], scripts = [], mounts = [], navigations = [], events = {};
    let destroyed = 0;
    const element = () => ({ value:'', hidden:true, disabled:false, textContent:'', events:{}, children:[],
        addEventListener(type, cb) { this.events[type] = cb; }, setAttribute() {}, add() {}, remove() {},
        focus() { this.focused = true; }, replaceChildren(...children) { this.children = children; } });
    const get = id => elements[id] ||= element();
    const sdk = { embeddedCheckout: async options => { mounts.push(options); if(mountDelay) await mountDelay(); return { destroy() { destroyed++; } }; } };
    vm.runInNewContext(source, {
        URLSearchParams, Intl, encodeURIComponent, setTimeout, clearTimeout, Error, Option: function() {},
        window: { RevolutCheckout:sdk, addEventListener(type, cb) { events[type] = cb; } },
        document: { getElementById:get, createElement:element, head: { appendChild(script) {
            scripts.push(script); queueMicrotask(() => failSdk ? script.onerror() : script.onload());
        } } },
        sessionStorage: { getItem:key => key === 'nx_access_token' ? token : null, removeItem() { token = null; } },
        location: { search, assign:url => navigations.push(url), replace:url => navigations.push(url) },
        fetch: async (url, options) => {
            const body = JSON.parse(options.body); requests.push({url, body, options});
            if(url.endsWith('/quote')) return fetchQuote ? fetchQuote(body) : { ok:true, status:200, json:async () => ({ available, sandbox,
                quoteId:reference, publicKey:available ? 'mock-public-key' : null, message:'Revolut payments are disabled. Please use Stripe.',
                quote: { country:body.country, vatRate:body.country === 'RO' ? 21 : 0, vatGbp:body.country === 'RO' ? 1.05 : 0, totalGbp:body.country === 'RO' ? 6.05 : 5 }
            }) };
            return fetchOrder ? fetchOrder(body) : { ok:true, status:200, json:async () => ({token:'mock-order-token',reference}) };
        }
    });
    return {get,requests,scripts,mounts,navigations,events,get destroyed(){return destroyed;},async country(value) { get('billingCountry').value=value; await get('billingCountry').events.change(); }};
}
test('NinjaTrader auth, public token, explicit environment and server totals configure the widget', async () => {
    for(const sandbox of [true,false]) {
        const page=checkout({sandbox}); await page.country('RO'); const options=page.mounts[0];
        assert.equal(options.publicToken,'mock-public-key'); assert.equal(options.mode,sandbox?'sandbox':'prod');
        assert.equal(page.scripts[0].src,`https://${sandbox?'sandbox-':''}merchant.revolut.com/embed.js`);
        assert.equal(Object.hasOwn(options,'billingAddress'),false);
        assert.equal(page.get('vatAmount').textContent,'£1.05'); assert.equal(page.get('totalAmount').textContent,'£6.05');
        assert.equal(page.get('selectedCountry').textContent,'Use the same billing country in the payment address below.');
        assert.equal(page.get('billingPanel').hidden,true); assert.equal(page.get('paymentPanel').hidden,false);
        assert.equal(page.get('selectedCountry').focused,true); assert.equal(page.get('sandboxNotice').hidden,!sandbox);
        assert.equal(page.requests[0].options.headers.Authorization,'Bearer mock-nx-token');
    }
});
test('simultaneous create callbacks share one request and retries reuse the same order',async()=>{
    const page=checkout(); await page.country('GB'); const widget=page.mounts[0];
    const result=await Promise.all([widget.createOrder(),widget.createOrder()]);
    assert.equal(result[0].publicId,'mock-order-token'); assert.equal(page.requests.length,2);
    assert.equal(page.requests[1].body.quoteId,reference); assert.equal(page.requests[1].body.expectedTotalGbp,5);
    widget.onError({error:{message:'private provider body'}}); await widget.createOrder(); assert.equal(page.requests.length,2);
    widget.onSuccess({orderId:'forged-browser-value'}); assert.equal(page.navigations[0],'/revolut-complete.html?topup='+reference);
    assert.ok(page.requests.every(request=>!request.url.includes('confirm')));
});
test('lost order response retries retain quote reference and expired quotes show useful recovery',async()=>{
    let calls=0;
    const page=checkout({fetchOrder:()=>++calls===1 ? Promise.reject(new Error('Network failed')) : {ok:true,status:200,json:async()=>({token:'recovered',reference})}});
    await page.country('GB'); await assert.rejects(page.mounts[0].createOrder(),/Network failed/);
    assert.equal((await page.mounts[0].createOrder()).publicId,'recovered');
    assert.equal(page.requests[1].body.quoteId,page.requests[2].body.quoteId);
    const expired=checkout({fetchOrder:()=>({ok:false,status:409,json:async()=>({message:'Your quote expired. Change your billing country.'})})});
    await expired.country('GB'); await assert.rejects(expired.mounts[0].createOrder(),/quote expired/);
});
test('the existing back link retains the selected amount without a redundant country button',async()=>{
    for(const amount of [1,5,10,15,25]) {
        const page=checkout({search:'?amount='+amount});
        assert.equal(page.get('backLink').href,'/topup.html?amount='+amount);
        assert.ok(!source.includes('changeBilling'));
        assert.ok(!fs.readFileSync(path.join(__dirname,'../wwwroot/revolut-checkout.html'),'utf8').includes('id="changeBilling"'));
    }
    const page=checkout(); await page.country('RO'); const old=page.mounts[0]; await old.createOrder();
    assert.equal(page.get('availability').hidden,true);
    assert.ok(!page.get('availability').textContent.includes('Processing payment'));
    page.events.pagehide(); assert.equal(page.destroyed,1);
    old.onSuccess(); old.onError(); old.onCancel(); assert.equal(page.navigations.length,0);
    await assert.rejects(old.createOrder(),/country has changed/);
});
test('leaving during order creation cannot revive the old checkout',async()=>{
    let finish; const page=checkout({fetchOrder:()=>new Promise(resolve=>finish=resolve)});
    await page.country('RO'); const old=page.mounts[0]; const creating=old.createOrder();
    assert.equal(page.get('backLink').href,'/topup.html?amount=5');
    page.events.pagehide();
    finish({ok:true,status:200,json:async()=>({token:'old-order-token',reference})});
    await assert.rejects(creating,/Unable to use this checkout/);
    old.onSuccess(); assert.equal(page.navigations.length,0);
});
test('late quotes and late mounts cannot control a newer country selection',async()=>{
    let resolveQuote;
    const page=checkout({fetchQuote:body=>body.country==='RO'?new Promise(resolve=>resolveQuote=resolve):{ok:true,json:async()=>({available:false,quote:{country:'GB',vatRate:0,vatGbp:0,totalGbp:5}})}});
    const first=page.country('RO'); await page.country('GB');
    resolveQuote({ok:true,json:async()=>({available:true,quote:{country:'RO',vatRate:21,vatGbp:1.05,totalGbp:6.05}})}); await first;
    assert.equal(page.get('totalAmount').textContent,'£5.00'); assert.equal(page.mounts.length,0);
    let resolveMount; const late=checkout({mountDelay:()=>new Promise(resolve=>resolveMount=resolve)});
    const mounting=late.country('GB'); await tick(); late.events.pagehide(); resolveMount(); await mounting;
    assert.equal(late.destroyed,1); assert.equal(late.get('paymentPanel').hidden,true);
});
test('disabled or missing configuration never loads the SDK or creates an order',async()=>{
    const page=checkout({available:false}); await page.country('RO');
    assert.equal(page.scripts.length,0); assert.equal(page.requests.length,1);
    assert.equal(page.get('connectionNotice').hidden,false); assert.match(page.get('connectionNotice').textContent,/disabled/);
});
test('SDK failure and quote failure leave useful retry controls',async()=>{
    const page=checkout({failSdk:true}); await page.country('GB');
    assert.match(page.get('paymentError').textContent,/Unable to load Revolut/);
    let attempts=0;
    const retry=checkout({fetchQuote:()=>++attempts===1?{ok:false,status:503,json:async()=>({message:'Please retry'})}:{ok:true,json:async()=>({available:false,quote:{country:'GB',vatRate:0,vatGbp:0,totalGbp:5}})}});
    await retry.country('GB'); assert.equal(retry.get('retryQuote').hidden,false);
    await retry.get('retryQuote').events.click(); assert.equal(attempts,2); assert.equal(retry.get('totalAmount').textContent,'£5.00');
});
test('raw server errors and provider details are not shown; own configuration messages survive SDK callbacks',async()=>{
    for(const data of [{error:'SERVER_ERROR',detail:'private SQL connection'},{message:'Payments:Description is missing or blank.'}]) {
        const page=checkout({fetchOrder:()=>({ok:false,status:503,json:async()=>data})}); await page.country('GB');
        await assert.rejects(page.mounts[0].createOrder()); const text=page.get('paymentError').textContent;
        page.mounts[0].onError({error:{message:'private provider details'}});
        assert.equal(page.get('paymentError').textContent,text); assert.ok(!text.includes('SERVER_ERROR')); assert.ok(!text.includes('private'));
        if(data.message) assert.match(text,/Payments:Description/);
    }
});
test('existing authentication and amount validation remain unchanged',async()=>{
    for(const search of ['','?amount=2','?amount=5&amount=10','?amount=5.0']) {
        const page=checkout({search}); assert.equal(page.get('amountError').hidden,false); assert.equal(page.get('billingCountry').disabled,true); assert.equal(page.requests.length,0);
    }
    const missing=checkout({token:null,search:'?amount=15'}); assert.equal(missing.requests.length,0);
    assert.equal(missing.navigations[0],'/login.html');
    const expired=checkout({fetchQuote:()=>({ok:false,status:401,json:async()=>({})})}); await expired.country('GB');
    assert.match(expired.navigations[0],/login.html/); assert.equal(expired.mounts.length,0);
    for(const amount of [1,5,10,15,25]) assert.equal(checkout({search:'?amount='+amount}).get('backLink').href,'/topup.html?amount='+amount);
});
function completion(data, {token='mock-nx-token',status=200,search='?topup='+reference}={}) {
    const elements={},requests=[],timers=[];
    const get=id=>elements[id]||=( {hidden:true,disabled:false,textContent:'',addEventListener(){}} );
    vm.runInNewContext(fs.readFileSync(path.join(__dirname,'../wwwroot/js/revolut-complete.js'),'utf8'),{
        URLSearchParams,encodeURIComponent,setTimeout:cb=>timers.push(cb),clearTimeout(){},
        window:{addEventListener(){}},document:{getElementById:get},location:{search},
        sessionStorage:{getItem:key=>key==='nx_access_token'?token:null,removeItem(){token=null;}},
        fetch:async(url,options)=>{requests.push({url,options});return {ok:status===200,status,json:async()=>data};}
    });
    return {get,requests,timers};
}
test('confirmation UI only reports credit after completed state AND server credit confirmation',async()=>{
    for(const data of [{state:'authorised',confirmed:true},{state:'completed',confirmed:false},{state:'completed',confirmed:true,amountGbp:5},{state:'completed',confirmed:true,amountGbp:999}]) {
        const page=completion(data); await tick();
        assert.equal(page.get('statusMessage').textContent.includes('credit has been added'),data.state==='completed'&&data.confirmed===true&&data.amountGbp===5);
        assert.ok(page.requests[0].url.includes('/confirm')); assert.equal(page.requests[0].options.headers.Authorization,'Bearer mock-nx-token');
    }
});
test('return reference survives sign-in and pending/failure states remain unconfirmed',async()=>{
    const missing=completion({}, {token:null}); assert.equal(missing.get('signInLink').href,'/login.html'); assert.match(missing.get('statusMessage').textContent,/Back button/);
    const invalid=completion({}, {search:'?topup=invalid'}); assert.equal(invalid.requests.length,0);
    for(const status of [401,403,404,503]) { const page=completion({}, {status}); await tick(); assert.ok(!page.get('statusMessage').textContent.includes('credit has been added')); assert.equal(page.get('refreshStatus').disabled,false); }
    for(const state of ['pending','processing','failed','cancelled']) { const page=completion({state}); await tick(); assert.ok(!page.get('statusHeading').textContent.includes('confirmed')); }
});
