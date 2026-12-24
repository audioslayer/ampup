using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Declarative item record for <see cref="GlassContextMenuHost.Show"/>.
/// One row, a separator, or a row that opens another menu.
/// </summary>
public sealed record GlassMenuItem(
    string Label,
    MaterialIconKind? Icon,
    Action? OnClick,
    IReadOnlyList<GlassMenuItem>? Submenu = null,
    bool IsSeparator = false,
    bool IsEnabled = true,
    bool IsDanger = false,
    bool IsChecked = false)
{
    public static readonly GlassMenuItem Sep = new("", null, null, IsSeparator: true);
}

/// <summary>
/// Shows <see cref="GlassMenuItem"/> lists as a menu at the mouse, in the same frame and rows as the
/// other pop-up lists (<see cref="FlyoutKit"/>).
/// </summary>
public static class GlassContextMenuHost
{
    public static void Show(FrameworkElement anchor, IReadOnlyList<GlassMenuItem> items)
    {
        var popup = new Popup { Placement = PlacementMode.MousePoint };
        Open(popup, items, () => popup.IsOpen = false);
    }

    /// <param name="closeAll">Closes the first menu, and with it every menu opened from it.</param>
    private static void Open(Popup popup, IReadOnlyList<GlassMenuItem> items, Action closeAll)
    {
        popup.StaysOpen = false;
        popup.AllowsTransparency = true;
        popup.PopupAnimation = PopupAnimation.Fade;

        Popup? sub = null;
        popup.Child = BuildMenu(items, closeAll, (row, more) =>
        {
            if (sub != null) sub.IsOpen = false;
            sub = new Popup { Placement = PlacementMode.Right, PlacementTarget = row, HorizontalOffset = -4, VerticalOffset = -16 };
            Open(sub, more, closeAll);
        });
        popup.Closed += (_, _) => { if (sub != null) sub.IsOpen = false; };
        popup.IsOpen = true;
    }

    /// <summary>The menu itself, without the popup around it.</summary>
    internal static Border BuildMenu(IReadOnlyList<GlassMenuItem> items, Action close, Action<FrameworkElement, IReadOnlyList<GlassMenuItem>> openSubmenu)
    {
        var stack = new StackPanel();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                stack.Children.Add(FlyoutKit.Separator());
                continue;
            }
            bool hasMore = item.Submenu is { Count: > 0 };
            Border row = null!;
            Action? pick = hasMore ? () => openSubmenu(row, item.Submenu!)
                : item.OnClick is { } act ? () => { close(); act(); } : null;
            row = FlyoutKit.MenuRow(item.Icon, item.Label, pick, item.IsDanger, item.IsChecked, item.IsEnabled, hasMore ? MaterialIconKind.ChevronRight : null);
            stack.Children.Add(row);
        }
        var frame = FlyoutKit.MenuFrame(stack);
        frame.MinWidth = 210;
        return frame;
    }
}
