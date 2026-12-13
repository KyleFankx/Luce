# Luce

**A keyboard-first photo viewer for Windows x64**　·　[简体中文](README.md)　·　[Download](https://github.com/KyleFankx/Luce/releases/latest)　·　[Shortcuts](docs/Shortcuts.md)　·　[Changes](CHANGELOG.md)

Step through a burst, compare the closest frames at 100%, then drag a stack of five-star picks into a delivery folder.

![Single-photo view with filmstrip and RGB histogram](docs/screens/viewer.png)

## Get started

Choose the portable **Luce.exe** or the **per-user MSI** from [Releases](https://github.com/KyleFankx/Luce/releases/latest). The MSI adds a Start menu shortcut and an uninstall entry. Both use local user storage for preferences and on-demand codecs.

The v1.6.0 release uses a **KyleFankx** self-signed certificate. Windows may warn or block execution because this certificate is not publicly trusted. Compare `Get-FileHash .\Luce.exe` with `SHA256SUMS.txt` and confirm the [certificate fingerprint](docs/Build.md#signing) through a trusted channel. The public certificate `Luce.cer` is for inspection only. No certificate installation is required.

**Settings → About → Auto-update** is off by default. When enabled, Luce checks GitHub at launch, downloads a newer stable build, verifies the signed manifest and package hash, and applies it on normal exit. Switching it off discards a pending update. No pictures, file paths or AI credentials are sent to check for updates.

Target environment is Windows 10/11 x64 with .NET Framework 4.8. The interface is in Simplified Chinese. There is no macOS build.

1. **Open** one photo to browse its folder, or drop several folders together. Add individual files with `Ctrl+A` or folders with `Ctrl+Shift+A`. The filmstrip sorts by folder and filename. Hover the path or frame counter for the full location.
2. **Cull** with `←` and `→`. Press `1–5` to rate or `0` to clear. Ratings never advance the selection. [Preferences](docs/screens/preferences.png) lets you cache 0–100 previews on each side, with 25 each by default. Optional slow-storage mode increases the minimums to 45 before and 30 after. Larger windows require more RAM.
3. **Compare** up to six photos with `Ctrl` + click. Scroll to zoom one pane or use `Ctrl` + scroll to zoom together. Toggle histograms with `G` and cycle channels with `Shift+G`.

![Three independent comparison panes](docs/screens/compare.png)

## Deliver the picks

Click the layers icon next to HDR or press **Ctrl+Shift+G** for rating stacks from the current filmstrip, including its existing ratings. Drag a stack to Explorer to copy originals and matching sidecars. If different folders contain identical filenames, keep both copies and verify the RAW/XMP pairs.

![Session rating stacks](docs/screens/ratings.png)

- **Rating writes to disk.** Luce updates JPEG metadata through a replacement file while retaining compressed image data. RAW files use a same-stem `.xmp`. Other formats append `.xmp` to the full filename. Keep backups and avoid concurrent metadata edits.
- **RAW and color.** Nikon NEF/NRW, Sony ARW, Canon CR2/CR3 and Fujifilm RAF use camera previews first. `Ctrl+R` develops the selected RAW with camera white balance when available, sRGB output and monitor ICC conversion. Development runs automatically if the preview is unavailable. Rendering may differ from camera styles and other editors. HDR previews use SDR tone mapping for gain maps.
- **Export and privacy.** `Ctrl+S` exports full-dimension sRGB JPEG copies without shooting metadata. Choose quality and an optional byte limit. RAW files are excluded. Browsing is local. Starting AI review sends compressed previews and instructions to the selected endpoint. Use a vision-capable model and review permission to share the visible content. Windows DPAPI protects saved credentials for the current user.

Copyright © 2026 KyleFankx. Original Luce code from version 1.6.0 is distributed under GPL-3.0-only, without warranty. Third-party works retain their respective licenses.

[Build](docs/Build.md)　·　[Verification](docs/QA.md)　·　[Dependencies](THIRD_PARTY.md)　·　[GPL-3.0-only](LICENSE)
