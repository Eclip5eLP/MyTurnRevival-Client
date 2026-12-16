<#
.SYNOPSIS
Writes relative/path.meta|md5 for every .meta file under -Root, sorted ordinal (UTF-8, no BOM): the importer settings of a folder,
for tools\compare_lists.ps1 (e.g. before/after a change to NativeBuild.ApplyCompressionSettings).

.DESCRIPTION
  .\tools\snapshot_meta.ps1 -Root native\Assets\hotres -Out build\work\baseline\meta.win64.run2
#>
param(
    [Parameter(Mandatory = $true)][string]$Root,
    [Parameter(Mandatory = $true)][string]$Out
)
$ErrorActionPreference = 'Stop'
$rootFull = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\')
$lines = New-Object 'System.Collections.Generic.List[string]'
$md5 = [Security.Cryptography.MD5]::Create()
foreach ($f in Get-ChildItem -LiteralPath $rootFull -Recurse -File -Filter '*.meta') {
    $rel = $f.FullName.Substring($rootFull.Length + 1).Replace('\', '/')
    $hash = [BitConverter]::ToString($md5.ComputeHash([IO.File]::ReadAllBytes($f.FullName))).Replace('-', '').ToLowerInvariant()
    $lines.Add("$rel|$hash")
}
$lines.Sort([StringComparer]::Ordinal)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent ([IO.Path]::GetFullPath($Out))) | Out-Null
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Out), (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
Write-Host "$($lines.Count) .meta files -> $Out"
