# Sign in with Apple: setup (issue #564)

The code ships in two parts: the iOS sign-in (`AppleSignIn.mm`, `AppleSignInBridge`, `UGSCloudSaveService.SignInWithAppleAsync`, Settings `btn-apple-sign-in`, `IOSAppleSignInPostProcess`) and the Cloud Code token handling (`StoreAppleToken`, revoke in `DeleteMyData`). Spec: `docs/agents/tasks/feature-sign-in-with-apple.md`. These steps are manual, once.

## 1. Apple Developer portal

1. **Identifiers -> `com.clemtek.mobileidlebuilder` -> Capabilities:** tick **Sign in with Apple** (as a primary App ID) and save. The iOS CI lane signs automatically (`-allowProvisioningUpdates` with the App Store Connect API key, `ci-setup.md`), so the next archive picks the capability up; there is no profile to download.
2. **Keys -> +:** name it "Sign in with Apple (revocation)", tick **Sign in with Apple**, Configure -> primary App ID `com.clemtek.mobileidlebuilder`, save, **download the `.p8` once**. Note the **Key ID** and your **Team ID** (Membership).

## 2. Unity Cloud: Authentication

For **development and production**: Player Authentication -> Identity providers -> Add -> **Apple ID**, client id (Bundle ID) `com.clemtek.mobileidlebuilder`. Without it `LinkWithAppleAsync` fails and the Settings row shows the error.

## 3. Unity Cloud: Cloud Code secrets (part 2)

Secret Manager, per environment (development and production):

| Secret | Value |
|---|---|
| `APPLE_TEAM_ID` | Team ID |
| `APPLE_KEY_ID` | Key ID of the key from step 1.2 |
| `APPLE_PRIVATE_KEY` | the whole `.p8` file contents, including the BEGIN/END lines |

Then redeploy the module (`pve-backend-setup.md`). Without the secrets, sign-in still works; `StoreAppleToken` logs "not configured" and account deletion skips the revoke.

## 4. The button logo

Download the **Sign in with Apple** resources from https://developer.apple.com/design/resources/ (a `.dmg`; on Windows, 7-Zip extracts it). Take the **white, logo-only** PNG: the mark centred on a black square with Apple's padding (the committed one is 132 x 132). Save it as `Assets/Resources/UI/apple_logo.png`; `SignInButtonStyle` loads it by path and draws it 44 x 44, the button's height, so on the black button only the mark shows. Import: Default, no mipmaps, clamp. Until it is there the button shows the title only, which App Review may flag. (Committed 2026-11-29.)

## 5. Check on a device (TestFlight)

1. Fresh install -> Settings -> **Sign in with Apple** -> the Settings row reads "Apple: ..." and the progress stays.
2. Delete the app, reinstall, Settings -> Sign in with Apple -> the same Player ID and save come back (save-choice prompt if the new install has progress).
3. Settings -> Delete account -> the Cloud Code log shows `[Apple] revoked`; Settings -> Apple ID -> Sign in with Apple on the iPhone no longer lists the game.
