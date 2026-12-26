<#
.SYNOPSIS
Starts the local test server (server\, Node.js) with this checkout's folders (build\...), so the server code stays upstream's.
First time: cd server; npm ci
Variables that are already set are kept.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$cfg = Get-Content (Join-Path $root 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$defaults = @{
    MT_CFG_DIR     = Join-Path $root 'build\extracted\2.1\cfg\TextAsset'
    MT_DATA_DIR    = Join-Path $root 'build\server-data'
    MT_CDN_ROOT    = Join-Path $root (Join-Path $cfg.nativeCdn.root 'Android')
    MT_RES_URL     = $cfg.cdn.nativeUrl
    MT_RES_VERSION = (Get-Content (Join-Path $root 'content\res_version.txt') -Raw).Trim()
}
foreach ($name in $defaults.Keys) {
    if (-not [Environment]::GetEnvironmentVariable($name)) { [Environment]::SetEnvironmentVariable($name, $defaults[$name]) }
}
Set-Location (Join-Path $root 'server')
npm start
