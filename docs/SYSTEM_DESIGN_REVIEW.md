# System design review

Reviewed 12 November 2026 against the code, for an Azure Container Apps launch ([deployment guide](AZURE_CICD.md)). Each item has a priority:

* **P0:** fix before opening to the public.
* **P1:** fix before growth or before running more than one API replica.
* **P2:** improvement.

## Already in place

| Area | What exists | Where |
|---|---|---|
| Async processing | Chat, notifications, friend requests, verification email and AI images go through Service Bus queues to Durable Functions, keeping slow work off the request path. | `Services/Classes/ServiceBusService.cs`, `SocialMediaWeb.ChatFunctions/` |
| Idempotency | Unique `MessageId` on chat messages and unique `(EventId, RecipientId)` on notifications, so redelivered queue messages don't create duplicates. | `Migrations/ApplicationDbContextModelSnapshot.cs` |
| Object storage | All uploads go to Blob Storage; nothing is written to container disk. Media is streamed with HTTP range support. | `BlobStorageService`, `PublicMediaController` |
| Pagination | Feed, recommendations and Explore use `skip`/`take`, with `take` clamped to 50. | `SocialMedia.GetFeedAsync` |
| Indexes | 28 indexes covering chat (`SenderId, ReceiverId, SentAt`), notifications (`RecipientId, IsRead, CreatedAt`), follows, likes, stories and more. | model snapshot |
| Security | Partitioned rate limiting, bot defence and proof-of-work on auth, CSRF double-submit, security headers, HttpOnly cookies, session revocation via `SessionVersion`, bcrypt. | `Security/`, `Program.cs` |
| Resilience | Standard retry/circuit-breaker for outbound HTTP; RAG/Redis/Chroma failures degrade to "unavailable" instead of failing requests. Media deletion uses a durable outbox. | `ServiceDefaults/Extensions.cs`, `Services/Rag/` |
| Schema management | EF Core migrations, applied on startup when `Database:ApplyMigrations=true`. | `Program.cs` |
| Observability (basic) | Structured logs to stdout, which go to Log Analytics; OpenTelemetry traces/metrics if `OTEL_EXPORTER_OTLP_ENDPOINT` is set. | `ServiceDefaults` |
| CI/CD and IaC | Tests gate every deploy; Bicep describes all Azure resources; images are pinned to commit SHA. | `.github/workflows/`, `infra/azure/` |

## Gaps

### Done (13 November 2026): moderation, blocking, private accounts and message requests
Reports (post, comment, message, account), an admin reports queue, content removal and restore, account suspension (checked at sign-in and in `OnTokenValidated`), an audit log, member blocking, private accounts and message requests are implemented and tested. See [Safety and moderation](SAFETY_AND_MODERATION.md). Remaining items there: per-viewer access checks on media URLs, story reports, and a formal appeals workflow.

### Resolved: running more than one API replica
Shared state now lives in Redis (Azure Managed Redis in `main.bicep`, the `redis` container locally), so `apiMaxReplicas` can be raised:
* **Proof-of-work replay protection** and **bot defence** use `IAbuseStore` (`Security/AbuseStore.cs`): Redis counters, sets and atomic single-use claims, with IPs and identifiers stored only as SHA-256 hashes. While Redis is unreachable they fall back to per-replica memory, so sign-in keeps working.
* **SignalR chat** uses the Redis backplane (`SignalR:RedisBackplane`), so a push from any replica reaches every connection.
* **`PrivacyMaintenanceService`** takes a short Redis lease, so one replica runs each pass.
* **Migrations on startup** are safe with concurrent replicas: EF Core 9+ takes a database-wide migration lock on SQL Server.
* **Still per replica: rate limits.** N replicas allow up to N times the configured per-user and per-IP rate. Acceptable for these limits; move them to Redis if exact global limits matter.

### P1: real-time features poll the database
Open chat polls every 3 s (`Chat.jsx`), the inbox every 3 s (`ChatInboxProvider.jsx`) and notification counts every 15 s (`Topbar.jsx`). With 1,000 users in chat that's over 300 requests/second, each hitting SQL. Use SignalR with **Azure SignalR Service** and push from the Functions activities that already persist messages and notifications.

### P1: every media byte flows through the API container
`/api/PublicMedia` streams blobs through Kestrel. That's simple and works with private storage, but images and video then consume API CPU, memory and egress, and `Cache-Control: private` prevents CDN caching. Options:
* Redirect to short-lived SAS URLs for public containers.
* Put Azure Front Door in front and make public-media responses `public`, since the content is public anyway.

### P1: observability is logs only
There's no Application Insights, no request/dependency tracing in Azure, and no alerts. Add `Azure.Monitor.OpenTelemetry.AspNetCore` (one line in `ServiceDefaults`), set `APPLICATIONINSIGHTS_CONNECTION_STRING`, and alert on 5xx rate, dead-lettered Service Bus messages and SQL DTU. `/health` and `/alive` are only mapped in Development. Expose a non-sensitive liveness endpoint in Production for probes.

### P1: Azure SQL transient faults aren't retried
`UseSqlServer` has no `EnableRetryOnFailure`. Azure SQL has brief failovers during maintenance, and these surface as 500s. Enabling retries requires wrapping the explicit transactions (`AccountPrivacyService.DeleteAsync`, verification redemption) in `Database.CreateExecutionStrategy().ExecuteAsync(...)`, otherwise EF throws.

### P2: missing indexes and unbounded queries
* ~~No index on `Users.Email`~~ Added as a filtered index (`Email IS NOT NULL`) in the moderation migration.
* No index on `Posts.CreatedAt`, which feed ordering uses. Check the actual query plans in Azure SQL Query Performance Insight first.
* `GetUserPostsAsync` (profile grid) loads all of a user's posts. Add paging.
* ~~`SocialMedia.AllPost()` and `GetUserpost()`~~ Removed, along with `GET /api/Post`, which returned every comment in the database.

### P2: secrets and identity
Service Bus, Storage and SQL use keys/passwords (stored as encrypted Container Apps secrets). Next step: managed identity for all three, plus Key Vault for the remaining app secrets.

### P2: backup and disaster recovery
Azure SQL has automatic point-in-time restore (7 days by default). Storage is LRS in one region with no soft delete configured. Decide the RPO/RTO you need. At minimum, enable blob soft delete and longer SQL backup retention.

### P2: search
User search uses `LIKE`/`Contains`. That's fine for thousands of users, but needs SQL full-text search or Azure AI Search later.

## Suggested order

1. ~~Moderation: report, block, admin takedown and suspension (P0).~~ Done.
2. Application Insights, alerts and a production liveness endpoint.
3. SQL retry with execution strategies; `Users.Email` index.
4. SignalR for notifications (chat is done).
5. ~~Redis-backed anti-abuse state, then raise replicas.~~ Done; rate limits are still per replica.
6. Front Door/CDN for media.
