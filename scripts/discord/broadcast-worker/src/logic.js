// Pure helpers for the /broadcast (#661) and /wipe Discord commands. No Worker globals, so node --test covers them.

export const InteractionType = { PING: 1, APPLICATION_COMMAND: 2 };
export const ResponseType = { PONG: 1, MESSAGE: 4, DEFERRED_MESSAGE: 5 };
export const EPHEMERAL = 64;

export const MAX_MESSAGE = 1000;
export const MAX_TITLE = 80;
export const MAX_HOURS = 720;

const hexToBytes = (hex) => new Uint8Array((hex.match(/../g) || []).map((b) => parseInt(b, 16)));

/** Discord request signature check (Ed25519 over timestamp + raw body). Never throws. */
export async function verifySignature(publicKeyHex, signatureHex, timestamp, body, subtle = crypto.subtle) {
  if (!publicKeyHex || !signatureHex || !timestamp) return false;
  try {
    const key = await subtle.importKey('raw', hexToBytes(publicKeyHex), { name: 'Ed25519' }, false, ['verify']);
    return await subtle.verify('Ed25519', key, hexToBytes(signatureHex), new TextEncoder().encode(timestamp + body));
  } catch {
    return false;
  }
}

/** True when the invoking guild member holds one of the comma-separated allowed role ids. */
export function hasAllowedRole(interaction, allowedRoleIds) {
  const allowed = String(allowedRoleIds || '').split(',').map((s) => s.trim()).filter(Boolean);
  const roles = interaction?.member?.roles || [];
  return allowed.length > 0 && roles.some((r) => allowed.includes(r));
}

export function invokerName(interaction) {
  const u = interaction?.member?.user || interaction?.user || {};
  return u.global_name || u.username || 'unknown';
}

/**
 * Turns the /broadcast interaction into dev-broadcast.yml workflow inputs.
 * Returns { inputs, summary } or { error }.
 */
export function buildInputs(interaction) {
  const sub = interaction?.data?.options?.[0];
  if (!sub) return { error: 'Use /broadcast send or /broadcast clear.' };
  const opt = Object.fromEntries((sub.options || []).map((o) => [o.name, o.value]));
  const requestedBy = invokerName(interaction);

  if (sub.name === 'clear') {
    return {
      inputs: { clear: 'true', requested_by: requestedBy },
      summary: 'Clearing the dev broadcast.',
    };
  }
  if (sub.name !== 'send') return { error: `Unknown subcommand "${sub.name}".` };

  const message = String(opt.message ?? '').trim();
  const title = String(opt.title ?? '').trim();
  const minVersion = String(opt.min_version ?? '').trim();
  const hours = opt.hours === undefined ? 0 : Number(opt.hours);

  if (!message) return { error: 'The message is empty.' };
  if (message.length > MAX_MESSAGE) return { error: `The message is longer than ${MAX_MESSAGE} characters.` };
  if (title.length > MAX_TITLE) return { error: `The title is longer than ${MAX_TITLE} characters.` };
  if (!Number.isFinite(hours) || hours < 0 || hours > MAX_HOURS) return { error: `hours must be 0 to ${MAX_HOURS}.` };
  if (minVersion && !/^\d+\.\d+\.\d+$/.test(minVersion)) return { error: 'min_version must look like 0.6.207.' };

  const inputs = { message, requested_by: requestedBy, clear: 'false' };
  if (title) inputs.title = title;
  if (hours > 0) inputs.expires_in_hours = String(hours);
  if (minVersion) inputs.min_version = minVersion;

  const extras = [hours > 0 ? `expires in ${hours} h` : 'no expiry', minVersion ? `builds >= ${minVersion}` : null]
    .filter(Boolean).join(', ');
  return { inputs, summary: `Sending "${title || 'Message from the developer'}" to dev builds (${extras}).` };
}

export const WIPE_MIN_MINUTES = 10; // open games poll every 5 minutes, so all of them see the warning first
export const WIPE_MAX_DAYS = 30;

/** "YYYY-MM-DD HH:MM" (UTC) as ms, or NaN. Rejects dates JavaScript would roll over, like 02-31. */
export function parseUtc(text) {
  const m = /^(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2})$/.exec(String(text ?? '').trim());
  if (!m) return NaN;
  const ms = Date.parse(`${m[1]}T${m[2]}:00Z`);
  return Number.isFinite(ms) && new Date(ms).toISOString().startsWith(`${m[1]}T${m[2]}`) ? ms : NaN;
}

/** Turns the /wipe interaction into dev-wipe.yml workflow inputs. Returns { inputs, summary } or { error }. */
export function buildWipeInputs(interaction, nowMs = Date.now()) {
  const sub = interaction?.data?.options?.[0];
  const requestedBy = invokerName(interaction);
  if (sub?.name === 'cancel')
    return { inputs: { cancel: 'true', requested_by: requestedBy }, summary: 'Cancelling the tester wipe.' };
  if (sub?.name !== 'schedule') return { error: 'Use /wipe schedule or /wipe cancel.' };

  const opt = Object.fromEntries((sub.options || []).map((o) => [o.name, o.value]));
  const at = parseUtc(opt.utc);
  const note = String(opt.note ?? '').trim();
  if (Number.isNaN(at)) return { error: 'utc must look like 2026-12-05 18:00.' };
  if (at < nowMs + WIPE_MIN_MINUTES * 60e3) return { error: `The wipe must be at least ${WIPE_MIN_MINUTES} minutes from now (UTC).` };
  if (at > nowMs + WIPE_MAX_DAYS * 864e5) return { error: `The wipe must be within ${WIPE_MAX_DAYS} days.` };
  if (note.length > 500) return { error: 'The note is longer than 500 characters.' };

  const utc = new Date(at).toISOString().slice(0, 16).replace('T', ' ');
  const inputs = { at_utc: utc, cancel: 'false', requested_by: requestedBy };
  if (note) inputs.note = note;
  const s = at / 1000;
  return {
    inputs,
    summary: `Scheduling a wipe of all internal testers' progress for <t:${s}:F> (<t:${s}:R>). Undo with /wipe cancel.\n`
      + 'To also send a push, paste this into a Unity campaign (development):\n'
      + `> **Test progress reset**\n> All test progress resets ${utc} UTC. Open the game for your local time.`,
  };
}

/** Slash-command definition registered by register.mjs. */
export const COMMAND = {
  name: 'broadcast',
  description: 'Send a one-time message to dev builds on their next app open',
  dm_permission: false,
  default_member_permissions: '0', // hidden from everyone until a server admin allows a role (Integrations)
  options: [
    {
      type: 1, name: 'send', description: 'Send a new message (replaces the current one)',
      options: [
        { type: 3, name: 'message', description: 'Message body', required: true, max_length: MAX_MESSAGE },
        { type: 3, name: 'title', description: 'Title (blank = "Message from the developer")', max_length: MAX_TITLE },
        { type: 10, name: 'hours', description: 'Expire after this many hours (blank = never)', min_value: 0, max_value: MAX_HOURS },
        { type: 3, name: 'min_version', description: 'Only builds at this version or newer, e.g. 0.6.207' },
      ],
    },
    { type: 1, name: 'clear', description: 'Clear the current message' },
  ],
};

export const WIPE_COMMAND = {
  name: 'wipe',
  description: 'Reset the progress of every internal tester at a set time',
  dm_permission: false,
  default_member_permissions: '0',
  options: [
    {
      type: 1, name: 'schedule', description: 'Warn testers now and reset everyone at this time',
      options: [
        { type: 3, name: 'utc', description: 'When, in UTC: 2026-12-05 18:00', required: true, max_length: 16 },
        { type: 3, name: 'note', description: 'Extra text for the warning', max_length: 500 },
      ],
    },
    { type: 1, name: 'cancel', description: 'Cancel the scheduled wipe' },
  ],
};

// /code and /claim (redeem codes, #569) are defined in codes.js.
export const COMMANDS = [COMMAND, WIPE_COMMAND];
