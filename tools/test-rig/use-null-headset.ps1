# Test rig: SteamVR's null (no-headset) driver for a test run of the mod without a headset.
# Backs up steamvr.vrsettings to dist\test-rig\backup\ (time-stamped), then turns the null driver on and forces it.
# Undo with restore-steamvr.ps1 (it puts the newest backup back, byte for byte). Refuses while SteamVR or the game runs.
$ErrorActionPreference = 'Stop'
$settings = 'C:\Program Files (x86)\Steam\config\steamvr.vrsettings'
$repo = Split-Path (Split-Path $PSScriptRoot)
$backupDir = Join-Path $repo 'dist\test-rig\backup'
foreach ($p in 'vrserver', 'vrmonitor', 'vrcompositor', 'Disney Dreamlight Valley', 'ddv') {
	if (Get-Process -Name $p -ErrorAction SilentlyContinue) { throw "$p is running: not changing SteamVR's settings" }
}
New-Item -ItemType Directory -Force $backupDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $backupDir "steamvr.vrsettings.$stamp"
Copy-Item -LiteralPath $settings -Destination $backup
$json = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json -AsHashtable
if (-not $json.ContainsKey('driver_null')) { $json['driver_null'] = @{} }
$json['driver_null']['enable'] = $true
$json['steamvr']['forcedDriver'] = 'null'
$json['steamvr']['requireHmd'] = $false
$json | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $settings -Encoding utf8
Write-Output "backup: $backup"
Write-Output "null driver on (driver_null.enable, steamvr.forcedDriver = null, steamvr.requireHmd = false)"
