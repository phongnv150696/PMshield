using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PMshield.App.Models;
using PMshield.App.Services;
using PMshield.App.Views;
using PMshield.App.Views.Dialogs;

namespace PMshield.App;

public partial class MainWindow : Window
{
    public const string LicenseRequiredMessage = "Hãy mở mục Giới thiệu để kích hoạt PMshield.";
    private readonly Dictionary<string, UIElement> _pages = new();
    private readonly LicenseService _license = new();
    private readonly HistoryScheduler _scheduler;
    private readonly AboutView _aboutView;
    private readonly DispatcherTimer _licenseTimer;
    private bool _closeAfterSchedulerStops;

    // Trước khi có kết quả kiểm tra đầu tiên, tạm cho phép như bản Electron (licenseUsable = null).
    private bool _licenseUsable = true;
    private bool _licenseActivating;
    private int _licenseRequest;
    private bool _isDarkTheme;

    public MainWindow()
    {
        InitializeComponent();

        _scheduler = new HistoryScheduler(new HistoryBackend(), LicenseAllowsUseAsync);
        _aboutView = new AboutView(_license);

        NavList.ItemsSource = new[]
        {
            new NavItem("home", "Trang chủ", Icons.Home),
            new NavItem("safety", "Kiểm tra an toàn máy", Icons.Activity),
            new NavItem("wifi", "Lịch sử WiFi", Icons.Wifi),
            new NavItem("usb", "Lịch sử USB", Icons.Usb),
            new NavItem("activity", "Hoạt động", Icons.Activity),
            new NavItem("schedules", "Lên lịch quét", Icons.Schedule),
            new NavItem("cleaner", "Dọn dẹp", Icons.Cleaner),
            new NavItem("recovery", "Khôi phục tệp", Icons.Recovery),
            new NavItem("about", "Giới thiệu", Icons.About),
        };

        // Tạo sẵn hai trang lịch sử để lịch tự động luôn cập nhật được danh sách,
        // kể cả khi người dùng đang ở tab khác (giống bản Electron).
        _pages["wifi"] = new WifiHistoryView(_scheduler, EnsureLicensedAsync);
        _pages["usb"] = new UsbHistoryView(_scheduler, EnsureLicensedAsync);
        _pages["activity"] = new ActivityView(_scheduler, EnsureLicensedAsync);
        _pages["about"] = _aboutView;

        NavList.SelectedIndex = 0;

        _isDarkTheme = LoadThemePreference();
        ApplyTheme(_isDarkTheme);

        _licenseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _licenseTimer.Tick += async (_, _) => await RefreshLicenseAsync();
        Loaded += MainWindow_Loaded;
        Activated += async (_, _) => await RefreshLicenseAsync();
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;
        ApplyTheme(_isDarkTheme);
        SaveThemePreference(_isDarkTheme);
    }

    private static string ThemeFilePath()
    {
        var baseDir = Environment.GetEnvironmentVariable("PMSHIELD_SCHEDULE_DIR")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(baseDir, "PMshield");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "theme.json");
    }

    private static bool LoadThemePreference()
    {
        try
        {
            if (File.Exists(ThemeFilePath()))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(ThemeFilePath()));
                if (doc.RootElement.TryGetProperty("darkTheme", out var value))
                    return value.GetBoolean();
            }
        }
        catch { }
        return true;
    }

    private static void SaveThemePreference(bool isDark)
    {
        try
        {
            var path = ThemeFilePath();
            File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, bool> { ["darkTheme"] = isDark }));
        }
        catch { }
    }

    private static readonly Dictionary<string, string> DarkPalette = new()
    {
        ["SidebarBg"] = "#F226141C",
        ["WorkspaceBg"] = "#201219",
        ["CardBg"] = "#2C1821",
        ["SurfaceBg"] = "#361E29",
        ["BorderSoft"] = "#6A414E",
        ["GlassBorderBrush"] = "#734958",
        ["TextDark"] = "#FFF1F4",
        ["TextGray"] = "#DAB6C1",
        ["AccentBrush"] = "#FFA4B5",
        ["TintBg"] = "#502A38",
        ["TintText"] = "#FFC0CE",
        ["RowHoverBg"] = "#412330",
        ["RowSelectedBg"] = "#5B3040",
        ["RowSelectedSoft"] = "#502A39",
        ["WarningBg"] = "#342818",
        ["WarningBorder"] = "#8F6838",
        ["WarningText"] = "#F5D69D",
        ["DangerText"] = "#FFACB1",
    };

    private static readonly string[] ThemedGradients = ["HeaderBg", "GlassBrush", "WorkspaceGradient", "WorkspaceGlow"];

    private readonly Dictionary<string, object> _lightPalette = new();

    private void ApplyTheme(bool isDark)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, shade) in DarkPalette)
        {
            _lightPalette.TryAdd(key, resources[key]);
            resources[key] = isDark ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(shade)) : _lightPalette[key];
        }

        foreach (var key in ThemedGradients)
        {
            _lightPalette.TryAdd(key, resources[key]);
            resources[key] = isDark ? resources["Dark" + key] : _lightPalette[key];
        }

        ApplyTitleBarTheme();

        ThemeIcon.Data = Geometry.Parse(isDark
            ? "M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5 M12,7 A5,5 0 1 1 12,17 A5,5 0 1 1 12,7 Z"
            : "M20.5,14.5 A9,9 0 0 1 9.5,3.5 A9,9 0 1 0 20.5,14.5 Z");
        var action = "Chuyển sang giao diện " + (isDark ? "sáng" : "tối");
        ThemeToggleButton.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(ThemeToggleButton, action);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        const int useImmersiveDarkMode = 20;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            int enabled = _isDarkTheme ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, useImmersiveDarkMode, ref enabled, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _licenseTimer.Start();
        _scheduler.Start();
        await RefreshLicenseAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _licenseTimer.Stop();
        if (_pages.TryGetValue("safety", out var safety) && safety is SafetyView view) view.StopScan();
        base.OnClosed(e);
    }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info, int durationMs = 4200) =>
        Toasts.Show(message, kind, durationMs);

    // ==================== Bản quyền ====================

    /// <summary>Dùng cho bộ hẹn giờ lịch và mọi thao tác nền cần kiểm tra quyền sử dụng.</summary>
    private async Task<bool> LicenseAllowsUseAsync()
    {
        LicenseStatus status;
        try
        {
            status = await _license.GetStatusAsync();
        }
        catch
        {
            status = new LicenseStatus { State = LicenseStates.Error, Message = LicenseService.StorageErrorMessage };
        }

        if (!status.IsUsable)
        {
            // Tương đương sự kiện license-state của bản Electron: báo ngay cho giao diện khi mất hiệu lực.
            _ = Dispatcher.InvokeAsync(async () =>
            {
                if (!_licenseActivating) await RefreshLicenseAsync();
            });
        }
        return status.IsUsable;
    }

    /// <summary>Tương đương handleLicensed: chặn thao tác nghiệp vụ khi chưa dùng thử hoặc chưa kích hoạt.</summary>
    internal async Task<bool> EnsureLicensedAsync()
    {
        LicenseStatus status;
        try
        {
            status = await _license.GetStatusAsync();
        }
        catch
        {
            status = new LicenseStatus { State = LicenseStates.Error, Message = LicenseService.StorageErrorMessage };
        }

        if (status.IsUsable)
        {
            if (!_licenseUsable)
            {
                ++_licenseRequest;
                ApplyLicenseStatus(status);
            }
            return true;
        }

        ++_licenseRequest;
        ApplyLicenseStatus(status);
        ShowToast(LicenseRequiredMessage, ToastKind.Warning);
        return false;
    }

    internal async Task RefreshLicenseAsync()
    {
        if (_licenseActivating) return;
        int request = ++_licenseRequest;
        LicenseStatus status;
        try
        {
            status = await _license.GetStatusAsync();
        }
        catch
        {
            status = new LicenseStatus { State = LicenseStates.Error, Message = LicenseService.StorageErrorMessage };
        }
        if (request == _licenseRequest) ApplyLicenseStatus(status);
    }

    internal async Task<LicenseActivationResult> ActivateLicenseAsync(string key)
    {
        _licenseActivating = true;
        ++_licenseRequest;
        LicenseActivationResult result;
        try
        {
            result = await _license.ActivateAsync(key);
        }
        catch
        {
            result = new LicenseActivationResult { Message = "Không thể kiểm tra mã kích hoạt." };
        }
        finally
        {
            _licenseActivating = false;
        }

        if (result.Status is not null) ApplyLicenseStatus(result.Status);
        return result;
    }

    private void ApplyLicenseStatus(LicenseStatus status)
    {
        _licenseUsable = status.IsUsable;
        bool isPro = status.State == LicenseStates.Active;
        EditionText.Text = isPro ? "Pro" : "Free";
        EditionText.SetResourceReference(TextBlock.ForegroundProperty, isPro ? "TintText" : "TextGray");

        LicenseBadgeButton.Content = BadgeText(status);
        LicenseBadgeButton.Tag = status.State switch
        {
            LicenseStates.Active or LicenseStates.Trial => "ok",
            LicenseStates.Expired or LicenseStates.Clock or LicenseStates.Error => "bad",
            _ => null,
        };

        _aboutView.ApplyStatus(status);
        ApplyNavigationLock();

        if (!_licenseUsable)
        {
            CloseOtherWindows();
            SelectAboutTab();
        }
    }

    private static string BadgeText(LicenseStatus status) => status.State switch
    {
        LicenseStates.Active => "Đã kích hoạt",
        LicenseStates.Trial => $"Còn {status.DaysLeft ?? 0} ngày",
        LicenseStates.Expired => "Hết hạn dùng thử",
        LicenseStates.Clock => "Kiểm tra ngày giờ",
        LicenseStates.Error => "Kiểm tra bản quyền",
        _ => "Giới thiệu",
    };

    private void ApplyNavigationLock()
    {
        if (NavList.ItemsSource is not IEnumerable<NavItem> items) return;
        foreach (NavItem item in items)
        {
            item.IsEnabled = _licenseUsable || item.Key == "about";
        }
    }

    private void CloseOtherWindows()
    {
        var windows = new List<Window>();
        foreach (Window window in Application.Current.Windows)
        {
            if (!ReferenceEquals(window, this)) windows.Add(window);
        }

        foreach (Window window in windows)
        {
            try
            {
                if (window.IsLoaded) window.Close();
            }
            catch
            {
                // Hộp thoại đang khóa tạm thời sẽ tự đóng ở lần kiểm tra sau.
            }
        }
    }

    private void SelectAboutTab()
    {
        NavItem? about = (NavList.ItemsSource as IEnumerable<NavItem>)?.FirstOrDefault(item => item.Key == "about");
        if (about is null) return;

        if (!ReferenceEquals(NavList.SelectedItem, about))
        {
            NavList.SelectedItem = about;
        }
        else if (!ReferenceEquals(PageHost.Content, _aboutView))
        {
            PageHost.Content = _aboutView;
        }
    }

    private async void LicenseBadge_Click(object sender, RoutedEventArgs e)
    {
        SelectAboutTab();
        await RefreshLicenseAsync();
        _aboutView.FocusTitle();
    }

    // ==================== Vòng đời cửa sổ ====================

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closeAfterSchedulerStops) return;
        if (_pages.TryGetValue("recovery", out var recovery) && recovery is RecoveryView { IsErasing: true })
        {
            e.Cancel = true;
            MessageBox.Show(this, "Hãy chờ thao tác xóa kết thúc hoặc dùng nút dừng trong trang Khôi phục tệp.",
                "Đang ghi đè dữ liệu", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Giống bản Electron: nếu lịch đang chạy dở thì chờ hoàn tất rồi mới thoát.
        Task stopTask = _scheduler.StopAsync();
        if (stopTask.IsCompleted) return;

        e.Cancel = true;
        IsEnabled = false;
        StatusBarText.Text = "Đang hoàn tất thao tác đã hẹn…  |  PMshield v0.5.11";
        try
        {
            await stopTask;
        }
        catch
        {
            // Không để lỗi nền chặn việc thoát ứng dụng.
        }
        _closeAfterSchedulerStops = true;
        Close();
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not NavItem item) return;

        if (!_licenseUsable && item.Key != "about")
        {
            SelectAboutTab();
            return;
        }

        if (!_pages.TryGetValue(item.Key, out var page))
        {
            page = CreatePage(item);
            _pages[item.Key] = page;
        }

        PageHost.Content = page;
    }

    private UIElement CreatePage(NavItem item) => item.Key switch
    {
        "home" => new HomeView(),
        "safety" => new SafetyView(EnsureLicensedAsync),
        "wifi" => new WifiHistoryView(_scheduler, EnsureLicensedAsync),
        "usb" => new UsbHistoryView(_scheduler, EnsureLicensedAsync),
        "schedules" => new HistorySchedulesView(_scheduler, this, scope => scope switch
        {
            "wifi" => ((WifiHistoryView)_pages["wifi"]).GetScheduleTargets(),
            "usb" => ((UsbHistoryView)_pages["usb"]).GetScheduleTargets(),
            _ => [],
        }),
        "cleaner" => new CleanerView(EnsureLicensedAsync),
        "recovery" => new RecoveryView(EnsureLicensedAsync),
        "about" => _aboutView,
        _ => new PlaceholderView(
            item.Title,
            "Chức năng này đang được chuyển dần từ bản Electron sang C#/.NET. Trong lúc chờ, bạn vẫn dùng bản Electron 2.6.0 cho công việc hằng ngày."),
    };
}
