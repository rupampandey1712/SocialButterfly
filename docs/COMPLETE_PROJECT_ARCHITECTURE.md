# SocialMediaWeb Complete Project Architecture

An end to end guide to the application and its implementation

**Code review date:** 13 November 2026  
**Application name in the interface:** SocialButterfly  
**Repository name:** SocialMediaWeb

This guide explains how the application starts, how browser actions reach the backend, how data is stored, how background work completes, and how the application is built and deployed. Read sections 1 through 5 first, then follow the individual feature walkthroughs. The reference appendices give the API surface, persisted entity properties, migration history, and source navigation.

The main application is a React single page application backed by an ASP.NET Core API, SQL Server, Blob Storage, Service Bus, and a separate Azure Functions worker. Writing assistants execute inside the API process. Image generation executes in the worker. Feed question answering uses Chroma and Redis in addition to the model provider.

## Contents

1. [System overview](#1-system-overview)
2. [Repository structure and responsibilities](#2-repository-structure-and-responsibilities)
3. [Backend startup and dependency injection](#3-backend-startup-and-dependency-injection)
4. [Browser startup and navigation](#4-browser-startup-and-navigation)
5. [The complete HTTP request lifecycle](#5-the-complete-http-request-lifecycle)
6. [Database architecture](#6-database-architecture)
7. [Registration and account verification](#7-registration-and-account-verification)
8. [Login sessions passwords and bot protection](#8-login-sessions-passwords-and-bot-protection)
9. [Profiles settings search and themes](#9-profiles-settings-search-and-themes)
10. [Posts feeds discovery and recommendations](#10-posts-feeds-discovery-and-recommendations)
11. [Comments likes GIFs and sharing](#11-comments-likes-gifs-and-sharing)
12. [Friends follows private accounts and blocks](#12-friends-follows-private-accounts-and-blocks)
13. [Chat and message requests](#13-chat-and-message-requests)
14. [Notifications and background processing](#14-notifications-and-background-processing)
15. [Media storage attachments and playback](#15-media-storage-attachments-and-playback)
16. [Stories and expiration](#16-stories-and-expiration)
17. [AI writing workflows](#17-ai-writing-workflows)
18. [AI image generation](#18-ai-image-generation)
19. [Ask your feed and RAG caching](#19-ask-your-feed-and-rag-caching)
20. [Privacy guardian consent export and erasure](#20-privacy-guardian-consent-export-and-erasure)
21. [Administration reports and moderation](#21-administration-reports-and-moderation)
22. [Frontend components accessibility and state](#22-frontend-components-accessibility-and-state)
23. [Local development Aspire and Docker](#23-local-development-aspire-and-docker)
24. [Azure infrastructure and deployment](#24-azure-infrastructure-and-deployment)
25. [Configuration reference](#25-configuration-reference)
26. [Removed Python backend](#26-removed-python-backend)
27. [Testing observability and troubleshooting](#27-testing-observability-and-troubleshooting)
28. [Consistency boundaries and current limitations](#28-consistency-boundaries-and-current-limitations)
29. [How to extend the project](#29-how-to-extend-the-project)
30. [Glossary and reading path](#30-glossary-and-reading-path)
31. [API route reference](#31-api-route-reference)
32. [Entity property reference](#32-entity-property-reference)
33. [Migration reference](#33-migration-reference)
34. [Source and test index](#34-source-and-test-index)

## 1 System overview

### 1.1 What the application does

Members create accounts, confirm their email, sign in, maintain profiles, publish text or media posts, browse chronological and recommended feeds, discover people, follow accounts, exchange friend requests, like and comment on posts, share post links, publish temporary stories, and send private messages. Media includes photos, GIFs, video, audio, and optional soundtracks. Members can configure notification preferences, make their accounts private, block others, report content, export account data, and delete an account.

AI Studio offers writing assistance and image generation. Explore includes a question answering feature grounded in a bounded selection of public adult content. Administrators review reports, inspect accounts, hide and restore posts or comments, delete reported messages, suspend and restore accounts, review guardian applications, and see activity summaries and a posting calendar. Public policy pages expose operator information and the application's privacy notices.

### 1.2 Runtime topology

```mermaid
flowchart TD
    Browser[Browser running React]
    Edge[Nginx in local Docker or Azure HTTPS ingress]
    API[ASP NET Core API and compiled React assets]
    SQL[(SQL Server or Azure SQL)]
    Blob[(Azurite or Azure Blob Storage)]
    Bus[Service Bus queues]
    Worker[Azure Functions worker]
    SMTP[SMTP delivery]
    Text[OpenAI compatible text and embedding provider]
    GPU[ComfyUI or NVIDIA image provider]
    Chroma[(Chroma vector index)]
    Redis[(Redis cache)]
    Browser --> Edge --> API
    API --> SQL
    API --> Blob
    API --> Bus --> Worker
    Worker --> SQL
    Worker --> Blob
    Worker --> SMTP
    Worker --> GPU
    API --> Text
    API --> Chroma
    API --> Redis
```

React executes in the user's browser. ASP.NET Core handles API calls and serves the application's HTML. SQL is the authoritative record for accounts and content. Blob Storage holds media bytes, with SQL keeping references and metadata. Service Bus transports work between processes. Functions persists or delivers queued work. Redis and Chroma are derived stores; they do not replace SQL.

The .NET application is a modular monolith at the API layer with a separately deployed worker. Controllers and services are not separate network services. A call from `PostController` to `SocialMedia` is an ordinary in-process method call. A Service Bus publish crosses a process boundary.

### 1.3 Deployment variants

| Mode | Browser entry | API and worker | Data and supporting services |
| --- | --- | --- | --- |
| Direct development | Vite, normally port 5173 | `dotnet run` and separately configured worker | Developer supplied SQL and integrations |
| Aspire | Development endpoints exposed by AppHost | AppHost launches API and Functions | AppHost provisions SQL, Service Bus emulator and Azurite |
| Root Docker Compose | HTTPS `https://localhost:8443` | Combined application container plus Functions container | SQL, Azurite, Service Bus emulator, SMTP inbox, Chroma, Redis |
| Azure template | Azure Container Apps HTTPS ingress | API and Functions as separate Container Apps | Azure SQL, Storage, Service Bus, ACR, Log Analytics |

The Azure Bicep template does **not** provision Chroma or Redis. Local Compose includes them. RAG therefore needs additional infrastructure and configuration when deployed through that template.

## 2 Repository structure and responsibilities

| Location | Responsibility |
| --- | --- |
| `Frontend/src/index.js` | Theme initialization, Axios setup, session bootstrap, React root |
| `Frontend/src/App.js` | Public, member and administrator route selection |
| `Frontend/src/pages` | Member screens, auth, legal pages, guardian screens and studios |
| `Frontend/src/components` | Reusable feed, post, chat, media, safety, privacy and modal components |
| `Frontend/src/utils` | HTTP clients, session cache, feature adapters and browser helpers |
| `Frontend/src/Admin` | Administrator layout, dashboard, moderation, calendar and map |
| `Backend/Program.cs` | Dependency registration, authentication and middleware pipeline |
| `Backend/Controllers` | Routes, request binding, current-user selection and HTTP responses |
| `Backend/Dtos` | Input and output contracts; narrower than database entities |
| `Backend/Models` | EF entities, relational configuration and RAG revision tracking |
| `Backend/Services/Interfaces` | Contracts used by controllers and implementations |
| `Backend/Services/Classes` | Account, content, social graph, media, chat and privacy behavior |
| `Backend/Services/Agents` | Text provider configuration and agent construction |
| `Backend/Services/Rag` | Corpus, embedding client, Chroma adapter, Redis cache and answer pipeline |
| `Backend/Security` | Cookies, CSRF, passwords, proof of work, origin and identity rules |
| `Backend/Migrations` | Versioned SQL schema changes and current EF model snapshot |
| `Backend/SocialMediaWeb.ChatFunctions` | Queue triggers, durable chat orchestration, email, image jobs and story timer |
| `Backend/SocialMediaWeb.AppHost` | Aspire local process and dependency orchestration |
| `Backend/SocialMediaWeb.ServiceDefaults` | Telemetry, HTTP resilience, discovery and development health routes |
| `Backend/tests/SocialMediaWeb.Tests` | .NET unit, middleware and optional integration tests |
| `infra/nginx` | Local Docker TLS edge, proxy rules, static asset caching and throttling |
| `infra/servicebus` | Queue definitions for the local Service Bus emulator |
| `infra/azure/main.bicep` | Azure resources and runtime application settings |
| `.github/workflows` | CI validation and Azure image build and deployment |
| `postman` | Provider mocks, dependency simulations and security assertions |
| `scripts` | HTTPS initialization and Nginx/security checks |
| `storage` | Local runtime storage, including Azurite state and TLS material |
| `docs` | Feature guides, design reviews, operational instructions and this guide |

`README.md` is an entry guide. Some older examples mention port 3000, `appsettings.json`, local upload directories, or queue-first chat. The executable code and active root deployment files determine current behavior. The normal frontend start command now invokes Vite. Active .NET upload services use blobs.

## 3 Backend startup and dependency injection

The .NET web project targets `net10.0`. `Program.cs` builds one web host and registers the components used by incoming requests.

1. `WebApplication.CreateBuilder(args)` loads ASP.NET Core configuration sources. Environment variables with double underscores map to nested configuration keys.
2. `AddServiceDefaults()` registers OpenTelemetry, service discovery, default HTTP resilience and a self health check.
3. Kestrel and multipart forms are configured for an 80 MiB request limit. This is a total request limit, so multipart framing and multiple files also count.
4. Controllers use JSON cycle ignoring. Explicit response DTOs remain important because cycle handling is not a substitute for choosing safe response fields.
5. `ApplicationDbContext` uses SQL Server with `ConnectionStrings:Con`, falling back to the Aspire-provided `ConnectionStrings:SocialMedia`.
6. Aspire integration registers Blob and Service Bus clients named `blobs` and `servicebus`.
7. Business services, provider adapters, caches, workers and security helpers are registered.
8. JWT authentication, a default authenticated-user authorization policy, CORS and rate-limit policies are configured.
9. The host is built. Startup rejects a JWT signing secret shorter than 32 characters or equal to the public sample secret.
10. When `Database:ApplyMigrations=true`, EF migrations execute before the application starts serving requests. `AdminSeeder` provisions or promotes the configured administrator.
11. Legacy static directories are created, development Swagger is mapped, middleware is assembled, controllers and fallback routes are mapped, and `app.Run()` starts serving.

### 3.1 Service lifetimes

Most business services and `ApplicationDbContext` are scoped: one instance per request or explicitly created worker scope. This keeps EF change tracking isolated. Interfaces such as `IUserService`, `IChatService` and `IBlobStorageService` resolve to their concrete implementations.

`BotDefense`, `ProofOfWork`, `BotGate`, the agent factory, `RagIndexCoordinator` and the Redis cache are singletons. In-memory singleton state belongs to one running API process. Typed HTTP clients handle embedding and Chroma requests. `PrivacyMaintenanceService` is a hosted background service which creates a new scope for each maintenance cycle.

The API registers image-provider components, but actual queued image generation is performed by the Functions worker. The Functions host separately registers its own SQL context, Blob client, notification store, verification sender, story service and image worker. Shared source types do not mean shared in-memory instances.

**Primary sources:** [Program](../Backend/Program.cs), [project dependencies](../Backend/SocialMediaWeb.csproj), [worker startup](../Backend/SocialMediaWeb.ChatFunctions/Program.cs), [service defaults](../Backend/SocialMediaWeb.ServiceDefaults/Extensions.cs).

## 4 Browser startup and navigation

`index.js` applies the saved theme before the first paint, configures Axios, then calls `bootstrapSession()`. The bootstrap request to `GET /api/Account/session` resolves the real cookie session and obtains the CSRF cookie. React renders after that request settles, including when it fails.

The returned profile is cached in `sessionStorage`: login flag, user ID, name, username, image path and role. The JWT is not stored there. Bootstrap explicitly removes an old `tokens` key left by earlier versions. When the API cannot be reached, the helper preserves cached profile details; later API calls still need valid authentication.

The root tree is `BrowserRouter` -> `PrivacyProvider` -> `App`. The privacy provider reloads policy/operator/minor configuration when the route or account changes. App wraps member navigation in `ChatInboxProvider`, shows toast notifications, and exposes privacy controls.

| Audience | Routes and behavior |
| --- | --- |
| Everyone | `/login`, `/register`, `/guardian-consent`, and configured `/legal/*` policy pages |
| Members | `/`, `/home`, `/explore`, `/studio`, `/profile`, `/profile/:userId`, `/p/:postId`, `/settings`, `/requests`, `/chat` |
| Administrators | `/` dashboard, `/settings`, `/reports`, `/users`, `/users/:userId`, `/maps`, `/calendar`, `/guardian-reviews`; `/tables` redirects to `/users` |

The same `/` and `/settings` paths render different layouts for administrators and members. `RequireAuth` uses the cached session for navigation. `AdminGate` adds an administrator check. Actual API authorization is enforced independently on the server; modifying session storage cannot grant an API role.

Deep links work because the web host returns `index.html` for frontend routes. Missing API and selected media paths return 404 rather than the SPA shell. An external `/p/42` link still requires login and the backend's normal visibility checks.

**Primary sources:** [index](../Frontend/src/index.js), [App](../Frontend/src/App.js), [session helpers](../Frontend/src/utils/session.js), [API setup](../Frontend/src/utils/api.js).

## 5 The complete HTTP request lifecycle

For a typical authenticated member action:

```mermaid
sequenceDiagram
    participant U as User
    participant R as React
    participant E as HTTPS edge
    participant A as ASP NET middleware
    participant C as Controller
    participant S as Business service
    participant D as SQL or Blob Storage
    U->>R: Select an action
    R->>E: API request with cookies and CSRF header for writes
    E->>A: Forward request and trusted client address
    A->>A: Origin CSRF authentication authorization and rate checks
    A->>C: Bind and validate request DTO
    C->>S: Call using authenticated user ID
    S->>D: Read or persist data
    D-->>S: Result
    S-->>C: Entity or response DTO
    C-->>R: HTTP status and JSON
    R-->>U: Update view or show error
```

### 5.1 Middleware ordering

`Program.cs` installs forwarded headers first, then a generic exception handler, production HSTS, security headers and HTTPS redirection. Startup migration and seeding complete before normal serving. CORS and CSRF precede default/static file serving. Authentication, authorization and rate limiting then protect API routes. A further check denies minor accounts access to GenAI, Images, Rag and Gifs path families. Controllers and frontend fallback finish the pipeline.

Static files can be served before endpoint authentication. The blob media controller is different: it is an endpoint covered by the default authentication policy. Its name `PublicMedia` does not make it anonymous.

### 5.2 Request and response conventions

Multipart form requests carry registration, login, profile updates and file uploads. JSON carries chat, comments, workflow requests and other structured mutations. IDs representing the acting user are taken from claims in protected operations rather than trusted from request bodies.

Axios sends credentials and echoes `XSRF-TOKEN` as `X-XSRF-TOKEN`. A 428 proof challenge is solved in a browser worker and the original request is replayed once. Ordinary 401 responses clear cached session details and redirect to login; credential-check endpoints are excluded so a wrong password or code does not trigger an unrelated session-expired redirect.

Status handling varies by controller. Common meanings are 400 invalid input, 401 invalid session or credentials, 403 forbidden or CSRF failure, 404 unavailable resource, 429 throttling, 503 unavailable AI dependency, and 504 AI deadline. Unhandled exceptions get a generic 500 problem response. Some older controllers explicitly return exception messages as 400 responses, so error bodies are not uniformly shaped.

## 6 Database architecture

### 6.1 Authoritative data and relationships

`ApplicationDbContext` exposes the following logical sets. Exact properties appear in section 32.

| Set | Purpose and relationships |
| --- | --- |
| Users | Identity, password hash, contacts, role, profile, consent, theme, preferences, privacy and suspension state |
| Posts | Nullable author, caption stored as `Descriprion`, primary media, alt text, soundtrack and moderation hiding |
| Comments | Author and post foreign keys, optional text, GIF ID, attachment and hiding timestamp |
| Likes | Member to post interaction |
| Friends | Directional request record which becomes a reciprocal friendship when accepted |
| Follows | Directional follower to following relationship |
| ChatMessages | Sender, receiver, unique message GUID, content, attachment and delivery/read state |
| MediaAttachments | Upload owner, private blob key, filename, media type, MIME type and byte size |
| Notifications | Event, recipient, actor, optional post, display text and read state |
| Stories and StoryViews | Temporary media by author and individual viewer records |
| VerificationCodes | Target, purpose, channel, keyed code hash, attempts, expiry and consumption state |
| GeneratedImages | Image job request, provider inputs, lifecycle, resulting media and optional shared post |
| GuardianConsents | Guardian verification, management token hash, approval, consent, child binding, grant and revocation |
| MediaErasures | Durable account-erasure work for deleting media outside SQL |
| Blocks | Member who blocks and member blocked |
| MessageRequests | Sender/receiver permission state for a non-friend conversation |
| Reports | Reporter, target identity, reason, snapshot, status and resolution |
| ModerationActions | Administrator action, target, optional report, note and timestamp |
| RagCorpusStates | Singleton corpus revision row used to invalidate derived retrieval/answer state |

```mermaid
erDiagram
    Users ||--o{ Posts : authors
    Users ||--o{ Comments : writes
    Posts ||--o{ Comments : contains
    Users ||--o{ Likes : creates
    Posts ||--o{ Likes : receives
    Users ||--o{ ChatMessages : participates
    Users ||--o{ Friends : participates
    Users ||--o{ Follows : participates
    Users ||--o{ Stories : authors
    Stories ||--o{ StoryViews : records
    Users ||--o{ MediaAttachments : owns
    MediaAttachments o|--o{ ChatMessages : attached
    MediaAttachments o|--o{ Comments : attached
    Users ||--o{ Notifications : receives
    Users ||--o{ GeneratedImages : requests
    GuardianConsents o|--o{ Users : permits
```

The diagram summarizes logical relationships. Consult model configuration and the migration snapshot for actual SQL constraint names and deletion behavior. Several author/user relationships deliberately use `NoAction` to avoid multiple SQL cascade paths and unintended account cascades. Account erasure explicitly removes dependents in a controlled order.

### 6.2 Indexes and integrity

Important unique indexes include username and phone number when non-null, chat `MessageId`, notification `(EventId, RecipientId)`, follows `(FollowerId, FollowingId)`, story views `(StoryId, ViewerId)`, blocks `(BlockerId, BlockedId)`, and message requests `(SenderId, ReceiverId)`. Email has a filtered lookup index in the .NET model, not a unique constraint there; service-level duplicate checking must not be confused with database-enforced uniqueness.

Conversation lookup uses a `(SenderId, ReceiverId, SentAt)` index. Notification reads use `(RecipientId, IsRead, CreatedAt)`. Verification uses `(Target, Purpose, CreatedAt)`. Reports have indexes for queue ordering and target lookups. The complete applied schema is versioned in EF migrations.

### 6.3 Derived data and transactions

`ApplicationDbContext.Rag.cs` detects relevant content and eligibility changes and updates `RagCorpusStates.Version` with SQL saves. Versioned cache/index keys prevent old answers from being treated as current after those changes commit. Direct SQL changes bypassing this mechanism must also update the corpus revision in the same transaction.

SQL, Blob Storage, Service Bus, Chroma and Redis do not share one distributed transaction. Upload then SQL-save failures can leave unreferenced media in some paths. Save then publish failures can leave persisted activity without a notification. Account erasure addresses its cross-store deletion problem with a SQL outbox; that pattern is not applied to every mutation.

Most modern timestamps use UTC. Some legacy model defaults still use `DateTime.Now`, and client-supplied post `CreatedAt` is accepted when provided. Do not assume every existing timestamp was generated by a single server clock.

**Primary sources:** [context](../Backend/Models/ApplicationDbContext.cs), [revision tracking](../Backend/Models/ApplicationDbContext.Rag.cs), [snapshot](../Backend/Migrations/ApplicationDbContextModelSnapshot.cs).

## 7 Registration and account verification

### 7.1 Registration from screen to database

1. The registration screen gathers name, birthday, email, optional phone/username/profile image, password, policy acceptance and applicable guardian grant.
2. Availability calls help the user choose unused identity values. They are convenience checks; registration validates again.
3. `POST /api/Account/register` binds `UserRegistrationDto` from form data. Honeypot and bot checks run first.
4. `UserService.RegisterWithResultAsync` validates the accepted policy version and birthday. The minimum age is 13. Members younger than 18 need the configured guardian process and a valid unused grant.
5. Email and phone are normalized; email is required. Username uses lowercase normalized rules and, when absent, a generated suggestion. An explicitly supplied username permits letters, digits, underscore and period and must be 3-30 characters.
6. Password rules are checked and bcrypt hashing runs. An optional profile image is validated and uploaded to `profile-images`.
7. The new user is saved with role `User`, `EmailConfirmationRequired=true`, consent timestamps and optional guardian reference. Public signup cannot assign `Admin`.
8. The controller requests an email confirmation code. If delivery fails after the account was saved, the response explains that resend is needed. The account remains locked rather than being rolled back or automatically signed in.

### 7.2 One time code lifecycle

`VerificationService` supports verification, passwordless login and password reset purposes. It normalizes the target, finds the account, supersedes earlier active codes for that purpose, generates a six-digit code using cryptographic randomness, and stores an HMAC-SHA256 digest rather than the plaintext code in SQL.

Normal codes last 10 minutes, have a 30-second resend cooldown, allow five attempts, and are limited to five issued codes per target/purpose in an hour. The verification digest key derives from `Verification:HashKey`, falling back to the JWT secret. A production deployment needs a stable private key.

The plaintext delivery message goes to `verification-codes`. Functions discards expired messages and calls `SmtpVerificationSender`. If publishing fails, the API can attempt email delivery directly through its sender. Login/reset for an unknown contact returns a generic sent-like response to reduce account discovery. Verification for an unknown contact can return not found.

On redemption the service checks expiry, attempts, current account ownership of the contact, digest match and concurrency state. It marks the code consumed and verifies the contact. A reset also hashes the new password and increments `SessionVersion`. Verify-purpose redemption returns `{ verified: true }`; login/reset purposes can establish a cookie session after account eligibility checks. Email confirmation is still mandatory for new accounts even if a phone has been verified.

**Important delivery distinction:** the .NET registered sender delivers email via SMTP. Its non-email branch logs a local masked-destination SMS code; it is not a production SMS provider integration.

## 8 Login sessions passwords and bot protection

### 8.1 Password login and session issuance

The login form posts an identifier and password. Identifiers can be email, username or normalized phone. `UserService.LoginAsync` locates a non-deleted user and verifies bcrypt. Compatible old hashes can be strengthened after successful verification. New passwords require at least eight characters, at most 72 UTF-8 bytes, and no null character. The bcrypt work factor is 12.

Before issuing a session, the service rejects suspension, missing valid guardian consent for a minor, and required-but-unconfirmed email. The controller sets the JWT as `sb_session`, an HttpOnly, SameSite Strict cookie with path `/`, and removes the token from the JSON response. Cookies are secure outside plain HTTP development. JWT claims include identity, role and `session_version`; issuer, audience, expiry and signing key are validated with zero clock skew.

### 8.2 Every authenticated request checks SQL

JWT signature validity alone is insufficient. `OnTokenValidated` queries the current account and rejects deleted/suspended accounts, unconfirmed required emails, invalid minor consent and mismatched session versions. It replaces the token role with the current database role. Password changes, resets, suspension and relevant privacy changes can invalidate previously issued tokens immediately through `SessionVersion`.

An explicit Authorization header is validated on its own. The server will not fall back to a valid cookie when a forged bearer header is present. API tools can use bearer authentication; browsers use cookies. Configuration mentions refresh-token lifetime, but the inspected account controller does not expose a refresh endpoint. Do not assume an automatic refresh-token exchange exists.

Logout clears the browser's HttpOnly session cookie. It does not itself increment the account's session version, so clearing a browser cookie and globally revoking issued tokens are separate operations.

### 8.3 CSRF and origin checks

The CSRF middleware applies to API writes, including anonymous auth flows. The random readable `XSRF-TOKEN` cookie must match `X-XSRF-TOKEN` on unsafe requests without bearer authentication. Origin, or Referer when Origin is absent, must be same-origin or configured as allowed. Bearer requests skip the double-submit comparison but still face the origin check. A first GET obtains the cookie; a first write without a valid token is rejected and needs a subsequent request.

### 8.4 Rate limits and proof of work

| Policy | Limit per minute | Partition |
| --- | --- | --- |
| Global | 600 | Authenticated user, otherwise client IP |
| `auth` | 10 | Client IP |
| `codes` | 8 | Client IP |
| `ai` | 6 | Authenticated user, otherwise IP |
| `uploads` | 12 | Authenticated user, otherwise IP |
| `writes` | 60 | Authenticated user, otherwise IP |

Named policies apply where explicitly annotated; not every older mutation has the same policy. The global limit still applies to endpoint traffic. The local Nginx deployment adds independent edge throttles.

`SecurityHeadersMiddleware` sets nosniff, frame denial, referrer policy, same-origin opener policy and permissions restrictions. HTML has a source allowlist Content Security Policy for application scripts and the supported map/GIF integrations; API responses use a restrictive default-none policy. API responses normally use private/no-store caching, with the media streaming route having its own private media cache policy. These headers reduce browser attack surface but do not replace object-level permissions.

Bot defense combines honeypots, risk history and proof-of-work challenges on auth actions. The frontend solves the challenge through `botCheck.js` and `powWorker.js`, adds the proof header and retries once. Proof replay tracking and risk history use process-local memory. Trusted proxy configuration matters because client IP drives these checks. This is a reason the Azure API is configured for one replica by default.

## 9 Profiles settings search and themes

The current user's settings are read through `GET /api/Account/me/settings` and updated through multipart `PUT` on the same path. Editable settings include profile information, username, contacts, avatar, theme, notification preferences and public/private account state. The service trims values, checks normalized identity collisions, limits biography length to 150, validates theme as `light`, `dark` or `system`, and maps positive UI notification switches to stored mute flags.

Changing email or phone clears that contact's confirmation flag. For a new account with required email confirmation, an email change can cause subsequent requests to fail eligibility until the new address is confirmed. Updating an avatar uploads the new blob and attempts to delete the previous absolute-URL blob. The frontend updates cached name, username and avatar and dispatches `session:updated`.

`GET /api/Account/{id}/profile` returns a profile DTO rather than the entire user entity. Directory/search responses hide contact or birthday fields for ordinary members as implemented by their response projections. Search uses SQL matching with escaped search input rather than a dedicated search engine. Discovery also exposes people, follower/following lists and suggestions through `FollowsController`.

The theme helper applies appearance before React renders and coordinates browser preferences with saved account settings. Cached appearance and profile values improve rendering but do not authorize operations.

## 10 Posts feeds discovery and recommendations

### 10.1 Creating a post

The composer collects caption, primary media, alt text and optional soundtrack. It posts multipart form data to `/api/Post`. The controller overwrites `UserId` with the signed-in user's ID. `SocialMedia.CreatePostAsync` requires an existing non-deleted user and at least a caption or primary media.

Primary media must be recognized as image, video or audio and at most 80 MiB. A standalone audio post uses the music container and track metadata. A separate soundtrack is permitted only with a photo/video post and passes `MediaRules.ValidateMusic`. The HTTP request limit is also 80 MiB, so an individual file at that limit plus form overhead will exceed it.

Media uploads first, then the post row is saved. The caption property in the entity is misspelled `Descriprion`; API DTOs generally expose `description`. After saving, the service publishes a post-created event to notify friends asynchronously. The response updates the frontend feed or reloads its relevant state.

### 10.2 Feed reads

`GET /api/Post/feed?skip=0&take=20` projects SQL rows to `PostFeedDto`. It applies `Audience` filtering, orders by `CreatedAt` descending then ID descending, clamps `take` to 1-50, and includes author summary, media URLs, counts, soundtrack and whether the viewer liked the post. Comments are loaded separately when details open, rather than serializing every full entity graph in the feed.

Profile post reads use `/api/Post/user/{userId}`. A single post uses `/api/Post/details/{postId}`. The compatibility route `/api/Post/{id}` means **posts by user ID**, not a single post by post ID. `UserPost` returns the first 50 feed entries. Profile post queries currently have no paging.

### 10.3 Recommended posts

For adults, recommendation ranking is a deterministic SQL score rather than a trained machine learning model:

```text
score = 30 if the author is followed
      + min(5, prior likes and comments on that author's posts)  x  5
      + min(5, likes from people the viewer follows)  x  3
      + min(20, post likes plus comments)
      + 15 if created within the last seven days
```

Visible posts by other non-admin authors are ranked, paginated and projected back into feed DTOs. Recency and ID break ties. The response includes a reason such as followed author, prior interaction or network engagement. Minor accounts receive the chronological feed instead. People suggestions similarly use social graph signals for adults and return an empty set for minors.

### 10.4 Deletion and moderation are different

An author can permanently delete their post. SQL removes the post and configured dependents, then media deletion is attempted. The current ordinary-delete media logic is not the account-erasure outbox. It also checks for an absolute image URL before deleting the primary blob, so same-origin relative media paths need special attention when diagnosing orphaned media.

Administrator removal sets `HiddenAt` for posts/comments and supports restore. This preserves data for moderation review. Deletion and hiding should not be treated as interchangeable operations.

## 11 Comments likes GIFs and sharing

### 11.1 Comments

`CommentComposer` supports text, emoji, uploaded attachments and an external GIF. `POST /api/Comment` is the normal comment API; `/api/Post/Comments` is a compatibility entry. Both replace the acting user ID with the authenticated identity and invoke `CommentService`. The service checks the post's visibility, validates content and attachment ownership, saves the comment and publishes notification activity.

Comment reads through `/api/Comment/{postId}` use visibility-aware response DTOs. Comment attachment metadata points at protected `/api/Media/{guid}` delivery rather than exposing a private blob URL. Moderation can hide comments, and feed visible comment counts exclude hidden comments.

Comments require text or an attachment/GIF and allow at most 500 text characters. An external GIF ID must be 1-64 alphanumeric characters. A comment may use an external GIF or an uploaded attachment, but not both at once.

### 11.2 Likes

`POST /api/Likes/toggle?postId=42` adds or removes the current user's like and returns the resulting state/count. A legacy `/api/Likes` action remains. `usePostLike` coordinates UI changes and error recovery. Notifications are published for like/unlike events; the notification store can remove the corresponding like notice on unlike. Access checks still apply to the target post.

### 11.3 External GIF lookup

`GET /api/Gifs/config` returns whether GIF search is enabled and its browser API key. The frontend client calls GIPHY directly, with a timeout, search/trending lookup and controlled rendering. GIF comments store a provider GIF ID rather than accepting an arbitrary HTML fragment. Browser-facing keys are intentionally different from private AI service credentials and need provider-side restrictions appropriate to browser use.

Minor accounts are denied this API family. External-media controls govern loading external content. Local uploaded GIF attachments follow the ordinary media-upload path instead of the provider search path.

### 11.4 Sharing

Internal post sharing sends a local post link through the chat API, using the normal recipient and message rules. External sharing builds a validated absolute `/p/{id}` URL from the current origin. The UI supports clipboard copy, WhatsApp, email, the browser's device share sheet, and a downloadable `.txt` link file for device/nearby sharing fallback.

The application invokes browser or OS sharing capabilities; it does not implement its own Bluetooth transfer protocol. A localhost link is only useful on a device that can reach that host. Sharing a private post does not grant the recipient visibility, and a copied link is not an anonymous-access capability.

## 12 Friends follows private accounts and blocks

### 12.1 Friend requests

`FriendsController` and `FriendService` create requests, accept incoming requests, cancel/remove relationships, report current status, list requests and return friend lists/counts. A `Friend` row has sender, receiver and `IsAccepted`; query logic treats an accepted relationship in either direction as friendship. The recipient is the party allowed to accept. Friendship affects stories, private-account visibility and whether a chat is open.

### 12.2 Following

A follow is directional and independent of friendship. `POST /api/Follows/{targetId}/toggle` creates/removes it and returns follow state and count. A unique pair index limits duplicates. Follow lists, discovery and suggestions use projected member DTOs. Following affects recommendations, story authors and the RAG following scope; it does not grant friends-only private content access.

### 12.3 Audience rules

`Audience.cs` centralizes ordinary content-query rules. A member's profile can remain discoverable while their posts, stories and connection lists are private. Private content is visible to its author, accepted friends and administrators. Blocks in either direction hide profiles/content from the other ordinary member. Suspended authors and moderator-hidden posts/comments are excluded for ordinary viewers. Administrators can inspect private/hidden content through role-aware filters.

These are SQL query filters, not client-side filtering after sensitive data is returned. However, every data path must explicitly use the appropriate filter; the existence of this helper does not automatically protect unrelated endpoints, blob paths or the separate RAG corpus.

### 12.4 Blocking

`POST /api/Blocks/{userId}` inserts an idempotent directed block and removes follows, friendships and message-request rows between the pair in both directions. New messages, follows and friend requests are prevented where the social services enforce block checks. Existing messages are not physically erased by this operation; visibility rules determine access.

`DELETE /api/Blocks/{userId}` removes the caller's block only. It does not recreate removed follows/friendships, and it does not remove a block established by the other member. The block list returns member summaries for accounts blocked by the current user.

## 13 Chat and message requests

### 13.1 Current send path

The current implementation saves to SQL **before** publishing to Service Bus. Earlier durable-chat documents describe an older queue-first path.

```mermaid
sequenceDiagram
    participant B as Chat UI
    participant A as ChatController and ChatService
    participant S as ChatMessageStore
    participant D as SQL
    participant Q as Service Bus
    participant F as Durable Functions
    B->>A: POST chat with stable clientMessageId
    A->>A: Validate participants request state content and attachment
    A->>S: Persist message now
    S->>D: Insert unique MessageId
    A->>Q: Best effort publish with two second wait
    A-->>B: 202 and MessageId
    Q->>F: Queue delivery
    F->>S: Durable persistence activity
    S->>D: Detect existing MessageId and return
    B->>A: Poll conversation
    A-->>B: Persisted messages
```

`POST /api/Chat` accepts receiver ID, content, optional attachment GUID and optional client message GUID. Text is limited to 2,000 characters; an attachment-only message is allowed. Sender and receiver must differ and be active. The service enforces the conversation permission state and ownership of attachments.

`ChatMessageStore` persists immediately, setting `DeliveredAt` when the row is stored. That timestamp means database persistence, not proof that a recipient device received or displayed the message. Repeated sends should reuse the same client GUID. Reusing an existing ID with different sender, receiver, content or attachment is rejected in the normal existing-record path. A SQL unique index handles concurrent duplicate insertion.

Service Bus publication waits at most two seconds in the send method. Publication failure is logged; the SQL-saved message remains available. A 202 response therefore does not mean the message is still waiting to be saved, nor does it prove queue publication or recipient reading.

### 13.2 Durable processing

The Functions trigger starts a durable orchestration named from `chat-{MessageId}`. Its persistence activity retries up to five times with a first retry interval of three seconds. The queue trigger commits orchestration scheduling before its own completion. A deterministic instance ID and SQL uniqueness provide idempotency across redelivery; this is at-least-once processing with duplicate protection, not a distributed exactly-once transaction.

### 13.3 Conversation permissions

Accepted friends and accepted message requests have an open conversation. A first message to a non-friend creates a pending request. The receiver sees who is requesting, but the inbox redacts message text until acceptance. The sender has a request-sent state and is constrained from repeatedly sending into a pending request. The receiver can accept or decline through the request endpoints.

States include none, open, request sent, request received, declined, declined by me, and blocked. Older two-way conversations stay open; one-way historic conversations become requests. Replying to an eligible incoming request can accept it through service logic. A block makes the conversation unavailable to the blocked pair.

### 13.4 Reads and polling

`GET /api/Chat/inbox` groups counterparts with messages and separates open conversations from incoming requests. Unread totals count open conversations. `GET /api/Chat/with/{id}` returns the most recent 50 messages by default, capped at 100, presented in chronological order after the SQL descending-limit query. Pending receivers cannot read the thread until accepting it. `PUT /api/Chat/with/{id}/read` marks received messages read only for an open state.

`ChatInboxProvider` and the open conversation are updated by pushed SignalR events (see 13.5); polling is only a fallback.

### 13.5 Real-time delivery (SignalR)

Service Bus and SignalR have separate jobs. `POST /api/Chat` still validates, saves to SQL and publishes to the `chat-messages` queue for the durable Functions pipeline. After the SQL commit, `ChatService` calls `IChatNotifier` (`SignalRChatNotifier`), which pushes over the push-only `ChatHub` at `/api/hubs/chat`:

| Event | Sent to | When |
|---|---|---|
| `MessageCreated` (full `ChatMessageDto`) | sender's other tabs; receiver only if the conversation is open | a message is saved |
| `ConversationChanged` `{ userId }` | receiver of a pending request; both sides on accept/decline | content must stay hidden, or request state changed |
| `MessagesRead` `{ readerId }` | the original sender | the reader marked messages read |
| `InboxChanged` | affected users | the client re-fetches `GET /api/Chat/inbox` |

Pushes are best effort and never fail the HTTP request. Clients treat the API as the source of truth: `ChatInboxProvider` holds one connection per tab, re-fetches on connect and reconnect, and polls only as a fallback (every 3 s while disconnected, every 60 s while connected). Users are routed by the `NameIdentifier` claim (`ChatUserIdProvider`). The hub authenticates with the session cookie, the negotiate POST passes the normal CSRF checks, the hub rejects WebSocket upgrades from other origins, and the socket closes when the token expires. Nginx forwards `Upgrade`/`Connection` for WebSockets, and the Vite dev proxy has `ws: true`.

Scale-out: with `SignalR:RedisBackplane=true` (set in Docker Compose and `main.bicep`), pushes go through Redis pub/sub on the shared connection (`Services/Caching/RedisConnection.cs`, channel prefix `sb-signalr`), so they reach connections on every API replica. While Redis is down, pushes fail and clients fall back to polling.

**Primary sources:** [chat hub](../Backend/Hubs/ChatHub.cs), [notifier](../Backend/Services/Classes/SignalRChatNotifier.cs), [client connection](../Frontend/src/utils/realtime.js), [chat service](../Backend/Services/Classes/ChatService.cs), [message store](../Backend/Services/Classes/ChatMessageStore.cs), [Functions](../Backend/SocialMediaWeb.ChatFunctions/ChatDeliveryFunctions.cs), [chat screen](../Frontend/src/pages/chat/Chat.jsx).

## 14 Notifications and background processing

Services publish a `NotificationEvent` with event GUID, type, actor, optional recipient/post, short text and timestamp. Types map onto `post-notifications` or `friend-requests`. The worker consumes these events and `NotificationStore` determines recipients, checks current account/content conditions and preferences, avoids self-notification and inserts per-recipient rows. A unique `(EventId, RecipientId)` index makes the same delivered event safe to process again.

Post creation fans out to accepted friends rather than copying a notification to every member. Likes, comments, follows and friend activity use their relevant recipient rules. Stored mute flags govern supported notification categories. Read endpoints return the current member's list/count; marking read updates their records.

`Topbar` refreshes notification counts every 15 seconds. Notification publishing is best effort with a two-second wait and caught exceptions. A successful post/comment/follow can therefore exist without a notification if publishing failed. There is no general notification outbox that later republishes such failures.

| Queue | Producer | Consumer and result |
| --- | --- | --- |
| `chat-messages` | ChatService, after direct SQL save | Durable orchestration calls idempotent message persistence |
| `post-notifications` | NotificationPublisher | Notification Functions fan out SQL notification rows |
| `friend-requests` | NotificationPublisher | Same store processes friend activity |
| `verification-codes` | VerificationService | Account Functions sends unexpired verification email |
| `image-generation` | ImageGenerationService | Image Functions runs provider, stores result and updates SQL |

The same Functions project also runs story cleanup every 15 minutes. `PrivacyMaintenanceService` is a separate API-hosted loop every 30 seconds, not a Service Bus consumer.

Local emulator configuration gives most queues a one-hour TTL and five deliveries; verification messages have a ten-minute TTL, and image jobs allow two deliveries with a five-minute lock. The local chat queue enables broker duplicate detection. Functions host timeout and lock renewal are configured at 20 minutes. Azure queue properties are defined separately in Bicep; do not assume all emulator settings transfer automatically.

## 15 Media storage attachments and playback

### 15.1 Ordinary media

`BlobStorageService` uploads bytes to containers including `profile-images`, `post-images`, `stories`, `music` and `ai-images`. Ordinary uploads also pass the shared file-signature validator; profile images are limited to 10 MiB at this storage boundary, and the other upload containers have an 80 MiB storage boundary in addition to their feature-specific limits. Optional music is limited to 25 MiB. Generated safe blob names contain sanitized filename hints and random GUIDs. Content type is derived from supported extensions. URLs can be converted to same-origin `/api/PublicMedia/{container}/{key}` paths so the browser does not need Docker-only hostnames or direct storage credentials.

`PublicMediaController` allows only the known media containers, validates path segments and content types, opens a Blob stream, and returns range-enabled file responses. It uses `Cache-Control: private, max-age=3600`. Range responses allow seeking and partial audio/video transfer. Container names are allowlisted; the private attachment container is not part of this route.

This route requires an authenticated session through the fallback authorization policy, but it currently does **not** look up the owning post/story/account and reapply per-viewer audience rules. Knowing the media path can therefore bypass content-list privacy for another authenticated member. The controller is not a complete private-account media authorization boundary.

### 15.2 Private chat and comment attachments

`POST /api/Media` uploads an image/GIF/audio/video file up to 50 MiB. `AttachmentService` validates extension, declared media type and file signature, assigns a GUID and sanitized display name, stores bytes through `AttachmentFiles`, and saves owner/size/type metadata. If metadata save fails, that upload path attempts blob cleanup.

Sending a chat/comment links the GUID only after confirming the caller owns the attachment. `GET /api/Media/{guid}` authorizes the owner, a participating chat member, or a viewer of a comment referencing it. `DELETE` only removes the caller's unused attachment; foreign keys protect a concurrent attempt to link it. Referenced attachments cannot be deleted through the unused-upload action.

There is a narrower current limitation: attachment access through a chat checks participation, without reproducing all pending-request/block conversation checks. Do not infer full request-state secrecy for guessed attachment IDs merely from the thread endpoint's redaction. This is distinct from public-media audience enforcement.

### 15.3 Playback

`PostMedia`, `VideoPlayer`, `MusicPlayer` and `PostSoundtrack` choose the correct renderer. `useMediaPlayback` tracks progress, duration, buffering, seeking and play/pause. Intersection Observer detects roughly 60 percent visibility for automatic playback decisions. A shared playback coordinator controls mute state and coordinates audible media; muted video can coexist with its soundtrack. Browser autoplay refusal leaves the player paused rather than forcing playback.

The application stores media; it does not implement a general transcoding pipeline, adaptive bitrate streaming service or copyright licensing system. Allowed format recognition is different from proving all browsers can decode a particular uploaded codec.

## 16 Stories and expiration

`StoryComposer` sends media and optional caption/soundtrack. `StoryService` requires supported primary media up to 50 MiB, validates optional music and limits captions to 200 characters. It uploads to `stories`, stores a row with creation time and 24-hour expiry, and returns the display DTO.

The story feed includes the member, followed accounts and accepted friends, filtered by active expiry and audience. Stories are ordered within author groups. Groups prioritize the member's own group, then unseen groups, then recent activity. A public account's active stories can also be opened from their profile even when not in that feed; private profiles still need friends/admin access.

Viewing inserts a unique `(StoryId, ViewerId)` record. Repeated views do not create duplicates. The owner can list viewers; other members do not get that viewer list. Owners can delete their own stories.

Expired stories disappear from normal reads based on `ExpiresAt`, independently of cleanup timing. The Functions timer runs every 15 minutes and processes up to 500 expired rows. It deletes blobs before removing each row; a blob failure leaves the row for another attempt. Physical cleanup can therefore happen after the 24-hour visibility cutoff.

## 17 AI writing workflows

The frontend's `AgentStudio` gathers a brief, audience, tone and optional source text. `.NET GenAiClientService` uses Microsoft Agent Framework with an OpenAI-compatible chat completion provider. This is in-process orchestration, with outbound HTTP model requests; no separate GenAI container is involved.

`POST /api/GenAi/generate-text` preserves the simpler prompt-to-text contract. `GET /api/GenAi/workflows` reports configuration readiness. `POST /api/GenAi/workflows` supports `create-post` and `repurpose-post`.

```text
Request brief and source
  -> Planner produces a short plan
  -> Writer produces a caption
  -> Reviewer identifies corrections
  -> Editor returns the final caption
  -> Verifier: deterministic caption checks, then the content-safety model
  -> User reviews and edits
  -> Existing composer publishes only after a user action
```

The brief is at most 2,000 characters, audience 200, repurposing source 6,000, and final caption 2,200. Supported tones are friendly, professional and playful. Each request has isolated state and agent sessions. Intermediate steps are explicit deliverables, not hidden reasoning. The service checks all four stages completed and rejects empty, oversized, filtered or truncated output.

Provider configuration includes base URL, model, API key, timeout and output tokens. Hosted URLs require HTTPS; loopback HTTP is allowed for development. The default workflow timeout is 90 seconds with configured bounds. Optional NIM compatibility flags select token-limit fields and can disable provider thinking when supported. Agent provider retries are disabled to avoid silently multiplying paid generation calls.

The workflow returns editable text, steps and a review-required flag. It does not write posts/messages or give model-generated text permission to mutate an account. Cancellation stops later stages. Provider errors become controlled unavailable/time-out responses; logs record stage and safe failure detail without provider bodies, prompts or API keys.

After the Editor, `CaptionGuard` removes harmless wrapping and rejects drafts that leak workflow internals or contain links, emails or phone numbers absent from the request; more than three hashtags becomes a `warnings` entry. When `GenAI:Safety:Model` is configured, `ContentSafetyCheck` classifies the request and caption with a NemoGuard-style prompt and fails closed. Rejections return 422. `AiUsageQuota` charges each request's model calls against daily per-member and total caps in the shared abuse store and returns 429 when exhausted. See [Agent workflows](AGENT_WORKFLOWS.md).

Minor accounts cannot access the AI API families. Ordinary application features continue when AI is unconfigured; generation returns unavailable. Readiness is a configuration check, not proof that credentials or the selected hosted model currently work.

## 18 AI image generation

Image generation has a persisted asynchronous job lifecycle. `POST /api/Images` validates and creates `GeneratedImage`, then publishes the job ID to `image-generation`. The UI polls status while the worker operates.

Prompt cleaning removes control characters, normalizes whitespace and truncates to 800 characters. Styles are server-defined: none, photo, cinematic, anime, watercolor, 3d, neon and sketch. Aspect presets are square 1024 x 1024, portrait 768 x 1152 and landscape 1152 x 768. A positive supplied seed can be retained; otherwise a random seed is chosen.

The service allows two active jobs per user and 25 jobs in the previous 24 hours. This is a rolling window, not a midnight reset. A minimal prohibited-prompt regex exists; it is not a complete image moderation service. Quota checks are count-based service checks rather than a demonstrated atomic global reservation system.

```text
Queued -> Running -> Succeeded -> optional share as post
                  -> Failed
```

If queue publish fails, the job is marked Failed. Functions loads the row, ignores completed/failed jobs, checks account eligibility, marks Running, and calls the configured `IImageGenerator` with a 12-minute generation timeout. `ComfyUI` uses the embedded Flux workflow and a separately running GPU server. `NimImageClient` calls the configured hosted image model instead. The API and worker need consistent provider settings, but the worker is where generation occurs.

Successful output uploads to `ai-images`; SQL stores the path, status and timestamps. Ordinary provider failures are recorded as Failed instead of blindly retrying expensive generation. Account-erasure race checks try to prevent a deleted account's media from being recreated. A process crash or redelivery while a job is Running still deserves operational inspection; terminal-state skipping does not establish a cross-process lock for all in-progress jobs.

For ComfyUI, the client clones the embedded workflow, fills prompt/latent-size/sampler-seed nodes, posts it to `/prompt`, polls `/history/{promptId}`, then downloads output through `/view`. `Comfy:WorkflowPath` and node mappings allow another exported API-format graph. The ComfyUI server and model weights are separate from the application's containers. For NIM, the client sends a hosted-model request, handles provider status polling where needed and decodes the returned image. Hosted models accept specific sizes, so the NIM client snaps requested dimensions to the closest supported aspect ratio; stored request dimensions should not be mistaken for a guarantee of exact output dimensions. NIM's status readiness checks whether credentials are configured rather than making a paid generation request.

`GET /api/Images/{id}` and `/mine` return only the caller's jobs. Sharing a succeeded owned image creates a regular post, stores its post ID and publishes post-created notification activity. A later share normally returns the existing post ID. The share operation spans multiple saves rather than a single demonstrated concurrent-share transaction.

## 19 Ask your feed and RAG caching

### 19.1 Purpose and corpus

Ask your feed answers questions using retrieved application content. It does not query private chat or use an unrestricted browsing tool. `RagService` coordinates SQL corpus selection, embeddings, vector search, model answering and caching.

The default corpus includes up to 1,000 recent eligible posts and 3,000 text comments attached to selected posts. It excludes deleted/unconfirmed-required/minor or suspended authors as implemented, private post authors, hidden posts and hidden comments. It searches text, not the bytes of photos/audio/video. Source text is truncated and chunked into up to 1,000-character passages with a stride of 880, giving overlap. Comments include a short parent-post context.

`scope=following` filters by followed post authors plus the viewer; `scope=all` has no author subset. For comments this scope follows the parent post's author. The shared corpus is deliberately more restrictive than the ordinary feed: friends-only private posts are not added merely because a particular viewer can see them.

There are implementation boundaries to understand: `RagCorpus` uses its own eligibility predicates rather than `Audience.VisibleTo`. It does not apply viewer-specific block rules, and comment-author privacy is not the same predicate as post-author privacy. Those details should be considered when reviewing whether a particular answer respects the intended social visibility rules.

### 19.2 Request pipeline

1. `POST /api/Rag/ask` validates a question of 3-1,000 characters and `all`/`following` scope.
2. The service checks text/embedding configuration and starts a 210-second request deadline.
3. It reads SQL corpus version and eligible scope IDs, then hashes provider/model/retrieval settings, scope and normalized question into cache identity.
4. It checks a viewer/version-specific answer cache. Cached sources are resolved again against current eligible SQL rows.
5. On retrieval-cache miss, it embeds the question and ensures a versioned Chroma index exists. Cold index building has a 120-second deadline and a process-local gate.
6. Passages are embedded in batches of 32 and upserted. Model, dimensions and corpus revision participate in collection identity.
7. Chroma returns at most the configured top K, default six, filtered by scope and distance threshold, default 0.65.
8. Retrieved IDs are resolved through SQL again. Redis and Chroma do not decide account eligibility.
9. If no usable documents remain, a controlled no-evidence answer is returned and briefly cached.
10. A token-owned Redis lease prevents duplicate answer generation for the same key when Redis is available.
11. `RagAnswerGenerator` asks the model for a structured grounded response. Unknown source IDs, invalid output and unusable responses are rejected.
12. The version is rechecked and cited IDs resolved again before returning answer, excerpts, local post links and cache metadata.

Content changes during processing return 409 and invite retry rather than returning a knowingly mixed revision. A duplicate answer in progress can return 429. Dependencies can return unavailable and deadlines can return 504.

### 19.3 Cache layers

| Layer | Default lifetime | Key isolation and role |
| --- | --- | --- |
| Embedding cache | 24 hours | Provider/model/dimensions/input kind/text hash; query embeddings also isolate viewer |
| Retrieval cache | 5 minutes | Viewer, revision, scope, settings and question; stores matches |
| Answer cache | 3 minutes | Same isolation; SQL sources rechecked on read |
| Empty result | 30 seconds | Avoid repeated work for a no-evidence query |
| Answer lease | Up to 210 seconds | Token ownership prevents releasing another request's lock |

Redis failure bypasses caching and locking; it does not itself prevent retrieval. Chroma or model failure prevents successful answering. Old revision collections are pruned with a small retained history. The index is built on demand, not by a continuously running indexing queue.

`GET /api/Rag/status` reports configured/available/cache availability. Its provider configuration checks do not perform a paid model call. The response and question API use private/no-store HTTP cache headers. Citation validation establishes that source IDs exist and are eligible; it does not prove every model sentence is true.

**Primary sources:** [RAG service](../Backend/Services/Rag/RagService.cs), [corpus](../Backend/Services/Rag/RagCorpus.cs), [cache](../Backend/Services/Rag/RedisRagCache.cs), [options](../Backend/Services/Rag/RagOptions.cs).

## 20 Privacy guardian consent export and erasure

### 20.1 Public configuration and policy pages

`GET /api/privacy/config` returns policy version, minimum age, jurisdiction label, business/support/privacy/grievance contacts, guardian-process enablement and the signed-in member's minor flag. Legal pages include privacy, terms, refunds, cookies, business and accessibility. Operator details are supplied by configuration; a visible missing-details state is not a completed operator setup.

Privacy controls also mediate optional external media such as Google Maps and GIF content. These application features do not by themselves establish legal compliance; operator procedures, accurate notices and deployment decisions remain separate.

### 20.2 Guardian onboarding

1. An adult declares authority and acknowledges the current notice, then requests guardian verification by name/email.
2. The guardian service sends a code directly with its verification sender. This guardian-request path does not use the normal verification queue.
3. Correct email-code redemption issues a random management token; SQL stores its hash. Private guardian management uses the `X-Guardian-Token` header with the record ID.
4. An administrator separately verifies adult identity and parental authority using the configured operator procedure, then records an opaque reference. Email possession alone is not this approval.
5. The verified guardian consents for a distinct child email and birthday. A hashed, single-use grant is issued for seven days.
6. Minor registration must present that grant with matching email, birthday and policy version. It is marked used with registration.
7. Revocation invalidates the grant and increments an enrolled minor's session version. The ongoing login/request checks also require live valid consent.

The process is disabled unless operator information and the guardian verification procedure are configured. The Azure template explicitly sets guardian verification disabled. An administrator cannot simply bypass those checks by approving an unconfigured process.

### 20.3 Export

`POST /api/privacy/me/export` requires the current password and returns JSON account data: profile/preferences, posts, authored comments/messages, attachment metadata, stories, follows, likes, blocked accounts, sent message requests, filed reports and image requests. It omits password hashes and private security-token material.

This is the implemented export projection, not a byte-for-byte database backup or ZIP containing every uploaded file. In particular, its messages collection selects messages authored by the member; it is not a full incoming/outgoing conversation export.

### 20.4 Account deletion and media erasure

`POST /api/privacy/me/delete` requires current-password verification and the exact confirmation `DELETE`. Self-service erasure is blocked for administrator accounts with an instruction to transfer administration/contact the operator.

`AccountPrivacyService.DeleteAsync` uses a serializable relational transaction. It collects media references and writes `MediaErasure` tasks, then removes relevant notifications, messages involving the account, comments/likes, story views, graph relationships, verification rows, blocks, requests, personal reports, posts, stories, image jobs, attachments and linked consent data. It retains an anonymized user tombstone, clears identity/contact/profile/password data and increments `SessionVersion`. Moderation action records retain opaque references.

The SQL save includes the RAG corpus revision and cleanup tasks before commit. Blob deletion is deferred. Every 30 seconds, `PrivacyMaintenanceService` processes up to 100 due erasures, deleting ordinary blobs or private attachment blobs. Failed tasks increment attempts and back off up to 60 minutes. Successful tasks are removed. It also removes expired verification rows older than a day and unused guardian onboarding records older than 30 days.

Erasure is therefore immediately reflected in active SQL authorization and later completed in blob storage. Copies in backups, downloaded files, browser caches and external systems are separate retention concerns. Ordinary post deletion does not use all these same guarantees.

## 21 Administration reports and moderation

Members can report a post, comment, received message or account with an allowed reason and up to 1,000 characters of detail. Reports reject self-reporting and generally require a visible target; account reporting remains possible after blocking. Repeating the same open report returns the existing report ID. SQL stores bounded text/media snapshots so administrators can understand what was reported.

Administrator report APIs list and filter the queue, resolve reports, inspect users, suspend/unsuspend accounts, hide/restore posts and comments and inspect moderation history. Actions include dismissal, content removal, suspension and combined removal/suspension. Successful content removal can close other open reports against that target. A reported message is deleted rather than soft-hidden. Account reports use suspension rather than pretending an account is a post to hide.

Every implemented moderation action records moderator ID, action, target, note, timestamp and optional report. Suspending increments session version and blocks login and existing-token validation. Administrators cannot suspend themselves or another administrator through this service. Restore/unsuspend is explicit; hiding is reversible, message deletion is not the same operation.

The dashboard uses moderation summaries rather than fictional sales metrics. The users area includes private/suspended/reported filters and account detail with posts, reports and history. `GET /api/Admin/PostByDate` supplies publication dates for the posting calendar. Despite legacy Scheduler naming, that page is an activity calendar; there is no demonstrated future-post scheduling worker behind it. The map page is optional Google Maps centered on India and requires a configured browser key and external-media permission.

The weather endpoint is an administrator-protected sample endpoint, unrelated to social business workflows. Several legacy admin components remain in source; route reachability is defined by `App.js`, not by the mere existence of a component file.

**Primary sources:** [moderation service](../Backend/Services/Classes/ModerationService.cs), [safety controllers](../Backend/Controllers/SafetyController.cs), [admin UI](../Frontend/src/Admin/page/Moderation.jsx).

## 22 Frontend components accessibility and state

### 22.1 UI composition

`Home` composes the top bar, stories, feed and supporting people information. `Feeds` loads projected post pages; `PostCard` composes media and actions; `PostModal`/`PostDetail` load deeper discussion. `CreatePostModal` coordinates caption/media upload. `Profile` combines profile data, follow/friend/safety actions and posts. `Explore` combines discovery, recommended posts and AskFeed. `Studio` combines image generation and AgentStudio. Settings combines account, audience and privacy controls.

`ChatInboxProvider` shares inbox state and refresh behavior across the top bar and chat view. `PrivacyProvider` shares operator/minor state. Most screen/form state is local React state and effects. Axios feature utilities live under `utils`; there is no central Redux application store in this architecture.

### 22.2 Browser state and event coordination

Session storage holds non-secret profile/rendering hints. Theme and optional external-media preferences use browser helpers. Shared playback coordinates media. Session updates use an application event. Toast helpers provide transient status. File previews and link-file downloads use browser object URLs, which should be released when finished.

Async screens use cancellation and effect cleanup where implemented to avoid stale requests updating a different screen. Chat, studio and top bar use polling timers; unmount cleanup matters because duplicate timers increase request load.

### 22.3 Accessibility and keyboard support

The application exposes a skip-to-content link, keyboard help, labeled controls and modal focus behavior. Global shortcuts avoid normal typing targets, active dialogs, repeated keydown and input-method composition.

| Shortcut | Action |
| --- | --- |
| H, E, M, P | Home, Explore, Messages, Profile |
| N | Create post |
| `/` or Ctrl/Cmd K | Search |
| J / K | Next / previous feed card |
| L / C / S | Like, comment or share the focused/visible post |
| `?` | Keyboard help |
| Escape | Close current supported dialog |
| Enter / Shift Enter | Send or insert a new line where supported |
| Ctrl/Cmd Enter | Publish caption or send post share where supported |

Emoji choices and contact lists have arrow-key movement and Home/End behavior. Keyboard handlers account for composition events so typing languages that use an IME does not accidentally submit. Alt text is stored with posts. CSS combines application styles with Bootstrap, Material UI, Font Awesome and Tailwind; the presence of several styling systems makes shared theme and component boundaries important.

## 23 Local development Aspire and Docker

### 23.1 Direct development

Use the .NET 10 SDK and Node 22 for the main stack. The backend needs SQL, private JWT configuration and its selected service connections. The React frontend runs Vite; `VITE_API_ORIGIN` sets the development proxy target, not a browser-side alternate API origin.

```powershell
dotnet restore Backend/SocialMediaWeb.csproj
dotnet run --project Backend/SocialMediaWeb.csproj

# In another terminal
cd Frontend
npm ci
npm start
```

The Vite config defaults to proxying `/api` to `https://localhost:8443`; set a different target for direct `dotnet run` endpoints. It also proxies legacy media paths. If local certificate/key files exist in `storage/https`, Vite uses them and an HTTPS trust agent. Legacy hardcoded API URLs in source are transformed into same-origin paths during build. Do not make browser auth depend on a cross-origin cookie path.

### 23.2 Aspire

AppHost creates SQL Server and the `SocialMedia` database, Service Bus emulator queues, Azurite, API and Functions. `WaitFor` dependencies sequence process startup, and `WithReference`/environment injection supplies connections. AppHost does not automatically provide every setting configured by root Compose: Chroma, Redis, SMTP, private JWT and AI settings still need appropriate configuration.

```powershell
dotnet run --project Backend/SocialMediaWeb.AppHost/SocialMediaWeb.AppHost.csproj
```

### 23.3 Root Docker image construction

The root `Dockerfile` is the integrated build path:

1. Node 22 installs locked frontend dependencies and builds Vite assets.
2. An `nginx` target contains those assets and the repository edge configuration.
3. A .NET SDK stage restores the API and ServiceDefaults projects, copies backend source and Vite output into `wwwroot`, and publishes Release binaries.
4. The default final stage uses the .NET 10 ASP.NET runtime and starts `SocialMediaWeb.dll` on internal port 8080.

The combined image includes compiled frontend assets, not a running Node development server. Functions has its own Dockerfile/image. Standalone Frontend/Backend Dockerfiles also exist but are not the root Compose integrated build path.

### 23.4 Compose services and ports

| Service | Local host exposure | Persistent state |
| --- | --- | --- |
| nginx | 127.0.0.1:8080 redirect, 127.0.0.1:8443 HTTPS | Read-only certificate mount; static image assets |
| app | Internal 8080 only | Legacy Images/posts volumes; active uploads use blobs |
| chat-functions | Internal worker | Host state through Azurite |
| sqlserver | 127.0.0.1:1433 | `sqlserver-data` volume |
| azurite | 127.0.0.1:10000/10001/10002 | `storage/azurite` bind mount |
| servicebus | 127.0.0.1:5672 and configured 5300 | Emulator backed by separate throwaway SQL service |
| servicebus-sql | Not published | Separate from application SQL volume |
| smtp4dev | 127.0.0.1:5080 inbox, 2525 SMTP by default | SMTP inbox volume |
| chroma | 127.0.0.1:8001 by default | `chroma-data` volume |
| redis | 127.0.0.1:6380 by default | Cache only; no configured persistent data volume |

Compose sets the API to Production by default, disables development-code exposure and enables migration on startup. `depends_on` orders container starts but is not proof that SQL or a broker is ready to serve. A private JWT secret must replace the sample or startup deliberately fails.

```powershell
# On first setup, create .env from .env.example and set private configuration.
./scripts/Initialize-LocalHttps.ps1 -Trust
docker compose config --quiet
docker compose up --build -d
docker compose ps
docker compose logs --tail 100 app chat-functions
```

Do not delete data volumes as a routine application restart. SQL and blob storage contain different parts of user data and both matter for recovery.

### 23.5 Local Nginx request handling

Nginx terminates TLS, allows the configured localhost hosts, rejects unknown hosts/handshakes, serves `/assets/` directly and proxies other requests to the API. This means HTML authorization/fallback remains owned by ASP.NET Core rather than a blind Nginx `index.html` fallback.

It overwrites forwarded address/protocol headers using the connection it actually observed. The API trusts the configured edge IP. It limits request size to 80 MiB, edge traffic to 20 requests/second with burst handling, selected auth traffic to 20/minute, and concurrent connections per IP. It emits safe problem bodies for edge 429/413 responses and a request ID. Its access log excludes query strings, cookies and request bodies.

Hashed assets get immutable year-long caching, other assets shorter caching, and authenticated content uses upstream/private behavior. API proxy caching is off. Proxy read timeout is 240 seconds to exceed the RAG 210-second deadline. Automatic upstream replay is disabled to avoid duplicating mutations.

## 24 Azure infrastructure and deployment

### 24.1 Resources in Bicep

`infra/azure/main.bicep` describes a Log Analytics workspace, virtual network and infrastructure subnet, Azure Container Registry, a user-assigned managed identity with ACR pull permission, Storage account, Service Bus namespace and queues, Azure SQL server/database/firewall rule, Container Apps environment, API Container App and Functions Container App.

The API has external HTTPS-only ingress to port 8080 and serves the bundled React application. The Functions app has no public application ingress and stays running for queue/timer processing. Each uses 0.5 CPU and 1 GiB in the template. API minimum replicas is one and maximum defaults to one; Functions is fixed at one. Single active revision mode is selected.

The API trusts the configured infrastructure subnet for forwarded headers. SQL/Storage/Service Bus connections and other credentials are supplied as Container Apps secrets. Managed identity is used to pull ACR images; those data services still use keys/passwords in this template. The image provider is NIM. Guardian onboarding is disabled by template configuration. Chroma/Redis are not deployed here.

`customHostname` influences public-origin configuration but does not itself demonstrate DNS registration, certificate issuance or Container Apps custom-domain binding. Those must be managed separately before relying on that hostname.

### 24.2 CI

`.github/workflows/ci.yml` runs for pull requests, manual invocation and reusable calls from deployment. It runs .NET Release tests, frontend `npm ci`, `npm test` and production build, and compiles Bicep. Optional live integrations skip without their enabling environment/configuration.

### 24.3 Production workflow

`.github/workflows/deploy.yml` runs on pushes to `master` and manual invocation. It first requires reusable CI to pass. GitHub OIDC authenticates to Azure without a long-lived Azure login credential in GitHub. Production deployment concurrency is serialized and an active deployment is not canceled halfway.

The workflow writes parameters into a restricted temporary JSON file, provisions infrastructure without apps in pass one, logs into ACR, builds/pushes API and Functions images with commit-SHA and latest tags, then deploys apps in pass two referencing SHA tags. The temporary parameter file is removed in an always-run cleanup step. A retrying smoke test calls `/api/privacy/config` on the deployed URL.

The workflow does not build/deploy the local Nginx edge container; Azure ingress is the edge for that mode. The smoke test proves a public configuration route answers, not that chat delivery, email, image generation or RAG has passed an end-to-end production check. Database migrations still happen during API startup. Rolling back an image does not automatically roll back SQL schema changes.

## 25 Configuration reference

Never put private credential values in this document, source control or browser bundles. `.env.example` describes root Compose inputs; root `.env` is consumed by Compose. Direct .NET configuration uses nested keys such as `JWT__Secret`.

| Area | .NET settings | Purpose |
| --- | --- | --- |
| SQL | `ConnectionStrings__Con` or Aspire `SocialMedia` | Authoritative relational database |
| Storage | `ConnectionStrings__blobs`, `Blob__PublicBaseUrl` | Blob client and browser-reachable path mapping |
| Messaging | `ConnectionStrings__servicebus` | API broker connection |
| Worker | `ServiceBusConnection`, `AzureWebJobsStorage`, queue-name variables, `DurableTaskHubName` | Triggers, host storage and durable task history |
| JWT | `JWT__Secret`, `ValidIssuer`, `ValidAudience`, `TokenValidityInMinutes` | Session signing and validation |
| Origins | `Security__AllowedOrigins__N`, `TrustedProxies__N`, `TrustedNetworks__N`, `AllowedHosts` | Browser origins and trusted edge identity |
| Migrations | `Database__ApplyMigrations` | Whether API applies EF migrations on startup |
| Administrator | `Admin__Email`, `Admin__Password` | Seed/promote administrator through operator configuration |
| Verification | `Verification__HashKey`, `Verification__ExposeDevCodes` | Code digest key and constrained development disclosure |
| SMTP | `Smtp__Host`, `Port`, `UseStartTls`, `Username`, `Password`, `FromAddress`, `FromName` | Email delivery in API fallback and worker |
| Text AI | `GenAI__BaseUrl`, `ApiKey`, `Model`, `TimeoutSeconds`, `MaxOutputTokens`, `UseLegacyMaxTokens`, `DisableThinking` | Agent provider and request compatibility |
| Embeddings | `Embeddings__BaseUrl`, `ApiKey`, `Model`, `Dimensions` | Embedding provider; API key can fall back to text AI key |
| Retrieval | `Chroma__BaseUrl`, `Redis__ConnectionString`, `Rag__*` | Vector index, caches and corpus/search bounds |
| Image AI | `ImageGeneration__Provider`, `ImageGeneration__Nim__*`, `Comfy__BaseUrl` | Provider selected separately on API/worker |
| GIF | `Giphy__ApiKey` | Browser provider lookup configuration |
| Privacy | `Privacy__BusinessName`, `BusinessAddress`, `SupportEmail`, `PrivacyEmail`, `GrievanceOfficer` | Operator details and public configuration |
| Guardian | `Privacy__GuardianVerificationEnabled`, `GuardianVerificationProcedure` | Operator-controlled minor registration enablement |
| Telemetry | `OTEL_EXPORTER_OTLP_ENDPOINT` | Optional OpenTelemetry export |
| Vite | `VITE_API_ORIGIN`, `VITE_GOOGLE_MAPS_API_KEY` | Development proxy and optional public map key |

In the table, abbreviated names after a full prefix remain under that prefix, for example `Smtp__Port` and `JWT__ValidIssuer`. Changing root `.env` does not reconfigure an already running container until it is recreated. The API and worker are distinct configuration consumers; an API-only provider change does not necessarily update worker behavior.

Default local dependencies include Chroma at localhost:8001, Redis at localhost:6380, ComfyUI at port 8188, and an OpenAI-compatible NVIDIA base URL for AI integrations. These are configured endpoints, not evidence that a service is reachable or a hosted model is currently available.

## 26 Removed Python backend

An alternative FastAPI implementation (`FastAPIBackend/`) existed until 5 December 2026. It has been removed: the .NET API is the only backend. Its code remains in git history.

## 27 Testing observability and troubleshooting

### 27.1 Tests and what they prove

The .NET suite includes service behavior, auth/middleware, privacy, safety/moderation, admin access, chat idempotency, notifications, feed/recommendations, media, AI provider payloads, workflows and RAG. Frontend Vitest/Testing Library tests cover auth forms, feed/composer, chat/inbox, GIF and attachments, modals, privacy, safety, keyboard and sharing behavior.

```powershell
dotnet test Backend/tests/SocialMediaWeb.Tests/SocialMediaWeb.Tests.csproj

cd Frontend
npm test
npm run build
```

Optional integration tests use environment gates such as `GENAI_SIMULATION_URL`, `RUN_RAG_INTEGRATION`, `RAG_SQL_CONNECTION`, and live-provider switches. Provider mocks/simulations in `postman/` exercise HTTP contracts without using real model credentials. Those tests establish local integration behavior; they do not establish live model access, current provider uptime or output quality. Historical test counts in older guides are dated results, not results from this documentation task.

`scripts/Test-Security.ps1` and `Test-Nginx.ps1` target deployment hardening. HTTPS initialization prepares local certificate/trust material. No application data changes, deployments or paid provider calls are required merely to read this architecture.

### 27.2 Logs and health

The API and worker write logs to stdout; Azure routes container logs to Log Analytics. ServiceDefaults enables ASP.NET, HTTP-client and runtime telemetry instrumentation. Export is conditional on an OTLP endpoint. The default health mapping exposes `/health` and `/alive` in Development only, not Production. The configured health check is a basic self check, not a comprehensive SQL/broker/blob readiness probe.

Nginx supplies request IDs and sanitized edge logs. Agent generation deliberately limits logged failure details. Other components have their own logging behavior; do not assume all logs have identical redaction guarantees. Monitor worker failures and dead letters as well as API responses, because a successful HTTP write does not prove downstream completion.

### 27.3 Troubleshooting by symptom

| Symptom | First places to inspect |
| --- | --- |
| API exits immediately | Private JWT secret, connection settings, migration failure and administrator startup logs |
| Login returns email-confirmation error | SMTP inbox/delivery, confirmation state and code resend; phone verification is not an email bypass |
| Browser writes return 403 | Initial session/CSRF GET, cookie/header match, origin, HTTPS and same-origin proxy |
| Session suddenly invalid | Expiry, password reset/change, suspension, consent revocation, email change or session-version mismatch |
| 428 during login | Bot proof challenge handling and browser worker completion |
| 429 | API named/global policy, Nginx throttling, image quota or duplicate RAG generation; identify which layer answered |
| Post visible but no notice | NotificationPublisher warning, broker connection, Functions trigger, preferences and NotificationStore eligibility |
| Chat saved but worker warns | Direct SQL save can succeed independently of broker publish; compare message GUID and worker logs |
| Incoming thread cannot open | Pending/declined message request, block or invalid counterpart state |
| Image remains queued/running | Worker running, image queue, provider connectivity, job row, lock/timeout and process crashes |
| Image job fails quickly | Provider selection/key/model, prompt/style/aspect validation, queue publishing or quota |
| Media not found | Stored URL mapping, container/key, blob existence, allowed MIME/extension and session cookie |
| Story disappears before cleanup | Expected expiry filter; physical cleanup runs later |
| RAG unavailable in Azure | Chroma/Redis are absent from default Bicep; check external configuration plus model credentials |
| RAG says feed changed | SQL corpus revision changed during processing; retry on the new revision |
| Guardian signup locked | Enablement, required operator details/procedure, email verification, admin approval and unused matching grant |
| Calendar shows no future scheduler | Expected: the routed calendar displays actual publication history |

## 28 Consistency boundaries and current limitations

These details describe current code behavior and constraints rather than implemented future features.

| Boundary | What is guaranteed or attempted | Practical limitation |
| --- | --- | --- |
| SQL identity vs browser cache | API validates claims and current SQL state | Cached UI can briefly be stale |
| Chat save vs broker | SQL save precedes best effort publication | Broker event may be absent although a message exists |
| Social write vs notification | Main SQL write completes independently | Failed publish can lose the notice; no general event outbox |
| SQL account erasure vs blobs | Cleanup tasks commit with SQL erasure | Bytes disappear later and outside backup/cache copies |
| Ordinary deletion vs blobs | Best effort direct deletion | Not all paths use the erasure outbox; relative-path checks matter |
| Thread permissions vs attachments | Chat endpoint gates requests; attachment endpoint checks participants | Attachment gate is narrower than full chat state/block rules |
| Content lists vs media URLs | Audience filters SQL feed/profile reads | PublicMedia lacks owner/audience revalidation |
| Ordinary feed vs RAG | RAG rechecks its own SQL eligibility and revision | Its predicates do not reproduce all viewer block/private-comment rules |
| Cache vs truth | SQL is rechecked for RAG source eligibility | Citation identity validation is not factual proof of model prose |
| Replica scaling | Default API max one | In-memory abuse state, per-process limits and startup migrations need redesign before scaling |
| Image job lifecycle | Completed jobs are skipped | Running-job crashes/concurrent consumers need careful operational handling |
| Azure deployment vs local stack | API, worker and managed data services provisioned | No Chroma/Redis or local Nginx edge in the template |

Additional growth constraints include unpaged profile posts, large directory/calendar reads in legacy paths, LIKE-based user search, polling-based chat/notifications and media bytes flowing through the API container. SQL provider configuration does not enable transient-fault retries; adding `EnableRetryOnFailure` requires coordinating explicit transaction execution strategies rather than a blind one-line toggle.

OpenTelemetry instrumentation exists, but the template does not configure a complete Application Insights/alerting solution. Production health endpoints, queue dead-letter alerting, backup retention, Blob soft delete and disaster-recovery procedures need explicit operational work. The current prompt regex is not comprehensive image safety screening. Story reports and a formal appeals workflow are not part of the current reports implementation.

## 29 How to extend the project

### 29.1 Add a normal feature

Start with the user action and choose the correct existing route/service boundary. Define a request DTO and a safe response DTO. Use the current authenticated user ID for ownership, apply `Audience` or a deliberate equivalent for reads, and enforce permissions in the service. Register a new service in `Program.cs` if necessary. Add an EF migration for persisted changes rather than modifying a live database manually. Build a feature utility and screen/component and add a route only when a new screen is needed.

Use validation and error/status conventions appropriate to the feature. Add meaningful service/middleware/UI tests for new behavior. Check browser CSRF and same-origin behavior as well as bearer-tool calls. If the change affects RAG content or visibility, review revision tracking and corpus predicates.

### 29.2 Add a queue workflow

Define a bounded message contract with stable identifiers, validate it at producer and consumer boundaries, and choose an idempotency key. Add the queue to the local emulator, Aspire and Azure provisioning. Add the producer and worker registrations/configuration in both hosts. Decide whether losing a publish after a SQL save is acceptable; if it is not, implement a transactional SQL outbox. Define retries, expiry, duplicate handling, cancellation, dead-letter monitoring and recovery before calling the workflow durable.

### 29.3 Add media or an AI provider

For new media types, review file signature, extension/MIME allowlists, size limits at edge/Kestrel/form/service layers, browser decoding, privacy authorization, URL mapping, erasure and content-safety implications. For a new image provider, implement `IImageGenerator` and register through provider selection; for text, adapt the agent factory/configuration. Keep private keys in server configuration and use deterministic provider stand-ins for integration checks.

### 29.4 Keep one backend

The .NET API is the only backend. Add features there; don't reintroduce a parallel implementation that would have to be kept in parity.

## 30 Glossary and reading path

| Term | Meaning in this project |
| --- | --- |
| SPA | React app which changes screens in the browser using client-side routes |
| Controller | HTTP boundary which binds inputs and returns status/JSON |
| Service | In-process business behavior used by controllers or workers |
| DTO | Deliberately selected request/response fields rather than an entire SQL entity |
| EF Core | .NET object/relational layer translating queries and saves to SQL |
| Migration | Ordered schema change tracked alongside application source |
| JWT | Signed session credential validated by API and current account state |
| CSRF | Cross-site request forgery protection for automatically attached cookies |
| Blob | Stored media object; SQL normally contains its reference and metadata |
| Service Bus | Broker delivering work messages between API and worker |
| Durable orchestration | Persisted workflow coordinating retriable chat activities |
| Idempotency | Repeating the same operation converges without creating another record |
| Outbox | Persisted work committed with SQL so another loop can finish a cross-store action |
| RAG | Retrieval augmented generation: retrieve source text before asking a model to answer |
| Embedding | Numeric representation of text used for similarity search |
| Chroma | Derived vector search store used by Ask your feed |
| Redis | Optional shared RAG cache and answer lease store; not currently the general abuse-state store |
| Aspire | Local orchestration for .NET processes and their development dependencies |

For a first code-reading pass, follow `Frontend/src/index.js` -> `App.js` -> `utils/api.js` -> `Backend/Program.cs`. Then trace a simple action through `PostController` -> `SocialMedia` -> `ApplicationDbContext`, and a queued action through `ChatService` -> `ServiceBusService` -> `ChatDeliveryFunctions`. Read `Audience` before modifying visibility, and `AccountPrivacyService` before modifying deletion. Read the RAG corpus and versioning code together when changing search eligibility.

The following appendices make the source-level surface searchable without replacing these behavioral explanations.

## 31 API route reference

Routes below are extracted from active controller attributes. ASP.NET route constraints such as `:int` are retained to show accepted path types. All .NET API endpoints require an eligible authenticated session unless explicitly marked anonymous; administrator controllers additionally require Admin. Cookie writes also require CSRF. Consult the linked method for exact DTOs, query parameters and status handling.

### 31.1 ASP NET Core controllers

#### AccountController

Source: [AccountController.cs](../Backend/Controllers/AccountController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Account/session` | Session |
| POST | `/api/Account/logout` | Logout |
| POST | `/api/Account/register` | Register |
| POST | `/api/Account/login` | Login |
| GET | `/api/Account/availability` | Availability |
| POST | `/api/Account/code/send` | SendCode |
| POST | `/api/Account/code/confirm` | ConfirmCode |
| GET | `/api/Account/me/settings` | GetSettings |
| PUT | `/api/Account/me/settings` | UpdateSettings |
| PUT | `/api/Account/me/password` | ChangePassword |
| PUT | `/api/Account` | UpdateUser |
| GET | `/api/Account/{id:int}` | GetSingleUser |
| GET | `/api/Account/{id:int}/profile` | GetProfile |
| GET | `/api/Account/Get` | GetUsers |
| GET | `/api/Account/Search` | Search |

#### AdminController

Source: [AdminController.cs](../Backend/Controllers/AdminController.cs). Access: Administrator. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Admin/PostByDate` | GetPostsByDay |
| GET | `/api/Admin/GetUserDetail` | GetUserDetails |

#### ChatController

Source: [ChatController.cs](../Backend/Controllers/ChatController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Chat` | Send |
| GET | `/api/Chat/inbox` | Inbox |
| GET | `/api/Chat/with/{otherUserId:int}` | GetConversation |
| PUT | `/api/Chat/with/{otherUserId:int}/read` | MarkRead |
| GET | `/api/Chat/with/{otherUserId:int}/status` | Status |
| POST | `/api/Chat/requests/{senderId:int}/accept` | Accept |
| POST | `/api/Chat/requests/{senderId:int}/decline` | Decline |

#### CommentController

Source: [CommentController.cs](../Backend/Controllers/CommentController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Comment` | AddCommentToPost |
| GET | `/api/Comment/{postId}` | PostComments |

#### FollowsController

Source: [FollowsController.cs](../Backend/Controllers/FollowsController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Follows/{targetId:int}/toggle` | Toggle |
| GET | `/api/Follows/{userId:int}/followers` | Followers |
| GET | `/api/Follows/{userId:int}/following` | Following |
| GET | `/api/Follows/people` | People |
| GET | `/api/Follows/suggestions` | Suggestions |

#### FriendsController

Source: [FriendsController.cs](../Backend/Controllers/FriendsController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Friends` | SendfriendRequest |
| POST | `/api/Friends/{senderId:int}` | AcceptFriendRequest |
| POST | `/api/Friends/{senderId:int}/{receiverId:int}` | AcceptFriendRequestWithReceiver |
| DELETE | `/api/Friends/{senderId:int}/{receiverId:int}` | DeleteOrDeclineFriendRequest |
| GET | `/api/Friends/status/{otherUserId:int}` | GetFriendshipStatus |
| GET | `/api/Friends/{userId:int}/friends` | GetAllFriends |
| GET | `/api/Friends/me/requests` | Requests |
| GET | `/api/Friends/me/requestuser` | RequestUser |
| GET | `/api/Friends/{userId:int}/myfriends` | MyFriends |
| GET | `/api/Friends/{userId:int}/friendscount` | MyFriendsCount |

#### GenAiController

Source: [GenAiController.cs](../Backend/Controllers/GenAiController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/GenAi/workflows` | GetWorkflows |
| POST | `/api/GenAi/generate-text` | GenerateText |
| POST | `/api/GenAi/workflows` | RunWorkflow |

#### GifsController

Source: [GifsController.cs](../Backend/Controllers/GifsController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Gifs/config` | Config |

#### ImagesController

Source: [ImagesController.cs](../Backend/Controllers/ImagesController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Images/status` | Status |
| POST | `/api/Images` | Generate |
| GET | `/api/Images/{id:int}` | Get |
| GET | `/api/Images/mine` | Mine |
| POST | `/api/Images/{id:int}/share` | Share |

#### LikesController

Source: [LikesController.cs](../Backend/Controllers/LikesController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Likes` | LikePost |
| POST | `/api/Likes/toggle` | ToggleLike |

#### MediaController

Source: [MediaController.cs](../Backend/Controllers/MediaController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Media` | Upload |
| GET | `/api/Media/{id:guid}` | Read |
| DELETE | `/api/Media/{id:guid}` | DeleteUnused |

#### NotificationsController

Source: [NotificationsController.cs](../Backend/Controllers/NotificationsController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Notifications/me` | GetNotifications |
| GET | `/api/Notifications/me/unread-count` | UnreadCount |
| POST | `/api/Notifications/me/read` | MarkAllRead |

#### PostController

Source: [PostController.cs](../Backend/Controllers/PostController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Post` | CreatePost |
| POST | `/api/Post/Comments` | CreateComment |
| GET | `/api/Post/UserPost` | UserPost |
| GET | `/api/Post/feed` | Feed |
| GET | `/api/Post/recommended` | Recommended |
| GET | `/api/Post/user/{userId:int}` | PostsByUser |
| GET | `/api/Post/details/{postId:int}` | PostDetails |
| DELETE | `/api/Post/{postId:int}` | DeletePost |
| GET | `/api/Post/{id:int}` | GetSingleUser |

#### PrivacyController

Source: [PrivacyController.cs](../Backend/Controllers/PrivacyController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/privacy/config` | Configuration |
| POST | `/api/privacy/guardian/request` | RequestGuardian |
| POST | `/api/privacy/guardian/verify` | VerifyGuardian |
| GET | `/api/privacy/guardian/{id:guid}` | GuardianStatus |
| POST | `/api/privacy/guardian/{id:guid}/consent` | GiveConsent |
| POST | `/api/privacy/guardian/{id:guid}/revoke` | Revoke |
| GET | `/api/privacy/guardian/reviews` | Reviews |
| POST | `/api/privacy/guardian/{id:guid}/review` | Review |
| POST | `/api/privacy/me/export` | Export |
| POST | `/api/privacy/me/delete` | Delete |

#### PublicMediaController

Source: [PublicMediaController.cs](../Backend/Controllers/PublicMediaController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/PublicMedia/{container}/{**key}` | Read |

#### RagController

Source: [RagController.cs](../Backend/Controllers/RagController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Rag/status` | Status |
| POST | `/api/Rag/ask` | Ask |

#### SafetyController

Source: [SafetyController.cs](../Backend/Controllers/SafetyController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Reports/options` | Options |
| POST | `/api/Reports` | Report |
| GET | `/api/Blocks` | Blocked |
| POST | `/api/Blocks/{userId:int}` | Block |
| DELETE | `/api/Blocks/{userId:int}` | Unblock |

#### ModerationController

Source: [SafetyController.cs](../Backend/Controllers/SafetyController.cs). Access: Administrator. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/api/Moderation/summary` | Summary |
| GET | `/api/Moderation/reports` | Reports |
| POST | `/api/Moderation/reports/{id:int}/resolve` | Resolve |
| GET | `/api/Moderation/users` | Users |
| GET | `/api/Moderation/users/{id:int}` | UserDetail |
| POST | `/api/Moderation/users/{id:int}/suspend` | Suspend |
| POST | `/api/Moderation/users/{id:int}/unsuspend` | Unsuspend |
| POST | `/api/Moderation/posts/{id:int}/{operation:regex(^(hide\|restore)$)}` | Post |
| POST | `/api/Moderation/comments/{id:int}/{operation:regex(^(hide\|restore)$)}` | Comment |
| GET | `/api/Moderation/history` | History |

#### StoriesController

Source: [StoriesController.cs](../Backend/Controllers/StoriesController.cs). Access: Authenticated session by default. 

| Method | Path | Action |
| --- | --- | --- |
| POST | `/api/Stories` | Create |
| GET | `/api/Stories/feed` | Feed |
| GET | `/api/Stories/user/{userId:int}` | ByUser |
| POST | `/api/Stories/{storyId:int}/view` | View |
| GET | `/api/Stories/{storyId:int}/viewers` | Viewers |
| DELETE | `/api/Stories/{storyId:int}` | Delete |

#### WeatherForecastController

Source: [WeatherForecastController.cs](../Backend/Controllers/WeatherForecastController.cs). Access: Administrator. 

| Method | Path | Action |
| --- | --- | --- |
| GET | `/WeatherForecast` | Get |

Additional development-only endpoints are `/swagger`, `/health` and `/alive` as configured in Program and ServiceDefaults. Frontend route fallback is described in section 4. Commented-out actions are omitted.

## 32 Entity property reference

The following are public properties declared in the .NET model classes, including navigation properties. They are not all response fields or SQL columns: navigation collections represent relationships, and DTOs control API exposure. A question mark marks a nullable C# type. Default initializers and annotations are kept where present. SQL types, indexes and constraints are finalized by EF model configuration and migrations.

### ChatMessage

Source: [ChatMessage.cs](../Backend/Models/ChatMessage.cs).

```csharp
public class ChatMessage
public int Id { get; set; }
public Guid? AttachmentId { get; set; }
public MediaAttachment? Attachment { get; set; }
public Guid MessageId { get; set; } = Guid.NewGuid();
public string Content { get; set; } = string.Empty;
public DateTime SentAt { get; set; } = DateTime.UtcNow;
public DateTime? DeliveredAt { get; set; }
public bool IsRead { get; set; } = false;
public int SenderId { get; set; }
public User? Sender { get; set; }
public int ReceiverId { get; set; }
public User? Receiver { get; set; }
```

### Comment

Source: [Comment.cs](../Backend/Models/Comment.cs).

```csharp
public class Comment
public int Id { get; set; }
public Guid? AttachmentId { get; set; }
public MediaAttachment? Attachment { get; set; }
public string? GifId { get; set; }
public string? Text { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.Now;
public DateTime? HiddenAt { get; set; }
public int UserId { get;set; }
public User? User { get; set; }
public int PostId { get; set; }
public SocialMediaPost? SocialMediaPost { get; set; }
```

### Follow

Source: [Follow.cs](../Backend/Models/Follow.cs).

```csharp
public class Follow
public int Id { get; set; }
public int FollowerId { get; set; }
public User? Follower { get; set; }
public int FollowingId { get; set; }
public User? Following { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
```

### Friend

Source: [Friend.cs](../Backend/Models/Friend.cs).

```csharp
public class Friend
public int Id { get; set; }
public int? SenderId { get; set; }
public int? ReceiverId { get; set; }
public bool IsAccepted { get; set; }
public DateTime AcceptedAt { get; set; } = DateTime.Now;
public virtual User? Sender { get; set; }
public virtual User? Receiver { get; set; }
```

### GeneratedImage

Source: [GeneratedImage.cs](../Backend/Models/GeneratedImage.cs).

```csharp
public class GeneratedImage
public int Id { get; set; }
public int UserId { get; set; }
public User? User { get; set; }
public string Prompt { get; set; } = string.Empty;
public string Style { get; set; } = "none";
public int Width { get; set; }
public int Height { get; set; }
public long Seed { get; set; }
public string Status { get; set; } = GeneratedImageStatus.Queued;
public string? ImagePath { get; set; }
public string? Error { get; set; }
public int? PostId { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime? StartedAt { get; set; }
public DateTime? CompletedAt { get; set; }
public static class GeneratedImageStatus
public const string Queued = "Queued";
public const string Running = "Running";
public const string Succeeded = "Succeeded";
public const string Failed = "Failed";
```

### GuardianConsent

Source: [GuardianConsent.cs](../Backend/Models/GuardianConsent.cs).

```csharp
public sealed class GuardianConsent
public Guid Id { get; set; } = Guid.NewGuid();
[MaxLength(80)] public string GuardianName { get; set; } = "";
[MaxLength(254)] public string GuardianEmail { get; set; } = "";
[MaxLength(64)] public string CodeHash { get; set; } = "";
public DateTime CodeExpiresAt { get; set; }
[ConcurrencyCheck] public int CodeAttempts { get; set; }
[ConcurrencyCheck] public DateTime? EmailVerifiedAt { get; set; }
[MaxLength(64)] public string? ManagementTokenHash { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
[ConcurrencyCheck] public DateTime? AdultAndAuthorityVerifiedAt { get; set; }
public int? ReviewedBy { get; set; }
[MaxLength(200)] public string? VerificationReference { get; set; }
public DateTime? ConsentAt { get; set; }
[MaxLength(20)] public string? PolicyVersion { get; set; }
[MaxLength(254)] public string? ChildEmail { get; set; }
public DateTime? ChildBirthday { get; set; }
[MaxLength(64), ConcurrencyCheck] public string? GrantHash { get; set; }
public DateTime? GrantExpiresAt { get; set; }
[ConcurrencyCheck] public DateTime? UsedAt { get; set; }
public int? ChildUserId { get; set; }
[ConcurrencyCheck] public DateTime? RevokedAt { get; set; }
```

### Like

Source: [Like.cs](../Backend/Models/Like.cs).

```csharp
public class Like
public int Id { get; set; }
public DateTime? CreatedAt { get; set; }=DateTime.Now;
public int UserId { get; set; }
public User? User { get; set; }
public int PostId { get; set; }
public SocialMediaPost? Post { get; set; }
```

### MediaAttachment

Source: [MediaAttachment.cs](../Backend/Models/MediaAttachment.cs).

```csharp
public sealed class MediaAttachment
public Guid Id { get; set; } = Guid.NewGuid();
public int OwnerId { get; set; }
[MaxLength(200)] public string BlobName { get; set; } = "";
[MaxLength(200)] public string Name { get; set; } = "";
[MaxLength(16)] public string Type { get; set; } = "";
[MaxLength(100)] public string ContentType { get; set; } = "";
public long Size { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
```

### MediaErasure

Source: [MediaErasure.cs](../Backend/Models/MediaErasure.cs).

```csharp
public sealed class MediaErasure
public long Id { get; set; }
[MaxLength(40)] public string Container { get; set; } = "";
[MaxLength(1000)] public string Path { get; set; } = "";
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
public int Attempts { get; set; }
```

### Moderation

Source: [Moderation.cs](../Backend/Models/Moderation.cs).

```csharp
public sealed class Block
public int Id { get; set; }
public int BlockerId { get; set; }
public User? Blocker { get; set; }
public int BlockedId { get; set; }
public User? Blocked { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public static class MessageRequestStatus
public const string Pending = "Pending";
public const string Accepted = "Accepted";
public const string Declined = "Declined";
public sealed class MessageRequest
public int Id { get; set; }
public int SenderId { get; set; }
public User? Sender { get; set; }
public int ReceiverId { get; set; }
public User? Receiver { get; set; }
[MaxLength(10)] public string Status { get; set; } = MessageRequestStatus.Pending;
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime? RespondedAt { get; set; }
public static class ReportTargets
public const string Post = "Post";
public const string Comment = "Comment";
public const string Message = "Message";
public const string User = "User";
public static class ReportReasons
public static class ReportStatus
public const string Open = "Open";
public const string Actioned = "Actioned";
public const string Dismissed = "Dismissed";
public sealed class Report
public int Id { get; set; }
public int ReporterId { get; set; }
public User? Reporter { get; set; }
[MaxLength(10)] public string TargetType { get; set; } = "";
public int TargetId { get; set; }
public int? TargetUserId { get; set; }
[MaxLength(20)] public string Reason { get; set; } = "";
[MaxLength(1000)] public string? Details { get; set; }
[MaxLength(2000)] public string? ContentSnapshot { get; set; }
[MaxLength(1000)] public string? MediaSnapshot { get; set; }
[MaxLength(10)] public string Status { get; set; } = ReportStatus.Open;
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime? ResolvedAt { get; set; }
public int? ResolvedById { get; set; }
[MaxLength(500)] public string? ResolutionNote { get; set; }
public sealed class ModerationAction
public int Id { get; set; }
public int ModeratorId { get; set; }
[MaxLength(30)] public string Action { get; set; } = "";
[MaxLength(10)] public string TargetType { get; set; } = "";
public int TargetId { get; set; }
public int? ReportId { get; set; }
[MaxLength(500)] public string? Note { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
```

### Notification

Source: [Notification.cs](../Backend/Models/Notification.cs).

```csharp
public class Notification
public int Id { get; set; }
public Guid EventId { get; set; }
public string Type { get; set; } = string.Empty;
public int RecipientId { get; set; }
public User? Recipient { get; set; }
public int ActorId { get; set; }
public User? Actor { get; set; }
public int? PostId { get; set; }
public SocialMediaPost? Post { get; set; }
public string? Text { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public bool IsRead { get; set; }
```

### RagCorpusState

Source: [RagCorpusState.cs](../Backend/Models/RagCorpusState.cs).

```csharp
public sealed class RagCorpusState
public int Id { get; set; } = 1;
public long Version { get; set; }
```

### SocialMediaPost

Source: [SocialMediaPost.cs](../Backend/Models/SocialMediaPost.cs).

```csharp
public class SocialMediaPost
public int Id { get; set; }
public string? ImagePath { get; set; }
[MaxLength(500)] public string? AltText { get; set; }
public string? Descriprion { get; set; }
public int? UserId { get; set; }
public User? User { get;set; }
public DateTime? CreatedAt { get; set; }
public string? MusicPath { get; set; }
public string? MusicTitle { get; set; }
public string? MusicArtist { get; set; }
public DateTime? HiddenAt { get; set; }
public ICollection<Comment> Comments { get; set; } = new List<Comment>();
public ICollection<Like> Likes { get; set; } = new List<Like>();
```

### Story

Source: [Story.cs](../Backend/Models/Story.cs).

```csharp
public class Story
public int Id { get; set; }
public int UserId { get; set; }
public User? User { get; set; }
public string MediaPath { get; set; } = string.Empty;
public string? Caption { get; set; }
public string? MusicPath { get; set; }
public string? MusicTitle { get; set; }
public string? MusicArtist { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(24);
public ICollection<StoryView> Views { get; set; } = new List<StoryView>();
public class StoryView
public int Id { get; set; }
public int StoryId { get; set; }
public Story? Story { get; set; }
public int ViewerId { get; set; }
public User? Viewer { get; set; }
public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
```

### User

Source: [User.cs](../Backend/Models/User.cs).

```csharp
public class User
public int Id { get; set; }
public string? Name { get; set; }
public DateTime Dob { get; set; }
public string? Email { get; set; }
public string? PasswordHash { get; set; }
public int SessionVersion { get; set; }
[MaxLength(20)] public string? AcceptedPolicyVersion { get; set; }
public DateTime? TermsAcceptedAt { get; set; }
public DateTime? PrivacyAcknowledgedAt { get; set; }
public Guid? GuardianConsentId { get; set; }
public GuardianConsent? GuardianConsent { get; set; }
public bool IsDeleted { get; set; } = false;
public string? Role { get; set; }
public string? ImagePath { get; set; }
public string? Information { get;set; }
public string? Username { get; set; }
public string? PhoneNumber { get; set; }
public bool EmailConfirmed { get; set; }
public bool EmailConfirmationRequired { get; set; }
public bool PhoneConfirmed { get; set; }
public string Theme { get; set; } = "system";
public bool MuteLikeNotifications { get; set; }
public bool MuteCommentNotifications { get; set; }
public bool MuteFollowNotifications { get; set; }
public bool MuteNewPostNotifications { get; set; }
public bool IsPrivate { get; set; }
public DateTime? SuspendedAt { get; set; }
[MaxLength(500)] public string? SuspensionReason { get; set; }
public virtual ICollection<Friend> Senders { get; set; } = new List<Friend>();
public virtual ICollection<Friend> Receivers { get; set; } = new List<Friend>();
```

### VerificationCode

Source: [VerificationCode.cs](../Backend/Models/VerificationCode.cs).

```csharp
public class VerificationCode
public int Id { get; set; }
public int UserId { get; set; }
public User? User { get; set; }
public string Target { get; set; } = string.Empty;
public string Channel { get; set; } = string.Empty;
public string Purpose { get; set; } = string.Empty;
public string CodeHash { get; set; } = string.Empty;
public int Attempts { get; set; }
public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
public DateTime ExpiresAt { get; set; }
public DateTime? ConsumedAt { get; set; }
```

## 33 Migration reference

EF migration filenames are ordered schema history, not separate services. Designer files and the snapshot capture EF metadata. Existing databases apply only missing migrations; never replace an established schema by assuming that changing a model class alone changes SQL.

| Migration | Source |
| --- | --- |
| 20240706063420_Init | [Migration](../Backend/Migrations/20240706063420_Init.cs) |
| 20260907162659_AddChatMessages | [Migration](../Backend/Migrations/20260907162659_AddChatMessages.cs) |
| 20260908161223_Initial | [Migration](../Backend/Migrations/20260908161223_Initial.cs) |
| 20261010022532_AddNotifications | [Migration](../Backend/Migrations/20261010022532_AddNotifications.cs) |
| 20261010071357_AddFollowsStoriesVerification | [Migration](../Backend/Migrations/20261010071357_AddFollowsStoriesVerification.cs) |
| 20261010074303_AddMusic | [Migration](../Backend/Migrations/20261010074303_AddMusic.cs) |
| 20261018102739_AddGeneratedImages | [Migration](../Backend/Migrations/20261018102739_AddGeneratedImages.cs) |
| 20261104125416_AddMediaAttachments | [Migration](../Backend/Migrations/20261104125416_AddMediaAttachments.cs) |
| 20261104133230_AddCommentGiphy | [Migration](../Backend/Migrations/20261104133230_AddCommentGiphy.cs) |
| 20261105044507_RequireEmailConfirmationForNewAccounts | [Migration](../Backend/Migrations/20261105044507_RequireEmailConfirmationForNewAccounts.cs) |
| 20261105053957_AddRagCorpusVersion | [Migration](../Backend/Migrations/20261105053957_AddRagCorpusVersion.cs) |
| 20261105100403_AddSessionRevocation | [Migration](../Backend/Migrations/20261105100403_AddSessionRevocation.cs) |
| 20261105101435_ProtectVerificationRedemption | [Migration](../Backend/Migrations/20261105101435_ProtectVerificationRedemption.cs) |
| 20261112101744_AddPrivacyAndGuardianConsent | [Migration](../Backend/Migrations/20261112101744_AddPrivacyAndGuardianConsent.cs) |
| 20261112140205_AddPrivateAccountsBlocksAndModeration | [Migration](../Backend/Migrations/20261112140205_AddPrivateAccountsBlocksAndModeration.cs) |

## 34 Source and test index

The following index locates implementation and tests by responsibility. CSS files accompany their components; images, licenses, generated build output, installed dependencies and local runtime data are not application execution modules. The existing feature documents add focused operational details; code paths and limits in this guide take precedence over dated descriptions.

### 34.1 Backend business implementations

- [`Backend/Services/Classes/AccountPrivacyService.cs`](../Backend/Services/Classes/AccountPrivacyService.cs)
- [`Backend/Services/Classes/AdminSeeder.cs`](../Backend/Services/Classes/AdminSeeder.cs)
- [`Backend/Services/Classes/AdminService.cs`](../Backend/Services/Classes/AdminService.cs)
- [`Backend/Services/Classes/AttachmentFiles.cs`](../Backend/Services/Classes/AttachmentFiles.cs)
- [`Backend/Services/Classes/AttachmentService.cs`](../Backend/Services/Classes/AttachmentService.cs)
- [`Backend/Services/Classes/Audience.cs`](../Backend/Services/Classes/Audience.cs)
- [`Backend/Services/Classes/BlobStorageService.cs`](../Backend/Services/Classes/BlobStorageService.cs)
- [`Backend/Services/Classes/BlockService.cs`](../Backend/Services/Classes/BlockService.cs)
- [`Backend/Services/Classes/ChatMessageStore.cs`](../Backend/Services/Classes/ChatMessageStore.cs)
- [`Backend/Services/Classes/ChatService.cs`](../Backend/Services/Classes/ChatService.cs)
- [`Backend/Services/Classes/ComfyUiClient.cs`](../Backend/Services/Classes/ComfyUiClient.cs)
- [`Backend/Services/Classes/CommentService.cs`](../Backend/Services/Classes/CommentService.cs)
- [`Backend/Services/Classes/CurrentUser.cs`](../Backend/Services/Classes/CurrentUser.cs)
- [`Backend/Services/Classes/FollowService.cs`](../Backend/Services/Classes/FollowService.cs)
- [`Backend/Services/Classes/FriendService.cs`](../Backend/Services/Classes/FriendService.cs)
- [`Backend/Services/Classes/GenAiClientService.cs`](../Backend/Services/Classes/GenAiClientService.cs)
- [`Backend/Services/Classes/GuardianConsentService.cs`](../Backend/Services/Classes/GuardianConsentService.cs)
- [`Backend/Services/Classes/IdentityRules.cs`](../Backend/Services/Classes/IdentityRules.cs)
- [`Backend/Services/Classes/ImageGenerationService.cs`](../Backend/Services/Classes/ImageGenerationService.cs)
- [`Backend/Services/Classes/ImageGenerationWorker.cs`](../Backend/Services/Classes/ImageGenerationWorker.cs)
- [`Backend/Services/Classes/ImageGeneratorRegistration.cs`](../Backend/Services/Classes/ImageGeneratorRegistration.cs)
- [`Backend/Services/Classes/LikeService.cs`](../Backend/Services/Classes/LikeService.cs)
- [`Backend/Services/Classes/LoggingVerificationSender.cs`](../Backend/Services/Classes/LoggingVerificationSender.cs)
- [`Backend/Services/Classes/MediaRules.cs`](../Backend/Services/Classes/MediaRules.cs)
- [`Backend/Services/Classes/ModerationService.cs`](../Backend/Services/Classes/ModerationService.cs)
- [`Backend/Services/Classes/NimImageClient.cs`](../Backend/Services/Classes/NimImageClient.cs)
- [`Backend/Services/Classes/NotificationPublisher.cs`](../Backend/Services/Classes/NotificationPublisher.cs)
- [`Backend/Services/Classes/NotificationStore.cs`](../Backend/Services/Classes/NotificationStore.cs)
- [`Backend/Services/Classes/PrivacyMaintenanceService.cs`](../Backend/Services/Classes/PrivacyMaintenanceService.cs)
- [`Backend/Services/Classes/ServiceBusService.cs`](../Backend/Services/Classes/ServiceBusService.cs)
- [`Backend/Services/Classes/SmtpVerificationSender.cs`](../Backend/Services/Classes/SmtpVerificationSender.cs)
- [`Backend/Services/Classes/SocialMedia.cs`](../Backend/Services/Classes/SocialMedia.cs)
- [`Backend/Services/Classes/StoryService.cs`](../Backend/Services/Classes/StoryService.cs)
- [`Backend/Services/Classes/UserService.cs`](../Backend/Services/Classes/UserService.cs)
- [`Backend/Services/Classes/VerificationService.cs`](../Backend/Services/Classes/VerificationService.cs)

### 34.2 Backend service contracts

- [`Backend/Services/Interfaces/IAdminService.cs`](../Backend/Services/Interfaces/IAdminService.cs)
- [`Backend/Services/Interfaces/IAgentWorkflowService.cs`](../Backend/Services/Interfaces/IAgentWorkflowService.cs)
- [`Backend/Services/Interfaces/IAttachmentFiles.cs`](../Backend/Services/Interfaces/IAttachmentFiles.cs)
- [`Backend/Services/Interfaces/IBlobStorageService.cs`](../Backend/Services/Interfaces/IBlobStorageService.cs)
- [`Backend/Services/Interfaces/IChatMessageStore.cs`](../Backend/Services/Interfaces/IChatMessageStore.cs)
- [`Backend/Services/Interfaces/IChatService.cs`](../Backend/Services/Interfaces/IChatService.cs)
- [`Backend/Services/Interfaces/ICommentService.cs`](../Backend/Services/Interfaces/ICommentService.cs)
- [`Backend/Services/Interfaces/IFollowService.cs`](../Backend/Services/Interfaces/IFollowService.cs)
- [`Backend/Services/Interfaces/IFriendService.cs`](../Backend/Services/Interfaces/IFriendService.cs)
- [`Backend/Services/Interfaces/IGenAiClientService.cs`](../Backend/Services/Interfaces/IGenAiClientService.cs)
- [`Backend/Services/Interfaces/IImageGenerationService.cs`](../Backend/Services/Interfaces/IImageGenerationService.cs)
- [`Backend/Services/Interfaces/IImageGenerator.cs`](../Backend/Services/Interfaces/IImageGenerator.cs)
- [`Backend/Services/Interfaces/ILikeService.cs`](../Backend/Services/Interfaces/ILikeService.cs)
- [`Backend/Services/Interfaces/INotificationPublisher.cs`](../Backend/Services/Interfaces/INotificationPublisher.cs)
- [`Backend/Services/Interfaces/INotificationStore.cs`](../Backend/Services/Interfaces/INotificationStore.cs)
- [`Backend/Services/Interfaces/IServiceBusService.cs`](../Backend/Services/Interfaces/IServiceBusService.cs)
- [`Backend/Services/Interfaces/ISocialMediaPost.cs`](../Backend/Services/Interfaces/ISocialMediaPost.cs)
- [`Backend/Services/Interfaces/IStoryService.cs`](../Backend/Services/Interfaces/IStoryService.cs)
- [`Backend/Services/Interfaces/IUserService.cs`](../Backend/Services/Interfaces/IUserService.cs)
- [`Backend/Services/Interfaces/IVerificationService.cs`](../Backend/Services/Interfaces/IVerificationService.cs)

### 34.3 Request and response DTOs

- [`Backend/Dtos/AccountDtos.cs`](../Backend/Dtos/AccountDtos.cs)
- [`Backend/Dtos/AttachmentDto.cs`](../Backend/Dtos/AttachmentDto.cs)
- [`Backend/Dtos/ChatInboxDto.cs`](../Backend/Dtos/ChatInboxDto.cs)
- [`Backend/Dtos/ChatMessageDto.cs`](../Backend/Dtos/ChatMessageDto.cs)
- [`Backend/Dtos/ChatQueueMessage.cs`](../Backend/Dtos/ChatQueueMessage.cs)
- [`Backend/Dtos/CreateCommentDto.cs`](../Backend/Dtos/CreateCommentDto.cs)
- [`Backend/Dtos/FriendDto.cs`](../Backend/Dtos/FriendDto.cs)
- [`Backend/Dtos/GenAiDtos.cs`](../Backend/Dtos/GenAiDtos.cs)
- [`Backend/Dtos/ImageGenerationDtos.cs`](../Backend/Dtos/ImageGenerationDtos.cs)
- [`Backend/Dtos/LikesDto.cs`](../Backend/Dtos/LikesDto.cs)
- [`Backend/Dtos/ModerationDtos.cs`](../Backend/Dtos/ModerationDtos.cs)
- [`Backend/Dtos/NotificationEvent.cs`](../Backend/Dtos/NotificationEvent.cs)
- [`Backend/Dtos/PostCreateDto.cs`](../Backend/Dtos/PostCreateDto.cs)
- [`Backend/Dtos/PostFeedDto.cs`](../Backend/Dtos/PostFeedDto.cs)
- [`Backend/Dtos/PostScheduleDto.cs`](../Backend/Dtos/PostScheduleDto.cs)
- [`Backend/Dtos/PrivacyDtos.cs`](../Backend/Dtos/PrivacyDtos.cs)
- [`Backend/Dtos/QueuedChatMessageDto.cs`](../Backend/Dtos/QueuedChatMessageDto.cs)
- [`Backend/Dtos/RagDtos.cs`](../Backend/Dtos/RagDtos.cs)
- [`Backend/Dtos/RequestDto.cs`](../Backend/Dtos/RequestDto.cs)
- [`Backend/Dtos/ResponseDto.cs.cs`](../Backend/Dtos/ResponseDto.cs.cs)
- [`Backend/Dtos/SendChatMessageDto.cs`](../Backend/Dtos/SendChatMessageDto.cs)
- [`Backend/Dtos/UpdateUserFlag.cs`](../Backend/Dtos/UpdateUserFlag.cs)
- [`Backend/Dtos/UserDto.cs`](../Backend/Dtos/UserDto.cs)
- [`Backend/Dtos/UserImageResponseDto.cs`](../Backend/Dtos/UserImageResponseDto.cs)
- [`Backend/Dtos/UserLoginDto.cs`](../Backend/Dtos/UserLoginDto.cs)
- [`Backend/Dtos/UserRegistrationDto.cs`](../Backend/Dtos/UserRegistrationDto.cs)
- [`Backend/Dtos/UserResponseDto.cs`](../Backend/Dtos/UserResponseDto.cs)
- [`Backend/Dtos/UserScheduleDto.cs`](../Backend/Dtos/UserScheduleDto.cs)
- [`Backend/Dtos/UserUpdateDto.cs`](../Backend/Dtos/UserUpdateDto.cs)

### 34.4 Security components

- [`Backend/Security/AuthCookies.cs`](../Backend/Security/AuthCookies.cs)
- [`Backend/Security/BotDefense.cs`](../Backend/Security/BotDefense.cs)
- [`Backend/Security/BotGate.cs`](../Backend/Security/BotGate.cs)
- [`Backend/Security/CsrfProtectionMiddleware.cs`](../Backend/Security/CsrfProtectionMiddleware.cs)
- [`Backend/Security/EmailConfirmationRequiredException.cs`](../Backend/Security/EmailConfirmationRequiredException.cs)
- [`Backend/Security/PasswordSecurity.cs`](../Backend/Security/PasswordSecurity.cs)
- [`Backend/Security/PrivacyRules.cs`](../Backend/Security/PrivacyRules.cs)
- [`Backend/Security/ProofOfWork.cs`](../Backend/Security/ProofOfWork.cs)
- [`Backend/Security/SearchText.cs`](../Backend/Security/SearchText.cs)
- [`Backend/Security/SecurityHeadersMiddleware.cs`](../Backend/Security/SecurityHeadersMiddleware.cs)

### 34.5 Agent and retrieval components

- [`Backend/Services/Agents/AiUsageQuota.cs`](../Backend/Services/Agents/AiUsageQuota.cs)
- [`Backend/Services/Agents/CaptionGuard.cs`](../Backend/Services/Agents/CaptionGuard.cs)
- [`Backend/Services/Agents/ContentAgentFactory.cs`](../Backend/Services/Agents/ContentAgentFactory.cs)
- [`Backend/Services/Agents/ContentSafetyCheck.cs`](../Backend/Services/Agents/ContentSafetyCheck.cs)
- [`Backend/Services/Agents/GenAiOptions.cs`](../Backend/Services/Agents/GenAiOptions.cs)
- [`Backend/Services/Rag/ChromaVectorStore.cs`](../Backend/Services/Rag/ChromaVectorStore.cs)
- [`Backend/Services/Rag/NimTextEmbeddings.cs`](../Backend/Services/Rag/NimTextEmbeddings.cs)
- [`Backend/Services/Rag/RagAnswerGenerator.cs`](../Backend/Services/Rag/RagAnswerGenerator.cs)
- [`Backend/Services/Rag/RagContracts.cs`](../Backend/Services/Rag/RagContracts.cs)
- [`Backend/Services/Rag/RagCorpus.cs`](../Backend/Services/Rag/RagCorpus.cs)
- [`Backend/Services/Rag/RagIndexCoordinator.cs`](../Backend/Services/Rag/RagIndexCoordinator.cs)
- [`Backend/Services/Rag/RagOptions.cs`](../Backend/Services/Rag/RagOptions.cs)
- [`Backend/Services/Rag/RagService.cs`](../Backend/Services/Rag/RagService.cs)
- [`Backend/Services/Rag/RedisRagCache.cs`](../Backend/Services/Rag/RedisRagCache.cs)

### 34.6 Worker host and triggers

- [`Backend/SocialMediaWeb.ChatFunctions/AccountFunctions.cs`](../Backend/SocialMediaWeb.ChatFunctions/AccountFunctions.cs)
- [`Backend/SocialMediaWeb.ChatFunctions/ChatDeliveryFunctions.cs`](../Backend/SocialMediaWeb.ChatFunctions/ChatDeliveryFunctions.cs)
- [`Backend/SocialMediaWeb.ChatFunctions/ImageGenerationFunctions.cs`](../Backend/SocialMediaWeb.ChatFunctions/ImageGenerationFunctions.cs)
- [`Backend/SocialMediaWeb.ChatFunctions/NotificationFunctions.cs`](../Backend/SocialMediaWeb.ChatFunctions/NotificationFunctions.cs)
- [`Backend/SocialMediaWeb.ChatFunctions/Program.cs`](../Backend/SocialMediaWeb.ChatFunctions/Program.cs)

### 34.7 Frontend feature utilities

- [`Frontend/src/utils/account.js`](../Frontend/src/utils/account.js)
- [`Frontend/src/utils/agents.js`](../Frontend/src/utils/agents.js)
- [`Frontend/src/utils/api.js`](../Frontend/src/utils/api.js)
- [`Frontend/src/utils/botCheck.js`](../Frontend/src/utils/botCheck.js)
- [`Frontend/src/utils/giphy.mjs`](../Frontend/src/utils/giphy.mjs)
- [`Frontend/src/utils/image.js`](../Frontend/src/utils/image.js)
- [`Frontend/src/utils/images.js`](../Frontend/src/utils/images.js)
- [`Frontend/src/utils/keyboard.js`](../Frontend/src/utils/keyboard.js)
- [`Frontend/src/utils/media.js`](../Frontend/src/utils/media.js)
- [`Frontend/src/utils/moderation.js`](../Frontend/src/utils/moderation.js)
- [`Frontend/src/utils/posts.js`](../Frontend/src/utils/posts.js)
- [`Frontend/src/utils/powWorker.js`](../Frontend/src/utils/powWorker.js)
- [`Frontend/src/utils/privacy.js`](../Frontend/src/utils/privacy.js)
- [`Frontend/src/utils/rag.js`](../Frontend/src/utils/rag.js)
- [`Frontend/src/utils/safety.js`](../Frontend/src/utils/safety.js)
- [`Frontend/src/utils/session.js`](../Frontend/src/utils/session.js)
- [`Frontend/src/utils/sharing.js`](../Frontend/src/utils/sharing.js)
- [`Frontend/src/utils/stories.js`](../Frontend/src/utils/stories.js)
- [`Frontend/src/utils/theme.js`](../Frontend/src/utils/theme.js)
- [`Frontend/src/utils/time.js`](../Frontend/src/utils/time.js)

### 34.8 Frontend screens

- [`Frontend/src/pages/auth/AuthFields.jsx`](../Frontend/src/pages/auth/AuthFields.jsx)
- [`Frontend/src/pages/auth/AuthShell.jsx`](../Frontend/src/pages/auth/AuthShell.jsx)
- [`Frontend/src/pages/chat/Chat.jsx`](../Frontend/src/pages/chat/Chat.jsx)
- [`Frontend/src/pages/explore/AskFeed.jsx`](../Frontend/src/pages/explore/AskFeed.jsx)
- [`Frontend/src/pages/explore/Explore.jsx`](../Frontend/src/pages/explore/Explore.jsx)
- [`Frontend/src/pages/explore/ExplorePosts.jsx`](../Frontend/src/pages/explore/ExplorePosts.jsx)
- [`Frontend/src/pages/friends/Requests.jsx`](../Frontend/src/pages/friends/Requests.jsx)
- [`Frontend/src/pages/home/Home.jsx`](../Frontend/src/pages/home/Home.jsx)
- [`Frontend/src/pages/legal/GuardianConsent.jsx`](../Frontend/src/pages/legal/GuardianConsent.jsx)
- [`Frontend/src/pages/legal/GuardianReviews.jsx`](../Frontend/src/pages/legal/GuardianReviews.jsx)
- [`Frontend/src/pages/legal/LegalPage.jsx`](../Frontend/src/pages/legal/LegalPage.jsx)
- [`Frontend/src/pages/login/Login.jsx`](../Frontend/src/pages/login/Login.jsx)
- [`Frontend/src/pages/post/PostPage.jsx`](../Frontend/src/pages/post/PostPage.jsx)
- [`Frontend/src/pages/profile/Profile.jsx`](../Frontend/src/pages/profile/Profile.jsx)
- [`Frontend/src/pages/register/Register.jsx`](../Frontend/src/pages/register/Register.jsx)
- [`Frontend/src/pages/settings/AudienceSection.jsx`](../Frontend/src/pages/settings/AudienceSection.jsx)
- [`Frontend/src/pages/settings/PrivacySection.jsx`](../Frontend/src/pages/settings/PrivacySection.jsx)
- [`Frontend/src/pages/settings/Settings.jsx`](../Frontend/src/pages/settings/Settings.jsx)
- [`Frontend/src/pages/studio/AgentStudio.jsx`](../Frontend/src/pages/studio/AgentStudio.jsx)
- [`Frontend/src/pages/studio/Studio.jsx`](../Frontend/src/pages/studio/Studio.jsx)
- [`Frontend/src/Admin/page/Dashboard.js`](../Frontend/src/Admin/page/Dashboard.js)
- [`Frontend/src/Admin/page/Maps.js`](../Frontend/src/Admin/page/Maps.js)
- [`Frontend/src/Admin/page/Moderation.jsx`](../Frontend/src/Admin/page/Moderation.jsx)
- [`Frontend/src/Admin/page/Scheduler.js`](../Frontend/src/Admin/page/Scheduler.js)
- [`Frontend/src/Admin/page/Settings.js`](../Frontend/src/Admin/page/Settings.js)

### 34.9 Frontend reusable components

- [`Frontend/src/components/attachments/AttachmentMedia.jsx`](../Frontend/src/components/attachments/AttachmentMedia.jsx)
- [`Frontend/src/components/attachments/AttachmentPicker.jsx`](../Frontend/src/components/attachments/AttachmentPicker.jsx)
- [`Frontend/src/components/attachments/GifPicker.jsx`](../Frontend/src/components/attachments/GifPicker.jsx)
- [`Frontend/src/components/attachments/useAttachment.js`](../Frontend/src/components/attachments/useAttachment.js)
- [`Frontend/src/components/chat/ChatInboxProvider.jsx`](../Frontend/src/components/chat/ChatInboxProvider.jsx)
- [`Frontend/src/components/createPost/CreatePostModal.jsx`](../Frontend/src/components/createPost/CreatePostModal.jsx)
- [`Frontend/src/components/emoji/EmojiPicker.jsx`](../Frontend/src/components/emoji/EmojiPicker.jsx)
- [`Frontend/src/components/feed/Feeds.jsx`](../Frontend/src/components/feed/Feeds.jsx)
- [`Frontend/src/components/follow/FollowButton.jsx`](../Frontend/src/components/follow/FollowButton.jsx)
- [`Frontend/src/components/follow/FollowListModal.jsx`](../Frontend/src/components/follow/FollowListModal.jsx)
- [`Frontend/src/components/keyboard/KeyboardControls.jsx`](../Frontend/src/components/keyboard/KeyboardControls.jsx)
- [`Frontend/src/components/loader/Loader.js`](../Frontend/src/components/loader/Loader.js)
- [`Frontend/src/components/logo/AppLogo.jsx`](../Frontend/src/components/logo/AppLogo.jsx)
- [`Frontend/src/components/media/MusicPicker.jsx`](../Frontend/src/components/media/MusicPicker.jsx)
- [`Frontend/src/components/media/MusicPlayer.jsx`](../Frontend/src/components/media/MusicPlayer.jsx)
- [`Frontend/src/components/media/PostSoundtrack.jsx`](../Frontend/src/components/media/PostSoundtrack.jsx)
- [`Frontend/src/components/media/useMediaPlayback.js`](../Frontend/src/components/media/useMediaPlayback.js)
- [`Frontend/src/components/media/VideoPlayer.jsx`](../Frontend/src/components/media/VideoPlayer.jsx)
- [`Frontend/src/components/modal/AnimatedModal.jsx`](../Frontend/src/components/modal/AnimatedModal.jsx)
- [`Frontend/src/components/post/allPosts.jsx`](../Frontend/src/components/post/allPosts.jsx)
- [`Frontend/src/components/post/CommentComposer.jsx`](../Frontend/src/components/post/CommentComposer.jsx)
- [`Frontend/src/components/post/CommentGif.jsx`](../Frontend/src/components/post/CommentGif.jsx)
- [`Frontend/src/components/post/CommentRow.jsx`](../Frontend/src/components/post/CommentRow.jsx)
- [`Frontend/src/components/post/ExternalPostShare.jsx`](../Frontend/src/components/post/ExternalPostShare.jsx)
- [`Frontend/src/components/post/PostActions.jsx`](../Frontend/src/components/post/PostActions.jsx)
- [`Frontend/src/components/post/PostCard.jsx`](../Frontend/src/components/post/PostCard.jsx)
- [`Frontend/src/components/post/PostDetail.jsx`](../Frontend/src/components/post/PostDetail.jsx)
- [`Frontend/src/components/post/PostMedia.jsx`](../Frontend/src/components/post/PostMedia.jsx)
- [`Frontend/src/components/post/PostModal.jsx`](../Frontend/src/components/post/PostModal.jsx)
- [`Frontend/src/components/post/PostOptions.jsx`](../Frontend/src/components/post/PostOptions.jsx)
- [`Frontend/src/components/post/SharePostModal.jsx`](../Frontend/src/components/post/SharePostModal.jsx)
- [`Frontend/src/components/post/usePostLike.js`](../Frontend/src/components/post/usePostLike.js)
- [`Frontend/src/components/privacy/PrivacyControls.jsx`](../Frontend/src/components/privacy/PrivacyControls.jsx)
- [`Frontend/src/components/privacy/PrivacyProvider.jsx`](../Frontend/src/components/privacy/PrivacyProvider.jsx)
- [`Frontend/src/components/rightbar/Rightbar.jsx`](../Frontend/src/components/rightbar/Rightbar.jsx)
- [`Frontend/src/components/safety/SafetyDialogs.jsx`](../Frontend/src/components/safety/SafetyDialogs.jsx)
- [`Frontend/src/components/stories/Stories.jsx`](../Frontend/src/components/stories/Stories.jsx)
- [`Frontend/src/components/stories/StoryComposer.jsx`](../Frontend/src/components/stories/StoryComposer.jsx)
- [`Frontend/src/components/stories/StoryViewer.jsx`](../Frontend/src/components/stories/StoryViewer.jsx)
- [`Frontend/src/components/toast/Toaster.jsx`](../Frontend/src/components/toast/Toaster.jsx)
- [`Frontend/src/components/topbar/Topbar.jsx`](../Frontend/src/components/topbar/Topbar.jsx)
- [`Frontend/src/Admin/component/AdminNavbar.js`](../Frontend/src/Admin/component/AdminNavbar.js)
- [`Frontend/src/Admin/component/Footer.js`](../Frontend/src/Admin/component/Footer.js)
- [`Frontend/src/Admin/component/LocalIcon.jsx`](../Frontend/src/Admin/component/LocalIcon.jsx)
- [`Frontend/src/Admin/component/MapExample.js`](../Frontend/src/Admin/component/MapExample.js)
- [`Frontend/src/Admin/component/Schedule.js`](../Frontend/src/Admin/component/Schedule.js)
- [`Frontend/src/Admin/component/SchedulerEx.js`](../Frontend/src/Admin/component/SchedulerEx.js)
- [`Frontend/src/Admin/component/SideNav.js`](../Frontend/src/Admin/component/SideNav.js)

### 34.10 Backend regression tests

- [`Backend/tests/SocialMediaWeb.Tests/AccountFeatureTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AccountFeatureTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AdminServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AdminServiceTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AgentApiTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AgentApiTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AgentLiveTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AgentLiveTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AgentProviderPayloadTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AgentProviderPayloadTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AgentVerificationTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AgentVerificationTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AgentWorkflowTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AgentWorkflowTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/AttachmentTests.cs`](../Backend/tests/SocialMediaWeb.Tests/AttachmentTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/BotDefenseTests.cs`](../Backend/tests/SocialMediaWeb.Tests/BotDefenseTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/ChatServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/ChatServiceTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/CommentServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/CommentServiceTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/FriendServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/FriendServiceTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/ImageGenerationTests.cs`](../Backend/tests/SocialMediaWeb.Tests/ImageGenerationTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/InboxRecommendationTests.cs`](../Backend/tests/SocialMediaWeb.Tests/InboxRecommendationTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/LikeServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/LikeServiceTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/MediaTests.cs`](../Backend/tests/SocialMediaWeb.Tests/MediaTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/NimImageClientTests.cs`](../Backend/tests/SocialMediaWeb.Tests/NimImageClientTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/NotificationStoreTests.cs`](../Backend/tests/SocialMediaWeb.Tests/NotificationStoreTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/PostFeedTests.cs`](../Backend/tests/SocialMediaWeb.Tests/PostFeedTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/PrivacyTests.cs`](../Backend/tests/SocialMediaWeb.Tests/PrivacyTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/ProxyHeadersTests.cs`](../Backend/tests/SocialMediaWeb.Tests/ProxyHeadersTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/RagIntegrationTests.cs`](../Backend/tests/SocialMediaWeb.Tests/RagIntegrationTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/RagLiveTests.cs`](../Backend/tests/SocialMediaWeb.Tests/RagLiveTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/RagSqlIntegrationTests.cs`](../Backend/tests/SocialMediaWeb.Tests/RagSqlIntegrationTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/RagTests.cs`](../Backend/tests/SocialMediaWeb.Tests/RagTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/ResponseLeakTests.cs`](../Backend/tests/SocialMediaWeb.Tests/ResponseLeakTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/SafetyAndPrivacyTests.cs`](../Backend/tests/SocialMediaWeb.Tests/SafetyAndPrivacyTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/SecurityAuditTests.cs`](../Backend/tests/SocialMediaWeb.Tests/SecurityAuditTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/SecurityHardeningTests.cs`](../Backend/tests/SocialMediaWeb.Tests/SecurityHardeningTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/SecurityTests.cs`](../Backend/tests/SocialMediaWeb.Tests/SecurityTests.cs)
- [`Backend/tests/SocialMediaWeb.Tests/TestDbContextFactory.cs`](../Backend/tests/SocialMediaWeb.Tests/TestDbContextFactory.cs)
- [`Backend/tests/SocialMediaWeb.Tests/UserServiceTests.cs`](../Backend/tests/SocialMediaWeb.Tests/UserServiceTests.cs)

### 34.11 Frontend regression tests

- [`Frontend/src/Admin/AdminGate.test.jsx`](../Frontend/src/Admin/AdminGate.test.jsx)
- [`Frontend/src/Admin/page/Moderation.test.jsx`](../Frontend/src/Admin/page/Moderation.test.jsx)
- [`Frontend/src/components/attachments/attachments.test.jsx`](../Frontend/src/components/attachments/attachments.test.jsx)
- [`Frontend/src/components/attachments/GifPicker.test.jsx`](../Frontend/src/components/attachments/GifPicker.test.jsx)
- [`Frontend/src/components/chat/ChatInboxProvider.test.jsx`](../Frontend/src/components/chat/ChatInboxProvider.test.jsx)
- [`Frontend/src/components/createPost/CreatePostModal.test.jsx`](../Frontend/src/components/createPost/CreatePostModal.test.jsx)
- [`Frontend/src/components/emoji/EmojiPicker.test.jsx`](../Frontend/src/components/emoji/EmojiPicker.test.jsx)
- [`Frontend/src/components/feed/Feeds.test.jsx`](../Frontend/src/components/feed/Feeds.test.jsx)
- [`Frontend/src/components/keyboard/KeyboardControls.test.jsx`](../Frontend/src/components/keyboard/KeyboardControls.test.jsx)
- [`Frontend/src/components/modal/AnimatedModal.test.jsx`](../Frontend/src/components/modal/AnimatedModal.test.jsx)
- [`Frontend/src/components/post/CommentGifs.test.jsx`](../Frontend/src/components/post/CommentGifs.test.jsx)
- [`Frontend/src/components/post/SharePostModal.test.jsx`](../Frontend/src/components/post/SharePostModal.test.jsx)
- [`Frontend/src/components/privacy/PrivacyControls.test.jsx`](../Frontend/src/components/privacy/PrivacyControls.test.jsx)
- [`Frontend/src/components/safety/Safety.test.jsx`](../Frontend/src/components/safety/Safety.test.jsx)
- [`Frontend/src/pages/chat/Chat.test.jsx`](../Frontend/src/pages/chat/Chat.test.jsx)
- [`Frontend/src/pages/explore/AskFeed.test.jsx`](../Frontend/src/pages/explore/AskFeed.test.jsx)
- [`Frontend/src/pages/explore/ExplorePosts.test.jsx`](../Frontend/src/pages/explore/ExplorePosts.test.jsx)
- [`Frontend/src/pages/login/Login.test.jsx`](../Frontend/src/pages/login/Login.test.jsx)
- [`Frontend/src/pages/register/Register.test.jsx`](../Frontend/src/pages/register/Register.test.jsx)
- [`Frontend/src/pages/studio/AgentStudio.test.jsx`](../Frontend/src/pages/studio/AgentStudio.test.jsx)
- [`Frontend/src/utils/keyboard.test.jsx`](../Frontend/src/utils/keyboard.test.jsx)
- [`Frontend/src/utils/sharing.test.jsx`](../Frontend/src/utils/sharing.test.jsx)

### 34.12 Feature and operational documents

- [`docs/AGENT_WORKFLOWS.md`](./AGENT_WORKFLOWS.md)
- [`docs/AZURE_AND_DOCKER_ARCHITECTURE.md`](./AZURE_AND_DOCKER_ARCHITECTURE.md)
- [`docs/AZURE_CICD.md`](./AZURE_CICD.md)
- [`docs/BRAND_AND_IP_REVIEW.md`](./BRAND_AND_IP_REVIEW.md)
- [`docs/COMPLIANCE_CHECKLIST.md`](./COMPLIANCE_CHECKLIST.md)
- [`docs/DURABLE_CHAT_ARCHITECTURE.md`](./DURABLE_CHAT_ARCHITECTURE.md)
- [`docs/EMAIL_CONFIRMATION.md`](./EMAIL_CONFIRMATION.md)
- [`docs/GIF_COMMENTS.md`](./GIF_COMMENTS.md)
- [`docs/INBOX_AND_RECOMMENDATIONS.md`](./INBOX_AND_RECOMMENDATIONS.md)
- [`docs/KEYBOARD_AND_SHARING.md`](./KEYBOARD_AND_SHARING.md)
- [`docs/MEDIA_ATTACHMENTS.md`](./MEDIA_ATTACHMENTS.md)
- [`docs/NGINX.md`](./NGINX.md)
- [`docs/PRIVACY_API.md`](./PRIVACY_API.md)
- [`docs/RAG_AND_CACHING.md`](./RAG_AND_CACHING.md)
- [`docs/SAFETY_AND_MODERATION.md`](./SAFETY_AND_MODERATION.md)
- [`docs/SECURITY.md`](./SECURITY.md)
- [`docs/SECURITY_AUDIT.md`](./SECURITY_AUDIT.md)
- [`docs/SYSTEM_DESIGN_REVIEW.md`](./SYSTEM_DESIGN_REVIEW.md)
- [`docs/THIRD_PARTY_AND_ASSETS.md`](./THIRD_PARTY_AND_ASSETS.md)
- [`docs/UI_DESIGN.md`](./UI_DESIGN.md)

