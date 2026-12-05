# SocialButterfly: 20-point implementation and launch review

**27 November 2026 update.** For current .NET deletion, grievance and production log handling, see [Privacy API](PRIVACY_API.md) and [Azure production operations](AZURE_CICD.md#indian-production-operations). The dated inventory below reflects the earlier release.

Scope: SocialMediaWeb, India; checked 12 November 2026. This is an engineering inventory, not legal certification. Public legal text describes current behaviour. Missing operator details are visibly identified rather than invented. The operator must review its actual business, deployment, users and applicable laws before public release.

**Backend scope.** Everything below applies to the .NET API (`Backend/`) served by `docker-compose.yml`, the only backend. (The earlier alternative Python API, `FastAPIBackend/`, was removed on 5 December 2026.)

| # | Requirement | Result and evidence | Remaining launch work |
|---|---|---|---|
| 1 | Privacy policy | Public `/legal/privacy`; data, purposes, visibility, AI/providers, retention, rights and contacts. Version `2026-11-13` adds private accounts, blocks, message requests, reports and administrator access. | Complete business contacts, production providers, hosting locations, lawful bases and retention schedule; obtain India legal review. |
| 2 | Terms | Public `/legal/terms`; account eligibility, content permissions, conduct, AI limits, fees and complaints. Explicit versioned signup acceptance stored in SQL. Version `2026-11-13` adds reporting, removal, suspension, repeat-infringer and copyright-notice terms. | Review enforceability and dispute/consumer provisions for the actual operator. Existing accounts have not been falsely recorded as accepting new terms. |
| 3 | Refunds | Public `/legal/refunds`. No billing/checkout/subscription code was found in the active application; current policy says no in-app payment exists to refund. | Publish reviewed pricing, cancellation/refund terms before introducing paid features. |
| 4 | Cookies | Public `/legal/cookies`; security cookies, profile cache, preferences and optional external content explained. | Re-audit after adding analytics, ads, embeds or SDKs. |
| 5 | Cookie consent | Equal reject/manage/accept controls, version/timestamp, persistent reopening, default external requests off; withdrawal unmounts GIFs/maps. | Browsers/provider storage cannot be remotely erased by withdrawing app consent; honour provider processes. |
| 6 | Form consents | Separate unchecked terms and privacy acknowledgments, backend validation, accepted version and timestamps. Guardian requests and child permission have separate explicit acknowledgments. AI forms disclose NVIDIA processing. | Do not add marketing opt-ins unless a real purpose, retention and unsubscribe pipeline exist. |
| 7 | Minimize collection | No child contact details sent before guardian approval; optional phone/bio/photo; no identity document upload; no speculative marketing field. Removed remote Google Fonts/icon lookups. | Review server logs, IP retention, backups and production vendors. Birthday remains necessary for current age gating and is private; age assurance still needs operational review. |
| 8 | SDK audit | See [third-party inventory](THIRD_PARTY_AND_ASSETS.md). GIPHY/Maps opt-in gated; Iconify removed from runtime; bundled fonts/icons; AI is user initiated and disclosed. | Provider agreements, credentials/domain restrictions, retention, geography and subprocessor assessment belong to the operator. |
| 9 | Dark patterns | Optional consent can be refused without account loss, equal action prominence, no prechecked optional permissions, reversible preferences. Deletion uses clear effects and a confirmation field. Fixed admin Sign out links that previously navigated to an unrelated template site. | Review future conversion/payment flows. No blanket claim of a complete UX audit. |
| 10 | Hidden fees | No payment collection found; terms/refund pages accurately describe that. | Add upfront total-price/tax disclosures if billing is introduced. |
| 11 | Fake reviews | No testimonial/review flow found. Replaced fabricated public engagement numbers with descriptive labels; admin sample metrics removed. *Correction 13 Nov:* the admin Users (`/tables`) and Calendar pages still showed invented "Traffic 350,897 / Sales 924 / Performance" cards; both are now removed (`Tables.js` and its template components deleted). | Uploaded member content still requires moderation; code cannot establish whether every user claim is truthful. |
| 12 | Unsupported claims | Removed dashboard AI score, sentiment and growth claims; current account counts come from the database. Policies do not promise perfect security or full WCAG/legal certification. | Review all future advertising and product claims. |
| 13 | Alt text | Optional author-written description stored with posts, length limited server-side, used in feed/explore/profile, meaningful fallback for legacy photos. Decorative art/adjacent avatars retain empty alt. Profile media buttons have names. | Authors need to describe their content; legacy images need manual remediation. Audio/video caption/transcript authoring is not yet supplied. |
| 14 | Contrast | Peacock palette (13 Nov) checked pair by pair against AA in light, dark and the admin console; focus outlines in both themes. See [UI design](UI_DESIGN.md). | Full per-screen/manual WCAG audit remains, especially media overlays and old admin components. |
| 15 | Keyboard | Existing shortcuts and focus-trapped dialogs retained; skip-to-main link, labelled privacy controls, inert closed navigation panel, reduced motion support. | Manual keyboard/screen-reader testing across browsers remains necessary. |
| 16 | Business details | Public `/legal/business`, config API and `.env.example` fields for legal operator, address, support/privacy emails and grievance officer. Missing values are visible. | Supply real operator details, operating/grievance procedures and legally applicable registrations. India alone does not establish these facts. |
| 17 | Children's data | 13+ service minimum retained; 13–17 requires verified adult guardian grant bound to email/birthday. Email code alone cannot approve; admin verification has a separate role-protected gate, evidence reference and configured procedure. Single-use/expiry and withdrawal enforced server-side; known minors without consent locked. No behavioural recommendations, hosted AI, or external GIFs for known minors; their content excluded from RAG. | Real guardian identity/authority verification procedure/provider is NOT configured. Approval stays disabled by default. Self-declared DOB is not proof of age; assess age-assurance, child-safety/moderation and current statutory requirements. Legacy accounts with no stored birthday are currently treated as adults by every minor check (see Guardian journey). |
| 18 | Unsubscribe | Existing granular in-app notification opt-outs retained; settings explains them. No marketing email list or campaign sender exists, so there is no misleading/nonfunctional unsubscribe link. Verification/security messages are transactional. | Before adding campaigns: separate opt-in, signed unsubscribe links, suppression list, delivery tests and provider-specific unsubscribe headers. |
| 19 | Licensed fonts/images | System text fonts; shipped Font Awesome/MUI notices and Google Material icon licence; new source SVG avatar/illustration. Unverified public stock photos quarantined locally, no longer shipped. See inventory. | Review ownership of legacy branding/favicon and inactive template assets; moderation/rights process for user uploads and generated material. |
| 20 | Data deletion | Settings → Privacy & data: reauthenticated export and destructive action; SQL content/relationships/conversations removed, credentials and contact fields cleared, sessions revoked, durable retry queue for blob deletion. RAG revision prevents current retrieval of deleted content. | Define and execute backups/logs/test inbox/provider/old vector index retention and erasure; downloaded/forwarded recipient copies cannot be recalled. Do not advertise immediate universal erasure. |

## Configure the operator

Set these in the ignored root `.env`, then recreate the app service:

```
PRIVACY_BUSINESS_NAME=
PRIVACY_BUSINESS_ADDRESS=
PRIVACY_SUPPORT_EMAIL=
PRIVACY_EMAIL=
PRIVACY_GRIEVANCE_OFFICER=
GUARDIAN_VERIFICATION_ENABLED=false
GUARDIAN_VERIFICATION_PROCEDURE=
```

Only enable guardian verification after establishing an approved process that verifies an identifiable adult and parental authority. Record an opaque case/provider reference, not an Aadhaar number, document image or unnecessary identity attributes. The application supplies a manual approval gate; it does not implement DigiLocker, government identity verification, or automatically validate document evidence. A reviewer must use the actual procedure, with appropriate access controls and records outside this public application.

## Guardian journey

1. Adult opens `/guardian-consent`, submits their own name/email and acknowledgments. No child's email/name is requested yet.
2. SMTP sends a ten-minute code. HMAC-protected, five attempts, single-use. Correct code issues a random management token held only in component memory.
3. Admin opens `/guardian-reviews`. Current SQL role and direct page URLs are checked. Approval requires configured operator contacts/procedure and a recorded verification reference.
4. Adult returns to the page, or recovers access by verifying the same email again. After identity/authority approval, gives explicit permission bound to the child's email/birthday.
5. Seven-day, one-use grant permits registration; child must separately confirm their email. Concurrency fields prevent racing registration against reuse or withdrawal.
6. Guardian can withdraw consent from the same page. Existing minor sessions are revoked and subsequent JWT validation checks current guardian status. Turning 18 removes the guardian access requirement.

Pending unused requests are cleaned after 30 days. Recovery is email-based and therefore requires continued access to the guardian email; assisted recovery needs an operator verification process. Under-13 registration is rejected. New registrations always store a birthday. Existing records with an unknown birthday (`Dob` unset) are **treated as adults**: the JWT guardian check, login gate, AI/GIF lock, chronological-feed rule and RAG exclusion all apply only when a birthday is present (`Program.cs`, `UserService.ToLoginResponse`, `SocialMedia.cs`, `FollowService.cs`, `RagCorpus.cs`). Such accounts have no verified age. Before launch, either collect birthdays from them or deliberately restrict them, and record the age-assurance decision.

## Deletion semantics

SQL erasure and media outbox entries commit together in a serializable transaction. Cleanup retries every 30 seconds with bounded backoff. Removed posts/comments trigger the existing RAG corpus revision; retrieval revalidates current SQL content. Redis/older Chroma data, backups, logs, recipients and external providers have separate retention limits described in the notice. Scheduled AI output checks for account/job deletion before storing and removes output if deletion wins the final save race. Queued messages cannot recreate a deleted account's conversation through the active-user check.

## Legal reference and timing

Review the [DPDP Act, official MeitY text](https://www.meity.gov.in/static/uploads/2024/02/Digital-Personal-Data-Protection-Act-2023-1.pdf), [2025 Rules](https://www.meity.gov.in/static/uploads/2025/11/53450e6e5dc0bfa85ebd78686cadad39.pdf), and [commencement notification](https://www.meity.gov.in/static/uploads/2025/11/c56ceae6c383460ca69577428d36828b.pdf). The Rules have phased commencement; rules 3 and 5–16 are in the eighteen-month group from Gazette publication, not all effective immediately. This implementation adopts a protective under-18 gate as a product policy and does not assert that every DPDP provision is already in force on the review date. Also review applicable IT/intermediary, consumer and business obligations. Use [WCAG 2.2](https://www.w3.org/TR/WCAG22/) for a complete accessibility audit.

## Validation

See `PRIVACY_API.md` for the changed contract. Backend tests cover missing/stale consent, age checks, guardian ownership/approval/grant binding/reuse/withdrawal, current-role locks, minor AI locks, reauthentication, erasure and cache revision. Frontend tests cover refusal/acceptance/withdrawal, no GIF request before consent, minor external content locks, registration and previous messaging/sharing features. Build, migration and live HTTPS evidence is recorded in `storage/privacy-*` logs. Live tests must use synthetic accounts only, never erase a real member to validate the feature.

### Verification run — 13 November 2026 (safety features and peacock palette)

| Suite | Result |
|---|---|
| .NET API tests | 246 passed, 0 failed, 11 skipped (same live-service skips as below). Includes 14 new `SafetyAndPrivacyTests`. |
| Same 14 safety tests on SQL Server 2022 (`SAFETY_SQL_CONNECTION`, fresh migrated databases) | 14 passed. |
| Functions project build | Succeeds. |
| Frontend (Vitest) | 22 files, 70 tests passed. |
| Frontend production build | Succeeds. |
| Manual check (local preview, synthetic accounts) | Request inbox hides content until accepted; private profile locked for a non-friend follower and open for a friend; admin report resolution removes content, closes duplicate reports and writes the audit log; light, dark and admin themes inspected. |

### Verification run — 12 November 2026

| Suite | Command | Result |
|---|---|---|
| .NET API | `dotnet test Backend/tests/SocialMediaWeb.Tests` | 230 passed, 0 failed, 11 skipped. The skipped tests need live SQL Server, Redis, Chroma or NVIDIA credentials (`RagLiveTests`, `AgentLiveTests`, `AgentSimulationTests.RealSdk_*`, `RagSqlIntegrationTests`, `RagIntegrationTests`). |
| Frontend | `npm test` (Vitest) in `Frontend/` | 20 files, 64 tests passed. |
| Frontend build | `npx vite build` | Succeeds. No Google Fonts, Iconify or Google Tag Manager hosts appear in the built bundle. |

Source review on the same date:

* **Items 1–6:** routes `/legal/{privacy,terms,refunds,cookies,business,accessibility}` render. The banner gives equal-weight Reject/Manage/Accept buttons. Signup checkboxes start unchecked and `PrivacyRules.ValidateAcceptance` enforces them server-side.
* **Items 8 and 19:** no Google Fonts, Iconify or analytics/tracking hosts found in `Frontend/src`, `index.html` or `public/`. GIPHY iframes and Google Maps render only inside `ExternalMediaNotice`. Licence notices are present in `public/licenses/`. Stock photos are gone from `public/` and nothing references them.
* **Item 13:** every `<img>` in `Frontend/src` has an `alt` attribute.
* **Item 14 (re-measured 13 Nov for the peacock palette):** white on primary `#00796b` 5.32:1, on hover `#00695c` 6.61:1; link `#00695c` on white 6.61:1; dark-theme link `#4fd8c4` on `#111114` 10.7:1; danger white on `#c62828` 5.62:1; text on tints 14:1 or more. White text is only placed on the deep blue/green part of the brand gradient, never the gold end (1.99:1).
* **Item 18:** like, comment, follow/friend and new-post opt-outs are enforced server-side in `NotificationStore.RemoveMutedRecipientsAsync`.
* **Item 20:** the export contains the member's own submissions: profile, posts, comments, messages they *sent*, attachments, stories, follows, likes and image requests. Received messages, notifications and friend requests are not included. Admin accounts cannot self-delete.
