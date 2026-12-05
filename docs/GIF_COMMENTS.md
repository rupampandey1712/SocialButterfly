# Searchable GIF comments

Feed cards and post details share a comment composer. The GIF button opens trending
GIPHY results, a debounced search, keyboard navigation and pagination. Selecting a
GIF shows a removable preview. Post accepts a GIF alone or a GIF with a caption.
Successful feed comments appear immediately; post details load saved GIF comments.
Failed submissions retain the caption and selected GIF for retry. Device uploads
remain available through **Upload your own GIF**.

## Configuration

Create a Web API key in the [GIPHY developer dashboard](https://developers.giphy.com/dashboard/).
Add `GIPHY_API_KEY=your-key` to the ignored root `.env`, then run:

```powershell
docker compose up -d --no-deps app
```

Compose maps this to `Giphy__ApiKey`. For `dotnet run`, set `Giphy__ApiKey` in the
process environment or use the `Giphy:ApiKey` user secret. This key is intended for
browser use: GIPHY requires direct client requests, and it is supplied to signed-in
clients by `GET /api/Gifs/config` with private/no-store caching. Restrict and manage
the key in GIPHY's developer dashboard. No key is committed to the repository.

Without a key, the picker explains that search is unavailable and offers uploads.
It does not display fabricated library results.

## Contract

- `GET /api/Gifs/config` requires authentication. It returns `{enabled, apiKey}`.
- `POST /api/Comment` accepts optional `gifId` alongside the existing `postId`,
  `text`, and optional `attachmentId`. The authenticated account determines the author.
- `gifId` contains 1–64 ASCII letters/digits. A comment may contain one library GIF
  or one uploaded attachment. Empty comments and captions longer than 500 characters
  are rejected. `GET /api/Comment/{postId}` and the creation response return `gifId`.
- Migration `20261104133230_AddCommentGiphy` adds nullable `Comments.GifId`.

Only the selected GIF ID is persisted. Search results and preview URLs stay in the
open picker's memory; API responses and GIF files are not cached or copied into
blob storage. Saved comments use GIPHY's embed for the ID. Search/trending requests
go directly to GIPHY, preserve user search terms and provider media URLs, retain
provider order, use the `g` content rating, and display GIPHY attribution.

Provider contract: [GIPHY API documentation](https://developers.giphy.com/docs/api/).

## Verification

Backend tests cover GIF-only creation/readback, invalid IDs, and rejecting a GIF
combined with an upload. Frontend tests cover feed/detail rendering, selection,
search, pagination, stale responses, rate-limit retry, failed comment retry,
removal, and device upload fallback.

The actual JavaScript client can run against a local Postman simulation:

```powershell
postman simulation run postman/simulations/giphy.sim.yaml --port 4510 --no-history --output ndjson
# In another terminal:
node Frontend/scripts/verify-giphy.mjs
```

The script checks real HTTP request encoding, trending/search, pagination, intact
media query strings, empty results, 429/503 and malformed JSON. It uses synthetic
IDs and `simulation-only`, not a live provider key. The simulation's request log
confirms the dependency path was exercised. Live search and rendered provider
content still require verification with the application's own GIPHY key.

Orbit discovery was unavailable from this environment; the integration used the
official GIPHY documentation. Postman CLI 1.75.0 supports the local simulation but
has no `status` command; `whoami` reports no signed-in account, so cloud resource
search and workspace publication were skipped.

Verified on 2026-11-05: 38 frontend tests passed; 186 backend tests passed with
4 live-provider tests skipped; the production Docker build passed. The migration
was applied to the running local database. Live checks returned 401 for anonymous
GIF configuration, 200 after sign-in with private/no-store caching, and 200 for
reading comments. Configuration correctly reported search disabled while the key
was empty. Browser visual verification was unavailable because the browser access
host was not connected.

After the user supplied a key on 2026-11-05, its local variable name was corrected
from `GIFY_API_KEY` to `GIPHY_API_KEY` and the app container was recreated. Signed-in
configuration now reports search enabled. `node Frontend/scripts/verify-giphy-live.mjs`
passed against GIPHY using the actual client: 24 trending results, 24 results for
"happy", both HTTP 200 with CORS permitting the app, and a GIF preview returning
HTTP 206 with `image/gif`. The script never prints the key. Live browser selection
and posting were not visually verified.
