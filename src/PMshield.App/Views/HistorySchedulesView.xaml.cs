using System.Windows;
using System.Windows.Controls;
using PMshield.App.Models;
using PMshield.App.Services;
using PMshield.App.Views.Dialogs;

namespace PMshield.App.Views;

public partial class HistorySchedulesView : UserControl
{
    private readonly HistoryScheduler _scheduler;
    private readonly MainWindow _main;
    private readonly Func<string, IReadOnlyList<ScheduleTarget>> _getTargets;
    private bool _opening;

    public HistorySchedulesView(HistoryScheduler scheduler, MainWindow main,
        Func<string, IReadOnlyList<ScheduleTarget>> getTargets)
    {
        InitializeComponent();
        _scheduler = scheduler;
        _main = main;
        _getTargets = getTargets;
        _scheduler.Updated += (_, e) => Dispatcher.InvokeAsync(() => ApplyStatus(e.Scope, e.State));
    }

    private async void View_Loaded(object sender, RoutedEventArgs e)
    {
        await Task.WhenAll(HistoryScheduler.Scopes.Select(RefreshAsync));
    }

    private async Task RefreshAsync(string scope)
    {
        try { ApplyStatus(scope, await _scheduler.GetStatusAsync(scope)); }
        catch { Summary(scope).Text = "Không đọc được lịch đã lưu."; }
    }

    private async void Schedule_Click(object sender, RoutedEventArgs e)
    {
        if (_opening || sender is not Button { Tag: string scope }) return;
        _opening = true;
        try
        {
            if (!await _main.EnsureLicensedAsync()) return;
            var status = await _scheduler.GetStatusAsync(scope);
            if (!IsVisible) return;
            var dialog = new ScheduleDialog(_scheduler, scope, status, _getTargets(scope), _main);
            if (dialog.ShowDialog() == true && dialog.ResultStatus is { } result)
            {
                ApplyStatus(scope, result);
                _main.ShowToast(dialog.TurnedOff ? "Đã tắt lịch." : "Đã lưu lịch.", ToastKind.Success);
            }
        }
        catch
        {
            _main.ShowToast("Không đọc được lịch đã lưu.", ToastKind.Error);
        }
        finally { _opening = false; }
    }

    private TextBlock Summary(string scope) => scope switch
    {
        "activity" => ActivitySummary,
        "usb" => UsbSummary,
        "wifi" => WifiSummary,
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    private void ApplyStatus(string scope, HistoryScheduleStatus state)
    {
        string details = state.Describe(scope);
        Summary(scope).Text = state.Schedule is null
            ? (details.Length == 0 ? "Chưa đặt lịch." : "Lịch đang tắt. " + details)
            : details;
    }
}