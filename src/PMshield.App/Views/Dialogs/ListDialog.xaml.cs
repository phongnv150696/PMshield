using System.Windows;

namespace PMshield.App.Views.Dialogs;

public partial class ListDialog : Window
{
    public ListDialog(
        Window? owner,
        string title,
        string heading,
        IReadOnlyList<string> items,
        string? note,
        string confirmLabel,
        string? cancelLabel = "Hủy",
        bool danger = false)
    {
        InitializeComponent();

        if (owner is not null)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        Title = title;
        HeadingText.Text = heading;
        ItemsList.ItemsSource = items;
        ConfirmButton.Content = confirmLabel;
        ConfirmButton.Style = (Style)FindResource(danger ? "DangerButton" : "SecondaryButton");

        bool hasNote = !string.IsNullOrWhiteSpace(note);
        if (hasNote) NoteText.Text = note;
        else NoteText.Visibility = Visibility.Collapsed;

        bool hasCancel = cancelLabel is not null;
        if (hasCancel)
        {
            CancelButton.Content = cancelLabel;
        }
        else
        {
            CancelButton.Visibility = Visibility.Collapsed;
            ConfirmButton.IsDefault = true;
        }

        // Chiều cao vừa đủ cho tối đa 10 dòng, danh sách dài hơn sẽ cuộn.
        int visibleRows = Math.Clamp(items.Count, 1, 10);
        Height = Math.Min(600, 246 + visibleRows * 31 + (hasNote ? 30 : 0));

        Loaded += (_, _) =>
        {
            // Với thao tác nguy hiểm, mặc định đặt tiêu điểm vào Hủy để tránh xóa nhầm.
            if (hasCancel) CancelButton.Focus();
            else ConfirmButton.Focus();
        };
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
