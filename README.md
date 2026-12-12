# Luce

**Windows x64 看图与选片工具**　·　[English](README.en.md)　·　[下载](https://github.com/KyleFankx/Luce/releases/latest)　·　[快捷键](docs/Shortcuts.md)　·　[更新记录](CHANGELOG.md)

用方向键快速看完一组连拍，放大比较相邻两帧，按数字键打星。选完后，把五星照片整沓拖到交片文件夹。

![Luce 主窗口，胶片带与右上角 RGB 直方图](docs/screens/viewer.png)

## 第一次使用

在 [Releases](https://github.com/KyleFankx/Luce/releases/latest) 登录有仓库权限的 GitHub 账号，选一种方式即可。软件界面为简体中文，目标环境为 Windows 10/11 x64 和 .NET Framework 4.8。当前没有 macOS 构建。

| 文件 | 用法 |
| --- | --- |
| `Luce.exe` | 直接运行。偏好和按需解出的编解码库保存在本机用户目录。 |
| `Luce-1.5.1-x64.msi` | 安装到当前用户的应用目录，添加开始菜单入口。可在系统设置里卸载。 |
| `SHA256SUMS.txt` | 用 PowerShell 的 `Get-FileHash .\Luce.exe` 核对下载。 |
| `Luce.cer` | 公开证书，供核对签名使用。无需安装。 |

v1.5.1 发布附件由 **KyleFankx** 自签名。Windows 默认不信任此证书，仍可能警告或阻止运行。请通过可信渠道核对文件和[证书指纹](docs/Build.md#signing)，不要关闭安全防护。私有 Release 仅供有仓库访问权限的账号下载。

1. **打开与追加**　拖入照片或文件夹。打开单张会列出同目录照片。按 `Ctrl+A` 追加指定照片，`Ctrl+Shift+A` 追加文件夹。多目录按文件夹和文件名自然排序。悬停底部路径或序号可看完整地址。
2. **快速翻片**　用 `←` / `→` 翻片，`1–5` 打星，`0` 清除。打分后停在当前照片。预加载默认前后各 25 张，在[预览设置](docs/screens/preferences.png)分别填写 0–100。可打开慢速存储自动扩展，临时提高到至少前 45、后 30 张。张数越大越占内存。
3. **比较细节**　按住 `Ctrl` 点击缩略图，最多同时查看 6 张。滚轮缩放单张，`Ctrl` 加滚轮同步缩放。`G` 显隐直方图，`Shift+G` 切换通道。`I` 查看拍摄信息。

![三张照片独立布局，分别显示直方图与缩放比例](docs/screens/compare.png)

## 评分与交片

按 **Ctrl+Shift+G** 打开星级分组。只统计当前胶片带，包括照片已有的评分。拖动一组到资源管理器即可复制，原片留在原处。遇到同名文件请保留两者，尤其要核对不同目录下同名 RAW 与 XMP 的配对。

![将当前胶片带的照片按星级分组](docs/screens/ratings.png)

- **评分会写入磁盘。** JPG 采用临时文件替换，更新元数据并保留压缩图像数据。RAW 使用同名 `.xmp`，其他格式使用完整文件名加 `.xmp`。已有旁车随组复制。重要照片请保留备份，避免同时在多个软件修改评分。
- **RAW 与色彩。** 尼康 NEF / NRW、索尼 ARW、佳能 CR2 / CR3、富士 RAF 优先显示机内预览。`Ctrl+R` 对当前照片解码原始数据，按相机白平衡输出 sRGB，再按显示器 ICC 转换。无可用预览时自动尝试解码。厂商风格和其他软件的处理结果可能不同。HDR 功能提供增益图的 SDR 色调映射预览。
- **导出与隐私。** `Ctrl+S` 手动导出同分辨率的 sRGB JPEG 副本，可调质量和大小上限，移除拍摄信息。RAW 不参加压缩导出。普通浏览在本地完成。仅主动发起 AI 审片时向所选接口发送压缩预览和审片要求。图片内容本身可能含隐私。请先确认有权发送，并使用支持图片的模型。密钥由 Windows 当前用户的 DPAPI 保护。

[编译和验证](docs/Build.md)　·　[测试范围及限制](docs/QA.md)　·　[第三方组件与字体](THIRD_PARTY.md)　·　[原创代码保留所有权利](LICENSE)
