// Registers (or updates) the /broadcast and /wipe guild commands. Run once, and again after changing them:
//   DISCORD_APP_ID=... DISCORD_BOT_TOKEN=... DISCORD_GUILD_ID=... node register.mjs
import { COMMANDS } from './src/logic.js';

const { DISCORD_APP_ID: app, DISCORD_BOT_TOKEN: token, DISCORD_GUILD_ID: guild } = process.env;
if (!app || !token || !guild) {
  console.error('Set DISCORD_APP_ID, DISCORD_BOT_TOKEN and DISCORD_GUILD_ID.');
  process.exit(1);
}

for (const command of COMMANDS) {
  const res = await fetch(`https://discord.com/api/v10/applications/${app}/guilds/${guild}/commands`, {
    method: 'POST',
    headers: { Authorization: `Bot ${token}`, 'Content-Type': 'application/json' },
    body: JSON.stringify(command),
  });
  console.log(`/${command.name}: HTTP ${res.status}`);
  if (!res.ok) {
    console.error((await res.text()).slice(0, 500));
    process.exit(1);
  }
}
