# Luce · 版本记录

## [1.8.3](https://github.com/KyleFankx/Luce/releases/tag/v1.8.3) · 2027-01-02

**跨文件夹配对**　在「设置 → 预览」开启「合并同名 JPG 和 RAW」及「允许跨文件夹配对」，再加入两个文件夹。同目录优先，跨目录只配对列表中同名 JPG 和 RAW 各一份的照片。确认胶片带显示 J+R 后，打星同步写入两份。按 `Ctrl+Shift+G` 选择「合并拖出」即可一起复制。

**按星级清零**　在星级分组中点击「清零」，确认后清除这一组的评分。配对照片按 JPG 星级归组，清零同时更新 JPG 和 RAW 的 XMP，即使拖出格式选了单一格式。此操作无法撤销。

**Cross-folder pairing** is opt-in under Settings → Preview. Same-folder matches take priority. Only unique JPEG and RAW names pair across folders. Check for J+R before rating or copying both files.

**Clear a rating stack** after confirmation. Pairs are grouped by JPEG rating. Clearing affects both members regardless of the copy filter and cannot be undone.

## [1.8.2](https://github.com/KyleFankx/Luce/releases/tag/v1.8.2) · 2026-12-27

**同一张照片，只翻一次**　在「设置 → 预览」开启「合并同名 JPG 和 RAW」。同一文件夹内唯一对应的一对原片共用一个位置。先看 JPG，需要看 RAW 时按 `Ctrl+J`，再按返回。两张原有评分不同也不会自动改写。按数字键打星时，Luce 同步更新 JPG 元数据和 RAW 的 XMP。

**选好再拖出**　按 `Ctrl+Shift+G`，选择「合并拖出」「仅 JPG」或「仅 RAW」。配对照片按 JPG 的星级归组，拖动整组会把已有的 RAW 评分文件一起带走。直接拖动配对照片也遵循格式选择，只复制照片。删除仅作用于当前显示的文件。

**安装位置可选**　双击 MSI，在「目标文件夹」点击「更改」，选择有写入权限的专用目录。安装成功后，向导会等待你点击「完成」。

JPEG-first paired culling, linked ratings, selective drag-out and a Chinese installer with a folder picker and explicit completion.

## [1.8.1](https://github.com/KyleFankx/Luce/releases/tag/v1.8.1) · 2026-12-23

- 默认用 RAW 内嵌数据校正畸变、暗角。可在「设置 → 预览」关闭，照片信息列出实际应用项。缺失或不支持的项目会跳过，直方图随渲染结果更新。
- 等图时忽略追加的方向键输入，松开长按即停。预加载、预渲染默认前后各 25 张，可设置缓存上限。资源充足时并行解码两张 RAW。
- 拖动胶片带上沿调整尺寸，双击复位。底栏增加拍摄时间和曝光参数。
- 新版仅检查并提示更新，点击红点前往 GitHub 手动下载。保留旧客户端读取的签名更新清单。

Embedded RAW lens correction is on by default. View the applied corrections with **I**, or disable them in Settings → Preview. The viewer now drops repeated input during waits, supports a cache budget and parallel RAW decoding, and adds a resizable filmstrip and exposure readout. Updates are notification-only in this build.

[验收与限制 · Tests and limitations](https://github.com/KyleFankx/Luce/blob/v1.8.1/docs/QA.md)

## 1.8.0 · 本地候选版

- 等待照片时仅保留一次翻片操作。长按松开即停，切换成功后才移动缓存范围。
- 预加载和预渲染默认前后各 25 张。新增缓存上限，分别显示目标、实际数量、机内预览数和内存限制原因。
- 资源充足时可同时处理两张 RAW。减少传感器缓冲的驻留时间，后台和缩放卡顿时减少并行任务。
- 拖动胶片带上沿调整大小，双击恢复默认。底栏右侧显示拍摄时间与参数，窄窗口自动收起。
- 更新检查只显示红点，点击打开 GitHub 发布页。已移除自动下载和退出时安装。

## [1.7.5](https://github.com/KyleFankx/Luce/releases/tag/v1.7.5) · 2026-12-20

- 在单图和对比视图中，可将适屏照片直接拖到桌面、文件夹或支持文件拖放的软件。拖到文件夹时复制原文件，原片留在原处。
- 放大后仍可拖动画面平移。直接拖动底部缩略图即可复制原片，保留当前缩放比例。
- 单张拖出只包含照片文件。需要一起复制 XMP 时请拖动星级分组。直连相机只读，拖出文件请使用读卡器。

Drag an original file from the main view, a comparison pane or the filmstrip. When zoomed in, drag the image to pan and the thumbnail to copy. A single drag sends just the photo. Rating stacks still include XMP sidecars.

## [1.7.4](https://github.com/KyleFankx/Luce/releases/tag/v1.7.4) · 2026-12-17

自 1.6.0 以来的主要变化

- **逐张翻片**　下一张解码完成再切换，当前画面和星级同步保留。修复快速换向时漏片和暂停播放后仍前进的问题。按 `Esc` 可取消等待，停在当前照片。
- **原图预渲染**　文件预加载与原图解码可分别设置，默认前后各 25 张。只有翻到相邻照片、等待超过约 450 毫秒时才显示细加载条。
- **相机与 RAW**　在「打开文件夹」或「添加文件夹」中选择「此电脑」下的相机目录，即可只读浏览。RAW 优先解码原始数据，使用机内预览时会标明来源。
- **色彩与评分**　优化大图 ICC 转换和 RAW、JPEG 混合浏览。修复多对象 XMP 可能读错星级的问题。批量应用 AI 建议前重新检查已有评分和拒片标记。

Luce now waits for the next full-resolution frame before advancing. Tune preloading and decoding separately, browse supported USB cameras read-only, and switch between RAW development and the camera preview. This release also improves ICC conversion for large photos and protects existing ratings and XMP rejection flags.

### 1.7.4 修复记录

- 修复快速前进、回退后再次前进可能跳过已缓存画面的问题。自动播放等首张绘制后再计时，等待下一张时按 F5 或 Esc 可留在当前照片。
- 读取和保存 XMP 星级时只处理照片主体，保留关联对象的评分。遇到无法确定主体的多个对象时拒绝覆盖。AI 建议写入前再次检查已保存的评分和拒片标记。
- Ctrl+R 对照 RAW 时优先使用已缓存的原文件。释放高位深位图后保留其内存估算。
- 适合并行处理的大图按行分段执行 Windows ICC 转换。保留原图分辨率、原有色彩配置和源直方图，不增加第三方依赖。

### 1.7.3 · 内部测试 · 2026-12-16

- RAW 串行解码时，空闲线程可以继续处理 JPG。相机传输与本地读盘分开，断连或读取失败时停止立即重试。
- 混合分辨率列表采用更保守的内存估算。为解码和 RAW 对照图留出空间，减少竖拍照片色彩转换的中间位图。重新打开直方图时尽可能复用源像素。
- 分组时隔离更多单文件异常。优先识别 XMP 拒片标记，批量应用 AI 建议时跳过已识别的拒片。
- 在批量操作结束后完成关闭。减少静止窗口的显示器配置查询。兼容单行 JSON 代码块和带 TIFF 索引的 DNG 预览。HDR 和评分统一使用受限 XML 解析。

### 1.7.2 · 内部测试 · 2026-12-16

- 打开新列表期间，阻止把星级写到上一批照片。按 Esc 可撤回导入期间排队的翻片操作。
- 追加照片时按剩余步数翻片，直接点选仍指向所选照片。对比视图继续跳过其他固定画面。
- 文件预加载范围大于预渲染范围时，用剩余缓存空间保留已读文件数据，减少往返翻片的重复读取。清空列表同时释放直方图引用和路径提示。

### 1.7.1 · 内部测试 · 2026-12-16

- 方向键连续翻片时逐张显示全分辨率画面。读卡跟不上时保留当前图和信息，待下一张就绪再切换。反向按键撤回等待步骤，Esc 停在当前照片。
- 仅在前后翻片等待目标图超过约 450 毫秒时显示细加载条。导入、后台预读和直接点选不触发。
- 将文件顺序读取和原图解码分开调度，RGB、BGR 直方图直接统计源像素。

### 1.7.0 · 内部测试 · 2026-12-16

- 主画面直接使用全分辨率帧。翻片遇到未解码的照片时，保留上一张和对应信息，准备好后一起切换。等待期间暂停打分。
- 「设置 → 预览」可分别调整文件预加载和原图预渲染的前后张数。默认前后各 25 张。升级时沿用旧版预加载张数。内存不足时优先保留在看的照片。
- RAW 优先解码传感器数据，使用机内预览时会标注。保留 Ctrl+R 切换。
- 「打开文件夹」和「添加文件夹」增加直连相机只读浏览。读卡器仍走常规文件路径。

## [1.6.0](https://github.com/KyleFankx/Luce/releases/tag/v1.6.0) · 2026-12-13

- 修复胶片带快速滚动时丢步、反向回弹和高 DPI 下自动跳回选中照片的问题。
- 「按星级分组」移到顶栏 HDR 右侧，保留 Ctrl+Shift+G。F5 提示改为「播放或暂停照片」。
- 设置 → 关于可开启自动更新。默认关闭，签名和文件校验通过后在正常退出时更新。
- 本版原创代码按 GPL-3.0-only 发布。[查看源码和构建说明](https://github.com/KyleFankx/Luce/tree/v1.6.0)

Rapid wheel input and reversals now scroll the filmstrip without snapping back. The toolbar has a rating stacks button. About offers opt-in verified updates. This release opens the original Luce code under GPLv3.

## [1.5.1](https://github.com/KyleFankx/Luce/releases/tag/v1.5.1) · 2026-12-13

便携版、安装包内的程序和 MSI 均使用 KyleFankx 自签名证书。发布附件增加公开证书及其 SHA-256 校验值。看图、评分和照片处理逻辑未变。

The portable EXE, installed EXE and MSI carry a local SHA-256 Authenticode signature. Windows does not trust this self-signed certificate by default. CI builds remain unsigned.

## [1.5.0](https://github.com/KyleFankx/Luce/releases/tag/v1.5.0) · 2026-12-13

首个整理为私有 GitHub Release 的 Windows x64 版本。

- 星级分组只处理当前胶片带。可整组拖到资源管理器，已有的评分旁车文件一同复制。
- 状态栏显示来源文件夹。空间不足时缩短路径，悬停可查看完整地址。
- 前后预加载量独立设置，默认各 25 张，可选慢速存储自动扩展。
- 新增索尼 ARW、佳能 CR2 / CR3、富士 RAF 支持。尼康 Z8 无损、HE、HE★ 已经通过样片测试。
- 支持切换机内预览与传感器解码。需要时加载内置的 OpenMP 运行库。
- 发布便携 EXE、当前用户 MSI 和 SHA-256 校验值。

First private GitHub release for Windows x64. Adds session-only rating stacks with copy-out, folder paths, configurable preloading and camera RAW development. Includes a portable app and a per-user installer. [Verification and limitations](docs/QA.md)
