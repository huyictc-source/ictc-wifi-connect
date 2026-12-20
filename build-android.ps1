$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (-not (Get-Command gradle -ErrorAction SilentlyContinue)) {
 Write-Error "Cài Gradle 8.9, JDK 17 và Android SDK 35 hoặc sử dụng GitHub Actions."
}
gradle --project-dir android assembleDebug lintDebug
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
Write-Host "APK: android/app/build/outputs/apk/debug/app-debug.apk"
