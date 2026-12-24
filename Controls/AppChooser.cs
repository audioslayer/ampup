using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Searchable list of apps under an element. Any process name can be typed in too.
/// </summary>
public static class AppChooser
{
    public sealed record Choice(string ProcessName, string Title, string? Description, ImageSource? Icon);

    public static void Show(FrameworkElement anchor, IReadOnlyList<Choice> choices, Action<string> onPick,
        string placeholder = "Search apps or type a process name…", string? emptyText = null)
    {
        Window? flyout = null;
        bool closed = false;
        var keys = new FlyoutKeys();
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var searchBorder = FlyoutKit.SearchBox(placeholder, out var search);
        var frame = FlyoutKit.Frame(FlyoutKit.SearchLayout(searchBorder, scroll));

        void Close()
        {
            if (closed) return;
            closed = true;
            flyout?.Close();
        }

        void Pick(string name)
        {
            Close();
            name = name.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (name.Length > 0) onPick(name.ToLowerInvariant());
        }

        void AddRow(MaterialIconKind kind, ImageSource? icon, string title, string? description, string value)
        {
            var row = FlyoutKit.Row(GridPicker.BuildTile(kind, null, icon, ThemeManager.Accent, 32), title, description ?? "", false, () => Pick(value));
            list.Children.Add(row);
            keys.Add(row, () => Pick(value));
        }

        void AddNote(string text)
        {
            var note = UiKit.MutedText(text, 11.5);
            note.Margin = new Thickness(6, 2, 6, 8);
            note.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(note);
        }

        void Rebuild()
        {
            list.Children.Clear();
            keys.Clear();
            string typed = search.Text.Trim();
            var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = choices.Where(c => words.All(w => $"{c.Title} {c.ProcessName} {c.Description}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count > 0)
            {
                list.Children.Add(FlyoutKit.Section("Apps", first: true));
                foreach (var c in matches) AddRow(MaterialIconKind.Application, c.Icon, c.Title, c.Description, c.ProcessName);
            }
            else if (typed.Length == 0) AddNote(emptyText ?? "No apps are playing audio right now.");

            if (!choices.Any(c => c.ProcessName.Equals(typed, StringComparison.OrdinalIgnoreCase)))
            {
                list.Children.Add(FlyoutKit.Section("By name", first: list.Children.Count == 0));
                if (typed.Length > 0) AddRow(MaterialIconKind.FormTextbox, null, $"Use “{typed}”", "Match any process whose name contains this text", typed);
                else AddNote("Type a process name (e.g. spotify, game.exe) to add an app that isn't running.");
            }
            if (keys.Count > 0 && typed.Length > 0) keys.Set(0);
        }

        search.TextChanged += (_, _) =>
        {
            Rebuild();
            scroll.ScrollToTop();
        };

        const double width = 360;
        var spot = FlyoutKit.Place(anchor, width, wanted: 440, min: 220, flipBelow: 360);
        frame.Width = width;
        frame.Height = spot.Height;
        flyout = FlyoutKit.CreateWindow(frame, spot.Left, spot.Top);
        flyout.Closing += (_, _) => closed = true; // closing takes the focus away, which asks to close again
        flyout.Deactivated += (_, _) => Close();
        flyout.PreviewKeyDown += (_, e) => keys.Handle(e, search, Close);

        Rebuild();
        flyout.Show();
        flyout.Activate();
        search.Focus();
        Keyboard.Focus(search);
        FlyoutKit.AnimateIn(frame, spot.Up);
    }
}
