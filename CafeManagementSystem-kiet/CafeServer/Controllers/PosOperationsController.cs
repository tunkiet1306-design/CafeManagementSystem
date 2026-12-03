using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/pos")]
    public class PosOperationsController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;

        public PosOperationsController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        // ==================== UC10: TIẾP NHẬN, DUYỆT ĐƠN TRỪ KHO & HỦY HOÀN KHO ====================

        [HttpGet("orders")]
        public async Task<IActionResult> GetOrders([FromQuery] string? status)
        {
            var query = _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .Where(h => h.TrangThaiDon != OrderStatus.DaThanhToan && h.TrangThaiDon != OrderStatus.DaHuy);

            if (!string.IsNullOrWhiteSpace(status) && !status.Equals("All", StringComparison.OrdinalIgnoreCase))
            {
                string s = status.Trim();
                query = query.Where(h => h.TrangThaiDon == s);
            }

            var list = await query
                .OrderBy(h => h.TrangThaiDon == OrderStatus.ChoXacNhan ? 0 : (h.TrangThaiDon == OrderStatus.DangPhaChe ? 1 : 2))
                .ThenBy(h => h.NgayLap)
                .ToListAsync();

            var result = list.Select(MapOrderDto).ToList();
            return Ok(ApiResponse<List<OrderDto>>.Ok(result));
        }

        [HttpPost("approve-order/{maHD}")]
        public async Task<IActionResult> ApproveOrder(int maHD, [FromBody] ApproveOrderRequest? req = null)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var hd = await _db.HoaDons
                    .Include(h => h.Ban)
                    .Include(h => h.KhachHang)
                    .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                    .FirstOrDefaultAsync(h => h.MaHD == maHD);

                if (hd == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<OrderActionResultDto>.Fail($"Không tìm thấy đơn hàng #{maHD}."));
                }

                if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                {
                    await tx.RollbackAsync();
                    return Conflict(ApiResponse<OrderActionResultDto>.Fail(
                        $"Đơn #{maHD} hiện đang ở trạng thái '{hd.TrangThaiDon}', không thể duyệt lại."));
                }

                var neededIngredients = await CalculateRequiredIngredientsAsync(hd.ChiTietHoaDons);
                var lowStockWarnings = new List<LowStockWarningEvent>();

                if (neededIngredients.Count > 0)
                {
                    var nlIds = neededIngredients.Keys.OrderBy(x => x).ToList();
                    var lockedIngredients = new Dictionary<int, NguyenLieu>();

                    foreach (int maNL in nlIds)
                    {
                        var nl = await _db.NguyenLieus
                            .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                            .FirstOrDefaultAsync();
                        if (nl != null)
                            lockedIngredients[maNL] = nl;
                    }

                    foreach (var (maNL, requiredQty) in neededIngredients)
                    {
                        if (!lockedIngredients.TryGetValue(maNL, out var nl))
                            continue;

                        if (nl.SoLuongTon < requiredQty)
                        {
                            await tx.RollbackAsync();
                            return Conflict(ApiResponse<OrderActionResultDto>.Fail(
                                $"Không đủ nguyên liệu '{nl.TenNL}' trong kho (Còn {nl.SoLuongTon:0.##} {nl.DonViTinh}, cần {requiredQty:0.##} {nl.DonViTinh})."));
                        }
                    }

                    foreach (var (maNL, requiredQty) in neededIngredients)
                    {
                        if (!lockedIngredients.TryGetValue(maNL, out var nl))
                            continue;

                        nl.SoLuongTon -= requiredQty;
                        if (nl.SoLuongTon <= nl.MucToiThieu)
                        {
                            lowStockWarnings.Add(new LowStockWarningEvent
                            {
                                MaNL = nl.MaNL,
                                TenNL = nl.TenNL,
                                DonViTinh = nl.DonViTinh,
                                SoLuongTon = nl.SoLuongTon,
                                MucToiThieu = nl.MucToiThieu,
                                Message = $"{nl.TenNL} chỉ còn {nl.SoLuongTon:0.##} {nl.DonViTinh} (ngưỡng tối thiểu {nl.MucToiThieu:0.##} {nl.DonViTinh})."
                            });
                        }
                    }
                }

                hd.TrangThaiDon = OrderStatus.DangPhaChe;
                if (req != null && req.MaNV > 0)
                    hd.MaNV = req.MaNV;

                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                var orderDto = MapOrderDto(hd);
                string tenBan = hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}";
                var statusEvt = new OrderStatusChangedEvent
                {
                    MaHD = hd.MaHD,
                    MaBan = hd.MaBan,
                    TrangThaiDon = hd.TrangThaiDon,
                    Message = $"Đơn #{hd.MaHD} ({tenBan}) đã được duyệt và chuyển xuống Pha chế (KDS)."
                };

                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.PushToKDS, orderDto);
                await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);

                foreach (var warn in lowStockWarnings)
                {
                    await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.LowStockWarning, warn);
                }

                return Ok(ApiResponse<OrderActionResultDto>.Ok(new OrderActionResultDto
                {
                    MaHD = hd.MaHD,
                    TrangThaiDon = hd.TrangThaiDon,
                    Message = $"Đã duyệt đơn #{hd.MaHD}, trừ tồn kho tự động và đẩy xuống KDS.",
                    LowStockWarnings = lowStockWarnings
                }, $"Đã duyệt đơn #{hd.MaHD} và chuyển xuống KDS!"));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<OrderActionResultDto>.Fail($"Lỗi duyệt đơn: {ex.Message}"));
            }
        }

        [HttpPost("cancel-order/{maHD}")]
        public async Task<IActionResult> CancelOrder(int maHD, [FromBody] CancelOrderRequest? req = null)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var hd = await _db.HoaDons
                    .Include(h => h.Ban)
                    .Include(h => h.ChiTietHoaDons)
                    .FirstOrDefaultAsync(h => h.MaHD == maHD);

                if (hd == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<OrderActionResultDto>.Fail($"Không tìm thấy đơn hàng #{maHD}."));
                }

                if (hd.TrangThaiDon != OrderStatus.ChoXacNhan && hd.TrangThaiDon != OrderStatus.DangPhaChe)
                {
                    await tx.RollbackAsync();
                    return BadRequest(ApiResponse<OrderActionResultDto>.Fail(
                        $"Không thể hủy đơn #{maHD} vì đơn đang ở trạng thái '{hd.TrangThaiDon}'."));
                }

                bool wasApproved = hd.TrangThaiDon == OrderStatus.DangPhaChe;
                if (wasApproved)
                {
                    var restoreIngredients = await CalculateRequiredIngredientsAsync(hd.ChiTietHoaDons);
                    foreach (var maNL in restoreIngredients.Keys.OrderBy(x => x))
                    {
                        var nl = await _db.NguyenLieus
                            .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                            .FirstOrDefaultAsync();
                        if (nl != null)
                            nl.SoLuongTon += restoreIngredients[maNL];
                    }
                }

                hd.TrangThaiDon = OrderStatus.DaHuy;
                if (req != null && req.MaNV > 0)
                    hd.MaNV = req.MaNV;

                await _db.SaveChangesAsync();

                // Nếu bàn không còn đơn nào đang hoạt động -> giải phóng bàn về Trống
                bool hasOtherActive = await _db.HoaDons.AnyAsync(h =>
                    h.MaBan == hd.MaBan &&
                    h.MaHD != hd.MaHD &&
                    h.TrangThaiDon != OrderStatus.DaThanhToan &&
                    h.TrangThaiDon != OrderStatus.DaHuy);

                bool tableReleased = false;
                if (!hasOtherActive && hd.Ban != null && hd.Ban.TrangThai != TableStatus.Trong)
                {
                    hd.Ban.TrangThai = TableStatus.Trong;
                    tableReleased = true;
                    await _db.SaveChangesAsync();
                }

                await tx.CommitAsync();

                string tenBan = hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}";
                string reasonSuffix = string.IsNullOrWhiteSpace(req?.LyDo) ? "" : $" (Lý do: {req.LyDo.Trim()})";
                string msg = wasApproved
                    ? $"Đã hủy đơn #{hd.MaHD} ({tenBan}) và hoàn trả nguyên liệu về kho{reasonSuffix}."
                    : $"Đã từ chối/hủy đơn #{hd.MaHD} ({tenBan}){reasonSuffix}.";

                var evt = new OrderStatusChangedEvent
                {
                    MaHD = hd.MaHD,
                    MaBan = hd.MaBan,
                    TrangThaiDon = hd.TrangThaiDon,
                    Message = msg
                };

                await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);

                if (tableReleased && hd.Ban != null)
                {
                    await BroadcastTableStatusAsync(hd.Ban);
                }

                return Ok(ApiResponse<OrderActionResultDto>.Ok(new OrderActionResultDto
                {
                    MaHD = hd.MaHD,
                    TrangThaiDon = hd.TrangThaiDon,
                    Message = msg
                }, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<OrderActionResultDto>.Fail($"Lỗi hủy đơn: {ex.Message}"));
            }
        }

        // ==================== UC12: SƠ ĐỒ BÀN (CHI TIẾT / CHUYỂN / GỘP / TÁCH / GIẢI PHÓNG) ====================

        [HttpGet("tables/{maBan}/detail")]
        public async Task<IActionResult> GetTableDetail(int maBan)
        {
            var table = await _db.Bans.FindAsync(maBan);
            if (table == null)
                return NotFound(ApiResponse<PosTableDetailDto>.Fail("Không tìm thấy bàn."));

            var activeOrders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .Where(h => h.MaBan == maBan
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .OrderBy(h => h.NgayLap)
                .ToListAsync();

            var orderDtos = activeOrders.Select(MapOrderDto).ToList();
            decimal tongTien = orderDtos.Sum(o => Math.Max(0m, o.TongTien - o.TienGiam));

            return Ok(ApiResponse<PosTableDetailDto>.Ok(new PosTableDetailDto
            {
                Table = new TableDto { MaBan = table.MaBan, TenBan = table.TenBan, TrangThai = table.TrangThai },
                ActiveOrders = orderDtos,
                SoDonChoXacNhan = orderDtos.Count(o => o.TrangThaiDon == OrderStatus.ChoXacNhan),
                SoDonDangPhaChe = orderDtos.Count(o => o.TrangThaiDon == OrderStatus.DangPhaChe),
                SoDonDaHoanThanh = orderDtos.Count(o => o.TrangThaiDon == OrderStatus.DaHoanThanh),
                TongTienTamTinh = tongTien
            }));
        }

        [HttpPost("tables/move")]
        public async Task<IActionResult> MoveTable([FromBody] MoveTableRequest req)
        {
            if (req.FromMaBan == req.ToMaBan)
                return BadRequest(ApiResponse<TableOperationResultDto>.Fail("Bàn nguồn và bàn đích phải khác nhau."));

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var (fromTable, toTable) = await LockTwoTablesAsync(req.FromMaBan, req.ToMaBan);
                if (fromTable == null || toTable == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<TableOperationResultDto>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                }

                if (toTable.TrangThai != TableStatus.Trong)
                {
                    await tx.RollbackAsync();
                    return Conflict(ApiResponse<TableOperationResultDto>.Fail($"{toTable.TenBan} không còn trống để chuyển sang."));
                }

                var activeOrders = await _db.HoaDons
                    .Where(h => h.MaBan == req.FromMaBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .ToListAsync();

                if (activeOrders.Count == 0 && fromTable.TrangThai == TableStatus.Trong)
                {
                    await tx.RollbackAsync();
                    return BadRequest(ApiResponse<TableOperationResultDto>.Fail($"{fromTable.TenBan} đang trống, không có dữ liệu để chuyển."));
                }

                foreach (var hd in activeOrders)
                    hd.MaBan = req.ToMaBan;

                string oldStatus = fromTable.TrangThai == TableStatus.Trong ? TableStatus.DangPhucVu : fromTable.TrangThai;
                toTable.TrangThai = oldStatus;
                fromTable.TrangThai = TableStatus.Trong;

                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                await BroadcastTableStatusAsync(fromTable);
                await BroadcastTableStatusAsync(toTable);
                await BroadcastOrdersUpdatedForKdsAndClientsAsync(activeOrders, toTable.TenBan);

                string msg = $"Đã chuyển toàn bộ đơn từ {fromTable.TenBan} sang {toTable.TenBan}.";
                return Ok(ApiResponse<TableOperationResultDto>.Ok(new TableOperationResultDto
                {
                    SourceMaBan = fromTable.MaBan,
                    TargetMaBan = toTable.MaBan,
                    Message = msg
                }, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<TableOperationResultDto>.Fail($"Lỗi chuyển bàn: {ex.Message}"));
            }
        }

        [HttpPost("tables/merge")]
        public async Task<IActionResult> MergeTable([FromBody] MergeTableRequest req)
        {
            if (req.SourceMaBan == req.TargetMaBan)
                return BadRequest(ApiResponse<TableOperationResultDto>.Fail("Không thể gộp cùng một bàn."));

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var (sourceTable, targetTable) = await LockTwoTablesAsync(req.SourceMaBan, req.TargetMaBan);
                if (sourceTable == null || targetTable == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<TableOperationResultDto>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                }

                if (targetTable.TrangThai == TableStatus.Trong)
                {
                    await tx.RollbackAsync();
                    return BadRequest(ApiResponse<TableOperationResultDto>.Fail(
                        $"{targetTable.TenBan} đang trống. Vui lòng dùng chức năng Chuyển bàn thay cho Gộp bàn."));
                }

                var sourceOrders = await _db.HoaDons
                    .Where(h => h.MaBan == req.SourceMaBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .ToListAsync();

                foreach (var hd in sourceOrders)
                    hd.MaBan = req.TargetMaBan;

                sourceTable.TrangThai = TableStatus.Trong;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                await BroadcastTableStatusAsync(sourceTable);
                await BroadcastTableStatusAsync(targetTable);
                await BroadcastOrdersUpdatedForKdsAndClientsAsync(sourceOrders, targetTable.TenBan);

                string msg = $"Đã gộp {sourceOrders.Count} đơn từ {sourceTable.TenBan} vào {targetTable.TenBan}.";
                return Ok(ApiResponse<TableOperationResultDto>.Ok(new TableOperationResultDto
                {
                    SourceMaBan = sourceTable.MaBan,
                    TargetMaBan = targetTable.MaBan,
                    Message = msg
                }, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<TableOperationResultDto>.Fail($"Lỗi gộp bàn: {ex.Message}"));
            }
        }

        [HttpPost("tables/split")]
        public async Task<IActionResult> SplitTable([FromBody] SplitTableRequest req)
        {
            if (req.SourceMaBan == req.TargetMaBan)
                return BadRequest(ApiResponse<TableOperationResultDto>.Fail("Bàn nguồn và bàn đích phải khác nhau."));

            if (req.Items == null || req.Items.Count == 0)
                return BadRequest(ApiResponse<TableOperationResultDto>.Fail("Vui lòng chọn ít nhất 1 món để tách sang bàn mới."));

            var groupedItems = req.Items
                .GroupBy(x => x.MaCTHD)
                .Select(g => new { MaCTHD = g.Key, SoLuongTach = g.Sum(i => i.SoLuongTach) })
                .ToList();

            if (groupedItems.Any(x => x.SoLuongTach <= 0))
                return BadRequest(ApiResponse<TableOperationResultDto>.Fail("Số lượng tách phải lớn hơn 0."));

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var (sourceTable, targetTable) = await LockTwoTablesAsync(req.SourceMaBan, req.TargetMaBan);
                if (sourceTable == null || targetTable == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<TableOperationResultDto>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                }

                if (targetTable.TrangThai != TableStatus.Trong)
                {
                    await tx.RollbackAsync();
                    return Conflict(ApiResponse<TableOperationResultDto>.Fail($"{targetTable.TenBan} không còn trống."));
                }

                var activeOrders = await _db.HoaDons
                    .Include(h => h.ChiTietHoaDons)
                    .Where(h => h.MaBan == req.SourceMaBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .OrderBy(h => h.NgayLap)
                    .ToListAsync();

                var lineMap = activeOrders.SelectMany(h => h.ChiTietHoaDons).ToDictionary(c => c.MaCTHD);
                var splitEntries = new List<(ChiTietHoaDon SourceLine, HoaDon SourceOrder, int Qty)>();

                foreach (var itemReq in groupedItems)
                {
                    if (!lineMap.TryGetValue(itemReq.MaCTHD, out var cthd))
                    {
                        await tx.RollbackAsync();
                        return BadRequest(ApiResponse<TableOperationResultDto>.Fail($"Không tìm thấy chi tiết món #{itemReq.MaCTHD} trên {sourceTable.TenBan}."));
                    }

                    if (itemReq.SoLuongTach > cthd.SoLuong)
                    {
                        await tx.RollbackAsync();
                        return BadRequest(ApiResponse<TableOperationResultDto>.Fail(
                            $"Số lượng tách ({itemReq.SoLuongTach}) vượt quá số lượng hiện có ({cthd.SoLuong})."));
                    }

                    var parentOrder = activeOrders.First(o => o.MaHD == cthd.MaHD);
                    splitEntries.Add((cthd, parentOrder, itemReq.SoLuongTach));
                }

                // Nhóm theo trạng thái đơn gốc để giữ nguyên trạng thái pha chế trên bàn mới
                var createdOrders = new List<HoaDon>();
                foreach (var statusGroup in splitEntries.GroupBy(e => new { e.SourceOrder.TrangThaiDon, e.SourceOrder.MaKH, e.SourceOrder.MaNV }))
                {
                    decimal newTotal = statusGroup.Sum(x => (x.SourceLine.DonGia + x.SourceLine.GiaTopping) * x.Qty);
                    var newOrder = new HoaDon
                    {
                        NgayLap = DateTime.Now,
                        TongTien = newTotal,
                        MaNV = req.MaNV > 0 ? req.MaNV : statusGroup.Key.MaNV,
                        MaKH = statusGroup.Key.MaKH,
                        MaBan = req.TargetMaBan,
                        TrangThaiDon = statusGroup.Key.TrangThaiDon,
                        TienGiam = 0
                    };

                    foreach (var entry in statusGroup)
                    {
                        newOrder.ChiTietHoaDons.Add(new ChiTietHoaDon
                        {
                            MaMon = entry.SourceLine.MaMon,
                            SoLuong = entry.Qty,
                            DonGia = entry.SourceLine.DonGia,
                            GiaTopping = entry.SourceLine.GiaTopping,
                            GhiChu = entry.SourceLine.GhiChu
                        });

                        entry.SourceLine.SoLuong -= entry.Qty;
                        if (entry.SourceLine.SoLuong <= 0)
                            _db.ChiTietHoaDons.Remove(entry.SourceLine);
                    }

                    _db.HoaDons.Add(newOrder);
                    createdOrders.Add(newOrder);
                }

                int remainingSourceOrders = 0;
                var removedSourceOrders = new List<HoaDon>();
                foreach (var oldOrder in activeOrders)
                {
                    var remainingLines = oldOrder.ChiTietHoaDons.Where(c => c.SoLuong > 0).ToList();
                    if (remainingLines.Count == 0)
                    {
                        removedSourceOrders.Add(oldOrder);
                        _db.HoaDons.Remove(oldOrder);
                    }
                    else
                    {
                        oldOrder.TongTien = remainingLines.Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
                        remainingSourceOrders++;
                    }
                }

                targetTable.TrangThai = TableStatus.DangPhucVu;
                if (remainingSourceOrders == 0)
                    sourceTable.TrangThai = TableStatus.Trong;

                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                await BroadcastTableStatusAsync(sourceTable);
                await BroadcastTableStatusAsync(targetTable);
                await BroadcastOrdersUpdatedForKdsAndClientsAsync(createdOrders, targetTable.TenBan);
                foreach (var removedOrder in removedSourceOrders)
                {
                    var rmEvt = new OrderStatusChangedEvent
                    {
                        MaHD = removedOrder.MaHD,
                        MaBan = sourceTable.MaBan,
                        TrangThaiDon = OrderStatus.DaHuy,
                        Message = $"Đơn #{removedOrder.MaHD} đã được tách sang {targetTable.TenBan}."
                    };
                    await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, rmEvt);
                    await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, rmEvt);
                }

                string msg = $"Đã tách {groupedItems.Sum(x => x.SoLuongTach)} phần món từ {sourceTable.TenBan} sang {targetTable.TenBan}.";
                return Ok(ApiResponse<TableOperationResultDto>.Ok(new TableOperationResultDto
                {
                    SourceMaBan = sourceTable.MaBan,
                    TargetMaBan = targetTable.MaBan,
                    Message = msg
                }, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<TableOperationResultDto>.Fail($"Lỗi tách bàn: {ex.Message}"));
            }
        }

        [HttpPost("tables/force-release/{maBan}")]
        public async Task<IActionResult> ForceReleaseTable(int maBan, [FromBody] ForceReleaseTableRequest? req = null)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var table = await _db.Bans
                    .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {maBan}")
                    .FirstOrDefaultAsync();

                if (table == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<TableOperationResultDto>.Fail("Không tìm thấy bàn."));
                }

                bool hasActive = await _db.HoaDons.AnyAsync(h =>
                    h.MaBan == maBan &&
                    h.TrangThaiDon != OrderStatus.DaThanhToan &&
                    h.TrangThaiDon != OrderStatus.DaHuy);

                if (hasActive)
                {
                    await tx.RollbackAsync();
                    return Conflict(ApiResponse<TableOperationResultDto>.Fail(
                        $"{table.TenBan} đang có đơn hàng chưa thanh toán, không thể giải phóng cưỡng bức."));
                }

                table.TrangThai = TableStatus.Trong;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                await BroadcastTableStatusAsync(table);

                string msg = $"Đã giải phóng {table.TenBan} về trạng thái Trống.";
                return Ok(ApiResponse<TableOperationResultDto>.Ok(new TableOperationResultDto
                {
                    SourceMaBan = table.MaBan,
                    TargetMaBan = table.MaBan,
                    Message = msg
                }, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<TableOperationResultDto>.Fail($"Lỗi giải phóng bàn: {ex.Message}"));
            }
        }

        // ==================== UC13: YÊU CẦU HỖ TRỢ TẠI BÀN ====================

        [HttpGet("support-requests")]
        public async Task<IActionResult> GetSupportRequests([FromQuery] string? status = "ChoXuLy")
        {
            var query = _db.YeuCauHoTros.Include(y => y.Ban).AsQueryable();

            if (!string.IsNullOrWhiteSpace(status) && !status.Equals("All", StringComparison.OrdinalIgnoreCase))
            {
                string st = status.Trim();
                query = query.Where(y => y.TrangThai == st);
            }

            var list = await query
                .OrderBy(y => y.TrangThai == "ChoXuLy" ? 0 : 1)
                .ThenBy(y => y.ThoiGianGui)
                .Select(y => new SupportRequestDto
                {
                    MaYC = y.MaYC,
                    MaBan = y.MaBan,
                    TenBan = y.Ban != null ? y.Ban.TenBan : $"Bàn {y.MaBan}",
                    NoiDungYeuCau = y.NoiDungYeuCau,
                    ThoiGianGui = y.ThoiGianGui,
                    TrangThai = y.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<SupportRequestDto>>.Ok(list));
        }

        [HttpPost("support-requests/{maYC}/resolve")]
        public async Task<IActionResult> ResolveSupportRequest(int maYC, [FromBody] ResolveSupportRequest? req = null)
        {
            var entity = await _db.YeuCauHoTros.Include(y => y.Ban).FirstOrDefaultAsync(y => y.MaYC == maYC);
            if (entity == null)
                return NotFound(ApiResponse<SupportRequestDto>.Fail("Không tìm thấy yêu cầu hỗ trợ."));

            entity.TrangThai = "DaXuLy";
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<SupportRequestDto>.Ok(new SupportRequestDto
            {
                MaYC = entity.MaYC,
                MaBan = entity.MaBan,
                TenBan = entity.Ban?.TenBan ?? $"Bàn {entity.MaBan}",
                NoiDungYeuCau = entity.NoiDungYeuCau,
                ThoiGianGui = entity.ThoiGianGui,
                TrangThai = entity.TrangThai
            }, $"Đã hoàn tất xử lý yêu cầu #{entity.MaYC}."));
        }

        // ==================== PRIVATE HELPERS ====================

        private async Task<Dictionary<int, decimal>> CalculateRequiredIngredientsAsync(IEnumerable<ChiTietHoaDon> details)
        {
            var detailList = details.ToList();
            var monIds = detailList.Select(d => d.MaMon).Distinct().ToList();

            var recipes = await _db.CongThucDinhLuongs
                .Where(r => monIds.Contains(r.MaMon))
                .ToListAsync();

            var allToppings = await _db.Toppings.ToListAsync();
            var toppingByName = allToppings.ToDictionary(t => t.TenTopping.Trim(), t => t.MaTopping, StringComparer.OrdinalIgnoreCase);

            var toppingRecipes = await _db.NguyenLieuToppings.ToListAsync();

            var needed = new Dictionary<int, decimal>();

            foreach (var item in detailList)
            {
                foreach (var r in recipes.Where(x => x.MaMon == item.MaMon))
                {
                    needed[r.MaNL] = needed.GetValueOrDefault(r.MaNL) + (r.SoLuongCan * item.SoLuong);
                }

                foreach (string toppingName in ParseToppingNames(item.GhiChu))
                {
                    if (toppingByName.TryGetValue(toppingName, out int maTopping))
                    {
                        foreach (var tr in toppingRecipes.Where(x => x.MaTopping == maTopping))
                        {
                            needed[tr.MaNL] = needed.GetValueOrDefault(tr.MaNL) + (tr.SoLuongCan * item.SoLuong);
                        }
                    }
                }
            }

            return needed;
        }

        private static IEnumerable<string> ParseToppingNames(string? ghiChu)
        {
            if (string.IsNullOrWhiteSpace(ghiChu)) yield break;

            foreach (string part in ghiChu.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.StartsWith("Topping:", StringComparison.OrdinalIgnoreCase))
                {
                    string rawList = trimmed["Topping:".Length..];
                    foreach (string name in rawList.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string t = name.Trim();
                        if (!string.IsNullOrEmpty(t)) yield return t;
                    }
                }
            }
        }

        private async Task<(Ban? First, Ban? Second)> LockTwoTablesAsync(int firstId, int secondId)
        {
            int minId = Math.Min(firstId, secondId);
            int maxId = Math.Max(firstId, secondId);

            var tMin = await _db.Bans.FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {minId}").FirstOrDefaultAsync();
            var tMax = await _db.Bans.FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {maxId}").FirstOrDefaultAsync();

            return firstId == minId ? (tMin, tMax) : (tMax, tMin);
        }

        private Task BroadcastTableStatusAsync(Ban table)
        {
            return _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                TrangThai = table.TrangThai
            });
        }

        private async Task BroadcastOrdersUpdatedForKdsAndClientsAsync(List<HoaDon> orders, string newTableName)
        {
            foreach (var hd in orders)
            {
                var evt = new OrderStatusChangedEvent
                {
                    MaHD = hd.MaHD,
                    MaBan = hd.MaBan,
                    TrangThaiDon = hd.TrangThaiDon,
                    Message = $"Đơn #{hd.MaHD} đã cập nhật sang {newTableName}."
                };
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            }
        }

        private static OrderDto MapOrderDto(HoaDon h) => new()
        {
            MaHD = h.MaHD,
            NgayLap = h.NgayLap,
            MaBan = h.MaBan,
            TenBan = h.Ban?.TenBan ?? $"Bàn {h.MaBan}",
            MaKH = h.MaKH,
            TenKH = h.KhachHang?.TenKH ?? "Khách lẻ",
            TongTien = h.TongTien,
            TienGiam = h.TienGiam,
            TrangThaiDon = h.TrangThaiDon,
            PhuongThucTT = h.PhuongThucTT,
            Items = h.ChiTietHoaDons.Select(c => new OrderItemDto
            {
                MaCTHD = c.MaCTHD,
                MaMon = c.MaMon,
                TenMon = c.MonAn?.TenMon ?? $"Món #{c.MaMon}",
                SoLuong = c.SoLuong,
                DonGia = c.DonGia,
                GiaTopping = c.GiaTopping,
                GhiChu = c.GhiChu
            }).ToList()
        };
    }
}
