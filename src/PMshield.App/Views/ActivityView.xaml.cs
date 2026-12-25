using System.Windows;
using System.Windows.Controls;
using PMshield.App.Models;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class ActivityView : UserControl
{
    private const string ScopeName = "activity";
    private readonly Func<Task<bool>> _ensureLicensed;
    private readonly HistoryScheduler _scheduler;
    private bool _busy;

    public ActivityView(HistoryScheduler scheduler, Func<Task<bool>> ensureLicensed)
    {
        InitializeComponent();
        ActivityGrid.SelectionChanged += ActivityGrid_SelectionChanged;
        _ensureLicensed = ensureLicensed;
        _scheduler = scheduler;
        _scheduler.Updated += OnScheduleUpdated;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Đang đọc LastActivityView và các mục gần đây…", RefreshAsync);

    private async Task RefreshAsync() => ApplyScan(await ActivityCleanup.ScanAsync());

    private void ApplyScan(IReadOnlyList<ActivityEntry> entries)
    {
        ActivityGrid.ItemsSource = entries;
        Status.Text = entries.Count == 0 ? "Không tìm thấy hoạt động gần đây." : $"Đã đọc {entries.Count} dòng nhật ký.";
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        ActivityEntry[] selected = ActivityGrid.SelectedItems.OfType<ActivityEntry>().ToArray();
        ActivityEntry[] removable = selected.Where(entry => entry.Shortcut is not null).ToArray();
        if (removable.Length == 0) return;

        await RunAsync("Đang xóa mục đã chọn…", async () =>
        {
            var removed = await Task.Run(() => ActivityCleanup.RemoveRecentEntries(removable));
            if (removed.Count > 0)
            {
                var removedSet = removed.ToHashSet();
                ActivityGrid.ItemsSource = ActivityGrid.ItemsSource.Cast<ActivityEntry>()
                    .Where(entry => !removedSet.Contains(entry)).ToArray();
            }

            string summary = $"Đã xóa {removed.Count}/{removable.Length} mục trong Tệp gần đây.";
            if (selected.Length > removable.Length)
                summary += $" Giữ nguyên {selected.Length - removable.Length} mục chỉ xem.";
            if (removed.Count < removable.Length)
                summary += " Một số mục đã thay đổi, không còn tồn tại hoặc không xóa được. Hãy quét lại.";
            Status.Text = summary;
        });
    }

    private void ActivityGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async Task RunAsync(string message, Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Thao tác bị chặn do bản quyền."; return; }
            Status.Text = message;
            await action();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        ScanButton.IsEnabled = !_busy;
        CleanButton.IsEnabled = !_busy && ActivityGrid.SelectedItems.OfType<ActivityEntry>()
            .Any(entry => entry.Shortcut is not null);
    }

    private async void ActivityView_Loaded(object sender, RoutedEventArgs e)
    {
        try { ApplyScheduleStatus(await _scheduler.GetStatusAsync(ScopeName)); }
        catch { /* Báo lỗi khi người dùng mở hộp thoại lịch. */ }
    }

    private void OnScheduleUpdated(object? sender, HistoryScheduleUpdatedEventArgs e)
    {
        if (e.Scope == ScopeName)
            _ = Dispatcher.InvokeAsync(() =>
            {
                ApplyScheduleStatus(e.State);
                if (!_busy && e.Activity is { } entries) ApplyScan(entries);
            });
    }

    private void ApplyScheduleStatus(HistoryScheduleStatus state)
    {
        ScheduleSummary.Text = state.Describe(ScopeName);
        ScheduleSummary.Visibility = ScheduleSummary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
