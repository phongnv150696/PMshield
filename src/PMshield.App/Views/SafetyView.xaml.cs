using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class SafetyView : UserControl
{
    private readonly Func<Task<bool>> _licensed;
    private CancellationTokenSource? _cancel;
    private SafetyReport? _report;
    private int _selection;
    private string[] _files = [];
    private string? _folder;
    private DataGrid? _pinnedGrid;

    public SafetyView(Func<Task<bool>> licensed)
    {
        InitializeComponent();
        _licensed = licensed;
        GroupNavigation.SelectionChanged += (_, _) =>
        {
            if (GroupNavigation.SelectedItem is ListBoxItem { Tag: Expander group })
            {
                group.IsExpanded = true;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (group.Parent == Results)
                        ResultsScroll.ScrollToVerticalOffset(group.TranslatePoint(new Point(), Results).Y);
                }, DispatcherPriority.Loaded);
            }
        };
        TablePane.PreviewMouseWheel += (_, e) =>
        {
            if (ResultsScroll.ScrollableHeight <= 0) return;
            double scrollStep = SystemParameters.WheelScrollLines == -1
                ? ResultsScroll.ViewportHeight : SystemParameters.WheelScrollLines * 18.0;
            ResultsScroll.ScrollToVerticalOffset(ResultsScroll.VerticalOffset - e.Delta / 120.0 * scrollStep);
            e.Handled = true;
        };
        ResultsScroll.ScrollChanged += (_, _) => UpdatePinnedHeaders();
        Results.SizeChanged += (_, _) => UpdatePinnedHeaders();
        Files.Click += (_, _) =>
        {
            if (_files.Length > 0) _files = [];
            else
            {
                var picker = new OpenFileDialog { Multiselect = true, Title = "Chọn tệp cần xem thông tin" };
                if (picker.ShowDialog(Window.GetWindow(this)) == true) _files = picker.FileNames;
            }
            UpdateScope();
        };
        WebFolder.Click += (_, _) =>
        {
            if (_folder != null) _folder = null;
            else
            {
                var picker = new OpenFolderDialog { Title = "Chọn thư mục trang web" };
                if (picker.ShowDialog(Window.GetWindow(this)) == true) _folder = picker.FolderName;
            }
            UpdateScope();
        };
        Scan.Click += async (_, _) => await RunAsync();
        Stop.Click += (_, _) => _cancel?.Cancel();
        Export.Click += async (_, _) => await ExportAsync();
        Attention.Checked += (_, _) => Render();
        Attention.Unchecked += (_, _) => Render();
        Search.TextChanged += (_, _) => Render();
        Technical.Checked += (_, _) => Render();
        Technical.Unchecked += (_, _) => Render();
        History.SelectionChanged += async (_, _) => await OpenHistoryAsync();
        RefreshHistory();
    }

    internal void StopScan() => _cancel?.Cancel();

    private void UpdateScope()
    {
        Files.Content = _files.Length == 0 ? "Chọn tệp…" : $"Bỏ chọn {_files.Length} tệp";
        WebFolder.Content = _folder == null ? "Chọn thư mục web…" : "Bỏ chọn thư mục web";
        Scope.Text = _folder == null ? "" : "Thư mục web sẽ kiểm tra: " + _folder;
    }

    private void RefreshHistory()
    {
        History.Items.Clear();
        try
        {
            if (!Directory.Exists(SafetyCheck.HistoryDirectory)) return;
            foreach (var file in new DirectoryInfo(SafetyCheck.HistoryDirectory).GetFiles("*.json").OrderByDescending(f => f.Name))
                History.Items.Add(new ComboBoxItem { Content = file.LastWriteTime.ToString("dd/MM/yyyy HH:mm:ss"), Tag = file.FullName });
        }
        catch (Exception) { Status.Text = "Chưa đọc được lịch sử đã lưu trên máy."; }
    }

    private async Task OpenHistoryAsync()
    {
        int request = ++_selection;
        if (History.SelectedItem is not ComboBoxItem { Tag: string path }) return;
        try
        {
            var report = await SafetyCheck.ReadAsync(path);
            if (request != _selection) return;
            _report = report;
            ShowSummary();
        }
        catch (Exception) { if (request == _selection) Status.Text = "Chưa đọc được bản báo cáo đã chọn."; }
    }

    private async Task RunAsync()
    {
        if (_cancel != null) return;
        using var cancellation = new CancellationTokenSource();
        _cancel = cancellation;
        ++_selection;
        Files.IsEnabled = WebFolder.IsEnabled = Scan.IsEnabled = Export.IsEnabled = History.IsEnabled = Days.IsEnabled = false;
        try
        {
            if (!await _licensed()) return;
            Stop.IsEnabled = true;
            Status.Text = "Đang kiểm tra máy…";
            var progress = new Progress<int>(n => { if (_cancel == cancellation) Status.Text = $"Đang kiểm tra máy · Đã đọc {n} phần…"; });
            var latestPath = (History.Items.Cast<ComboBoxItem>().FirstOrDefault()?.Tag as string);
            var report = await SafetyCheck.ScanAsync(new[] { 1, 7, 30 }[Days.SelectedIndex], cancellation.Token, progress);
            await SafetyCheck.AddSelectedFilesAsync(report, _files, _folder, cancellation.Token);
            Stop.IsEnabled = false;
            if (latestPath != null)
            {
                try { SafetyCheck.Compare(report, await SafetyCheck.ReadAsync(latestPath)); }
                catch (Exception) { /* A missing earlier report does not invalidate this scan. */ }
            }
            _report = report;
            Search.Clear();
            ShowSummary();
            try { await SafetyCheck.SaveHistoryAsync(report); RefreshHistory(); }
            catch (Exception) { Status.Text += " Chưa lưu được lịch sử. Bạn vẫn có thể bấm Lưu báo cáo."; }
        }
        catch (OperationCanceledException) { Status.Text = "Đã dừng kiểm tra."; }
        catch (Exception) { Status.Text = "Chưa hoàn tất kiểm tra. Hãy thử lại hoặc nhờ người hỗ trợ."; }
        finally
        {
            _cancel = null;
            Files.IsEnabled = WebFolder.IsEnabled = Scan.IsEnabled = History.IsEnabled = Days.IsEnabled = true;
            Stop.IsEnabled = false;
            Export.IsEnabled = _report != null;
        }
    }

    private void ShowSummary()
    {
        if (_report == null) return;
        var findings = SafetyFinding.From(_report).ToList();
        Status.Text = $"{_report.Started:dd/MM/yyyy HH:mm} · {SafetyFinding.DefenderSummary(_report)} · " +
            $"{findings.Count(f => f.Priority <= 1)} mục nghi ngờ · {findings.Count(f => f.Priority == 2)} mục chưa đủ dữ liệu.";
        Export.IsEnabled = true;
        Render();
    }

    private void Render()
    {
        if (Results == null) return;
        Results.Children.Clear();
        GroupNavigation.Items.Clear();
        PinnedHeader.Visibility = Visibility.Collapsed;
        PinnedColumns.Visibility = Visibility.Collapsed;
        ClearPinnedColumns();
        if (_report == null) return;
        string term = Search.Text.Trim();
        var textStyle = new Style(typeof(TextBlock), (Style)FindResource("DataGridCellText"));
        textStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.NoWrap));
        textStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        var labelStyle = new Style(typeof(TextBlock), textStyle);
        foreach (int priority in new[] { 0, 1 })
        {
            var trigger = new DataTrigger { Binding = new Binding(nameof(SafetyTableRow.Priority)), Value = priority };
            trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty,
                new DynamicResourceExtension(priority == 0 ? "DangerText" : "WarningText")));
            trigger.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            labelStyle.Triggers.Add(trigger);
        }

        foreach (var table in SafetyTable.From(_report, showTechnical: Technical.IsChecked == true))
        {
            var rows = table.Rows.Where(row =>
                (Attention.IsChecked != true || row.Priority <= 3) &&
                (table.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                    row.Cells.Any(cell => cell.Contains(term, StringComparison.CurrentCultureIgnoreCase)))).ToList();
            if (rows.Count == 0) continue;
            var grid = new DataGrid
            {
                IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false,
                CanUserDeleteRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                MinHeight = 65, MinRowHeight = 28, ItemsSource = rows,
                SelectionUnit = DataGridSelectionUnit.Cell,
                Style = (Style)FindResource("ResultGrid")
            };
            ScrollViewer.SetVerticalScrollBarVisibility(grid, ScrollBarVisibility.Disabled);
            grid.ColumnDisplayIndexChanged += (_, _) =>
            {
                if (_pinnedGrid == grid) _pinnedGrid = null;
                _ = Dispatcher.InvokeAsync(UpdatePinnedHeaders, DispatcherPriority.Loaded);
            };
            grid.PreviewMouseDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2 || e.OriginalSource is not Visual source) return;
                var cell = FindAncestorCell(source);
                if (cell?.DataContext is not SafetyTableRow row || cell.Column is not DataGridTextColumn column) return;
                e.Handled = ShowCellDetail((string)column.Header, row.Cells[grid.Columns.IndexOf(column)]);
            };
            grid.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && grid.CurrentCell.Item is SafetyTableRow row &&
                    grid.CurrentCell.Column is DataGridTextColumn column)
                    e.Handled = ShowCellDetail((string)column.Header, row.Cells[grid.Columns.IndexOf(column)]);
            };
            var headerTemplate = (DataTemplate)FindResource("SafetyColumnHeader");
            for (int i = 0; i < table.Headers.Length; i++)
            {
                bool isAssessment = i == 0 && table.HasAssessment;
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = table.Headers[i],
                    HeaderTemplate = headerTemplate,
                    Binding = new Binding($"{nameof(SafetyTableRow.Cells)}[{i}]"),
                    Width = ColumnWidth(table.Headers[i]),
                    MinWidth = 56,
                    ElementStyle = isAssessment ? labelStyle : textStyle
                });
            }
            var group = new Expander
            {
                Header = new TextBlock { Text = $"{table.Title} ({rows.Count})", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold },
                Content = grid, IsExpanded = true, Margin = new Thickness(0, 4, 0, 12)
            };
            Results.Children.Add(group);
            GroupNavigation.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = table.Title, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6,5,6,5) },
                Tag = group
            });
        }
        if (Results.Children.Count == 0)
        {
            Results.Children.Add(new TextBlock { Text = "Không có mục phù hợp với bộ lọc." });
            return;
        }

        ResultsScroll.ScrollToTop();
        CurrentTableTitle.Text = ((TextBlock)((Expander)Results.Children[0]).Header).Text;
        PinnedHeader.Visibility = Visibility.Visible;
        _ = Dispatcher.InvokeAsync(UpdatePinnedHeaders, DispatcherPriority.Loaded);
    }

    private static DataGridLength ColumnWidth(string header) => header switch
    {
        "Mức chú ý" => new(116),
        "Thời điểm" or "Ngày tạo" or "Ngày sửa" => new(108),
        "Mã tiến trình" or "Số tiến trình" or "Kích thước" => new(88),
        "Nguồn" => new(112),
        "Đường dẫn tệp chạy" or "Vị trí tệp" or "Lệnh mở chương trình" or "Nội dung lỗi"
            => new(3, DataGridLengthUnitType.Star),
        _ => new(1, DataGridLengthUnitType.Star)
    };

    private static DataGridCell? FindAncestorCell(Visual source)
    {
        for (DependencyObject? element = source; element is Visual; element = VisualTreeHelper.GetParent(element))
            if (element is DataGridCell cell) return cell;
        return null;
    }

    private bool ShowCellDetail(string heading, string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        var content = new TextBox
        {
            Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8)
        };
        AutomationProperties.SetName(content, heading);
        var close = new Button
        {
            Content = "Đóng", IsCancel = true, MinWidth = 84, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0), Style = (Style)FindResource("SecondaryButton")
        };
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);
        layout.Children.Add(content);
        var dialog = new Window
        {
            Owner = Window.GetWindow(this), Title = heading, Width = 680, Height = 360,
            MinWidth = 320, MinHeight = 180, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout
        };
        dialog.SetResourceReference(BackgroundProperty, "CardBg");
        dialog.Loaded += (_, _) => content.Focus();
        dialog.ShowDialog();
        return true;
    }

    private void UpdatePinnedHeaders()
    {
        if (PinnedHeader.Visibility != Visibility.Visible || !Results.IsArrangeValid) return;

        foreach (var group in Results.Children.OfType<Expander>())
        {
            double bottom = group.TranslatePoint(new Point(0, group.ActualHeight), ResultsScroll).Y;
            if (bottom <= 0) continue;
            CurrentTableTitle.Text = ((TextBlock)group.Header).Text;

            if (group.IsExpanded && group.Content is DataGrid grid &&
                grid.Template?.FindName("DG_ScrollViewer", grid) is ScrollViewer inner &&
                inner.Template?.FindName("PART_ColumnHeadersPresenter", inner) is DataGridColumnHeadersPresenter header)
            {
                Point position = header.TranslatePoint(new Point(), ResultsScroll);
                if (position.Y < 0 && header.ActualHeight > 0)
                {
                    if (_pinnedGrid != grid) BuildPinnedColumns(grid);
                    Canvas.SetLeft(PinnedColumnLabels, position.X - inner.HorizontalOffset);
                    Canvas.SetTop(PinnedColumnLabels, Math.Min(0, bottom - header.ActualHeight));
                    PinnedColumnLabels.MinHeight = header.ActualHeight;
                    PinnedColumns.Visibility = Visibility.Visible;
                    return;
                }
            }
            break;
        }

        PinnedColumns.Visibility = Visibility.Collapsed;
        ClearPinnedColumns();
    }

    private void ClearPinnedColumns()
    {
        _pinnedGrid = null;
        PinnedColumnLabels.Children.Clear();
    }

    private void BuildPinnedColumns(DataGrid grid)
    {
        PinnedColumnLabels.Children.Clear();
        PinnedColumnLabels.SetResourceReference(Panel.BackgroundProperty, "SurfaceBg");
        foreach (var column in grid.Columns.OrderBy(column => column.DisplayIndex))
        {
            var label = new TextBlock
            {
                Text = (string)column.Header,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 4, 8, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetBinding(WidthProperty, new Binding(nameof(DataGridColumn.ActualWidth)) { Source = column });
            PinnedColumnLabels.Children.Add(label);
        }
        _pinnedGrid = grid;
    }

    private async Task ExportAsync()
    {
        var report = _report;
        if (report == null || !await _licensed()) return;
        var dialog = new SaveFileDialog { FileName = $"Kiem-tra-an-toan-{report.Started:yyyyMMdd-HHmm}", DefaultExt = ".xlsx",
            Filter = "Báo cáo Excel (*.xlsx)|*.xlsx|Báo cáo tiếng Việt (*.txt)|*.txt|Chi tiết kỹ thuật (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            if (dialog.FilterIndex == 1) await Task.Run(() => SafetyWorkbook.Save(dialog.FileName, report));
            else await File.WriteAllTextAsync(dialog.FileName, dialog.FilterIndex == 2
                ? report.Format()
                : JsonSerializer.Serialize(report, SafetyJsonContext.Default.SafetyReport), Encoding.UTF8);
            Status.Text = "Đã lưu báo cáo tại " + dialog.FileName;
        }
        catch (Exception) { Status.Text = "Chưa lưu được báo cáo. Hãy chọn một thư mục khác."; }
    }
}
