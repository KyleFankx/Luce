# Build and test · 构建与测试

Use Windows x64 and Windows PowerShell 5.1. Luce uses the .NET Framework compiler, WPF and Windows metadata from the OS. No internet or cloud API keys are required to build the portable app. MSI packaging also needs a .NET 8 runtime and downloads the pinned, hash-verified WiX 5.0.2 and WixToolset.UI.wixext 5.0.2 archives from NuGet.

```powershell
.\packaging\Verify.ps1
.\windows\Build.ps1
.\tests\Run.ps1
.\packaging\Package.ps1
```

输出位于 `dist`，中间件和测试文件位于 `.build`。运行本地 RAW 检查时，提供带有可用机内预览的相机文件。翻片压力测试支持含至少 60 张 JPG 的目录、单张 JPG 和可解码传感器数据的单张 RAW。单张模式重复读取测试文件，RAW 模式分别报告首张时间、10 张全部就绪时间和预热后的翻片延迟。请用测试副本。测试不会上传照片。

```powershell
$raw = Get-ChildItem .\fixtures -File | Where-Object Extension -in '.nef','.nrw','.arw','.raf','.cr2','.cr3'
.\tests\Run.ps1 -RawSamples $raw.FullName
.\windows\Build.ps1 -Out .build\Playback.exe -Harness tests\Playback.cs
.\.build\Playback.exe .\fixtures
```

## Source map

| Path | Responsibility |
| --- | --- |
| `windows/Interface` | Window, commands, panels, filmstrip, zoom, comparison and preferences. UI state changes on the WPF dispatcher. |
| `windows/Library` | File enumeration, session model, serialized rating writes and stack snapshots. |
| `windows/Imaging` | Decode queue, camera previews, RAW C API, ICC, histogram, HDR gain maps and JPEG encode. |
| `windows/Updates` | Opt-in version check and release-page link. No updater executable. |
| `windows/Review` | Optional API clients, encrypted provider configuration and response parsing. |
| `windows/Native` · `Profiles` · `fonts` · `Notices` | Pinned binaries, profiles, fonts and licenses. See [third-party notices](../THIRD_PARTY.md). |
| `packaging` | Asset checks, source allowlist, WiX package and LibRaw build flags. |
| `tests` | Regression, camera fixture checks and playback stress tests. |

## Embedded RAW correction

- `RawCorrections.cs` uses the bounded TIFF reader in `RawPreview.cs` for NEFInfo (version 0100), ARW SubIFD samples, RAF raw IFD samples and DNG OpcodeList3. The DNG reader accepts centered, single-plane radial warps without tangential terms and centered radial vignette gains. See [Nikon tag definitions](https://github.com/exiftool/exiftool/blob/master/lib/Image/ExifTool/Nikon.pm), [Sony SubIFD tags](https://github.com/exiftool/exiftool/blob/master/lib/Image/ExifTool/Exif.pm), [embedded correction models](https://github.com/darktable-org/darktable/blob/master/src/iop/lens.cc) and the [DNG specification](https://helpx.adobe.com/camera-raw/digital-negative.html).
- `LensProfile.cs` validates and tabulates curves per image. `LensRenderer.cs` maps output pixels to the validated RGB24 buffer, interpolates in linear light, and writes the final BGR32 frame before histogram measurement and monitor conversion. Only this pixel loop needs the compiler's unsafe flag. No external lens database or network lookup is used.

## Signing

Only maintainer builds use the local key. The default build and GitHub Actions stay unsigned. Use the Windows SDK x64 SignTool and Windows PowerShell on the signing computer.

```powershell
.\windows\Build.ps1 -Out dist\SelfSigned\Luce.exe
.\packaging\Package.ps1 -CertificateThumbprint F221ECF3CE2C2DD1CF47DDEEEEAB9EA0269ED4E9
```

The thumbprint selects the certificate in the current user's personal store. SignTool signs with SHA-256. Packaging signs the EXE before including it in the MSI, then signs the MSI and computes the checksums. Attach the EXE, MSI, certificate, `Luce-update.p7m` and `SHA256SUMS.txt` in `dist\SelfSigned` plus corresponding source archives to the release. Never upload a private key. This certificate expires on 2029-12-13 and these test signatures have no trusted timestamp.

**KyleFankx · Luce.cer · SHA-256**

`818952D38C8AE505903DC24943564D11A72E03ABDB8D0079E758A0E5926427CC`

给试用者发送文件时，可以通过另一条可信渠道提供上面的指纹。以下命令计算签名者证书的 SHA-256，无需导入证书或更改系统信任配置。核对签名者之外，也要按 `SHA256SUMS.txt` 核对文件本身。

```powershell
$signer = (Get-AuthenticodeSignature -LiteralPath .\Luce.exe).SignerCertificate
$sha = [Security.Cryptography.SHA256]::Create()
try { [BitConverter]::ToString($sha.ComputeHash($signer.RawData)).Replace('-', '') }
finally { $sha.Dispose() }
```

## Release
Change [VERSION](../VERSION) once for the assembly, manifest and installer. Update [CHANGELOG](../CHANGELOG.md) and version-specific documentation. The workflow builds on main, pull requests and manual runs. Verify artifacts and checksums before tagging the tested commit. The workflow never publishes automatically.

## Version notifications

Use the same vMAJOR.MINOR.PATCH tag on both repositories. From 1.8.0 the client sends a single HEAD request to [Luce-Releases](https://github.com/KyleFankx/Luce-Releases/releases/latest) when checks are enabled. Only a stable tag redirect for that repository can create a notification. Clicking it opens the tag page in the browser. The user chooses when to download and install. Signed builds also include a CMS manifest of the version and both binary hashes for earlier clients that already have automatic downloads enabled.

The offline suite tests allowed and rejected redirects. To check the live endpoint separately, run the following command after the suite.

~~~powershell
.\.build\UpdateChecks.exe --live
~~~

### Interactive installation

Double-click the MSI for a Chinese per-user wizard. Change the destination on the folder page. Choose a writable folder dedicated to Luce. The wizard remembers the last successful installation path for upgrades. A successful interactive installation waits for Finish. Passive or silent deployment intentionally omits the wizard. The portable EXE needs no installation.
