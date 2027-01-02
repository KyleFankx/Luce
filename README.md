<h1 align="center">Luce</h1>

<p align="center"><strong>为连拍选片而设计的 Windows 看图工具</strong></p>

<p align="center"><a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce-1.8.3-x64.msi">安装版 · MSI</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce.exe">便携版 · EXE</a>　·　<a href="https://github.com/KyleFankx/Luce-Releases/releases/tag/v1.8.3">版本说明</a>　·　<a href="docs/Shortcuts.md">快捷键</a>　·　<a href="README.en.md">English</a></p>

<p align="center"><sub>v1.8.3　 /　 Windows 10 &amp; 11 x64　 /　 .NET Framework 4.8　 /　 简体中文界面</sub></p>

![三张连拍并排显示，行人从阴影走入阳光，每一帧都有独立直方图](docs/screens/compare.png)

同一把红伞，三次落脚。并排看步态和光影，放大看伞骨的细节，挑出最自然的那一帧。

## 从浏览到入选

**逐张看**　把多个文件夹拖进同一条胶片带，照片按目录和文件名自然排序。用 `←` `→` 连续翻片。等图时保留当前照片、文件名和星级，多按的方向键不会累积。长按松手即停，单次点按可用 Esc 取消。

**并排选**　按住 `Ctrl` 点击缩略图，最多比较六张。滚轮单独缩放，按住 `Ctrl` 滚动可同步检查同一位置。每张照片右上角都有独立直方图，`G` 隐藏或显示，`Shift+G` 切换通道。

**同一张照片，只翻一次**　在「设置 → 预览」开启「合并同名 JPG 和 RAW」。默认只配对同一文件夹内的照片。分卡拍摄时，打开「允许跨文件夹配对」，加入两个文件夹。同目录配对优先，跨目录只合并列表中同名 JPG 和 RAW 各一份的照片。先看 JPG，需要看 RAW 时按 `Ctrl+J`，再按返回。两张原有评分不同也不会自动改写。按数字键打星时，Luce 同步更新 JPG 元数据和 RAW 的 XMP。

**选好再拖出**　按 `Ctrl+Shift+G`，选择「合并拖出」「仅 JPG」或「仅 RAW」。配对照片按 JPG 的星级归组，拖动整组会把已有的 RAW 评分文件一起带走。直接拖动配对照片也遵循格式选择，只复制照片。「清零」经确认后清除该组评分，配对照片同步清除两份评分。删除仅作用于当前显示的文件。

**安装位置可选**　双击 MSI，在「目标文件夹」点击「更改」，选择有写入权限的专用目录。安装成功后，向导会等待你点击「完成」。


| 确认入选 | 分组复制 |
| :--- | :--- |
| ![单张查看红伞下的行人，底部胶片带保留相邻两帧](docs/screens/viewer.png) | ![当前胶片带按星级分组，一张五星、两张四星](docs/screens/ratings.png) |
| 按 **1–5** 打星，**0** 清除。打星后画面停在原处，由你决定何时继续。 | 按 **Ctrl+Shift+G** 打开当前胶片带的星级分组。把五星组拖到文件夹，原片和已有的 XMP 一起复制。 |

## 原图与预览

- **连拍预读**　在「设置 → 预览」分别调整文件预加载和原图预渲染。默认前后各 25 张，可设 0–100 张。预览设置中可以查看就绪张数、缓存用量和缩小范围的原因。
- **缓存上限**　填 0 使用自动预算，也可以按 GiB 指定。当前画面和对比图优先保留。解码临时缓冲、缩略图和界面另占内存。
- **胶片带与参数**　上下拖动胶片带上沿调整缩略图大小，双击恢复默认。底栏显示拍摄时间、焦距、光圈、快门与 ISO，内容取自照片元数据。
- **相机直连**　在「打开文件夹」或「添加文件夹」的「此电脑」中选取 Windows 可见的相机目录。直连只读，打星或拖出文件请使用读卡器。
- **RAW 对照**　支持尼康 NEF / NRW、索尼 ARW、佳能 CR2 / CR3、富士 RAF 等格式。优先解码传感器数据，无法解码时尝试带标注的机内预览。两种画面都可用时，按 `Ctrl+R` 来回对照。
- **RAW 镜头校正**　「设置 → 预览 → RAW 镜头配置文件校正」默认开启。读取 NEF、ARW、RAF 和部分 DNG 内嵌的畸变与暗角数据，缺哪项就跳过哪项。按 `I` 查看当前照片实际应用的校正。原文件、JPEG 和机内预览保持原样。
- **色彩管理**　自动识别 ICC / EXIF 并按显示器配置转换，也可指定 sRGB、Adobe RGB、Display P3、ProPhoto RGB、Rec. 709 或 Rec. 2020。HDR 增益图以 SDR 色调映射预览。

## 文件与隐私

- **评分写入磁盘**　JPEG 更新元数据，保留原有压缩图像数据。RAW 使用同名 `.xmp`，其他格式在完整文件名后追加 `.xmp`。请先备份重要照片。跨目录复制遇到同名文件时，注意核对 RAW 和 XMP 是否配对。
- **压缩导出**　`Ctrl+S` 另存同分辨率的 sRGB JPEG，可调质量和大小上限，移除拍摄信息。RAW 不参与压缩。
- **可选的 AI 审片**　日常选片在本机完成。只有确认发送后，所选服务才会收到审片要求和去除拍摄信息的 JPEG 预览，长边最多 1536 像素。RAW 只取内嵌预览。画面内容仍可能包含隐私，服务商可能收费。

<details>
<summary>查看预览设置</summary>

![查看预览设置](docs/screens/preferences.png)

</details>

## 安装与更新

[安装版](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce-1.8.3-x64.msi) 添加开始菜单入口，可从 Windows 设置卸载。[便携版](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/Luce.exe) 放在可写目录即可直接运行。两版都在当前用户目录保存偏好。

「设置 → 关于 → 自动检查更新」默认关闭。开启后，Luce 在启动时检查 GitHub 稳定版。发现新版本时，点击设置旁的红点前往发布页，手动下载。旧版若已开启自动更新，本次升级仍可能由旧版自动下载。

本版由 KyleFankx 自签名，Windows 可能提示未知发布者或阻止运行。请核对 [SHA-256 校验值](https://github.com/KyleFankx/Luce-Releases/releases/download/v1.8.3/SHA256SUMS.txt) 和[证书指纹](docs/Build.md#signing)，无需安装证书。

---

[更新记录](CHANGELOG.md)　·　[快捷键](docs/Shortcuts.md)　·　[构建指南](docs/Build.md)　·　[测试与限制](docs/QA.md)　·　[第三方组件与字体](THIRD_PARTY.md)　·　[GPL-3.0-only](LICENSE)

© 2026 KyleFankx · Luce 原创代码自 1.6.0 起按 GPLv3 发布，不附带担保。第三方组件沿用各自许可。
