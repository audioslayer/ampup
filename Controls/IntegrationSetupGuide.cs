using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// The setup guides for integrations: steps on the left, the current one next to them, Back and Next / Finish.
/// Subclasses add their steps in the constructor and then call <see cref="Init"/>. Finish sets
/// <see cref="WasSuccessful"/> and DialogResult so the caller can save and connect.
/// </summary>
public abstract class IntegrationSetupGuide : DialogFrame
{
    public bool WasSuccessful { get; private set; }

    private sealed record Step(string Title, StackPanel Panel, List<DialogField> Fields);

    private readonly List<Step> _steps = new();
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly TextBlock _message = Text("", 12, "TextSecBrush");
    private readonly DialogButton _back;
    private readonly DialogButton _next;
    private readonly string _finishLabel;
    private StepRail _rail = null!;
    private int _current;
    private bool _finishing;

    protected IntegrationSetupGuide(string name, string subtitle, MaterialIconKind icon, Color color, string finishLabel = "Finish")
        : base($"Set up {name}", subtitle, icon, 680, 480, color)
    {
        _finishLabel = finishLabel;
        SetFooterLeft(_message);
        _back = AddButton("Back", () => ShowStep(_current - 1), MaterialIconKind.ArrowLeft);
        _next = AddButton("Next", Accept, MaterialIconKind.ArrowRight, DialogButton.Look.Main);
    }

    /// <summary>With the service's own logo from Assets/integrations.</summary>
    protected IntegrationSetupGuide(string name, string subtitle, string logo, string finishLabel = "Finish")
        : this(name, subtitle, MaterialIconKind.Connection, ThemeManager.Accent, finishLabel)
        => SetIcon(new BitmapImage(new Uri($"pack://application:,,,/AmpUp;component/Assets/integrations/{logo}.png")));

    /// <summary>Call once at the end of the subclass constructor, after all AddStep calls.</summary>
    protected void Init()
    {
        _rail = new StepRail(_steps.Select(s => s.Title).ToList(), _ => !_finishing, ShowStep) { Margin = new Thickness(-8, 2, 14, 0) };
        var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = _page };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        var layout = new DockPanel();
        DockPanel.SetDock(_rail, Dock.Left);
        layout.Children.Add(_rail);
        layout.Children.Add(card);
        SetBody(layout, scroll: false);
        ShowStep(0);
    }

    // ── Building a step ──────────────────────────────────────────────

    /// <summary>A step with a title and what to do; add links, values to copy and fields to it.</summary>
    protected StackPanel AddStep(string title, string body)
    {
        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
        panel.Children.Add(Text(title, 16, "TextPrimaryBrush", semibold: true));
        var text = Text(body, 13, "TextSecBrush");
        text.LineHeight = 20;
        text.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(text);
        _steps.Add(new Step(title, panel, new List<DialogField>()));
        return panel;
    }

    /// <summary>A side remark below the rest of the step.</summary>
    protected static void AddNote(StackPanel step, string text)
    {
        var icon = UiKit.Icon(MaterialIconKind.InformationOutline, 15);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(icon);
        row.Children.Add(Text(text, 12, "TextDimBrush"));
        step.Children.Add(row);
    }

    /// <summary>Opens a web page in the browser.</summary>
    protected static void AddLink(StackPanel step, string text, string url)
        => step.Children.Add(new DialogButton(text, () =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Log($"Setup guide link failed: {ex.Message}"); }
        }, MaterialIconKind.OpenInNew)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 14, 0, 0),
            ToolTip = url,
        });

    /// <summary>A value to paste somewhere else, with a Copy button.</summary>
    protected static void AddCopy(StackPanel step, string label, string value)
    {
        DialogButton copy = null!;
        copy = new DialogButton("Copy", () =>
        {
            try { Clipboard.SetText(value); }
            catch { return; } // another app has the clipboard open
            copy.Label = "Copied";
            copy.Icon = MaterialIconKind.Check;
            var reset = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            reset.Tick += (_, _) =>
            {
                reset.Stop();
                copy.Label = "Copy";
                copy.Icon = MaterialIconKind.ContentCopy;
            };
            reset.Start();
        }, MaterialIconKind.ContentCopy) { Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(copy, Dock.Right);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Text(label, 11, "TextDimBrush"));
        var shown = Text(value, 13, "TextPrimaryBrush");
        shown.FontFamily = new FontFamily("Consolas");
        shown.Margin = new Thickness(0, 2, 0, 0);
        texts.Children.Add(shown);
        var row = new DockPanel();
        row.Children.Add(copy);
        row.Children.Add(texts);
        var box = new Border { Child = row, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 9, 9), Margin = new Thickness(0, 14, 0, 0) };
        box.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        step.Children.Add(box);
    }

    /// <summary>A labelled field in the step that was added last.</summary>
    protected DialogField AddField(StackPanel step, string label, string hint, string text = "", bool password = false)
    {
        var caption = Text(label, 12, "TextSecBrush");
        caption.Margin = new Thickness(2, step.Children.Count > 2 ? 9 : 14, 0, 4);
        step.Children.Add(caption);
        var field = new DialogField(hint, text: text, password: password);
        field.Changed += () =>
        {
            field.Error = false;
            ShowMessage("");
        };
        step.Children.Add(field);
        _steps[^1].Fields.Add(field);
        return field;
    }

    // ── Finishing ────────────────────────────────────────────────────

    /// <summary>
    /// Checks the last step. False (with <see cref="Reject"/>) stays on it, true closes with success.
    /// </summary>
    protected virtual Task<bool> TryFinishAsync() => Task.FromResult(true);

    /// <summary>Mark a field as wrong and say why.</summary>
    protected bool Reject(DialogField field, string why)
    {
        field.Error = true;
        field.FocusAll();
        ShowMessage(why, "DangerRedBrush");
        return false;
    }

    protected void ShowMessage(string text, string brush = "TextSecBrush")
    {
        _message.Text = text;
        _message.SetResourceReference(TextBlock.ForegroundProperty, brush);
    }

    protected override async void Accept()
    {
        if (_finishing) return;
        if (_current < _steps.Count - 1)
        {
            ShowStep(_current + 1);
            return;
        }
        _finishing = true;
        _back.IsEnabled = _next.IsEnabled = _page.IsEnabled = false;
        bool ok = false;
        try { ok = await TryFinishAsync(); }
        catch (Exception ex)
        {
            Logger.Log($"Setup guide failed: {ex.Message}");
            ShowMessage("Something went wrong. Please try again.", "DangerRedBrush");
        }
        if (IsClosed) return; // closed while it was connecting
        _finishing = false;
        _back.IsEnabled = _next.IsEnabled = _page.IsEnabled = true;
        if (!ok)
        {
            _steps[_current].Fields.Find(f => f.Error)?.FocusAll(); // disabled fields can't take the keyboard
            return;
        }
        WasSuccessful = true;
        CloseWith(true);
    }

    private void ShowStep(int step)
    {
        if (_finishing) return;
        _current = step;
        ShowMessage("");
        _page.Content = new ScrollViewer { Content = Detach(_steps[step].Panel), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _rail.Show(step);
        bool last = step == _steps.Count - 1;
        _back.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _next.Label = last ? _finishLabel : "Next";
        _next.Icon = last ? MaterialIconKind.Check : MaterialIconKind.ArrowRight;
        // Straight to the first field that still needs something
        var fields = _steps[step].Fields;
        if ((fields.Find(f => f.Value.Length == 0) ?? fields.FirstOrDefault()) is { } field)
            Dispatcher.BeginInvoke(field.FocusAll, DispatcherPriority.Input);
        else Focus();
    }

    private static StackPanel Detach(StackPanel panel)
    {
        if (panel.Parent is ScrollViewer old) old.Content = null;
        return panel;
    }
}
