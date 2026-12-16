# Test rig: puts SteamVR's settings back as they were before a test run: the newest backup in
# dist\test-rig\backup\ (or -Backup <file>) copied over steamvr.vrsettings, then checked byte for byte.
# Quits SteamVR first if it is running (it writes its settings when it exits). Safe to run yourself any time.
param([string]$Backup)
$ErrorActionPreference = 'Stop'
$settings = 'C:\Program Files (x86)\Steam\config\steamvr.vrsettings'
$repo = Split-Path (Split-Path $PSScriptRoot)
if (-not $Backup) {
	$Backup = Get-ChildItem (Join-Path $repo 'dist\test-rig\backup') -Filter 'steamvr.vrsettings.*' | Sort-Object Name | Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $Backup -or -not (Test-Path -LiteralPath $Backup)) { throw 'no backup found' }
foreach ($p in 'vrmonitor', 'vrcompositor', 'vrserver', 'vrdashboard', 'vrwebhelper', 'vrstartup') {
	Get-Process -Name $p -ErrorAction SilentlyContinue | Stop-Process -Force
}
Start-Sleep -Seconds 2
Copy-Item -LiteralPath $Backup -Destination $settings -Force
$a = (Get-FileHash -LiteralPath $Backup -Algorithm SHA256).Hash
$b = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
if ($a -ne $b) { throw "restore NOT verified: $settings differs from $Backup" }
Write-Output "restored from $Backup, verified byte-identical (SHA256 $a)"
