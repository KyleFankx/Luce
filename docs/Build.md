# Build and test · 构建与测试

Use Windows x64 and Windows PowerShell 5.1. Luce uses the .NET Framework compiler, WPF and Windows metadata from the OS. No internet or cloud API keys are required to build the portable app. MSI packaging also needs a .NET 8 runtime and downloads a pinned, hash-verified WiX 5.0.2 archive from NuGet.

```powershell
.\packaging\Verify.ps1
.\windows\Build.ps1
.\tests\Run.ps1
.\packaging\Package.ps1
```

输出位于 `dist`，中间件和测试文件位于 `.build`。运行本地 RAW 检查时，提供带有可用机内预览的相机文件。翻片压力测试需要至少 60 张可读 JPG。请用测试副本。测试不会上传照片。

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
| `windows/Updates` | Stable release resolution, signed package verification and application on normal exit. |
| `windows/Review` | Optional API clients, encrypted provider configuration and response parsing. |
| `windows/Native` · `Profiles` · `fonts` · `Notices` | Pinned binaries, profiles, fonts and licenses. See [third-party notices](../THIRD_PARTY.md). |
| `packaging` | Asset checks, source allowlist, WiX package and LibRaw build flags. |
| `tests` | Regression, camera fixture checks and playback stress tests. |

## Signing

Only maintainer builds use the local key. The default build and GitHub Actions stay unsigned. Use the Windows SDK x64 SignTool and Windows PowerShell on the signing computer.

```powershell
.\windows\Build.ps1 -Out dist\SelfSigned\Luce.exe
.\packaging\Package.ps1 -CertificateThumbprint F221ECF3CE2C2DD1CF47DDEEEEAB9EA0269ED4E9
```

The thumbprint selects the certificate in the current user's personal store. SignTool signs with SHA-256. Packaging signs the EXE before including it in the MSI, then signs the MSI and computes the checksums. Attach all five files in `dist\SelfSigned` plus corresponding source archives to the release. Never upload a private key. This certificate expires on 2029-12-13 and these test signatures have no trusted timestamp.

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

## Updates and signed package checks

Use the `vMAJOR.MINOR.PATCH` tag from VERSION on both repositories. The client follows the latest stable release on [Luce-Releases](https://github.com/KyleFankx/Luce-Releases/releases/latest). Publish the signed packages, `Luce-update.p7m` and matching source together. The CMS content binds the tag, EXE SHA-256 and MSI SHA-256 in that order, separated by LF. The client pins the signing certificate. A new key requires an explicit client migration. Forks should change the feed and pin before enabling their own update channel.

```powershell
.\windows\Build.ps1 -Out .build\UpdateChecks.exe -Harness tests\UpdateChecks.cs
.\.build\UpdateChecks.exe dist\SelfSigned
```

A portable copy needs a writable directory. It keeps the preceding EXE beside it with a `.previous` suffix. The installed copy in the per-user Programs directory uses Windows Installer with no forced restart. If a download has not finished on exit, the next launch checks again.
