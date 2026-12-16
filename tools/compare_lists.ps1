<#
.SYNOPSIS
Compares two list files of key|value[|...] lines (updateFiles, snapshot_meta output): proves a build change left the output the same.

.DESCRIPTION
  .\tools\compare_lists.ps1 -Before a.txt -After b.txt [-SkipFirstLine]
Exit 0 and "same (N entries)" when every key has the same fields in both; exit 1 and one line per difference
(only-before <key>, only-after <key>, changed <key>) otherwise. -SkipFirstLine ignores line 1 (the version of an updateFiles file).
#>
param(
    [Parameter(Mandatory = $true)][string]$Before,
    [Parameter(Mandatory = $true)][string]$After,
    [switch]$SkipFirstLine
)
$ErrorActionPreference = 'Stop'

function Read-List([string]$Path) {
    $lines = @([IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8))
    if ($SkipFirstLine -and $lines.Count -gt 0) { $lines = @($lines | Select-Object -Skip 1) }
    $map = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
    foreach ($l in $lines) {
        if ($l.Length -eq 0) { continue }
        $i = $l.IndexOf('|')
        if ($i -lt 0) { $map[$l] = '' } else { $map[$l.Substring(0, $i)] = $l.Substring($i + 1) }
    }
    return $map
}

$b = Read-List $Before
$a = Read-List $After
$diffs = New-Object 'System.Collections.Generic.List[string]'
foreach ($k in ($b.Keys | Sort-Object { $_ } -CaseSensitive)) {
    if (-not $a.ContainsKey($k)) { $diffs.Add("only-before $k") }
    elseif ($a[$k] -ne $b[$k]) { $diffs.Add("changed $k") }
}
foreach ($k in ($a.Keys | Sort-Object { $_ } -CaseSensitive)) {
    if (-not $b.ContainsKey($k)) { $diffs.Add("only-after $k") }
}
if ($diffs.Count -eq 0) { Write-Host "same ($($b.Count) entries)"; exit 0 }
$diffs | ForEach-Object { Write-Host $_ }
Write-Host "$($diffs.Count) differences"
exit 1
