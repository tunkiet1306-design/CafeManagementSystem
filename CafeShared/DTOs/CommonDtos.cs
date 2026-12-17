using System;
using System.Collections.Generic;
using System.Text;

namespace CafeShared.DTOs
{
    internal class CommonDtos
    {
    }
    public class ApiResponse<T>
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public T? Data { get; set; }

        public static ApiResponse<T> Ok(T data, string message = "Thành công")
            => new() { Success = true, Message = message, Data = data };

        public static ApiResponse<T> Fail(string message)
            => new() { Success = false, Message = message };
    }
    public class TableDto
    {
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string TrangThai { get; set; } = string.Empty;
        public int? ActiveCustomerId { get; set; }
    }
    public class CategoryDto
    {
        public int MaDM { get; set; }
        public string TenDM { get; set; } = string.Empty;
    }
    public class MenuItemDto
    {
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public decimal DonGia { get; set; }
        public int MaDM { get; set; }
        public string TenDM { get; set; } = string.Empty;
        public string? HinhAnh { get; set; }
        public string TrangThai { get; set; } = string.Empty;
    }
    public class ToppingDto
    {
        public int MaTopping { get; set; }
        public string TenTopping { get; set; } = string.Empty;
        public decimal DonGia { get; set; }
        public List<int> CategoryIds { get; set; } = new();
    }

    public class NotificationHistoryDto
    {
        public int MaTB { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Kind { get; set; } = "Info";
        public string? TargetTab { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool IsRead { get; set; }
    }
}
