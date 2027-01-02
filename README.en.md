<h1 align="center">Luce</h1>

<p align="center"><strong>A keyboard-first photo viewer for culling bursts on Windows</strong></p>

<p align="center"><a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce-1.8.3-x64.msi">Installer · MSI</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce.exe">Portable · EXE</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/tag/v1.8.3">What’s new</a>　·　<a href="docs/Shortcuts.md">Shortcuts</a>　·　<a href="README.md">简体中文</a></p>

<p align="center"><sub>v1.8.3　 /　 Windows 10 &amp; 11 x64　 /　 .NET Framework 4.8　 /　 Simplified Chinese interface</sub></p>

![Three frames side by side as a pedestrian steps into the light, each with its own histogram](docs/screens/compare.png)

Three steps through a patch of sunlight. Compare the stride and the shadow, then zoom in to check the ribs of the umbrella.

## From first pass to final picks

**Browse in sequence.** Drag folders into one filmstrip, sorted naturally by folder and filename. Use the arrow keys to move through a burst. The current image, filename and rating stay together until the next frame is ready. Extra presses during a wait are ignored. Release a held key to stop, or press Esc to cancel a single pending step.

**Compare at**Compare at the same scale.** Ctrl-click thumbnails to put up to six photos side by side. Scroll to zoom one pane or hold `Ctrl` and scroll to inspect the same spot across all panes. Press `G` to toggle each frame’s histogram and `Shift+G` to cycle channels.

**One exposure, one frame.** Enable JPG + RAW pairing under Settings → Preview. Luce pairs one JPEG and one RAW with the same stem in the same folder by default. Enable cross-folder pairing for separate cards. Local pairs take priority and only unique matches across the open list qualify. Browse JPEGs first and press `Ctrl+J` to switch to RAW or back. Pairing preserves existing ratings. A new rating updates JPEG metadata and the RAW sidecar together.

**Choose which files to copy.** Open rating stacks with `Ctrl+Shift+G` and select both formats, JPEG only or RAW only. Pairs use the JPEG rating. Drag a stack to include existing RAW sidecars, or drag a pair directly for photos only. Confirm Clear to reset the entire stack, including both members of each pair. Delete affects only the displayed file.

**Choose your installation folder.** Double-click the MSI and select 更改 on the destination page. Choose a writable folder dedicated to Luce. The installer waits for you to click 完成 after success.


| Rate without advancing | Copy your picks |
| :--- | :--- |
| ![The selected frame, a pedestrian with a red umbrella, above the filmstrip](docs/screens/viewer.png) | ![The current filmstrip grouped into one five-star pick and two four-star alternatives](docs/screens/ratings.png) |
| Use **1–5** to rate and **0** to clear. The photo stays on screen until you move on. | Press **Ctrl+Shift+G** to group the current filmstrip by rating. Drag a stack to a folder to copy originals and existing XMP sidecars. |

## What you see on screen

- **Preloading.** Tune file reads and full-resolution decoding separately in Settings → Preview. Each defaults to 25 photos on either side, adjustable from 0 to 100. Settings shows how many images are ready and what limits the window.
- **Cache budget.** Set a limit in GiB or use 0 for automatic sizing. Visible frames take priority. Decoder scratch buffers, thumbnails and the interface need additional memory.
- **Filmstrip and metadata.** Drag the top edge to resize thumbnails. Double-click to reset. The footer shows capture time, focal length, aperture, shutter speed and ISO when available.
- **USB cameras.** Choose a camera folder that Windows exposes under This PC in Open Folder or Add Folder. Direct browsing is read-only. Use a card reader to rate or drag out files.
- **RAW.** Luce tries sensor data first for Nikon NEF/NRW, Sony ARW, Canon CR2/CR3 and Fujifilm RAF. If decoding fails, it tries a labeled embedded preview. Press `Ctrl+R` to switch when both views are available.
- **Lens correction.** Enabled by default under **设置 → 预览 → RAW 镜头配置文件校正**. Luce uses supported distortion and vignetting data embedded in NEF, ARW, RAF and some DNG files. Each correction is applied independently. Press `I` to check the current frame. The original file, JPEGs and in-camera previews are untouched.
- **Color.** Luce reads ICC or EXIF information and converts to the monitor profile. You can specify sRGB, Adobe RGB, Display P3, ProPhoto RGB, Rec. 709 or Rec. 2020 as the source. HDR gain maps are tone-mapped for SDR preview.

## Files and privacy

- **Ratings write to disk.** JPEG metadata changes preserve the compressed image data. RAW files use a same-stem `.xmp`. Other formats append `.xmp` to the full filename. Back up important files. When names collide across folders, check that RAW files and sidecars stay paired.
- **JPEG export.** Press `Ctrl+S` to save an sRGB copy at the original dimensions, with adjustable quality and an optional size limit. Shooting metadata is stripped. RAW files are excluded.
- **Optional AI review.** Everyday photo review stays local. Only after confirmation does Luce send the instructions and JPEG previews to the selected provider. Previews omit shooting metadata and measure at most 1536 pixels on the long edge. RAW files use embedded previews only. Visible content can still be sensitive. Provider fees may apply.

<details>
<summary>Preview settings · Chinese interface</summary>

![Preview settings · Chinese interface](docs/screens/preferences.png)

</details>

## Installation and updates

The [installer](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce-1.8.3-x64.msi) adds a Start menu shortcut. Run the [portable EXE](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce.exe) from a writable folder. Both store preferences in your user profile.

In 1.8.3, **设置 → 关于 → 自动检查更新** (Settings → About → Check for updates) is off by default. If enabled, Luce checks GitHub at startup. Click the red dot by Settings to open the release page and choose a download. Earlier versions with automatic updates enabled may still download this upgrade.

KyleFankx signs these builds with a self-signed certificate. Windows may warn or block execution. Check the [file hashes](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/SHA256SUMS.txt) and [certificate fingerprint](docs/Build.md#signing). You do not need to install the certificate.

---

[Changelog](CHANGELOG.md)　·　[Shortcuts](docs/Shortcuts.md)　·　[Build](docs/Build.md)　·　[Testing and limitations](docs/QA.md)　·　[Third-party notices](THIRD_PARTY.md)　·　[GPL-3.0-only](LICENSE)

© 2026 KyleFankx · Original Luce code since 1.6.0 is available under GPLv3 without warranty. Third-party components retain their own licenses.
