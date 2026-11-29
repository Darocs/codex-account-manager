[CmdletBinding()]
param([switch]$InstallOnCleanAccount)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = ([xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$exe = (Get-Item -LiteralPath "$root/artifacts/CodexAccountManager-$version-win-x64.exe").FullName
$msi = (Get-Item -LiteralPath "$root/artifacts/CodexAccountManager-$version-win-x64.msi").FullName
$stage = Join-Path ([IO.Path]::GetTempPath()) ("cam-msi-" + [guid]::NewGuid())
function Invoke-Msi([string[]]$arguments) {
    $p = Start-Process msiexec.exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "Windows Installer failed: $($p.ExitCode)" }
}
Invoke-Msi @('/a', ('"'+$msi+'"'), '/qn', ('TARGETDIR="'+$stage+'"'), '/norestart')
$unpacked = @(Get-ChildItem -LiteralPath $stage -Filter CodexAccountManager.exe -Recurse)
if ($unpacked.Count -ne 1 -or (Get-FileHash $unpacked[0].FullName).Hash -ne (Get-FileHash $exe).Hash) { throw 'Unexpected MSI payload' }
Write-Output 'PASS MSI administrative extraction matches portable EXE'
$actualStage = (Resolve-Path -LiteralPath $stage).Path
$tempRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
if ([IO.Path]::GetDirectoryName($actualStage) -ne $tempRoot -or [IO.Path]::GetFileName($actualStage) -notmatch '^cam-msi-[0-9a-f-]{36}$') { throw 'Unexpected test directory' }
Remove-Item -LiteralPath $actualStage -Recurse -Force
if (!$InstallOnCleanAccount) { return }

$installDir = Join-Path $env:LOCALAPPDATA 'Programs/Codex Account Manager'
$dataDir = Join-Path $env:LOCALAPPDATA 'CodexAccountManager'
if ((Test-Path $installDir) -or (Test-Path $dataDir)) { throw 'Full MSI test requires a clean manager account' }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
function Invoke-Button($window, [string]$name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$name)
    $button = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
    if (!$button) { throw "Missing test button: $name" }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Test-EntryPoint([string]$path) {
    $app = Start-Process -FilePath $path -PassThru -WindowStyle Hidden
    $limit = [DateTime]::UtcNow.AddSeconds(60)
    do {
        Start-Sleep -Milliseconds 250
        $app.Refresh()
        if ($app.HasExited) { throw "Application exited during startup: $($app.ExitCode)" }
        if ([DateTime]::UtcNow -gt $limit) { throw 'Application window timeout' }
    } until ($app.MainWindowHandle -ne [IntPtr]::Zero)
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    Invoke-Button $window 'Настройки'
    Start-Sleep -Milliseconds 500
    Invoke-Button $window 'Выйти из менеджера'
    if (!$app.WaitForExit(10000) -or $app.ExitCode -ne 0) { throw 'Application failed to exit normally' }
    Write-Output 'PASS standalone WPF startup, settings and graceful exit'
}
Test-EntryPoint $exe
Invoke-Msi @('/i', ('"'+$msi+'"'), '/qn','/norestart')
try {
    $installed = Join-Path $installDir 'CodexAccountManager.exe'
    if ((Get-FileHash $installed).Hash -ne (Get-FileHash $exe).Hash) { throw 'Installed payload mismatch' }
    Test-EntryPoint $installed
} finally {
    Invoke-Msi @('/x', ('"'+$msi+'"'), '/qn','/norestart')
}
if (Test-Path (Join-Path $installDir 'CodexAccountManager.exe')) { throw 'MSI uninstall incomplete' }
Write-Output 'PASS per-user MSI install and uninstall'
