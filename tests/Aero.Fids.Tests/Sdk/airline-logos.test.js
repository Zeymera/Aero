// FidsClient.airlineLogo and airlineLogos. ScreenSdkTests runs this with `node --test`.
'use strict';
const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const sdk = fs.readFileSync(path.join(__dirname, '../../../src/Fids/Aero.Fids.Web/wwwroot/sdk/v1/fids-client.js'), 'utf8');

// `answer` is what the fake server says: { ok, body }. `requests` collects the addresses asked for.
function load(answer = { ok: true, body: { logos: [] } }, search = '') {
    const requests = [];
    const context = {
        location: { pathname: '/screen/', search, replace() {} },
        signalR: {}, console: { log() {}, error() {} }, URLSearchParams, Intl,
        setTimeout: () => 1, clearTimeout() {}, document: {},
        fetch(url) { requests.push(url); return Promise.resolve({ ok: answer.ok, json: () => Promise.resolve(answer.body) }); },
    };
    context.window = context;
    vm.createContext(context);
    vm.runInContext(sdk, context);
    return { client: context.FidsClient, requests };
}

test('airlineLogo builds the image address, with the purpose only when there is one', () => {
    const { client } = load();
    assert.strictEqual(client.airlineLogo('KL', 'counter'), '/images/airlines/KL/counter');
    assert.strictEqual(client.airlineLogo('KL', 'counter', 'BUSINESS'), '/images/airlines/KL/counter?purpose=BUSINESS');
    assert.strictEqual(client.airlineLogo('KL', 'counter', ''), '/images/airlines/KL/counter');
});

test('airlineLogo uses lg without a size and escapes what it is given', () => {
    const { client } = load();
    assert.strictEqual(client.airlineLogo('KL'), '/images/airlines/KL/lg');
    assert.strictEqual(client.airlineLogo('K L', 'a/b', 'x y'), '/images/airlines/K%20L/a%2Fb?purpose=x%20y');
});

test('airlineLogo can name the server and the tenant for a screen on another host', () => {
    const { client } = load();
    assert.strictEqual(
        client.airlineLogo('KL', 'gate', 'B7', { baseUrl: 'https://fids.example', tenant: 'LTBA' }),
        'https://fids.example/images/airlines/KL/gate?purpose=B7&tenant=LTBA');
});

test('airlineLogos asks for one airline, several, or all', async () => {
    const { client, requests } = load();
    await client.airlineLogos('KL');
    await client.airlineLogos(['KL']);
    await client.airlineLogos(['KL', 'TK'], { tenant: 'LTBA' });
    await client.airlineLogos();
    assert.deepStrictEqual(requests, ['/images/airlines/KL', '/images/airlines/KL', '/images/airlines?codes=KL,TK&tenant=LTBA', '/images/airlines']);
});

test('airlineLogos with an empty list of codes asks nothing', async () => {
    const { client, requests } = load();
    assert.deepStrictEqual(JSON.parse(JSON.stringify(await client.airlineLogos([]))), []);
    assert.strictEqual(requests.length, 0);
});

test('airlineLogos gives the entries, and an empty list when the server has none or says no', async () => {
    const entries = [{ airlineCode: 'KL', size: 'counter', purpose: '', kind: 'image', width: 10, height: 5, url: '/images/airlines/KL/counter?v=ab' }];
    assert.deepStrictEqual(JSON.parse(JSON.stringify(await load({ ok: true, body: { logos: entries } }).client.airlineLogos('KL'))), entries);
    assert.deepStrictEqual(JSON.parse(JSON.stringify(await load({ ok: false, body: null }).client.airlineLogos('KL'))), []);
});

// ---- the page's own tenant ----
// A screen is not signed in and sends no Referer, so its logo requests have to name the airport themselves.

const page = '?tenant=ZMA&name=ARR-1';

test('airlineLogo uses the tenant of the page address when none is given', () => {
    const { client } = load(undefined, page);
    assert.strictEqual(client.airlineLogo('KL', 'list'), '/images/airlines/KL/list?tenant=ZMA');
    assert.strictEqual(client.airlineLogo('KL', 'counter', 'BUSINESS'), '/images/airlines/KL/counter?purpose=BUSINESS&tenant=ZMA');
});

test('an explicit options.tenant wins over the page address', () => {
    const { client } = load(undefined, page);
    assert.strictEqual(client.airlineLogo('KL', 'list', '', { tenant: 'AYT' }), '/images/airlines/KL/list?tenant=AYT');
});

test('with a baseUrl and no tenant nothing is added, and a page without a tenant adds nothing', () => {
    assert.strictEqual(load(undefined, page).client.airlineLogo('KL', 'list', '', { baseUrl: 'https://fids.example' }), 'https://fids.example/images/airlines/KL/list');
    assert.strictEqual(load(undefined, '?sample=x.json').client.airlineLogo('KL', 'list'), '/images/airlines/KL/list');
});

test('airlineLogos follows the same rule', async () => {
    const { client, requests } = load(undefined, page);
    await client.airlineLogos('KL');
    await client.airlineLogos(['KL', 'TK']);
    await client.airlineLogos(undefined, { tenant: 'AYT' });
    await client.airlineLogos('KL', { baseUrl: 'https://fids.example' });
    assert.deepStrictEqual(requests, [
        '/images/airlines/KL?tenant=ZMA', '/images/airlines?codes=KL,TK&tenant=ZMA', '/images/airlines?tenant=AYT', 'https://fids.example/images/airlines/KL']);
});
