# Social sign-in and two-factor authentication

SocialButterfly runs its own customer (B2C) sign-in: email or username plus password, one-time codes by email, password reset, and email verification. On top of that it adds:

* **"Continue with Google / GitHub / Facebook / Apple"** for sign-up, sign-in and connecting accounts in Settings.
* **Two-factor authentication (MFA)** with an authenticator app (TOTP, RFC 6238) and ten one-time recovery codes.

(Azure AD B2C itself no longer accepts new customers; Microsoft's successor is Entra External ID. This app keeps its own accounts instead, so guardian consent, bot defence and its branded pages stay as they are.)

## How it works

```
Browser ──GET /api/auth/external/google──▶ API ──302──▶ accounts.google.com
        ◀───────────── 302 /signin-google?code=…&state=… ─────────────┘
API: exchanges the code, puts the identity in a 15-minute HttpOnly "sb_external" cookie
     ──302 /api/auth/external/complete──▶ match or create the account ──▶ normal session cookie
```

* **Matching accounts.** A provider identity is stored by the provider's stable user id, never by email. An existing account is joined automatically **only** when the provider verified the email address (Google and Apple report this; for GitHub the app reads your *verified primary* address). Facebook doesn't say whether an address is verified, so if a Facebook address matches an existing account, the member is asked to log in with their password and connect Facebook from **Settings → Sign-in & 2FA**.
* **Pre-registration takeover is blocked.** If someone registered an address but never confirmed it, and the real owner then signs in with a provider that verified that address, every way in that the previous holder set up is removed: the password, other social links, the phone number, two-factor (secret and recovery codes) and outstanding one-time codes. Their sessions also end.
* **Email changes need the new address's code.** Settings sends a code to the new address (`POST /api/Account/me/email`). The account keeps its current email until that code is entered (`POST /api/Account/me/email/confirm`), so no account ever holds an address its member hasn't proven. `PUT /api/Account/me/settings` and the legacy `PUT /api/Account` refuse to set a new address directly; they can still remove an optional email.
* **New members** finish sign-up on `/register?social=1`: birthday (minimum-age and guardian rules still apply), username and terms. A provider-verified address needs no email code. Otherwise, or when the provider shares no email at all (GitHub, Apple "Hide my email"), the member confirms an address with the usual code.
* **Every sign-in passes the same checks.** Social, password, one-time code and password reset all go through `UserService.ToLoginResponse`: suspended accounts, missing guardian consent and unconfirmed emails are refused, and MFA is required when it's turned on.
* **No provider tokens are stored.** The app only keeps the provider name, the provider's user id and the address shown in Settings.
* **Unlinking** is refused when that provider is the member's only way to log in. They set a password first with *Forgot password?*.
* **Several API replicas.** OAuth state and the `sb_external` cookie are protected with ASP.NET Data Protection keys kept in Redis (`sb:dataprotection-keys`), so a sign-in may start on one replica and finish on another.

## MFA

* **Setup** (Settings → Sign-in & 2FA → *Set up*): scan the QR code, then enter a code from the app to prove it works. Only then is MFA turned on and the ten recovery codes shown, once (copy or download them). Turning MFA on or off signs out the member's other devices.
* **Sign-in:** after a correct password, one-time code, reset or social sign-in, the server sets a 5-minute, single-use, HttpOnly `sb_mfa` cookie and the page asks for the code (`POST /api/Account/mfa/verify`).
* **Guessing protection:** after 4 wrong codes each further guess needs a proof-of-work (the existing bot defence), and each sign-in attempt allows 5 codes in total before it must start again. An authenticator code is accepted once only, and so is each recovery code; both are claimed atomically in Redis, so this holds across replicas.
* **Storage:** TOTP secrets are encrypted with AES-256-GCM using `Security:MfaKey` (`MFA_KEY`). Recovery codes are stored only as SHA-256 hashes. **Set `MFA_KEY`.** Without it the key is derived from `JWT_SECRET`, and rotating `JWT_SECRET` would make every authenticator setup unreadable (members could still log in with a recovery code and set MFA up again).
* **Required for administrators** (`Backend/Security/AdminMfaPolicy.cs`). An admin account without MFA can sign in, but on every request it acts as a regular member. Its role claim is downgraded where the session is validated, and admin visibility in `Audience.cs` (private accounts, hidden content) requires `MfaEnabled`. Admin endpoints return `403 {"code":"admin_mfa_required"}`. `GET /api/Account/session` returns `role: "Admin"` with `adminMfaRequired: true`, and the admin app shows a two-factor setup screen instead of the tools. Turning MFA off, for example to move to a new phone, removes admin access until it is turned on again. A newly seeded admin (`ADMIN_EMAIL`) must set up MFA on first sign-in. If an admin loses both the authenticator and the recovery codes, another admin can't reset it; clear `MfaEnabled` for that account in the database and the admin sets it up again.

## Setting up each provider

Use your public origin, for example `https://sbfly-api.<random>.<region>.azurecontainerapps.io`, or locally `https://localhost:8443` through nginx. The redirect (callback) URIs are:

| Provider | Redirect URI | Settings to fill in |
|---|---|---|
| Google | `https://<host>/signin-google` | `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` |
| GitHub | `https://<host>/signin-github` | `GITHUB_OAUTH_CLIENT_ID`, `GITHUB_OAUTH_CLIENT_SECRET` |
| Facebook | `https://<host>/signin-facebook` | `FACEBOOK_APP_ID`, `FACEBOOK_APP_SECRET` |
| Apple | `https://<host>/signin-apple` | `APPLE_CLIENT_ID`, `APPLE_TEAM_ID`, `APPLE_KEY_ID`, `APPLE_PRIVATE_KEY` |

Locally, put the values in `.env` and recreate the app container (`docker compose up -d app`). In Azure, add them as GitHub variables and secrets (see [AZURE_CICD.md](AZURE_CICD.md)); the secrets are stored in Key Vault. A provider's button only appears once its settings are present.

### Google
1. [Google Cloud console](https://console.cloud.google.com/) → APIs & Services → **OAuth consent screen**: set the app name, support email and authorised domain. Scopes: `openid`, `email`, `profile`.
2. **Credentials → Create credentials → OAuth client ID → Web application.** Add the redirect URI above.
3. Copy the client ID and secret. Publish the consent screen (out of "Testing") before launch.

### GitHub
1. GitHub → Settings → Developer settings → **OAuth Apps → New OAuth App**.
2. Homepage URL: your origin. Authorization callback URL: the redirect URI above.
3. Generate a client secret. The app requests `user:email` so it can read your verified primary address.

### Facebook
1. [Meta for Developers](https://developers.facebook.com/) → **Create app** (Consumer) → add **Facebook Login**.
2. Facebook Login → Settings → **Valid OAuth Redirect URIs**: the redirect URI above (HTTPS only).
3. App settings → Basic: copy the App ID and App Secret, then add a privacy policy URL (`https://<host>/legal/privacy`) and a data-deletion URL. The app must be switched to **Live** and pass review for the `email` permission before the public can use it.

### Apple (needs a paid Apple Developer membership)
1. [Apple Developer](https://developer.apple.com/account/resources) → Identifiers → create an **App ID** with *Sign in with Apple* enabled.
2. Identifiers → create a **Services ID** (for example `com.yourcompany.socialbutterfly.web`). This is `APPLE_CLIENT_ID`. Enable *Sign in with Apple*, choose the App ID, add your domain and the redirect URI above. Apple doesn't accept `localhost`, so test Apple against a real HTTPS domain.
3. Keys → create a key with *Sign in with Apple*, download the `.p8` file (only once) and note the **Key ID**. Your **Team ID** is in the top-right of the portal.
4. `APPLE_PRIVATE_KEY` is the whole `.p8` contents. In `.env`, keep it on one line with `\n` where the line breaks were.

Apple sends the member's name only on their first authorisation, and may give a private relay address (`…@privaterelay.appleid.com`). Mail to it is forwarded only if your sending domain is registered in Apple's *Private Email Relay* settings.

## Endpoints

| Method and path | Who | Purpose |
|---|---|---|
| `GET /api/auth/providers` | anyone | which buttons to show |
| `GET /api/auth/external/{provider}?returnUrl=/path` | anyone | start sign-in or sign-up (full-page navigation; local return paths only) |
| `GET /api/auth/external/{provider}/link` | signed in | connect a provider (back to Settings) |
| `GET /api/auth/external/complete` | provider redirect | finish: sign in, ask for MFA, or continue to sign-up |
| `GET /api/auth/external/pending` | during sign-up | the provider identity, to prefill the form |
| `POST /api/auth/external/register` | during sign-up | create the account |
| `GET /api/auth/external/links`, `DELETE /api/auth/external/{provider}` | signed in | list or disconnect providers |
| `POST /api/Account/mfa/verify` | `sb_mfa` cookie | second sign-in step |
| `GET /api/Account/me/mfa`, `POST …/me/mfa/setup`, `…/enable`, `…/disable`, `…/recovery-codes` | signed in | manage MFA |
