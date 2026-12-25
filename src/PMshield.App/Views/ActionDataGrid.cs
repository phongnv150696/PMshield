using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PMshield.App.Views;

internal interface IActionRow
{
    bool Chosen { get; set; }
    bool CanChoose { get; }
}

// A focused row can show details even if its item is ineligible for the action.
public sealed class ActionDataGrid : DataGrid
{
    private IActionRow? _anchor;
    internal event Action? ActionSelectionChanged;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        SelectFrom(e.OriginalSource);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space && SelectFrom(e.OriginalSource, e.IsRepeat))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private bool SelectFrom(object source, bool repeat = false)
    {
        if (source is not DependencyObject element ||
            ContainerFromElement(this, element) is not DataGridRow { Item: IActionRow item })
            return false;

        if (!repeat && item.CanChoose) SelectRow(item);
        return true;
    }

    private void SelectRow(IActionRow item)
    {
        ModifierKeys modifiers = Keyboard.Modifiers;
        bool extend = modifiers.HasFlag(ModifierKeys.Shift);
        bool keep = modifiers.HasFlag(ModifierKeys.Control);
        int anchor = extend && _anchor is not null ? Items.IndexOf(_anchor) : -1;
        var target = new HashSet<IActionRow> { item };

        if (anchor >= 0)
        {
            int index = Items.IndexOf(item);
            for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++)
            {
                if (Items[i] is IActionRow { CanChoose: true } row) target.Add(row);
            }
        }
        else
        {
            _anchor = item;
        }

        if (keep && !extend)
        {
            item.Chosen = !item.Chosen;
            ActionSelectionChanged?.Invoke();
            return;
        }

        var rows = keep ? target : (ItemsSource is ICollectionView view ? view.SourceCollection : Items).OfType<IActionRow>();
        bool changed = false;
        foreach (IActionRow row in rows)
        {
            bool chosen = target.Contains(row);
            if (row.Chosen == chosen) continue;
            row.Chosen = chosen;
            changed = true;
        }
        if (changed) ActionSelectionChanged?.Invoke();
    }
}