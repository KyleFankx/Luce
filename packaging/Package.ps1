param([ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$CertificateThumbprint)
$ErrorActionPreference = 'Stop'

# Only sign on an explicit request. The private key stays in the current user's personal store.
function Set-LuceSignature([string]$Path) {
    & $signTool sign /s My /sha1 $CertificateThumbprint /fd SHA256 /d Luce $Path
    if ($LASTEXITCODE -ne 0) { throw "Signing failed: $Path" }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint -or $signature.Status -eq 'HashMismatch') {
        throw "Signature check failed: $Path"
    }
}

Push-Location -LiteralPath (Split-Path $PSScriptRoot)
try {
    $version = (Get-Content -LiteralPath VERSION -Raw).Trim()
    $output = if ($CertificateThumbprint) { 'dist\SelfSigned' } else { 'dist' }
    $exe = Get-Item -LiteralPath "$output\Luce.exe"
    if ($exe.VersionInfo.FileVersion -ne "$version.0") { throw 'Build Luce.exe from the current VERSION first.' }
    if ($CertificateThumbprint) {
        $kits = [Environment]::GetFolderPath('ProgramFilesX86')
        $signTool = Get-ChildItem -Path "$kits\Windows Kits\10\bin\*\x64\signtool.exe" |
            Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
        if (!$signTool) { throw 'Install the x64 Windows SDK signing tools.' }
        $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
        if (!$cert.HasPrivateKey -or $cert.NotAfter -lt (Get-Date)) { throw 'Missing or expired signing key.' }
        Set-LuceSignature $exe.FullName
        $publicCert = "$output\Luce.cer"
        [IO.File]::WriteAllBytes((Join-Path $PWD $publicCert), $cert.RawData)
    }
    $root = New-Item -ItemType Directory -Force -Path .build\pack
    function Expand-LuceTool([string]$name, [string]$id, [string]$hash) {
        $zip = Join-Path $root "$name.zip"
        if (!(Test-Path -LiteralPath $zip)) {
            Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/$id/5.0.2/$id.5.0.2.nupkg" -OutFile $zip
        }
        if ((Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw "$id checksum mismatch." }
        Expand-Archive -LiteralPath $zip -DestinationPath "$root\$name" -Force
    }
    Expand-LuceTool wix wix 'F30EF0C74E2A986126539C5780BE93AC24E8136EAF723B1937B26272703AE173'
    Expand-LuceTool ui wixtoolset.ui.wixext '5EF2C707614B9F70B6BBADD2D4ABCB4124EFEE215E9B16BFBC80113079A604C7'
    $ui = "$root\ui\wixext5\WixToolset.UI.wixext.dll"
    $license = (Get-Content LICENSE -Raw).Replace('\','\\').Replace('{','\{').Replace('}','\}')
    ('{\rtf1\ansi\fs18 ' + ($license -replace '\r?\n', '\par ') + '}') |
        Set-Content -LiteralPath "$root\License.rtf" -Encoding Ascii
    $msi = "$output\Luce-$version-x64.msi"
    & dotnet "$root\wix\tools\net6.0\any\wix.dll" build packaging\Luce.wxs -ext $ui -culture zh-CN -arch x64 -d "Version=$version" -d "ExePath=$($exe.FullName)" -intermediateFolder "$root\obj" -pdbtype none -o $msi
    if ($LASTEXITCODE -ne 0) { throw 'WiX build failed.' }
    $files = @($exe.FullName, $msi)
    if ($CertificateThumbprint) {
        Set-LuceSignature $msi
        # Only pre-1.8 clients read this signed manifest. Newer clients check the release tag only.
        Add-Type -AssemblyName System.Security
        $manifest = @("v$version", (Get-FileHash $exe.FullName).Hash, (Get-FileHash $msi).Hash) -join [char]10
        $content = [Security.Cryptography.Pkcs.ContentInfo]::new([Text.Encoding]::ASCII.GetBytes($manifest))
        $signed = [Security.Cryptography.Pkcs.SignedCms]::new($content)
        $signer = [Security.Cryptography.Pkcs.CmsSigner]::new($cert)
        $signer.IncludeOption = 'EndCertOnly'
        $signer.DigestAlgorithm = [Security.Cryptography.Oid]::new('2.16.840.1.101.3.4.2.1')
        $signed.ComputeSignature($signer)
        $signed.CheckSignature($true)
        $update = "$output\Luce-update.p7m"
        [IO.File]::WriteAllBytes((Join-Path $PWD $update), $signed.Encode())
        $files += @($publicCert, $update)
    }
    & .\tests\Installer.ps1 -Path $msi
    $files | ForEach-Object {
        $file = Get-FileHash -LiteralPath $_
        '{0}  {1}' -f $file.Hash.ToLowerInvariant(), (Split-Path $file.Path -Leaf)
    } | Set-Content -LiteralPath "$output\SHA256SUMS.txt" -Encoding ASCII
} finally {
    Pop-Location
}
