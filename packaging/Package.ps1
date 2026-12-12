$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path $PSScriptRoot)
try {
    $version = (Get-Content -LiteralPath VERSION -Raw).Trim()
    $exe = Get-Item -LiteralPath 'dist\Luce.exe'
    if ($exe.VersionInfo.FileVersion -ne "$version.0") { throw 'Build Luce.exe from the current VERSION first.' }
    $root = New-Item -ItemType Directory -Force -Path .build\pack
    $zip = Join-Path $root 'wix.zip'
    $hash = 'F30EF0C74E2A986126539C5780BE93AC24E8136EAF723B1937B26272703AE173'
    if (!(Test-Path -LiteralPath $zip)) {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/wix/5.0.2/wix.5.0.2.nupkg' -OutFile $zip
    }
    if ((Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw 'WiX package checksum mismatch.' }
    Expand-Archive -LiteralPath $zip -DestinationPath "$root\wix" -Force
    $msi = "dist\Luce-$version-x64.msi"
    & dotnet "$root\wix\tools\net6.0\any\wix.dll" build packaging\Luce.wxs -arch x64 -d "Version=$version" -intermediateFolder "$root\obj" -pdbtype none -o $msi
    if ($LASTEXITCODE -ne 0) { throw 'WiX build failed.' }
    @($exe.FullName, $msi) | ForEach-Object {
        $file = Get-FileHash -LiteralPath $_
        '{0}  {1}' -f $file.Hash.ToLowerInvariant(), (Split-Path $file.Path -Leaf)
    } | Set-Content -LiteralPath 'dist\SHA256SUMS.txt' -Encoding ASCII
} finally {
    Pop-Location
}
