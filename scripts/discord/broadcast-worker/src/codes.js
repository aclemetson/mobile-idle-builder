// Pure rules for the /code (staff) and /claim (members) Discord commands: redeem codes (#569,
// docs/runbooks/redeem-codes.md). Mirrors Assets/Scripts/Services/RedeemCodeRules.cs and scripts/redeem_codes.py:
// same code alphabet, lengths, stored shapes. No Worker globals, so node --test covers it.

export const ENVS = ['development', 'qa', 'production'];
export const CODES_ID = 'redeem_codes';           // RedeemCodeRules.CodesId
export const CAMPAIGNS_ID = 'redeem_campaigns';   // RedeemCodeRules.CampaignsId
export const ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; // no 0/O, 1/I
export const MIN_LEN = 4;
export const MAX_LEN = 24;
export const RANDOM_LEN = 10;
export const MAX_COUNT = 25;          // Cloudflare free plan: 50 subrequests per call
export const MAX_CRYSTALS = 100000;
export const MAX_REPLY = 1900;        // Discord caps a message at 2000 characters

// Assets/Scripts/PvE/PveCosmetics.cs (test/codes.test.mjs checks they match).
export const COSMETICS = [
  ['color_cyan', 'Cyan name colour'], ['color_violet', 'Violet name colour'], ['color_gold', 'Gold name colour'],
  ['color_rose', 'Rose name colour'], ['color_lime', 'Lime name colour'], ['color_ember', 'Ember name colour'],
  ['title_string_theorist', 'Title: String Theorist'], ['title_entropy_engineer', 'Title: Entropy Engineer'],
  ['title_maxwells_favourite', "Title: Maxwell's Favourite"], ['title_quantum_tinkerer', 'Title: Quantum Tinkerer'],
  ['title_fusion_fanatic', 'Title: Fusion Fanatic'], ['title_idle_physicist', 'Title: Idle Physicist'],
  ['belt_aurora', 'Belt theme: Aurora'], ['belt_plasma', 'Belt theme: Plasma'], ['belt_ember', 'Belt theme: Ember'],
];
const COSMETIC_LABEL = Object.fromEntries(COSMETICS);

// ── Codes ────────────────────────────────────────────────────────────────────────────────────────────

/** Upper case without spaces, dashes or underscores, as the game sends it. */
export const normalize = (code) => String(code ?? '').replace(/[\s\-_]/g, '').toUpperCase();

export const wellFormed = (id) => id.length >= MIN_LEN && id.length <= MAX_LEN && /^[A-Z0-9]+$/.test(id);

/** A random code from the safe alphabet. <prefix> is normalized; <rand>(n) returns n random bytes. */
export function randomCode(prefix = '', rand = (n) => crypto.getRandomValues(new Uint8Array(n))) {
  const bytes = rand(RANDOM_LEN);
  let body = '';
  for (const b of bytes) body += ALPHABET[b % ALPHABET.length];   // 256 % 32 == 0: no bias
  return normalize(prefix) + body;
}

/** Campaign ids: lower case letters, digits and dashes (also a safe Cloud Save key). */
export const campaignIdOk = (id) => /^[a-z0-9][a-z0-9-]{2,31}$/.test(id);

/** Code prefix for a campaign's claimed codes: its first letters/digits, up to 6. */
export const campaignPrefix = (id) => normalize(id).slice(0, 6);

/** 'YYYY-MM-DD' or 'YYYY-MM-DD HH:MM' (UTC) -> ISO like the game stores; '' stays ''; null when unreadable. */
export function isoDate(text, endOfDay = false) {
  const t = String(text ?? '').trim();
  if (!t) return '';
  let m = /^(\d{4}-\d{2}-\d{2})$/.exec(t);
  const full = m ? `${m[1]}T${endOfDay ? '23:59:59' : '00:00:00'}Z`
    : (m = /^(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2})$/.exec(t)) ? `${m[1]}T${m[2]}:00Z` : null;
  if (!full) return null;
  const ms = Date.parse(full);
  if (!Number.isFinite(ms) || !new Date(ms).toISOString().startsWith(full.slice(0, 19))) return null;
  return new Date(ms).toISOString().replace(/\.\d{3}Z$/, '.0000000Z');
}

/** The stored RedeemCodeDef, or { error }. */
export function makeDefinition({ id, crystals = 0, cosmetics = [], starts = '', expires = '', maxUses = 0, note = '', campaign = '' }) {
  if (!wellFormed(id)) return { error: `A code is ${MIN_LEN}-${MAX_LEN} letters or digits.` };
  if (!Number.isInteger(crystals) || crystals < 0 || crystals > MAX_CRYSTALS) return { error: `crystals must be 0 to ${MAX_CRYSTALS}.` };
  if (!Number.isInteger(maxUses) || maxUses < 0) return { error: "max_uses can't be negative." };
  const unknown = cosmetics.filter((c) => !COSMETIC_LABEL[c]);
  if (unknown.length) return { error: `Unknown cosmetic ${unknown.join(', ')}.` };
  if (crystals === 0 && cosmetics.length === 0) return { error: 'A code must grant crystals or a cosmetic.' };
  if (starts && expires && starts >= expires) return { error: 'The start must be before the expiry.' };
  const def = {
    id, rewardCrystals: crystals, cosmetics: [...cosmetics], startsUtc: starts, expiresUtc: expires,
    maxUses, uses: 0, disabled: false, note: note || '', redeemedBy: [],
  };
  if (campaign) def.campaign = campaign;
  return { def };
}

export function rewardText(crystals, cosmetics = []) {
  const parts = [];
  if (crystals > 0) parts.push(`${crystals} crystals`);
  for (const c of cosmetics) parts.push(COSMETIC_LABEL[c] || c);
  return parts.join(' + ') || 'nothing';
}

const day = (iso) => (iso ? iso.slice(0, 16).replace('T', ' ') : '');

/** One line per code; never lists redeemer ids (player data stays out of Discord). */
export function codeLine(d) {
  const uses = Math.max(d.uses || 0, (d.redeemedBy || []).length);
  const cap = d.maxUses ? `${uses}/${d.maxUses}` : `${uses}/∞`;
  const when = d.expiresUtc ? `until ${day(d.expiresUtc)} UTC` : 'no expiry';
  return `\`${d.id}\` ${cap} · ${rewardText(d.rewardCrystals, d.cosmetics)} · ${when}`
    + `${d.disabled ? ' · **disabled**' : ''}${d.campaign ? ` · campaign ${d.campaign}` : ''}${d.note ? ` · ${d.note}` : ''}`;
}

// ── Campaigns ────────────────────────────────────────────────────────────────────────────────────────

/** The stored RedeemCampaign (every field RedeemCodeRules.cs lists), or { error }. */
export function makeCampaign({ id, label, crystals = 0, cosmetics = [], roleId = '', claimEnds = '', codeExpires = '', maxClaims = 0, note = '' }, createdBy, nowMs) {
  if (!campaignIdOk(id)) return { error: 'The campaign id is 3-32 lower-case letters, digits or dashes, e.g. discord-join.' };
  const lbl = String(label ?? '').trim();
  if (!lbl || lbl.length > 100) return { error: 'The label (what members see) is 1-100 characters.' };
  const probe = makeDefinition({ id: 'PROBE', crystals, cosmetics });
  if (probe.error) return probe;
  if (!Number.isInteger(maxClaims) || maxClaims < 0) return { error: "max_claims can't be negative." };
  return {
    campaign: {
      id, label: lbl, rewardCrystals: crystals, cosmetics: [...cosmetics], roleId: roleId || '',
      claimEndsUtc: claimEnds, codeExpiresUtc: codeExpires, maxClaims, disabled: false, note: note || '',
      createdBy, createdUtc: new Date(nowMs).toISOString().replace(/\.\d{3}Z$/, '.0000000Z'),
      claims: {}, redeemedBy: [],
    },
  };
}

export function campaignLine(c) {
  const claims = Object.keys(c.claims || {}).length;
  const cap = c.maxClaims ? `${claims}/${c.maxClaims}` : `${claims}`;
  const who = c.roleId ? `role <@&${c.roleId}>` : 'any member';
  const ends = c.claimEndsUtc ? `claims until ${day(c.claimEndsUtc)} UTC` : 'open until closed';
  return `**${c.id}** "${c.label}" · ${rewardText(c.rewardCrystals, c.cosmetics)} · ${who} · claimed ${cap}, `
    + `redeemed ${(c.redeemedBy || []).length} · ${ends}${c.disabled ? ' · **closed**' : ''}`;
}

/**
 * Whether <member> may claim from <campaign> now: { kind: 'existing', code } (asked before: same code again),
 * { kind: 'new' }, or { kind: 'skip', reason } (closed, ended, role, pending, full).
 */
export function decideClaim(campaign, member, nowMs) {
  const userId = member?.user?.id;
  const existing = userId ? campaign?.claims?.[userId] : null;
  if (existing) return { kind: 'existing', code: existing };
  if (!campaign || campaign.disabled) return { kind: 'skip', reason: 'closed' };
  if (campaign.claimEndsUtc && nowMs >= Date.parse(campaign.claimEndsUtc)) return { kind: 'skip', reason: 'ended' };
  if (!userId || member.pending) return { kind: 'skip', reason: 'pending' };   // rules screening not accepted
  if (campaign.roleId && !(member.roles || []).includes(campaign.roleId)) return { kind: 'skip', reason: 'role' };
  if (campaign.maxClaims && Object.keys(campaign.claims || {}).length >= campaign.maxClaims) return { kind: 'skip', reason: 'full' };
  return { kind: 'new' };
}

/** The single-use code a claim makes: the campaign's reward, its code expiry, tagged with the campaign. */
export const claimDefinition = (campaign, code, nowIso) => makeDefinition({
  id: code, crystals: campaign.rewardCrystals, cosmetics: campaign.cosmetics || [], expires: campaign.codeExpiresUtc || '',
  maxUses: 1, note: `claim ${campaign.id} ${nowIso.slice(0, 10)}`, campaign: campaign.id,
});

const SKIP_TEXT = {
  ended: 'claims have ended', full: 'all codes have been claimed', role: 'needs a role you do not have',
  pending: 'accept the server rules first', closed: 'closed',
};

/** The /claim reply. <results>: [{ campaign, env, code?, reused?, reason? }]. */
export function claimReply(results) {
  const got = results.filter((r) => r.code);
  const lines = [];
  if (!got.length) {
    const why = results.filter((r) => r.reason && r.reason !== 'role' && r.reason !== 'closed');
    lines.push(why.length
      ? `No code for you right now: ${why.map((r) => `${r.campaign.label} (${SKIP_TEXT[r.reason]})`).join('; ')}.`
      : 'There is nothing to claim right now. Watch #announcements for the next reward.');
    return lines.join('\n');
  }
  for (const r of got) {
    lines.push(`**${r.campaign.label}**: \`${r.code}\` (${rewardText(r.campaign.rewardCrystals, r.campaign.cosmetics)})`
      + `${r.reused ? ' (you claimed this before)' : ''}${r.env !== 'production' ? ` [${r.env} build]` : ''}`);
  }
  lines.push('', 'In the game: Settings > Redeem Code. Sign in with Google or Apple first; each reward works once per account.',
    'This code is yours alone: please don\'t share it.');
  return lines.join('\n');
}

// ── Command options ──────────────────────────────────────────────────────────────────────────────────

/** { sub, opt } from an interaction: the subcommand and its options by name. */
export function subcommand(interaction) {
  const sub = interaction?.data?.options?.[0];
  return { sub: sub?.name, opt: Object.fromEntries((sub?.options || []).map((o) => [o.name, o.value])) };
}

/**
 * May this member run /code in <env>? Staff roles for development/qa; production only the Developer role
 * (<devRoleIds>). Returns null when allowed, else the refusal text.
 */
export function staffRefusal(interaction, env, staffRoleIds, devRoleIds, hasRole) {
  if (!ENVS.includes(env)) return `env must be one of ${ENVS.join(', ')}.`;
  if (env === 'production') return hasRole(interaction, devRoleIds) ? null : 'Only the Developer can change production codes.';
  return hasRole(interaction, staffRoleIds) || hasRole(interaction, devRoleIds) ? null : 'Only staff can use /code.';
}

/**
 * Channel lock: <allowed> is a comma-separated channel id list (blank = any channel). Returns null when the
 * command may run in <channelId>, else the refusal naming where to use it. Discord's per-command channel settings
 * hide the command; this is what actually refuses it, for everyone (admins included).
 */
export function channelRefusal(command, channelId, allowed) {
  const ids = String(allowed || '').split(',').map((s) => s.trim()).filter(Boolean);
  if (!ids.length || ids.includes(channelId)) return null;
  return `Use /${command} in ${ids.map((id) => `<#${id}>`).join(' or ')}.`;
}

/** Validated /code create options: { codes: [ids], fields } or { error }. */
export function parseCreate(opt, rand) {
  const count = opt.count === undefined ? 0 : Number(opt.count);
  if (!Number.isInteger(count) || count < 0 || count > MAX_COUNT) return { error: `count must be 0 to ${MAX_COUNT}.` };
  const named = normalize(opt.code);
  if (named && count) return { error: 'Give a code or a count, not both.' };
  const starts = isoDate(opt.starts);
  const expires = isoDate(opt.expires, true);
  if (starts === null || expires === null) return { error: 'Dates look like 2027-03-01 or 2027-03-01 18:00 (UTC).' };
  const random = !named;
  const n = random ? Math.max(count, 1) : 1;
  const maxUses = opt.max_uses !== undefined ? Number(opt.max_uses) : random ? 1 : 0;
  const fields = {
    crystals: Number(opt.crystals ?? 0), cosmetics: opt.cosmetic ? [opt.cosmetic] : [], starts, expires, maxUses,
    note: String(opt.note ?? '').trim().slice(0, 200),
  };
  const codes = [];
  while (codes.length < n) {
    const c = random ? randomCode(opt.prefix || '', rand) : named;
    if (!codes.includes(c)) codes.push(c);
  }
  for (const id of codes) {
    const r = makeDefinition({ id, ...fields });
    if (r.error) return r;
  }
  return { codes, fields, random };
}

/** Validated /code campaign-open options -> makeCampaign input, or { error }. */
export function parseCampaign(opt) {
  const claimEnds = isoDate(opt.claim_ends, true);
  const codeExpires = isoDate(opt.code_expires, true);
  if (claimEnds === null || codeExpires === null) return { error: 'Dates look like 2027-03-01 or 2027-03-01 18:00 (UTC).' };
  return {
    input: {
      id: String(opt.id ?? '').trim().toLowerCase(), label: opt.label, crystals: Number(opt.crystals ?? 0),
      cosmetics: opt.cosmetic ? [opt.cosmetic] : [], roleId: opt.role || '', claimEnds, codeExpires,
      maxClaims: Number(opt.max_claims ?? 0), note: String(opt.note ?? '').trim().slice(0, 200),
    },
  };
}

/** Lines joined, cut to fit one Discord message. */
export function fit(lines, more = (n) => `...and ${n} more (python scripts/redeem_codes.py list shows all).`) {
  const out = [];
  let len = 0;
  for (let i = 0; i < lines.length; i++) {
    if (len + lines[i].length + 1 > MAX_REPLY) { out.push(more(lines.length - i)); break; }
    out.push(lines[i]);
    len += lines[i].length + 1;
  }
  return out.join('\n');
}

// ── Slash-command definitions (register.mjs) ─────────────────────────────────────────────────────────

const envOption = { type: 3, name: 'env', description: 'Game environment', required: true, choices: ENVS.map((e) => ({ name: e, value: e })) };
const cosmeticOption = { type: 3, name: 'cosmetic', description: 'Cosmetic reward', choices: COSMETICS.map(([value, name]) => ({ name, value })) };
const codeOption = { type: 3, name: 'code', description: 'The code', required: true, max_length: 40 };

export const CODE_COMMAND = {
  name: 'code',
  description: 'Make and manage redeem codes (staff)',
  dm_permission: false,
  default_member_permissions: '0', // hidden until a server admin allows the staff roles (Integrations)
  options: [
    {
      type: 1, name: 'create', description: 'A named shared code, or random single-use codes',
      options: [
        envOption,
        { type: 4, name: 'crystals', description: 'Crystals granted', required: true, min_value: 0, max_value: MAX_CRYSTALS },
        { type: 3, name: 'code', description: 'Named code, e.g. DISCORD2026 (blank = random single-use)', max_length: 40 },
        { type: 4, name: 'count', description: `How many random codes (1-${MAX_COUNT})`, min_value: 1, max_value: MAX_COUNT },
        { type: 3, name: 'prefix', description: 'Prefix for random codes, e.g. BETA', max_length: 8 },
        cosmeticOption,
        { type: 4, name: 'max_uses', description: 'Uses per code (named: 0 = unlimited; random: 1)', min_value: 0 },
        { type: 3, name: 'starts', description: 'UTC, 2027-03-01 or 2027-03-01 18:00 (blank = now)', max_length: 16 },
        { type: 3, name: 'expires', description: 'UTC, 2027-03-31 (end of day) (blank = never)', max_length: 16 },
        { type: 3, name: 'note', description: 'Who it is for (staff only)', max_length: 200 },
      ],
    },
    { type: 1, name: 'list', description: 'Every code in an environment', options: [envOption] },
    { type: 1, name: 'show', description: 'One code', options: [envOption, codeOption] },
    { type: 1, name: 'disable', description: 'Turn a code off (players see "expired")', options: [envOption, codeOption] },
    { type: 1, name: 'enable', description: 'Turn a code back on', options: [envOption, codeOption] },
    {
      type: 1, name: 'campaign-open', description: 'Let members /claim their own single-use code',
      options: [
        envOption,
        { type: 3, name: 'id', description: 'Campaign id, e.g. discord-join', required: true, max_length: 32 },
        { type: 3, name: 'label', description: 'What members see, e.g. "Thanks for joining"', required: true, max_length: 100 },
        { type: 4, name: 'crystals', description: 'Crystals per code', required: true, min_value: 0, max_value: MAX_CRYSTALS },
        cosmeticOption,
        { type: 8, name: 'role', description: 'Only members with this role (blank = anyone past rules screening)' },
        { type: 3, name: 'claim_ends', description: 'UTC date claims stop (blank = until closed)', max_length: 16 },
        { type: 3, name: 'code_expires', description: 'UTC date each code expires (blank = never)', max_length: 16 },
        { type: 4, name: 'max_claims', description: 'Most codes handed out (blank = no cap)', min_value: 0 },
        { type: 3, name: 'note', description: 'Staff note', max_length: 200 },
      ],
    },
    {
      type: 1, name: 'campaign-close', description: 'Stop claims (codes already claimed keep working)',
      options: [envOption, { type: 3, name: 'id', description: 'Campaign id', required: true, max_length: 32 }],
    },
    { type: 1, name: 'campaigns', description: 'Campaigns with claim and redeem counts', options: [envOption] },
  ],
};

export const CLAIM_COMMAND = {
  name: 'claim',
  description: 'Get your own redeem code for the current rewards',
  dm_permission: false,
};
