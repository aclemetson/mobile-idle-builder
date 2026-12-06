// node --test test/  (from scripts/discord/broadcast-worker)
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  ALPHABET, CAMPAIGNS_ID, channelRefusal, CODES_ID, COSMETICS, CODE_COMMAND, decideClaim, isoDate, makeDefinition, normalize,
  parseCreate, randomCode, staffRefusal, wellFormed,
} from '../src/codes.js';
import { handleClaim, handleCode } from '../src/commands.js';
import { hasAllowedRole } from '../src/logic.js';

const NOW = Date.parse('2026-12-06T12:00:00Z');
const STAFF = 'staff-role', DEV = 'dev-role', TESTER = 'tester-role';
const ENV = { CODE_STAFF_ROLE_IDS: STAFF, ALLOWED_ROLE_IDS: DEV, CLAIM_ENVS: 'qa,production' };

/** In-memory Cloud Save: values copied in and out, a lock that changes on every write. */
class FakeStore {
  constructor() { this.items = new Map(); this.n = 0; this.writes = 0; }
  k(item, key) { return `${item}/${key}`; }
  async get(item, key) {
    const hit = this.items.get(this.k(item, key));
    return hit ? { value: structuredClone(hit.value), lock: hit.lock } : null;
  }
  async list(item) {
    return [...this.items.entries()].filter(([k]) => k.startsWith(`${item}/`)).map(([, v]) => structuredClone(v.value));
  }
  async put(item, key, value) { this.writes++; this.items.set(this.k(item, key), { value: structuredClone(value), lock: `L${++this.n}` }); }
  async update(item, key, change) {
    const cur = await this.get(item, key);
    const next = change(cur ? cur.value : null);
    if (next == null) return null;
    await this.put(item, key, next);
    return next;
  }
  value(item, key) { return this.items.get(this.k(item, key))?.value; }
}

const stores = () => { const s = { development: new FakeStore(), qa: new FakeStore(), production: new FakeStore() }; return [s, (e) => s[e]]; };
const member = (id, roles = [], pending = false) => ({ user: { id, username: `u${id}` }, roles, pending });
const cmd = (sub, options, m = member('1', [STAFF])) => ({
  member: m, data: { name: 'code', options: [{ name: sub, options: Object.entries(options).map(([name, value]) => ({ name, value })) }] },
});
const claim = (m) => ({ member: m, data: { name: 'claim' } });
let seed = 0;
const rand = (n) => Uint8Array.from({ length: n }, () => (seed = (seed * 1103515245 + 12345) & 0xff));

test('codes follow the game rules', () => {
  assert.equal(normalize(' disc-ord_2026 '), 'DISCORD2026');
  assert.ok(wellFormed('ABCD') && !wellFormed('ABC') && !wellFormed('A'.repeat(25)) && !wellFormed('AB!D'));
  const c = randomCode('beta', rand);
  assert.match(c, /^BETA[A-Z2-9]{10}$/);
  assert.ok([...c.slice(4)].every((ch) => ALPHABET.includes(ch)));
  // Same alphabet as RedeemCodeRules.cs.
  const rules = readFileSync(new URL('../../../../Assets/Scripts/Services/RedeemCodeRules.cs', import.meta.url), 'utf8');
  assert.ok(rules.includes(`Alphabet = "${ALPHABET}"`));
});

test('cosmetic list matches PveCosmetics.cs and fits a Discord choice list', () => {
  const cs = readFileSync(new URL('../../../../Assets/Scripts/PvE/PveCosmetics.cs', import.meta.url), 'utf8');
  const game = [...new Set(cs.match(/"(?:color|title|belt)_[a-z_]+"/g).map((s) => s.slice(1, -1)))].sort();
  assert.deepEqual(COSMETICS.map(([id]) => id).sort(), game);
  assert.ok(COSMETICS.length <= 25);
  for (const sub of CODE_COMMAND.options) assert.ok(sub.options?.length <= 25 ?? true);
});

test('dates and definitions', () => {
  assert.equal(isoDate('2027-03-01'), '2027-03-01T00:00:00.0000000Z');
  assert.equal(isoDate('2027-03-01', true), '2027-03-01T23:59:59.0000000Z');
  assert.equal(isoDate('2027-03-01 18:30'), '2027-03-01T18:30:00.0000000Z');
  assert.equal(isoDate(''), '');
  assert.equal(isoDate('2027-02-31'), null);
  assert.ok(makeDefinition({ id: 'ABCD' }).error, 'a code must grant something');
  assert.ok(makeDefinition({ id: 'ABCD', cosmetics: ['nope'] }).error);
  const { def } = makeDefinition({ id: 'ABCD', crystals: 5, maxUses: 1, campaign: 'join' });
  assert.deepEqual([def.uses, def.redeemedBy, def.disabled, def.campaign], [0, [], false, 'join']);
});

test('create options', () => {
  assert.equal(parseCreate({ crystals: 10, code: 'x', count: 2 }).error, 'Give a code or a count, not both.');
  const named = parseCreate({ crystals: 10, code: 'discord-2026' });
  assert.deepEqual([named.codes, named.fields.maxUses, named.random], [['DISCORD2026'], 0, false]);
  const random = parseCreate({ crystals: 10, count: 5, prefix: 'beta' }, rand);
  assert.equal(random.codes.length, 5);
  assert.equal(random.fields.maxUses, 1, 'random codes are single-use by default');
  assert.ok(parseCreate({ crystals: 10, count: 26 }).error);
});

test('staff gate: env, staff role, production only for the Developer', () => {
  const r = (roles, env) => staffRefusal({ member: member('1', roles) }, env, STAFF, DEV, hasAllowedRole);
  assert.equal(r([STAFF], 'qa'), null);
  assert.equal(r([DEV], 'development'), null);
  assert.match(r([], 'qa'), /Only staff/);
  assert.match(r([STAFF], 'production'), /Only the Developer/);
  assert.equal(r([DEV], 'production'), null);
  assert.match(r([DEV], 'staging'), /env must be/);
});

test('/code create, show, disable, list', async () => {
  const [s, storeFor] = stores();
  const made = await handleCode(cmd('create', { env: 'qa', crystals: 50, code: 'discord2026', expires: '2027-03-31' }), ENV, storeFor, NOW);
  assert.match(made.content, /DISCORD2026/);
  assert.match(made.audit, /DISCORD2026/);
  assert.equal(s.qa.value(CODES_ID, 'DISCORD2026').expiresUtc, '2027-03-31T23:59:59.0000000Z');
  assert.match((await handleCode(cmd('create', { env: 'qa', crystals: 5, code: 'DISCORD2026' }), ENV, storeFor, NOW)).content, /already exists/);

  const batch = await handleCode(cmd('create', { env: 'qa', crystals: 20, count: 3, prefix: 'BT' }), ENV, storeFor, NOW, rand);
  assert.equal(batch.content.match(/^BT[A-Z2-9]{10}$/gm).length, 3);
  assert.doesNotMatch(batch.audit, /BT[A-Z2-9]{10}/, 'single-use codes never go to the staff channel');

  assert.match((await handleCode(cmd('disable', { env: 'qa', code: 'discord-2026' }), ENV, storeFor, NOW)).content, /disabled/);
  assert.equal(s.qa.value(CODES_ID, 'DISCORD2026').disabled, true);
  assert.match((await handleCode(cmd('disable', { env: 'qa', code: 'DISCORD2026' }), ENV, storeFor, NOW)).content, /already/);
  assert.match((await handleCode(cmd('show', { env: 'qa', code: 'DISCORD2026' }), ENV, storeFor, NOW)).content, /disabled/);
  assert.match((await handleCode(cmd('list', { env: 'qa' }), ENV, storeFor, NOW)).content, /DISCORD2026/);
  assert.equal(s.production.items.size, 0, 'nothing written outside the chosen env');
  assert.match((await handleCode(cmd('list', { env: 'production' }), ENV, storeFor, NOW)).content, /Only the Developer/);
});

test('/claim: one code per Discord user per campaign, role and screening gates, cap, close', async () => {
  const [s, storeFor] = stores();
  await handleCode(cmd('campaign-open', { env: 'production', id: 'discord-join', label: 'Thanks for joining', crystals: 50, max_claims: 2 }, member('1', [DEV])), ENV, storeFor, NOW);
  await handleCode(cmd('campaign-open', { env: 'qa', id: 'beta-1', label: 'Closed beta', crystals: 200, cosmetic: 'color_gold', role: TESTER }), ENV, storeFor, NOW);

  const a = await handleClaim(claim(member('100')), ENV, storeFor, NOW, rand);
  const code = /`(DISCOR[A-Z2-9]{10})`/.exec(a.content)[1];
  assert.doesNotMatch(a.content, /Closed beta/, 'role campaigns are hidden from members without the role');
  const def = s.production.value(CODES_ID, code);
  assert.deepEqual([def.maxUses, def.campaign, def.rewardCrystals], [1, 'discord-join', 50]);
  assert.equal(s.production.value(CAMPAIGNS_ID, 'discord-join').claims['100'], code);

  const again = await handleClaim(claim(member('100')), ENV, storeFor, NOW, rand);
  assert.match(again.content, new RegExp(`${code}.*claimed this before`));
  assert.equal(s.production.items.size, 2, 'asking again makes no new code');

  const tester = await handleClaim(claim(member('200', [TESTER])), ENV, storeFor, NOW, rand);
  assert.match(tester.content, /Closed beta.*\[qa build\]/);
  assert.match(tester.content, /Thanks for joining/);
  assert.equal(Object.keys(s.production.value(CAMPAIGNS_ID, 'discord-join').claims).length, 2);

  assert.match((await handleClaim(claim(member('300')), ENV, storeFor, NOW, rand)).content, /all codes have been claimed/);
  assert.match((await handleClaim(claim(member('400', [], true)), ENV, storeFor, NOW, rand)).content, /There is nothing|accept the server rules/);

  await handleCode(cmd('campaign-close', { env: 'qa', id: 'beta-1' }, member('1', [STAFF])), ENV, storeFor, NOW);
  const late = await handleClaim(claim(member('500', [TESTER])), ENV, storeFor, NOW, rand);
  assert.doesNotMatch(late.content, /Closed beta/);
  const kept = await handleClaim(claim(member('200', [TESTER])), ENV, storeFor, NOW, rand);
  assert.match(kept.content, /Closed beta.*claimed this before/, 'a closed campaign still shows codes already claimed');

  const list = await handleCode(cmd('campaigns', { env: 'production' }, member('1', [DEV])), ENV, storeFor, NOW);
  assert.match(list.content, /claimed 2\/2, redeemed 0/);
});

test('/claim: a claim that loses the race switches its code off', async () => {
  const [s, storeFor] = stores();
  await handleCode(cmd('campaign-open', { env: 'production', id: 'join', label: 'Join', crystals: 5, max_claims: 1 }, member('1', [DEV])), ENV, storeFor, NOW);
  // Someone else fills the only slot between the list and the locked write.
  const realUpdate = s.production.update.bind(s.production);
  s.production.update = async (item, key, change) => {
    if (item === CAMPAIGNS_ID) {
      const c = s.production.value(CAMPAIGNS_ID, 'join');
      c.claims = { 999: 'JOINOTHER' };
      s.production.update = realUpdate;
    }
    return realUpdate(item, key, change);
  };
  const r = await handleClaim(claim(member('7')), ENV, storeFor, NOW, rand);
  assert.match(r.content, /all codes have been claimed/);
  const orphan = (await s.production.list(CODES_ID)).find((d) => d.campaign === 'join');
  assert.equal(orphan.disabled, true);
});

test('channel lock', () => {
  assert.equal(channelRefusal('claim', 'c1', ''), null, 'blank = any channel');
  assert.equal(channelRefusal('claim', 'c1', 'c1'), null);
  assert.equal(channelRefusal('code', 'c2', ' c1 , c2 '), null);
  assert.equal(channelRefusal('claim', 'staff', 'rewards'), 'Use /claim in <#rewards>.');
  assert.equal(channelRefusal('code', 'rewards', 'a,b'), 'Use /code in <#a> or <#b>.');
});

test('decideClaim', () => {
  const c = { id: 'x', claims: {}, claimEndsUtc: '2026-12-07T00:00:00.0000000Z' };
  assert.equal(decideClaim(c, member('1'), NOW).kind, 'new');
  assert.equal(decideClaim(c, member('1'), Date.parse('2026-12-08T00:00:00Z')).reason, 'ended');
  assert.equal(decideClaim({ ...c, disabled: true, claims: { 1: 'C' } }, member('1'), NOW).code, 'C');
});
