<#
.SYNOPSIS
Build the native client for every platform in one go: the same project and sources, one output set per platform.

.DESCRIPTION
  .\tools\native_build.ps1 -Version 3.1.0-r1                      content (Game.dll, bundles, ...) for all platforms
  .\tools\native_build.ps1 -Version 3.1.0-r1 -Shell -Dev          + the apps (exe/apk; only when the shell changed)
  .\tools\native_build.ps1 -Import -Version ...                   re-import the rip first

Steps (each a hidden Unity batch run of the native/ project, log in build/work/logs/unity_<step>_<platform>.log):
  -Import   Revival.Pipeline.Import.Run (an editor class cannot start a Unity process for its own project, hence this script)
  -Shell    NativeBuild.BuildShell per platform -> build/native/shell/<Platform>/: HybridCLR's AOT strip, the content
            (as below, against this shell's AOT assemblies) and the app with a snapshot of it (the base bundles + code)
  content   NativeBuild.BuildContent per platform -> build/native/cdn/<Platform>/ (without -Shell): what the
            in-app updater (the original CheckDownloadMgr / DownloadMgr) downloads, Assetbundles/Android + updateFiles

Per-platform settings (the server address and dev CDN as each platform sees them) default to config.json in the repo
root (cdn.nativeUrl / cdn.androidNativeUrl, server.nativeUrl / server.androidNativeUrl); -Server/-Cdn override them
for every platform (e.g. a release build pointing at your own CDN/server).

.PARAMETER Version
Content version, e.g. 3.1.0-r1.
.PARAMETER Platforms
Comma list of win64, android (default: both).
.PARAMETER Import
Re-import the rip first.
.PARAMETER Shell
Also build the apps (exe/apk).
.PARAMETER Dev
Development shells (log console, debuggable).
.PARAMETER Server
Usercenter URL for every platform (default: config.json server.nativeUrl/androidNativeUrl).
.PARAMETER Cdn
CDN URL baked into every shell (default: config.json cdn.nativeUrl/androidNativeUrl).
.PARAMETER Package
App id (default com.eclip5e.myturn.port; com.eclip5e.myturn = the live APK id, then also -Sign).
.PARAMETER Sign
Sign the APK with the live APK release key (an update of it).
.PARAMETER Unity
Path of Unity.exe (default: $env:UNITY_EXE, else the 6000.3.30f1 install).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string[]]$Platforms = @('win64', 'android'),
    [switch]$Import,
    [switch]$Shell,
    [switch]$Dev,
    [string]$Server,
    [string]$Cdn,
    [string]$Package,
    [switch]$Sign,
    [string]$Unity = $(if ($env:UNITY_EXE) { $env:UNITY_EXE } else { 'D:\Application\Unity\6000.3.30f1\Editor\Unity.exe' })
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot

function Fail([string]$Message) {
    [Console]::Error.WriteLine($Message)
    exit 1
}

# Repo-root config.json (deployment URLs); $null when missing/unreadable, so the fallbacks below apply.
function Read-Config {
    try { return (Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Root 'config.json')) | ConvertFrom-Json }
    catch { return $null }
}
$Config = Read-Config

function Get-Cfg([string[]]$Keys) {
    $cur = $Config
    foreach ($k in $Keys) {
        if ($null -eq $cur -or $cur -isnot [System.Management.Automation.PSCustomObject]) { return $null }
        $prop = $cur.PSObject.Properties[$k]
        if ($null -eq $prop) { return $null }
        $cur = $prop.Value
    }
    return $cur
}

function Get-CfgOr([string[]]$Keys, [string]$Default) {
    $v = Get-Cfg $Keys
    if ($v) { return [string]$v }
    return $Default
}

# name: Unity -buildTarget, game server for the content, CDN baked into the shell
$PlatformTable = [ordered]@{
    'win64'   = @{ Target = 'Win64';   # runtime -cdn still overrides the baked URL
                   Server = (Get-CfgOr @('server', 'nativeUrl') 'http://127.0.0.1:10819')
                   Cdn    = (Get-CfgOr @('cdn', 'nativeUrl') 'http://127.0.0.1:10824/native/') }
    'android' = @{ Target = 'Android'; # emulator: 10.0.2.2 = this PC
                   Server = (Get-CfgOr @('server', 'androidNativeUrl') 'http://10.0.2.2:10819')
                   Cdn    = (Get-CfgOr @('cdn', 'androidNativeUrl') 'http://10.0.2.2:10824/native/') }
}

# one command line string for Start-Process (Windows quoting rules)
function Join-Arguments([string[]]$Items) {
    $parts = foreach ($a in $Items) {
        if ($a -eq '' -or $a -match '[\s"]') {
            '"' + (($a -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"'
        } else { $a }
    }
    return ($parts -join ' ')
}

function Invoke-Unity([string]$Step, [string]$Target, [string[]]$UnityArgs) {
    $name = if ($Target) { "unity_${Step}_$($Target.ToLower()).log" } else { "unity_${Step}.log" }
    $log = Join-Path $Root "build\work\logs\$name"
    New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    $all = @('-batchmode', '-quit', '-nographics', '-projectPath', (Join-Path $Root 'native'))
    if ($Target) { $all += @('-buildTarget', $Target) }
    $all += @('-logFile', $log)
    $all += $UnityArgs
    $t = Get-Date
    $p = Start-Process -FilePath $Unity -ArgumentList (Join-Arguments $all) -PassThru -WindowStyle Hidden
    $null = $p.Handle          # keeps the process handle, so ExitCode is available after the exit
    $p.WaitForExit()
    $rc = $p.ExitCode
    $text = ''
    if (Test-Path -LiteralPath $log) { $text = Get-Content -Raw -Encoding UTF8 -LiteralPath $log }
    $lines = $text -split "`r?`n"
    $errors = @($lines | Where-Object { $_ -match 'error CS\d+' } | ForEach-Object { $_.TrimEnd() } | Sort-Object -Unique)
    # every per-step timing (BuildTimer), then the last lines of the build's own summary
    @($lines | Where-Object { $_.Contains('[NativeBuild][time]') }) | ForEach-Object { Write-Host ('    ' + $_.Trim()) }
    @($lines | Where-Object { $_.Contains('[NativeBuild]') -and -not $_.Contains('[NativeBuild][time]') } | Select-Object -Last 3) | ForEach-Object { Write-Host ('    ' + $_.Trim()) }
    if ($rc -ne 0 -or $errors.Count -gt 0) {
        $errors | Select-Object -First 20 | ForEach-Object { Write-Host ('    ' + $_) }
        Fail "$Step for $Target failed (exit $rc), see $log"
    }
    $label = if ($Target) { "$Step $Target" } else { $Step }
    Write-Host ('  {0}: ok ({1:0} s)' -f $label, ((Get-Date) - $t).TotalSeconds)
}

$AndroidPlayer = Join-Path (Split-Path -Parent $Unity) 'Data\PlaybackEngines\AndroidPlayer'
$MainRepo = Join-Path (Split-Path -Parent $Root) 'MyTurnRevival'

# The live APK's key, found as the live client build finds it (MyTurnRevival/client/build.py): MT_KEYSTORE, else the
# path in MyTurnRevival/client/keys/release_keystore.txt; password in <keystore>.password (MT_KEYSTORE_PASS_FILE).
function Get-ReleaseKeystore {
    $local = Join-Path $MainRepo 'client\keys\release_keystore.txt'
    $ks = $env:MT_KEYSTORE
    if (-not $ks) { $ks = if (Test-Path -LiteralPath $local) { (Get-Content -Raw -Encoding UTF8 -LiteralPath $local).Trim() } else { '' } }
    $pw = $env:MT_KEYSTORE_PASS_FILE
    if (-not $pw) { $pw = "$ks.password" }
    if (-not $ks -or -not (Test-Path -LiteralPath $ks -PathType Leaf) -or -not (Test-Path -LiteralPath $pw -PathType Leaf)) {
        Fail "release keystore or its password file missing: $ks"
    }
    $alias = if ($env:MT_KEY_ALIAS) { $env:MT_KEY_ALIAS } else { 'myturn' }
    return @{ Keystore = $ks; Alias = $alias; PasswordFile = $pw }
}

# Re-sign the APK Unity built (debug key) with the live APK's key, so it installs as an update of the live APK.
function Sign-Apk([string]$Apk) {
    $key = Get-ReleaseKeystore
    $tools = Get-ChildItem -LiteralPath (Join-Path $AndroidPlayer 'SDK\build-tools') -Directory | Sort-Object Name | Select-Object -Last 1
    $java = Join-Path $AndroidPlayer 'OpenJDK\bin\java.exe'
    $base = @('-jar', (Join-Path $tools.FullName 'lib\apksigner.jar'))
    # the password is read from its file by apksigner: it never appears on a command line
    & $java @base sign --ks $key.Keystore --ks-key-alias $key.Alias --ks-pass "file:$($key.PasswordFile)" $Apk
    if ($LASTEXITCODE -ne 0) { Fail "apksigner sign failed (exit $LASTEXITCODE)" }
    $out = & $java @base verify --print-certs $Apk
    if ($LASTEXITCODE -ne 0) { Fail "apksigner verify failed (exit $LASTEXITCODE)" }
    $dn = @($out | Where-Object { $_ -match 'DN:' }) | Select-Object -First 1
    Write-Host ('    ' + $(if ($dn) { $dn } else { 'signed' }))
}

$plats = @($Platforms | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($p in $plats) {
    if (-not $PlatformTable.Contains($p)) { Fail "unknown platform $p" }
}

if ($Import) {
    Write-Host 'import'
    # through pipeline.ps1: it switches Game.asmdef off while the import regenerates the code Game needs
    & (Join-Path $PSScriptRoot 'pipeline.ps1') import -Unity $Unity
    if ($LASTEXITCODE -ne 0) { Fail "import failed (exit $LASTEXITCODE), see build\work\logs\unity_import.log" }
}
foreach ($p in $plats) {
    # (PowerShell variables are case-insensitive: these must not be named like the -Server / -Cdn parameters)
    $target = $PlatformTable[$p].Target
    $defaultServer = $PlatformTable[$p].Server
    $defaultCdn = $PlatformTable[$p].Cdn
    Write-Host $p
    if ($Shell) {
        # the shell build also builds the content it ships a snapshot of (against its own AOT assemblies)
        $gameServer = if ($Server) { $Server } else { $defaultServer }
        $args2 = @('-executeMethod', 'NativeBuild.BuildShell', '-contentVersion', $Version, '-gameServer', $gameServer)
        $bakedCdn = if ($Cdn) { $Cdn } else { $defaultCdn }
        if ($bakedCdn) { $args2 += @('-cdn', $bakedCdn) }
        if ($Dev) { $args2 += '-development' }
        if ($Package) { $args2 += @('-package', $Package) }
        Invoke-Unity 'shell' $target $args2
        if ($Sign -and $target -eq 'Android') {
            Sign-Apk (Join-Path $Root 'build\native\shell\Android\MyTurnRevival.apk')
        }
    }
    else {
        $gameServer = if ($Server) { $Server } else { $defaultServer }
        Invoke-Unity 'content' $target @('-executeMethod', 'NativeBuild.BuildContent', '-contentVersion', $Version, '-gameServer', $gameServer)
    }
}
Write-Host ('done: build/native/cdn/<Platform>/' + $(if ($Shell) { ' + build/native/shell/<Platform>/' } else { '' }))
