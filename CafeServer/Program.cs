using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Tải thêm appsettings.Local.json (bị .gitignore) để chạy local thuận tiện nhưng không lộ secret lên GitHub.
// Biến môi trường (Render / Railway / Docker) vẫn luôn ghi đè lên trên cùng.
builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

// Render / Railway tự truyền biến môi trường PORT (mặc định 5000 khi chạy local)
string? envPort = Environment.GetEnvironmentVariable("PORT");
int listenPort = int.TryParse(envPort, out int parsedPort) && parsedPort > 0 ? parsedPort : 5000;
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.ListenAnyIP(listenPort);
    });
}

// Forwarded Headers cho Reverse Proxy HTTPS (Render, Railway, Cloudflare, Nginx)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// EF Core SQL Server kèm tự động retry khi mạng Cloud SQL chập chờn tạm thời
builder.Services.AddDbContext<CafeDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sql =>
        {
            sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null);
            sql.CommandTimeout(30);
        }));

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// SignalR tối ưu cho môi trường Internet / 4G / Reverse Proxy
builder.Services.AddSignalR(options =>
{
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

// JWT Bearer Authentication & Role-Based Authorization
builder.Services.AddSingleton<JwtTokenService>();
builder.Services
    .AddAuthentication(JwtTokenService.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, CafeJwtAuthenticationHandler>(JwtTokenService.SchemeName, null);
builder.Services.AddAuthorization();

// Rate Limiting chống brute-force mật khẩu & spam gửi OTP email trên Internet
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsJsonAsync(
            ApiResponse<object>.Fail("Bạn thao tác quá nhanh. Vui lòng thử lại sau 1 phút."),
            token);
    };

    options.AddPolicy("AuthStrict", httpContext =>
    {
        string ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

// Đăng ký các dịch vụ nghiệp vụ
builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<NotificationStoreService>();
builder.Services.AddSingleton<TableSessionRegistry>();
builder.Services.AddSingleton<StaffPresenceRegistry>();
builder.Services.AddSingleton<FaceRecognitionService>();
builder.Services.AddSingleton<VnPayService>();
builder.Services.AddSingleton<SePayService>();
builder.Services.AddScoped<PaymentSettlementService>();
builder.Services.AddHostedService<SePayPollingHostedService>();
builder.Services.AddSingleton(new UdpDiscoveryRuntimeInfo { FallbackHttpPort = listenPort });
builder.Services.AddHostedService<UdpDiscoveryHostedService>();

// CORS: hỗ trợ cấu hình CorsSettings:AllowedOrigins hoặc cho phép kết nối từ WinForms / Web client
var configuredOrigins = builder.Configuration.GetSection("CorsSettings:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();

        if (configuredOrigins.Length > 0 && !configuredOrigins.Contains("*"))
            policy.WithOrigins(configuredOrigins);
        else
            policy.SetIsOriginAllowed(_ => true);
    });
});

var app = builder.Build();

app.UseForwardedHeaders();

// Global Exception Handler: trả về JSON chuẩn ApiResponse, không lộ stack trace ở môi trường Production
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exFeature = context.Features.Get<IExceptionHandlerPathFeature>();
        var ex = exFeature?.Error;
        Console.WriteLine($"[UNHANDLED EXCEPTION] {context.Request.Method} {context.Request.Path}: {ex}");

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json; charset=utf-8";

        string message = app.Environment.IsDevelopment() && ex != null
            ? $"Lỗi máy chủ: {ex.Message}"
            : "Máy chủ đang gặp sự cố tạm thời. Vui lòng thử lại sau giây lát.";

        await context.Response.WriteAsJsonAsync(ApiResponse<object>.Fail(message));
    });
});

bool enableApiDocs = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("EnableApiDocs", false);
if (enableApiDocs)
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseStaticFiles();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Endpoint trang chủ & Health check cho Cloud PaaS (Render / Railway / UptimeRobot hỗ trợ cả GET và HEAD)
app.MapMethods("/", new[] { "GET", "HEAD" }, () => Results.Ok(new
{
    Service = "The UIT Coffee API Server",
    Status = "Running",
    Environment = app.Environment.EnvironmentName,
    ServerTimeUtc = DateTime.UtcNow
})).AllowAnonymous();

app.MapMethods("/health", new[] { "GET", "HEAD" }, async (CafeDbContext db) =>
{
    try
    {
        bool dbOk = await db.Database.CanConnectAsync();
        if (!dbOk)
        {
            return Results.Json(new
            {
                Status = "Unhealthy",
                Database = "Disconnected",
                ServerTimeUtc = DateTime.UtcNow
            }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new
        {
            Status = "Healthy",
            Database = "Connected",
            ServerTimeUtc = DateTime.UtcNow
        });
    }
    catch (Exception ex)
    {
        return Results.Json(new
        {
            Status = "Unhealthy",
            Database = "Error",
            Detail = app.Environment.IsDevelopment() ? ex.Message : "Database connectivity error",
            ServerTimeUtc = DateTime.UtcNow
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();

app.MapControllers();
app.MapHub<CafeHub>(SignalREvents.HubUrl);

Console.WriteLine("==================================================");
Console.WriteLine($"  CAFE SERVER (.NET 10) DANG CHAY TAI PORT {listenPort}");
Console.WriteLine($"  ENVIRONMENT   : {app.Environment.EnvironmentName}");
Console.WriteLine($"  HEALTH CHECK  : /health");
Console.WriteLine($"  SIGNALR HUB   : {SignalREvents.HubUrl}");
if (enableApiDocs)
    Console.WriteLine($"  SCALAR API UI : /scalar/v1");
Console.WriteLine("==================================================");

try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

    bool autoInit = app.Configuration.GetValue<bool>("DatabaseSettings:AutoInitialize", true);
    if (autoInit)
    {
        await DatabaseInitializer.InitializeAndSeedAsync(db);
        Console.WriteLine("[STARTUP] Đã kiểm tra/khởi tạo schema & dữ liệu nền SQL Server thành công.");
    }

    app.Services.GetRequiredService<VnPayService>().HydrateFromDatabase();

    var stuckTables = await db.Bans
        .Where(b => b.TrangThai == TableStatus.DangPhucVu &&
                    !db.HoaDons.Any(h => h.MaBan == b.MaBan &&
                                         h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                         h.TrangThaiDon != OrderStatus.DaHuy))
        .ToListAsync();

    if (stuckTables.Count > 0)
    {
        foreach (var t in stuckTables) t.TrangThai = TableStatus.Trong;
        await db.SaveChangesAsync();
        Console.WriteLine($"[STARTUP] Đã tự động giải phóng {stuckTables.Count} bàn chưa có đơn bị kẹt từ phiên trước.");
    }
}
catch (Exception ex)
{
    Console.WriteLine($"[STARTUP WARNING] Lỗi khởi tạo SQL Server lúc khởi động: {ex.Message}");
}

app.Run();
