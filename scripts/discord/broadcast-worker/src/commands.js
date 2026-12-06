// /code (staff) and /claim (members) handlers. <storeFor>(envName) gives a CloudSave-like store (src/ugs.js; an
// in-memory fake in test/codes.test.mjs). Each returns { content, audit? }: content is the ephemeral reply, audit a
// line for the staff channel. Runbook: docs/runbooks/redeem-codes.md (Discord section).

import {
  CAMPAIGNS_ID, CODES_ID, campaignLine, campaignPrefix, claimDefinition, claimReply, codeLine, decideClaim, fit,
  makeCampaign, makeDefinition, normalize, parseCampaign, parseCreate, randomCode, rewardText, staffRefusal, subcommand,
  wellFormed, ENVS,
} from './codes.js';
import { hasAllowedRole, invokerName } from './logic.js';

const iso = (ms) => new Date(ms).toISOString().replace(/\.\d{3}Z$/, '.0000000Z');

export async function handleCode(interaction, env, storeFor, nowMs = Date.now(), rand = undefined) {
  const { sub, opt } = subcommand(interaction);
  const refusal = staffRefusal(interaction, opt.env, env.CODE_STAFF_ROLE_IDS, env.ALLOWED_ROLE_IDS, hasAllowedRole);
  if (refusal) return { content: refusal };
  const store = storeFor(opt.env);
  const who = invokerName(interaction);
  const where = `[${opt.env}]`;

  switch (sub) {
    case 'create': {
      const p = parseCreate(opt, rand);
      if (p.error) return { content: p.error };
      if (!p.random && await store.get(CODES_ID, p.codes[0])) return { content: `\`${p.codes[0]}\` already exists ${where}. Pick another code.` };
      for (const id of p.codes) await store.put(CODES_ID, id, makeDefinition({ id, ...p.fields }).def);
      const reward = rewardText(p.fields.crystals, p.fields.cosmetics);
      const uses = p.fields.maxUses ? `${p.fields.maxUses} use${p.fields.maxUses > 1 ? 's' : ''} each` : 'unlimited uses';
      const until = p.fields.expires ? `, until ${p.fields.expires.slice(0, 10)}` : '';
      return {
        content: `Made ${p.codes.length} code${p.codes.length > 1 ? 's' : ''} ${where}: ${reward}, ${uses}${until}.\n\`\`\`\n${p.codes.join('\n')}\n\`\`\``,
        // Single-use codes are handed out one by one: never echo them into a shared channel.
        audit: p.random
          ? `${who} made ${p.codes.length} single-use code(s) ${where}: ${reward}${p.fields.note ? ` (${p.fields.note})` : ''}`
          : `${who} made \`${p.codes[0]}\` ${where}: ${reward}, ${uses}${until}`,
      };
    }
    case 'list': {
      const all = await store.list(CODES_ID);
      const named = all.filter((d) => !d.campaign).sort((a, b) => a.id.localeCompare(b.id));
      const claimed = all.length - named.length;
      if (!all.length) return { content: `No codes ${where}.` };
      return { content: fit([`Codes ${where}:`, ...named.map(codeLine), claimed ? `(+${claimed} claimed campaign codes: /code campaigns)` : ''].filter(Boolean)) };
    }
    case 'show': {
      const id = normalize(opt.code);
      const hit = wellFormed(id) ? await store.get(CODES_ID, id) : null;
      return { content: hit ? codeLine(hit.value) : `No code \`${id}\` ${where}.` };
    }
    case 'disable':
    case 'enable': {
      const id = normalize(opt.code);
      const off = sub === 'disable';
      if (!wellFormed(id) || !await store.get(CODES_ID, id)) return { content: `No code \`${id}\` ${where}.` };
      const changed = await store.update(CODES_ID, id, (d) => (d && d.disabled !== off ? { ...d, disabled: off } : null));
      if (!changed) return { content: `\`${id}\` is already ${off ? 'disabled' : 'enabled'} ${where}.` };
      return { content: `\`${id}\` ${off ? 'disabled' : 'enabled'} ${where}.`, audit: `${who} ${off ? 'disabled' : 'enabled'} \`${id}\` ${where}` };
    }
    case 'campaign-open': {
      const p = parseCampaign(opt);
      if (p.error) return { content: p.error };
      const made = makeCampaign(p.input, who, nowMs);
      if (made.error) return { content: made.error };
      const c = made.campaign;
      const existing = await store.get(CAMPAIGNS_ID, c.id);
      if (existing) {
        // Reopen / change: new terms, same claim list (nobody gets a second code from the same campaign).
        await store.update(CAMPAIGNS_ID, c.id, (old) => ({ ...c, claims: old?.claims || {}, redeemedBy: old?.redeemedBy || [], createdUtc: old?.createdUtc || c.createdUtc }));
      } else {
        await store.put(CAMPAIGNS_ID, c.id, c);
      }
      const verb = existing ? 'updated' : 'opened';
      return { content: `Campaign ${verb} ${where}:\n${campaignLine(c)}\nMembers run /claim to get their code.`, audit: `${who} ${verb} campaign ${where} ${campaignLine(c)}` };
    }
    case 'campaign-close': {
      const id = String(opt.id ?? '').trim().toLowerCase();
      if (!await store.get(CAMPAIGNS_ID, id)) return { content: `No campaign ${id} ${where}.` };
      const changed = await store.update(CAMPAIGNS_ID, id, (c) => (c && !c.disabled ? { ...c, disabled: true } : null));
      if (!changed) return { content: `Campaign ${id} is already closed ${where}.` };
      return { content: `Campaign ${id} closed ${where}. Codes already claimed keep working.`, audit: `${who} closed campaign ${id} ${where}` };
    }
    case 'campaigns': {
      const all = (await store.list(CAMPAIGNS_ID)).sort((a, b) => Number(a.disabled) - Number(b.disabled) || a.id.localeCompare(b.id));
      return { content: all.length ? fit([`Campaigns ${where}:`, ...all.map(campaignLine)]) : `No campaigns ${where}.` };
    }
    default:
      return { content: `Unknown subcommand "${sub}".` };
  }
}

/** /claim: every open campaign the member qualifies for, in each CLAIM_ENVS environment. */
export async function handleClaim(interaction, env, storeFor, nowMs = Date.now(), rand = undefined) {
  const member = interaction?.member;
  const userId = member?.user?.id;
  if (!userId) return { content: 'Use /claim in the server, not in a DM.' };
  const envs = String(env.CLAIM_ENVS || 'production').split(',').map((s) => s.trim()).filter((e) => ENVS.includes(e));
  const results = [];
  const made = [];

  for (const envName of envs) {
    const store = storeFor(envName);
    for (const campaign of await store.list(CAMPAIGNS_ID)) {
      const first = decideClaim(campaign, member, nowMs);
      if (first.kind === 'existing') { results.push({ campaign, env: envName, code: first.code, reused: true }); continue; }
      if (first.kind === 'skip') { results.push({ campaign, env: envName, reason: first.reason }); continue; }

      // Make the code first, then record the claim under the campaign's lock (re-checked there: cap, race).
      const code = randomCode(campaignPrefix(campaign.id), rand);
      await store.put(CODES_ID, code, claimDefinition(campaign, code, iso(nowMs)).def);
      let outcome = null;
      await store.update(CAMPAIGNS_ID, campaign.id, (c) => {
        outcome = decideClaim(c, member, nowMs);
        if (outcome.kind !== 'new') return null;
        return { ...c, claims: { ...(c.claims || {}), [userId]: code } };
      });
      if (outcome?.kind === 'new') {
        results.push({ campaign, env: envName, code });
        made.push(`${campaign.id} [${envName}]`);
      } else {
        // Lost a race (a double tap, or the cap filled): switch the unused code off.
        await store.update(CODES_ID, code, (d) => (d ? { ...d, disabled: true } : null));
        results.push(outcome?.kind === 'existing'
          ? { campaign, env: envName, code: outcome.code, reused: true }
          : { campaign, env: envName, reason: outcome?.reason || 'closed' });
      }
    }
  }
  // No audit line per claim (a join campaign would flood the staff channel): /code campaigns shows the counts.
  return { content: claimReply(results), made };
}
