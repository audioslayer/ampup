using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp;

/// <summary>Short messages, yes / no questions and one-line prompts.</summary>
public sealed class GlassDialog : DialogFrame
{
    // A question whose title starts with one of these gets the title on its button, instead of "Yes"
    private static readonly Dictionary<string, MaterialIconKind> Verbs = new()
    {
        ["Delete"] = MaterialIconKind.TrashCanOutline,
        ["Remove"] = MaterialIconKind.TrashCanOutline,
        ["Clear"] = MaterialIconKind.Eraser,
        ["Restore"] = MaterialIconKind.BackupRestore,
        ["Update"] = MaterialIconKind.Download,
    };

    private bool _accepted;

    private GlassDialog(string title, string? subtitle, MaterialIconKind icon, Color color, Window? owner)
        : base(SentenceCase(title), subtitle, icon, 440, color: color) => SetOwner(owner);

    /// <summary>A message with one OK button.</summary>
    public static void ShowInfo(string message, string title = "Amp Up", Window? owner = null)
        => Info(title, Message(message), owner).ShowDialog();

    public static void ShowInfo(string title, UIElement content, Window? owner = null)
        => Info(title, content, owner).ShowDialog();

    /// <summary>A warning with one OK button.</summary>
    public static void ShowWarning(string message, string title = "Amp Up", Window? owner = null)
        => Warning(title, message, owner).ShowDialog();

    /// <summary>A yes / no question. <paramref name="dangerYes"/> makes yes red, for what can't be undone.</summary>
    public static bool Confirm(string message, string title = "Amp Up", bool dangerYes = false, Window? owner = null)
    {
        var dlg = Question(title, message, dangerYes, owner);
        dlg.ShowDialog();
        return dlg._accepted;
    }

    /// <summary>Ask for a line of text. Returns null if cancelled.</summary>
    public static string? Prompt(string message, string title = "Amp Up", Window? owner = null, string initialText = "")
    {
        var dlg = Input(title, message, initialText, owner);
        dlg.ShowDialog();
        return dlg._accepted ? dlg.FirstField!.Value : null;
    }

    // ── Kinds ─────────────────────────────────────────────────────

    private static GlassDialog Info(string title, UIElement content, Window? owner)
    {
        var dlg = new GlassDialog(title, null, MaterialIconKind.InformationOutline, ThemeManager.Accent, owner);
        dlg.SetBody(new Border { Child = content });
        dlg.AddOk();
        return dlg;
    }

    private static GlassDialog Warning(string title, string message, Window? owner)
    {
        var dlg = new GlassDialog(title, null, MaterialIconKind.AlertOutline, ThemeColor("WarnYellowBrush"), owner);
        dlg.SetBody(Message(message));
        dlg.AddOk();
        return dlg;
    }

    private static GlassDialog Question(string title, string message, bool danger, Window? owner)
    {
        var dlg = new GlassDialog(title, null, danger ? MaterialIconKind.AlertOutline : MaterialIconKind.HelpCircleOutline,
            danger ? ThemeColor("DangerRedBrush") : ThemeManager.Accent, owner);
        dlg.SetBody(Message(message));
        bool verb = Verbs.TryGetValue(dlg.Title.Split(' ')[0], out var icon);
        dlg.AddButton(verb ? "Cancel" : "No", dlg.Cancel);
        dlg.AddButton(verb ? dlg.Title : "Yes", dlg.Accept, verb ? icon : MaterialIconKind.Check, danger ? DialogButton.Look.Danger : DialogButton.Look.Main);
        return dlg;
    }

    private static GlassDialog Input(string title, string message, string initial, Window? owner)
    {
        var dlg = new GlassDialog(title, message.TrimEnd(':'), MaterialIconKind.PencilOutline, ThemeManager.Accent, owner);
        dlg.FirstField = new DialogField("Type here", text: initial);
        dlg.SetBody(dlg.FirstField);
        dlg.AddButton("Cancel", dlg.Cancel);
        dlg.AddOk();
        return dlg;
    }

    private void AddOk() => AddButton("OK", Accept, MaterialIconKind.Check, DialogButton.Look.Main);

    protected override void Accept()
    {
        _accepted = true;
        Close();
    }

    // ── Helpers ───────────────────────────────────────────────────

    private static Border Message(string text)
    {
        var block = Text(text, 13, "TextSecBrush");
        block.LineHeight = 19;
        // Lined up with the title
        return new Border { Child = block, Padding = new Thickness(IconSize + 12, 0, 0, 0) };
    }

    private static Color ThemeColor(string brush) => ((SolidColorBrush)Application.Current.FindResource(brush)).Color;

    /// <summary>"DELETE PROFILE" reads as "Delete profile"; other titles stay as they are.</summary>
    private static string SentenceCase(string title)
        => title.Length > 1 && title == title.ToUpperInvariant() ? title[0] + title[1..].ToLowerInvariant() : title;
}
