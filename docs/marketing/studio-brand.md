# Clemtek Softworks: studio brand and marketing setup

Clemtek Softworks is the studio. Quantum Foundry is its first game. Every account, address and tool is set up
once at the studio level, so a second game only adds a page, a hashtag and a Discord category. It never adds a
new set of accounts.

> Decided 2026-12-05: studio-only social accounts, the studio website at clemteksoftworks.com, and Postiz
> already live at social.clemteksoftworks.com. Nothing was claimed under the game name before this, so nothing
> needs migrating.

## 1. Names and handles

| What | Value | Notes |
|---|---|---|
| Studio name | **Clemtek Softworks** | Always these two words, capital C and S. Never "ClemTek" or "Clemtek Software". |
| Handle | **@clemteksoftworks** | Use it everywhere it fits. |
| Short handle | **@ClemtekSW** | Only where 16 characters is too long. X allows 15, so X uses this (claimed 2026-12-06; @clemteksoft was the plan). |
| Bluesky | **@clemteksoftworks.com** | A domain handle, verified by a DNS TXT record on Cloudflare. It is free, and no one can squat it. |
| Domain | **clemteksoftworks.com** | Registered on Cloudflare. |
| Game names | Quantum Foundry, ... | Game names are hashtags and website pages. They are never account handles. |

Claim the handle on every priority 1 and 2 platform in section 3. Bluesky, LinkedIn, Threads and Facebook wait
until marketing needs them (decided 2026-12-06): none of them can be lost meanwhile (see section 3).

## 2. Domain map

| Address | What lives there | Status |
|---|---|---|
| `clemteksoftworks.com` | Studio home: the games, the socials, and a contact link. This is the link hub that every bio points to. | live |
| `clemteksoftworks.com/quantum-foundry` | Game page: store badges, trailer, Discord and beta sign-up | live |
| `clemteksoftworks.com/quantum-foundry/press` | Press kit: fact sheet, screenshots, logo, icon, trailer | live, v1 (k4: trailer and late-game screenshots still to add) |
| `clemteksoftworks.com/privacy` | Privacy policy for every game, with a section for each game where they differ | live; the old GitHub Pages URL redirects here |
| `clemteksoftworks.com/terms` | Terms of service. The TikTok app audit needs it. Virginia law. | live (draft, review before launch) |
| `social.clemteksoftworks.com` | Postiz (self-hosted, `docs/runbooks/postiz-self-host.md`) | live |

The site is static on Cloudflare Pages in its own private repo (`aclemetson/clemteksoftworks-site`), because it
outlives any single game. It went live on 2026-12-05. A push to `main` deploys it.

### Email (Cloudflare Email Routing, forwarding to the studio Gmail)

| Address | Use |
|---|---|
| `hello@` | Bios, the website, general contact |
| `press@` | Press pitches and the press kit |
| `support@` | Player support: the privacy policy, store listings and the in-game feedback link |
| `dev@` | Developer and platform accounts (Postiz apps, Play Console, App Store Connect, ad networks) |

Email Routing only receives mail. To reply from these addresses, each one is a Gmail "Send mail as" address over
Gmail's SMTP with an app password, and the SPF record includes `_spf.google.com`. Live since 2026-12-05; the
in-game feedback link and the privacy policy use `support@`.

## 3. Accounts

| Platform | Account | Priority | Role |
|---|---|---|---|
| TikTok | @clemteksoftworks | 1 | Main clip channel: belts, fusion, satisfying factory loops |
| YouTube | @clemteksoftworks | 1 | Shorts, trailers, store promo videos. Make one playlist for each game. |
| Instagram | @clemteksoftworks | 1 | Reels cross-posts. It also enables Threads and the Meta business account. |
| Reddit | u/clemteksoftworks | 1 | The dev account for Feedback Friday and launch posts. Reddit stays manual because of each subreddit's rules. |
| Discord | Clemtek Softworks server | 1 | Live (#533). See section 6. |
| Bluesky | @clemteksoftworks.com | later | Gamedev crowd and devlogs. A domain handle, so it can't be squatted. |
| X | @ClemtekSW | 2 | Indie dev and press contacts |
| LinkedIn | Clemtek Softworks company page | later | For the press push. Studio news, and the portfolio for employers. It also gives the studio a credible presence for press. |
| Threads | Comes with Instagram | later | One tap from Instagram when wanted |
| Facebook page | Clemtek Softworks | later | Not for posting. Make it for a Meta paid test (soft launch), or if Postiz needs it to post to Instagram. |
| Google Play developer name | Clemtek Softworks | - | Check that the Play Console and App Store Connect seller names match |

## 4. Voice and content mix

**Voice:** one person building games in public. First person ("I'm building..."), plain and curious, with no hype
words. The studio is the maker, and each game is the thing being made.

**Content mix while there is one game:**

| Share | Type | Example |
|---|---|---|
| ~70% | Game clips | A proton being made on the belt; a factory zoom-out |
| ~20% | Devlog / behind the scenes | "What I changed this week"; Blender to Unity; music from `scripts/music/` |
| ~10% | Studio | Milestones, the logo sting, the tools (Postiz, the AI playtest harness) |

**Tags:** every post about a game carries the game's hashtag (`#QuantumFoundry`) plus 2 or 3 topic tags
(`#idlegame #gamedev #indiedev`). This lets one account hold several games: people find a game through its tag
and its YouTube playlist, not through a handle.

**Openers:** start every clip with the studio logo sting (`scripts/clemtek_logo/`, about 1 s cut) or with nothing.
Never start a clip on a title card. The first second has to be gameplay.

## 5. Postiz

One Postiz workspace with one set of channels: the studio accounts in section 3. Customers (groups) are not
needed while all games share one set of accounts. Tell games apart with Postiz post tags (`quantum-foundry`), so
analytics can be filtered by game. Create a group only if a game later gets its own account somewhere (for
example a game-specific TikTok if one clip format takes off).

## 6. Discord

Discord has no parent and child servers. The closest feature is **announcement channel following**: a message
published in one server's announcement channel is copied into any server that follows it.

**Now:** one server named **Clemtek Softworks** (layout decided 2026-12-06; the full spec is
`docs/community/discord-server.md`):
- `STUDIO`: #welcome, #rules, #announcements (an announcement channel; it also carries the devlogs), #general
- `QUANTUM FOUNDRY`: #patch-notes, #strategy, #screenshots, #league-results
- `FEEDBACK` and `BETA` stay as they are: they belong to Quantum Foundry, the only game so far
- Each game keeps its own bot. Foundry Bot is Quantum Foundry's and keeps its name
- No game role yet. With a second game, add the onboarding question "Which games do you play?", whose answers
  give each game's role, which shows that game's categories

**If a game outgrows its category** (thousands of members, or its own moderators), give it its own server. That
server follows the studio #announcements, so studio news still reaches everyone, and the studio server links to it.
Discord's per-server ranking and recommendations are the same either way. One server keeps the community in one
place, and that matters more for a solo developer.

The forum sync bot and webhooks keep working when the server or categories are renamed: channel and webhook IDs
don't change. Discord Check (`scripts/discord/validate_server.py`) does look categories up by name, so it changes
with the server.

## 7. Adding a new game

1. Add `clemteksoftworks.com/<game>` and `/<game>/press` from the Quantum Foundry pages as a template.
2. Add a section for the game to `/privacy` if it collects anything different.
3. Choose a hashtag, make a YouTube playlist, and add a Postiz tag.
4. Add Discord categories for the game (channels, feedback, beta), a role and an onboarding answer (the first
   time, also add the question and a Quantum Foundry role), the game's own bot, and the categories to Discord Check.
5. Copy `docs/marketing/marketing-plan.md` into the new game's repo. Its audiences and channels are game-specific, but the accounts are not.
6. Link the new game from every other game's press kit and from the studio home page ("more from Clemtek Softworks").

## Review log

| Date | Change |
|---|---|
| 2026-12-06 | No #devlog channel: devlogs go in #announcements |
| 2026-12-06 | X claimed as @ClemtekSW; social tiles added to the clemteksoftworks.com home page |
| 2026-12-06 | Bluesky, LinkedIn, Threads and Facebook deferred until marketing needs them |
| 2026-12-06 | Discord layout: STUDIO + QUANTUM FOUNDRY categories, FEEDBACK/BETA unchanged, a bot per game, no game role until a second game |
| 2026-12-05 | Site and studio email live; game contact moved to support@ and the privacy URL to clemteksoftworks.com/privacy/ |
| 2026-12-05 | Studio-first setup decided: studio-only accounts, clemteksoftworks.com site, one Discord server with game categories |
