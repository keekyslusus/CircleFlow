# Privacy

CircleFlow has no backend servers, analytics, telemetry, or crash reporting. All network requests go directly from your computer to the third-party service required for the action you choose.

## What stays local

- **Screen capture**: Opening the overlay freezes the monitor under your cursor in memory only. Nothing is written to disk or sent over the network unless you search, translate, enable cloud OCR, or explicitly save an image.
- **Default text recognition (OCR)**: Uses the built-in Windows OCR engine locally on your device.
- **QR code scanning**: Runs locally on the frozen frame using ZXing.Net.
- **Zoom, pen markup, copy, and save**: Handled locally. If you draw on the screen and then search, translate, or ask AI about that region, your markup is part of the cropped image you send.
- **System audio**: Music recognition listens to Windows loopback audio (not your microphone) and computes an acoustic fingerprint in memory. Raw audio is never saved or uploaded.

## What is sent to third-party services

Every upload below happens only when you trigger that feature (or enable an opt-in setting):

| Feature | Destination | Data sent | When it runs |
| --- | --- | --- | --- |
| **Google Lens** | `lens.google.com` | Cropped selection | When you circle/search with Google Lens. The built-in browser pre-warms while you draw. |
| **Yandex Images** | `yandex.com`, `avatars.mds.yandex.net` | Cropped selection | When you circle/search with Yandex Images. |
| **Pinterest** | `api.pinterest.com`, `i.pinimg.com` | Cropped selection sent via Pinterest's public browser-extension visual search endpoint. Matching pin images are loaded from `i.pinimg.com`. | When you circle/search with Pinterest. |
| **trace.moe** | `api.trace.moe` | Cropped selection. Scene thumbnails and optional video previews are loaded from `api.trace.moe`. | When you circle/search with trace.moe. |
| **Ask AI (Google AI Mode)** | `google.com` (fallback `lens.google.com`) | Your question text and, if attached, the cropped selection | When you open the Ask prompt (preloads the page) and submit a question. |
| **Text search** | Your selected engine | Selected text query only | When you select text and click Search. |
| **Cloud OCR (off by default)** | `lens.google.com` | Full captured monitor screenshot | Only if you enable **Recognize text with Google Lens** in Settings; runs when the overlay opens. |
| **Screen & selection translation** | `translate.google.com` | Full captured monitor or selected region | Only when you click Translate, after one-time consent. |
| **Music recognition** | `amp.shazam.com` | Acoustic fingerprint computed from system audio (no raw audio), random per-request UUIDs, a random Android Pixel User-Agent, and a random US city from a static list | Only when you click Recognize music. |
| **Update checks** | `github.com` | Standard request to check `keekyslusus/CircleFlow` GitHub Releases | Installed builds only: once about 1 minute after startup, then once per day, or when you check manually in Settings. Updates download only when you click Install. |

## Local storage

CircleFlow stores all local files inside the `Data` folder:

- `Data/settings.json` - your settings.
- `Data/music-history.json` - history of recognized tracks (auto-pruned after 28 days by default).
- `Data/Profiles/Search`, `ImageTranslation`, `TraceVideo` - isolated WebView2 profiles (automatically cleared every 28 days by default).
- `Data/Logs/plugin.log` - local diagnostic log. Selected OCR text, search queries, and opened URLs are omitted from logs.

Each third-party service handles the data you send to it under its own privacy policy.
