# Store Privacy Declarations — Play Console App content + App Store privacy

Answers for the store forms, worked out from what the code and SDKs actually collect. Keep this in step with
`docs/privacy-policy.html` (the stores check the two against each other) and update both when a new SDK or
data type ships. Issues: #163 (Play Console), #176 (App Store).

## What the game collects (source of truth for both stores)

| Data | Collected by | Linked to the player | Shared with third parties | Purpose |
|---|---|---|---|---|
| Player ID (UGS) | UGS Authentication | yes | no (service provider) | Account, cloud save |
| Google account id (optional link) | Google Sign-In -> UGS | yes | no | Account restore |
| Apple ID (optional link, iOS; #564) | Sign in with Apple -> UGS; Apple refresh token in protected Cloud Save, only to revoke the link on account deletion | yes | no | Account restore |
| Email address of a linked Google or Apple account (optional) | In the sign-in token sent to UGS Authentication | yes | no | Account restore |
| Player name (PvE leagues) | `PlayerNameService` -> Cloud Code | yes | no, but shown to other players | Tournament standings |
| Game progress | UGS Cloud Save | yes | no | Cloud save |
| Gameplay analytics (incl. tutorial steps, rewarded-ad use, purchases by product and price, league entries, feedback-link use; #567; sessions, frame rate, device model, OS, memory, language: step 2; load time, factory size at the slowest moment, heap peak, low-memory warnings, heat level and battery level: beta performance fields, 2026-12-21, covered by the Diagnostics / Performance data rows below) | UGS Analytics, and our own store on Cloudflare (`StudioSink`, #864, behind `analytics.studio.enabled`); only while `analytics.enabled` **and** the player allowed it in the privacy choice, f2 | yes (player id) | no (Cloudflare is our processor) | Balancing, performance |
| Crash and diagnostic reports | Cloud Diagnostics | device/app info | no | Bug fixing |
| Advertising ID (GAID / IDFA) + device and network info | LevelPlay and mediated networks | yes | **yes** (ad networks) | Ads, ad measurement, fraud prevention |
| Purchase history | Google Play Billing / StoreKit via Unity IAP; product and price also in UGS Analytics (`iap_purchase`, #567) | yes | no | Deliver purchases, refunds, Analytics |
| Push notification token | Unity Push Notifications | yes | no | Notifications |

Policy URL: https://clemteksoftworks.com/privacy/ (Cloudflare Pages from the `clemteksoftworks-site`
repo; a push to its `main` is live in about a minute). The old GitHub Pages URL redirects there. The policy covers every row above
as of 2026-12-01 (purchase history used for analytics since #567; the privacy choice since f2).

**Privacy choice (f2, #536, 2026-12-01).** Every player answers a first-launch card (both off until turned on,
Decline all and Accept all side by side; Settings > Privacy changes it): **personalised ads** (LevelPlay GDPR
consent per network and the CCPA "do not sell" flag; iOS ATT is only asked after a yes) and **gameplay
analytics** (UGS Analytics collects only after a yes). That makes analytics **optional** in the store forms below,
and our own card serves as the consent mechanism. Google's certified consent tool (UMP / IAB TCF) is only needed
if Google demand (AdMob) is added to mediation; revisit this section then.

Everything goes over HTTPS (all UGS, LevelPlay and store endpoints), so **encrypted in transit: yes**.
Deletion: in the app (Settings > Delete account: account, cloud save and league data, immediately) or by email
request (also covers analytics records). For the Play "delete account" URL use
https://clemteksoftworks.com/privacy/#delete. Apple: in-app account deletion is
required for apps with account creation (Guideline 5.1.1(v)); the Settings button covers it.

The Google account email and the Apple email (often a private relay address) are kept on the device (PlayerPrefs,
shown in Settings), but the sign-in token sent to UGS Authentication can contain them too, so both store forms
declare the email address (f5, 2026-12-04).

## Google Play: Policy and programs -> App content

### Data safety

Data collected (and processed ephemerally: no):

| Play category -> type | Collected | Shared | Required / optional | Purposes |
|---|---|---|---|---|
| Location -> Approximate location | yes | **yes** | required | Analytics, Fraud prevention, Advertising or marketing |
| Personal info -> User IDs | yes | no | required | App functionality, Account management |
| Personal info -> Email address | yes | no | optional (only with Google or Apple sign-in) | App functionality, Account management |
| Personal info -> Name (player name) | yes | no | optional (only PvE) | App functionality |
| Financial info -> Purchase history | yes | no | optional | App functionality, Analytics |
| App activity -> App interactions | yes | no | optional (privacy choice: gameplay analytics) | Analytics |
| App activity -> Other actions (gameplay, ad interactions) | yes | **yes** | required | App functionality, Analytics, Fraud prevention, Advertising or marketing |
| App info and performance -> Crash logs | yes | no | required | Analytics |
| App info and performance -> Diagnostics | yes | no | required | Analytics, Fraud prevention, Advertising or marketing |
| Device or other IDs | yes | **yes** | required | App functionality (push), Analytics, Fraud prevention, Advertising or marketing |

- The LevelPlay rows (approximate location, ad interactions under Other actions, diagnostics, device IDs) follow
  Unity's [LevelPlay Google Data Safety Questionnaire](https://docs.unity.com/en-us/grow/levelplay/platform/legal-resources/google-data-safety-questionnaire),
  which marks them required. Re-check it when the LevelPlay SDK is updated.
- Feedback emails are sent from the player's own mail app, so they are not collected by the app.
- Account creation method: **OAuth** (Google Sign-In; Sign in with Apple later, #564). Partial deletion without
  deleting the account: **No**.

### Ads

Contains ads: **Yes** (rewarded only, opt-in).

### Advertising ID

Uses advertising ID: **Yes**, for Advertising or marketing and Analytics. The `AD_ID` permission is merged in
from `play-services-ads-identifier`; confirm in the bundle (`docs/runbooks/levelplay-ads-setup.md` section 4).

### Content rating (IARC questionnaire)

Category: Game. Answers: no violence, no sexual content, no profanity, no drugs/alcohol/tobacco, no
gambling or simulated gambling (crystals are bought currency but there are no random paid rewards), no
unrestricted internet access. Users interact: **yes**, player names are visible to other players in PvE
leagues (no chat). Digital purchases: **yes**. Shares location: no.

### Target audience and content

Pick **13 and over** only (13-15, 16-17, 18+). Choosing an under-13 band puts the app under the Families
policy, which restricts the ad networks we can mediate. Appeals to children: no.

### App access

**All functionality is available without special access.** Sign-in is anonymous; Google linking is optional.

### Other declarations

Government app: no. Financial features: no. Health: no. News: no. Data deletion: link to the policy section.

## App Store Connect: App Privacy

Data used to track you (needs the ATT prompt, which `AdConsent` shows):

- **Identifiers -> Device ID** (IDFA, only when the player allows tracking): Third-party advertising.

Data linked to you:

| Apple category -> type | Purposes |
|---|---|
| Location -> Coarse location (from the IP address) | App functionality, Analytics, Third-party advertising |
| Identifiers -> User ID | App functionality, Analytics |
| Contact info -> Name (player name) | App functionality |
| Contact info -> Email address (optional Google or Apple sign-in) | App functionality |
| Purchases -> Purchase history | App functionality, Analytics |
| Usage data -> Product interaction | Analytics, Third-party advertising |
| Usage data -> Advertising data | Third-party advertising |
| Other data -> Gameplay content | App functionality |
| Identifiers -> Device ID (push token, analytics device id) | App functionality, Analytics |
| Diagnostics -> Performance data | App functionality, Analytics, Third-party advertising |
| Diagnostics -> Other diagnostic data | App functionality, Analytics |

Data not linked to you:

| Apple category -> type | Purposes |
|---|---|
| Diagnostics -> Crash data | App functionality, Analytics |

Also on iOS:

- `NSUserTrackingUsageDescription` and the ATT request ship in the build (`IOSTrackingPostProcess`, `AdConsent`).
- Privacy manifests: the app target's own (`Assets/Scripts/Editor/IOSPrivacyManifest.cs`, f5: the
  data types in the table above; edit `IOSPrivacyManifest.DataTypes` whenever this table changes), Unity's
  for UnityFramework, and the IronSource pod's. All three are in the archive
  (checked in build 0.6.277 from the CI Xcode project and archive log).
- Xcode's **Generate Privacy Report** lists more than the table above, because Unity's service packages declare
  everything they could collect: other contact info, customer support, other usage data and other
  data types, plus purchase history as tracking. Compare the report with the table, and answer the form from what
  the game does. The LevelPlay rows follow Unity's
  [Apple privacy questionnaire](https://docs.unity.com/en-us/grow/levelplay/platform/legal-resources/apple-privacy-questionnaire)
  (the ad SDKs' own manifests list no data types). Re-check both when a Unity or ad package is updated.
- Age rating questionnaire: no objectionable content in any category; declare in-app purchases and that
  player names are visible to other players (user-generated content, no chat).
