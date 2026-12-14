<#
.SYNOPSIS
    Đóng gói ứng dụng WinForms Client (CafeManagementSystem) kèm file client-config.json
    để cài đặt/chạy trên bất kỳ máy tính Windows nào qua Internet (HTTPS).
.EXAMPLE
    .\publish-client.ps1 -ServerUrl "https://the-uit-coffee-server.onrender.com"
.EXAMPLE
    .\publish-client.ps1 -ServerUrl "https://the-uit-coffee-server.onrender.com" -SelfContained
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ServerUrl,

    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "CafeManagementSystem\CafeManagementSystem.csproj"
$outDir = Join-Path $root "dist\CafeManagementClient"
$zipPath = Join-Path $root "dist\CafeManagementClient.zip"

$normalizedUrl = $ServerUrl.Trim().TrimEnd('/')
if (-not ($normalizedUrl -match '^https?://')) {
    $normalizedUrl = "https://$normalizedUrl"
}

if (Test-Path $outDir) {
    Remove-Item -Recurse -Force $outDir
}
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Write-Host "=====================================================" -ForegroundColor Cyan
Write-Host "  DONG GOI WINFORMS CLIENT -> $normalizedUrl" -ForegroundColor Cyan
Write-Host "=====================================================" -ForegroundColor Cyan

$publishArgs = @(
    "publish", $proj,
    "-c", "Release",
    "-r", "win-x64",
    "-o", $outDir
)

if ($SelfContained) {
    Write-Host "[Mode] Self-Contained (khong can cai .NET 10 Desktop Runtime tren may dich)..." -ForegroundColor Yellow
    $publishArgs += @("--self-contained", "true", "-p:PublishSingleFile=false")
} else {
    Write-Host "[Mode] Framework-Dependent (nhe ~10MB, yeu cau may dich co .NET 10 Desktop Runtime)..." -ForegroundColor Yellow
    $publishArgs += @("--self-contained", "false")
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish that bai voi exit code $LASTEXITCODE"
}

# Ghi sẵn client-config.json trỏ tới Cloud HTTPS Server
$configObj = @{
    ServerUrl = $normalizedUrl
}
$configJson = $configObj | ConvertTo-Json -Depth 2
$configPath = Join-Path $outDir "client-config.json"
[System.IO.File]::WriteAllText($configPath, $configJson, [System.Text.UTF8Encoding]::new($false))

if (Test-Path $zipPath) {
    Remove-Item -Force $zipPath
}
Compress-Archive -Path "$outDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "HOAN TAT!" -ForegroundColor Green
Write-Host "  Thu muc : $outDir" -ForegroundColor Green
Write-Host "  File ZIP: $zipPath" -ForegroundColor Green
Write-Host "  Server  : $normalizedUrl (da luu san trong client-config.json)" -ForegroundColor Green
