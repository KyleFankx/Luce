# Luce · 版本记录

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
