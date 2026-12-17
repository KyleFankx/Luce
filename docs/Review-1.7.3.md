# Luce 1.7.3 交叉复核

2026-12-16，基于本地 1.7.2，核对外部审查中的 P1-1、P2-1 至 P2-7、P3-1 和 P3-2。按实际编号共 10 组。下表区分了本地复现、代码检查和预防性改动。

| 编号 | 判断与处理 | 对应实现和验证 |
| --- | --- | --- |
| P1-1 | 分组遗漏了部分异常处理。4 个坏样本只触发了已有处理的异常，未复现真实 WIC 整页失败。补上 COM、无效数据和参数异常，跳过损坏项并沿用界面跳过计数。 | RatingStack、ImagingChecks。注入 3 类异常，正常项保留，取消信号仍能传出。 |
| P2-1 | 阻塞 LibRaw 后，旧调度未处理附近 JPG，外圈提前读取一次。改为分别限制待解码的 RAW 和其他位图，继续寻找可调度的 JPG。 | PhotoCache、ImagingChecks。7 个 RAW 后的 JPG 在解除阻塞前就绪，外圈提前读取 0 次。 |
| P2-2 | 模拟断连原先请求两次。区分读取异常和超出 512 MiB 的本地文件。断连只请求一次，大文件仍可流式解码。失败项重新打开列表后可以重新尝试。 | PhotoCache、ReadSpeed、Regression。 |
| P2-3 | 512 MiB 模拟预算下，1 张小图、1 张已知 45 MP 和 23 张未知尺寸，计划数量从 25 变为 3。另计 RAW 对照位图，每个解码线程预留 256 MiB。竖图先处理方向再做 ICC 转换，HDR 结果在后台生成。 | OriginalMemory、Decoder、GainMap。内存是估计值，无法限制 WPF、驱动和其他原生分配。见 [大图测试](QA.md)。 |
| P2-4 | 合成 DNG 在默认 sRGB 下重新打开直方图，额外相机传输从 1 次降到 0 次，768 个统计值逐项相同。只有未变换颜色的原图可直接计数，已转换的照片优先复用缓存文件，必要时仍回源。 | Display、RawDecoder、RawChecks。 |
| P2-5 | 已复现传输等待 CPU 解码。改为相机单路读取，独立于本地读盘。修正第一版改动让慢速相机阻塞本地 JPG 的问题。 | PhotoCache、Regression、ImagingChecks。设备层使用模拟回调，未做真实 USB 端到端测试。 |
| P2-6 | 旧 HDR 读取从根元素开始截取，前置 DTD 不在截取范围内。未证实报告推断的实体展开问题。作为加固，评分与 HDR 共用禁用 DTD 和外部解析器的 XMP 读取逻辑。 | Rating、GainMap、ImagingChecks。受限解析器拒绝 DTD。 |
| P2-7 | 关闭请求确实会在忙碌时丢失。现统一记录请求，显示提示，等待批量写入和导出收尾。 | Actions、CompressionPanel、Review、Regression。模拟忙碌窗口连续请求关闭两次，任务完成后关闭一次。 |
| P3-1 | 采用低频检查。静止时约 10 秒复查一次，移动窗口后下一个采样周期检查。切换 DPI 或手动设置仍即时检查。 | Display。未实测多台校色显示器切换。 |
| P3-2 | 保留 MSI 校验到启动之间的只读句柄，避免主动扩大校验后的文件可替换时间。AI 支持单行和多行 JSON 围栏，仍拒绝夹杂解释或编号不全的回复。保留旧收藏夹迁移，临时文件改用 Luce 前缀。 | ReviewClient、Rating、Update。带 TIFF 索引的 DNG 在 65 MiB 处可读到 JPEG，未索引预览仍保留 64 MiB 通用扫描上限。XMP 拒片在界面按 0 星显示，保留拒片状态供 AI 建议写入时跳过。 |

## 复测入口

- Windows 下运行 `tests/Run.ps1` 执行离线窗口与影像检查。
- 用 `windows/Build.ps1 -Out .build/ImagingChecks.exe -Harness tests/ImagingChecks.cs` 编译专项测试。可附加一张有 EXIF 旋转的竖图路径，逐像素比对 ICC 转换前后的顺序。
- 用 `windows/Build.ps1 -Out .build/Playback.exe -Harness tests/Playback.cs` 编译翻片测试。传入一张大 JPG 路径可运行两轮短窗口测试，传入至少含 60 张 JPG 的目录可运行五轮预热测试。
