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

        CadenceCombo.SelectedIndex = _existing?.Cadence switch { "weekly" => 1, "logon" => 2, _ => 0 };
        WeekdayCombo.SelectedIndex = WeekdayIndex(_existing?.Weekday ?? 1);
        SetTimeSelection(_existing?.Time);
        StopButton.Visibility = _existing is not null ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Visibility = Visibility.Collapsed;

        _initializing = false;
        UpdateForm();

        Loaded += (_, _) => CadenceCombo.Focus();
    }

    private void SetTimeSelection(string? storedTime)
    {
        if (!DateTime.TryParseExact(storedTime, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime parsed))
        {
            parsed = DateTime.Today.AddHours(20);
        }

        TimeHourBox.Text = parsed.Hour.ToString("00", CultureInfo.InvariantCulture);
        TimeMinuteBox.Text = parsed.Minute.ToString("00", CultureInfo.InvariantCulture);
    }

    private bool TryGetTime(out string? time, out string? error)
    {
        time = null;
        error = null;
        string hourText = TimeHourBox.Text.Trim();
        string minuteText = TimeMinuteBox.Text.Trim();
        if (!int.TryParse(hourText, NumberStyles.None, CultureInfo.InvariantCulture, out int hour) || hour < 0 || hour > 23)
        {
            error = "Giờ phải là số từ 00 đến 23.";
            return false;
        }
        if (!int.TryParse(minuteText, NumberStyles.None, CultureInfo.InvariantCulture, out int minute) || minute < 0 || minute > 59)
        {
            error = "Phút phải là số từ 00 đến 59.";
            return false;
        }
        time = $"{hour:00}:{minute:00}";
        return true;
    }

    private void TimeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !char.IsAsciiDigit(e.Text.Length > 0 ? e.Text[0] : '\0') || e.Text.Length != 1;
    }

    private void TimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box) return;
        e.Handled = true;
        if (box == TimeHourBox)
        {
            TimeMinuteBox.Focus();
            TimeMinuteBox.SelectAll();
        }
        else
        {
            SaveButton.Focus();
        }
    }

    private static int WeekdayIndex(int weekday) => weekday == 0 ? 6 : Math.Clamp(weekday, 1, 6) - 1;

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

        string? cadence = SelectedTag(CadenceCombo);
        bool atLogon = cadence == "logon";
        bool usbLogon = atLogon && _scope == "usb";
        bool usbScope = _scope == "usb";
        WeekdayField.Visibility = cadence == "weekly" ? Visibility.Visible : Visibility.Collapsed;
        TimeField.Visibility = atLogon ? Visibility.Collapsed : Visibility.Visible;
        PermissionText.Visibility = usbScope ? Visibility.Visible : Visibility.Collapsed;
        PermissionText.Text = usbLogon
            ? "Để bật, sửa hoặc tắt lịch xóa USB khi đăng nhập, mở bản PMshield cài trong Program Files bằng quyền quản trị."
            : "Lịch xóa USB theo giờ chỉ xóa được khi PMshield đang mở bằng quyền quản trị.";
        SaveButton.IsEnabled = !_saving;
    }

    private void SetSaving(bool saving)
    {
        _saving = saving;
        CadenceCombo.IsEnabled = !saving;
        WeekdayCombo.IsEnabled = !saving;
        TimeHourBox.IsEnabled = !saving;
        TimeMinuteBox.IsEnabled = !saving;
        StopButton.IsEnabled = !saving;
        CancelButton.IsEnabled = !saving;
        UpdateForm();
    }

    private async Task SaveAsync(bool turnOff)
    {
        if (_saving) return;

        if (!turnOff && !SaveButton.IsEnabled) return;

        if (!TryGetTime(out string? time, out string? error))
        {
            MessageText.Text = error ?? "Giờ không hợp lệ.";
            MessageText.Visibility = Visibility.Visible;
            return;
        }
        string selectedTime = time!;

        HistoryScheduleInput? input = turnOff ? null : new HistoryScheduleInput
        {
            Cadence = SelectedTag(CadenceCombo) ?? "",
            Weekday = SelectedWeekday(),
            Time = selectedTime,
            Action = "delete",
            Ids = Array.Empty<string>(),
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
