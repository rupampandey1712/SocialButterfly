# Inbox and recommendations contract

`GET /api/Chat/inbox` requires the session cookie. It returns
`{ unreadCount, conversations: [{ userId, name, imagePath, unreadCount, lastMessage }] }`.
Each conversation belongs to the authenticated user, excludes inactive contacts,
and contains the latest persisted message and the count of received unread messages.
Conversations are ordered newest first. Reading a conversation uses the existing
`PUT /api/Chat/with/{userId}/read`; opening the inbox alone does not mark messages read.
The client polls every three seconds and on focus, displays message badges and
previews, and announces newly received messages in an in-app toast.

Messages are persisted before the send request completes. Service Bus publication
is best effort and bounded; worker failure must not prevent reading saved messages.

People suggestions exclude self, inactive users, administrators, and already
followed accounts before the limit. Ranking uses shared connections, follow-back,
and popularity, with deterministic tie breaks. Results include `mutualCount` and
`recommendationReason`. The client refreshes after follow changes.

`GET /api/Post/recommended?skip=0&take=10` returns the existing feed DTO plus
`recommendationReason`, ranked by followed creators, past likes/comments on a
creator's posts, network engagement, and recent popularity. It excludes your own
posts and inactive authors. The normal chronological feed is still available.
Both modes use a stable ID tie break and bounded page sizes. Recommendations are
rule-based and update from persisted activity; they do not invoke an external model.

## Local validation and operation

Use separate browser profiles (or normal and Incognito) for Ava and Leo. Session
cookies are shared between ordinary tabs, even though cached profile details are
per-tab. The API always derives the actual user from the authenticated cookie.
Refresh the app after updating Docker; both the Docker UI on port 8080 and the
Vite UI on port 5173 use the same API.

On 2026-11-04 the Service Bus emulator was recovered from SQL error 5170.
The four unattached `SbGatewayDatabase` / `SbMessageContainerDatabase00001`
MDF/LDF files were moved into `/var/opt/mssql/data/orphan-backup-20261104/`
inside `socialmediaweb-servicebus-sql-1` before restarting the emulator. The
application SQL database and its volume were unchanged. The emulator recreated
its temporary databases; this does not establish recovery of old queued events.
The Functions container also needs `WEBSITE_HOSTNAME=chat-functions:80` so Durable
Task can bind its local webhook URI; this is set in Docker Compose.
New chat delivery was verified through separate Ava and Leo cookie sessions,
including a 202 response, the received conversation, incremented unread count,
and an idempotent replay. Recommendation endpoints were also checked against SQL
Server. UI behavior is covered by component tests, not an automated browser run.
