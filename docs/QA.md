# Luce · 验证记录 / Verification

## 1.6.0 · 2026-12-13

| 范围 | 本地结果 |
| --- | --- |
| 胶片带 | 150% 缩放下复现连续滚动丢步和缩略图加载后回弹。修复后通过快速正反滚动、半格输入、两端反向、与滚动条交替操作及方向键重新定位测试。 |
| 布局 | 480 至 1420 之间的十种窗口宽度。顶栏星级分组、读数、文件名和窗口按钮未重叠。 |
| 翻片 | 65 个内置样图副本，间隔 50 ms，五轮共 320 次切换。320 次已有预览。调度调用中位数 0.59 ms，P95 为 1.15 ms。每轮重置后句柄数均为 702，共跟踪 130 个旧预览，最终存活 0 个。 |
| 更新 | 测试默认关闭、开关保存、取消和便携版替换。使用本地模拟发布检查真实签名的 EXE 和 MSI，拒绝签名被改、包被改及版本不匹配。公开仓库联网检查通过。 |

The playback run measured dispatcher calls on repeated sample JPEGs, not input-to-display latency or memory use on a long RAW shoot. The installed MSI upgrade and other machines' display configurations were not tested in place.

## 1.5.1 · 2026-12-13

已核对便携程序和安装包签名者、公开证书指纹、MSI 管理解包后的 EXE 与便携版哈希，以及签名版打开样图和退出。自签名证书未加入受信任根。系统报告证书链不受信任，实际安装、升级和卸载仍需设备验证。

Verified the signer's certificate, public certificate hash, identical portable and MSI payloads, and signed application startup and exit. The certificate is self-signed and not publicly trusted.

## 1.5.0

2026-12-13 · Windows x64 · 本地测试结果仅代表本次样本与环境。Local results are specific to these fixtures and this machine.

| 范围 / Area | 已验证 / Verified |
| --- | --- |
| 导航和布局 | 打开后立即翻片、目录追加与替换、同名照片、窗口缩放、连续全屏进出 3 次、信息栏与直方图边缘跟随、快捷键设置页、六张对比和联动缩放。 |
| 评分与文件 | JPG 写回与失败回滚、快速改分、未预载照片、XMP、缺失及损坏的 JPG、替换列表、AI 建议冲突、JPEG 导出限制。 |
| 复制 | Windows Shell 文件夹接收了两张 JPG、一张 ARW 及 XMP。含只读源文件。四份副本与四份源文件分别核对 SHA-256。 |
| RAW | 12 份本地测试文件均完成机内预览、全尺寸预览直方图和传感器解码。Sony α7S / α7 III，Canon 5D III / R5 / R6 II，Fujifilm X-T3 / X-T5，Nikon P1000 / D850 / Z8。Z8 无损、HE、HE★ 均解出 8280 × 5520。 |
| 色彩 | Sony α7 III Adobe RGB 预览自动识别和显式指定 Adobe RGB 结果逐像素一致。另以 Adobe RGB 配置模拟显示器，RAW 输出与显式 sRGB → Adobe RGB 转换一致。 |
| 运行库 | 在隔离测试副本模拟缺失依赖错误，核对实际加载路径。内置 OpenMP 成功处理 Z8 HE 和 HE★。 |
| 打包 | 本地 EXE 启动并打开样片后正常退出。Windows Installer 管理解包后，应用哈希与便携版一致。 |

## 连续翻片 / Playback

107 份本地 JPEG 测试文件，重复的混合尺寸素材，默认前后各 25 张，等待初始预加载后每次切换间隔约 50 ms。5 轮共 530 次，切换前目标预览已就绪 530 次。主线程调用中位数 0.52 ms，P95 为 0.82 ms。该计时不含显示器呈现、初次解码或 SD 卡冷启动。

| 清空后 / Pass | 1 | 2 | 3 | 4 | 5 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 私有内存 / MiB | 392 | 334 | 409 | 358 | 385 |
| 句柄 / Handles | 631 | 638 | 638 | 638 | 636 |
| 强制回收后存活的预览 / Tracked preview survivors | 0/26 | 0/52 | 0/78 | 0/104 | 0/130 |

旧预览的弱引用均已释放。测试不证明长时间使用、原生解码器或 GPU 资源绝无泄漏。The five passes showed no retained tracked previews. These timings measure the dispatcher call, not key-to-display latency.

## 未覆盖 / Limits

没有穷举显卡、相机固件、畸形文件、校色显示器、慢速介质或系统版本。尚未用真实付费 AI 服务、打印机或外部分享目标做端到端测试。没有在用户系统实际安装、升级或卸载 MSI。程序未签名。RAW 色调与相机或其他编辑器可能不同。移至回收站前须确认介质支持回收站并保留备份。

GPU and camera coverage is partial. Physical monitor calibration, slow cards, long soaks, paid AI endpoints, printers, OS share targets and in-place MSI install/upgrade/uninstall still need device testing. Binaries are unsigned. Keep backups.

[Sample archive](https://raw.pixls.us/) · [LibRaw HE support](https://www.libraw.org/node/2882) · [Run tests](Build.md)
