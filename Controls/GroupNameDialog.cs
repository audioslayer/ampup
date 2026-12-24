using System.Windows;
using System.Windows.Controls;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Asks for the name of a group (new, or rename): a blank or taken name says so and can't be confirmed.
/// Optional suggestions fill the field.
/// </summary>
public sealed class GroupNameDialog : DialogFrame
{
    public static readonly string[] AppGroupSuggestions = { "Games", "Browsers", "Music", "Chat", "Streaming" };

    private readonly TextBlock _hint = Text("", 12, "DangerRedBrush");
    private readonly DialogField _name;
    private readonly DialogButton _confirm;
    private readonly List<string> _existing;
    private readonly string _initial;
    private bool _valid;
    private string? _result;

    /// <summary>
    /// Show the dialog. Returns the trimmed name on confirm, or null when cancelled.
    /// <paramref name="existingNames"/> are names already taken (case-insensitive); the initial name is always allowed.
    /// <paramref name="suggestions"/> (optional) are shown as chips that fill the field.
    /// </summary>
    public static string? Prompt(Window? owner, string title, string subtitle, string initial,
        IEnumerable<string> existingNames, string primaryText = "Save",
        IEnumerable<string>? suggestions = null, MaterialIconKind icon = MaterialIconKind.PencilOutline,
        int maxLength = 40)
    {
        var dlg = new GroupNameDialog(title, subtitle, initial, existingNames, primaryText, suggestions, icon, maxLength);
        dlg.SetOwner(owner);
        dlg.ShowDialog();
        return dlg._result;
    }

    private GroupNameDialog(string title, string subtitle, string initial, IEnumerable<string> existingNames,
        string primaryText, IEnumerable<string>? suggestions, MaterialIconKind icon, int maxLength) : base(title, subtitle, icon, 440)
    {
        _existing = existingNames.ToList();
        _initial = initial ?? "";

        var count = Text("", 11, "TextDimBrush");
        count.Margin = new Thickness(8, 0, 6, 0);
        count.VerticalAlignment = VerticalAlignment.Center;
        _name = FirstField = new DialogField("Group name", MaterialIconKind.TagOutline, _initial, maxLength, end: count);
        _hint.Margin = new Thickness(2, 6, 0, 0);
        var body = new StackPanel();
        body.Children.Add(_name);
        body.Children.Add(_hint);
        if (suggestions?.ToList() is { Count: > 0 } names)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (string name in names)
                chips.Children.Add(TargetGallery.BuildChip(name, false, () =>
                {
                    _name.Value = name;
                    _name.Box.Focus();
                    _name.Box.CaretIndex = name.Length;
                }, $"Name it {name}"));
            body.Children.Add(chips);
        }
        SetBody(body);

        AddButton("Cancel", Cancel);
        _confirm = AddButton(primaryText, Accept, MaterialIconKind.Check, DialogButton.Look.Main);
        void Refresh()
        {
            count.Text = $"{_name.Value.Length} / {maxLength}";
            Validate();
        }
        _name.Changed += Refresh;
        Refresh();
    }

    private void Validate()
    {
        string name = _name.Value.Trim(), problem = "";
        if (name.Length == 0)
            problem = _name.Value.Length > 0 ? "Name can't be blank." : "";
        else if (!name.Equals(_initial.Trim(), StringComparison.OrdinalIgnoreCase)
                 && _existing.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
            problem = $"A group named \u201C{name}\u201D already exists.";
        _valid = name.Length > 0 && problem.Length == 0;
        _hint.Text = problem;
        _hint.Visibility = problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _name.Error = problem.Length > 0;
        _confirm.IsEnabled = _valid;
    }

    protected override void Accept()
    {
        if (!_valid) return;
        _result = _name.Value.Trim();
        Close();
    }
}
