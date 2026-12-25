using PMshield.App.Views.Dialogs;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using PMshield.App.Models;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class UsbHistoryView : UserControl
{
    private const string ScopeName = "usb";
    private readonly HistoryScheduler _scheduler;
    private readonly HistoryBackend _backend = new();
    private readonly Func<Task<bool>> _ensureLicensed;
    private readonly ObservableCollection<UsbHistoryEntry> _items = new();
    private bool _busy;
    private bool _cleanupPending;
    private bool _bulkUpdate;

    public UsbHistoryView(HistoryScheduler scheduler, Func<Task<bool>> ensureLicensed)
    {
        InitializeComponent();
        _scheduler = scheduler;
        _ensureLicensed = ensureLicensed;
        _scheduler.Updated += OnScheduleUpdated;
        Loaded += UsbHistoryView_Loaded;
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
        int selected = _items.Count(item => item.IsSelected);

        SelectedCountText.Text = $"Đã chọn {selected}";
        DeleteSelectedButton.IsEnabled = !_busy && selected > 0;
        DeleteSelectedButton.Content = selected > 0 ? $"Xóa mục đã chọn ({selected})" : "Xóa mục đã chọn";
    }

    private void UpdateUsbSummary()
    {
        bool any = _items.Count > 0;
        EmptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        if (!any) EmptyText.Text = "Không tìm thấy thiết bị USB trong lịch sử Windows.";

        int storageCount = _items.Count(item => item.IsStorage);
        StatusText.Text = $"{_items.Count} thiết bị · {storageCount} ổ lưu trữ USB";
        StatusText.ToolTip = StatusText.Text;
        UpdateSelectionUi();
    }

    private void RenumberItems()
    {
        for (int i = 0; i < _items.Count; i++) _items[i].Number = i + 1;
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
        SetBusy(true, "Đang quét lịch sử USB…", "Đang phân loại thiết bị theo thông tin Windows.");
        HistoryScanResult result;
        try
        {
            result = await _backend.ScanAsync(HistoryScope.Usb);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ShowScanFailure(ex.Message);
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.UsbError))
        {
            SetBusy(false);
            ShowScanFailure(result.UsbError.Trim());
            return;
        }

        SetBusy(false);
        ApplyUsbScan(result, keepSelection);
    }

    private void ShowScanFailure(string message)
    {
        NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không thể quét lịch sử USB: " + message);
        if (_items.Count == 0)
        {
            EmptyText.Text = "Không thể quét lịch sử USB. Hãy thử lại.";
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Text = "Chưa có dữ liệu";
            StatusText.ToolTip = message;
        }
        UpdateSelectionUi();
    }

    private void ApplyUsbScan(HistoryScanResult result, bool keepSelection)
    {
        var previousSelected = keepSelection
            ? new HashSet<string>(_items.Where(item => item.IsSelected).Select(item => item.InstanceId), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        _bulkUpdate = true;
        try
        {
            DetachItems();
            _items.Clear();
            foreach (var entry in result.Usb ?? new List<UsbHistoryEntry>())
            {
                entry.SelectionChanged += OnItemSelectionChanged;
                entry.Number = _items.Count + 1;
                entry.IsSelected = entry.CanDelete && previousSelected.Contains(entry.InstanceId);
                _items.Add(entry);
            }
        }
        finally
        {
            _bulkUpdate = false;
        }

        UpdateUsbSummary();
    }

    private async void DeleteSingle_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _cleanupPending) return;
        if ((sender as FrameworkElement)?.DataContext is not UsbHistoryEntry entry || !entry.CanDelete) return;
        await ConfirmAndDeleteAsync(new List<UsbHistoryEntry> { entry });
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _cleanupPending) return;
        var selected = _items.Where(item => item.IsSelected).ToList();
        if (selected.Count > 0) await ConfirmAndDeleteAsync(selected);
    }

    private static string RecordLabel(UsbHistoryEntry item) =>
        $"Mục {item.Number} · {item.TypeText} — {item.DisplayName}";

    private async Task ConfirmAndDeleteAsync(IReadOnlyList<UsbHistoryEntry> selected)
    {
        if (_cleanupPending || selected.Count == 0) return;
        if (!await _ensureLicensed()) return;
        _cleanupPending = true;
        try
        {
            var labels = selected.Select(RecordLabel).ToList();
            var dialog = new ListDialog(
                Window.GetWindow(this),
                "Xóa lịch sử thiết bị USB",
                $"Sẽ yêu cầu Windows gỡ {selected.Count} bản ghi thiết bị USB sau:",
                labels,
                "Thiết bị phải được ngắt kết nối. Dữ liệu trên ổ và nhật ký USB dùng chung của Windows được giữ nguyên.",
                $"Xóa lịch sử {selected.Count} mục",
                "Hủy",
                danger: true);

            if (dialog.ShowDialog() == true)
            {
                await RunUsbCleanupAsync(selected, labels);
            }
        }
        finally
        {
            _cleanupPending = false;
        }
    }

    private async Task RunUsbCleanupAsync(IReadOnlyList<UsbHistoryEntry> selected, IReadOnlyList<string> labels)
    {
        if (_busy || selected.Count == 0) return;
        if (!await _ensureLicensed()) return;

        SetBusy(true, "Đang xóa bản ghi đã chọn…", "Windows có thể hỏi quyền Administrator.");
        HistoryCleanResult result;
        try
        {
            result = await _backend.CleanUsbAsync(selected.Select(item => item.InstanceId).ToList());
        }
        catch (Exception ex)
        {
            SetBusy(false);
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không thể xóa lịch sử USB: " + ex.Message);
            return;
        }
        SetBusy(false);

        var cleanup = result.UsbCleanup;
        if (cleanup is null)
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error,
                string.IsNullOrWhiteSpace(result.Message) ? "Windows chưa trả về kết quả xóa." : result.Message);
            return;
        }

        var removed = new HashSet<string>(cleanup.Removed ?? new List<string>(), StringComparer.Ordinal);
        var skipped = cleanup.Skipped ?? new List<UsbSkippedItem>();

        if (removed.Count > 0)
        {
            _bulkUpdate = true;
            try
            {
                foreach (var item in _items.Where(item => removed.Contains(item.InstanceId)).ToList())
                {
                    item.SelectionChanged -= OnItemSelectionChanged;
                    _items.Remove(item);
                }
            }
            finally
            {
                _bulkUpdate = false;
            }
            RenumberItems();
            UpdateUsbSummary();
        }

        if (removed.Count > 0)
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Success, $"Đã xóa {removed.Count}/{selected.Count} mục USB.");
        }
        else if (skipped.Count > 0)
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Không xóa được mục USB nào.");
        }
        else
        {
            NoticeUi.Show(NoticeBox, NoticeText, NoticeKind.Error, "Windows chưa trả về kết quả xóa.");
        }

        if (skipped.Count == 0) return;

        var labelById = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < selected.Count; i++) labelById[selected[i].InstanceId] = labels[i];

        var lines = skipped.Select(item =>
        {
            string label = labelById.TryGetValue(item.InstanceId, out string? name) ? name : "Thiết bị USB";
            return label + ": " + item.Reason;
        }).ToList();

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

    // ==================== Lên lịch ====================

    private async void UsbHistoryView_Loaded(object sender, RoutedEventArgs e) => await RefreshScheduleAsync();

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
        .Where(item => !item.Present && item.CanDelete && item.IsSelected)
        .Select(item => new ScheduleTarget(item.InstanceId, item.DisplayName)).ToList();
    private void OnScheduleUpdated(object? sender, HistoryScheduleUpdatedEventArgs e)
    {
        if (e.Scope != ScopeName) return;
        Dispatcher.InvokeAsync(() =>
        {
            ApplyScheduleStatus(e.State);
            if (e.Inventory is null) return;
            if (!_cleanupPending) ApplyUsbScan(e.Inventory, keepSelection: true);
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
