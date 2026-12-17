using System;
using System.Collections.Generic;
using System.Text;

namespace CafeShared.DTOs
{
    public static class DeviceModes
    {
        public const string Auto = "Auto";
        public const string ClientKhachHang = "ClientKhachHang";
        public const string ClientQuanLy = "ClientQuanLy";
        public const string ClientKDS = "ClientKDS";
    }
    public class LoginRequest
    {
        public string Identifier { get; set; } = string.Empty; // Username, SĐT hoặc Email
        public string Password { get; set; } = string.Empty;
        public string DeviceMode { get; set; } = DeviceModes.Auto;
    }

    public class LoginResponse
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public int RoleId { get; set; } // 0: Khách hàng, 1: Quản lý, 2: Thu ngân, 3: Pha chế
        public string RoleName { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public string? Email { get; set; }
        public int DiemTichLuy { get; set; }
        public string? HangThanhVien { get; set; }
        public string SignalRGroup { get; set; } = string.Empty;
        public string AccessToken { get; set; } = string.Empty;
        public DateTime TokenExpiresAt { get; set; }
        public string? CaLamViec { get; set; }
        public decimal LuongTheoCa { get; set; }
        public decimal LuongTheoGio { get; set; }
    }

    public class LogoutRequest
    {
        public string? ConnectionId { get; set; }
    }

    public class SendOtpRequest
    {
        public string Email { get; set; } = string.Empty;
        public string? SDT { get; set; }
        public string LoaiOTP { get; set; } = "DangKy"; // "DangKy" hoặc "QuenMatKhau"
    }

    public class RegisterRequest
    {
        public string TenKH { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string MatKhau { get; set; } = string.Empty;
        public string MaOTP { get; set; } = string.Empty;
    }

    public class ResetPasswordRequest
    {
        public string Email { get; set; } = string.Empty;
        public string MaOTP { get; set; } = string.Empty;
        public string MatKhauMoi { get; set; } = string.Empty;
    }
}
