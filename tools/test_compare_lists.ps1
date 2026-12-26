# Tests for tools/compare_lists.ps1. Run: powershell -File tools\test_compare_lists.ps1
$ErrorActionPreference = 'Stop'
$tool = Join-Path $PSScriptRoot 'compare_lists.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('cmp_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$failed = 0

function Write-List([string]$Name, [string[]]$Lines) {
    $p = Join-Path $tmp $Name
    [IO.File]::WriteAllText($p, (($Lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
    return $p
}
# runs the tool in its own process: returns exit code and output
function Invoke-Compare([string]$Before, [string]$After, [switch]$SkipFirstLine) {
    $argList = @('-NoProfile', '-File', $tool, '-Before', $Before, '-After', $After)
    if ($SkipFirstLine) { $argList += '-SkipFirstLine' }
    $out = & powershell @argList 2>&1 | Out-String
    return @{ Code = $LASTEXITCODE; Out = $out }
}
function Check([string]$Name, [bool]$Ok, [string]$Detail) {
    if ($Ok) { Write-Host "ok   $Name" } else { Write-Host "FAIL $Name :: $Detail"; $script:failed++ }
}

$a = Write-List 'a' @('a.bundle|aa|10|aa', 'b.bundle|bb|20|bb')
$same = Write-List 'same' @('a.bundle|aa|10|aa', 'b.bundle|bb|20|bb')
$r = Invoke-Compare $a $same
Check 'identical lists exit 0' ($r.Code -eq 0 -and $r.Out -match 'same \(2 entries\)') "code=$($r.Code) out=$($r.Out)"

$chg = Write-List 'chg' @('a.bundle|XX|10|XX', 'b.bundle|bb|20|bb')
$r = Invoke-Compare $a $chg
Check 'changed md5 exits 1 and names the file' ($r.Code -eq 1 -and $r.Out -match 'changed a\.bundle') "code=$($r.Code) out=$($r.Out)"

$miss = Write-List 'miss' @('a.bundle|aa|10|aa')
$r = Invoke-Compare $a $miss
Check 'missing line prints only-before' ($r.Code -eq 1 -and $r.Out -match 'only-before b\.bundle') "code=$($r.Code) out=$($r.Out)"

$extra = Write-List 'extra' @('a.bundle|aa|10|aa', 'b.bundle|bb|20|bb', 'c.bundle|cc|30|cc')
$r = Invoke-Compare $a $extra
Check 'extra line prints only-after' ($r.Code -eq 1 -and $r.Out -match 'only-after c\.bundle') "code=$($r.Code) out=$($r.Out)"

$v1 = Write-List 'v1' @('3.1.0-a', 'a.bundle|aa|10|aa')
$v2 = Write-List 'v2' @('3.1.0-b', 'a.bundle|aa|10|aa')
$r = Invoke-Compare $v1 $v2
Check 'different first lines differ without -SkipFirstLine' ($r.Code -eq 1) "code=$($r.Code) out=$($r.Out)"
$r = Invoke-Compare $v1 $v2 -SkipFirstLine
Check '-SkipFirstLine ignores the version line' ($r.Code -eq 0 -and $r.Out -match 'same \(1 entries\)') "code=$($r.Code) out=$($r.Out)"

Remove-Item -Recurse -Force $tmp
if ($failed -gt 0) { Write-Host "$failed failed"; exit 1 }
Write-Host 'all passed'
exit 0
