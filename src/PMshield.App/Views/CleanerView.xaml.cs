using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class CleanerView : UserControl
{
    private readonly Func<Task<bool>> _ensureLicensed;
    private readonly Winapp2Session _engine = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PMshield", "Winapp2"));
    private readonly DispatcherTimer _analysisDelay = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private List<Rule> _rules = [];
    private ICollectionView? _view;
    private Analysis? _plan;
    private CancellationTokenSource? _operation;
    private bool _includeAll;
    private bool _selectionAnalysisRunning;
    private int _selectionRevision;

    public CleanerView(Func<Task<bool>> ensureLicensed)
    {
        InitializeComponent();
        _ensureLicensed = ensureLicensed;
        Rules.LoadingRow += (_, e) => e.Row.Header = e.Row.GetIndex() + 1;
        Rules.ActionSelectionChanged += SelectionChanged;
        _analysisDelay.Tick += AnalyzeSelection_Tick;
        Application.Current.Exit += (_, _) =>
        {
            _analysisDelay.Stop();
            _engine.Dispose();
        };
        UpdateButtons();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Đang tìm ứng dụng đã cài đặt…", true, async token =>
        {
            _plan = null;
            var catalog = await CatalogAsync(true, token);
            SetCatalog(catalog, []);
            if (_rules.Count == 0)
            {
                Status.Text = "Không tìm thấy mục dọn dẹp phù hợp.";
                return;
            }

            Status.Text = "Đang phân tích dung lượng các mục…";
            string[] allIds = _rules.Select(r => r.Id).ToArray();
            Analysis allPlan = await AnalyzeRulesAsync(allIds, token);
            ApplySummaries(allPlan);
            Status.Text = allPlan.TotalFiles == 0 && allPlan.TotalRegs == 0
                ? "Không tìm thấy tệp rác hoặc mục Registry cần dọn."
                : $"Tìm thấy {allPlan.TotalFiles} tệp ({FormatBytes(allPlan.TotalBytes)}) và {allPlan.TotalRegs} mục Registry. Chọn mục cần dọn.";
        });

    private async void AnalyzeSelection_Tick(object? sender, EventArgs e)
    {
        if (_operation is not null) return;
        _analysisDelay.Stop();
        _selectionAnalysisRunning = true;
        try
        {
            await RunAsync("Đang phân tích các mục đã chọn…", true, AnalyzeAsync);
        }
        finally
        {
            _selectionAnalysisRunning = false;
            UpdateButtons();
        }
    }

    private async Task AnalyzeAsync(CancellationToken token)
    {
        _plan = null;
        int revision = _selectionRevision;
        string[] ids = _rules.Where(r => r.Chosen).Select(r => r.Id).ToArray();
        if (ids.Length == 0)
        {
            Status.Text = _rules.Count == 0 ? "Không tìm thấy mục dọn dẹp phù hợp." : "Chưa chọn mục nào.";
            return;
        }

        Status.Text = "Đang phân tích các mục đã chọn…";
        Analysis plan = await AnalyzeRulesAsync(ids, token);
        // A newer selection already invalidated the previous preview and will be analyzed next.
        if (revision != _selectionRevision) return;
        _plan = plan;
        ApplySummaries(plan);
        Status.Text = $"{ids.Length} mục đã chọn · {plan.TotalFiles} tệp · {plan.TotalRegs} mục Registry · {FormatBytes(plan.TotalBytes)} có thể giải phóng.";
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is not null || _plan is not { Token: { } planToken } plan) return;
        Rule[] chosen = _rules.Where(rule => rule.Chosen).ToArray();
        string warnings = string.Join("\n", chosen.Where(rule => rule.Warning.Length + rule.CautionReason.Length > 0)
            .Select(rule => $"{rule.Name}: {rule.CautionReason} {rule.Warning}"));
        string confirmation = $"Dọn {plan.TotalFiles} tệp và {plan.TotalRegs} mục Registry theo bản xem trước?\n"
            + $"Dung lượng dự kiến: {FormatBytes(plan.TotalBytes)}.\n"
            + (warnings.Length > 0 ? $"\nCảnh báo:\n{warnings[..Math.Min(warnings.Length, 1500)]}\n" : "")
            + "\nThao tác không thể hoàn tác.";
        if (MessageBox.Show(Window.GetWindow(this), confirmation, "Xác nhận dọn dẹp",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        await RunAsync("Đang dọn theo bản xem trước…", false, token => CleanAsync(plan, planToken, token));
    }

    private async Task CleanAsync(Analysis plan, string planToken, CancellationToken token)
    {
        _plan = null;
        CleanResult result = await Call<CleanResult>("clean", token, planToken);
        if (!result.Success) throw new InvalidOperationException(result.Error ?? "Winapp2 không hoàn tất dọn dẹp.");
        foreach (Rule rule in _rules.Where(rule => result.CleanedIds.Contains(rule.Id))) rule.Chosen = false;
        string summary = $"Đã xóa {result.DeletedFiles} tệp và {result.DeletedRegs} mục Registry, giải phóng {FormatBytes(result.FreedBytes)}. "
            + $"Bỏ qua {result.SkippedFiles} tệp và {Math.Max(0, plan.TotalRegs - result.DeletedRegs)} mục Registry.";
        if (result.SkipReasons is { } skipped)
        {
            var reasons = new List<string>();
            if (skipped.Locked > 0) reasons.Add($"{skipped.Locked} tệp đang được sử dụng");
            if (skipped.Changed > 0) reasons.Add($"{skipped.Changed} tệp đã thay đổi sau khi quét");
            if (skipped.Denied > 0) reasons.Add($"{skipped.Denied} tệp bị từ chối quyền xóa");
            if (skipped.Other > 0) reasons.Add($"{skipped.Other} tệp không còn khả dụng hoặc không thể xóa");
            if (reasons.Count > 0) summary += $"\nLý do: {string.Join(", ", reasons)}.";
        }

        string[] analyzedIds = _rules.Where(rule => rule.Summary is not null).Select(rule => rule.Id).ToArray();
        Status.Text = $"{summary}\nĐang cập nhật dung lượng…";
        try
        {
            ApplySummaries(await AnalyzeRulesAsync(analyzedIds, token));
        }
        catch (Exception ex)
        {
            Status.Text = $"{summary}\nBảng vẫn hiển thị dung lượng trước khi dọn: {ex.Message}";
            return;
        }

        Status.Text = summary;
        if (!_rules.Any(rule => rule.Chosen) || !await _ensureLicensed()) return;

        try
        {
            await AnalyzeAsync(token);
            Status.Text = $"{summary}\n{Status.Text}";
        }
        catch (Exception ex)
        {
            Status.Text = $"{summary}\nKhông cập nhật được bản xem trước: {ex.Message}";
        }
    }

    private async void Advanced_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Đang đọc tùy chọn Winapp2…", false, async token =>
        {
            Settings settings = await Call<Settings>("getSettings", token);
            var history = await Call<List<History>>("getHistory", token);
            var all = new CheckBox { Content = "Hiện tất cả quy tắc đã phát hiện (kể cả mục có cảnh báo)", IsChecked = _includeAll };
            var exclusions = new TextBox { Text = string.Join(Environment.NewLine, settings.GlobalExclusions),
                AcceptsReturn = true, Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var historyText = new TextBox { IsReadOnly = true, Height = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = history.Count == 0 ? "Chưa có lịch sử." : string.Join(Environment.NewLine, history.Select(entry =>
                    $"{entry.Time.ToLocalTime():dd/MM/yyyy HH:mm} · {entry.DeletedFiles} tệp · {entry.DeletedRegs} mục Registry · {FormatBytes(entry.FreedBytes)}")) };
            var clearHistory = new CheckBox { Content = "Xóa lịch sử khi lưu" };
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(all);
            panel.Children.Add(new TextBlock { Text = "Loại trừ — mỗi dòng: FILE|đường dẫn|mẫu, PATH|đường dẫn hoặc REG|khóa", Margin = new Thickness(0, 12, 0, 4) });
            panel.Children.Add(exclusions);
            panel.Children.Add(new TextBlock { Text = "Lịch sử dọn dẹp", Margin = new Thickness(0, 12, 0, 4) });
            panel.Children.Add(historyText);
            panel.Children.Add(clearHistory);
            var save = new Button { Content = "Lưu tùy chọn", IsDefault = true, Margin = new Thickness(0, 10, 0, 0) };
            panel.Children.Add(save);
            var dialog = new Window { Title = "Tùy chọn nâng cao — Dọn dẹp", Width = 600, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
            save.Click += (_, _) => dialog.DialogResult = true;
            if (dialog.ShowDialog() != true) { Status.Text = "Đã đóng tùy chọn."; return; }
            if (!await _ensureLicensed()) { Status.Text = "Bản quyền không cho phép lưu tùy chọn."; return; }

            _plan = null;
            string[] updated = exclusions.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!updated.SequenceEqual(settings.GlobalExclusions))
            {
                var result = await Call<CommandResult>("setSettings", token,
                    new Dictionary<string, object?> { ["globalExclusions"] = updated });
                if (!result.Success) throw new InvalidOperationException(result.Error);
                ResetSummaries();
            }
            if (clearHistory.IsChecked == true)
            {
                var result = await Call<CommandResult>("clearHistory", token);
                if (!result.Success) throw new InvalidOperationException(result.Error);
            }
            bool includeAll = all.IsChecked == true;
            if (_view is not null && includeAll != _includeAll)
            {
                var selected = _rules.Where(rule => rule.Chosen).Select(rule => rule.Id).ToHashSet();
                _includeAll = includeAll;
                SetCatalog(await CatalogAsync(false, token), selected);
            }
            _includeAll = includeAll;
            if (_rules.Any(rule => rule.Chosen))
            {
                CancelButton.IsEnabled = true;
                await AnalyzeAsync(token);
            }
            else
            {
                Status.Text = "Đã lưu tùy chọn.";
            }
        });

    private async Task RunAsync(string message, bool cancellable, Func<CancellationToken, Task> action)
    {
        if (_operation is not null) return;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        UpdateButtons();
        Status.Text = message;
        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Thao tác bị chặn do bản quyền."; return; }
            CancelButton.IsEnabled = cancellable;
            await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            // Hủy tiến trình làm mất catalog/plan trong bộ nhớ của engine.
            _analysisDelay.Stop();
            SetCatalog(new Catalog(), []);
            _plan = null;
            Status.Text = "Đã hủy. Hãy quét rác lại để tạo bản xem trước.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            _operation = null;
            UpdateButtons();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is null && _analysisDelay.IsEnabled)
        {
            _analysisDelay.Stop();
            Status.Text = "Đã hủy phân tích. Thay đổi lựa chọn hoặc quét lại để tạo bản xem trước.";
            UpdateButtons();
            return;
        }

        _analysisDelay.Stop();
        CancelButton.IsEnabled = false;
        _operation?.Cancel();
    }

    private async Task<T> Call<T>(string method, CancellationToken token, params object[] args)
    {
        var clock = Stopwatch.StartNew();
        long lastUpdate = -150;
        int revision = _selectionRevision;
        bool finished = false;
        try
        {
            return await _engine.CallAsync<T>(method, args, update =>
            {
                long elapsed = clock.ElapsedMilliseconds;
                if (elapsed - lastUpdate < 150) return;
                string? message = FormatProgress(update);
                if (message is null) return;
                lastUpdate = elapsed;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (!finished && !token.IsCancellationRequested && revision == _selectionRevision)
                        Status.Text = message;
                }, DispatcherPriority.Background);
            }, token);
        }
        finally
        {
            finished = true;
        }
    }

    private static string? FormatProgress(JsonElement update)
    {
        string? phase = update.GetProperty("phase").GetString();
        bool registry = update.TryGetProperty("step", out var step) && step.GetString() == "registry";
        if (registry)
        {
            int done = update.GetProperty("done").GetInt32();
            int total = update.GetProperty("total").GetInt32();
            return phase == "clean"
                ? $"Đang dọn Registry… {done}/{total} mục đã xử lý."
                : $"Đang kiểm tra Registry… {done}/{total} mục.";
        }

        if (phase is not ("analyze" or "clean")) return null;
        int index = update.GetProperty("index").GetInt32();
        int count = update.GetProperty("total").GetInt32();
        long bytes = update.GetProperty("bytes").GetInt64();
        return phase == "clean"
            ? $"Đang dọn mục {index}/{count}… Đã xóa {update.GetProperty("files").GetInt32()} tệp ({FormatBytes(bytes)})."
            : $"Đang tính dung lượng mục {index}/{count}… {update.GetProperty("entryName").GetString()} ({FormatBytes(bytes)}).";
    }

    private Task<Catalog> CatalogAsync(bool refresh, CancellationToken token) =>
        Call<Catalog>("loadCatalog", token, _includeAll, refresh);

    private void SetCatalog(Catalog catalog, HashSet<string> selected)
    {
        _rules = catalog.Entries;
        foreach (Rule rule in _rules) rule.Chosen = selected.Contains(rule.Id);
        _view = CollectionViewSource.GetDefaultView(_rules);
        _view.Filter = item => item is Rule { HasDataOrUnanalyzed: true } rule &&
            (Groups.SelectedIndex <= 0 || Equals(rule.CategoryLabel, Groups.SelectedItem));
        Groups.ItemsSource = new[] { "Tất cả nhóm" }.Concat(_rules.Select(rule => rule.CategoryLabel).Distinct()).ToArray();
        Groups.SelectedIndex = 0;
        Rules.ItemsSource = _view;
    }

    private void Groups_SelectionChanged(object sender, SelectionChangedEventArgs e) => _view?.Refresh();

    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        Rule[] visible = Rules.Items.OfType<Rule>().ToArray();
        if (visible.Length == 0) return;

        bool choose = visible.Any(rule => !rule.Chosen);
        foreach (Rule rule in visible) rule.Chosen = choose;
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        _selectionRevision++;
        _analysisDelay.Stop();
        _plan = null;
        int count = _rules.Count(rule => rule.Chosen);
        if (count > 0) _analysisDelay.Start();
        Status.Text = count == 0 ? "Chưa chọn mục nào." : $"Đã chọn {count} mục. Đang chờ phân tích…";
        UpdateButtons();
    }

    private async Task<Analysis> AnalyzeRulesAsync(string[] ids, CancellationToken token)
    {
        Analysis analysis = await Call<Analysis>("analyze", token, (object)ids);
        if (analysis.Error is not null) throw new InvalidOperationException(analysis.Error);
        if (analysis.Aborted) throw new InvalidOperationException("Phiên Winapp2 đã kết thúc. Hãy quét lại danh mục.");
        return analysis;
    }

    private void ApplySummaries(Analysis analysis)
    {
        bool visibilityChanged = false;
        foreach (Rule rule in _rules)
        {
            if (!analysis.Results.TryGetValue(rule.Id, out var result)) continue;
            bool wasVisible = rule.HasDataOrUnanalyzed;
            rule.SetCounts(result.Matched ?? new RuleCounts
            {
                Bytes = result.Bytes,
                FileCount = result.FileCount,
                RegCount = result.RegCount,
            });
            if (!rule.HasDataOrUnanalyzed) rule.Chosen = false;
            visibilityChanged |= wasVisible != rule.HasDataOrUnanalyzed;
        }
        if (visibilityChanged) _view?.Refresh();
    }

    private void ResetSummaries()
    {
        foreach (Rule rule in _rules) rule.SetCounts(null);
        _view?.Refresh();
    }

    private void UpdateButtons()
    {
        bool idle = _operation is null;
        bool pending = _analysisDelay.IsEnabled;
        ScanButton.IsEnabled = AdvancedButton.IsEnabled = idle && !pending;
        Rules.IsEnabled = idle || _selectionAnalysisRunning;
        CleanButton.IsEnabled = idle && !pending && _plan is { Token: not null } plan && (plan.TotalFiles > 0 || plan.TotalRegs > 0);
        CancelButton.IsEnabled = pending || (_selectionAnalysisRunning && _operation is { IsCancellationRequested: false });
        BusyBar.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / 1073741824d:0.##} GB" :
        bytes >= 1L << 20 ? $"{bytes / 1048576d:0.##} MB" :
        bytes >= 1024 ? $"{bytes / 1024d:0.##} KB" : $"{bytes} B";

    public sealed class Rule : IActionRow, INotifyPropertyChanged
    {
        private bool _chosen;
        private RuleCounts? _counts;
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string CategoryLabel { get; init; } = "";
        public bool Safe { get; init; }
        bool IActionRow.CanChoose => true;
        public string Warning { get; init; } = "";
        public string CautionReason { get; init; } = "";
        public string RawText { get; init; } = "";
        public bool Chosen
        {
            get => _chosen;
            set
            {
                if (_chosen == value) return;
                _chosen = value;
                PropertyChanged?.Invoke(this, new(nameof(Chosen)));
            }
        }
        internal bool HasDataOrUnanalyzed => _counts is null || _counts.FileCount > 0 || _counts.RegCount > 0;

        public string? Summary => _counts switch
        {
            null => null,
            { FileCount: 0, RegCount: > 0 } counts => $"{counts.RegCount} mục Registry",
            { } counts => $"{counts.FileCount} tệp · {FormatBytes(counts.Bytes)}"
        };

        internal void SetCounts(RuleCounts? counts)
        {
            if (_counts == counts) return;
            _counts = counts;
            PropertyChanged?.Invoke(this, new(nameof(Summary)));
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed record Catalog { public List<Rule> Entries { get; init; } = []; }
    internal sealed record RuleCounts
    {
        public long Bytes { get; init; }
        public int FileCount { get; init; }
        public int RegCount { get; init; }
    }

    private sealed record Preview
    {
        public long Bytes { get; init; }
        public int FileCount { get; init; }
        public int RegCount { get; init; }
        public RuleCounts? Matched { get; init; }
    }

    private sealed record Analysis
    {
        public bool Aborted { get; init; }
        public string? Token { get; init; }
        public string? Error { get; init; }
        public Dictionary<string, Preview> Results { get; init; } = [];
        public long TotalBytes { get; init; }
        public int TotalFiles { get; init; }
        public int TotalRegs { get; init; }
    }

    private sealed record CommandResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
    }

    private sealed record CleanResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public long FreedBytes { get; init; }
        public int DeletedFiles { get; init; }
        public int DeletedRegs { get; init; }
        public int SkippedFiles { get; init; }
        public string[] CleanedIds { get; init; } = [];
        public SkipReasons? SkipReasons { get; init; }
    }

    private sealed record SkipReasons
    {
        public int Locked { get; init; }
        public int Changed { get; init; }
        public int Denied { get; init; }
        public int Other { get; init; }
    }

    private sealed record Settings
    {
        public string[] GlobalExclusions { get; init; } = [];
    }

    private sealed record History
    {
        public DateTimeOffset Time { get; init; }
        public long FreedBytes { get; init; }
        public int DeletedFiles { get; init; }
        public int DeletedRegs { get; init; }
    }
}
