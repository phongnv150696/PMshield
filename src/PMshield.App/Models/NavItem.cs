using System.ComponentModel;
using System.Windows.Media;

namespace PMshield.App.Models;

public sealed class NavItem : INotifyPropertyChanged
{
    private bool _isEnabled = true;

    public string Key { get; }
    public string Title { get; }
    public Geometry Icon { get; }

    public NavItem(string key, string title, string iconData)
    {
        Key = key;
        Title = title;
        Icon = Geometry.Parse(iconData);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnabled)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Trình đọc màn hình sẽ đọc tên mục thay vì tên lớp.
    public override string ToString() => Title;
}

/// <summary>Biểu tượng dạng nét vẽ 24×24, giữ đồng bộ với bản Electron.</summary>
public static class Icons
{
    public const string Home = "M 3,11 L 12,3 L 21,11 M 5,10 L 5,21 L 10,21 L 10,15 L 14,15 L 14,21 L 19,21 L 19,10";
    public const string Wifi = "M 2,8.5 A 15,15 0 0 1 22,8.5 M 5,12 A 10.5,10.5 0 0 1 19,12 M 8.5,15.5 A 5.5,5.5 0 0 1 15.5,15.5 M 12,19.5 L 12.01,19.5";
    public const string Usb = "M 8,8 L 8,2 L 16,2 L 16,8 M 6,8 L 18,8 L 18,22 L 6,22 Z M 10.5,4.5 L 10.5,5.5 M 13.5,4.5 L 13.5,5.5";
    public const string Safety = "M 12,3 L 20,6 L 20,12 C 20,16.7 16.7,20.2 12,22 C 7.3,20.2 4,16.7 4,12 L 4,6 Z M 8.5,12 L 11,14.5 L 16,9.5";
    public const string Activity = "M 4,4 L 17,4 L 17,9 M 4,4 L 4,20 L 11,20 M 8,9 L 13,9 M 8,13 L 11,13 M 17,7 A 5,5 0 1 0 17,17 A 5,5 0 1 0 17,7 M 17,14.5 L 17,17 L 19,18";
    public const string Schedule = "M4,5 H20 V21 H4 Z M8,3 V7 M16,3 V7 M4,10 H20 M8,15 H12 M8,18 H15";
    public const string Cleaner = "M 19,3 L 12,11 M 9,10 L 15,15 L 12,21 C 8,21 5,19 3,16 C 6,16 8,14 9,10 Z M 7,17 L 9,15 M 10,19 L 11,17";
    public const string Recovery = "M 6,3 L 14,3 L 19,8 L 19,21 L 6,21 Z M 14,3 L 14,8 L 19,8 M 15,16 A 3.5,3.5 0 0 0 9,14 M 9,11 L 9,14 L 12,14";
    public const string About = "M 12,3 A 9,9 0 1 0 12,21 A 9,9 0 1 0 12,3 M 12,11 L 12,16 M 12,8 L 12.01,8";
}
