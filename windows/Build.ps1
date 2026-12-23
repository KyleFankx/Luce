param([string]$Out = 'dist\Luce.exe', [string]$Harness)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$winmd = "$env:windir\System32\WinMetadata"
New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null
$references = @('WindowsBase','PresentationCore','PresentationFramework','System.Printing') | ForEach-Object { "/reference:$framework\WPF\$_.dll" }
$references += @('Windows.Foundation','Windows.ApplicationModel','Windows.Storage') | ForEach-Object { "/reference:$winmd\$_.winmd" }
$references += @('System.Runtime','System.Runtime.InteropServices.WindowsRuntime','Microsoft.VisualBasic') | ForEach-Object { "/reference:$framework\$_.dll" }
$references += @('/reference:System.Xaml.dll','/reference:System.Net.Http.dll','/reference:System.Web.Extensions.dll','/reference:System.Security.dll')
$sources = @(Get-ChildItem -LiteralPath windows -Recurse -Filter '*.cs' | ForEach-Object { $_.FullName })
$flags = @('/target:winexe','/win32manifest:.build\viewer.manifest','/win32icon:windows\Assets\viewer.ico')
if ($Harness) {
    $sources += $Harness
    $flags = @('/target:exe','/main:Luce.Test','/win32manifest:.build\viewer.manifest')
}
$name = [IO.Path]::GetFileNameWithoutExtension($Out)
New-Item -ItemType Directory -Force -Path .build | Out-Null
$version = (Get-Content -LiteralPath VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected VERSION in major.minor.patch format' }
$manifest = Get-Content -LiteralPath windows\viewer.manifest -Raw
$manifest.Replace('@VERSION@', "$version.0") | Set-Content .build\viewer.manifest -Encoding UTF8
'[assembly: System.Reflection.AssemblyVersion("{0}.0")]' -f $version | Set-Content .build\Version.cs -Encoding ASCII
$sources += '.build\Version.cs'
$bundle = Join-Path (Get-Location) ".build\$name.g.resources"
$writer = [Resources.ResourceWriter]::new($bundle)
try {
    foreach ($font in (Get-ChildItem -LiteralPath windows\fonts -Filter '*.ttf')) {
        $writer.AddResource('fonts/' + $font.Name.ToLowerInvariant(), [IO.File]::OpenRead($font.FullName), $true)
    }
    foreach ($icc in (Get-ChildItem -LiteralPath windows\Profiles -Filter '*.icc')) {
        $writer.AddResource($icc.Name.ToLowerInvariant(), [IO.File]::OpenRead($icc.FullName), $true)
    }
} finally { $writer.Close() }
$resources = @(
    "/resource:$bundle,$name.g.resources"
    '/resource:LICENSE,gpl'
    '/resource:windows\fonts\harmony-LICENSE.txt,harmony'
    '/resource:windows\fonts\inter-LICENSE.txt,inter'
    '/resource:windows\Assets\cover.jpg,cover'
    '/resource:windows\Native\turbojpeg.dll,jpeg'
    '/resource:windows\Native\libraw.dll,raw'
    '/resource:windows\Native\vcomp140.dll,openmp'
    '/resource:windows\Notices\LibRaw-LICENSE.txt,raw-license'
    '/resource:windows\Notices\libjpeg-turbo-LICENSE.txt,credits'
    '/resource:windows\Notices\CC0-LICENSE.txt,cc0'
    '/resource:windows\Assets\Controls.xaml,templates'
    '/resource:windows\Assets\icons.xml,icons'
    '/resource:windows\Notices\Lucide-LICENSE.txt,license'
)
& "$framework\csc.exe" /nologo /warnaserror+ /optimize+ /unsafe+ /platform:x64 /codepage:65001 /define:TRACE "/out:$Out" @flags @resources @references @sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
