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
| `windows/Review` | Optional API clients, encrypted provider configuration and response parsing. |
| `windows/Native` · `Profiles` · `fonts` · `Notices` | Pinned binaries, profiles, fonts and licenses. See [third-party notices](../THIRD_PARTY.md). |
| `packaging` | Asset checks, source allowlist, WiX package and LibRaw build flags. |
| `tests` | Regression, camera fixture checks and playback stress tests. |

## Release

Change [VERSION](../VERSION) once for the assembly, manifest and installer. Update [CHANGELOG](../CHANGELOG.md) and version-specific documentation. The workflow builds on main, pull requests and manual runs. Verify artifacts and checksums before tagging the tested commit. Publish the EXE, MSI and matching checksum file as one set. The repository and its releases are private. The workflow never publishes automatically.
