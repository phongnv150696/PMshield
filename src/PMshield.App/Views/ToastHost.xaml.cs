using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace PMshield.App.Views;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Thông báo nổi ở góc dưới bên phải, tương ứng #toast-container của bản Electron.</summary>
public partial class ToastHost : UserControl
{
    private static readonly Brush ToastBackground = Freeze(0x39, 0x19, 0x26);
    private static readonly Brush IconDefault = Freeze(0xFF, 0xB7, 0xCA);
    private static readonly Brush IconSuccess = Freeze(0xA6, 0xDF, 0xBB);
    private static readonly Brush IconError = Freeze(0xFF, 0x9A, 0x91);
    private static readonly Brush IconWarning = Freeze(0xF5, 0xC5, 0x63);

    public ToastHost()
    {
        InitializeComponent();
    }

    public void Show(string message, ToastKind kind = ToastKind.Info, int durationMs = 4200)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => Show(message, kind, durationMs));
            return;
        }

        (string icon, Brush iconBrush) = kind switch
        {
            ToastKind.Success => ("✓", IconSuccess),
            ToastKind.Warning => ("!", IconWarning),
            ToastKind.Error => ("✕", IconError),
            _ => ("i", IconDefault),
        };

        var iconText = new TextBlock
        {
            Text = icon,
            FontSize = 13,
            FontWeight = FontWeights.ExtraBold,
            Foreground = iconBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        var messageText = new TextBlock
        {
            Text = message,
            FontSize = 13,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(iconText);
        layout.Children.Add(messageText);
        Grid.SetColumn(messageText, 1);

        var toast = new Border
        {
            Background = ToastBackground,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 8, 0, 0),
            MaxWidth = 360,
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = Cursors.Hand,
            Child = layout,
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.25, Color = Colors.Black },
        };
        toast.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
        toast.BorderThickness = new Thickness(1);
        AutomationProperties.SetName(toast, message);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(500, durationMs)) };
        bool removed = false;

        void Remove(bool animate)
        {
            if (removed) return;
            removed = true;
            timer.Stop();
            if (!animate)
            {
                ToastPanel.Children.Remove(toast);
                return;
            }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
            fade.Completed += (_, _) => ToastPanel.Children.Remove(toast);
            toast.BeginAnimation(OpacityProperty, fade);
        }

        timer.Tick += (_, _) => Remove(animate: true);
        toast.MouseLeftButtonUp += (_, _) => Remove(animate: false);
        ToastPanel.Children.Add(toast);
        timer.Start();
    }

    private static Brush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
