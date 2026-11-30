// node --test scripts/discord/broadcast-worker/test/logic.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildInputs, hasAllowedRole, verifySignature, COMMAND } from '../src/logic.js';

const send = (options, roles = ['111']) => ({
  member: { roles, user: { username: 'dev1' } },
  data: { name: 'broadcast', options: [{ name: 'send', type: 1, options }] },
});

test('send maps options to workflow inputs', () => {
  const r = buildInputs(send([
    { name: 'message', value: ' Hello testers ' }, { name: 'title', value: 'Heads up' },
    { name: 'hours', value: 24 }, { name: 'min_version', value: '0.6.207' },
  ]));
  assert.deepEqual(r.inputs, {
    message: 'Hello testers', title: 'Heads up', expires_in_hours: '24', min_version: '0.6.207',
    clear: 'false', requested_by: 'dev1',
  });
});

test('send without optional fields omits them', () => {
  const r = buildInputs(send([{ name: 'message', value: 'Hi' }]));
  assert.deepEqual(r.inputs, { message: 'Hi', clear: 'false', requested_by: 'dev1' });
});

test('clear sets clear only', () => {
  const r = buildInputs({ member: { user: { username: 'dev1' } }, data: { options: [{ name: 'clear', type: 1 }] } });
  assert.deepEqual(r.inputs, { clear: 'true', requested_by: 'dev1' });
});

test('rejects bad input', () => {
  assert.ok(buildInputs(send([{ name: 'message', value: '  ' }])).error);
  assert.ok(buildInputs(send([{ name: 'message', value: 'x' }, { name: 'hours', value: 9999 }])).error);
  assert.ok(buildInputs(send([{ name: 'message', value: 'x' }, { name: 'min_version', value: 'v1' }])).error);
  assert.ok(buildInputs({ data: {} }).error);
});

test('role gate', () => {
  assert.equal(hasAllowedRole(send([], ['111']), '111, 222'), true);
  assert.equal(hasAllowedRole(send([], ['333']), '111,222'), false);
  assert.equal(hasAllowedRole(send([], ['111']), ''), false);   // unset = nobody
});

test('signature check accepts a valid Ed25519 signature and rejects a tampered body', async () => {
  const { subtle } = globalThis.crypto;
  const keys = await subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = Buffer.from(await subtle.exportKey('raw', keys.publicKey)).toString('hex');
  const ts = '1700000000', body = '{"type":1}';
  const sig = Buffer.from(await subtle.sign('Ed25519', keys.privateKey, new TextEncoder().encode(ts + body))).toString('hex');
  assert.equal(await verifySignature(pub, sig, ts, body), true);
  assert.equal(await verifySignature(pub, sig, ts, body + ' '), false);
  assert.equal(await verifySignature(pub, null, ts, body), false);
});

test('command definition has send and clear', () => {
  assert.deepEqual(COMMAND.options.map((o) => o.name), ['send', 'clear']);
});
