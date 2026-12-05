# Local mail and required email confirmation

New registrations require an email address and remain locked until email ownership
is proved with a six-digit code. Registration sends the first code automatically.
The signup screen waits for that code; a later password login resumes email
confirmation instead of granting a session. Email login/reset codes also prove
email ownership. Phone codes cannot unlock a new account awaiting email confirmation.

Existing accounts retain their previous access. Migration
`20261105044507_RequireEmailConfirmationForNewAccounts` adds
`Users.EmailConfirmationRequired`, defaulting to false for existing rows. Registration
sets it true. No existing email addresses are falsely marked confirmed.

## Test inbox

- Web inbox: http://localhost:5080
- SMTP from containers: `smtp4dev:25`
- SMTP from the host: `localhost:2525`
- Image: `rnwood/smtp4dev:v3`; messages persist in the `smtp4dev-data` volume.
- Host listeners bind to loopback. Configure host ports with `SMTP4DEV_HTTP_PORT`
  and `SMTP4DEV_SMTP_PORT` in `.env`.

The API and Functions worker both use `SmtpVerificationSender` and MailKit. SMTP
settings are `Smtp:Host`, `Port`, `UseStartTls`, `FromAddress`, `FromName`, and optional
`Username`/`Password`. Compose supplies the local smtp4dev settings. The host defaults
to `localhost:2525` for `dotnet run`. Mail is captured locally; this setup does not
deliver to external inboxes.

Codes normally travel through the existing Service Bus queue to the Functions
worker. If queueing fails, the API can send email directly through the same SMTP
sender. Failed direct delivery leaves the account locked and permits a resend.
Registration still returns the created account with a delivery error rather than
pretending account creation failed. Sender logs identify delivery without printing
email codes. The previous local SMS log behavior is retained for legacy flows.

## API changes

- `POST /api/Account/register`: email is required. The response includes the masked
  `verification` result, or a recoverable `verificationError` if delivery failed.
- Password sign-in before confirmation returns **403** with
  `{code:"email_confirmation_required", target, message}` and no session cookie.
- `POST /api/Account/code/confirm` with purpose `Verify` confirms the email without
  signing in; the signup UI then completes password sign-in. Purpose `Login` confirms
  the email and signs in. Reset also requires email ownership for pending accounts.
- JWT validation checks the active account and its email gate on every authenticated
  request. An otherwise valid JWT cannot bypass pending confirmation.
- Codes expire after 10 minutes, allow five incorrect attempts, are single-use and
  are superseded on resend. Resends have a 30-second cooldown and hourly limits.
  A code for a previous email address cannot confirm a replacement email address.
- `Verification:ExposeDevCodes` is off by default and false in Compose. New accounts
  never receive their code in API JSON even if that development switch is enabled.

## Checks

Run the full signup/mailbox/confirmation check against the running local stack:

```powershell
powershell -NoProfile -File Frontend/scripts/verify-email-confirmation.ps1
```

It creates one uniquely named local test account, obtains its code from smtp4dev,
checks access is denied before confirmation, rejects an incorrect/replayed code,
then verifies sign-in and authenticated settings access. It prints statuses only,
not passwords or codes. The test account and inbox message remain for inspection.

Backend tests additionally exercise expiry, attempt limits, phone bypass rejection,
email changes, queue/SMTP failure recovery and a JWT presented for a pending account.
Frontend tests cover registration, wrong-code retry and resuming confirmation at
password sign-in.

Verified on 2026-11-05: 191 backend tests and 41 frontend tests passed. The final
account-settings validation also passed all 20 account feature tests. Both Docker
images built and were activated. The live script passed registration (200), denied
sign-in before confirmation (403), denied protected access (401), captured the email
from smtp4dev, rejected a wrong code (401), accepted the mailed code (200), rejected
its replay (400), and allowed sign-in and protected settings afterward (200).
The Functions worker logged successful SMTP delivery for the test message.

References: [smtp4dev Docker configuration](https://github.com/rnwood/smtp4dev/blob/master/docker-compose.yml),
[MailKit SMTP client](https://mimekit.net/docs/html/T_MailKit_Net_Smtp_SmtpClient.htm).
