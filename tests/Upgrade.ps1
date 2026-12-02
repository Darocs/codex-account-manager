[CmdletBinding()]
param([Parameter(Mandatory)][string]$PreviousMsi,[Parameter(Mandatory)][string]$NewMsi,[Parameter(Mandatory)][string]$ExpectedExe)
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs/Codex Account Manager/CodexAccountManager.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Codex Account Manager.lnk'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Codex Account Manager.lnk'
if ((Test-Path -LiteralPath $desktopLink) -or (Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $shortcut)) { throw 'Requires a clean test account' }
function Install([string]$action,[string]$msi) {
    $file = (Resolve-Path -LiteralPath $msi).Path
    $run = Start-Process msiexec.exe -ArgumentList @($action,('"'+$file+'"'),'/qn','/norestart') -Wait -PassThru -WindowStyle Hidden
    if ($run.ExitCode -ne 0) { throw "Windows Installer returned $($run.ExitCode)" }
}
$installed = $null
try {
    Install '/i' $PreviousMsi
    $installed = $PreviousMsi
    if (!(Test-Path -LiteralPath $target)) { throw 'Previous build was not installed' }
    Install '/i' $NewMsi
    $installed = $NewMsi
    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $ExpectedExe).Hash) { throw 'Upgraded executable mismatch' }
    if (!(Test-Path -LiteralPath $shortcut)) { throw 'Missing Start menu shortcut' }
    $shell = New-Object -ComObject WScript.Shell
    $actual = $shell.CreateShortcut($shortcut).TargetPath
    if ([IO.Path]::GetFullPath($actual) -ne [IO.Path]::GetFullPath($target)) { throw 'Incorrect Start menu target' }
    if (!(Test-Path -LiteralPath $desktopLink) -or $shell.CreateShortcut($desktopLink).TargetPath -ne $target) { throw 'Incorrect desktop shortcut after upgrade' }
    foreach ($place in 'Programs','DesktopDirectory') {
        $path = Join-Path ([Environment]::GetFolderPath($place)) 'ChatGPT (CAM).lnk'
        if (!(Test-Path -LiteralPath $path)) { throw 'Missing selected-account launcher' }
        $entry = $shell.CreateShortcut($path)
        if ($entry.TargetPath -ne $target -or $entry.Arguments -ne '--open-selected') { throw 'Invalid account launcher' }
    }
    Write-Output 'PASS MSI upgrade from RC 8, manager and selected-account shortcuts'
} finally {
    if ($installed) { Install '/x' $installed }
}
if (Test-Path -LiteralPath $desktopLink) { throw 'Uninstall left the MSI desktop shortcut' }
