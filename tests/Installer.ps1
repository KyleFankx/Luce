param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'

# Inspect the built MSI without installing it or touching an existing installation.
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase((Resolve-Path -LiteralPath $Path).Path, 0)
function Assert-LuceRow([string]$table, [string]$condition) {
    $view = $db.OpenView("SELECT * FROM $table WHERE $condition")
    $view.Execute()
    try {
        if (!$view.Fetch()) { throw "Missing MSI row in $table - $condition" }
    } finally { $view.Close() }
}

Assert-LuceRow Property "Property='WIXUI_INSTALLDIR' AND Value='INSTALLFOLDER'"
Assert-LuceRow Control "Dialog_='InstallDirDlg' AND Type='PathEdit' AND Property='WIXUI_INSTALLDIR'"
Assert-LuceRow ControlEvent "Dialog_='InstallDirDlg' AND Event='SpawnDialog' AND Argument='BrowseDlg'"
Assert-LuceRow ControlEvent "Dialog_='InstallDirDlg' AND Event='NewDialog' AND Argument='VerifyReadyDlg'"
Assert-LuceRow ControlEvent "Dialog_='ExitDialog' AND Control_='Finish' AND Event='EndDialog' AND Argument='Return'"
Assert-LuceRow ControlCondition "Dialog_='ExitDialog' AND Control_='OptionalText' AND Action='Show'"
Assert-LuceRow InstallUISequence "Action='ExitDialog' AND Sequence=-1"
Assert-LuceRow InstallUISequence "Action='UserExit' AND Sequence=-2"
Assert-LuceRow InstallUISequence "Action='FatalError' AND Sequence=-3"
Assert-LuceRow Upgrade "ActionProperty='WIX_UPGRADE_DETECTED' AND Language IS NULL"
Assert-LuceRow Registry "Name='InstallDir' AND Value='[INSTALLFOLDER]'"
Write-Output 'MSI folder selection, upgrade detection and separate success, cancel and failure dialogs passed.'
