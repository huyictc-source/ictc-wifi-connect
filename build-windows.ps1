$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
 Write-Error "Cài .NET SDK 8 trước: https://dotnet.microsoft.com/download/dotnet/8.0"
}
dotnet run --project tests/dotnet/ProtocolTest.csproj -c Release
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
dotnet publish windows/ICTC.WifiConnect/ICTC.WifiConnect.csproj -c Release -r win-x64 --self-contained true -o artifacts/windows
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
Write-Host "Mở artifacts/windows/ICTC.WifiConnect.exe"
