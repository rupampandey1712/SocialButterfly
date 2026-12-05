# SocialButterfly interface

The interface puts photos and people first, with colour as an accent.

## Palette (peacock)

| Token | Light | Dark | Use |
|---|---|---|---|
| `--brand-primary` | `#00796b` | `#00796b` | Primary buttons and switches (white text, 5.3:1). |
| `--brand-strong` | `#00695c` | `#5ee0cc` | Accent text on tints. |
| `--sb-blue` (link) | `#00796b` | `#4fd8c4` | Links and link buttons. |
| `--brand-tint` | `#e3f5f2` | `#0d2a27` | Highlight backgrounds, info notices. |
| `--brand-gradient` | `#0b4f6c → #00796b → #00a693 → #e3b04b` | same | Story rings, logo tile, decorative accents. Never put white text on the gold end. |
| `--danger` / `--danger-text` | `#c62828` / `#b3261e` | `#c62828` / `#ff8a80` | Destructive actions and errors. |

Tokens live in `Frontend/src/theme.css` (loaded last) and `Frontend/src/index.css`. The admin console uses a dark peacock variant with its own overrides in `Frontend/src/Admin/moderation.css`. Contrast was checked against WCAG AA for every text/background pair; see the [compliance checklist](COMPLIANCE_CHECKLIST.md), item 14.

## Layout

- Light and dark themes, visible focus, safe-area padding and reduced-motion support.
- A fixed navigation rail, a stories tray, media posts and a suggestions column.
- A For you / Latest feed toggle with a New post action.
- Explore: a paginated gallery from the recommendations API, with post details, real like counts, retry and empty states, and a People view.
- Profiles show real account information in a three-column grid. A private account shows a lock badge, and non-friends see a "This account is private" panel instead of posts.
- Messages: an inbox with **Messages** and **Requests** tabs, search, previews, unread badges, grouped bubbles with timestamps, date separators and a mobile list/thread layout. Message requests show who is asking and how many messages are waiting, with Accept, Decline, Block and Report.
- Post, comment, profile and conversation menus include Report and Block (see [Safety and moderation](SAFETY_AND_MODERATION.md)).
- Settings, requests, AI Studio, authentication and dialogs share the palette.

No generated photos, fabricated activity or placeholder metrics are shown.
