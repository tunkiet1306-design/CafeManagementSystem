# The UIT Coffee — Hệ thống Quản lý Quán Cà Phê (NT106 — UIT)

Hệ thống Quản lý Quán Cà Phê mô hình **Client–Server thuần Desktop** xây dựng cho đồ án môn **Lập trình mạng căn bản (NT106)** — Trường Đại học Công nghệ Thông tin, ĐHQG-HCM (Nhóm 7).

> **Lưu ý kiến trúc (quy định NT106):** Toàn bộ giao diện người dùng là **ứng dụng Desktop C# WinForms (.NET 10)** chạy trên Windows (không xây dựng giao diện Web). Các máy trạm Desktop giao tiếp qua mạng với máy chủ trung tâm `CafeServer` bằng **3 giao thức mạng phối hợp**: **TCP (HTTP/REST)**, **WebSocket (SignalR)** và **UDP Broadcast (LAN Auto-Discovery)**.

---

## 1. Nhóm thực hiện

| Họ và tên | MSSV | Vai trò |
|---|---|---|
| **Vũ Tuấn Kiệt** | `25520966` | Trưởng nhóm |
| **Ngô Quốc Hưng** | `25520632` | Thành viên |
| **Trần Lê Hoàng Gia** | `25520459` | Thành viên |
| **Lưu Kiện Hào** | `25520503` | Thành viên |

- **Giảng viên hướng dẫn:** ThS. Lê Minh Khánh Hội — Khoa Mạng Máy tính và Truyền thông, UIT.

---

## 2. Kiến trúc mạng 3 giao thức (TCP + WebSocket + UDP)

```text
+------------------------------------------------------------------------------+
|                  WINFORMS DESKTOP CLIENTS (.NET 10 Windows)                  |
|  [Client 1: Khách hàng]   [Client 2: Quản lý / Thu ngân]   [Client 3: KDS]   |
|  - FlashCap Webcam        - In nhiệt 80mm & Z-Report       - Hàng đợi FIFO   |
|  - QRCoder VietQR         - Báo cáo COGS / Tồn kho AI      - Báo hết món     |
+------------------+-------------------+---------------------+-----------------+
                   |                   |                     |
      (1) UDP Broadcast :5001     (2) TCP HTTP/REST :5000    (3) WebSocket /cafehub
      LAN Auto-Discovery + RTT    JWT Bearer + RBAC + JSON   SignalR Real-time Push
                   |                   |                     |
                   v                   v                     v
+------------------------------------------------------------------------------+
|                   CAFE SERVER (ASP.NET Core .NET 10 API)                     |
|  - UdpDiscoveryHostedService (:5001)   - 16 REST Controllers + Rate Limit    |
|  - CafeHub (/cafehub, 14 sự kiện)      - FaceRecognitionService (ONNX AI)    |
|  - PaymentSettlement & SePay Polling   - OrderIngredientHelper & PrepTime    |
+------------------+-------------------+---------------------+-----------------+
                   |                   |                     |
           TCP :1433 (EF Core)    HTTPS :443 (Webhook/Poll)  SMTP :587 / HTTPS
                   v                   v                     v
         [SQL Server 25 bảng]    [SePay VietQR / VNPay]   [Gmail / Brevo OTP]
```

### Vai trò từng giao thức
1. **TCP — HTTP/REST API (mặc định cổng `5000` / HTTPS `443` trên Cloud):** Truyền tải toàn bộ nghiệp vụ CRUD, đặt món, duyệt đơn, thanh toán, chấm công khuôn mặt, đối soát giao ca, báo cáo COGS và kiểm tra sức khỏe `GET /health` kèm đo độ trễ **RTT (ms)**.
2. **WebSocket — ASP.NET Core SignalR (`/cafehub`):** Duy trì kết nối hai chiều bền vững (keep-alive `15s`, timeout `60s`), phân nhóm động theo vai trò & bàn (`Group_QuanLy`, `Group_KDS`, `Group_KhachHang`, `Table_{MaBan}`, `Customer_{MaKH}`) với **14 sự kiện thời gian thực**, tự động giải phóng bàn chưa có đơn sau 15 giây grace period và hỗ trợ thu hồi phiên tức thì (`ForceLogout` + `Context.Abort`).
3. **UDP Broadcast — LAN Auto-Discovery (cổng `5001`):** Client WinForms phát gói tin JSON `THE_UIT_COFFEE_DISCOVER_V1` (2 đợt cách nhau 450ms chống rớt gói trên Wi-Fi) tới các subnet broadcast và loopback; `UdpDiscoveryHostedService` tự lọc card mạng ảo (WSL/Hyper-V/VPN) chọn IP LAN vật lý, phản hồi `THE_UIT_COFFEE_DISCOVER_V1_ACK` kèm IP LAN, cổng HTTP, trạng thái sức khỏe DB và đo **RTT** bằng `Stopwatch` — kết nối 1 chạm không cần nhập tay IP.

---

## 3. Công nghệ & Thư viện sử dụng

| Thành phần | Công nghệ / Thư viện | Phiên bản | Mục đích |
|---|---|---|---|
| **Backend Server** | ASP.NET Core (.NET 10) | `net10.0` | REST API, SignalR Hub, Hosted Services, Rate Limiter |
| **Desktop Client** | C# Windows Forms (.NET 10) | `net10.0-windows` | 3 phân hệ Desktop: Khách hàng, Quản lý/Thu ngân, KDS Pha chế |
| **Database & ORM** | SQL Server + EF Core SQL Server | `10.0.15` | 25 bảng, 7 Index, khóa giao dịch `UPDLOCK, ROWLOCK/HOLDLOCK` |
| **Real-time Client** | `Microsoft.AspNetCore.SignalR.Client` | `10.0.15` | Kết nối WebSocket tới `/cafehub` từ WinForms |
| **AI Face Recognition** | `FaceAiSharp.Bundle` + `Microsoft.ML.OnnxRuntime` | `0.6.38` / `1.26.0` | SCRFD 2.5G KPS (5 landmark) + ArcFace LResNet100E-IR INT8 (512-D) |
| **Webcam Capture** | `FlashCap` | `1.14.0` | Bắt chuỗi 2–3 khung hình từ webcam cho Active Liveness |
| **Thanh toán & QR** | `QRCoder` + SePay API + VNPay Sandbox | `1.9.0` | Tạo VietQR động, SePay Webhook + Polling, lưu phiên SQL Server |
| **Gửi Email OTP** | `MailKit` (+ Brevo API / Apps Script) | `4.18.2` | Gửi OTP 6 chữ số Đăng ký & Quên mật khẩu |
| **API Docs (Dev)** | `Microsoft.AspNetCore.OpenApi` + `Scalar.AspNetCore` | `10.0.15` / `3.3.0` | Tài liệu API nội bộ tại `/scalar/v1` (tắt mặc định ở Production) |
| **Đóng gói & Cloud** | Docker (`Dockerfile`), `render.yaml`, `docker-compose.yml` | — | Deploy HTTPS trên Render / Railway / VPS |

---

## 4. Tính năng nổi bật

### 4.1. Ba phân hệ Desktop WinForms trên cùng một ứng dụng
- **Client 1 — Khách hàng (`RoleID = 0`):** Chọn bàn tại quán (đồng bộ màu thời gian thực, khóa chống xung đột `UPDLOCK/ROWLOCK`) hoặc đặt đơn **Mang về (`MangVe`)**; duyệt thực đơn 27 món (có ảnh món + fallback theo danh mục), tùy chỉnh Size M/L, đá/đường và 15 loại Topping lọc theo nhóm; theo dõi tiến độ pha chế & ETA (`PrepTimeEstimator`), gọi phục vụ (chống spam), áp Voucher & đổi điểm CRM, thanh toán Tiền mặt / SePay VietQR / VNPay.
- **Client 2 — Quản lý (`RoleID = 1`) & Thu ngân (`RoleID = 2`):**
  - **Vận hành Quầy:** Duyệt/từ chối/hủy đơn (tự trừ kho & hoàn kho rollback theo định lượng + hệ số **Size L 1.3x** bỏ qua đơn vị rời rạc `cái`/`phần`), quản lý sơ đồ bàn (chuyển, gộp, tách bàn), xử lý gọi phục vụ, thanh toán tại quầy & in hóa đơn nhiệt **80mm** (`ReceiptPrintService`).
  - **Đối soát giao ca & Z-Report (`UcShiftReconciliation`):** Mở ca kèm quỹ đầu ca (chống mở trùng bằng khóa `UPDLOCK, HOLDLOCK` trả `HTTP 409`), tự động tổng hợp doanh thu theo `TienMat` / `VietQR` / `VNPAY`, tính `TienMatKyVong` và `ChenhLech`, đẩy cảnh báo Admin khi lệch quỹ, in phiếu **Z-Report nhiệt 80mm** và tra cứu lịch sử giao ca cho Admin.
  - **Quản trị Admin:** Quản lý thực đơn/danh mục/topping/công thức định lượng, quản lý nhân sự & chấm công tính lương ca (debounce tìm kiếm 300ms), khuyến mãi Voucher, **Báo cáo Doanh thu – Giá vốn COGS – Lợi nhuận gộp/ròng lọc theo Ca** (`UcAdminReports`), **Quản lý kho & Dự báo hết hàng 7 ngày** (`UcAdminInventory`).
- **Client 3 — Màn hình Pha chế KDS (`RoleID = 3`):** Hàng đợi đơn hàng theo thời gian thực (FIFO), hiển thị chi tiết Size/Đá/Đường/Topping/Ghi chú, cập nhật ETA, hoàn thành món đẩy thông báo tức thì tới Khách hàng & Quầy, báo hết món (`ReportOutOfStock`) tự động đồng bộ thực đơn.

### 4.2. Bốn điểm nhấn kỹ thuật thuần Desktop & Mạng
1. **UDP LAN Auto-Discovery & Giám sát độ trễ mạng (`UdpDiscoveryHostedService` + `UdpDiscoveryClient`):**
   - Quét tự động máy chủ trong mạng LAN qua UDP cổng `5001`, tự lọc card ảo (WSL/Hyper-V/VPN), hiển thị danh sách server kèm IP LAN, trạng thái SQL Server và **RTT (ms)** ngay trên `FrmLogin` để chọn kết nối 1 chạm.
   - Tự động tắt khi chạy trên môi trường Cloud Linux (`DisableOnCloudLinux = true`).
2. **AI Face Recognition & Active Liveness Detection 5 điểm Landmark (`FaceRecognitionService`):**
   - Dùng `SCRFD 2.5G KPS` + `ArcFace LResNet100E-IR INT8` kèm **Dual-View TTA** (ảnh gốc + lật gương + chuẩn hóa ánh sáng Gray-World White Balance / Adaptive Gamma) và hồ sơ đa mẫu (tối đa 5 góc mặt/nhân viên).
   - **Active Liveness chống giả mạo ảnh tĩnh/màn hình điện thoại:** Bắt chuỗi 2–3 frame từ `FlashCap` theo thử thách cử động ngẫu nhiên (`TURN_LEFT`, `TURN_RIGHT`, `TILT_HEAD`) được ký chống giả mạo trong JWT `FaceChallengeToken` (hoặc cấp qua `GET /api/shifts/liveness-challenge`). Máy chủ kiểm tra trùng SHA-256, biến thiên pixel MAE `64×64`, dịch chuyển hình học 3D từ 5 landmark (`YawRatio` ≥ `0.065`, góc `RollDeg` ≥ `7.5°`) và độ đồng nhất ArcFace giữa các frame (≥ `0.38`).
   - Hỗ trợ chính sách runtime (`GET/POST /api/admin/staff/face-policy`) để bật/tắt AI hoặc bật chế độ tải ảnh dự phòng khi thiếu RAM/webcam.
3. **Đối soát ca làm việc & Giao ca tiền mặt (`ShiftReconciliationController` + bảng `GIAOCA_DOISOAT`):**
   - Toàn bộ quy trình Mở ca → Thu ngân bán hàng → Chốt ca khai báo tiền mặt thực kiểm → Tính `ChenhLech` → Cảnh báo Admin nếu lệch quỹ → In phiếu **Z-Report 80mm** (`ShowZReportPrintPreview`).
4. **Giá vốn nguyên liệu (COGS) & Dự báo hết hàng thông minh 7 ngày (`ReportsController` + `AdminInventoryController`):**
   - Tính **COGS** tự động từ bảng định lượng `CONGTHUCDINHLUONG` + `NGUYENLIEU_TOPPING` (có hệ số Size L `1.3x`) nhân `NGUYENLIEU.DonGiaNhap`; tính **Lợi nhuận gộp**, **% COGS**, **Lợi nhuận ròng** (`Doanh thu − COGS − Lương & Thưởng NV`) và hỗ trợ lọc theo ca (`Tất cả`, `Ca Sáng`, `Ca Trưa`, `Ca Chiều`, `Ca Tối`).
   - Tính tốc độ tiêu thụ bình quân **7 ngày gần nhất** (từ đơn hàng đã duyệt + phiếu xuất kho), dự báo **số ngày tồn kho còn lại**, phân cấp 4 mức khẩn cấp (`KhanCap` ≤ 2 ngày / dưới ngưỡng, `CanhBao` ≤ 5 ngày, `ChuY` ≤ 10 ngày, `AnToan`), gợi ý số lượng nhập đủ dùng 7 ngày + tồn đệm và hỗ trợ điền nhanh phiếu nhập kèm `DonGiaNhap` & `ThanhTien`.

### 4.3. Bảo mật & Thanh toán bền vững
- **Xác thực & Phân quyền:** JWT Bearer Token + RBAC theo Role (`0`: Khách hàng, `1`: Admin, `2`: Thu ngân, `3`: KDS); loại bỏ IDOR bằng `CallerClaimsHelper` (lấy `MaNV`/`MaKH` trực tiếp từ JWT Claims).
- **Băm mật khẩu & Chống Brute-Force:** Nâng cấp `PasswordHelper` sang **PBKDF2-HMAC-SHA256** (100.000 vòng, salt 128-bit) kèm tự động nâng cấp mật khẩu SHA-256 cũ khi đăng nhập; Rate Limiting `AuthStrict` (`20 req/phút/IP`) trả `HTTP 429`.
- **Thu hồi phiên SignalR tức thì:** Khi Admin khóa tài khoản hoặc đổi quyền nhân viên, Server phát sự kiện `ForceLogout` và gọi `Context.Abort()` ngắt kết nối WebSocket ngay lập tức.
- **Thanh toán SePay VietQR & VNPay bền vững:** Mọi phiên QR lưu vào bảng `PHIEN_THANHTOAN_QR` và nạp lại qua `VnPayService.HydrateFromDatabase()` khi server khởi động; xác thực `accountNumber` ở cả Webhook và Background Polling; chặn retry vô hạn lỗi `4xx` (tối đa 3 lần cho `5xx`); tự hủy phiên `Pending` khi đóng hộp thoại thanh toán.

---

## 5. Cấu trúc thư mục mã nguồn

```text
Project/
├── CafeManagementDB.sql                 # Script SQL Server đầy đủ 25 bảng, 7 Index & Seed Data (idempotent)
├── SeedMenuAndToppings.sql              # Script bổ sung thực đơn/topping riêng (tương thích DB cũ)
├── DEPLOY_GUIDE.md                      # Hướng dẫn triển khai Cloud SQL Server, Render & SePay Webhook
├── Dockerfile                           # Build & chạy CafeServer trên Linux container (.NET 10)
├── docker-compose.yml                   # Chạy cục bộ CafeServer + SQL Server bằng Docker
├── render.yaml                          # Blueprint deploy Render.com (tối ưu 512MB RAM)
├── .env.example                         # Mẫu biến môi trường cho Docker / Render / Railway
├── publish-client.ps1                   # Script đóng gói WinForms Client (.zip + client-config.json)
│
├── CafeShared/                          # Thư viện dùng chung giữa Server & WinForms Client
│   ├── Constants/SignalREvents.cs       # Sự kiện SignalR, khung giờ ca, trạng thái bàn/đơn
│   └── DTOs/
│       ├── AdminDtos.cs                 # DTO quản trị Menu, Kho + Dự báo 7 ngày, Nhân sự, Báo cáo COGS
│       ├── AuthDtos.cs                  # DTO Đăng nhập, OTP, Face Challenge & Liveness
│       ├── CommonDtos.cs                # ApiResponse<T>, thông báo lịch sử
│       ├── CustomerDtos.cs              # DTO chọn bàn, đặt món, giỏ hàng, Voucher/CRM
│       ├── KdsAndPaymentDtos.cs         # DTO KDS, SePay VietQR, VNPay, biên lai 80mm
│       ├── ManagerDtos.cs               # DTO vận hành quầy, chuyển/gộp/tách bàn, hỗ trợ
│       ├── NetworkDiscoveryDtos.cs      # Gói tin UDP Broadcast THE_UIT_COFFEE_DISCOVER_V1 / ACK
│       └── ShiftReconciliationDtos.cs   # DTO mở/đóng/lịch sử đối soát giao ca & Z-Report
│
├── CafeServer/                          # ASP.NET Core .NET 10 Web API + SignalR + UDP Server
│   ├── Program.cs                       # Cấu hình Kestrel, JWT, RateLimit, SignalR, /health, AutoInit
│   ├── appsettings.json                 # Cấu hình mẫu (không chứa secret)
│   ├── Data/
│   │   ├── CafeDbContext.cs             # EF Core DbContext (25 DbSet)
│   │   └── DatabaseInitializer.cs       # Tự tạo 25 bảng, di trú idempotent, 7 Index & seed dữ liệu
│   ├── Models/Entities.cs               # 25 Entity ánh xạ 1–1 với SQL Server
│   ├── Hubs/CafeHub.cs                  # SignalR Hub (/cafehub), Presence, Grace Release, ForceLogout
│   ├── Controllers/                     # 16 REST Controllers
│   │   ├── AuthController.cs            # Đăng nhập, Face+Liveness Login, OTP, Đăng ký, Quên MK
│   │   ├── MenuController.cs            # Thực đơn, danh mục, topping cho Client
│   │   ├── TablesController.cs          # Chọn/trả/chuyển/gộp/tách bàn & gọi thanh toán
│   │   ├── OrdersController.cs          # Đặt món Tại quán/Mang về, duyệt/từ chối/hủy đơn
│   │   ├── KdsController.cs             # Hàng đợi KDS, hoàn thành, ETA, báo hết món
│   │   ├── PaymentController.cs         # Tiền mặt, SePay VietQR Webhook/Status/Cancel, VNPay, tách bill
│   │   ├── SupportController.cs         # Gọi phục vụ tại bàn & xác nhận xử lý
│   │   ├── ShiftsController.cs          # Chấm công ca, Liveness Challenge, đăng ký/xác thực khuôn mặt
│   │   ├── ShiftReconciliationController.cs # Mở/đóng/lịch sử đối soát giao ca (Z-Report)
│   │   ├── NotificationsController.cs   # Lịch sử thông báo theo TargetScope & trạng thái đã đọc
│   │   ├── AdminMenuController.cs       # CRUD danh mục, món, topping & công thức định lượng
│   │   ├── AdminInventoryController.cs  # CRUD nguyên liệu, phiếu kho COGS & dự báo hết hàng 7 ngày
│   │   ├── AdminStaffController.cs      # CRUD nhân sự, khóa/đổi quyền, hồ sơ đa mẫu khuôn mặt & Policy
│   │   ├── AdminPromoController.cs      # CRUD khuyến mãi / Voucher
│   │   ├── ReportsController.cs         # Báo cáo doanh thu, COGS, lợi nhuận gộp/ròng theo ca
│   │   └── SystemTestController.cs      # Kiểm tra chẩn đoán (chỉ Admin, ẩn Production)
│   └── Services/                        # 15 dịch vụ cốt lõi
│       ├── UdpDiscoveryHostedService.cs # Lắng nghe UDP Broadcast :5001, tự chọn IP LAN vật lý
│       ├── FaceRecognitionService.cs    # SCRFD 2.5G KPS + ArcFace INT8 + Dual-View TTA + Active Liveness
│       ├── JwtTokenService.cs           # Phát hành & xác thực JWT + FaceChallengeToken
│       ├── CallerClaimsHelper.cs        # Trích xuất danh tính/quyền an toàn chống IDOR
│       ├── PasswordHelper.cs            # PBKDF2-HMAC-SHA256 + tự động migrate SHA-256 cũ
│       ├── OrderIngredientHelper.cs     # Tính/hoàn định lượng & COGS (Size L 1.3x + Topping)
│       ├── PaymentSettlementService.cs  # Quyết toán hóa đơn, trừ Voucher, cộng/trừ điểm CRM
│       ├── SePayService.cs & SePayPollingHostedService.cs # Tạo VietQR, xác thực Webhook & Polling
│       ├── VnPayService.cs              # Quản lý phiên QR bền vững SQL Server & VNPay Sandbox
│       ├── PrepTimeEstimator.cs         # Ước lượng thời gian pha chế (ETA)
│       ├── NotificationStoreService.cs  # Lưu & chuẩn hóa thông báo theo TargetScope
│       ├── EmailService.cs              # Gửi OTP qua MailKit SMTP / Brevo API / Apps Script
│       └── TableSessionRegistry.cs & StaffPresenceRegistry.cs # Theo dõi phiên bàn & online nhân sự
│
└── CafeManagementSystem/                # Ứng dụng Desktop C# WinForms (.NET 10)
    ├── CafeManagementSystem.slnx        # Solution chứa cả 3 project
    ├── Forms/
    │   ├── Auth/                        # FrmLogin (có quét UDP LAN + RTT), FrmRegister, FrmForgotPassword
    │   ├── Customer/                    # FrmTableSelection, FrmCustomerMain, FrmCustomizeItem, FrmCustomerPaymentDialog, FrmSupportDialog
    │   ├── Manager/                     # FrmManagerMain, UcManagerOrders, UcManagerTables, UcManagerSupport, UcShiftReconciliation, FrmPaymentDialog, FrmSplitTableDialog
    │   ├── Admin/                       # UcAdminMenu, UcAdminInventory, UcAdminStaff, UcAdminPromo, UcAdminReports, AdminUiHelper
    │   ├── Kds/                         # FrmKdsMain
    │   └── Staff/                       # FrmShiftCheckInDialog (FlashCap quét chuỗi 3 frame Liveness)
    ├── Services/                        # ApiService, SignalRService, UdpDiscoveryClient, ReceiptPrintService (80mm + Z-Report), PaymentHelper, NotificationService, AppSession, ClientConfigService
    └── UI/                              # CafeTheme, ModernControls, NotificationListDrawer
```

---

## 6. Hướng dẫn cài đặt & Chạy Local (Windows + SQL Server)

### Yêu cầu môi trường
- **Windows 10/11** với **.NET 10 SDK** (`net10.0` & `net10.0-windows`).
- **SQL Server** (Developer / Express / Standard) chạy trên `localhost` (dịch vụ `MSSQLSERVER`).
- Webcam (tùy chọn, dùng khi kiểm thử tính năng AI Face Recognition & Active Liveness).

### Bước 1: Khởi tạo Cơ sở dữ liệu
Bạn có **2 cách** (đều tạo đủ 25 bảng, 7 Index và dữ liệu nền mẫu):
- **Cách 1 (Tự động — Khuyên dùng):** Không cần tạo DB tay nếu chuỗi kết nối trỏ tới DB đã tồn tại; `CafeServer` với `DatabaseSettings:AutoInitialize = true` tự động chạy `DatabaseInitializer` khi khởi động.
- **Cách 2 (Chạy script SQL độc lập):** Mở SSMS hoặc chạy bằng `sqlcmd`:
  ```powershell
  sqlcmd -S localhost -E -C -f 65001 -i "CafeManagementDB.sql"
  ```

### Bước 2: Cấu hình cục bộ (tùy chọn)
Tạo file `CafeServer/appsettings.Local.json` (đã nằm trong `.gitignore`) nếu cần ghi đè chuỗi kết nối, SMTP Gmail hoặc SePay API Token. Các cấu hình mặc định quan trọng trong `CafeServer/appsettings.json`:

```json
"FaceVerificationSettings": {
  "Enabled": true,
  "AllowUploadForAllStaff": false,
  "RequireLiveness": true,
  "LivenessMinYawDelta": 0.065,
  "LivenessMinRollDeltaDeg": 7.5,
  "LivenessMinSamePersonSim": 0.38,
  "MatchThreshold": 0.48
},
"UdpDiscoverySettings": {
  "Enabled": true,
  "Port": 5001,
  "ServiceName": "The UIT Coffee Server",
  "DisableOnCloudLinux": true
}
```

> **Lưu ý khi deploy trên Render Free (512MB RAM):** Đặt `DOTNET_gcServer=0`, `FaceVerificationSettings__Enabled=false` (không nạp model ONNX để tránh tràn RAM 512MB) và `UdpDiscoverySettings__Enabled=false`. Chi tiết xem tại [DEPLOY_GUIDE.md](DEPLOY_GUIDE.md) và [render.yaml](render.yaml).

### Bước 3: Build & Chạy hệ thống
```powershell
# 1. Build toàn bộ Solution (kiểm tra 0 Warning, 0 Error)
dotnet build CafeManagementSystem/CafeManagementSystem.slnx

# 2. Chạy máy chủ CafeServer (lắng nghe HTTP TCP :5000, SignalR /cafehub, UDP :5001)
dotnet run --project CafeServer/CafeServer.csproj

# 3. Ở cửa sổ terminal khác, mở 1 hoặc nhiều phiên bản WinForms Client
dotnet run --project CafeManagementSystem/CafeManagementSystem.csproj
```
- Trên màn hình `FrmLogin`, nhấn **"Quét Server trong mạng LAN (UDP)"** để tự động dò máy chủ qua cổng UDP `5001`, xem độ trễ **RTT (ms)** và chọn kết nối 1 chạm.
- Kiểm tra nhanh sức khỏe máy chủ: truy cập `http://localhost:5000/health` (trả về `{"status":"Healthy","database":"Connected",...}`).

### Bước 4: Đóng gói WinForms Client gửi sang máy khác trong LAN / Internet
```powershell
.\publish-client.ps1 -ServerUrl "http://<IP_LAN_SERVER>:5000"
# Hoặc bản Self-Contained chạy trên máy Windows chưa cài .NET 10 Runtime:
.\publish-client.ps1 -ServerUrl "https://<ten-service>.onrender.com" -SelfContained
```

---

## 7. Tài khoản mẫu mặc định (theo `DatabaseInitializer.cs`)

| Phân hệ WinForms | Tên đăng nhập / SĐT | Mật khẩu | Vai trò (`RoleID`) | Ghi chú |
|---|---|---|---|---|
| **Client 2 — Quản lý (Admin)** | `admin` | `123456` | Quản lý (`1`) | Toàn quyền vận hành, kho COGS, báo cáo, nhân sự, Face Policy |
| **Client 2 — Thu ngân** | `thungan` | `123456` | Thu ngân (`2`) | Duyệt đơn, sơ đồ bàn, thanh toán 80mm, đối soát giao ca Z-Report |
| **Client 3 — Pha chế (KDS)** | `barista` | `123456` | Pha chế (`3`) | Hàng đợi FIFO, hoàn thành món, cập nhật ETA, báo hết món |
| **Client 1 — Khách hàng 1** | `0912345678` | `123456` | Khách hàng (`0`) | Nguyễn Minh Anh (`minhanh@uit.edu.vn`), 120 điểm, Hạng Vàng |
| **Client 1 — Khách hàng 2** | `0987654321` | `123456` | Khách hàng (`0`) | Trần Quốc Bảo (`quocbao@uit.edu.vn`), 30 điểm, Thành viên |

- **Mã khuyến mãi mẫu:** `WELCOME10` (giảm 10%, đơn tối thiểu 30.000đ) và `VIP20` (giảm 20%, đơn tối thiểu 100.000đ).
