using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PMshield.App.Models;
using PMshield.App.Services;
using PMshield.App.Views.Dialogs;

namespace PMshield.App.Views;

public partial class AboutView : UserControl
{
    private const string DefaultErrorMessage = "Không kiểm tra được bản quyền. Hãy liên hệ quản trị viên.";
    private const string NetworkErrorMessage = "Không thể kiểm tra mã kích hoạt.";

    private readonly LicenseService _license;
    private readonly UpdateService _updater = new();
    private string _machineId = "";
    private bool _activating;
    private bool _checkingUpdate;

    public AboutView(LicenseService license)
    {
        InitializeComponent();
        _license = license;
        var v = UpdateService.GetCurrentVersion();
        VersionText.Text = $"PMshield v{v.Major}.{v.Minor}.{v.Build}";
    }

    /// <summary>Cập nhật toàn bộ thông tin bản quyền trên trang Giới thiệu.</summary>
    public void ApplyStatus(LicenseStatus status)
    {
        bool isPro = status.State == LicenseStates.Active;
        EditionText.Text = isPro ? "Pro" : "Free";
        EditionText.SetResourceReference(TextBlock.ForegroundProperty, isPro ? "TintText" : "TextGray");

        LicenseStateText.Text = StatusMessage(status);
        _machineId = status.MachineId ?? "";
        MachineIdBox.Text = _machineId;
        CopyMachineIdButton.IsEnabled = _machineId.Length > 0;
        LicenseForm.Visibility = status.State == LicenseStates.Active ? Visibility.Collapsed : Visibility.Visible;
        UpdateActivateState();
    }

    public void FocusTitle()
    {
        if (IsVisible) AboutTitle.Focus();
    }

    private static string StatusMessage(LicenseStatus status) => status.State switch
    {
        LicenseStates.Active => "Đã kích hoạt cho máy này.",
        LicenseStates.Trial =>
            "Còn " + (status.DaysLeft ?? 0).ToString(CultureInfo.InvariantCulture) + " ngày dùng thử · Hết hạn " +
            FormatDate(status.ExpiresAt),
        LicenseStates.Expired => "Đã hết 7 ngày dùng thử. Hãy nhập mã để sử dụng tiếp.",
        LicenseStates.Clock => "Ngày giờ trên máy không đúng. Hãy chỉnh lại ngày giờ Windows hoặc nhập mã kích hoạt.",
        LicenseStates.Error => string.IsNullOrEmpty(status.Message) ? DefaultErrorMessage : status.Message,
        _ => DefaultErrorMessage,
    };

    private static string FormatDate(long? unixMs)
    {
        if (unixMs is null) return "";
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(unixMs.Value)
                .ToLocalTime()
                .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        }
        catch
        {
            return "";
        }
    }

    private void UpdateActivateState()
    {
        ActivateButton.IsEnabled = _machineId.Length > 0 && !_activating;
    }

    private void SetUpdateStatus(string text)
    {
        UpdateStatusText.Text = text;
        UpdateStatusText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        SetUpdateStatus("Đang kiểm tra phiên bản mới…");

        try
        {
            var result = await _updater.CheckForUpdatesAsync();
            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                SetUpdateStatus(result.ErrorMessage);
                return;
            }

            if (!result.IsUpdateAvailable || result.LatestVersion is null ||
                string.IsNullOrEmpty(result.DownloadUrl) || string.IsNullOrEmpty(result.FileName))
            {
                SetUpdateStatus($"Bạn đang dùng phiên bản mới nhất ({result.CurrentVersion}).");
                return;
            }

            SetUpdateStatus($"Có phiên bản mới: {result.LatestVersion}.");
            var confirm = MessageBox.Show(
                $"Đã có phiên bản mới {result.LatestVersion} (hiện tại {result.CurrentVersion}).\nBạn có muốn tải về và cập nhật ngay không?",
                "Cập nhật PMshield",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (confirm != MessageBoxResult.Yes) return;

            SetUpdateStatus("Đang tải bản cập nhật…");
            var installerPath = await _updater.DownloadInstallerAsync(result.DownloadUrl, result.FileName);
            SetUpdateStatus("Đang khởi chạy trình cập nhật…");
            UpdateService.LaunchInstallerAndExit(installerPath);
            Application.Current.Shutdown();
        }
        catch
        {
            SetUpdateStatus("Tải bản cập nhật thất bại. Vui lòng thử lại sau.");
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private void SetFeedback(string text, bool isError = false, bool isSuccess = false)
    {
        LicenseFeedbackText.Text = text;
        LicenseFeedbackText.SetResourceReference(
            TextBlock.ForegroundProperty,
            isError ? "DangerText" : isSuccess ? "TintText" : "TextGray");
        LicenseFeedbackText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyMachineId_Click(object sender, RoutedEventArgs e)
    {
        if (_machineId.Length == 0) return;
        try
        {
            Clipboard.SetText(_machineId);
            SetFeedback("Đã sao chép mã máy.");
        }
        catch
        {
            SetFeedback("Không thể sao chép mã máy.");
        }
    }

    private void LicenseKeyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LicenseKeyPlaceholder.Visibility = LicenseKeyBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LicenseKeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await ActivateAsync();
    }

    private async void Activate_Click(object sender, RoutedEventArgs e) => await ActivateAsync();

    private async Task ActivateAsync()
    {
        if (_activating || _machineId.Length == 0) return;

        if (string.IsNullOrWhiteSpace(LicenseKeyBox.Text))
        {
            SetFeedback("Vui lòng nhập mã kích hoạt.", isError: true);
            LicenseKeyBox.Focus();
            return;
        }

        _activating = true;
        UpdateActivateState();
        SetFeedback("Đang kiểm tra mã…");

        LicenseActivationResult result;
        if (Window.GetWindow(this) is MainWindow main)
        {
            result = await main.ActivateLicenseAsync(LicenseKeyBox.Text);
        }
        else
        {
            try
            {
                result = await _license.ActivateAsync(LicenseKeyBox.Text);
            }
            catch
            {
                result = new LicenseActivationResult { Message = NetworkErrorMessage };
            }
        }

        _activating = false;
        if (result.Status is not null)
        {
            LicenseKeyBox.Text = "";
            ApplyStatus(result.Status);
            SetFeedback("Kích hoạt thành công. Bạn có thể dùng các chức năng ngay.", isSuccess: true);
            FocusTitle();
        }
        else
        {
            SetFeedback(result.Message ?? NetworkErrorMessage, isError: true);
            UpdateActivateState();
            LicenseKeyBox.Focus();
        }
    }

    private void ThirdPartyLicenses_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ListDialog(
            Window.GetWindow(this),
            "Giấy phép bên thứ ba",
            "Giấy phép mã nguồn mở",
            new[]
            {
                "TestDisk & PhotoRec 7.2 — GPL-2.0 (© Christophe Grenier / CGSecurity). Ứng dụng chỉ gọi tiến trình con photorec_win.exe / testdisk_win.exe; mã nguồn đầy đủ tại https://www.cgsecurity.org/. Tệp giấy phép: testdisk\\COPYING.txt.",
                "FluentCleaner.Core — MIT (© 2026 A Belim app creation). Engine dọn dẹp được viết lại cho PMshield, dựa trên định dạng quy tắc Winapp2 và cách FluentCleaner.Core xử lý quy tắc. Tệp giấy phép: cleaner\\LICENSE-FluentCleaner.txt.",
                "Winapp2.ini — CC-BY-SA-4.0 (dự án MoscaDotTo/Winapp2). Tệp dữ liệu quy tắc cleaner\\Winapp2.ini (bản 261208-custom) được phân phối lại theo cùng giấy phép CC-BY-SA-4.0. Tệp giấy phép: cleaner\\LICENSE-Winapp2.md.",
            },
            null,
            "Đóng",
            cancelLabel: null);
        dialog.ShowDialog();
    }
}
