using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Material.Icons;
using Material.Icons.WPF;
using AmpUp.Services;

namespace AmpUp.Controls;

/// <summary>
/// Macro recorder modal: a glowing stage that
/// shows the sequence as a step timeline (<see cref="MacroSequenceBuilder"/>: hover between steps to
/// insert keys or pauses), Record (appends a step, inserts at the chosen slot, or replaces the selected
/// one), Cancel / Save. The result uses the sequence format
/// <see cref="KeyboardInjector.ParseSequence"/> reads (e.g. "ctrl+1 wait:500 2"; one combo = "ctrl+shift+f13").
/// While recording, Esc stops recording; otherwise Esc cancels and Enter saves.
/// </summary>
public sealed class KeyCaptureDialog : DialogFrame
{
    private readonly Border _stage;
    private readonly Border _glow;
    private readonly DropShadowEffect _glowFx;
    private readonly ContentControl _capsHost;
    private readonly TextBlock _status;
    private readonly System.Windows.Shapes.Ellipse _statusDot;
    private readonly DialogButton _record;
    private readonly MacroSequenceBuilder _builder;
    private readonly TextBlock _rawText;

    private bool _recording;
    private bool _pulsing;
    private List<string> _peakMods = new();
    private readonly List<string> _chordKeys = new();   // non-modifier keys pressed this recording, in press order
    private readonly HashSet<string> _heldKeyNames = new(); // non-modifier keys currently down
    private readonly HashSet<string> _heldModNames = new(); // modifiers currently down (hook path)
    private string? _result;

    // While recording, a low-level keyboard hook sees (and swallows) every key — including
    // Windows shortcuts like Win+Ctrl+V / Win+V that the OS would otherwise act on before
    // this window ever got a KeyDown, and the bare Win press that opens Start.
    private IntPtr _hook = IntPtr.Zero;
    private LowLevelKeyboardProc? _hookProc; // keep the delegate alive while hooked

    /// <summary>
    /// Show the recorder. Returns the sequence on Save ("" when the user cleared it), or null when cancelled.
    /// <paramref name="selected"/> pre-selects a step so Record replaces it; <paramref name="insertAt"/>
    /// (slot index) starts recording right away and inserts the combo there.
    /// </summary>
    public static string? Capture(DependencyObject anchor, string current, int selected = -1, int insertAt = -1)
    {
        var dlg = new KeyCaptureDialog(current, selected, insertAt);
        dlg.SetOwner(Window.GetWindow(anchor));
        dlg.ShowDialog();
        return dlg._result;
    }

    private KeyCaptureDialog(string current, int selected, int insertAt)
        : base("Record macro", "Record keys, then hover between steps to add more", MaterialIconKind.KeyboardOutline, 540)
    {
        _builder = new MacroSequenceBuilder(30);
        _builder.Load(current);

        var help = UiKit.HelpTip(
            "Each Record adds one step: hold Ctrl / Shift / Alt / Win, then press the key. Hold several keys together (like T + Y) for a chord. A modifier on its own works too.\n" +
            "Hover between two steps (or at either end) and click + to record keys or drop in a pause (10–60000 ms) right there, so you can build WoW-style macros like Ctrl+1, wait 500ms, 2.\n" +
            "Click a pause to type its length, or use the mouse wheel (Shift = fine, Ctrl = coarse). Drag steps to reorder; the × removes one.\n" +
            "Click a key step to select it: Record replaces it, Del removes it.\nEsc stops recording, Enter saves.",
            "Building a macro");
        AddHeaderItem(help);
        var stack = new StackPanel();

        // Stage: glow layer behind (keeps the keycap text crisp) + keycaps + status line
        var a = ThemeManager.Accent;
        _glowFx = new DropShadowEffect { Color = a, BlurRadius = 26, ShadowDepth = 0, Opacity = 0 };
        _glow = new Border { CornerRadius = new CornerRadius(14), Effect = _glowFx };
        _glow.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        _stage = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1.5),
            MinHeight = 150,
            Padding = new Thickness(16, 18, 16, 14),
            Cursor = Cursors.Hand,
            ToolTip = "Click to record",
        };
        _stage.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        _stage.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_recording) StartRecording(); };
        var stageBody = new Grid();
        stageBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        stageBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _capsHost = new ContentControl { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        stageBody.Children.Add(_capsHost);
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        _statusDot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        statusRow.Children.Add(_statusDot);
        statusRow.Children.Add(_status);
        Grid.SetRow(statusRow, 1);
        stageBody.Children.Add(statusRow);
        _stage.Child = stageBody;
        var stageGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        stageGrid.Children.Add(_glow);
        stageGrid.Children.Add(_stage);
        stack.Children.Add(stageGrid);

        // Raw sequence string (what "Edit as text" shows)
        _rawText = new TextBlock
        {
            FontSize = 10.5,
            FontFamily = new FontFamily("Consolas"),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        _rawText.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        stack.Children.Add(_rawText);

        SetBody(stack);

        _record = new DialogButton("Record", ToggleRecording, MaterialIconKind.RecordCircleOutline) { HorizontalAlignment = HorizontalAlignment.Left };
        SetFooterLeft(_record);
        AddButton("Cancel", Cancel);
        AddButton("Save", Accept, MaterialIconKind.Check, DialogButton.Look.Main);

        Focusable = true;
        PreviewKeyUp += OnKeyUp;
        Closed += (_, _) => { StopPulse(); RemoveHook(); };
        Deactivated += (_, _) => { if (_recording) StopRecording(); }; // never keep swallowing keys in the background
        _builder.Changed += () => Render();
        _builder.SelectionChanged += () => Render();
        _builder.RecordRequested += _ => StartRecording();
        _builder.Select(selected);
        _builder.BeginInsert(insertAt);
        Loaded += (_, _) =>
        {
            Focus();
            // Nothing set yet or inserting at a slot: start listening right away. Otherwise show the sequence first.
            if (_builder.Count == 0 || _builder.PendingInsert >= 0) StartRecording();
            else Render();
        };
    }

    // ── States ─────────────────────────────────────────────────────

    private void StartRecording()
    {
        _peakMods = new List<string>();
        _chordKeys.Clear();
        _heldKeyNames.Clear();
        _heldModNames.Clear();
        _recording = true;
        InstallHook();
        Focus();
        Render();
    }

    private void StopRecording()
    {
        _recording = false;
        RemoveHookDeferred();
        _builder.CancelInsert();
        Render();
    }

    /// <summary>Recording finished: append the combo as a step (or replace the selected step).</summary>
    private void CommitCombo(string combo)
    {
        _recording = false;
        RemoveHookDeferred();
        _builder.PutCombo(combo);
        Render();
    }

    // ── Low-level keyboard hook (recording only) ──────────────────

    private void InstallHook()
    {
        if (_hook != IntPtr.Zero) return;
        _hookProc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            Logger.Log($"Macro recorder: keyboard hook unavailable (err {Marshal.GetLastWin32Error()}), using window key events");
    }

    private void RemoveHook()
    {
        var h = _hook;
        _hook = IntPtr.Zero;
        if (h != IntPtr.Zero) UnhookWindowsHookEx(h);
    }

    // Recording usually ends inside the hook callback; unhook after it returns.
    private void RemoveHookDeferred() => Dispatcher.BeginInvoke(new Action(() => { if (!_recording) RemoveHook(); }));

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _recording && IsActive)
        {
            var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((kb.flags & LLKHF_INJECTED) == 0) // let AmpUp's own SendInput (and other injectors) through
            {
                int msg = wParam.ToInt32();
                try
                {
                    if (msg is WM_KEYDOWN or WM_SYSKEYDOWN) RecordDown((int)kb.vkCode);
                    else if (msg is WM_KEYUP or WM_SYSKEYUP) RecordUp((int)kb.vkCode);
                }
                catch (Exception ex) { Logger.Log($"Macro recorder hook error: {ex.Message}"); }
                return (IntPtr)1; // swallow: no Start menu, no Win+V clipboard, no Win+Ctrl+V sound flyout
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static string? ModifierName(int vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => "ctrl",
        0x10 or 0xA0 or 0xA1 => "shift",
        0x12 or 0xA4 or 0xA5 => "alt",
        0x5B or 0x5C => "win",
        _ => null,
    };

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_INJECTED = 0x10;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private void ToggleRecording()
    {
        if (_recording) StopRecording();
        else StartRecording();
    }

    protected override void Accept()
    {
        // A chord still being recorded is dropped; committed steps are kept.
        _result = _builder.Sequence;
        Close();
    }

    private void Render(List<string>? liveMods = null)
    {
        var a = ThemeManager.Accent;
        _rawText.Text = _builder.Sequence;
        if (_recording)
        {
            _capsHost.Content = liveMods != null && liveMods.Count > 0
                ? BuildKeycaps(liveMods, 52, pending: true)
                : MakeHintText("Press your keys…", 18, "TextPrimaryBrush");
            _status.Text = _builder.PendingInsert >= 0
                ? $"Recording into step {_builder.PendingInsert + 1} · Esc to stop"
                : _builder.Selected >= 0
                ? $"Recording step {_builder.Selected + 1} · Esc to stop"
                : "Recording · Esc to stop";
            _status.Foreground = new SolidColorBrush(a);
            _statusDot.Fill = Res("DangerRedBrush");
            _stage.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0xCC));
            _record.Label = "Stop";
            _record.Icon = MaterialIconKind.StopCircleOutline;
            StartPulse();
        }
        else
        {
            StopPulse();
            bool empty = _builder.Count == 0;
            int sel = _builder.Selected;
            _capsHost.Content = _builder.Chips;
            _status.Text = empty ? "Click Record to capture keys"
                : sel >= 0 ? $"Step {sel + 1} selected · Record replaces it"
                : "Hover between steps to insert · Enter to save";
            _status.SetResourceReference(TextBlock.ForegroundProperty, empty ? "TextDimBrush" : "TextSecBrush");
            _statusDot.Fill = empty
                ? (Brush)(Application.Current.TryFindResource("TextDimBrush") ?? Brushes.Gray)
                : new SolidColorBrush(a);
            _stage.BorderBrush = empty
                ? (Brush)(Application.Current.TryFindResource("InputBorderBrush") ?? Brushes.Gray)
                : new SolidColorBrush(ThemeManager.WithAlpha(a, 0x55));
            _record.Label = sel >= 0 ? "Replace step" : "Record";
            _record.Icon = MaterialIconKind.RecordCircleOutline;
        }
    }

    private void StartPulse()
    {
        if (_pulsing) return;
        _pulsing = true;
        var glow = new DoubleAnimation(0.25, 0.75, TimeSpan.FromMilliseconds(850))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        _glowFx.BeginAnimation(DropShadowEffect.OpacityProperty, glow);
        var dot = new DoubleAnimation(1.0, 0.25, TimeSpan.FromMilliseconds(650))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        };
        _statusDot.BeginAnimation(OpacityProperty, dot);
    }

    private void StopPulse()
    {
        _pulsing = false;
        _glowFx.BeginAnimation(DropShadowEffect.OpacityProperty, null);
        _glowFx.Opacity = 0;
        _statusDot.BeginAnimation(OpacityProperty, null);
        _statusDot.Opacity = 1;
    }

    // ── Keyboard ───────────────────────────────────────────────────

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.ImeProcessed) key = e.ImeProcessedKey;

        if (!_recording)
        {
            if (e.OriginalSource is TextBox) return; // inline pause editor handles its own Enter / Esc
            if (key == Key.Delete && _builder.Selected >= 0) { e.Handled = true; _builder.DeleteSelected(); }
            else if (e.Key == Key.System) e.Handled = true; // keep Alt from opening the system menu
            else base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        if (_hook != IntPtr.Zero) return; // the keyboard hook is doing the recording
        RecordDown(KeyInterop.VirtualKeyFromKey(key));
    }

    /// <summary>A key went down while recording (from the hook, or window events as a fallback).</summary>
    private void RecordDown(int vk)
    {
        if (!_recording || vk == 0) return;

        if (vk == 0x1B && HeldModifiers().Count == 0 && _heldKeyNames.Count == 0)
        {
            StopRecording();
            return;
        }

        var mod = ModifierName(vk);
        if (mod != null)
        {
            // Show the modifiers being held while waiting for the main key.
            _heldModNames.Add(mod);
            var held = HeldModifiers();
            if (held.Count >= _peakMods.Count) _peakMods = held;
            Render(LiveParts(held));
            return;
        }

        var name = KeyboardInjector.NameForVk(vk);
        if (name == null)
        {
            _status.Text = "That key isn't supported, try another key";
            return;
        }

        // Collect every key held together (T + Y); the combo is committed once all are released.
        var heldMods = HeldModifiers();
        if (heldMods.Count >= _peakMods.Count) _peakMods = heldMods;
        if (!_chordKeys.Contains(name)) _chordKeys.Add(name);
        _heldKeyNames.Add(name);
        Render(LiveParts(heldMods));
    }

    private List<string> LiveParts(List<string> mods)
    {
        var parts = new List<string>(mods);
        parts.AddRange(_chordKeys);
        return parts;
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        if (_hook != IntPtr.Zero) return; // the keyboard hook is doing the recording

        var upKey = e.Key == Key.System ? e.SystemKey : e.Key;
        if (upKey == Key.ImeProcessed) upKey = e.ImeProcessedKey;
        RecordUp(KeyInterop.VirtualKeyFromKey(upKey));
    }

    /// <summary>A key came up while recording; commits the chord once everything is released.</summary>
    private void RecordUp(int upVk)
    {
        if (!_recording) return;

        var mod = ModifierName(upVk);
        if (mod != null) _heldModNames.Remove(mod);
        else if (upVk != 0)
        {
            var upName = KeyboardInjector.NameForVk(upVk);
            if (upName != null) _heldKeyNames.Remove(upName);
        }

        var held = HeldModifiers();
        if (_heldKeyNames.Count > 0 || held.Count > 0)
        {
            Render(LiveParts(held));
            return;
        }

        // Everything released: commit the whole chord, or just the modifiers if no main key was pressed.
        if (_chordKeys.Count > 0)
        {
            var parts = new List<string>(_peakMods);
            parts.AddRange(_chordKeys);
            CommitCombo(string.Join("+", parts));
        }
        else if (_peakMods.Count > 0)
        {
            CommitCombo(string.Join("+", _peakMods));
        }
    }

    private List<string> HeldModifiers()
    {
        var parts = new List<string>();
        if (_hook != IntPtr.Zero)
        {
            // Hooked keys are swallowed, so WPF's Keyboard.Modifiers never sees them: use our own state.
            foreach (var n in new[] { "ctrl", "shift", "alt", "win" })
                if (_heldModNames.Contains(n)) parts.Add(n);
            return parts;
        }
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) parts.Add("ctrl");
        if (m.HasFlag(ModifierKeys.Shift)) parts.Add("shift");
        if (m.HasFlag(ModifierKeys.Alt)) parts.Add("alt");
        if (m.HasFlag(ModifierKeys.Windows)) parts.Add("win");
        return parts;
    }

    // ── Keycaps ────────────────────────────────────────────────────

    /// <summary>Split a stored combo into its key names ("ctrl++" → ctrl, plus).</summary>
    public static List<string> SplitCombo(string combo)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(combo)) return list;
        var s = combo.Trim();
        bool trailingPlus = s.EndsWith("++");
        if (trailingPlus) s = s[..^2];
        foreach (var part in s.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            list.Add(part);
        if (trailingPlus) list.Add("plus");
        return list;
    }

    private static bool IsModifierName(string part) => part.ToLowerInvariant() is
        "ctrl" or "control" or "lctrl" or "rctrl" or "shift" or "lshift" or "rshift" or
        "alt" or "lalt" or "ralt" or "altgr" or "win" or "windows" or "super" or "lwin" or "rwin";

    /// <summary>Friendly keycap label for a key name ("ctrl" → "Ctrl", "f13" → "F13", "pageup" → "PgUp").</summary>
    public static string DisplayName(string part)
    {
        var p = part.Trim().ToLowerInvariant();
        return p switch
        {
            "ctrl" or "control" or "lctrl" => "Ctrl",
            "rctrl" => "R Ctrl",
            "shift" or "lshift" => "Shift",
            "rshift" => "R Shift",
            "alt" or "lalt" => "Alt",
            "ralt" or "altgr" => "AltGr",
            "win" or "windows" or "super" or "lwin" => "Win",
            "rwin" => "R Win",
            "enter" or "return" => "Enter",
            "escape" or "esc" => "Esc",
            "space" or "spacebar" => "Space",
            "backspace" => "⌫",
            "delete" or "del" => "Del",
            "insert" or "ins" => "Ins",
            "pageup" or "pgup" => "PgUp",
            "pagedown" or "pgdn" => "PgDn",
            "printscreen" or "prtsc" => "PrtSc",
            "capslock" => "Caps",
            "up" => "↑",
            "down" => "↓",
            "left" => "←",
            "right" => "→",
            "semicolon" => ";",
            "equals" => "=",
            "plus" => "+",
            "comma" => ",",
            "minus" => "-",
            "period" => ".",
            "slash" => "/",
            "backtick" => "`",
            "lbracket" => "[",
            "rbracket" => "]",
            "backslash" => "\\",
            "quote" => "'",
            "nummultiply" => "Num *",
            "numadd" => "Num +",
            "numsubtract" => "Num -",
            "numdecimal" => "Num .",
            "numdivide" => "Num /",
            "volumeup" => "Vol +",
            "volumedown" => "Vol -",
            "volumemute" => "Mute",
            "medianext" => "Next",
            "mediaprev" => "Prev",
            "mediastop" => "Stop",
            "mediaplay" => "Play",
            _ when p.Length <= 3 => p.ToUpperInvariant(),
            _ when p.StartsWith("num") && p.Length == 4 => "Num " + p[3..],
            _ => char.ToUpperInvariant(p[0]) + p[1..],
        };
    }

    /// <summary>
    /// Row of 3D keycaps joined by "+". Modifiers get an accent tint; <paramref name="pending"/>
    /// adds a dashed "…" cap for the key still to come.
    /// </summary>
    public static FrameworkElement BuildKeycaps(IReadOnlyList<string> parts, double size, bool pending = false)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) row.Children.Add(MakePlus(size));
            row.Children.Add(MakeKeycap(DisplayName(parts[i]), IsModifierName(parts[i]), size));
        }
        if (pending)
        {
            if (parts.Count > 0) row.Children.Add(MakePlus(size));
            var dash = new Border
            {
                MinWidth = size, Height = size,
                CornerRadius = new CornerRadius(size * 0.18),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x66)),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 3),
                Child = new TextBlock
                {
                    Text = "…", FontSize = size * 0.34, FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xAA)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            row.Children.Add(dash);
        }
        return row;
    }

    private static FrameworkElement MakeKeycap(string label, bool modifier, double size)
    {
        var a = ThemeManager.Accent;
        var top = modifier ? Color.FromRgb(0x2A, 0x2E, 0x2C) : Color.FromRgb(0x30, 0x30, 0x30);
        var bottom = modifier ? Color.FromRgb(0x1A, 0x1D, 0x1B) : Color.FromRgb(0x1C, 0x1C, 0x1C);
        var face = new LinearGradientBrush(top, bottom, new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
        face.Freeze();
        var text = new TextBlock
        {
            Text = label,
            FontSize = label.Length > 4 ? size * 0.27 : size * 0.32,
            FontWeight = FontWeights.SemiBold,
            Foreground = modifier ? new SolidColorBrush(a) : new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return new Border
        {
            MinWidth = size,
            Height = size,
            Padding = new Thickness(size * 0.24, 0, size * 0.24, 0),
            CornerRadius = new CornerRadius(size * 0.18),
            // Thicker bottom edge reads as the side of a physical key
            BorderThickness = new Thickness(1, 1, 1, 4),
            BorderBrush = modifier
                ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x88))
                : new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0C)),
            Background = face,
            Effect = new DropShadowEffect
            {
                Color = modifier ? a : Colors.Black,
                BlurRadius = modifier ? 14 : 8,
                ShadowDepth = modifier ? 0 : 2,
                Opacity = modifier ? 0.35 : 0.5,
            },
            Child = text,
        };
    }

    private static TextBlock MakePlus(double size)
    {
        var plus = new TextBlock
        {
            Text = "+",
            FontSize = size * 0.34,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(size * 0.16, 0, size * 0.16, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        plus.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        return plus;
    }

    internal static TextBlock MakeHintText(string text, double fontSize, string brushKey)
    {
        var tb = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return tb;
    }

    // ── Inline recorder for the macro editors ──────────────────────

    /// <summary>
    /// Front-and-centre sequence builder for the "Send keystroke" / "Hold key" editors: the step
    /// timeline (<see cref="MacroSequenceBuilder"/>, hover between steps to insert keys or pauses), a big Record button that opens the
    /// recorder dialog, and <paramref name="box"/> (the stored sequence string) demoted to an
    /// "Edit as text" fallback underneath. <paramref name="box"/> must not have a parent yet.
    /// Placeholder text (box.Tag shown in TextDimBrush) counts as empty.
    /// </summary>
    public static FrameworkElement MakeRecorder(TextBox box)
    {
        var a = ThemeManager.Accent;
        var outer = new StackPanel();

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0), // fill only: it sits inside the button card
            Padding = new Thickness(12, 14, 12, 10),
            Margin = new Thickness(0, 0, 0, 6),
        };
        card.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        var body = new StackPanel();
        card.Child = body;

        // No header of its own: every place that hosts the recorder already labels it
        // ("MACRO KEYS", the "MACRO" section, a multi-action step), so one would double up.

        // Step timeline (click to select, hover slots to insert, footer with Clear all)
        var builder = new MacroSequenceBuilder(24) { ShowEmptyRecordButton = false };
        builder.Chips.MinHeight = 34;
        builder.Chips.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(builder.Chips);

        // Big accent Record button
        var recIcon = new MaterialIcon { Kind = MaterialIconKind.RecordCircleOutline, Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var recLabel = new TextBlock { Text = "Record", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var recContent = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        recContent.Children.Add(recIcon);
        recContent.Children.Add(recLabel);
        var rec = new Border
        {
            Height = 42,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Child = recContent,
            Effect = new DropShadowEffect { Color = a, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.3 },
        };
        void PaintRec(bool hover)
        {
            var bg = hover
                ? Color.FromRgb((byte)(a.R + (255 - a.R) * 0.15), (byte)(a.G + (255 - a.G) * 0.15), (byte)(a.B + (255 - a.B) * 0.15))
                : a;
            rec.Background = new SolidColorBrush(bg);
            rec.BorderBrush = new SolidColorBrush(bg);
            var fg = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
            recLabel.Foreground = fg;
            recIcon.Foreground = fg;
        }
        rec.MouseEnter += (_, _) => PaintRec(true);
        rec.MouseLeave += (_, _) => PaintRec(false);
        PaintRec(false);
        body.Children.Add(rec);

        // Footer: "Edit as text" link
        var editIcon = UiKit.Icon(MaterialIconKind.FormTextbox, 14);
        editIcon.Margin = new Thickness(0, 0, 5, 0);
        var editText = new TextBlock { Text = "Edit as text", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        editText.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var editContent = new StackPanel { Orientation = Orientation.Horizontal };
        editContent.Children.Add(editIcon);
        editContent.Children.Add(editText);
        var editLink = new Border
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = editContent,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
        };
        editLink.MouseEnter += (_, _) => editText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        editLink.MouseLeave += (_, _) => editText.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        body.Children.Add(editLink);

        outer.Children.Add(card);

        // Text fallback (hidden until "Edit as text")
        box.Visibility = Visibility.Collapsed;
        if (box.ToolTip == null || box.ToolTip is string)
            box.ToolTip = "Steps separated by spaces, pauses as wait:ms, e.g. ctrl+1 wait:500 2";
        outer.Children.Add(box);
        editLink.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool show = box.Visibility != Visibility.Visible;
            box.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            editText.Text = show ? "Hide text" : "Edit as text";
            if (show) box.Focus();
        };

        void RefreshLabel()
        {
            recLabel.Text = builder.Selected >= 0 ? "Replace step"
                : "Record";
        }

        void Refresh()
        {
            // Skip when the box already holds what the builder produced, so the selection survives.
            var value = CurrentValue(box);
            if (value != builder.Sequence) builder.Load(value);
            RefreshLabel();
        }

        builder.Changed += () => SetBox(box, builder.Sequence);
        builder.SelectionChanged += RefreshLabel;

        void Record(int insertAt = -1)
        {
            var result = Capture(box, CurrentValue(box), insertAt >= 0 ? -1 : builder.Selected, insertAt);
            if (result != null) SetBox(box, result);
            builder.CancelInsert();
        }
        builder.RecordRequested += idx => Record(idx);
        rec.MouseLeftButtonUp += (_, e) => { e.Handled = true; Record(); };

        // Callers set Text and Foreground separately (placeholder handling), so refresh after both land.
        box.TextChanged += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Refresh));
        box.Loaded += (_, _) => Refresh();
        Refresh();
        return outer;
    }

    private static string CurrentValue(TextBox box)
    {
        var dim = Application.Current.TryFindResource("TextDimBrush");
        if (box.Tag is string ph && box.Text == ph && Equals(box.Foreground, dim)) return "";
        return box.Text.Trim();
    }

    private static void SetBox(TextBox box, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            // Same as ButtonsView.SetTextBoxValue(box, ""): show the dim placeholder.
            box.Foreground = Res("TextDimBrush");
            box.Text = box.Tag as string ?? "";
        }
        else
        {
            box.Foreground = Res("TextPrimaryBrush");
            box.Text = value;
        }
    }

    private static Brush Res(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
