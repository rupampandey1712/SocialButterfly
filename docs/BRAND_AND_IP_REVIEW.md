# Brand, copyright and trademark review

Reviewed 12 November 2026. This is an engineering inventory of risk, **not legal advice**. Have an Indian IP lawyer review the brand before a public launch, especially if you plan mobile app-store releases or marketing.

## What the law generally protects

* **Copyright** covers specific creative *expression*: code, images, icons, illustrations, text, video and music. It does not cover ideas or features. A feed, stories, likes, DMs, an Explore grid or a follow button aren't owned by Instagram; many platforms have them.
* **Trademark and passing off** cover things that identify a company: its name, logo, distinctive colours and overall look ("trade dress"). In India, passing off can apply when an app's overall appearance could make people think it's connected to another brand. **This is where the real risk is for this project.**

## Findings

### Low risk: your code and core identity
* No Instagram code, logos, glyphs, icon fonts, screenshots or "Instagram Sans" font were found in the frontend.
* The name **SocialButterfly** and the **butterfly mark** (`AppLogo.jsx`) are your own and clearly different from Instagram's.
* Third-party UI assets are licensed and attributed (Font Awesome, MUI/Material icons), as listed in [THIRD_PARTY_AND_ASSETS.md](THIRD_PARTY_AND_ASSETS.md).

### High risk: Instagram's brand colours on your icon
Instagram's logo gradient is the sequence `#feda75 → #fa7e1e → #d62976 → #962fbf → #4f5bd5`. This project uses **those exact colours**:

| Where | What |
|---|---|
| `Frontend/public/favicon.svg` (and the `.png`/`.ico`) | Exact gradient on a rounded square, the most recognisable part of Instagram's app icon. |
| `Frontend/index.html` | `theme-color` `#d62976` (Instagram magenta). |
| `Frontend/src/index.css` | `--ig-gradient` is the exact gradient; `--social-accent` is `#d62976`. |
| `components/createPost/createPost.css`, `musicPicker.css`, `MusicPlayer.jsx`, `storyComposer.css`, `topbar/topbar.css` | Same colours in story/progress rings and accents. |
| `Frontend/src/instagram.css` | `--ig-gradient` is a close variant; `.appLogoName` uses a script wordmark, as Instagram does. |

On its own, a colour is weak. Combined with an Instagram-like layout (story tray, rail navigation, post layout, phone-mockup login screen) and a rounded-square gradient icon, the overall impression is what a passing-off or app-store impersonation complaint would point to.

**Done (13 November 2026):** replaced everywhere with a **peacock palette**: deep peacock blue `#0b4f6c`, peacock green `#00796b` (primary actions), bright green `#00a693` and feather-eye gold `#e3b04b`. That covers `favicon.svg`/`.png`/`.ico` (regenerated), `theme-color`, brand gradient, story rings, accents, buttons, the brand illustration and the admin console. Every text/background pairing was checked against WCAG AA in both themes; white text is never placed on the gold end of the gradient.

### Medium risk: written evidence of imitation
Code comments and docs say "Instagram-style", "like Instagram", "Instagram's post view", "follows the user's explicit preference for an Instagram-like full app" (formerly `docs/INSTAGRAM_UI.md`). The stylesheet is named `instagram.css` and the CSS tokens are `--ig-*`. These aren't infringing in themselves, but in a dispute they document intent to imitate, and a public GitHub repo makes them easy to find.

**Done:** `instagram.css` is now `theme.css`, CSS tokens are `--sb-*`, no code comment or UI string mentions Instagram, `docs/INSTAGRAM_UI.md` became `docs/UI_DESIGN.md`, and the unused admin template components (including `TrafficCard.js`) are deleted. Never use "Instagram" in marketing, app-store text or SEO.

### High risk: third-party content committed to the repository
These legacy test uploads are tracked in git under `Backend/wwwroot/` and were previously copied into the Docker image, which would serve them publicly:

| File(s) | Concern |
|---|---|
| `posts/Bleach_TYBW_Key_Visual_*.jpg` | Official promotional art for the *Bleach* anime; copyrighted. |
| `posts/videoplayback_*.mp4` | The `videoplayback` filename typically comes from a YouTube download; source and rights unknown. |
| `Images/mantras-for-lord-ram-main_g_*.jpg`, `posts/happy-holi_*.jpg`, `posts/Kolhapuri-Cuisine_*.jpg`, `Images/InventoryDate*.png` | Appear to be images saved from websites. |
| `Images/Profile_*.jpg`, `Images/Ram_*.jpg`, `Images/FT_*.jpg`, `Images/Mrityunjaya_*.jpg` | Possibly photos of real people or third-party images. They raise privacy as well as copyright concerns. |

**Done:** `.dockerignore` now excludes `Backend/wwwroot/Images/` and `Backend/wwwroot/posts/`, so these no longer ship in the image. Nothing in the code depends on them.
**Still to do:**
* ~~Stop tracking them in git~~ Done: removed from the index (still on disk) and added to `.gitignore`. Commit that change to take them out of the repository going forward.
* If the GitHub repository is public, they remain in its history. Removing them from history requires a history rewrite (`git filter-repo`) and a force push. Decide that deliberately, because it changes every commit hash.

### Ongoing risk: what your users upload
Users can upload photos, video and **music** to posts and stories, and generate AI images. Music is the most common source of copyright complaints on social platforms. Safe-harbour protection for intermediaries generally depends on acting promptly on valid notices, which needs:
1. ~~A published copyright/takedown route~~ The Terms now point to the Copyright report reason and the grievance contact. Fill in that contact in `.env`.
2. ~~Moderation tooling~~ Done: see [Safety and moderation](SAFETY_AND_MODERATION.md).
3. ~~A repeat-infringer policy~~ Added to the Terms.

### To check
* **Name clearance:** search the Indian trademark registry (IP India public search) for "SocialButterfly" / "Social Butterfly" in classes 9, 38, 42 and 45 before investing in the brand. Others may already use the name for social or software services.
* **AI image model licence:** confirm that the terms of the NVIDIA-hosted model in use (`ImageGeneration__Nim__Model`) allow commercial use of outputs. The hosted endpoints are a trial service.
* **Legacy logo/favicon raster files:** `favicon.png`/`favicon.ico` should be regenerated from your new palette, not kept from earlier versions.
