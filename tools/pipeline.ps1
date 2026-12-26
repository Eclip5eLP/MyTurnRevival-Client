<#
.SYNOPSIS
Runs one pipeline step (native/Assets/Editor/Pipeline/*.cs) in a hidden Unity batch run of the native/ project.

.DESCRIPTION
  .\tools\pipeline.ps1 fetch                              download the original APKs -> build\original\
  .\tools\pipeline.ps1 unpack [-raw] [-extracted]         unzip the APKs, dump their configs      (no flag = both)
  .\tools\pipeline.ps1 rip                                AssetRipper export -> build\work\rip
  .\tools\pipeline.ps1 ripextra                           rip the extra pictures of the older APKs
  .\tools\pipeline.ps1 fmod -package <path>               install FMOD for Unity from its .unitypackage (Asset Store / fmod.com)
  .\tools\pipeline.ps1 import                             import the rip into native\ (also: native_build.ps1 -Import)
  .\tools\pipeline.ps1 own                                only our own skins, boards, pictures and config tables (content\) into native\
  .\tools\pipeline.ps1 fastupdate -version 3.1.0-<n>      config-only update of the built content (-dryRun lists only)
  .\tools\pipeline.ps1 containers | sprites | layout      regenerate native\OriginalAssetPaths.json / SpriteSheets.json / Global21Layout.json
  .\tools\pipeline.ps1 voices [-report]                   English hero voices
  .\tools\pipeline.ps1 fonts                              zero-width glyphs for the name badges
Everything after the step name is passed to Unity as it is (-name value / -flag, read by Pipe.Arg / Pipe.Flag).
Close the Unity editor first: a project cannot be open twice. Log: build\work\logs\unity_<step>.log.
#>
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('fetch', 'unpack', 'rip', 'ripextra', 'fmod', 'import', 'own', 'fastupdate', 'containers', 'sprites', 'layout', 'voices', 'fonts', 'check')]
    [string]$Step,
    [string]$Unity = $(if ($env:UNITY_EXE) { $env:UNITY_EXE } else { 'D:\Application\Unity\6000.3.30f1\Editor\Unity.exe' }),
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Rest
)
$ErrorActionPreference = 'Stop'
$methods = @{
    fetch = 'Apks.Fetch'; unpack = 'Unpack.Run'; rip = 'AssetRipperRun.Run'; ripextra = 'RipExtra.Run'; fmod = 'FmodSetup.Run'
    import = 'Import.Run'; own = 'Import.ImportOwn'; fastupdate = 'FastUpdate.Run'; containers = 'AssetContainers.Run'; sprites = 'SpriteSheets.Run'
    layout = 'Global21Layout.Run'; voices = 'VoiceEn.Run'; fonts = 'Fonts.Run'; check = 'CfgPatch.Check'
}
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'build\work\logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs "unity_$Step.log"
if (Test-Path $log) { Remove-Item $log }
$all = @('-batchmode', '-nographics', '-quit', '-projectPath', (Join-Path $root 'native'), '-executeMethod', "Revival.Pipeline.$($methods[$Step])", '-logFile', $log) + $Rest
$quoted = ($all | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
Write-Host "unity $quoted"
# fmod and import (re)create code the game assembly needs (FMOD, native/Assets/Game/Generated). While that is missing, Unity batch mode
# stops at the compile errors of Game.asmdef and never runs the step: so Game is switched off (a define constraint that is never
# set) for the run and switched on again afterwards.
$asmdef = Join-Path $root 'native\Assets\Game\Game.asmdef'
$asmdefText = $null
if ($Step -in @('fmod', 'import') -and (Test-Path $asmdef)) {
    $asmdefText = [IO.File]::ReadAllText($asmdef)
    if ($asmdefText -match '"defineConstraints":\s*\[\s*\]') {
        [IO.File]::WriteAllText($asmdef, ($asmdefText -replace '"defineConstraints":\s*\[\s*\]', '"defineConstraints": ["REVIVAL_PIPELINE_ONLY"]'))
    } else { $asmdefText = $null }
}
try {
    $p = Start-Process -FilePath $Unity -ArgumentList $quoted -PassThru -Wait -WindowStyle Hidden
    if ($Step -eq 'fmod' -and $p.ExitCode -eq 0) {
        # second run: FMODUnity is compiled now; let the Editor migrate and save the FMOD settings (FmodSetup.Finish)
        $log2 = Join-Path $logs 'unity_fmod_finish.log'
        $q2 = '-batchmode -nographics -quit -projectPath "' + (Join-Path $root 'native') + '" -executeMethod Revival.Pipeline.FmodSetup.Finish -logFile "' + $log2 + '"'
        $p = Start-Process -FilePath $Unity -ArgumentList $q2 -PassThru -Wait -WindowStyle Hidden
        if (Test-Path $log2) { Get-Content $log2 | Where-Object { $_ -match '\[Pipeline|error CS|Exception' } | Select-Object -Last 10 }
    }
} finally {
    if ($null -ne $asmdefText) { [IO.File]::WriteAllText($asmdef, $asmdefText) }
}
if (Test-Path $log) { Get-Content $log | Where-Object { $_ -match '\[Pipeline|error CS|Exception' } | Select-Object -Last 40 }
if ($p.ExitCode -ne 0) { Write-Error "step '$Step' failed (exit $($p.ExitCode)), see $log"; exit $p.ExitCode }
