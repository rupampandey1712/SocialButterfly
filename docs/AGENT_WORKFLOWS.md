# Agent workflows

The .NET backend runs Microsoft Agent Framework agents in process and calls an
OpenAI-compatible NVIDIA NIM chat-completions endpoint over HTTPS. No Python
bridge, protobuf generation, or separate GenAI container is required.

## API contract

All routes require the existing session cookie or bearer token. Cookie writes
also require the existing CSRF header. Generation uses the existing `ai` rate
limit (six requests per user per minute).

- `POST /api/GenAi/generate-text`: existing `{ "prompt": "..." }` request and
  `{ "text": "..." }` response remain supported (prompt: 1–4000 characters).
- `GET /api/GenAi/workflows`: configuration readiness and supported workflows.
  Readiness indicates configuration, not a live provider health probe.
- `POST /api/GenAi/workflows`: runs `create-post` or `repurpose-post`.
  Request: `{ "workflow": "create-post", "brief": "Announce our community garden",
  "sourceText": "", "audience": "Local neighbours", "tone": "friendly" }`.
  Brief is required (max 2000 characters); audience max 200; tone is `friendly`,
  `professional`, or `playful`. Repurposing requires sourceText (max 6000).
  Response: `{ "workflow": "create-post", "text": "Editable final caption",
  "steps": [{ "agent": "Planner", "text": "..." }], "requiresReview": true,
  "warnings": [] }`.
  Four stages plan, draft, review, and revise; intermediate text is a short
  deliverable, not hidden reasoning. The final caption is at most 2200 characters.

Validation failures return 400; a rejected draft returns 422 (see below);
missing/invalid provider configuration and provider failures return 503; the total
workflow deadline returns 504; throttling and the daily quota return 429. Error responses never include upstream bodies, keys, or exception details.
Cancellation stops remaining stages. Requests have isolated agent sessions.
Workflows produce drafts only: no posts, messages, or database records are written.
The user edits and shares through the existing post composer.

## Configuration

Set `GenAI__BaseUrl` (default `https://integrate.api.nvidia.com/v1`),
`GenAI__Model`, and `GenAI__ApiKey` on the API process. Use environment variables
or .NET user secrets for the key. `GenAI__TimeoutSeconds` defaults to 90 (5–180);
`GenAI__MaxOutputTokens` defaults to 1000 (128–2048). Hosted URLs require HTTPS;
HTTP is permitted for loopback development providers. The app starts normally
without AI credentials; generation returns 503 until configured.

`GenAI__UseLegacyMaxTokens` defaults to true to send NIM's documented `max_tokens`
field. Set it to false for providers that require `max_completion_tokens` instead.
Empty, oversized, filtered or truncated completions fail the run; partial drafts
are not returned as successful results. Provider retries are disabled so a failed
run never silently multiplies generation calls.

`GenAI__DisableThinking` (compose: `GENAI_DISABLE_THINKING`) defaults to false. Set it
to true for reasoning ("thinking") models such as `nvidia/nemotron-*`: it sends
`chat_template_kwargs: { "enable_thinking": false }`. Without it these models can spend
the whole `MaxOutputTokens` budget on hidden reasoning, return empty text with
`finish_reason=length`, and every workflow fails with 503. Only enable it for providers
that accept `chat_template_kwargs`.

Failures are logged as `Agent generation failed at <Stage>: <ExceptionType> (<detail>)`.
The detail is the HTTP status for provider errors, or our own rejection reason
(`finish_reason=length`, `empty response`, `response too long`). Upstream messages,
prompts and keys are never logged.

## Verification of the final caption

After the Editor and before anything is returned, the draft is verified in two steps.

1. **Deterministic checks** (`CaptionGuard`, no model call). A leading
   `Caption:` label and quotes wrapped around the whole caption are removed. The
   draft is rejected if it contains workflow internals (`Reviewer:`, `Editor:`,
   request JSON, `sourceText`) or a link, email address or phone number (10–15
   digits) that does not appear in the brief, source text or audience. More than
   three hashtags is a soft issue: it is returned in `warnings`, shown under the
   draft, and fixed by the member while reviewing.
2. **Content safety** (`ContentSafetyCheck`, one model call). When
   `GenAI__Safety__Model` is set, the member's request (brief, source text and
   audience) and the final caption are classified together with the NVIDIA
   NemoGuard / Nemotron Safety Guard prompt (Aegis 2.0 taxonomy), using the same
   `GenAI__BaseUrl` and key. If either side is rated `unsafe`, the draft is
   rejected. A failed or unreadable verdict fails closed (503).
   `generate-text` is checked the same way.

Rejected drafts return **422** with a message the member can act on. Logs record
`Agent output rejected at <Verifier|Safety>: <reason>` with our own reason and the
taxonomy categories only, never the request or the draft.

| Setting | Default | Meaning |
|---|---|---|
| `GenAI__Safety__Model` (compose `GENAI_SAFETY_MODEL`) | empty (off) | for example `nvidia/llama-3.1-nemoguard-8b-content-safety` |
| `GenAI__Safety__Required` (`GENAI_SAFETY_REQUIRED`) | `false` | `true`: writing is unavailable (503, `configured: false`) unless a safety model is set. Azure sets it whenever a safety model is given. |

## Daily usage quota

`AiUsageQuota` caps paid model calls per UTC day in the shared Redis abuse store
(per-instance memory while Redis is down). A post workflow costs 4 calls and
`generate-text` costs 1, each +1 with the safety check. A fresh "Ask feed" answer
costs 1; cached answers are free. Calls are charged after request validation and
before the model is called. They are not refunded when the provider fails,
because the provider still bills. Over the limit the API returns **429**, with
`Retry-After` set to the next UTC midnight. The per-minute `ai` rate limit still
applies.

| Setting | Default | Meaning |
|---|---|---|
| `GenAI__Quota__DailyCallsPerUser` (`GENAI_DAILY_CALLS_PER_USER`) | `100` | per member; 0 = unlimited |
| `GenAI__Quota__DailyCallsTotal` (`GENAI_DAILY_CALLS_TOTAL`) | `0` | all members together (a spending cap); 0 = unlimited |

The existing ComfyUI image Studio, chat delivery, social routes, and database
schema are unchanged. This feature is implemented in the .NET `Backend`, the
only backend.

Framework reference: [Microsoft Agent Framework workflows](https://learn.microsoft.com/en-us/agent-framework/workflows/).

## Verification

Run the backend regression suite (no live model required):

```powershell
dotnet test Backend/tests/SocialMediaWeb.Tests/SocialMediaWeb.Tests.csproj
```

Three SDK/HTTP simulation tests are explicitly skipped unless
`GENAI_SIMULATION_URL` is set. To include them, start the local stand-in in one
terminal (Postman CLI 1.75.0 was used):

```powershell
postman simulation run postman/simulations/agents.sim.yaml --port 4010 --no-history --output ndjson
```

In another terminal:

```powershell
$env:GENAI_SIMULATION_URL = 'http://127.0.0.1:4010/nim/v1'
dotnet test Backend/tests/SocialMediaWeb.Tests/SocialMediaWeb.Tests.csproj
Remove-Item Env:GENAI_SIMULATION_URL
```

These tests run the real ASP.NET middleware, controller, workflow engine, agents,
and SDK. Only the model HTTP server is simulated. The mock checks authentication,
role ordering, NIM token-limit fields, and propagation of stage deliverables. It
exercises success, 401/429/503, malformed/empty/oversized output, truncation,
filtering, reviewer failure and timeouts. Unit tests also exercise cancellation,
request isolation and input validation. Middleware tests cover auth, cookie CSRF,
rate limiting and the original text endpoint.

Run the UI tests and production build with Node 22.12+ (Node 22 recommended):

```powershell
cd Frontend
npm ci
npm test
npm run build
```

The UI tests cover editing and composer handoff, cancellation and late responses,
provider failures, disabled configuration, and the original media composer flow.
The simulation is a locally authored stand-in based on NVIDIA's documented chat
completion contract, discovered through Orbit. No owning-team mock was reused;
no remote mock was published. Passing these tests establishes local integration
behavior, not live NIM model access, output quality, or provider availability.

The checked-in simulation uses a dummy key only. Do not point
`GENAI_SIMULATION_URL` at a live provider: it is a test setting, not deployment
configuration. Normal generation uses `GenAI__BaseUrl` and `GenAI__ApiKey`.

## Migration and checked results

Compose accepts the previous root `.env` names (`NIM_BASE_URL`, `NVIDIA_API_KEY`,
`NIM_MODEL`) as fallbacks for the new `GENAI_*` names. For direct .NET/Aspire
execution, set the `GenAI__*` variables on the API process. If credentials were
stored only in the removed Python service's local `.env`, move them to the API's
environment or user secrets; never commit them. No database migration is needed.

Verified on 2026-11-01: 150 backend tests passed with all three simulation tests
enabled, six frontend tests passed, the complete .NET solution built in Release
with zero warnings/errors, the Vite production build passed, and Compose config
validation passed. The Vite build still reports its existing large-bundle advisory.
