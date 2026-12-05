<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/ico_for_dark.svg">
    <source media="(prefers-color-scheme: light)" srcset=".github/ico_for_light.svg">
    <img alt="CircleFlow" src=".github/ico_for_light.svg" width="10%">
  </picture>
</div>

<h1 align="center">
  CircleFlow
  <br>
  <img src="https://img.shields.io/github/stars/keekyslusus/CircleFlow?style=flat-square&color=6750A4&labelColor=F2EFF9">
  <img src="https://img.shields.io/github/last-commit/keekyslusus/CircleFlow?style=flat-square&color=6750A4&labelColor=F2EFF9">
  <img src="https://img.shields.io/github/v/release/keekyslusus/CircleFlow?style=flat-square&color=6750A4&labelColor=F2EFF9">
</h1>

<h3 align="center">Circle anything on screen. Results are ready before you let go.</h3>

<p align="center"><img src=".github/peenar.gif" width="580"></p>

[Circle to Search](https://search.google/ways-to-search/circle-to-search/) from Android, now on your Windows desktop.
Just press a shortcut. No screenshots to save, no tabs to open.

## Features

### Visual Search
<img src=".github/pinterest.gif" width="600">

- Circle or select any area and search it with Google Lens, Yandex Images, Pinterest, or trace.moe
- [trace.moe](https://trace.moe/) finds the anime, episode, and timestamp of a scene
- Switch the provider right from the selection toolbar


### Text & Translation
<img src=".github/feature_text-translation.png" width="600">

- Select text anywhere on screen to copy it or search it with [Google](https://www.google.com/), [Bing](https://www.bing.com/), [DuckDuckGo](https://duckduckgo.com/), [Kagi](https://kagi.com/), [Qwant](https://www.qwant.com/), or [Startpage](https://www.startpage.com/)
- Translate on-screen text with Google Translate
- Text recognition uses the OCR languages installed in Windows
- QR codes on screen get a chip to open the link, copy the content


### Music Recognition
<img src=".github/feature_music.png" width="600">

- Recognize the song playing on your PC with Shazam
- Listens to system audio, not the microphone
- Copy track info or open it in Shazam
- Keeps a history of recognized tracks


### Selection Toolbar
<img src=".github/feature_selection-toolbar.png" width="600">

- Search the selected area, ask Gemini about it, copy or save it as an image, or translate it
- Choose which actions appear in Settings


### Usage
<img src=".github/textsearch.gif" width="600">

- Opens with <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Space</kbd> by default
- Hold <kbd>LMB</kbd> and circle to search
- Hold <kbd>RMB</kbd> and circle to ask, copy, save, or translate
- Hold <kbd>Alt</kbd>+<kbd>LMB</kbd> to circle over text instead of selecting it
- Drag across text to select it like in a document, then copy or search it
- <kbd>Ctrl</kbd>+<kbd>Wheel</kbd> zooms in/out, while zoomed <kbd>Wheel</kbd> scrolls and dragging with <kbd>MMB</kbd> pans
- Hold <kbd>Ctrl</kbd>+<kbd>LMB</kbd> to draw with the pen (<kbd>Ctrl</kbd>+<kbd>Z</kbd> Undo)

## Install

Download [`CircleFlow-win-Setup`](https://github.com/keekyslusus/CircleFlow/releases/latest) and run it. The installer is not code-signed, so Windows SmartScreen may ask you to confirm with **More info -> Run anyway**.


## Requirements

- Windows 10 v2004+, x64.
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download) for the built-in browser. Recent versions of Windows 10/11 already include it.


## Privacy

CircleFlow has no telemetry or developer servers. Data is sent directly to the third-party service you choose, only when you trigger a feature. See [`PRIVACY.md`](./PRIVACY.md) for the full breakdown of what is sent where and what is stored locally.


## License

GPL-3.0-or-later. See [`LICENSE`](./LICENSE), [`THIRD PARTY NOTICES`](./THIRD_PARTY_NOTICES.txt), and [`THIRD PARTY LICENSES`](./THIRD_PARTY_LICENSES).
