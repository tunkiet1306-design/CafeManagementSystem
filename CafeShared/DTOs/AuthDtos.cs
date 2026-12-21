using System;
using System.Collections.Generic;
using System.Text;

namespace CafeShared.DTOs
{
    public static class LivenessChallenges
    {
        public const string TurnLeft = "TURN_LEFT";
        public const string TurnRight = "TURN_RIGHT";
        public const string TiltHead = "TILT_HEAD";

        public static readonly string[] All = { TurnLeft, TurnRight, TiltHead };

        public static string PickRandom()
            => All[Random.Shared.Next(All.Length)];

        public static bool IsValid(string? code)
            => !string.IsNullOrWhiteSpace(code) &&
               All.Any(c => c.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));

        public static string Normalize(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return TurnLeft;
            string upper = code.Trim().ToUpperInvariant();
            return All.Contains(upper) ? upper : TurnLeft;
        }

        public static string GetInstruction(string? code) => Normalize(code) switch
        {
            TurnLeft => "Xoay đầu nhẹ sang TRÁI",
            TurnRight => "Xoay đầu nhẹ sang PHẢI",
            TiltHead => "Nghiêng đầu nhẹ sang một bên",
            _ => "Xoay đầu nhẹ sang TRÁI"
        };

        public static string GetDirectionArrow(string? code) => Normalize(code) switch
        {
            TurnLeft => "⬅",
            TurnRight => "➡",
            TiltHead => "↻",
            _ => "⬅"
        };
    }

    public class LivenessChallengeDto
    {
        public bool RequireLivenessForWebcam { get; set; }
        public string Challenge { get; set; } = LivenessChallenges.TurnLeft;
        public string Instruction { get; set; } = LivenessChallenges.GetInstruction(LivenessChallenges.TurnLeft);
    }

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

        // Xác thực danh tính khuôn mặt 2 bước & tự động vào ca cho Nhân viên
        public bool RequiresFaceVerification { get; set; }
        public bool HasRegisteredFace { get; set; }
        public bool IsFirstTimeAdminEnroll { get; set; }
        public bool AllowPhotoUploadFallback { get; set; }
        public bool RequireLivenessForWebcam { get; set; }
        public string? LivenessChallenge { get; set; }
        public string? LivenessInstruction { get; set; }
        public string? FaceChallengeToken { get; set; }
        public bool IsAlreadyInShift { get; set; }
        public string? SuggestedShiftName { get; set; }
        public bool AutoCheckedIn { get; set; }
        public string? AutoCheckInMessage { get; set; }
        public double? FaceSimilarityScore { get; set; }
        public bool LivenessVerified { get; set; }
        public ShiftAttendanceDto? ActiveShift { get; set; }
    }

    public class FaceLoginVerifyRequest
    {
        public string FaceChallengeToken { get; set; } = string.Empty;
        public string? AnhKhuonMatBase64 { get; set; }
        public List<string>? LivenessFramesBase64 { get; set; }
        public string? LivenessChallenge { get; set; }
        public string PhotoSource { get; set; } = "Webcam"; // "Webcam" | "Upload"
        public string? TenCa { get; set; }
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
