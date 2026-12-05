# Private accounts, blocking, message requests and moderation

Added 13 November 2026 (policy version `2026-11-13`). Every rule is enforced by the API; the UI only reflects it.

## Who can see what

One query helper, `Backend/Services/Classes/Audience.cs`, decides visibility for every place that returns members' content: feed, recommendations, Explore, profile grids, post detail, comments, likes, stories, followers/following/friends lists, search, People, suggestions, notifications, comment attachments and the AI ("Ask feed") corpus.

| Viewer | Public account | Private account | Blocked (either direction) | Suspended author / removed content |
|---|---|---|---|---|
| The author | everything | everything | n/a | removed posts are hidden from the author too |
| Accepted friend | everything | everything | nothing | nothing |
| Anyone else signed in | everything | profile header only (name, username, photo, bio, counts) | nothing (profile looks like it doesn't exist) | nothing |
| Administrator | everything | everything | everything | everything (marked as removed) |

* "Friends" means an accepted friend request. Following a private account does **not** give access.
* Comments on a private account's posts are visible only to those who can see the post. Commenting and liking require being able to see the post.
* New-post notifications from a private account go to friends only. Nobody is notified by someone in a block with them, or by a suspended account.
* The AI corpus is shared by everyone, so it contains only public, non-removed content from active accounts. Changing an account's privacy or suspension bumps the corpus revision.

## Blocking

`POST /api/Blocks/{userId}` / `DELETE /api/Blocks/{userId}` / `GET /api/Blocks`. Blocking removes follows, friendships (including pending requests) and message requests in both directions, hides both members from each other, and prevents follows, friend requests and messages. The blocked person isn't told. Unblock from **Settings → Account privacy**. Blocked accounts can still be reported.

## Message requests

Friends can always message each other. Anyone else starts a **message request**:

| State (as seen by one person) | Meaning |
|---|---|
| `Open` | Friends, an accepted request in either direction, or a two-way conversation that existed before this feature. |
| `RequestSent` | You messaged a non-friend; they haven't answered. You can keep sending. |
| `RequestReceived` | A non-friend messaged you. The inbox's **Requests** tab shows who and when, never the content. `GET /api/Chat/with/{id}` returns 403 and nothing is marked read. |
| `Declined` | They declined; further messages are refused. |
| `DeclinedByMe` | You declined; hidden from your inbox. Messaging them accepts their request. |
| `Blocked` | Either of you blocked the other. |

Replying to a request accepts it. Endpoints: `GET /api/Chat/with/{id}/status`, `POST /api/Chat/requests/{senderId}/accept|decline`. The inbox response adds `requests`, `requestCount` and a per-conversation `state`; `unreadCount` counts open conversations only.

## Reports

Members report a **post, comment, message or account** with one of: Spam, Harassment, Hate, Nudity, Violence, SelfHarm, Copyright, Impersonation, Scam, Other, plus optional details (`POST /api/Reports`).

* You can only report what you can see; messages only if you received them; never your own content.
* A repeat report of the same item while one is open returns the existing report.
* The report stores a **snapshot** of the text (and media path) at report time, so evidence survives edits or removal.
* Choosing Self-harm shows India emergency (112) and Tele-MANAS (14416) numbers.

## Administrator tools (`/reports`, `/users`, `/users/{id}`)

All under `api/Moderation`, `[Authorize(Roles = "Admin")]`, with the role re-checked against the database on every request.

* **Reports queue:** filter by status; each card shows the content snapshot, reporter, reported account and how many open reports exist for the same item. Actions: **Remove** the post/comment (hidden, reversible) or delete the message, **Suspend account**, **Remove & suspend**, **Dismiss**. Destructive actions need a second click. Removing content closes every other open report about it.
* **Accounts:** search by name, username or email; filter reported, suspended or private.
* **Account review:** every profile field (email, phone, birthday, terms acceptance), counts, *all* posts including private and removed ones with Remove/Restore, reports about the account, and its moderation history. Private messages aren't shown unless a recipient reported one.
* **Suspension:** signs the member out everywhere (`SessionVersion` bump), blocks sign-in, hides their content, prevents messages to them. Administrators can't suspend themselves or other administrators. Lifting a suspension restores everything.
* **Audit log:** every action is a `ModerationAction` row (who, what, target, linked report, note), shown on the dashboard and the account page.

The old "disable user" toggle (`PUT /api/Admin`), which flipped the erasure flag `IsDeleted` and could revive an erased account, has been removed. Suspension replaces it.

## Data and deletion

New tables: `Blocks`, `MessageRequests`, `Reports`, `ModerationActions`; new columns `Users.IsPrivate`, `Users.SuspendedAt`, `Users.SuspensionReason`, `Posts.HiddenAt`, `Comments.HiddenAt`, and an index on `Users.Email`. Migration `20261112140205_AddPrivateAccountsBlocksAndModeration` (the only lossy step narrows `Users.Email` to 450 characters for the index; registration already limits it to 254).

Account export now includes the private-account setting, blocks, message requests sent and reports filed. Account deletion removes blocks, message requests and reports by or about the account; the audit log keeps only IDs.

## Known limits

* **Media URLs:** images and videos are streamed by `/api/PublicMedia/{container}/{name}` to any signed-in member who has the URL. Hiding a private account's posts hides those URLs, but a URL already copied keeps working. File names are unguessable, but they aren't access-checked per viewer.
* Notifications delivered before an account went private, or before a block, stay in the database; the notifications list hides blocked or suspended actors and removed posts.
* Stories and AI Studio images can't be reported directly (report the account).
* Appeals are manual, via the support or grievance contact.
* Suspension and anti-abuse state are in SQL, so they work with several API replicas. Rate limits and proof-of-work replay protection are still per replica (see [system design review](SYSTEM_DESIGN_REVIEW.md)).

## Tests

* Backend: `SafetyAndPrivacyTests` (14 tests) covers visibility, notifications, the AI corpus, blocking, message requests, reports, moderation, suspension, admin account view and deletion. Set `SAFETY_SQL_CONNECTION` to a SQL Server login and the same tests run against fresh, migrated `SafetyTest_*` databases. They passed on SQL Server 2022 on 13 November 2026; drop `SafetyTest_*` databases afterwards.
* Frontend: `components/safety/Safety.test.jsx` (requests never load content before acceptance, the non-friend notice, reporting, blocking, the Settings switch and unblock) and `Admin/page/Moderation.test.jsx` (two-click removal).
