using System.Reflection;
using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Forms.Customer;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CustomerMenuUiTests
{
    [STATestMethod]
    public void SearchMatchesCategoryName()
    {
        var previousUser = AppSession.CurrentUser;
        AppSession.CurrentUser = new LoginResponse { FullName = "Test customer" };

        try
        {
            using var form = new FrmCustomerMain(isTakeaway: true);
            var menu = GetPrivateField<List<MenuItemDto>>(form, "_allMenu");
            menu.Add(new MenuItemDto
            {
                TenMon = "Latte",
                TenDM = "Cà phê",
                DonGia = 35000
            });

            GetPrivateField<TextBox>(form, "txtSearch").Text = "Cà phê";

            var menuPanel = GetPrivateField<FlowLayoutPanel>(form, "flpMenuItems");
            Assert.AreEqual(1, menuPanel.Controls.OfType<RoundedPanel>().Count());
        }
        finally
        {
            AppSession.CurrentUser = previousUser;
        }
    }

    [STATestMethod]
    public void MenuCardShowsFullItemNameWithoutEllipsis()
    {
        var previousUser = AppSession.CurrentUser;
        AppSession.CurrentUser = new LoginResponse { FullName = "Test customer" };

        try
        {
            using var form = new FrmCustomerMain(isTakeaway: true);
            const string name = "Cà phê sữa đá rang xay hạt Arabica đặc biệt";
            GetPrivateField<List<MenuItemDto>>(form, "_allMenu").Add(new MenuItemDto
            {
                TenMon = name,
                TenDM = "Cà phê",
                DonGia = 35000
            });

            InvokePrivateMethod(form, "RenderMenuItems");

            var card = GetPrivateField<FlowLayoutPanel>(form, "flpMenuItems").Controls.OfType<RoundedPanel>().Single();
            var nameLabel = card.Controls.OfType<Label>().Single(label => label.Text == name);
            Assert.IsFalse(nameLabel.AutoEllipsis);
            Assert.IsTrue(nameLabel.Height >= TextRenderer.MeasureText(
                nameLabel.Text, nameLabel.Font, new Size(nameLabel.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
        }
        finally
        {
            AppSession.CurrentUser = previousUser;
        }
    }

    [STATestMethod]
    public void CartShowsFullLongItemName()
    {
        var previousUser = AppSession.CurrentUser;
        AppSession.CurrentUser = new LoginResponse { FullName = "Test customer" };

        try
        {
            using var form = new FrmCustomerMain(isTakeaway: true);
            GetPrivateField<List<CartLineItem>>(form, "_cart").Add(new CartLineItem
            {
                TenMon = "Cà phê sữa đá rang xay hạt Arabica đặc biệt",
                BasePrice = 35000
            });
            InvokePrivateMethod(form, "RenderCart");

            var cart = GetPrivateField<FlowLayoutPanel>(form, "flpCart");
            var row = cart.Controls.OfType<RoundedPanel>().Single();
            var nameLabel = row.Controls.OfType<Label>().Single(label => label.Text.StartsWith("Cà phê sữa đá", StringComparison.Ordinal));
            Assert.IsFalse(nameLabel.AutoEllipsis);
            Assert.IsTrue(nameLabel.Height >= TextRenderer.MeasureText(
                nameLabel.Text, nameLabel.Font, new Size(nameLabel.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
        }
        finally
        {
            AppSession.CurrentUser = previousUser;
        }
    }

    [STATestMethod]
    public void OrderTrackingShowsFullLongItemNameAndNote()
    {
        var previousUser = AppSession.CurrentUser;
        AppSession.CurrentUser = new LoginResponse { FullName = "Test customer" };

        try
        {
            using var form = new FrmCustomerMain(isTakeaway: true);
            var order = new OrderDto
            {
                TrangThaiDon = "DangPhaChe",
                Items =
                {
                    new OrderItemDto
                    {
                        TenMon = "Cà phê sữa đá rang xay hạt Arabica đặc biệt",
                        SoLuong = 1,
                        GhiChu = "Ít đá, không đường, ghi chú dài để kiểm tra hiển thị đầy đủ khi nội dung vượt quá một dòng và cần được xuống nhiều dòng liên tiếp."
                    }
                }
            };
            var method = form.GetType().GetMethod("CreateOrderTrackCard", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method);
            var card = (RoundedPanel)method.Invoke(form, new object[] { order })!;
            var itemLabel = card.Controls.OfType<Label>().Single(label => label.Text.StartsWith("• Cà phê sữa đá", StringComparison.Ordinal));
            Assert.IsFalse(itemLabel.AutoEllipsis);
            Assert.IsTrue(itemLabel.Height >= TextRenderer.MeasureText(
                itemLabel.Text, itemLabel.Font, new Size(itemLabel.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
        }
        finally
        {
            AppSession.CurrentUser = previousUser;
        }
    }

    [STATestMethod]
    public void MenuLoadFailureIsDifferentFromNoMatchingItems()
    {
        var previousUser = AppSession.CurrentUser;
        AppSession.CurrentUser = new LoginResponse { FullName = "Test customer" };

        try
        {
            using var form = new FrmCustomerMain(isTakeaway: true);
            InvokePrivateMethod(form, "RenderMenuItems");
            var menuPanel = GetPrivateField<FlowLayoutPanel>(form, "flpMenuItems");
            Assert.AreEqual("Không tìm thấy món phù hợp với từ khóa.", menuPanel.Controls.OfType<Label>().Single().Text);

            var loadFailedField = form.GetType().GetField("_menuLoadFailed", BindingFlags.Instance | BindingFlags.NonPublic);
            loadFailedField?.SetValue(form, true);
            InvokePrivateMethod(form, "RenderMenuItems");

            Assert.AreEqual("Không thể tải thực đơn. Vui lòng thử lại.", menuPanel.Controls.OfType<Label>().Single().Text);
        }
        finally
        {
            AppSession.CurrentUser = previousUser;
        }
    }

    [STATestMethod]
    public void AdminMenuGridWrapsLongItemNames()
    {
        using var adminMenu = new UcAdminMenu();
        var grid = GetPrivateField<DataGridView>(adminMenu, "dgvItems");
        var nameColumn = grid.Columns["TenMon"];

        Assert.IsNotNull(nameColumn);
        Assert.AreEqual(DataGridViewTriState.True, nameColumn.DefaultCellStyle.WrapMode);
        Assert.AreEqual(DataGridViewAutoSizeRowsMode.DisplayedCells, grid.AutoSizeRowsMode);
    }

    [STATestMethod]
    public void AdminMenuEditorShowsImagePreview()
    {
        using var adminMenu = new UcAdminMenu();
        var preview = GetPrivateField<PictureBox>(adminMenu, "picItemImagePreview");

        Assert.AreEqual(PictureBoxSizeMode.Zoom, preview.SizeMode);
        Assert.IsTrue(preview.Visible);
    }

    [STATestMethod]
    public void AdminMenuPreviewDisplaysDecodedImage()
    {
        using var adminMenu = new UcAdminMenu();
        using var source = new Bitmap(12, 8);
        using var stream = new MemoryStream();
        source.Save(stream, System.Drawing.Imaging.ImageFormat.Png);

        var method = adminMenu.GetType().GetMethod("ShowItemImagePreview", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method);
        method.Invoke(adminMenu, new object[] { stream.ToArray() });

        var preview = GetPrivateField<PictureBox>(adminMenu, "picItemImagePreview");
        Assert.IsNotNull(preview.Image);
        Assert.AreEqual(new Size(12, 8), preview.Image.Size);
    }

    private static T GetPrivateField<T>(object instance, string fieldName) where T : class
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Expected field '{fieldName}' to exist.");
        return (T)field.GetValue(instance)!;
    }

    private static void InvokePrivateMethod(object instance, string methodName)
    {
        var method = instance.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"Expected method '{methodName}' to exist.");
        method.Invoke(instance, null);
    }
}
