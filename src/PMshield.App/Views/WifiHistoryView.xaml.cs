using PMshield.App.Views.Dialogs;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using PMshield.App.Models;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class WifiHistoryView : UserControl
{
    private const string ScopeName = "wifi";
    private readonly HistoryScheduler _scheduler;
    private readonly HistoryBackend _backend = new();
    private readonly Func<Task<bool>> _ensureLicensed;
    private readonly ObservableCollection<WifiHistoryEntry> _items = new();
    private bool _busy;
    private bool _cleanupPending;
    private bool _bulkUpdate;

    public WifiHistoryView(HistoryScheduler scheduler, Func<Task<bool>> ensureLicensed)
    {
        InitializeComponent();
        _scheduler = scheduler;
        _ensureLicensed = ensureLicensed;
        _scheduler.Updated += OnScheduleUpdated;
        Loaded += WifiHistoryView_Loaded;
        RowsList.ItemsSource = _items;
    }

    private void OnItemSelectionChanged(object? sender, EventArgs e)
    {
        if (!_bulkUpdate) UpdateSelectionUi();
    }

    private void SetBusy(bool busy, string? title = null, string? subtitle = null)
    {
        _busy = busy;
        if (busy)
        {
            BusyTitle.Text = title ?? "Đang xử lý…";
            BusySubtitle.Text = subtitle ?? "";
            BusyOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            BusyOverlay.Visibility = Visibility.Collapsed;
        }
        ScanButton.IsEnabled = !busy;
        UpdateSelectionUi();
    }

    private void UpdateSelectionUi()
    {
        int selectable = _items.Count(item => item.CanDelete);
        int selected = _items.Count(item => item.IsSelected);

        SelectAllButton.IsEnabled = !_busy && selectable > 0;
        SelectAllButton.Content = selectable > 0 && selected == selectable ? "Bỏ chọn tất cả" : "Chọn tất cả";
        SelectedCountText.Text = $"Đã chọn {selected}";
        DeleteSelectedButton.IsEnabled = !_busy && selected > 0;
        DeleteSelectedButton.Content = selected > 0 ? $"Xóa mục đã chọn ({selected})" : "Xóa mục đã chọn";
    }

    private void DetachItems()
    {
        foreach (var item in _items) item.SelectionChanged -= OnItemSelectionChanged;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync(keepSelection: false);

    private async Task ScanAsync(bool keepSelection)
    {
        if (_busy) return;
        if (!await _ensureLicensed()) return;

        NoticeUi.Hide(NoticeBox);
        SetBusy(true, "Đang quét WiFi…", "Đang đọc cấu hình và thời gian kết nối từ Windows.");
        HistoryScanResult result;
        try
        {
            result = await _backend.ScanAsync(HistoryScope.Wifi);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ShowScanFailure(ex.Message);
            return;
        }
        SetBusy(false);
        ApplyWifiScan(result, keepSelection);
    }

    private void ShowScanFailure(string message)
    {
        NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không thể quét WiFi: " + message);
        StatusText.Text = "Không thể quét WiFi";
        StatusText.ToolTip = message;
        if (_items.Count == 0)
        {
            EmptyText.Text = "Không thể quét WiFi. Hãy thử lại.";
            EmptyText.Visibility = Visibility.Visible;
        }
        UpdateSelectionUi();
    }

    /// <summary>Cập nhật danh sách từ kết quả quét; trả về ghi chú cảnh báo (nếu có).</summary>
    private string? ApplyWifiScan(HistoryScanResult result, bool keepSelection)
    {
        var previousSelected = keepSelection
            ? new HashSet<string>(_items.Where(item => item.IsSelected).Select(item => item.Id), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        _bulkUpdate = true;
        try
        {
            DetachItems();
            _items.Clear();
            foreach (var entry in result.Wifi ?? new List<WifiHistoryEntry>())
            {
                entry.SelectionChanged += OnItemSelectionChanged;
                entry.IsSelected = entry.CanDelete && previousSelected.Contains(entry.Id);
                _items.Add(entry);
            }
        }
        finally
        {
            _bulkUpdate = false;
        }

        bool any = _items.Count > 0;
        EmptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

        string? error = string.IsNullOrWhiteSpace(result.WifiError) ? null : result.WifiError.Trim();
        string? note = null;
        NoticeKind kind = NoticeKind.Warning;

        if (error is not null)
        {
            note = "Không đọc được cấu hình WiFi đã lưu: " + error;
            kind = NoticeKind.Error;
        }
        else if (result.WifiHistoryUnavailable)
        {
            note = "Một phần lịch sử cần quyền quản trị để xem.";
            kind = NoticeKind.Warning;
        }

        if (!any)
        {
            EmptyText.Text = error is not null
                ? "Không đọc được danh sách mạng WiFi. Hãy thử lại."
                : "Không tìm thấy mạng WiFi.";
            StatusText.Text = error is not null ? "Không đọc được WiFi" : "0 mục WiFi";
        }
        else
        {
            StatusText.Text = $"{_items.Count} mục WiFi" + (note is not null ? " · Lịch sử chưa đầy đủ" : "");
        }
        StatusText.ToolTip = note ?? StatusText.Text;

        if (note is not null) NoticeUi.Show(NoticeBox, NoticeText, kind, note);
        else NoticeUi.Hide(NoticeBox);

        UpdateSelectionUi();
        return note;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var selectable = _items.Where(item => item.CanDelete).ToList();
        if (selectable.Count == 0) return;
        bool allSelected = selectable.All(item => item.IsSelected);
        _bulkUpdate = true;
        try
        {
            foreach (var item in selectable) item.IsSelected = !allSelected;
        }
        finally
        {
            _bulkUpdate = false;
        }
        UpdateSelectionUi();
    }

    private async void DeleteSingle_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _cleanupPending) return;
        if ((sender as FrameworkElement)?.DataContext is not WifiHistoryEntry entry || !entry.CanDelete) return;
        await ConfirmAndDeleteAsync(new List<WifiHistoryEntry> { entry });
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _cleanupPending) return;
        var selected = _items.Where(item => item.IsSelected).ToList();
        if (selected.Count > 0) await ConfirmAndDeleteAsync(selected);
    }

    private async Task ConfirmAndDeleteAsync(IReadOnlyList<WifiHistoryEntry> selected)
    {
        if (_cleanupPending || selected.Count == 0) return;
        if (!await _ensureLicensed()) return;
        _cleanupPending = true;
        try
        {
            var labels = selected.Select(item => item.Description).ToList();
            var dialog = new ListDialog(
                Window.GetWindow(this),
                "Xóa các mục WiFi đã chọn",
                $"Sẽ yêu cầu Windows xóa {selected.Count} mục sau:",
                labels,
                "Xóa mục đã lưu sẽ quên cấu hình và mật khẩu. Mục “Chỉ lịch sử” là bản ghi kết nối riêng trong Windows.",
                $"Xóa {selected.Count} mục",
                "Hủy",
                danger: true);

            if (dialog.ShowDialog() == true)
            {
                await RunWifiCleanupAsync(selected, elevateWifi: false);
            }
        }
        finally
        {
            _cleanupPending = false;
        }
    }

    private async Task RunWifiCleanupAsync(IReadOnlyList<WifiHistoryEntry> selected, bool elevateWifi)
    {
        if (_busy || selected.Count == 0) return;
        if (!await _ensureLicensed()) return;

        SetBusy(true, "Đang xóa mục WiFi…", "Đang chờ Windows xác nhận kết quả.");
        HistoryCleanResult result;
        try
        {
            result = await _backend.CleanWifiAsync(selected.Select(item => item.Id).ToList(), elevateWifi);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không thể xóa WiFi: " + ex.Message);
            return;
        }
        SetBusy(false);

        var cleanup = result.WifiCleanup;
        if (cleanup is null)
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error,
                string.IsNullOrWhiteSpace(result.Message) ? "Windows chưa trả về kết quả xóa." : result.Message);
            return;
        }

        var removed = new HashSet<string>(cleanup.Removed ?? new List<string>(), StringComparer.Ordinal);
        var skipped = cleanup.Skipped ?? new List<WifiSkippedItem>();

        if (removed.Count > 0)
        {
            _bulkUpdate = true;
            try
            {
                foreach (var item in _items.Where(item => removed.Contains(item.Id)).ToList())
                {
                    item.SelectionChanged -= OnItemSelectionChanged;
                    _items.Remove(item);
                }
            }
            finally
            {
                _bulkUpdate = false;
            }
            UpdateSelectionUi();
        }

        string? refreshNote = null;
        if (removed.Count > 0)
        {
            SetBusy(true, "Đang cập nhật danh sách WiFi…", "Đang đọc lại cấu hình từ Windows.");
            try
            {
                var scan = await _backend.ScanAsync(HistoryScope.Wifi);
                SetBusy(false);
                refreshNote = ApplyWifiScan(scan, keepSelection: true);
            }
            catch (Exception ex)
            {
                SetBusy(false);
                refreshNote = "Không thể quét lại WiFi: " + ex.Message;
                StatusText.Text = $"{_items.Count} mục WiFi";
                StatusText.ToolTip = refreshNote;
                if (_items.Count == 0)
                {
                    EmptyText.Text = "Không tìm thấy mạng WiFi.";
                    EmptyText.Visibility = Visibility.Visible;
                }
                UpdateSelectionUi();
            }
        }
        else if (_items.Count == 0)
        {
            EmptyText.Text = "Không tìm thấy mạng WiFi.";
            EmptyText.Visibility = Visibility.Visible;
        }

        if (removed.Count > 0)
        {
            string message = $"Đã xóa {removed.Count}/{selected.Count} mục WiFi.";
            if (refreshNote is not null)
            {
                NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Warning, message + " Lưu ý: " + refreshNote);
            }
            else
            {
                NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Success, message);
            }
        }
        else if (skipped.Count > 0)
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không xóa được mục WiFi nào.");
        }
        else
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Windows chưa trả về kết quả xóa.");
        }

        if (skipped.Count == 0) return;

        var lines = skipped.Select(item =>
        {
            var profile = selected.FirstOrDefault(p => p.Id == item.Id);
            string label = profile is not null ? profile.Description : "Mục WiFi";
            return label + ": " + item.Reason;
        }).ToList();

        var skippedById = skipped
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var retry = selected
            .Where(item => skippedById.TryGetValue(item.Id, out var skippedItem) && skippedItem.NeedsAdmin)
            .ToList();

        if (!elevateWifi && retry.Count > 0)
        {
            var retryDialog = new ListDialog(
                Window.GetWindow(this),
                "Không thể xóa một số mục WiFi",
                $"Windows không thể xóa {retry.Count}/{selected.Count} mục do thiếu quyền quản trị. Chi tiết:",
                lines,
                null,
                $"Thử lại {retry.Count} mục với quyền quản trị",
                "Đóng",
                danger: true);

            if (retryDialog.ShowDialog() == true)
            {
                await RunWifiCleanupAsync(retry, elevateWifi: true);
            }
        }
        else
        {
            var detailsDialog = new ListDialog(
                Window.GetWindow(this),
                "Một số mục chưa xóa",
                "Chi tiết:",
                lines,
                null,
                "Đóng",
                cancelLabel: null);
            detailsDialog.ShowDialog();
        }
    }

    // ==================== Lên lịch ====================

    private async void WifiHistoryView_Loaded(object sender, RoutedEventArgs e) => await RefreshScheduleAsync();

    private async Task RefreshScheduleAsync()
    {
        try
        {
            ApplyScheduleStatus(await _scheduler.GetStatusAsync(ScopeName));
        }
        catch
        {
            // Giống bản Electron: lỗi đọc lịch chỉ báo khi người dùng mở hộp thoại.
        }
    }

    private void ApplyScheduleStatus(HistoryScheduleStatus state)
    {
        string text = state.Describe(ScopeName);
        ScheduleSummaryText.Text = text;
        ScheduleSummaryText.ToolTip = text.Length > 0 ? text : null;
        ScheduleSummaryBorder.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal IReadOnlyList<ScheduleTarget> GetScheduleTargets() => _items
        .Where(item => item.Kind == "saved" && item.CanDelete && item.IsSelected)
        .Select(item => new ScheduleTarget(item.Id, item.Description)).ToList();
    private void OnScheduleUpdated(object? sender, HistoryScheduleUpdatedEventArgs e)
    {
        if (e.Scope != ScopeName) return;
        Dispatcher.InvokeAsync(() =>
        {
            ApplyScheduleStatus(e.State);
            if (e.Inventory is null) return;
            if (!_cleanupPending) ApplyWifiScan(e.Inventory, keepSelection: true);
            if (IsVisible && e.State.LastRun is not null)
            {
                ShowToast(e.State.LastRun.Message, e.State.LastRun.Failed ? ToastKind.Warning : ToastKind.Info);
            }
        });
    }

    private void ShowToast(string message, ToastKind kind)
    {
        if (Window.GetWindow(this) is MainWindow main) main.ShowToast(message, kind);
    }
}
