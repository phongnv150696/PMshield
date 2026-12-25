using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PMshield.App.Models;
using PMshield.App.Services;

namespace PMshield.App.Views.Dialogs;

/// <summary>Hộp thoại thiết lập lịch cho một mục.</summary>
public partial class ScheduleDialog : Window
{
    private const string SaveErrorMessage = "Không lưu được lịch. Hãy kiểm tra thiết lập rồi thử lại.";
    private const string WifiDeleteNote =
        "Chỉ áp dụng cho mạng đã lưu. Windows sẽ quên cấu hình và mật khẩu. Mạng đang kết nối được giữ lại.";
    private const string UsbDeleteNote =
        "Chỉ xóa bản ghi thiết bị đã chọn khi thiết bị ngắt kết nối. PMshield cần chạy với quyền quản trị.";

    private readonly HistoryScheduler _scheduler;
    private readonly string _scope;
    private readonly HistorySchedule? _existing;
    private readonly IReadOnlyList<ScheduleTarget> _targets;
    private bool _initializing = true;
    private bool _saving;

    /// <summary>Trạng thái lịch sau khi lưu thành công (null nếu người dùng chỉ đóng hộp thoại).</summary>
    public HistoryScheduleStatus? ResultStatus { get; private set; }

    /// <summary>True nếu lần lưu vừa rồi là thao tác “Tắt lịch”.</summary>
    public bool TurnedOff { get; private set; }

    public ScheduleDialog(
        HistoryScheduler scheduler,
        string scope,
        HistoryScheduleStatus state,
        IReadOnlyList<ScheduleTarget> targets,
        Window? owner)
    {
        InitializeComponent();
        _scheduler = scheduler;
        _scope = scope;
        _existing = state.Schedule;
        _targets = targets;

        if (owner is not null)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        string label = HistoryScheduleStatus.ScopeLabel(scope);
        Title = "Lên lịch " + label;
        HeadingText.Text = "Lên lịch " + label;

        CadenceCombo.SelectedIndex = _existing?.Cadence switch { "weekly" => 1, "logon" => 2, _ => 0 };
        WeekdayCombo.SelectedIndex = WeekdayIndex(_existing?.Weekday ?? 1);
        TimeBox.Text = string.IsNullOrEmpty(_existing?.Time) ? "20:00" : _existing.Time;
        ActionCombo.SelectedIndex = _existing?.Action == "delete" ? 1 : 0;
        DeleteNoteText.Text = scope switch
        {
            "wifi" => WifiDeleteNote,
            "usb" => UsbDeleteNote,
            _ => "Xóa lịch sử tệp gần đây, Mở/Lưu và hộp thoại Run của tài khoản này.",
        };
        if (scope == "activity")
        {
            DeleteActionOption.Content = "Xóa lịch sử cá nhân";
            TargetLabel.Visibility = Visibility.Collapsed;
            TargetCombo.Visibility = Visibility.Collapsed;
            ApproveCheck.Content = "Tôi đồng ý xóa tự động lịch sử hoạt động cá nhân.";
            System.Windows.Automation.AutomationProperties.SetName(ApproveCheck, (string)ApproveCheck.Content);
        }

        TargetCombo.Items.Clear();
        if (_existing is { Ids.Count: > 0 })
        {
            AddTargetOption($"Giữ {_existing.Ids.Count} mục đã lưu trong lịch", "existing");
        }
        if (_targets.Count > 0)
        {
            AddTargetOption($"Dùng {_targets.Count} mục đang chọn", "selection");
        }
        if (TargetCombo.Items.Count == 0)
        {
            AddTargetOption($"Vào trang Lịch sử {label} để chọn mục đủ điều kiện", "");
        }
        TargetCombo.SelectedIndex = 0;

        ApproveCheck.IsChecked = false;
        StopButton.Visibility = _existing is not null ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Visibility = Visibility.Collapsed;

        _initializing = false;
        UpdateForm();

        Loaded += (_, _) => CadenceCombo.Focus();
    }

    private static int WeekdayIndex(int weekday) => weekday == 0 ? 6 : Math.Clamp(weekday, 1, 6) - 1;

    private void AddTargetOption(string text, string value) =>
        TargetCombo.Items.Add(new ComboBoxItem { Content = text, Tag = value });

    private static string? SelectedTag(ComboBox combo) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag as string;

    private int SelectedWeekday()
    {
        string? tag = SelectedTag(WeekdayCombo);
        return int.TryParse(tag, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 1;
    }

    private void UpdateForm()
    {
        if (_initializing) return;

        bool deleting = SelectedTag(ActionCombo) == "delete";
        string? cadence = SelectedTag(CadenceCombo);
        bool atLogon = cadence == "logon";
        bool activity = _scope == "activity";
        bool usbLogon = atLogon && _scope == "usb";
        WeekdayField.Visibility = cadence == "weekly" ? Visibility.Visible : Visibility.Collapsed;
        TimeField.Visibility = atLogon ? Visibility.Collapsed : Visibility.Visible;
        PermissionText.Visibility = usbLogon && deleting ? Visibility.Visible : Visibility.Collapsed;
        PermissionText.Text = "Để bật, sửa hoặc tắt lịch xóa USB khi đăng nhập, mở bản PMshield cài trong Program Files bằng quyền quản trị.";
        DeletePanel.Visibility = deleting ? Visibility.Visible : Visibility.Collapsed;

        string targetValue = SelectedTag(TargetCombo) ?? "";
        bool showTargets = deleting && !activity && targetValue == "selection" && _targets.Count > 0;
        TargetList.ItemsSource = showTargets ? _targets.Select(target => target.Label).ToList() : null;
        TargetListBorder.Visibility = showTargets ? Visibility.Visible : Visibility.Collapsed;

        ApproveCheck.IsEnabled = !_saving && deleting;
        SaveButton.IsEnabled = !_saving &&
            (!deleting || ((activity || targetValue.Length > 0) && ApproveCheck.IsChecked == true));
    }

    private void SetSaving(bool saving)
    {
        _saving = saving;
        CadenceCombo.IsEnabled = !saving;
        WeekdayCombo.IsEnabled = !saving;
        TimeBox.IsEnabled = !saving;
        ActionCombo.IsEnabled = !saving;
        TargetCombo.IsEnabled = !saving;
        StopButton.IsEnabled = !saving;
        CancelButton.IsEnabled = !saving;
        CloseButton.IsEnabled = !saving;
        UpdateForm();
    }

    private async Task SaveAsync(bool turnOff)
    {
        if (_saving) return;

        string action = SelectedTag(ActionCombo) ?? "";
        string chosen = SelectedTag(TargetCombo) ?? "";
        IReadOnlyList<string> ids = chosen == "existing"
            ? _existing?.Ids ?? Array.Empty<string>()
            : _targets.Select(target => target.Id).ToList();
        if (!turnOff && !SaveButton.IsEnabled) return;

        HistoryScheduleInput? input = turnOff ? null : new HistoryScheduleInput
        {
            Cadence = SelectedTag(CadenceCombo) ?? "",
            Weekday = SelectedWeekday(),
            Time = TimeBox.Text.Trim(),
            Action = action,
            Ids = ids,
        };

        SetSaving(true);
        try
        {
            HistoryScheduleStatus status = await _scheduler.SetAsync(_scope, input);
            ResultStatus = status;
            TurnedOff = turnOff;
            _saving = false;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            SetSaving(false);
            if (Owner is MainWindow main && !await main.EnsureLicensedAsync()) return;
            MessageText.Text = ex is ScheduleFormatException ? ex.Message : SaveErrorMessage;
            MessageText.Visibility = Visibility.Visible;
        }
    }

    private void Cadence_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        ApproveCheck.IsChecked = false;
        UpdateForm();
    }

    private void Action_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        ApproveCheck.IsChecked = false;
        UpdateForm();
    }

    private void Target_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        ApproveCheck.IsChecked = false;
        UpdateForm();
    }

    private void Approve_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        UpdateForm();
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync(turnOff: false);

    private async void Stop_Click(object sender, RoutedEventArgs e) => await SaveAsync(turnOff: true);

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_saving) Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!_saving) Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Trong lúc đang lưu, không cho đóng hộp thoại (giống bản Electron).
        if (!e.Cancel && _saving) e.Cancel = true;
    }
}
