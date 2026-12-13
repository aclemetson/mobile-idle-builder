// Cloudflare Worker: Discord /broadcast -> GitHub dev-broadcast.yml (#661), /wipe -> dev-wipe.yml.
// The Worker never touches Remote Config; the workflow (with the UGS secrets) does, and posts the
// result to DISCORD_DEV_WEBHOOK. Setup: scripts/discord/broadcast-worker/README.md.
// /code (staff) and /claim (members) work on redeem codes in Cloud Save directly (#569): the repo is public, so
// codes never pass through workflow inputs or logs.
// Cron triggers (wrangler.toml [triggers]) start the nightly audit and the forum sync, which GitHub's own schedule
// drops (src/timers.js).
//
// Secrets (wrangler secret put): DISCORD_PUBLIC_KEY, GITHUB_TOKEN (fine-grained, Actions: write on this repo),
//   UGS_PROJECT_ID, UGS_ENV_IDS (JSON env name -> id), UGS_REDEEM_KEY_ID, UGS_REDEEM_KEY_SECRET (ops-redeem-codes
//   service account), DISCORD_STAFF_WEBHOOK (optional).
// Vars (wrangler.toml): GITHUB_REPO, WORKFLOW_FILE, WIPE_WORKFLOW_FILE, WORKFLOW_REF, ALLOWED_ROLE_IDS,
//   CODE_STAFF_ROLE_IDS, CLAIM_ENVS, CODE_CHANNEL_IDS, CLAIM_CHANNEL_IDS.

import {
  EPHEMERAL, InteractionType, ResponseType, buildInputs, buildWipeInputs, hasAllowedRole, verifySignature,
} from './logic.js';
import { handleClaim, handleCode } from './commands.js';
import { channelRefusal } from './codes.js';
import { CloudSave } from './ugs.js';
import { dispatchesFor } from './timers.js';

const json = (obj, status = 200) =>
  new Response(JSON.stringify(obj), { status, headers: { 'Content-Type': 'application/json' } });

const reply = (content) => json({ type: ResponseType.MESSAGE, data: { content, flags: EPHEMERAL } });

async function dispatchWorkflow(env, workflow, inputs) {
  const url = `https://api.github.com/repos/${env.GITHUB_REPO}/actions/workflows/${workflow}/dispatches`;
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${env.GITHUB_TOKEN}`,
      Accept: 'application/vnd.github+json',
      'X-GitHub-Api-Version': '2022-11-28',
      'User-Agent': 'dev-broadcast-worker',
    },
    body: JSON.stringify({ ref: env.WORKFLOW_REF || 'main', inputs }),
  });
  if (res.status === 204) return null;
  return `GitHub returned HTTP ${res.status}: ${(await res.text()).slice(0, 200)}`;
}

async function editOriginal(interaction, content) {
  const url = `https://discord.com/api/v10/webhooks/${interaction.application_id}/${interaction.token}/messages/@original`;
  return fetch(url, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ content, allowed_mentions: { parse: [] } }),
  });
}

async function postAudit(env, content) {
  if (!env.DISCORD_STAFF_WEBHOOK || !content) return;
  const res = await fetch(env.DISCORD_STAFF_WEBHOOK, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ content: content.slice(0, 1900), allowed_mentions: { parse: [] } }),
  });
  if (!res.ok) console.error(`audit post failed: HTTP ${res.status}`);
}

/** /code and /claim: answer deferred within Discord's 3 s, work against Cloud Save, then edit the reply. */
function redeemCommand(interaction, env, ctx) {
  const name = interaction.data.name;
  const wrongChannel = channelRefusal(name, interaction.channel_id,
    name === 'claim' ? env.CLAIM_CHANNEL_IDS : env.CODE_CHANNEL_IDS);
  if (wrongChannel) return reply(wrongChannel);
  ctx.waitUntil((async () => {
    let out;
    try {
      const storeFor = (envName) => new CloudSave(env, envName);
      out = name === 'claim' ? await handleClaim(interaction, env, storeFor) : await handleCode(interaction, env, storeFor);
    } catch (e) {
      console.error(`/${name} failed: ${e?.stack || e}`);
      out = { content: `Something went wrong (${e?.message || e}). Try again in a minute.` };
    }
    console.log(`/${name} ${interaction.data?.options?.[0]?.name || ''} done${out.made?.length ? `, claimed ${out.made.join(', ')}` : ''}`);
    try {
      const res = await editOriginal(interaction, out.content);
      if (!res.ok) console.error(`reply edit failed: HTTP ${res.status} ${(await res.text()).slice(0, 200)}`);
      await postAudit(env, out.audit);
    } catch (e) {
      console.error(`reply edit error: ${e?.message || e}`);
    }
  })());
  return json({ type: ResponseType.DEFERRED_MESSAGE, data: { flags: EPHEMERAL } });
}

export default {
  async fetch(request, env, ctx) {
    if (request.method !== 'POST') return new Response('Not found', { status: 404 });

    const body = await request.text();
    const ok = await verifySignature(
      env.DISCORD_PUBLIC_KEY,
      request.headers.get('X-Signature-Ed25519'),
      request.headers.get('X-Signature-Timestamp'),
      body,
    );
    if (!ok) return new Response('Bad signature', { status: 401 });

    const interaction = JSON.parse(body);
    if (interaction.type === InteractionType.PING) return json({ type: ResponseType.PONG });
    if (interaction.type === InteractionType.APPLICATION_COMMAND && ['code', 'claim'].includes(interaction.data?.name))
      return redeemCommand(interaction, env, ctx);   // roles are checked per subcommand and env inside
    if (interaction.type !== InteractionType.APPLICATION_COMMAND || !['broadcast', 'wipe'].includes(interaction.data?.name))
      return reply('Unknown command.');
    const isWipe = interaction.data.name === 'wipe';
    const workflow = isWipe ? env.WIPE_WORKFLOW_FILE || 'dev-wipe.yml' : env.WORKFLOW_FILE;

    console.log(`/${interaction.data.name} ${interaction.data?.options?.[0]?.name} from roles [${interaction.member?.roles || []}]`);
    if (!hasAllowedRole(interaction, env.ALLOWED_ROLE_IDS))
      return reply('Only the dev team can use this.');

    const { inputs, summary, error } = isWipe ? buildWipeInputs(interaction) : buildInputs(interaction);
    if (error) return reply(error);

    // Answer within Discord's 3 s limit, then dispatch and edit the reply.
    // Every failure is logged (wrangler tail) and reported in the reply, so it never hangs on "thinking".
    ctx.waitUntil((async () => {
      let failure;
      try {
        failure = await dispatchWorkflow(env, workflow, inputs);
      } catch (e) {
        failure = `Dispatch error: ${e?.message || e}`;
      }
      console.log(failure ? `dispatch failed: ${failure}` : `dispatched by ${inputs.requested_by}`);
      const runs = `https://github.com/${env.GITHUB_REPO}/actions/workflows/${workflow}`;
      try {
        const res = await editOriginal(interaction, failure
          ? `Could not start the workflow. ${failure}`
          : `${summary}\nWorkflow started: <${runs}>. The result posts to the dev channel.`);
        if (!res.ok) console.error(`reply edit failed: HTTP ${res.status} ${(await res.text()).slice(0, 200)}`);
      } catch (e) {
        console.error(`reply edit error: ${e?.message || e}`);
      }
    })());
    return json({ type: ResponseType.DEFERRED_MESSAGE, data: { flags: EPHEMERAL } });
  },

  // Cron triggers: start the workflows GitHub's own schedule drops (src/timers.js).
  async scheduled(controller, env, ctx) {
    const jobs = dispatchesFor(controller.cron);
    if (!jobs.length) console.error(`timer: nothing to dispatch for cron "${controller.cron}"`);
    ctx.waitUntil(Promise.all(jobs.map(async ({ workflow, inputs, alert }) => {
      let failure;
      try {
        failure = await dispatchWorkflow(env, workflow, inputs);
      } catch (e) {
        failure = `Dispatch error: ${e?.message || e}`;
      }
      console.log(failure ? `timer: ${workflow} failed: ${failure}` : `timer: dispatched ${workflow}`);
      if (failure && alert) await postAudit(env, `Timer could not start ${workflow}. ${failure}`);
    })));
  },
};
