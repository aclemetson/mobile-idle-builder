# Feature: Sign in with Apple (iOS) — issue #564

**Status:** built 2026-11-29: client PR #630 (`feat/sign-in-with-apple`), Cloud Code on `feat/apple-token-revocation` (stacked), into `integration/2026-11-29`. Not checked on a device yet (needs the manual setup below and an iOS build).
**Size:** M (2 PRs).
**Required reading:** `architecture.md`, `save-system.md` (Cross-device saves), `tasks/feature-account-deletion.md`, `../runbooks/pve-backend-setup.md` (Cloud Code deploy).

## Why

App Review guideline 4.8: an app that offers Google sign-in must also offer an equivalent privacy-focused login. Without Sign in with Apple the public App Store submission can be rejected (TestFlight is not affected). Apple also expects an app with Sign in with Apple and in-app account deletion to revoke the user's Apple tokens when the account is deleted.

## Decisions (user, 2026-11-29)

- Own native bridge on AuthenticationServices (`Assets/Plugins/iOS/AppleSignIn.mm`, polling like `TrackingAuthorization.mm`), no third-party plugin.
- Apple only on iOS, from Settings only (Apple has no silent sign-in; a reinstall restores the save by tapping the button, which switches to the player that owns the Apple ID).
- Token revocation is in scope: Cloud Code exchanges the one-time authorization code for a refresh token at sign-in and revokes it in `DeleteMyData`.
- Button logo: Apple's official logo asset, supplied by the user at `Assets/Resources/UI/apple_logo.png` (white logo, transparent background). Without it the button shows text only.

## Client (PR 1)

- `CloudAccountKind.Apple` (appended), `AccountLinkOutcome` (was `GoogleSignInOutcome`; `AlreadyLinked` was `AlreadyGoogle`), `AccountProvider { Google, Apple }`, `AppleCredential`.
- `UGSCloudSaveService.AppleAuthProvider` (set by `AppleSignInBridge` on iOS devices), `SignInWithAppleAsync()`: link to the guest, or on `AccountAlreadyLinked` switch to the owning player (shared with Google). Identity check reads `apple.com` as well as `google.com`; a player with Apple is not silently linked to Google.
- `SaveManager.SignInFromSettings(provider, onDone)` replaces the Google-only routine.
- Settings: `btn-apple-sign-in` (black, Apple button style) on iOS for guests.
- Xcode: `IOSAppleSignInPostProcess` adds AuthenticationServices and the Sign in with Apple entitlement into the project's entitlements file (the one the notifications package uses).

## Cloud Code (PR 2)

- `StoreAppleToken(authorizationCode)`: client secret = ES256 JWT (kid = key id, iss = team id, sub = bundle id, aud = https://appleid.apple.com) signed with the .p8 key; POST /auth/token; keep the refresh token in protected player data `apple_refresh_token`.
- `DeleteMyData`: revoke (POST /auth/revoke, token_type_hint refresh_token) before deleting the data; a failed revoke is logged and does not block deletion.
- Secrets (Cloud Code Secret Manager, per environment): `APPLE_TEAM_ID`, `APPLE_KEY_ID`, `APPLE_PRIVATE_KEY` (.p8 contents). Client id = the iOS bundle id `com.clemtek.mobileidlebuilder`.

## Manual setup (user)

1. Apple Developer: enable Sign in with Apple on the App ID; regenerate the provisioning profiles CI uses.
2. Apple Developer: create a Sign in with Apple key (.p8), note the Key ID and Team ID.
3. UGS Authentication (development + production): enable the Apple ID provider with the bundle id.
4. Cloud Code Secret Manager: add the three secrets; redeploy the module.
5. Drop the official Apple logo at `Assets/Resources/UI/apple_logo.png`.

## Acceptance

- Fresh iOS install: Settings > Sign in with Apple links the guest; a reinstall + tap restores the same save.
- Linking keeps the guest's save; an Apple ID already used switches with the save-choice prompt.
- Delete account revokes the Apple token and deletes the player.
- Privacy policy and store declarations mention Apple.
