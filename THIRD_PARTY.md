# Third-party notices · 第三方组件

Luce's original code is licensed under GPL-3.0-only. The components below retain their own licenses. Full open-source and font notices travel with the program under **设置 → 关于**. Select a component for its terms and source. Do not distribute extracted fonts or Microsoft runtime libraries on their own.

| Component | Purpose and terms | Source |
| --- | --- | --- |
| LibRaw 0.23 snapshot 202611 | RAW development, [LGPL 2.1 and notices](windows/Notices/LibRaw-LICENSE.txt) | [Unmodified source](https://github.com/LibRaw/LibRaw/tree/c0775147f3f6b8f5d92b62daec04f195c227740b) · [archive](https://github.com/LibRaw/LibRaw/archive/c0775147f3f6b8f5d92b62daec04f195c227740b.zip) |
| libjpeg-turbo 3.2.1 | [IJG and modified BSD](windows/Notices/libjpeg-turbo-LICENSE.txt). This software is based in part on the work of the Independent JPEG Group. | [Upstream](https://github.com/libjpeg-turbo/libjpeg-turbo/releases/tag/3.2.1) |
| Compact ICC Profiles | Color conversion, [CC0](windows/Notices/CC0-LICENSE.txt) | [Profiles](https://github.com/saucecontrol/Compact-ICC-Profiles/tree/bdd8466) |
| Lucide | Vector icons, [ISC and MIT](windows/Notices/Lucide-LICENSE.txt) | [Upstream](https://lucide.dev/) |
| HarmonyOS Sans SC | Unmodified Regular and Medium, [HarmonyOS Sans Fonts License Agreement](windows/fonts/harmony-LICENSE.txt). Copyright 2021 Huawei Device Co., Ltd. | [Huawei](https://developer.huawei.com/consumer/cn/design/harmonyos-fonts/) |
| Inter | Unmodified Regular, Medium and SemiBold, [SIL OFL 1.1](windows/fonts/inter-LICENSE.txt) | [The Inter Project](https://github.com/rsms/inter) |
| Microsoft Visual C++ OpenMP | Unmodified x64 runtime 14.51.36231.0, © Microsoft Corporation. Bundled as a fallback under the applicable Visual Studio terms. | [Redistribution terms](https://learn.microsoft.com/en-us/visualstudio/releases/2026/redistribution) |

For 1.8.1 we selected the upstream LGPL 2.1 option. The matching unmodified LibRaw and libjpeg-turbo sources accompany the [release](https://github.com/KyleFankx/Luce/releases/tag/v1.8.1). You may rebuild or relink Luce with a modified library and debug those changes. From its source root, create `bin`, `lib` and `object`, copy [libraw.rsp](packaging/libraw.rsp) there, then run `cl.exe @libraw.rsp` in an x64 MSVC developer prompt. Luce calls the C API. A rebuild can change the binary hash. Verify provenance before updating the pinned hash, cache filename and [asset checksums](packaging/assets.sha256).

HarmonyOS Sans SC 保持原始字体文件，随应用捆绑，关于页保留名称、版权声明和协议。Inter 保留原始授权。微软运行组件按 Visual Studio 的再分发条款随软件提供。对外分发者需确认自身的微软许可资格。欢迎页伞影为项目生成的配图，截图使用该配图的三个画面和示例路径。相机测试样片不随软件或源码分发。

Installer · [WiX Toolset 5.0.2](https://www.nuget.org/packages/wix/5.0.2) and [WiX UI 5.0.2](https://www.nuget.org/packages/WixToolset.UI.wixext/5.0.2) supply the MSI build tools and standard installation dialogs. © .NET Foundation and contributors. [MS-RL](https://licenses.nuget.org/MS-RL) · [Corresponding sources](https://github.com/wixtoolset/wix/tree/aa65968c419420d32e3e1b647aea0082f5ca5b78). The portable app does not require WiX.
