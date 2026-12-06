// node --test test/*.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { CloudSave } from '../src/ugs.js';

const ENV = { UGS_PROJECT_ID: 'p', UGS_ENV_IDS: '{"qa":"e-qa"}', UGS_REDEEM_KEY_ID: 'id', UGS_REDEEM_KEY_SECRET: 's' };

/** A tiny Cloud Save: <conflicts> writes answer 409 first. */
function fakeFetch(conflicts = 0) {
  const items = new Map();
  let n = 0;
  const calls = [];
  const fn = async (url, init) => {
    calls.push(`${init.method} ${url}`);
    assert.equal(init.headers.Authorization, `Basic ${btoa('id:s')}`);
    assert.ok(url.includes('/projects/p/environments/e-qa/custom/redeem_codes/private/items'));
    if (init.method === 'GET') {
      const key = new URL(url).searchParams.get('keys');
      const results = key ? (items.has(key) ? [{ key, ...items.get(key) }] : []) : [...items].map(([k, v]) => ({ key: k, ...v }));
      return new Response(JSON.stringify({ results, links: { next: null } }), { status: 200 });
    }
    const body = JSON.parse(init.body);
    if (conflicts-- > 0 || (items.has(body.key) && body.writeLock && items.get(body.key).writeLock !== body.writeLock))
      return new Response('conflict', { status: 409 });
    items.set(body.key, { value: body.value, writeLock: `L${++n}` });
    return new Response('{}', { status: 200 });
  };
  return { fn, items, calls };
}

test('get, put, list store JSON strings like the module', async () => {
  const f = fakeFetch();
  const cs = new CloudSave(ENV, 'qa', f.fn);
  assert.equal(await cs.get('redeem_codes', 'ABCD'), null);
  await cs.put('redeem_codes', 'ABCD', { id: 'ABCD', uses: 0 });
  assert.equal(typeof f.items.get('ABCD').value, 'string');
  assert.deepEqual((await cs.get('redeem_codes', 'ABCD')).value, { id: 'ABCD', uses: 0 });
  assert.deepEqual(await cs.list('redeem_codes'), [{ id: 'ABCD', uses: 0 }]);
});

test('update retries a lock conflict, refuses a key without a lock', async () => {
  const f = fakeFetch();
  const cs = new CloudSave(ENV, 'qa', f.fn);
  await cs.put('redeem_codes', 'ABCD', { uses: 0 });
  let conflicts = 1;
  const real = cs.fetch;
  cs.fetch = async (url, init) => (init.method === 'POST' && conflicts-- > 0 ? new Response('', { status: 409 }) : real(url, init));
  const out = await cs.update('redeem_codes', 'ABCD', (d) => ({ ...d, uses: d.uses + 1 }));
  assert.equal(out.uses, 1);
  assert.equal(JSON.parse(f.items.get('ABCD').value).uses, 1);
  assert.equal(await cs.update('redeem_codes', 'NONE', () => null), null);
  f.items.set('NOLK', { value: '{}' });
  await assert.rejects(cs.update('redeem_codes', 'NOLK', (d) => d), /no write lock/);
});

test('fetch is called unbound, like the Workers runtime requires', async () => {
  const f = fakeFetch();
  // Workers' fetch throws "Illegal invocation" when called with another `this`.
  const strict = function (url, init) {
    if (this !== undefined && this !== globalThis) throw new TypeError('Illegal invocation');
    return f.fn(url, init);
  };
  const cs = new CloudSave(ENV, 'qa', strict);
  assert.equal(await cs.get('redeem_codes', 'ABCD'), null);
});

test('missing configuration is a clear error', () => {
  assert.throws(() => new CloudSave(ENV, 'production'), /No environment id for production/);
  assert.throws(() => new CloudSave({ ...ENV, UGS_REDEEM_KEY_SECRET: '' }, 'qa'), /secrets/);
});
