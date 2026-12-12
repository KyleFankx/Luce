$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path $PSScriptRoot)
try {
    $assets = @{}
    foreach ($line in Get-Content -LiteralPath packaging\assets.sha256) {
        if ($line -notmatch '^([A-Fa-f0-9]{64})  (windows/.+)$') { throw 'Invalid asset manifest' }
        $hash, $path = $Matches[1], $Matches[2]
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hash) { throw "Modified dependency or asset: $path" }
        $assets[$path] = $true
    }
    $files = git -c core.quotepath=false ls-files --cached
    if ($LASTEXITCODE -ne 0 -or !$files) { throw 'No tracked inputs' }
    $private = '(?i)(?:[a-z]:[\\/]+Users[\\/]+|/[U]sers/[^/]+/|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[\w]{30,}|sk-(?:proj-)?[\w-]{22,}|AIza[\w-]{30,}|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----)'
    foreach ($file in $files) {
        if ($assets.ContainsKey($file) -or $file -match '^docs/screens/(viewer|compare|ratings|preferences)\.png$') { continue }
        if ($file -notmatch '^(?:\.editorconfig|\.gitattributes|\.gitignore|VERSION|LICENSE|[\w.]+\.md|\.github/workflows/windows\.yml|(?:windows|tests|packaging|docs)/[\w./-]+\.(?:cs|ps1|xaml|xml|manifest|md|wxs|rsp|sha256))$') {
            throw "Unexpected file in project: $file"
        }
        if ([IO.File]::ReadAllText((Resolve-Path -LiteralPath $file).Path) -match $private) {
            throw "Possible personal path or secret in $file"
        }
    }
    Write-Output "Verified $($assets.Count) fixed assets and $($files.Count) tracked paths."
} finally {
    Pop-Location
}
