using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PMshield.App.Views;

public enum NoticeKind
{
    Success,
    Info,
    Warning,
    Error,
}

/// <summary>Thanh thông báo nội tuyến dùng chung cho các trang.</summary>
public static class NoticeUi
{
    private static readonly Brush SuccessBg = Freeze(0xE8, 0xF5, 0xEF);
    private static readonly Brush SuccessBorder = Freeze(0xB8, 0xDF, 0xCC);
    private static readonly Brush SuccessText = Freeze(0x14, 0x5C, 0x3A);

    private static readonly Brush InfoBg = Freeze(0xEA, 0xF4, 0xF8);
    private static readonly Brush InfoBorder = Freeze(0xBF, 0xDC, 0xE8);
    private static readonly Brush InfoText = Freeze(0x14, 0x50, 0x6B);

    private static readonly Brush WarningBg = Freeze(0xFF, 0xF6, 0xE5);
    private static readonly Brush WarningBorder = Freeze(0xF2, 0xD4, 0x9B);
    private static readonly Brush WarningText = Freeze(0x7A, 0x4A, 0x08);

    private static readonly Brush ErrorBg = Freeze(0xFD, 0xEC, 0xEA);
    private static readonly Brush ErrorBorder = Freeze(0xF2, 0xC4, 0xBF);
    private static readonly Brush ErrorText = Freeze(0x8F, 0x23, 0x1B);

    public static void Show(Border box, TextBlock text, NoticeKind kind, string message)
    {
        (Brush bg, Brush border, Brush fg) = kind switch
        {
            NoticeKind.Success => (SuccessBg, SuccessBorder, SuccessText),
            NoticeKind.Info => (InfoBg, InfoBorder, InfoText),
            NoticeKind.Warning => (WarningBg, WarningBorder, WarningText),
            _ => (ErrorBg, ErrorBorder, ErrorText),
        };

        box.Background = bg;
        box.BorderBrush = border;
        text.Foreground = fg;
        text.Text = message;
        box.Visibility = Visibility.Visible;
    }

    public static void Hide(Border box) => box.Visibility = Visibility.Collapsed;

    private static Brush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
