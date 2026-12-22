# Hướng dẫn Deploy Hệ thống Quản lý Quán Cà Phê lên Internet (Production)

Hệ thống đã được chuẩn hóa đầy đủ cho môi trường Internet thực tế:
- **Bảo mật API & SignalR**: Xác thực **JWT Bearer Token** + phân quyền **RBAC theo Role** (`0`: Khách hàng, `1`: Quản lý/Admin, `2`: Thu ngân, `3`: Pha chế KDS). Chặn giả mạo nhóm SignalR, chống brute-force đăng nhập/OTP bằng **Rate Limiting** (`20 req/phút/IP`), ẩn stack trace ở Production.
- **Tương thích Reverse Proxy HTTPS**: Cấu hình `ForwardedHeaders` (`X-Forwarded-For`, `X-Forwarded-Proto`), lắng nghe động biến `PORT`, endpoint `GET /health` kiểm tra kết nối SQL Server, SignalR keep-alive 15s/timeout 60s cho mạng 4G/Internet.
- **Tự động khởi tạo Cloud SQL Server**: `DatabaseInitializer` tự động tạo đủ **25 bảng** + 7 Index + seed 10 bàn, 3 nhân viên, 2 khách mẫu, 2 voucher, 5 danh mục, 27 món, 15 topping, 25 nguyên liệu (kèm đơn giá nhập COGS & nhà cung cấp) và công thức định lượng ngay lần chạy đầu tiên trên DB Cloud rỗng.
- **Tối ưu RAM cho Cloud Free Tier (512MB) & LAN UDP**: Bật Workstation GC (`DOTNET_gcServer=0`), mặc định tắt nạp model ONNX Face AI (`FaceVerificationSettings__Enabled=false`) và tự động tắt dịch vụ LAN UDP Broadcast (`UdpDiscoverySettings__Enabled=false`) trên Render Free để tránh OOM; hỗ trợ bật lại Face AI khi chạy Local hoặc gói Cloud >= 1GB RAM.
- **Bảo mật Secret**: Toàn bộ thông tin nhạy cảm (`ConnectionStrings`, `JwtSettings__SecretKey`, `SmtpSettings__AppPassword`, `SePaySettings__ApiToken`, `SePaySettings__WebhookApiKey`) đọc từ **Environment Variables** trên Cloud; file `CafeServer/appsettings.Local.json` chỉ dùng khi dev trên máy cá nhân và đã được đưa vào `.gitignore`.
- **Thanh toán VietQR + SePay tức thì qua Internet**: Hỗ trợ cả **SePay Webhook** (có kiểm tra `Authorization: Apikey <key>`) lẫn **Background Polling** dự phòng.

---

## Bước 0: Bảo mật trước khi Push lên GitHub (Quan trọng)

1. Kiểm tra file `CafeServer/appsettings.json`: đã được làm sạch toàn bộ mật khẩu/API key (chỉ còn giá trị rỗng `""`).
2. Kiểm tra file `CafeServer/appsettings.Local.json`: nằm trong `.gitignore`, **không** bị đẩy lên GitHub nhưng giúp bạn bấm `F5` chạy Local trên Visual Studio bình thường.
3. **Khuyến nghị bảo mật**: Nếu repo GitHub của bạn từng commit mật khẩu ứng dụng Gmail hoặc SePay API Token ở các commit cũ, hãy:
   - Vào **Google Account → Security → App Passwords** để xóa App Password cũ và tạo mã mới.
   - Vào **my.sepay.vn → Cài đặt API Token** để tạo lại Token mới.
4. Commit và đẩy mã nguồn mới nhất lên GitHub:
   ```bash
   git status
   git add .
   git commit -m "Harden CafeServer & WinForms Client for Internet Cloud deployment"
   git push origin main
   ```

---

## Bước 1: Tạo Cloud SQL Server miễn phí (24/7)

Chọn **1 trong 2** dịch vụ SQL Server Cloud miễn phí bên dưới:

### Lựa chọn A (Khuyên dùng cho sinh viên — KHÔNG cần thẻ tín dụng): MonsterASP.NET Free SQL Server
1. Truy cập https://www.monsterasp.net/ và đăng ký tài khoản Free.
2. Vào **Dashboard → Databases → MS SQL → Add Database** để tạo 1 database (ví dụ: `db_cafe`).
3. Bật tùy chọn **Allow Remote Connections** (nếu có) và lấy thông tin kết nối:
   - **Server / Host**: ví dụ `db12345.public.databaseasp.net`
   - **Database**: `db_cafe`
   - **Username** & **Password**
4. Ghép thành chuỗi kết nối:
   ```text
   Server=db12345.public.databaseasp.net,1433;Database=db_cafe;User Id=db_cafe_user;Password=MAT_KHAU_CUA_BAN;Encrypt=True;TrustServerCertificate=True;Connection Timeout=30;
   ```

### Lựa chọn B (Chuyên nghiệp — có thẻ Visa/Mastercard hoặc Azure for Students): Azure SQL Database Free Offer
1. Truy cập https://portal.azure.com → tìm **Azure SQL** → **Create** → **SQL Database**.
2. Chọn **Apply offer (Free)** (miễn phí 100.000 vCore seconds/tháng + 32 GB storage).
3. Trong mục **Networking**, bật **Allow Azure services and resources to access this server = Yes** và thêm Firewall Rule `0.0.0.0` – `255.255.255.255` (để Render/Railway kết nối được).
4. Copy chuỗi **ADO.NET Connection String** và thay `{your_password}` bằng mật khẩu bạn đặt.

> **Lưu ý:** Bạn **không cần** chạy tay file `.sql` nào trên Cloud SQL Server! Khi `CafeServer` khởi động lần đầu với `DatabaseSettings__AutoInitialize=true`, hệ thống sẽ tự tạo đủ **25 bảng**, 7 Index và nạp toàn bộ thực đơn/topping/nguyên liệu (kèm đơn giá nhập COGS)/tài khoản mẫu. (Trường hợp muốn tạo DB thủ công bằng SSMS/`sqlcmd`, sử dụng file `CafeManagementDB.sql` đã đồng bộ 1–1.)

---

## Bước 2: Deploy `CafeServer` lên Render.com (HTTPS miễn phí 24/7)

Repo đã có sẵn `Dockerfile` và `render.yaml` (chọn khu vực **Singapore** cho độ trễ thấp nhất từ Việt Nam).

### Cách 1: Deploy tự động bằng Blueprint (`render.yaml`)
1. Đăng nhập https://dashboard.render.com/ bằng tài khoản GitHub.
2. Bấm **New + → Blueprint** → chọn repo `CafeManagementSystem`.
3. Render tự đọc `render.yaml` và yêu cầu bạn điền các biến bí mật sau:

| Tên biến môi trường | Giá trị cần nhập |
|---|---|
| `ConnectionStrings__DefaultConnection` | Chuỗi kết nối Cloud SQL Server ở Bước 1 |
| `SmtpSettings__SenderEmail` | Email Gmail dùng gửi OTP (VD: `theuitcoffee@gmail.com`) |
| `SmtpSettings__AppPassword` | Mật khẩu ứng dụng Gmail 16 ký tự |
| `SePaySettings__AccountNumber` | Số tài khoản ngân hàng nhận tiền (VD: `0703068104`) |
| `SePaySettings__AccountName` | Tên chủ tài khoản không dấu (VD: `VU TUAN KIET`) |
| `SePaySettings__ApiToken` | API Token lấy trên `my.sepay.vn` |

*(Các biến `JwtSettings__SecretKey` và `SePaySettings__WebhookApiKey` sẽ được Render tự sinh ngẫu nhiên an toàn! Đồng thời `render.yaml` đã cấu hình sẵn `DOTNET_gcServer=0`, `FaceVerificationSettings__Enabled=false`, `FaceVerificationSettings__AllowUploadForAllStaff=false` và `UdpDiscoverySettings__Enabled=false` để vận hành ổn định trong giới hạn 512MB RAM của gói Render Free. Lưu ý: nếu Render Free chặn cổng SMTP `587`/`465`, hãy dùng `SmtpSettings__BrevoApiKey` hoặc `SmtpSettings__WebhookUrl` + `SmtpSettings__WebhookSecret` qua HTTPS cổng 443 như hướng dẫn trong `.env.example`.)*

4. Bấm **Apply** và chờ ~3–5 phút để Docker build và khởi chạy.
5. Khi trạng thái chuyển sang **Live**, mở trình duyệt vào:
   - `https://<ten-service-cua-ban>.onrender.com/health`
   - Nếu thấy `{"status":"Healthy","database":"Connected",...}` là **Server + Cloud SQL Server đã hoạt động hoàn hảo!**

### Cách 2: Deploy lên Railway.app (hoặc VPS có Docker)
- **Railway**: New Project → Deploy from GitHub Repo → chọn repo (Railway tự nhận `Dockerfile`) → sang tab **Variables** nhập các biến từ `.env.example` → tab **Settings → Networking → Generate Domain**.
- **VPS Linux/Windows có Docker**:
  ```bash
  cp .env.example .env
  # Sửa các mật khẩu/API key trong .env
  docker compose up -d --build
  ```

---

## Bước 3: Kích hoạt SePay Webhook (Xác nhận chuyển khoản trong 1–2 giây)

Khi đã có domain HTTPS của Render/Railway (ví dụ `https://the-uit-coffee-server.onrender.com`):
1. Vào **Render Dashboard → Service → Environment** → copy giá trị của biến `SePaySettings__WebhookApiKey`.
2. Đăng nhập https://my.sepay.vn → mục **Webhooks** → **Thêm Webhook**:
   - **Tên**: `The UIT Coffee Production`
   - **Sự kiện**: Có tiền vào (`Chỉ giao dịch tiền vào`)
   - **URL Webhook**: `https://<ten-service-cua-ban>.onrender.com/api/payment/sepay-webhook`
   - **Kiểu chứng thực**: `API Key`
   - **API Key**: dán đúng giá trị `SePaySettings__WebhookApiKey` ở trên.
   - **Request Content-Type**: `application/json`
3. Lưu lại! Từ giờ mỗi khi khách chuyển khoản quét VietQR, SePay sẽ đẩy thẳng tín hiệu về Server qua HTTPS và màn hình WinForms của khách + thu ngân tự động báo **Thanh toán thành công** gần như ngay lập tức (kèm cơ chế polling tự động dự phòng).

---

## Bước 4: Giữ Server Free Tier luôn thức (Chống ngủ sau 15 phút)

Nếu bạn dùng gói **Render Free**, dịch vụ sẽ tạm ngủ sau 15 phút không có truy cập (khiến lần đăng nhập đầu mất ~30 giây để đánh thức). Để giữ Server phản hồi tức thì 24/7 trong suốt thời gian chạy demo / bảo vệ đồ án:
1. Đăng ký miễn phí tại https://uptimerobot.com/ (hoặc https://cron-job.org/).
2. Tạo 1 Monitor mới:
   - **Monitor Type**: `HTTP(s)`
   - **URL**: `https://<ten-service-cua-ban>.onrender.com/health`
   - **Interval**: `5 minutes`

---

## Bước 5: Đóng gói & chạy WinForms Client trên mọi máy tính

Bạn có thể chạy trực tiếp từ Visual Studio hoặc đóng gói thành 1 thư mục / file `.zip` gửi cho giảng viên và thành viên nhóm:

```powershell
# Đóng gói gọn (~10MB, máy chạy cần cài sẵn .NET 10 Desktop Runtime):
.\publish-client.ps1 -ServerUrl "https://the-uit-coffee-server.onrender.com"

# Hoặc đóng gói độc lập (Self-Contained, chạy trên mọi Windows 10/11 không cần cài .NET):
.\publish-client.ps1 -ServerUrl "https://the-uit-coffee-server.onrender.com" -SelfContained
```

Kết quả nằm tại `dist\CafeManagementClient.zip` đã tạo sẵn `client-config.json` trỏ thẳng về Cloud HTTPS Server. Giải nén và chạy `CafeManagementSystem.exe` là sử dụng ngay!

### Tài khoản mặc định (tự tạo khi DB rỗng)
| Phân hệ | Tài khoản | Mật khẩu | Vai trò |
|---|---|---|---|
| Client 1 — Khách hàng | `0912345678` | `123456` | Khách hàng (Hạng Vàng) |
| Client 2 — Quản lý | `admin` | `123456` | Quản lý toàn quyền (Admin) |
| Client 2 — Thu ngân | `thungan` | `123456` | Thu ngân / Duyệt đơn / Thanh toán |
| Client 3 — Pha chế (KDS) | `barista` | `123456` | Màn hình Pha chế KDS |

> **Khuyến nghị bảo mật sau khi deploy xong**: Đăng nhập bằng `admin` vào mục **Quản trị → Nhân sự** để đổi mật khẩu mặc định của `admin`, `thungan`, `barista`.
