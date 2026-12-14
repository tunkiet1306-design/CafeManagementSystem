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

# Ghi kèm file hướng dẫn chạy cho người nhận (giảng viên / thành viên nhóm)
$runtimeNote = if ($SelfContained) {
    "- KHÔNG CẦN cài đặt thêm .NET Runtime hay SQL Server (đã đóng gói sẵn bên trong)."
} else {
    "- Yêu cầu máy đã cài sẵn .NET 10 Desktop Runtime (tải tại https://dotnet.microsoft.com)."
}

$readmeText = @"
====================================================================
  THE UIT COFFEE — HƯỚNG DẪN CHẠY ỨNG DỤNG (WINFORMS CLIENT)
====================================================================

1. YÊU CẦU HỆ THỐNG
- Máy tính Windows 10 / Windows 11 (64-bit) có kết nối Internet.
$runtimeNote
- Địa chỉ Cloud Server đã được cấu hình sẵn trong file client-config.json:
  $normalizedUrl

2. CÁCH MỞ ỨNG DỤNG (3 BƯỚC)
Bước 1: Giải nén TOÀN BỘ file .zip này ra một thư mục riêng (không chạy trực tiếp bên trong file zip).
Bước 2: Bấm đúp vào file: CafeManagementSystem.exe
        * Lưu ý: Nếu Windows Defender SmartScreen hiện cảnh báo "Windows protected your PC",
          bấm "More info" -> bấm "Run anyway" (do file .exe đồ án chưa mua chữ ký số thương mại).
Bước 3: Tại màn hình Đăng nhập, bấm nút "Kiểm tra" (góc dưới bên trái) để thấy báo
        "● Cloud HTTPS Online", sau đó chọn phân hệ máy trạm và đăng nhập.

3. TÀI KHOẢN DÙNG THỬ (3 PHÂN HỆ MÁY TRẠM)
- Client 1 - Khách hàng (Chọn bàn, đặt món, thanh toán VietQR):
    Tài khoản : 0912345678   (hoặc 0987654321)
    Mật khẩu  : 123456
    * Hoặc bấm "Đăng ký tài khoản" để tự tạo tài khoản mới bằng mã OTP gửi về Email thật.

- Client 2 - Quản lý & Thu ngân (Sơ đồ bàn, duyệt đơn, tính tiền, báo cáo, quản trị):
    Quản lý   : admin   / 123456  (toàn quyền + tab Quản trị & Báo cáo)
    Thu ngân  : thungan / 123456  (nghiệp vụ quầy & thanh toán)

- Client 3 - Pha chế KDS (Hàng đợi đơn FIFO, báo hoàn thành):
    Pha chế   : barista / 123456

4. KỊCH BẢN DEMO NHANH (CÓ THỂ MỞ CÙNG LÚC TRÊN 1 HOẶC NHIỀU MÁY QUA INTERNET)
1) Mở Client 1 (Khách hàng): Đăng nhập 0912345678 -> chọn 1 bàn trống -> chọn món & topping -> bấm "GỬI ĐƠN ĐẶT MÓN".
2) Mở Client 2 (Quản lý):    Đăng nhập admin -> vào tab "Đơn chờ duyệt" -> bấm "DUYỆT ĐƠN" (kho tự động trừ & đẩy sang KDS).
3) Mở Client 3 (Pha chế):    Đăng nhập barista -> thấy đơn hiện ngay lập tức -> bấm "HOÀN THÀNH" (màn hình khách tự cập nhật).
4) Thanh toán:               Khách bấm "Thanh toán" (hoặc Thu ngân tính tiền) -> quét mã VietQR -> hệ thống tự động xác nhận thanh toán & giải phóng bàn qua SignalR.

5. XỬ LÝ SỰ CỐ THƯỜNG GẶP
- Nếu lần đầu bấm "Kiểm tra" hoặc "Đăng nhập" mất ~20-30 giây: Cloud Server đang khởi động lại,
  chỉ cần đợi vài giây rồi bấm thử lại.
- Nếu muốn đổi địa chỉ Server (VD chuyển về localhost): sửa trực tiếp tại ô "Máy chủ (Server URL)"
  ở góc dưới bên trái màn hình Đăng nhập hoặc sửa file client-config.json.
"@

$readmePath = Join-Path $outDir "HUONG_DAN_CHAY.txt"
[System.IO.File]::WriteAllText($readmePath, $readmeText, [System.Text.UTF8Encoding]::new($true))

if (Test-Path $zipPath) {
    Remove-Item -Force $zipPath
}
Compress-Archive -Path "$outDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "HOAN TAT!" -ForegroundColor Green
Write-Host "  Thu muc   : $outDir" -ForegroundColor Green
Write-Host "  File ZIP  : $zipPath" -ForegroundColor Green
Write-Host "  Huong dan : $readmePath" -ForegroundColor Green
Write-Host "  Server    : $normalizedUrl (da luu san trong client-config.json)" -ForegroundColor Green
