# SocialMediaWeb security review — 2026-11-05

The subsequent [Nginx deployment](NGINX.md) moves public TLS, static files and edge traffic limits to Nginx. Kestrel now has no published host port. The security fixes below remain active; all 22 live assertions and the Postman checks were rerun successfully through the proxy.

Scope: the running .NET API, React frontend, Docker configuration and current working-tree changes, including this week's RAG, AI, media and account changes. The optional FastAPI backend was reviewed for SQL/HTML sinks and AI input paths; it is not the backend running in Docker. CyBridge and SkillForge were excluded at the user's clarification.

## Confirmed issues fixed

| Area | Finding and correction | Evidence |
| --- | --- | --- |
| Token signing | The local stack used the public sample JWT signing secret. It was replaced with a private random 384-bit value in ignored `.env`. Startup now rejects missing, short and sample signing secrets in every environment. | Fresh HTTPS login succeeds; old signatures are invalid. Secret values are not included in this report. |
| CSRF/auth interaction | A forged `Authorization: Bearer ...` header skipped CSRF while the JWT handler selected the ambient cookie. Explicit authorization headers now authenticate independently; invalid headers cannot fall back to cookies. | Live cookie write without CSRF: 403; forged Bearer plus valid cookie: 401; foreign Origin with matching CSRF token: 403. |
| Admin roles | JWT roles could remain valid after demotion. Authentication now reads the current active account's role from SQL on every request. The React admin layout independently verifies the server session before rendering. | Regression test promotes/demotes an account while reusing the same JWT; admin API access changes immediately. Direct `/tables`, `/maps`, `/calendar` requests redirect anonymous visitors to login and return 403 to regular users. |
| Password sessions | Password changes/resets did not revoke previously issued JWTs. Tokens now carry `session_version`, checked against SQL; setting a new password increments the version. | Old-token request: 401; current-version token: 200. `AddSessionRevocation` migration applied. |
| Password storage | Hash cost was implicit. New passwords now use bcrypt cost 12 with a new random salt. Compatible older hashes are upgraded after a successful login. New passwords exceeding 72 UTF-8 bytes or containing nulls are rejected rather than silently truncated. Password hashes and session versions are excluded from JSON serialization. | Salt uniqueness, cost, correct/wrong verification, malformed hashes, byte limits and serialization regression tests. |
| One-time codes | A short code's plain SHA-256 digest could be exhaustively searched after a database leak. Codes now use domain-separated HMAC-SHA256 with a server-only key. Concurrent attempt updates/redemptions now use EF concurrency tokens and fail safely. | Existing expiry/five-attempt/replay tests; real SQL concurrent redemption test rejects the loser and rolls back all synthetic fixtures. |
| HTTPS | The Docker app exposed HTTP without a working TLS endpoint; static files ran before redirect middleware. HTTPS and redirects were first enabled in Kestrel, then moved to Nginx while making Kestrel private. | Validated HTTPS certificate/hostname; HTTP 8080 now returns 308 to HTTPS 8443 without setting cookies. |
| Media transport | Public blob links used HTTP Azurite addresses. The API now serves an allowlist of public media containers through authenticated same-origin HTTPS URLs. Private message attachments cannot be requested through this route. | Allowed-container and content-type restrictions tested; private-container access returns 404. |
| Upload validation | Private attachments checked byte signatures, but public posts, stories and profiles relied on client MIME/extension checks. All public uploads now pass the same signature validator before storage access. Profile photos are limited to 10 MB; existing post/story/music limits also apply. | Spoofed HTML-as-PNG returns 400 through both private media and public post endpoints; regression tests cover post/story/profile storage entry points. |
| Abuse budgets | Added per-user upload and write budgets, plus a general request budget. AI/image/text/RAG share the existing AI limit. | Live seventh invalid AI request is 429; validation prevents any provider call. Existing authentication/bot/code tests pass. |
| Outbound requests and logs | AI, embedding, vector and image HTTP clients no longer automatically follow redirects. ComfyUI errors no longer log upstream bodies. The alternate Python text endpoint now bounds input, has a deadline/no automatic retries, a system instruction boundary and redacted failures. | Real SDK tests use the local Postman simulation; Python tests use synthetic provider failures. |
| Dependencies | Compatible updates fixed the Vite and follow-redirects high-severity advisories. An unused Material Tailwind runtime dependency and its vulnerable deepmerge dependency were removed; the admin palette aliases remain in Tailwind configuration. | Final `npm audit` reports zero known vulnerabilities, including development dependencies. NuGet's vulnerability query returned no listed vulnerable packages. |

Changing the signing secret revokes existing logins. Codes issued before the hashing-key change must be requested again. A password change also invalidates that account's other sessions; sign in again afterward.

## Attack-path review

**Admin and object ownership.** APIs use authenticated access by default. Admin-only controllers enforce the server role; registration ignores a requested admin role. Chat identifies the sender from authentication, conversation and attachment reads check membership, and post/story deletion checks ownership. Direct admin URL checks are enforced on the server as well as in React. UI profile caches are never an authorization authority.

**CSRF.** Unsafe API requests validate an allowed Origin/Referer and a matching random cookie/header token. Cookies use SameSite Strict. Explicit bearer-token tools are exempt from the cookie-token check, but must present a valid bearer token and pass Origin checks. CORS does not grant foreign sites credentialed access. TRACE is not treated as a safe CSRF method.

**XSS.** Searches found no `dangerouslySetInnerHTML`, `innerHTML`, `insertAdjacentHTML`, `Html.Raw`, `document.write` or `eval` sinks in application source. Messages, comments, captions and AI answers render as React text. Pages send CSP restricting scripts, denying framing and objects, and limiting form actions; inline JavaScript and `unsafe-eval` are not permitted. Other headers include nosniff, DENY, COOP, Referrer-Policy and Permissions-Policy. Authenticated API responses use `private, no-store`. Styles still allow inline CSS for MUI. Google Maps and GIF/media provider origins are deliberately allowed for existing features. Production enables HSTS; ASP.NET's localhost exclusion applies to the local certificate setup.

**SQL injection.** The review started with the working-tree account/RAG changes and searched the rest of the .NET and Python source. Runtime .NET access uses EF LINQ parameters. The two RAG `ExecuteSqlRaw` calls contain fixed content-revision updates with no user interpolation. Python uses SQLAlchemy expressions; raw migration SQL contains fixed statements. No user-built SQL statement was found. This is source review plus targeted query tests, not a claim of exhaustive fuzzing of every database query.

**Prompt injection.** Reviewed legacy text generation, the Planner/Writer/Reviewer/Editor chain, feed RAG, NVIDIA/ComfyUI image generation and the Python text endpoint. Prompts and excerpts are untrusted data; system rules are supplied separately. Agent sessions are fresh per request and have no account, shell, SQL, browsing, publishing or messaging tools. RAG indexes bounded public post/comment text, excludes DMs and unavailable accounts, re-resolves IDs in SQL, checks current access/revisions and validates exact citation IDs. Truncated/non-final or unusable model output is rejected. Image prompts are assigned to JSON string fields in a server-owned workflow, rather than parsed as workflow code. Responses are text or media, never executable HTML/code.

Prompt injection can still influence generated wording or produce an unsupported sentence with a valid-looking citation. Prompt instructions and source-ID validation do not prove semantic truth. Users must review drafts and source posts; model output never directly executes a privileged action.

**Other paths.** Redirects in the UI are fixed local paths; shared-post links require the application's origin and a numeric post path. The reviewed server HTTP destinations are operator configuration or fixed provider endpoints, not URLs selected by user prompts; there is no user-facing arbitrary URL fetch tool. Automatic HTTP redirects are disabled on .NET AI dependencies. Uploads reject executable formats/SVG, use generated storage names and enforce ownership/type/size checks. Auth uses generic credential failures, per-IP throttling and account/IP proof-of-work escalation; codes expire after ten minutes, allow five wrong attempts, limit resends and cannot be replayed. Login defenses deliberately use throttling/challenges rather than a permanent account lockout.

## Running and reproducing

Final verification: **230 backend tests passed**, including the actual stored bcrypt-hash format/cost check and real SQL/Redis/Chroma integration tests; two opt-in live-provider tests were skipped. **49 frontend tests**, **42 Python tests**, **22 live HTTPS assertions** and **four Postman admin/header assertions** passed. Windows-native TLS verification also succeeded without a custom CA override or an insecure flag. Both Docker images built and the account-session/concurrency migrations applied. The Python rate-limit test now uses a controlled clock so a wall-clock minute rollover cannot make it flaky.

Production NuGet dependencies were restored with refreshed advisory data and queried again; no known vulnerable packages were listed. The earlier `NU1900` warnings in test logs came from cached test-project restore metadata. The full npm audit, including development dependencies, reported zero advisories after the compatible updates and unused-package removal.

The installed Postman CLI (1.75.0) has no `status` subcommand; the local request assertions and simulation logs establish the checks actually run. The Node-based CLI needed the public PEM in `NODE_EXTRA_CA_CERTS` in addition to its extra-CA option; certificate verification remained enabled.

The local application is **https://localhost:8443**. **http://localhost:8080** redirects there. The certificate and private key live only under ignored `storage/https/`, are excluded from Docker build context and are mounted read-only. Docker runs the API in Production; Swagger is disabled. SQL, Azurite, Redis, Chroma, Service Bus and smtp4dev host ports are bound to loopback. Vite can use the same local certificate and validates its API proxy certificate rather than disabling TLS checks.

```powershell
# First setup on another machine: creates local TLS files and a private JWT secret.
./scripts/Initialize-LocalHttps.ps1 -Trust
# Approve the Windows certificate-trust prompt.
docker compose build nginx app chat-functions
docker compose up -d

# Live server assertions, using the ignored local test account or SECURITY_TEST_* environment variables.
./scripts/Test-Security.ps1

# Default backend and frontend regressions.
dotnet test Backend/tests/SocialMediaWeb.Tests/SocialMediaWeb.Tests.csproj
cd Frontend
npm test -- --maxWorkers=4
npm audit
```

The live security script performs 22 assertions without creating content, sending messages or calling an external AI. Temporary credential/cookie files are removed afterward. It briefly consumes the test account's six-request AI budget using invalid inputs; wait one minute before using AI on that account.

To run Postman's four anonymous admin/header assertions with TLS verification, set `NODE_EXTRA_CA_CERTS` to the absolute public PEM path, then run:

```powershell
$env:NODE_EXTRA_CA_CERTS=(Resolve-Path storage/https/socialmedia.pem).Path
postman request https://localhost:8443/api/Admin/GetUserDetail --ssl-extra-ca-certs $env:NODE_EXTRA_CA_CERTS --script-post-request @postman/tests/security-admin.js
```

For real SQL/Redis/Chroma and synthetic model HTTP integration tests, start `postman/simulations/agents.sim.yaml`, set `RUN_RAG_INTEGRATION=1`, `GENAI_SIMULATION_URL=http://127.0.0.1:4512/nim/v1` and a private `RAG_SQL_CONNECTION`. SQL fixtures roll back. Live-provider tests remain opt-in; no existing user posts were sent to external AI as part of this security audit.

## Deployment limits and remaining work

This is a local development stack with emulators, even though the API uses Production middleware. Public hosting still needs your domain, a publicly trusted renewable certificate or TLS reverse proxy, a strict public `AllowedHosts`/origin list, production database/storage/mail/queue credentials and managed infrastructure. The localhost development certificate is not a public website certificate. Do not expose emulator ports or their sample credentials to the Internet.

Rate limiting and bot scoring are per-process; multiple API instances need a shared limiter or an edge gateway. File signatures do not replace malware scanning/transcoding. The optional Python backend has its own account/session model and was not deployed; the .NET session-version and mandatory-email protections must not be assumed to exist there. No external penetration test, full DAST campaign, public-domain TLS scan, or exhaustive prompt-injection evaluation was performed. Current dependency advisories and tests cannot establish that the site has no vulnerabilities.

References: [OWASP password storage](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html), [OWASP prompt-injection prevention](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html), [ASP.NET HTTPS enforcement](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-10.0).
