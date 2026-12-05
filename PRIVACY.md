# Privacy

CircleFlow has no backend servers, analytics, telemetry, or crash reporting. All network requests go directly from your computer to the third-party service required for the action you choose (plus GitHub for checking app updates).

## What stays local

- **Screen capture**: Opening the overlay freezes the monitor under your cursor in memory only. Nothing is written to disk or sent over the network unless you run a search, translation, cloud OCR, or explicitly save an image.
- **Default text recognition (OCR)**: Uses the built-in Windows OCR engine locally on your device.
- **QR code scanning**: Runs locally on the frozen frame using ZXing.Net.
- **Zoom, pen markup, copy, and save**: Handled locally. If you draw on the screen and then search, translate, or ask AI about that region, your markup is part of the cropped image you send.
- **System audio**: Music recognition listens to Windows loopback audio (not your microphone) and computes an acoustic fingerprint in memory. Raw audio is never saved or uploaded.

## What is sent to third-party services

Every upload below happens only when you trigger that feature (or enable an opt-in setting):

| Feature | Destination | Data sent | When it runs |
| --- | --- | --- | --- |
| **Google Lens** | `lens.google.com` | Cropped selection as JPEG (resized to max 1600 px by default) | When you circle/search with Google Lens. The built-in browser pre-warms while you draw. |
| **Yandex Images** | `yandex.com`, `avatars.mds.yandex.net` | Cropped selection as JPEG (anonymous upload, no cookies) | When you circle/search with Yandex Images. |
| **Pinterest** | `api.pinterest.com`, `i.pinimg.com` | Cropped selection as JPEG sent via `PUT` to Pinterest's public browser-extension visual search endpoint (`x=0, y=0, w=1, h=1`, no account or API key). Matching pin images are loaded from `i.pinimg.com`. | When you circle/search with Pinterest. |
| **trace.moe** | `api.trace.moe` | Cropped selection as JPEG. Scene thumbnails and optional video previews are loaded from `api.trace.moe`. | When you circle/search with trace.moe. |
| **Ask AI (Google AI Mode)** | `google.com` (fallback `lens.google.com`) | Your question text and, if attached, the cropped selection as JPEG | When you open the Ask prompt (preloads the page) and submit a question. |
| **Text search** | Your selected engine (Google, Bing, DuckDuckGo, Kagi, Qwant, Startpage, Yandex, or AniList) | Selected text query only | When you select text and click Search. |
| **Cloud OCR (opt-in, off by default)** | `lens.google.com` | Full captured monitor screenshot as JPEG (up to 3840 px) using a cookie-free HTTP client | Only if you enable **Recognize text with Google Lens** in Settings; runs when the overlay opens. |
| **Screen & selection translation** | `translate.google.com` | Full captured monitor or selected region as PNG (small crops may be upscaled for legibility), plus a request signature generated in an isolated hidden WebView2 session | Only when you click Translate, after one-time consent. |
| **Music recognition** | `amp.shazam.com` | Acoustic fingerprint computed from system audio (no raw audio), random per-request UUIDs, a random Android Pixel User-Agent, and a random US city from a static list (never your real location). Cover art is loaded from the URL returned by Shazam. | Only when you click Recognize music. |
| **Update checks** | `github.com` | Standard HTTP request to check `keekyslusus/CircleFlow` GitHub Releases | Installed builds only: once about 1 minute after startup, then once per day, or when you check manually in Settings. Updates download only when you click Install. |

Opening a detected URL/email/QR link, an AniList/Shazam/Pinterest page, the WebView2 download notice (`developer.microsoft.com`), or the support link (`ko-fi.com/keekys`) opens that address in your default browser.

## Local storage

CircleFlow stores all local files inside the `Data` folder next to the installation:

- `Data/settings.json` - your settings and consent state.
- `Data/music-history.json` - history of recognized tracks (optional; auto-pruned after 28 days by default).
- `Data/Profiles/Search`, `ImageTranslation`, `TraceVideo` - isolated Microsoft Edge WebView2 profiles (cookies and cache for built-in browser views). Automatically cleared every 28 days by default (configurable in Settings).
- `Data/Logs/plugin.log` - local diagnostic log. Selected OCR text, search queries, and opened URLs are omitted from logs.

Each third-party service handles the data you send to it under its own privacy policy.
