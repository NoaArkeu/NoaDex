$ErrorActionPreference='Stop'
$python=Join-Path $PSScriptRoot 'runtime\python\python.exe'
if(!(Test-Path -LiteralPath $python)){throw 'Extract the entire package first.'}
$name='PKHeX Collector LAN - '+$PSScriptRoot
Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $name -Direction Inbound -Action Allow -Program $python -Protocol UDP -LocalPort 30000,40000,49152-49155 -Profile Private -RemoteAddress LocalSubnet | Out-Null
Write-Host 'LAN rule added for this package on Private networks and the local subnet only.'
Read-Host 'Press Enter to close'
