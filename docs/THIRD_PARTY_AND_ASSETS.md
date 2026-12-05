# Provider and visual asset inventory

Reviewed 12 November 2026; updated 13 November 2026 (peacock brand assets, favicon regenerated). Deployment contracts and retention are operator responsibilities; this inventory is not a provider compliance certification.

| Component | Where data goes / purpose | Control |
|---|---|---|
| SQL Server / EF Core | Account, content, relationships, verification, consent and cleanup queue. Local Docker SQL Server in development. | Role checks, private fields, bcrypt, no raw password export; self-service SQL erasure. |
| Azure Blob / Azurite | Uploaded media, attachments, generated images. Local Azurite in development. | Authenticated private attachments; public media URLs for published uploads; durable media erasure queue. |
| Azure Service Bus / Functions | Message, notification, verification and image-job delivery. | Internal connection strings; active-user checks and expiring codes. Review queue/dead-letter retention. |
| SMTP / smtp4dev | Account/guardian verification and transactional recovery messages. | Test mail only locally; no marketing sender or newsletter collection. Production TLS/provider retention needs configuration. |
| NVIDIA NIM / Microsoft agent SDK | Adult AI prompts and selected public feed text, embedding/generation. | User-initiated AI actions, visible disclosures; no DMs in RAG; known minors blocked and excluded from corpus. Provider keys remain server-side. |
| Redis / Chroma | AI cache and vector index, local containers by default. | Revision-bound retrieval, limited Redis TTL, current SQL revalidation. Older indexes/provider records require retention/erasure operations. |
| GIPHY | Search, previews, embedded GIFs; IP/browser/search data. | No request until external-media opt-in; withdrawal unmounts content; minor accounts blocked; local GIF upload remains available. |
| Google Maps | Optional admin map, IP/browser/map interactions. | Key unconfigured by default, consent-gated loader. The previous hard-coded key has been removed; its owner should rotate/restrict that exposed key. Configure a restricted `VITE_GOOGLE_MAPS_API_KEY` in the frontend build if needed. |
| WhatsApp, mail, native sharing | The post URL and optional text selected by the member. | Only opens on explicit sharing action; no automatic sending or contact harvesting. |
| Google Fonts | Previously loaded Roboto remotely on every visit. | Removed. Text uses installed system fonts. |
| Iconify | Previously fetched admin icon data from an external service. | Replaced with bundled MUI icons; runtime imports removed. |
| React, MUI, Bootstrap, axios, date/calendar/chart libraries | Bundled UI/client code. | No analytics destination found in the active frontend. Review package updates and any future telemetry configuration. |

## Shipped visual assets

* `Frontend/public/brand/avatar.svg` and `connections.svg`: new code-authored geometric SVGs; no stock photo or downloaded image source.
* System text fonts: installed on the user's device; no redistributed Roboto font and no Google font request.
* Font Awesome Free bundled icon fonts/CSS: licence and attribution at `/licenses/fontawesome-free.txt` (SIL OFL for font files, MIT for code, CC BY 4.0 for icon SVG/JS where used).
* MUI React icon wrappers: MIT notice at `/licenses/mui-icons.txt`; Google Material icon designs under Apache 2.0, see `/licenses/google-material-icons.txt` and the [official Google guide](https://developers.google.com/fonts/docs/material_icons).
* Existing app logo/favicon: prior repository assets. Confirm operator ownership/trademark suitability before public release; resemblance to a popular platform does not grant rights to its marks.
* Unverified original public stock assets are preserved locally in `storage/license-review/frontend-public-assets`, outside the served/public build. They were not silently asserted to be licensed. Previously imported admin portrait replaced with the SVG avatar. Unused legacy template image files remain source-only and need ownership review if reintroduced.
* Legacy local test uploads in `Backend/wwwroot/Images` and `Backend/wwwroot/posts` (including an anime key visual, web images and a downloaded video) are excluded from Docker images (`.dockerignore`) and no longer tracked by git (`.gitignore`; removal staged 13 Nov). Earlier commits still contain them. See [brand and IP review](BRAND_AND_IP_REVIEW.md).
* User uploads and AI outputs: no automatic ownership guarantee. Terms require permission to upload; operator needs a takedown/moderation process. Do not infer a licence merely because an image is publicly available.

Package licence files accompany their respective npm/NuGet packages; the two public notices above cover the UI icon/font assets specifically, not every transitive dependency.
