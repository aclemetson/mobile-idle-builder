// node --test scripts/discord/broadcast-worker/test/logic.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildInputs, buildWipeInputs, parseUtc, COMMANDS, hasAllowedRole, verifySignature, COMMAND } from '../src/logic.js';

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

const NOW = Date.parse('2026-12-03T12:00:00Z');
const wipe = (utc, note) => buildWipeInputs({
  member: { user: { username: 'dev1' } },
  data: { name: 'wipe', options: [{ name: 'schedule', type: 1, options: [{ name: 'utc', value: utc }, ...(note ? [{ name: 'note', value: note }] : [])] }] },
}, NOW);

test('wipe schedule maps to workflow inputs and echoes a local-time stamp', () => {
  const r = wipe('2026-12-05 18:00', 'New balance');
  assert.deepEqual(r.inputs, { at_utc: '2026-12-05 18:00', cancel: 'false', requested_by: 'dev1', note: 'New balance' });
  assert.match(r.summary, /<t:1796493600:F>/);
});

test('wipe rejects bad, past, too soon and too distant times', () => {
  for (const t of ['soon', '2026-02-31 10:00', '2026-12-03 11:00', '2026-12-03 12:05', '2027-12-05 18:00'])
    assert.ok(wipe(t).error, t);
  assert.ok(Number.isNaN(parseUtc('2026-12-05')));
});

test('wipe cancel', () => {
  const r = buildWipeInputs({ member: { user: { username: 'dev1' } }, data: { options: [{ name: 'cancel', type: 1 }] } }, NOW);
  assert.deepEqual(r.inputs, { cancel: 'true', requested_by: 'dev1' });
});

test('both commands are registered, hidden by default', () => {
  assert.deepEqual(COMMANDS.map((c) => c.name), ['broadcast', 'wipe']);
  assert.ok(COMMANDS.every((c) => c.default_member_permissions === '0'));
});
