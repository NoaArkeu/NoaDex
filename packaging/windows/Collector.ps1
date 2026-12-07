param([ValidateSet('Start','Stop')][string]$Action='Start',[switch]$NoBrowser)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$stateFile=Join-Path $root 'logs\processes.json'
$dotnet=Join-Path $root 'runtime\dotnet\dotnet.exe'
$python=Join-Path $root 'runtime\python\python.exe'

function Get-OwnProcess($entry) {
    if (!$entry) { return $null }
    $process=Get-Process -Id ([int]$entry.pid) -ErrorAction SilentlyContinue
    if (!$process) { return $null }
    if ($process.Path -ne $entry.executable) { return $null }
    if ($process.StartTime.ToUniversalTime().Ticks.ToString() -ne [string]$entry.startTicks) { return $null }
    return $process
}
function Free-Port([int]$first) {
    for ($candidate=$first;$candidate -lt $first+100;$candidate++) {
        $listener=New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback,$candidate)
        try { $listener.Start();return $candidate } catch {} finally { $listener.Stop() }
    }
    throw "No free local port near $first."
}
function Process-Entry($process,$executable) {
    $process.Refresh()
    return @{pid=$process.Id;executable=$executable;startTicks=$process.StartTime.ToUniversalTime().Ticks.ToString()}
}
function Wait-Health($url,$process) {
    for($attempt=0;$attempt -lt 60;$attempt++) {
        if($process.HasExited) { throw "A service exited. Check the logs folder." }
        try { $null=Invoke-RestMethod -Uri $url -TimeoutSec 2;return } catch {}
        Start-Sleep -Milliseconds 500
    }
    throw "Startup timed out. Check the logs folder."
}

try {
    $state=$null
    if(Test-Path -LiteralPath $stateFile) { $state=Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json }
    if($Action -eq 'Stop') {
        if($state) {
            $web=Get-OwnProcess $state.web
            $lan=Get-OwnProcess $state.lan
            if($web) { try { $null=Invoke-RestMethod -Method Post -Uri ($state.url+'/api/swsh/stop') -TimeoutSec 15 } catch {} }
            # Let the service's coalesced state/log save finish before terminating its controller.
            if($lan) { Start-Sleep -Milliseconds 800 }
            foreach($process in @($web,$lan)) { if($process) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue } }
            Remove-Item -LiteralPath $stateFile -ErrorAction SilentlyContinue
        }
        Write-Host 'Collector stopped. Your data and exports are preserved.'
        exit 0
    }
    if($state -and (Get-OwnProcess $state.web) -and (Get-OwnProcess $state.lan)) {
        Write-Host ('Already running: '+$state.url)
        if(!$NoBrowser) { Start-Process $state.url }
        exit 0
    }
    if($state) { foreach($entry in @($state.web,$state.lan)) { $process=Get-OwnProcess $entry;if($process){Stop-Process -Id $process.Id} } }
    foreach($folder in @('data','exports','exports\received','logs')) { $null=New-Item -ItemType Directory -Force -Path (Join-Path $root $folder) }
    if(!(Test-Path -LiteralPath $dotnet) -or !(Test-Path -LiteralPath $python)) { throw 'Extract the entire ZIP first. Do not run START inside an archive.' }
    $webPort=Free-Port 8080
    $lanPort=Free-Port 8099
    if($webPort -eq $lanPort) { $lanPort=Free-Port ($lanPort+1) }
    $url='http://127.0.0.1:'+$webPort
    $env:ASPNETCORE_URLS=$url
    $env:PK_DATA_DIR=Join-Path $root 'data'
    $env:PK_EXPORT_DIR=Join-Path $root 'exports'
    $env:PK_RECEIVED_DIR=Join-Path $root 'exports\received'
    $env:POKELDN_DATA=Join-Path $root 'data\pokeldn'
    $env:SWSH_STATE_FILE=Join-Path $root 'data\queue-state.json'
    $env:SWSH_SERVICE_HOST='127.0.0.1'
    $env:SWSH_SERVICE_PORT=$lanPort.ToString()
    $env:LAN_SERVICE_HOST='127.0.0.1'
    $env:LAN_SERVICE_PORT=$lanPort.ToString()
    $env:LAN_IDLE_SECONDS='600'
    $env:PYTHONIOENCODING='utf-8'
    $env:PYTHONUNBUFFERED='1'
    $env:DOTNET_ROOT=Join-Path $root 'runtime\dotnet'
    $env:DOTNET_ROOT_X64=$env:DOTNET_ROOT
    $env:DOTNET_MULTILEVEL_LOOKUP='0'
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
    $lan=$null;$web=$null
    try {
        $lanId=& $python (Join-Path $root 'Launch.py') lan $stamp
        if($LASTEXITCODE -ne 0) { throw 'Could not launch the exchange controller.' }
        $lan=Get-Process -Id ([int]$lanId)
        Wait-Health ('http://127.0.0.1:'+$lanPort+'/health') $lan
        $webId=& $python (Join-Path $root 'Launch.py') web $stamp
        if($LASTEXITCODE -ne 0) { throw 'Could not launch the web service.' }
        $web=Get-Process -Id ([int]$webId)
        Wait-Health ($url+'/api/health') $web
        @{url=$url;lanPort=$lanPort;web=(Process-Entry $web $dotnet);lan=(Process-Entry $lan $python)} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $stateFile -Encoding UTF8
        Write-Host ('Ready: '+$url)
        Write-Host 'Use STOP.cmd before moving this folder. Switch exchange starts only when you click Start in the page.'
        if(!$NoBrowser) { Start-Process $url }
    } catch {
        foreach($process in @($web,$lan)) { if($process -and !$process.HasExited) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue } }
        throw
    }
} catch {
    Write-Host ('ERROR: '+$_.Exception.Message) -ForegroundColor Red
    exit 1
}
