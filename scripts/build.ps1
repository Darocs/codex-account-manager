[CmdletBinding()]
param([string]$Dotnet = 'dotnet', [string]$WixBin, [switch]$SkipDesktopSmoke)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$outDir = Join-Path $root 'artifacts'
$buildDir = Join-Path $outDir 'build'
$version = ([xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$msiVersion = $version.Split('-')[0]
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
function Invoke-Checked([string]$tool,[string[]]$arguments) {
    & $tool @arguments
    if ($LASTEXITCODE -ne 0) { throw "Tool failed ($LASTEXITCODE): $tool" }
}
New-Item -Type Directory -Force $buildDir | Out-Null
if (!$WixBin) {
    $WixBin = Join-Path $buildDir 'wix314'
    $zip = Join-Path $buildDir 'wix314.zip'
    if (!(Test-Path $zip)) { Invoke-WebRequest -Uri 'https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip' -OutFile $zip }
    if ((Get-FileHash $zip).Hash -ne '6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31') { throw 'WiX archive hash mismatch' }
    Expand-Archive -LiteralPath $zip -DestinationPath $WixBin -Force
}
Push-Location $root
try {
    Invoke-Checked $Dotnet @('run','--project','tests/Checks','-c','Release')
    if (!$SkipDesktopSmoke) { Invoke-Checked $Dotnet @('run','--project','tests/DesktopSmoke','-c','Release') }
    Invoke-Checked $Dotnet @('publish','src/Desktop/Desktop.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true','-p:DebugType=embedded','-o',(Join-Path $buildDir 'publish'))
    $exe = Join-Path $outDir "CodexAccountManager-$version-win-x64.exe"
    $msi = Join-Path $outDir "CodexAccountManager-$version-win-x64.msi"
    Copy-Item -LiteralPath (Join-Path $buildDir 'publish/CodexAccountManager.exe') -Destination $exe -Force
    $obj = Join-Path $buildDir 'Product.wixobj'
    Invoke-Checked (Join-Path $WixBin 'candle.exe') @('-nologo',"-dExecutable=$exe","-dVersion=$msiVersion","-dIcon=$root/assets/manager.ico",'-out',$obj,'installer/Product.wxs')
    Invoke-Checked (Join-Path $WixBin 'light.exe') @('-nologo','-sval','-spdb','-out',$msi,$obj)
    @($exe,$msi) | ForEach-Object { (Get-FileHash $_).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_) } | Set-Content -Encoding ascii (Join-Path $outDir 'SHA256SUMS.txt')
} finally { Pop-Location }
