param(
    [Parameter(Mandatory=$true)]
    [string]$Version,
    [string]$SourceRunDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if ([string]::IsNullOrWhiteSpace($SourceRunDir)) {
    $latestRun = Get-ChildItem -Path (Join-Path $root "artifacts") -Directory -Filter "run-*" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $latestRun) {
        throw "Không tìm thấy thư mục build trong artifacts\run-*. Hãy chạy build hoặc truyền -SourceRunDir."
    }
    $SourceRunDir = $latestRun.FullName
}

$winSrc = Join-Path $SourceRunDir "ICTC-WiFi-Connect-Windows-x64"
$apkSrc = Join-Path $SourceRunDir "ICTC-WiFi-Connect-Android-debug\app-debug.apk"

if (-not (Test-Path (Join-Path $winSrc "ICTC.WifiConnect.exe"))) {
    throw "Không tìm thấy ICTC.WifiConnect.exe trong $winSrc"
}
if (-not (Test-Path $apkSrc)) {
    throw "Không tìm thấy app-debug.apk trong $apkSrc"
}

$tag = if ($Version.StartsWith("v")) { $Version } else { "v$Version" }
$releaseDir = Join-Path $root "releases\$tag"
$winDest = Join-Path $releaseDir "Windows\ICTC-WiFi-Connect"
$androidDest = Join-Path $releaseDir "Android"

if (Test-Path $releaseDir) { Remove-Item -Recurse -Force $releaseDir }
New-Item -ItemType Directory -Force -Path $winDest | Out-Null
New-Item -ItemType Directory -Force -Path $androidDest | Out-Null

# 1. Copy Windows portable package
Copy-Item -Path (Join-Path $winSrc "*") -Destination $winDest -Recurse -Force

# 2. Copy Android APK with clear versioned filename
$apkName = "ICTC-WiFi-Connect-$tag-Android.apk"
$apkDest = Join-Path $androidDest $apkName
Copy-Item -Path $apkSrc -Destination $apkDest -Force

# 3. Create portable Windows ZIP for sharing
$zipName = "ICTC-WiFi-Connect-$tag-Windows-x64.zip"
$zipPath = Join-Path $releaseDir $zipName
Compress-Archive -Path (Join-Path $winDest "*") -DestinationPath $zipPath -Force

# 4. Create 1-click Windows local installer script (no admin required)
$installerPath = Join-Path $releaseDir "CAI_DAT_WINDOWS.bat"
$installerContent = @"
@echo off
chcp 65001 >nul
echo ========================================================
echo   CAI DAT ICTC WIFI CONNECT ($tag) CHO WINDOWS
echo ========================================================
set "INSTALL_DIR=%LOCALAPPDATA%\ICTC-WiFi-Connect"
echo.
echo [1/3] Dang sao chep chuong trinh vao: %INSTALL_DIR%
if not exist "%INSTALL_DIR%" mkdir "%INSTALL_DIR%"
xcopy /E /I /Y "%~dp0Windows\ICTC-WiFi-Connect\*" "%INSTALL_DIR%\" >nul
if errorlevel 1 (
  echo LOI: Khong sao chep duoc tep. Hay dong ICTC.WifiConnect neu dang chay roi thu lai.
  pause
  exit /b 1
)
echo [2/3] Dang tao bieu tuong (Shortcut) tren Desktop va Start Menu...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "`$ws = New-Object -ComObject WScript.Shell; " ^
  "`$desk = [Environment]::GetFolderPath('Desktop'); " ^
  "`$s1 = `$ws.CreateShortcut((Join-Path `$desk 'ICTC WiFi Connect Pro.lnk')); " ^
  "`$s1.TargetPath = '%INSTALL_DIR%\ICTC.WifiConnect.exe'; " ^
  "`$s1.WorkingDirectory = '%INSTALL_DIR%'; " ^
  "`$s1.IconLocation = '%INSTALL_DIR%\ICTC.WifiConnect.exe,0'; " ^
  "`$s1.Save(); " ^
  "`$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'ICTC WiFi Connect Pro.lnk'; " ^
  "`$s2 = `$ws.CreateShortcut(`$start); " ^
  "`$s2.TargetPath = '%INSTALL_DIR%\ICTC.WifiConnect.exe'; " ^
  "`$s2.WorkingDirectory = '%INSTALL_DIR%'; " ^
  "`$s2.IconLocation = '%INSTALL_DIR%\ICTC.WifiConnect.exe,0'; " ^
  "`$s2.Save()"
echo [3/3] Hoan tat cai dat!
echo.
echo Ban co the mo ung dung tu Desktop: "ICTC WiFi Connect Pro"
echo Hoac tu thu muc: %INSTALL_DIR%
pause
"@
Set-Content -Path $installerPath -Value $installerContent -Encoding ASCII

# 5. Generate SHA256SUMS.txt
$hashZip = (Get-FileHash -Algorithm SHA256 -Path $zipPath).Hash.ToLowerInvariant()
$hashApk = (Get-FileHash -Algorithm SHA256 -Path $apkDest).Hash.ToLowerInvariant()
$hashExe = (Get-FileHash -Algorithm SHA256 -Path (Join-Path $winDest "ICTC.WifiConnect.exe")).Hash.ToLowerInvariant()
$sums = @(
    "$hashZip  $zipName"
    "$hashApk  Android/$apkName"
    "$hashExe  Windows/ICTC-WiFi-Connect/ICTC.WifiConnect.exe"
)
Set-Content -Path (Join-Path $releaseDir "SHA256SUMS.txt") -Value $sums -Encoding UTF8

# 6. Update releases/LATEST.txt pointer
Set-Content -Path (Join-Path $root "releases\LATEST.txt") -Value "Phiên bản mới nhất: $tag`nThư mục: releases\$tag`nNgày đóng gói: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -Encoding UTF8

Write-Output "DONE: Packaged $tag into $releaseDir"
Get-ChildItem -Path $releaseDir | Select-Object Name, Length
