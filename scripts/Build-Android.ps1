param(
    [Parameter(Mandatory=$true)][string]$Assemblies,
    [Parameter(Mandatory=$true)][string]$Seed,
    [Parameter(Mandatory=$true)][string]$AndroidSdk,
    [Parameter(Mandatory=$true)][string]$JavaSdk,
    [string]$Python = 'python3.12',
    [string]$DotNet = 'dotnet',
    [string]$Gradle = 'gradle'
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$env:JAVA_HOME = $JavaSdk
Push-Location $taskRoot
try {
    & $Python scripts/prepare_android.py --assemblies $Assemblies --seed $Seed
    if ($LASTEXITCODE -ne 0) { throw 'Asset preparation failed' }
    $sdkPath = (Resolve-Path $AndroidSdk).Path.Replace('\','/')
    [IO.File]::WriteAllText((Join-Path $taskRoot 'android/PythonHost/local.properties'), "sdk.dir=$sdkPath`n")
    & $Gradle -p android/PythonHost :host:assembleDebug "-PnoadexBuildPython=$Python" --console=plain
    if ($LASTEXITCODE -ne 0) { throw 'Python Android runtime build failed' }
    & $DotNet build android/NoaDex.Android/NoaDex.Android.csproj -c Debug "-p:AndroidSdkDirectory=$AndroidSdk" "-p:JavaSdkDirectory=$JavaSdk"
    if ($LASTEXITCODE -ne 0) { throw '.NET Android build failed' }
    Write-Output 'APK: android/NoaDex.Android/bin/Debug/net10.0-android/io.noa.noadex-Signed.apk'
} finally { Pop-Location }
