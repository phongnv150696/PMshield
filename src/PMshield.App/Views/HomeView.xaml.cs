using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PMshield.App.Services;

namespace PMshield.App.Views;

public partial class HomeView : UserControl
{
    private static readonly Brush TextDark = new SolidColorBrush(Color.FromRgb(0x14, 0x25, 0x2C));
    private static readonly Brush TextGray = new SolidColorBrush(Color.FromRgb(0x52, 0x66, 0x6E));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x0F, 0x76, 0x6E));
    private static readonly Brush Track = new SolidColorBrush(Color.FromRgb(0xE3, 0xEC, 0xE9));

    public HomeView()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Đang đọc thông tin máy…";
        try
        {
            var info = await Task.Run(ComputerInfo.Read);

            CpuValue.Text = string.IsNullOrWhiteSpace(info.Cpu) ? "Không rõ" : info.Cpu;
            CpuSub.Text = info.LogicalCores + " bộ xử lý logic";

            MemoryValue.Text = FormatBytes(info.TotalMemory);
            MemorySub.Text = "Còn trống " + FormatBytes(info.FreeMemory);

            OsValue.Text = info.OsName;
            OsSub.Text = info.OsDetails;

            BuildDrives(info.Drives);
            StatusText.Text = "";
        }
        catch
        {
            StatusText.Text = "Không đọc được thông tin máy. Hãy thử bấm Cập nhật.";
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private void BuildDrives(IReadOnlyList<DriveSnapshot> drives)
    {
        DrivesPanel.Children.Clear();
        if (drives.Count == 0)
        {
            DrivesPanel.Children.Add(new TextBlock
            {
                Text = "Không đọc được dung lượng ổ đĩa.",
                Foreground = TextGray,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        for (int i = 0; i < drives.Count; i++)
        {
            var drive = drives[i];
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, i < drives.Count - 1 ? 8 : 0) };

            block.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(drive.Label) ? "Ổ " + drive.Letter : drive.Letter + " — " + drive.Label,
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                Foreground = TextDark,
                TextWrapping = TextWrapping.Wrap
            });

            if (drive.Total > 0)
            {
                block.Children.Add(new TextBlock
                {
                    Text = "Trống " + FormatBytes(drive.Free) + " / " + FormatBytes(drive.Total),
                    FontSize = 12.5,
                    Foreground = TextGray,
                    Margin = new Thickness(0, 2, 0, 4)
                });
                block.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = drive.Total,
                    Value = Math.Max(0, drive.Total - drive.Free),
                    Height = 9,
                    Foreground = Accent,
                    Background = Track,
                    BorderThickness = new Thickness(0),
                    IsHitTestVisible = false
                });
            }

            DrivesPanel.Children.Add(block);
        }
    }

    private static string FormatBytes(double bytes)
    {
        const double KB = 1024;
        const double MB = KB * 1024;
        const double GB = MB * 1024;
        if (bytes >= GB) return (bytes / GB).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= MB) return (bytes / MB).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= KB) return (bytes / KB).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return Math.Max(0, bytes).ToString("0", CultureInfo.InvariantCulture) + " B";
    }
}
