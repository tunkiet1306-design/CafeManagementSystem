using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Services;
using CafeShared.Constants;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(5000);
});

builder.Services.AddDbContext<CafeDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSignalR();

// BẮT BUỘC: Đăng ký EmailService để AuthController sử dụng được
builder.Services.AddScoped<EmailService>();
builder.Services.AddSingleton<VnPayService>();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .SetIsOriginAllowed(_ => true)
              .AllowCredentials());
});

var app = builder.Build();

app.MapOpenApi();
app.MapScalarApiReference();

app.UseCors();
app.MapControllers();
app.MapHub<CafeHub>(SignalREvents.HubUrl);

Console.WriteLine("==================================================");
Console.WriteLine("  CAFE SERVER (.NET 10) DANG CHAY TAI PORT 5000");
Console.WriteLine("  SCALAR API UI : http://localhost:5000/scalar/v1");
Console.WriteLine("  SIGNALR HUB   : http://localhost:5000/cafehub");
Console.WriteLine("==================================================");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
    var stuckTables = db.Bans
        .Where(b => b.TrangThai == TableStatus.DangPhucVu &&
                    !db.HoaDons.Any(h => h.MaBan == b.MaBan &&
                                         h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                         h.TrangThaiDon != OrderStatus.DaHuy))
        .ToList();

    if (stuckTables.Count > 0)
    {
        foreach (var t in stuckTables) t.TrangThai = TableStatus.Trong;
        db.SaveChanges();
        Console.WriteLine($"[STARTUP] Đã tự động giải phóng {stuckTables.Count} bàn chưa có đơn bị kẹt từ phiên trước.");
    }
}

app.Run();