<h1 align="center">Luce</h1>

<p align="center"><strong>A keyboard-first photo viewer for culling bursts on Windows</strong></p>

<p align="center"><a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.7.5/Luce-1.7.5-x64.msi">Installer · MSI</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.7.5/Luce.exe">Portable · EXE</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/tag/v1.7.5">What’s new</a>　·　<a href="docs/Shortcuts.md">Shortcuts</a>　·　<a href="README.md">简体中文</a></p>

<p align="center"><sub>v1.7.5　 /　 Windows 10 &amp; 11 x64　 /　 .NET Framework 4.8　 /　 Simplified Chinese interface</sub></p>

![Three frames side by side as a pedestrian steps into the light, each with its own histogram](docs/screens/compare.png)

Three steps through a patch of sunlight. Compare the stride and the shadow, then zoom in to check the ribs of the umbrella.

## From first pass to final picks

**Browse in sequence.** Drag folders into one filmstrip, sorted naturally by folder and filename. Use the arrow keys to move through a burst. The current image, filename and rating stay together until the next frame is ready. Press `Esc` to cancel queued steps.

**Compare at the same scale.** Ctrl-click thumbnails to put up to six photos side by side. Scroll to zoom one pane or hold `Ctrl` and scroll to inspect the same spot across all panes. Press `G` to toggle each frame’s histogram and `Shift+G` to cycle channels.

**Drag out a single original.** Drag a photo that fits its pane to the desktop, a folder, or an app that accepts files. When zoomed in, drag the image to pan or its thumbnail to copy the original. Drag a rating stack to include existing XMP sidecars.

| Rate without advancing | Copy your picks |
| :--- | :--- |
| ![The selected frame, a pedestrian with a red umbrella, above the filmstrip](docs/screens/viewer.png) | ![The current filmstrip grouped into one five-star pick and two four-star alternatives](docs/screens/ratings.png) |
| Use **1–5** to rate and **0** to clear. The photo stays on screen until you move on. | Press **Ctrl+Shift+G** to group the current filmstrip by rating. Drag a stack to a folder to copy originals and existing XMP sidecars. |

## What you see on screen

- **Preloading.** Tune file reads and full-resolution decoding separately in Settings → Preview. Each defaults to 25 photos on either side, adjustable from 0 to 100. The decode window is limited by the read window and available memory.
- **USB cameras.** Choose a camera folder that Windows exposes under This PC in Open Folder or Add Folder. Direct browsing is read-only. Use a card reader to rate or drag out files.
- **RAW.** Luce tries sensor data first for Nikon NEF/NRW, Sony ARW, Canon CR2/CR3 and Fujifilm RAF. If decoding fails, it tries a labeled embedded preview. Press `Ctrl+R` to switch when both views are available.
- **Color.** Luce reads ICC or EXIF information and converts to the monitor profile. You can specify sRGB, Adobe RGB, Display P3, ProPhoto RGB, Rec. 709 or Rec. 2020 as the source. HDR gain maps are tone-mapped for SDR preview.

## Files and privacy

- **Ratings write to disk.** JPEG metadata changes preserve the compressed image data. RAW files use a same-stem `.xmp`. Other formats append `.xmp` to the full filename. Back up important files. When names collide across folders, check that RAW files and sidecars stay paired.
- **JPEG export.** Press `Ctrl+S` to save an sRGB copy at the original dimensions, with adjustable quality and an optional size limit. Shooting metadata is stripped. RAW files are excluded.
- **Optional AI review.** Everyday photo review stays local. Only after confirmation does Luce send the instructions and JPEG previews to the selected provider. Previews omit shooting metadata and measure at most 1536 pixels on the long edge. RAW files use embedded previews only. Visible content can still be sensitive. Provider fees may apply.

## Installation and updates

The [installer](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.7.5/Luce-1.7.5-x64.msi) adds a Start menu shortcut. Run the [portable EXE](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.7.5/Luce.exe) from a writable folder. Both store preferences in your user profile.

Automatic updates are off by default. Enable **设置 → 关于 → 自动更新** (Settings → About → Automatic updates) to check GitHub at startup. Luce verifies the signed manifest and package SHA-256 before applying a completed download on normal exit. Users on 1.5.x need one manual upgrade.

KyleFankx signs these builds with a self-signed certificate. Windows may warn or block execution. Check the [file hashes](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.7.5/SHA256SUMS.txt) and [certificate fingerprint](docs/Build.md#signing). You do not need to install the certificate.

---

[Changelog](CHANGELOG.md)　·　[Shortcuts](docs/Shortcuts.md)　·　[Build](docs/Build.md)　·　[Testing and limitations](docs/QA.md)　·　[Third-party notices](THIRD_PARTY.md)　·　[GPL-3.0-only](LICENSE)

© 2026 KyleFankx · Original Luce code since 1.6.0 is available under GPLv3 without warranty. Third-party components retain their own licenses.
