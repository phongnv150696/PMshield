using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PMshield.App.Services;
using PMshield.App.Views.Dialogs;

namespace PMshield.App.Views;

public partial class RecoveryView : UserControl
{
    private static readonly Choice[] QuickCategories = [
        new("Tất cả loại tệp", "ALL"), new("Ảnh", "PICTURE"), new("Video và âm thanh", "MEDIA"),
        new("Tài liệu và tệp nén", "DOCUMENTS_ARCHIVES")];
    private static readonly Choice[] DeepCategories = [
        new("Tất cả định dạng", "ALL", "all"), new("Ảnh & video", "VISUAL", "media"),
        new("Chỉ ảnh", "PICTURE", "photo"), new("Video và âm thanh", "MEDIA", "video"),
        new("Tài liệu và tệp nén", "DOCUMENTS_ARCHIVES", "docs")];

    private readonly Func<Task<bool>> _ensureLicensed;
    private readonly RecoverySession _session = new();
    private readonly ObservableCollection<Row> _rows = [];
    private readonly ICollectionView _view;
    private CancellationTokenSource? _scan;
    private CancellationTokenSource? _eraseOperation;
    private bool _busy;
    private string _lastDrive = "";

    public RecoveryView(Func<Task<bool>> ensureLicensed)
    {
        InitializeComponent();
        _ensureLicensed = ensureLicensed;
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = Matches;
        RecoveryGrid.ItemsSource = _view;
        RecoveryGrid.ActionSelectionChanged += UpdateButtons;
        Drive.SelectionChanged += (_, _) => UpdateButtons();
        Types.ItemsSource = new[] { "Tất cả loại tệp" };
        Types.SelectedIndex = 0;
        Availability.ItemsSource = new[] { "Mọi trạng thái", "Có thể sao chép", "Chỉ thông tin" };
        Availability.SelectedIndex = 0;
        ModeChanged(this, new RoutedEventArgs());
        Loaded += (_, _) => RefreshDrives();
        Application.Current.Exit += (_, _) => { _scan?.Cancel(); _session.Dispose(); };
        UpdateButtons();
    }

    private void RefreshDrives()
    {
        if (_busy) return;
        string? preferred = Drive.SelectedItem as string ?? Path.GetPathRoot(Environment.SystemDirectory);
        string[] drives = DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => d.Name).ToArray();
        Drive.ItemsSource = drives;
        Drive.SelectedItem = preferred;
        if (Drive.SelectedIndex < 0 && drives.Length != 0) Drive.SelectedIndex = 0;
        UpdateButtons();
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        bool deep = Deep.IsChecked == true;
        Category.ItemsSource = deep ? DeepCategories : QuickCategories;
        Category.SelectedIndex = 0;
        WholeDrive.Visibility = deep ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Drive.SelectedItem is not string drive || Category.SelectedItem is not Choice choice) return;
        using var cancellation = new CancellationTokenSource();
        SetBusy(true);
        var pending = new ConcurrentQueue<RecoverySession.FoundFile>();
        string phase = "Đang chuẩn bị quét…";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            Drain(pending, 250);
            Status.Text = $"{Volatile.Read(ref phase)} Đã tìm thấy {_rows.Count} mục.";
        };

        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Quét bị chặn do bản quyền."; return; }

            string? staging = null;
            if (choice.PhotoFormat is not null)
            {
                if (!ActivityCleanup.IsAdministrator())
                    throw new InvalidOperationException("Quét sâu cần quyền quản trị. Hãy mở PMshield bằng Run as administrator.");
                var picker = new OpenFolderDialog { Title = "PhotoRec: chọn thư mục làm việc trên ổ đĩa khác" };
                if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
                staging = picker.FolderName;
                RecoverySession.ValidatePhotoStaging(drive, staging);
                if (MessageBox.Show(Window.GetWindow(this),
                        $"Quét sâu ổ {drive}? PhotoRec sẽ ghi tệp tìm được vào thư mục làm việc riêng trong:\n{staging}\n\n"
                        + "Sau khi quét, chỉ các tệp bạn chọn mới được sao chép tới thư mục đích.",
                        "Xác nhận quét sâu", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (!await _ensureLicensed()) { Status.Text = "Quét bị chặn do bản quyền."; return; }
            }

            _lastDrive = drive;
            _rows.Clear();
            Types.ItemsSource = new[] { "Tất cả loại tệp" };
            Types.SelectedIndex = 0;
            _scan = cancellation;
            UpdateButtons();
            timer.Start();
            string outcome;
            try
            {
                await _session.ScanAsync(drive, choice.ScanCategory, choice.PhotoFormat, WholeDrive.IsChecked == true,
                    staging, pending.Enqueue, message => Volatile.Write(ref phase, message), _ensureLicensed, cancellation.Token);
                outcome = "Quét xong.";
            }
            catch (OperationCanceledException) { outcome = "Đã dừng quét; giữ các kết quả đã đọc."; }
            catch (Exception ex) { outcome = $"Quét dừng: {ex.Message}"; }

            timer.Stop();
            Drain(pending);
            string? work = _session.PhotoDirectory;
            Status.Text = $"{outcome} Tìm thấy {_rows.Count} mục; {_rows.Count(row => row.CanCopy)} tệp có thể sao chép."
                + (work is null ? "" : $"\nThư mục làm việc PhotoRec: {work}");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            timer.Stop();
            _scan = null;
            SetBusy(false);
        }
    }

    private void Drain(ConcurrentQueue<RecoverySession.FoundFile> pending, int limit = int.MaxValue)
    {
        if (pending.IsEmpty) return;
        string? selected = Types.SelectedItem as string;
        while (limit-- > 0 && pending.TryDequeue(out var file))
            _rows.Add(new Row(file));
        string[] types = new[] { "Tất cả loại tệp" }
            .Concat(_rows.Select(row => row.Type).Distinct().Order()).ToArray();
        if (Types.ItemsSource is not string[] current || !types.SequenceEqual(current))
        {
            Types.ItemsSource = types;
            Types.SelectedItem = selected;
            if (Types.SelectedIndex < 0) Types.SelectedIndex = 0;
        }
        RefreshRowNumbers();
        UpdateButtons();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        UpdateButtons();
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        Row[] selected = _rows.Where(row => row.Chosen && row.CanCopy).ToArray();
        if (_busy || selected.Length == 0) return;
        SetBusy(true);
        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Khôi phục bị chặn do bản quyền."; return; }
            var picker = new OpenFolderDialog { Title = "Chọn thư mục đích để lưu tệp khôi phục" };
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(downloads)) picker.InitialDirectory = downloads;
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            string destination = picker.FolderName;
            string warning = string.Equals(Path.GetPathRoot(destination), _lastDrive, StringComparison.OrdinalIgnoreCase)
                ? "\n\nĐích nằm trên ổ vừa quét. Ghi vào cùng ổ có thể làm mất dữ liệu đã xóa còn sót." : "";
            if (MessageBox.Show(Window.GetWindow(this),
                    $"Sao chép {selected.Length} tệp đã chọn vào:\n{destination}\n\nTệp trùng tên sẽ được đổi tên.{warning}",
                    "Xác nhận khôi phục", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (!await _ensureLicensed()) { Status.Text = "Khôi phục bị chặn do bản quyền."; return; }

            Status.Text = "Đang sao chép các tệp đã chọn…";
            int count = 0;
            var errors = new List<string>();
            foreach (Row row in selected)
            {
                try
                {
                    await _session.CopyAsync(row.File, destination);
                    row.Chosen = false;
                    count++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    if (errors.Count < 10) errors.Add($"{row.Name}: {ex.Message}");
                }
            }
            Status.Text = $"Đã sao chép {count}/{selected.Length} tệp tới {destination}.";
            if (errors.Count > 0)
                MessageBox.Show(Window.GetWindow(this), Status.Text + "\n\n" + string.Join("\n", errors),
                    "Kết quả khôi phục", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    internal bool IsErasing => _eraseOperation is not null;

    private async void EraseSelected_Click(object sender, RoutedEventArgs e)
    {
        Row[] chosen = _rows.Where(row => row.Chosen).ToArray();
        Row[] selected = chosen.Where(row => row.CanErase).ToArray();
        if (_busy || selected.Length == 0) return;
        using var cancellation = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Xóa triệt để bị chặn do bản quyền."; return; }
            int skipped = chosen.Length - selected.Length;
            string scope = skipped == 0 ? "" : $" {skipped} mục không đủ điều kiện sẽ được giữ lại.";
            var confirm = new ListDialog(Window.GetWindow(this), "Xác nhận xóa triệt để",
                $"Ghi đè rồi xóa {selected.Length} tệp sau đây?{scope}",
                selected.Select(row => $"{row.Name} · {row.File.ScanLayer}\n{row.File.PhysicalPath}").ToArray(),
                "Không thể hoàn tác. Với kết quả từ bộ nhớ đệm hoặc PhotoRec, thao tác chỉ xóa bản tìm được. "
                + "Ghi đè không bảo đảm xóa vật lý trên SSD hoặc xóa các bản sao khác.",
                "Xóa triệt để", danger: true);
            if (confirm.ShowDialog() != true) return;
            if (!await _ensureLicensed()) { Status.Text = "Xóa triệt để bị chặn do bản quyền."; return; }

            _eraseOperation = cancellation;
            StopEraseButton.Content = "Dừng sau tệp hiện tại";
            PreviewImage.Source = null;
            UpdateButtons();

            int erased = 0;
            int errors = 0;
            var details = new List<string>();
            foreach (Row row in selected)
            {
                if (cancellation.IsCancellationRequested) break;
                Status.Text = $"Đang ghi đè và xóa: {row.Name} ({erased + errors + 1}/{selected.Length})…";
                try
                {
                    await Task.Run(() => _session.Erase(row.File));
                    _rows.Remove(row);
                    RefreshRowNumbers();
                    erased++;
                    UpdateButtons();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    errors++;
                    if (details.Count < 10) details.Add($"{row.Name}: {ex.Message}");
                }
            }

            int pending = selected.Length - erased - errors;
            Status.Text = $"Đã ghi đè và xóa {erased}/{selected.Length} tệp."
                + (pending > 0 ? $" Đã dừng; chưa xử lý {pending} tệp." : "")
                + (errors > 0 ? $" {errors} tệp gặp lỗi. Hãy quét lại để cập nhật." : "");
            if (details.Count > 0)
            {
                new ListDialog(Window.GetWindow(this), "Kết quả xóa triệt để", Status.Text, details,
                    "Tệp gặp lỗi trong lúc ghi đè có thể đã bị thay đổi một phần.", "Đóng", cancelLabel: null).ShowDialog();
            }
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            _eraseOperation = null;
            SetBusy(false);
        }
    }

    private async void WipeFreeSpace_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Drive.SelectedItem is not string drive) return;
        using var cancellation = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            if (!await _ensureLicensed()) { Status.Text = "Làm sạch bị chặn do bản quyền."; return; }
            var plan = await Task.Run(() => FreeSpaceWipe.Prepare(drive));
            double minutes = Math.Max(1, Math.Ceiling(plan.BytesToWrite / (100d * 1024 * 1024 * 60)));
            var confirm = new ListDialog(Window.GetWindow(this), "Xác nhận làm sạch vùng trống",
                $"Ghi đè vùng trống trên ổ {plan.Root}?",
                [
                    $"Ổ đĩa: {plan.Root} · Dự kiến ghi tối đa {FormatBytes(plan.BytesToWrite)}",
                    $"Chừa {FormatBytes(plan.Reserve)} dự phòng. Ước tính khoảng {minutes:N0} phút ở 100 MiB/s.",
                ],
                "Áp dụng cho vùng trống của cả ổ, gồm dữ liệu đã xóa ngoài kết quả đang chọn. Tệp đang tồn tại không bị xóa. "
                + "Không thể hoàn tác phần đã ghi. Trên SSD, ghi đè không bảo đảm xóa vật lý.",
                "Làm sạch vùng trống", danger: true);
            if (confirm.ShowDialog() != true) return;
            if (!await _ensureLicensed()) { Status.Text = "Làm sạch bị chặn do bản quyền."; return; }

            _eraseOperation = cancellation;
            StopEraseButton.Content = "Hủy làm sạch";
            UpdateButtons();
            Status.Text = $"Đang làm sạch vùng trống trên ổ {drive}…";
            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 0;
            IProgress<long> progress = new Progress<long>(written =>
            {
                if (_eraseOperation != cancellation) return;
                ProgressBar.Value = 100d * written / plan.BytesToWrite;
                Status.Text = $"{(cancellation.IsCancellationRequested ? "Đang dừng" : "Đang làm sạch")} ổ {drive} · "
                    + $"{FormatBytes(written)} / {FormatBytes(plan.BytesToWrite)}";
            });
            var result = await Task.Run(() => plan.Run(progress.Report, cancellation.Token));
            string outcome = result.Cancelled ? "Đã dừng theo yêu cầu" :
                result.Written < plan.BytesToWrite ? "Đã dừng để giữ dung lượng dự phòng" : "Làm sạch vùng trống hoàn tất";
            Status.Text = $"{outcome}. Đã ghi {FormatBytes(result.Written)} trên ổ {drive}.";
        }
        catch (Exception ex) { Status.Text = $"Không hoàn tất làm sạch vùng trống: {ex.Message}"; }
        finally
        {
            _eraseOperation = null;
            ProgressBar.IsIndeterminate = true;
            ProgressBar.Value = 0;
            SetBusy(false);
        }
    }

    private void StopErase_Click(object sender, RoutedEventArgs e)
    {
        _eraseOperation?.Cancel();
        UpdateButtons();
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / 1073741824d:0.##} GiB" :
        bytes >= 1L << 20 ? $"{bytes / 1048576d:0.##} MiB" :
        bytes >= 1024 ? $"{bytes / 1024d:0.##} KiB" : $"{bytes} byte";

    private void Help_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(Window.GetWindow(this),
            "Quét nhanh tìm tệp trong Thùng rác, ảnh bộ nhớ đệm và lối tắt. Quét sâu đọc thêm nhật ký NTFS và chạy PhotoRec; "
            + "cần quyền quản trị và thư mục làm việc trên ổ đĩa khác. Thư mục đó giữ các tệp PhotoRec tìm được để bạn có thể kiểm tra lại.\n\n"
            + "Mục chỉ còn thông tin không có nội dung để sao chép. Chọn các tệp có thể khôi phục và chọn thư mục đích (nên ở ổ khác). "
            + "Các bản gốc trong Thùng rác và những tệp trùng tên ở thư mục đích được giữ nguyên khi khôi phục.\n\n"
            + "Xóa triệt để ghi đè tệp đã chọn còn nội dung. Với tệp đã mất nội dung, Làm sạch vùng trống áp dụng cho cả ổ đã chọn. Ghi đè không bảo đảm xóa vật lý trên SSD.",
            "Trợ giúp khôi phục tệp", MessageBoxButton.OK, MessageBoxImage.Information);

    private bool Matches(object item) => item is Row row
        && (Types.SelectedIndex < 1 || Equals(Types.SelectedItem, row.Type))
        && (Availability.SelectedIndex < 1 || row.CanCopy == (Availability.SelectedIndex == 1))
        && row.Name.Contains(Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        _view?.Refresh();
        RefreshRowNumbers();
    }

    private void RefreshRowNumbers()
    {
        if (_view is null) return;

        int number = 1;
        foreach (Row row in _view.Cast<Row>())
            row.Number = number++;
    }

    private void Inspect_Click(object sender, SelectionChangedEventArgs e)
    {
        if (PreviewImage is null || PreviewIcon is null) return;
        PreviewImage.Source = null;
        PreviewIcon.Visibility = Visibility.Collapsed;

        if (RecoveryGrid.SelectedItem is Row row)
        {
            bool isImage = row.Type.ToUpperInvariant() is "JPG" or "JPEG" or "PNG" or "GIF" or "BMP";
            if (isImage && row.CanCopy)
            {
                PreviewImage.Visibility = Visibility.Visible;
                PreviewIcon.Visibility = Visibility.Collapsed;
                _ = LoadPreviewAsync(row);
            }
            else
            {
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewIcon.Visibility = Visibility.Visible;
            }
        }
        else
        {
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewIcon.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadPreviewAsync(Row row)
    {
        try
        {
            if (!await _ensureLicensed())
            {
                Status.Text = "Xem trước bị chặn do bản quyền.";
                return;
            }
            BitmapImage bitmap = await Task.Run(() =>
            {
                using var source = _session.OpenSource(row.File);
                if (source.Length > 16 * 1024 * 1024)
                    throw new IOException("Ảnh vượt quá giới hạn xem trước 16 MB.");

                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 320;
                image.StreamSource = source;
                image.EndInit();
                image.Freeze();
                return image;
            });
            if (ReferenceEquals(RecoveryGrid.SelectedItem, row)) PreviewImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(RecoveryGrid.SelectedItem, row))
                Status.Text = $"Không xem trước được ảnh: {ex.Message}";
        }
    }

    private void PreviewImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (PreviewImage.Source is null) return;
        var preview = new Window
        {
            Title = "Xem trước ảnh",
            Width = 720,
            Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this),
            Content = new Image
            {
                Source = PreviewImage.Source,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(12),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        preview.ShowDialog();
    }


    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        foreach (Row row in _view.OfType<Row>().Where(row => row.CanCopy)) row.Chosen = true;
        UpdateButtons();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (Row row in _rows.Where(row => row.Chosen)) row.Chosen = false;
        UpdateButtons();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int selected = _rows.Count(row => row.Chosen);
        ScanButton.IsEnabled = !_busy && Drive.SelectedItem is not null;
        StopButton.IsEnabled = _scan is { IsCancellationRequested: false };
        EraseSelectedButton.IsEnabled = !_busy && _rows.Any(row => row.Chosen && row.CanErase);
        WipeFreeSpaceButton.IsEnabled = !_busy && Drive.SelectedItem is not null;
        StopEraseButton.Visibility = IsErasing ? Visibility.Visible : Visibility.Collapsed;
        StopEraseButton.IsEnabled = _eraseOperation is { IsCancellationRequested: false };
        RestoreButton.IsEnabled = ClearButton.IsEnabled = !_busy && selected != 0;
        SelectVisible.IsEnabled = !_busy && _rows.Any(row => row.CanCopy);
        RecoveryGrid.IsEnabled = !_busy || _scan is not null;
        Quick.IsEnabled = Deep.IsEnabled = Drive.IsEnabled = Category.IsEnabled = WholeDrive.IsEnabled = !_busy;
        ProgressBar.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        SelectionSummary.Text = $"{selected} tệp được chọn · {_rows.Count} kết quả";
    }

    private sealed record Choice(string Label, string ScanCategory, string? PhotoFormat = null)
    {
        public override string ToString() => Label;
    }

    private sealed class Row(RecoverySession.FoundFile file) : IActionRow, INotifyPropertyChanged
    {
        private bool _chosen;
        public RecoverySession.FoundFile File { get; } = file;
        public string Name => File.Name;
        private int _number;
        public int Number
        {
            get => _number;
            set
            {
                if (_number == value) return;
                _number = value;
                PropertyChanged?.Invoke(this, new(nameof(Number)));
            }
        }
        public string Type => File.Type;
        public string Date => File.DateModified;
        public long Size => File.Size;
        public string SizeText => File.FormattedSize;
        public bool CanCopy => File.CanCopy;
        public bool CanErase => File.EraseStamp is not null;
        bool IActionRow.CanChoose => CanCopy;
        public string Availability => CanCopy ? "Có thể sao chép" : "Chỉ thông tin";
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
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
