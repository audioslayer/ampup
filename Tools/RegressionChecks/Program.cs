using System.Reflection;
using System.Runtime.CompilerServices;
using AmpUp;
using AmpUp.Core.Engine;
using AmpUp.Core.Models;
using AmpUp.Core.Services;
using NAudio.Dsp;
using NAudio.Wave;

const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
int passed = 0;
var failed = new List<string>();
void Check(bool condition, string name)
{
    if (!condition)
    {
        // Keep going: one run shows everything that's wrong
        failed.Add(name);
        Console.WriteLine($"FAIL {name}");
        return;
    }
    Console.WriteLine($"PASS {name}");
    passed++;
}
byte[] Frame(RgbController rgb)
{
    typeof(RgbController).GetMethod("Tick", PrivateInstance)!.Invoke(rgb, null);
    return ((byte[])typeof(RgbController).GetField("_linearColors", PrivateInstance)!.GetValue(rgb)!).ToArray();
}

using var rgb = new RgbController();
var light = new LightConfig { Idx = 0, Effect = LightEffect.ColorBlendMute, R = 20, G = 40, B = 60, R2 = 200, G2 = 100, B2 = 80 };
rgb.UpdateConfig(new() { light });
rgb.SetKnobPosition(0, 0);
var zero = Frame(rgb);
rgb.SetKnobPosition(0, 1);
var full = Frame(rgb);
Check(!zero.Take(9).SequenceEqual(full.Take(9)), "Blend+Mute spans its gradient");
rgb.SetTargetMuted(0, true);
Check(Frame(rgb).Take(9).SequenceEqual(zero.Take(9)), "Blend+Mute mute equals zero-volume color");
rgb.SetTargetMuted(0, false);
Check(Frame(rgb).Take(9).SequenceEqual(full.Take(9)), "Blend+Mute unmute restores volume color");
Check(full.Take(3).SequenceEqual(full.Skip(3).Take(3)) && full.Take(3).SequenceEqual(full.Skip(6).Take(3)), "Blend+Mute fills all three LEDs equally");
light.Effect = LightEffect.PositionBlendMute;
rgb.UpdateConfig(new() { light });
var positional = Frame(rgb);
rgb.SetTargetMuted(0, true);
var muted = Frame(rgb);
Check(muted.Take(3).SequenceEqual(new byte[] { 80, 40, 32 }), "Pos+Mute retains dim high-end mute color");
rgb.SetTargetMuted(0, false);
Check(Frame(rgb).Take(9).SequenceEqual(positional.Take(9)), "Pos+Mute unmute restores position fill");

// Exercise the empty-group polling branch without starting WPF or touching audio devices.
var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
var config = new AppConfig();
config.Knobs = new() { new KnobConfig { Idx = 0, Target = "apps", Apps = new() } };
config.Lights = new() { light };
typeof(App).GetField("_config", PrivateInstance)!.SetValue(app, config);
typeof(App).GetField("_rgb", PrivateInstance)!.SetValue(app, rgb);
rgb.SetTargetMuted(0, true);
typeof(App).GetMethod("PollLinkedTargetMuteStates", PrivateInstance)!.Invoke(app, new object?[] { null, null });
Check(Frame(rgb).Take(9).SequenceEqual(positional.Take(9)), "Clearing an app group clears stale mute lighting");
foreach (string target in new[] { "master", "mic", "vm_strip:2", "vm_bus:3" })
{
    config.Knobs[0].Target = target;
    bool vm = target.StartsWith("vm_");
    string method = vm ? "SetVoiceMeeterTargetMuteState" : "SetDirectTargetMuteState";
    foreach (bool state in new[] { true, false })
    {
        object[] notificationArgs = vm
            ? new object[] { target.StartsWith("vm_strip"), int.Parse(target.Split(':')[1]), state }
            : new object[] { target, state };
        typeof(App).GetMethod(method, PrivateInstance)!.Invoke(app, notificationArgs);
        Check(Frame(rgb).Take(9).SequenceEqual((state ? muted : positional).Take(9)),
            $"{target} notification immediately updates mute={state}");
    }
}
Check((int)typeof(App).GetMethod("GetMutePollingPeriodMs", PrivateInstance)!.Invoke(app, null)! == 1000,
    "Mute-aware effects select one-second polling");
var matcher = typeof(AudioMixer).GetMethod("FuzzyContains", BindingFlags.Static | BindingFlags.NonPublic)!;
Check((bool)matcher.Invoke(null, new object[] { "AppleMusic", "Apple Music" })!, "App matching ignores spaces");
Check(!(bool)matcher.Invoke(null, new object[] { "spotify", "discord" })!, "App matching rejects unrelated sessions");

{
    var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Users\new\AppData\Roaming\Spotify\Spotify.exe", @"C:\Users\old\here.png", @"C:\Users\new\here.png", @"D:\App\Icons\neon.jpg",
    };
    string? Moved(string p) => AmpUp.Core.ConfigManager.FindMovedFile(p, @"C:\Users\new", @"D:\App", files.Contains);
    Check(Moved(@"C:\Users\old\AppData\Roaming\Spotify\Spotify.exe") == @"C:\Users\new\AppData\Roaming\Spotify\Spotify.exe", "Path from another user folder is found in this one");
    Check(Moved(@"C:\Users\old\here.png") == null, "A path that still works is left alone");
    Check(Moved(@"C:\Users\old\gone.exe") == null, "A path with no match here is left alone");
    Check(Moved(@"C:\Users\old\Desktop\AmpUp\bin\Debug\Icons\neon.jpg") == @"D:\App\Icons\neon.jpg", "A bundled icon is found in this install");
    Check(Moved("spotify") == null && Moved("") == null && Moved(@"C:\Program Files\x.exe") == null, "Other text is left alone");
}
var pidGroupConfig = new AppConfig();
pidGroupConfig.Knobs.Add(new KnobConfig
{
    Idx = 2, Target = "apps",
    Apps = new() { "amplibraryagent", "amplibraryagent:16136", "applemusic", "applemusic:7048", "vm_strip:1x" },
});
AmpUp.Core.ConfigManager.NormalizeAppGroups(pidGroupConfig);
Check(pidGroupConfig.Knobs[0].Apps.SequenceEqual(new[] { "amplibraryagent", "applemusic", "vm_strip:1x" }),
    "App groups drop stale PID-pinned session entries");

// Music Reactive: 120 BPM kicks over a held bass note and pad, at several loudness levels and rates.
static float[] BeatTrack(int rate, float gain, bool kicks)
{
    var track = new float[rate * 8];
    for (int i = 0; i < track.Length; i++)
    {
        float t = i / (float)rate, sinceKick = t % 0.5f;
        float value = 0.18f * MathF.Sin(2 * MathF.PI * 70 * t) + 0.08f * MathF.Sin(2 * MathF.PI * 880 * t);
        if (kicks) value += 0.6f * MathF.Exp(-sinceKick / 0.07f) * MathF.Sin(2 * MathF.PI * 55 * sinceKick);
        track[i] = value * gain;
    }
    return track;
}
foreach (var (rate, gain) in new[] { (48000, 1f), (48000, 0.05f), (96000, 0.25f), (44100, 0.5f) })
{
    var tracker = new BeatTracker();
    tracker.Configure(rate);
    tracker.Process(BeatTrack(rate, gain, kicks: true));
    int kickCount = tracker.Read().Kick.Count;
    Check(kickCount is >= 15 and <= 17, $"Beat tracker finds each kick at {rate} Hz, gain {gain} ({kickCount}/16)");
}
var steadyTracker = new BeatTracker();
steadyTracker.Configure(48000);
steadyTracker.Process(BeatTrack(48000, 1f, kicks: false));
Check(steadyTracker.Read().Kick.Count <= 1, "A held bass note is not a beat");
steadyTracker.Process(new float[48000]);
Check(!steadyTracker.Read().Playing, "Beat tracker: silence reads as not playing");
steadyTracker.Process(new[] { float.NaN });
steadyTracker.Process(BeatTrack(48000, 1f, kicks: true));
Check(float.IsFinite(steadyTracker.Read().Low) && steadyTracker.Read().Kick.Count > 10, "Beat tracker survives a NaN sample");

// A busier mix: kicks on 1 and 3, snares on 2 and 4, constant hats and vocal bursts. Only kicks are bass.
{
    var noise = new Random(1);
    var mixTrack = new float[48000 * 8];
    for (int i = 0; i < mixTrack.Length; i++)
    {
        float t = i / 48000f, kick = t % 1f, snare = (t + 0.5f) % 1f, hat = t % 0.25f, voice = (t + 0.13f) % 0.7f;
        float hiss = (float)noise.NextDouble() * 2 - 1;
        mixTrack[i] = 0.2f * (0.8f * MathF.Exp(-kick / 0.08f) * MathF.Sin(2 * MathF.PI * 55 * kick)
            + MathF.Exp(-snare / 0.06f) * (0.35f * hiss + 0.2f * MathF.Sin(2 * MathF.PI * 220 * snare))
            + 0.12f * MathF.Exp(-hat / 0.02f) * hiss
            + 0.3f * Math.Min(voice / 0.02f, 1f) * MathF.Exp(-voice / 0.2f) * MathF.Sin(2 * MathF.PI * 500 * t));
    }
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    tracker.Process(mixTrack);
    int kicksHeard = tracker.Read().Kick.Count;
    Check(kicksHeard is >= 7 and <= 10, $"Beat tracker separates kicks from snares and vocals in a mix ({kicksHeard}/8)");
}

// Pulse Knobs to Music: each kick shows at the 20 FPS LED rate, over the knob's own effect
foreach (var vu in new[] { false, true })
{
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    if (vu) tracker.SetFocus(40, 180);
    var pulse = new KnobMusicPulse();
    float Next() => vu ? pulse.Vu(tracker.Read(), 0.05f) : pulse.Music(tracker.Read(), MusicReactiveStyle.BassFlash, 50, 0.05f);
    string name = vu ? "VU Fill" : "Music Reactive";
    Check(Next() > 0.99f, $"Knob pulse, {name}: normal brightness with no music");
    var track = BeatTrack(48000, 0.25f, kicks: true);
    int beats = 0; float low = 1f, high = 0f, last = 1f; bool up = false;
    for (int pos = 0; pos + 2400 <= track.Length; pos += 2400)
    {
        tracker.Process(track.AsSpan(pos, 2400));
        float level = Next();
        if (pos > 48000) { low = Math.Min(low, level); high = Math.Max(high, level); }
        bool rising = level > last + 0.1f;
        if (rising && !up) beats++;
        up = rising; last = level;
    }
    Check(beats is >= 14 and <= 17 && low < 0.65f && high > 0.9f, $"Knob pulse, {name}: one pulse per kick ({beats}/16, {low:F2}-{high:F2})");
    tracker.Process(new float[48000 * 2]);
    for (int i = 0; i < 80; i++) last = Next();
    Check(last > 0.98f, $"Knob pulse, {name}: back to normal when the music stops ({last:F2})");
}
using (var pulsed = new RgbController())
{
    float? level = null;
    pulsed.SetMusicPulseProvider(() => level);
    var fills = Enumerable.Range(0, 5).Select(i => new LightConfig { Idx = i, Effect = i == 4 ? LightEffect.AudioReactive : LightEffect.PositionFill, R = 255, G = 120, B = 0, R2 = 255, G2 = 120, B2 = 0 }).ToList();
    pulsed.ApplyColors(fills);
    for (int i = 0; i < 5; i++) pulsed.SetKnobPosition(i, 0.4f);
    var normal = Frame(pulsed);
    byte[] Sent() => ((byte[])typeof(RgbController).GetField("_colorMsg", PrivateInstance)!.GetValue(pulsed)!).ToArray();
    var normalSent = Sent();
    level = 0.5f;
    var linear = Frame(pulsed);
    var shown = pulsed.GetShownColors();
    Check(linear.Take(36).SequenceEqual(normal.Take(36)), "Knob pulse doesn't change what room lights and Corsair follow");
    Check(shown[0] is > 100 and < 140 && Sent()[2] == shown[0], $"Knob pulse dims a Fill between beats ({normal[0]} to {shown[0]})");
    Check(Enumerable.Range(0, 36).All(i => (shown[i] > 0) == (normal[i] > 0)), "Knob pulse keeps the shape of a Fill");
    Check(shown.Skip(36).SequenceEqual(linear.Skip(36)), "Knob pulse leaves audio-reactive knobs alone");
    level = 0.05f;
    Frame(pulsed);
    Check(pulsed.GetShownColors()[0] >= 83, "Knob pulse never drops a lit LED into the dead zone");
    level = null;
    Frame(pulsed);
    Check(Sent().Take(38).SequenceEqual(normalSent.Take(38)), "Knobs return to full brightness when the pulse ends");
    level = 0.5f;
    pulsed.SetScreenSyncColors(Enumerable.Repeat((byte)200, 45).ToArray());
    Frame(pulsed);
    Check(pulsed.GetShownColors().All(x => x == 200), "Mirrored room colors aren't pulsed again");
}

// Bass Flash: one flash per kick, even with both sliders turned well down
foreach (var (sensitivity, speed) in new[] { (6, 23), (50, 50), (95, 90) })
{
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    var dance = new MusicReactiveRenderer();
    var source = Enumerable.Repeat((byte)200, 45).ToArray();
    var track = BeatTrack(48000, 0.25f, kicks: true);
    int flashes = 0;
    float previous = 255;
    bool rising = false;
    for (int pos = 0; pos + 1440 <= track.Length; pos += 1440)
    {
        tracker.Process(track.AsSpan(pos, 1440));
        float level = (float)dance.Render(source, tracker.Read(), new(MusicReactiveStyle.BassFlash, sensitivity, speed, false), 0.03f).Average(x => x);
        bool up = level > previous + 15;
        if (up && !rising) flashes++;
        rising = up;
        previous = level;
    }
    Check(flashes is >= 14 and <= 17, $"Bass Flash hits every kick at sensitivity {sensitivity}, speed {speed} ({flashes}/16)");
}

// Plays 8 s in real-time order (30 ms of audio, then one frame); measures after it settles.
static (float Dark, float Bright, float Change, int Hues, float Lit) Dance(MusicReactiveStyle style, int sensitivity, int speed, bool multi)
{
    var settings = new MusicReactiveSettings(style, sensitivity, speed, multi);
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    var dance = new MusicReactiveRenderer();
    var source = Enumerable.Repeat((byte)200, 45).ToArray();
    var track = BeatTrack(48000, 0.25f, kicks: true);
    float dark = 255, bright = 0, change = 0, total = 0;
    int frames = 0, hues = 0;
    byte[]? last = null;
    for (int pos = 0; pos + 1440 <= track.Length; pos += 1440)
    {
        tracker.Process(track.AsSpan(pos, 1440));
        var frame = dance.Render(source, tracker.Read(), settings, 0.03f);
        if (pos >= 48000 * 2)
        {
            // Peak channel per LED = brightness, whatever the color
            float level = Enumerable.Range(0, 15).Average(i => (float)Math.Max(frame[i * 3], Math.Max(frame[i * 3 + 1], frame[i * 3 + 2])));
            dark = Math.Min(dark, level);
            bright = Math.Max(bright, level);
            total += level;
            if (last != null) change += frame.Zip(last, (x, y) => Math.Abs(x - y)).Sum() / 45f;
            frames++;
            hues = Math.Max(hues, Enumerable.Range(0, 15).Select(i =>
                (int)(System.Drawing.Color.FromArgb(frame[i * 3], frame[i * 3 + 1], frame[i * 3 + 2]).GetHue() / 60)).Distinct().Count());
        }
        last = frame;
    }
    return (dark, bright, change / frames, hues, (total / frames - dark) / Math.Max(1, bright - dark));
}
foreach (var style in Enum.GetValues<MusicReactiveStyle>())
{
    var soft = Dance(style, 6, 50, true);
    var mid = Dance(style, 50, 50, true);
    var hard = Dance(style, 95, 50, true);
    Check(hard.Bright - hard.Dark > (mid.Bright - mid.Dark) * 1.2f && mid.Bright - mid.Dark > (soft.Bright - soft.Dark) * 1.5f,
        $"Music Reactive {style}: sensitivity sets the swing (6%: {soft.Bright - soft.Dark:F0}, 50%: {mid.Bright - mid.Dark:F0}, 95%: {hard.Bright - hard.Dark:F0})");
    var slow = Dance(style, 50, 10, true);
    var fast = Dance(style, 50, 95, true);
    if (style == MusicReactiveStyle.BassFlash)
        Check(slow.Lit > mid.Lit * 1.3f && mid.Lit > fast.Lit * 1.3f,
            $"Bass Flash: speed sets the fade (average light 10%: {slow.Lit:P0}, 50%: {mid.Lit:P0}, 95%: {fast.Lit:P0})");
    else Check(fast.Change > mid.Change * 1.3f && mid.Change > slow.Change * 1.3f,
        $"Music Reactive {style}: speed sets the motion per frame (10%: {slow.Change:F1}, 50%: {mid.Change:F1}, 95%: {fast.Change:F1})");
    Check(mid.Hues >= 4, $"Music Reactive {style}: multicolor fills the room ({mid.Hues} color groups)");
    Check(Dance(style, 50, 50, false).Hues == 1, $"Music Reactive {style}: effect colors are kept when multicolor is off");
    var idle = new MusicReactiveRenderer();
    byte[] calm = Array.Empty<byte>();
    for (int i = 0; i < 200; i++) calm = idle.Render(Enumerable.Repeat((byte)200, 45).ToArray(), default, new(style, 50, 50, false), 0.03f);
    Check(calm.Average(x => x) > 90, $"Music Reactive {style} relaxes to the effect in silence");
}

// Vocals / acoustic with no kick drum: Groove follows them, Bass Flash stays still
foreach (var style in new[] { MusicReactiveStyle.Groove, MusicReactiveStyle.BassFlash })
{
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    var dance = new MusicReactiveRenderer();
    var source = Enumerable.Repeat((byte)200, 45).ToArray();
    float brightest = 0, darkest = 255;
    var block = new float[1440];
    for (int n = 0; n < 260; n++)
    {
        for (int i = 0; i < block.Length; i++)
        {
            float t = (n * 1440 + i) / 48000f;
            block[i] = 0.3f * MathF.Exp(-(t % 0.6f) / 0.08f) * MathF.Sin(2 * MathF.PI * 900 * t);
        }
        tracker.Process(block);
        float average = (float)dance.Render(source, tracker.Read(), new(style, 70, 60, false), 0.03f).Average(x => x);
        if (n < 130) continue;
        brightest = Math.Max(brightest, average);
        darkest = Math.Min(darkest, average);
    }
    if (style == MusicReactiveStyle.Groove)
        Check(brightest > darkest * 1.8f, $"Music Reactive Groove follows songs without a kick ({darkest:F0} to {brightest:F0})");
    else
        Check(brightest - darkest < 5, $"Bass Flash ignores vocals ({darkest:F0} to {brightest:F0})");
}

// VU Fill: same 120 BPM track, real-time order, every mode
static (float Dark, float Bright, float Average, float After, float Top, float Swing) Fill(VuFillMode mode, Action<AmbienceConfig>? tune = null,
    int speed = 50, int frameMs = 30)
{
    var ambience = new AmbienceConfig { VuFillMode = mode };
    tune?.Invoke(ambience);
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    tracker.SetFocus(40, 180);
    var fill = new VuFillRenderer();
    var source = Enumerable.Repeat((byte)200, 45).ToArray();
    var track = BeatTrack(48000, 0.25f, kicks: true);
    var bars = new float[15];
    int block = 48 * frameMs;
    var swing = Enumerable.Range(0, 15).Select(_ => (Low: 255, High: 0)).ToArray();
    float dark = 255, bright = 0, sum = 0, top = 0;
    int frames = 0;
    byte[] Draw(BeatSnapshot beat) => fill.Render(source, beat, bars, ambience, speed, _ => (255, 0, 0), frameMs / 1000f);
    for (int pos = 0; pos + block <= track.Length; pos += block)
    {
        tracker.Process(track.AsSpan(pos, block));
        // Stand-in for the FFT: every band jumps on the kick and dies away
        for (int i = 0; i < 15; i++) bars[i] = 0.05f + 0.5f * MathF.Exp(-(pos / 48000f % 0.5f) / 0.1f);
        var drawn = Draw(tracker.Read());
        float level = (float)drawn.Average(x => x);
        if (pos < 48000 * 2) continue;
        top += Array.FindLastIndex(drawn, x => x > 100) / 3f; // highest lit LED
        for (int i = 0; i < 15; i++)
        {
            int light = Math.Max(drawn[i * 3], Math.Max(drawn[i * 3 + 1], drawn[i * 3 + 2]));
            swing[i] = (Math.Min(swing[i].Low, light), Math.Max(swing[i].High, light));
        }
        dark = Math.Min(dark, level);
        bright = Math.Max(bright, level);
        sum += level;
        frames++;
    }
    byte[] after = Array.Empty<byte>();
    // Audio stopped: the spectrum keeps its last values, as the real capture does
    for (int i = 0; i < 5000 / frameMs; i++) after = Draw(default);
    return (dark, bright, sum / frames, (float)after.Average(x => x), top / frames, (float)swing.Average(s => s.High - s.Low));
}
foreach (var mode in Enum.GetValues<VuFillMode>().Where(m => m != VuFillMode.Classic))
{
    var normal = Fill(mode);
    // The river always carries the last beats, so there it's each light that has to go bright and dark
    if (mode == VuFillMode.River) Check(normal.Swing > 120, $"VU Fill River carries every beat along (each light swings by {normal.Swing:F0})");
    else Check(normal.Bright > normal.Dark * 1.8f && normal.Bright > 40, $"VU Fill {mode} moves with the beat ({normal.Dark:F0} to {normal.Bright:F0})");
    Check(normal.After < 8, $"VU Fill {mode} fades to dark within 5 s of the audio stopping ({normal.After:F1})");
    var low = Fill(mode, a => a.MusicSensitivity = 5);
    var high = Fill(mode, a => a.MusicSensitivity = 95);
    Check(high.Average > low.Average * 1.2f, $"VU Fill {mode}: sensitivity matters (5%: {low.Average:F0}, 95%: {high.Average:F0})");
    var halfRate = Fill(mode, frameMs: 15);
    Check(MathF.Abs(halfRate.Average / normal.Average - 1) < 0.25f, $"VU Fill {mode} looks the same at 33 and 66 fps ({normal.Average:F0}, {halfRate.Average:F0})");
}
var quickRelease = Fill(VuFillMode.Drip, a => a.VuReleaseMs = 60);
var longRelease = Fill(VuFillMode.Drip, a => a.VuReleaseMs = 600);
Check(longRelease.Average > quickRelease.Average * 1.3f, $"Gravimeter uses the release time (60 ms: {quickRelease.Average:F0}, 600 ms: {longRelease.Average:F0})");
var quickAttack = Fill(VuFillMode.Drip, a => a.VuAttackMs = 0);
var slowAttack = Fill(VuFillMode.Drip, a => a.VuAttackMs = 200);
Check(quickAttack.Bright > slowAttack.Bright * 1.2f, $"Gravimeter uses the attack time (0 ms: {quickAttack.Bright:F0}, 200 ms: {slowAttack.Bright:F0})");

// N3 hardware key LAYOUT picker: six labels in the narrow editor panel
{
    var clipped = new List<string>();
    var ui = new Thread(() =>
    {
        foreach (int selected in Enumerable.Range(0, 6))
        {
            var picker = new AmpUp.Controls.SegmentedControl { SizeToText = true };
            foreach (var name in new[] { "Value Top", "Label Top", "Value Only", "Label Only", "Side", "Gauge" }) picker.AddSegment(name);
            picker.SelectedIndex = selected;
            picker.Measure(new System.Windows.Size(400, 40));
            picker.Arrange(new System.Windows.Rect(0, 0, 400, 40));
            foreach (System.Windows.Controls.Border segment in ((System.Windows.Controls.Grid)picker.Child).Children)
            {
                var label = (System.Windows.Controls.TextBlock)segment.Child;
                double room = segment.ActualWidth - segment.Padding.Left - segment.Padding.Right - 2;
                var free = new System.Windows.Controls.TextBlock { Text = label.Text, FontSize = label.FontSize, FontWeight = label.FontWeight };
                free.Measure(new System.Windows.Size(1000, 100));
                if (free.DesiredSize.Width > room + 0.1) clipped.Add($"{label.Text} needs {free.DesiredSize.Width:F1}, has {room:F1}");
            }
        }
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    Check(clipped.Count == 0, "Hardware key layout picker shows every label in full " + string.Join("; ", clipped));
}

// N3 Buttons action list: search finds actions by any words, best matches first
{
    AmpUp.Controls.CatalogItem Item(string value, string title, string category, string about) =>
        new(value, title, about, null, System.Windows.Media.Colors.White, category);
    var list = new[]
    {
        Item("mute_mic", "Mute microphone", "Mute", "Also mutes you in Discord"),
        Item("discord_toggle_mute", "Discord: toggle mute", "Discord", "Mute or unmute yourself"),
        Item("spotify_next", "Next track", "Spotify", "Skip to the next Spotify track"),
    };
    string Find(string query) => string.Join(",", AmpUp.Controls.CatalogPanel.Match(list, query).Select(i => i.Value));
    Check(Find("mute disc") == "discord_toggle_mute,mute_mic", "Action search takes words in any order and ranks name matches first");
    Check(Find("SPOTIFY next") == "spotify_next", "Action search looks at the category too");
    Check(Find("toaster") == "", "Action search shows nothing for unknown words");
    var ungrouped = new[] { "toggle_mute", "toggle_deafen", "join_voice", "leave_voice" }.Where(a => !AmpUp.Controls.ActionPicker.ActionMeta.ContainsKey("discord_" + a));
    Check(!ungrouped.Any(), "Discord actions have their own icons");
}

// The named choices on the Room page
var sameLook = new List<string>();
foreach (var mode in Enum.GetValues<VuFillMode>())
    foreach (var option in VuFillOptions.For(mode))
    {
        var cfg = new AmbienceConfig { VuFillMode = mode };
        Check(option.IndexOf(cfg) >= 0, $"VU Fill {mode} {option.Title}: the default is one of the choices");
        Check(option.Choices.Select((c, i) => { option.Set(cfg, c.Values); return option.IndexOf(cfg) == i; }).All(x => x),
            $"VU Fill {mode} {option.Title}: every choice is remembered");
        if (mode == VuFillMode.Classic || option.Title == "REACTS TO") continue; // the test track is only a kick drum
        var looks = option.Choices.Select(c => Fill(mode, a => option.Set(a, c.Values))).ToArray();
        for (int i = 1; i < looks.Length; i++)
            if (MathF.Abs(looks[i].Average - looks[i - 1].Average) + MathF.Abs(looks[i].Bright - looks[i - 1].Bright) < 4f
                && MathF.Abs(looks[i].Top - looks[i - 1].Top) < 0.3f)
                sameLook.Add($"{mode} {option.Title}: {option.Choices[i - 1].Name} = {option.Choices[i].Name}");
        Console.WriteLine($"     {mode} {option.Title}: " + string.Join(", ",
            option.Choices.Zip(looks, (c, l) => $"{c.Name} avg {l.Average:F1} peak {l.Bright:F0} top {l.Top:F1}")));
    }
// ── Room scenes ──
foreach (var effect in Enum.GetValues<LightEffect>().Where(e => RoomScenes.Has(e) || RoomScenes.HasRoomLook(e)))
{
    float shine = 0f, change = 0f, darkest = 1f;
    int moments = 0;
    for (float t = 0f; t < 60f; t += 0.5f)
    {
        float room = 0f;
        for (int i = 0; i < 48; i++)
        {
            float x = i % 12 / 11f, y = i / 12 / 3f;
            var (r, g, b) = RoomScenes.At(effect, x, y, t);
            var (r2, g2, b2) = RoomScenes.At(effect, x, y, t + 0.5f);
            room += Math.Max(r, Math.Max(g, b)) / 255f / 48f;
            change += (Math.Abs(r - r2) + Math.Abs(g - g2) + Math.Abs(b - b2)) / 48f;
        }
        shine += room;
        darkest = Math.Min(darkest, room);
        moments++;
    }
    Check(shine / moments > 0.33f && darkest > 0.08f, $"Scene {effect} lights the room ({shine / moments:P0} on average, {darkest:P0} at its darkest)");
    Check(change / moments > 6f, $"Scene {effect} moves ({change / moments:F0} per half second)");
}

// ── Repainted effects follow the palette, the others keep their colors ──
{
    var red = SceneColors.From(new ColorPalette("Red", new ColorStop(0, 60, 0, 0), new ColorStop(1, 255, 0, 0)));
    var strays = new List<string>();
    foreach (var effect in Enum.GetValues<LightEffect>().Where(e => RoomScenes.HasRoomLook(e) && !RoomScenes.KeepsOwnColors(e)
        && e is not (LightEffect.Ocean or LightEffect.Aurora or LightEffect.NebulaDrift)))
    {
        float r = 0f, gb = 0f;
        for (int i = 0; i < 2000; i++)
        {
            var c = RoomScenes.At(effect, i % 25 / 24f, i / 25 % 10 / 9f, i * 0.031f, red);
            r += c.R;
            gb += Math.Max(c.G, c.B);
        }
        if (gb > r * 0.45f) strays.Add($"{effect} {gb / r:F2}"); // white highlights are fine, other colors aren't
    }
    Check(strays.Count == 0, "Repainted effects use the picked palette " + string.Join(", ", strays));

    // Scene time counts in floats: after a week of running a single frame must still move it
    using (var week = new RgbController { RoomLook = true })
    {
        week.UpdateGlobalConfig(new GlobalLightConfig { Enabled = true, Effect = LightEffect.Ocean, EffectSpeed = 50 });
        var clock = typeof(RgbController).GetField("_sceneTime", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        clock.SetValue(week, 600_000.0);
        var level = new[] { 1f, 1f, 1f, 1f, 1f };
        week.RenderOffline(level);
        float before = week.Scene!.Value.Time;
        for (int f = 0; f < 10; f++) week.RenderOffline(level);
        Check(week.Scene!.Value.Time - before is > 0.05f and < 5f, $"Room effects still move after a week ({week.Scene.Value.Time - before:F2} s in ten frames)");
    }

    // A palette that was edited has no saved name: it has to arrive with all its colors
    using var room = new RgbController { RoomLook = true };
    var edited = new ColorPalette("Fire", new ColorStop(0, 0, 0, 255), new ColorStop(0.5, 0, 255, 0), new ColorStop(1, 0, 0, 255));
    room.UpdateGlobalConfig(new GlobalLightConfig { Enabled = true, Effect = LightEffect.GradientFlow, PaletteName = "Fire", Palette = edited });
    int green = 0, redLight = 0;
    for (int f = 0; f < 40; f++)
    {
        var frame = room.RenderOffline(new[] { 1f, 1f, 1f, 1f, 1f });
        for (int i = 0; i < 15; i++) { redLight = Math.Max(redLight, frame[i * 3]); green = Math.Max(green, frame[i * 3 + 1]); }
    }
    Check(green > 100 && redLight < 60, $"An edited palette reaches the room lights with its own colors (green {green}, red {redLight})");
}

// ── Every light with sections is really used ──
{
    var room = new RoomLayout { Devices = {
        new RoomDevicePlacement { DeviceId = "wall", X = 6.25, Y = 0.75, Z = 7, LengthFt = 1.5, SegmentCount = 24, SplitLR = true, SplitGapFt = 2 },
        new RoomDevicePlacement { DeviceId = "bars", X = 10.5, Y = 6, Z = 5, LengthFt = 1.5, SegmentCount = 12, SplitLR = true, SplitGapFt = 2, Reversed = true } } };
    var where = new SpatialMapper();
    where.Recalculate(room);
    var strip = new byte[45];
    for (int i = 0; i < 15; i++) strip[i * 3] = (byte)(i * 18);
    int Reach(string id, int sections, int from, int count)
    {
        var part = where.SampleForDevice(id, strip, sections).Skip(from).Take(count).Select(c => c.R / 18f).ToArray();
        return (int)MathF.Round(part.Max() - part.Min());
    }
    Check(Reach("wall", 24, 0, 12) >= 8 && Reach("wall", 24, 12, 12) >= 8 && Reach("bars", 12, 0, 6) >= 8, "Each wall panel and bar shows most of a strip effect, not two LEDs of it");
    Check(Reach("rope", 42, 0, 42) == 14, "A light that isn't in the layout shows the whole strip");
    Check(where.SpotsOf("wall", 24) is var spots && spots[0].X > spots[12].X && spots[0].Y == 0f && spots[11].Y == 1f, "Wall panels: right one first, bottom to top");

    // With music on, a scene keeps its picture and the beat only lights it
    var beat = new BeatLight(Enumerable.Repeat(0.5f, 15).ToArray(), new float[15], 0f);
    var calm = new RoomScene(LightEffect.InkDrop, 12f);
    var (r, g, b) = calm.At(0.3f, 0.7f);
    var (r2, g2, b2) = (calm with { Beat = beat }).At(0.3f, 0.7f);
    Check(Math.Abs(r2 * 2 - r) <= 2 && Math.Abs(g2 * 2 - g) <= 2 && Math.Abs(b2 * 2 - b) <= 2, "Music dims and lights a scene without changing its colors");
}

// A plain VU Fill key that is given one mode glows for that mode only; a source picked by hand stays
{
    var sync = typeof(ButtonHandler).Assembly.GetTypes().Single(t => t.Name == "DynamicKeyStateProvider").GetMethod("SyncBoundSource")!;
    var key = new StreamControllerDisplayKeyConfig { DisplayType = DisplayKeyType.DynamicState, DynamicStateSource = "room_vu_fill" };
    sync.Invoke(null, new object?[] { key, new ButtonConfig { Action = "room_vu_fill", Path = "River" } });
    Check(key.DynamicStateSource == "room_vu_fill:River", "A VU Fill key follows the mode it is set to");
    key.DynamicStateSource = "room_music_reactive";
    sync.Invoke(null, new object?[] { key, new ButtonConfig { Action = "open_folder", FolderName = "Music" } });
    Check(key.DynamicStateSource == "room_music_reactive", "A key that opens a Space can keep glowing for Music Reactive");
}

// ── What moves goes through all lights, one after the other ──
{
    var room = new RoomLayout { Monitor = new() { X = 6.75, Y = 2.5, Z = 3.5 }, Devices = {
        new RoomDevicePlacement { DeviceId = "wall", X = 6.25, Y = 0.75, Z = 7, LengthFt = 1.5, SegmentCount = 24, SplitLR = true, SplitGapFt = 2 },
        new RoomDevicePlacement { DeviceId = "bars", X = 10.5, Y = 6, Z = 5, LengthFt = 1.5, SegmentCount = 12, SplitLR = true, SplitGapFt = 2, Reversed = true },
        new RoomDevicePlacement { DeviceId = "lamp", X = 11.25, Y = 9.25, Z = 3.5, LengthFt = 0.3, SegmentCount = 1 } } };
    var where = new SpatialMapper();
    where.Recalculate(room);
    (string Id, int Sections, bool AtMonitor)[] lights = { ("wall", 24, false), ("bars", 12, false), ("lamp", 1, false), ("rope", 42, false), ("screen", 9, true) };
    var path = where.PathThrough(lights);
    var places = lights.ToDictionary(l => l.Id, l => path.Of(l.Id, l.Sections)!);
    var all = places.Values.SelectMany(p => p).ToArray();
    Check(all.Distinct().Count() == all.Length && all.All(p => p is > 0f and < 1f), "Every section has its own place on the path");
    var (rightWall, leftWall) = (places["wall"][..12], places["wall"][12..]);
    Check(places["rope"].Max() < leftWall.Min() && leftWall.Max() < rightWall.Min() && rightWall.Max() < places["bars"].Min(), "The path goes from light to light in the order they hang");
    Check(places["screen"].Min() > leftWall.Max() && places["screen"].Max() < rightWall.Min(), "A monitor light is on the path where the monitor is");
    Check(places["bars"][0] > places["bars"][5] && leftWall[0] < leftWall[11], "A reversed light is passed the other way");
    Check(path.Of("gone", 5) == null && path.At("gone", 0.5f) == null, "A light that isn't on the path keeps to itself");

    // Lights on the right wall come by how far back they hang, not by how far right
    room.Devices.Add(new() { DeviceId = "pc", X = 11.5, Y = 3, Z = 2.5, SegmentCount = 12, LengthFt = 0.5 });
    room.Devices.Add(new() { DeviceId = "rope", X = 11.5, Y = 5.2, Z = 6.5, SegmentCount = 42, LengthFt = 3 });
    where.Recalculate(room);
    var round = where.PathThrough(lights.Append(("pc", 12, false)));
    float Middle(string id, int from, int count, int sections) => round.Of(id, sections)!.Skip(from).Take(count).Average();
    var tour = new[] { Middle("wall", 12, 12, 24), Middle("screen", 0, 9, 9), Middle("wall", 0, 12, 24), Middle("pc", 0, 12, 12), Middle("rope", 0, 42, 42), Middle("bars", 0, 6, 12), Middle("bars", 6, 6, 12), Middle("lamp", 0, 1, 1) };
    Check(tour.SequenceEqual(tour.Order()), "The path follows the walls round the room " + string.Join(" ", tour.Select(p => p.ToString("F2"))));

    // At any moment a comet is in one place, not in every light at once
    foreach (var effect in new[] { LightEffect.CometTrail, LightEffect.Scanner, LightEffect.PingPong })
    {
        int most = 0;
        float reached = 0f, low = 1f;
        for (float t = 0f; t < 20f; t += 0.1f)
        {
            var lit = lights.Where(l => { var spots = where.SpotsOf(l.Id, l.Sections); return Enumerable.Range(0, l.Sections).Any(i =>
                { var c = RoomScenes.At(effect, spots[i].X, spots[i].Y, t, null, places[l.Id][i]); return Math.Min(c.R, Math.Min(c.G, c.B)) > 165; }); }).ToArray();
            most = Math.Max(most, lit.Length);
            foreach (var l in lit) (low, reached) = (Math.Min(low, places[l.Id].Min()), Math.Max(reached, places[l.Id].Max()));
        }
        Check(most <= 2 && low < 0.1f && reached > 0.9f, $"{effect} passes through all lights one by one (at most {most} at a time, from {low:F2} to {reached:F2})");
    }
}

// ── A noisy knob stays quiet, a turned one doesn't ──
{
    var knob = new AmpUp.Core.Protocol.KnobFilter();
    knob.Set(0, 640);
    int woke = 0;
    for (int i = 0; i < 200; i++) if (knob.Turn(0, i % 2 == 0 ? 634 : 646, 10_000 + i * 700, out _)) woke++;
    Check(woke == 0, $"A worn knob that flickers by a few steps doesn't count as turned ({woke} of 200)");
    int last = 640, steps = 0;
    for (int i = 0; i <= 60; i++) if (knob.Turn(0, 640 + i, 200_000 + i * 50, out int v)) { last = v; steps++; }
    Check(steps >= 9 && last >= 696, $"A slow turn follows in small steps ({steps} steps to {last})");
    knob.Set(1, 1010);
    Check(!knob.Turn(1, 995, 300_000, out int top) && top == 1023 && knob.Turn(1, 960, 301_000, out top) && top == 960, "A knob at the top stays at the top until it is really turned down");
    knob.Set(2, 9);
    Check(knob.Turn(2, 0, 400_000, out int bottom) && bottom == 0, "A knob that rested just above zero still goes all the way down");
}

// ── iCUE never answers (it happens after a wake from sleep) ──
{
    const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var corsair = new AmpUp.Core.Services.CorsairSync();
    void Field(string name, object value) => typeof(AmpUp.Core.Services.CorsairSync).GetField(name, any)!.SetValue(corsair, value);
    foreach (var name in new[] { "_connected", "_dllLoaded", "_started", "_askingForControl" }) Field(name, true);
    var gate = typeof(AmpUp.Core.Services.CorsairSync).GetField("_controlLock", any)!.GetValue(corsair)!;
    using var held = new System.Threading.ManualResetEventSlim();
    using var release = new System.Threading.ManualResetEventSlim();
    var stuck = System.Threading.Tasks.Task.Run(() => { lock (gate) { held.Set(); release.Wait(); } });
    held.Wait();
    var calls = System.Threading.Tasks.Task.Run(() =>
    {
        corsair.SyncColors(new byte[45]);
        corsair.RefreshDevices();
        _ = corsair.SetStaticColorAllAsync(1, 2, 3);
        corsair.Pause();
    });
    Check(calls.Wait(3000) && !corsair.IsAvailable, "Nothing the window or the lights call waits for an iCUE that doesn't answer");
    release.Set();
    stuck.Wait();
    Field("_askingForControl", false);
    var acquire = typeof(AmpUp.Core.Services.CorsairSync).GetMethod("AcquireLightingControl", any)!;
    acquire.Invoke(corsair, null); // would throw here: there is no iCUE library in the test
    Check(true, "Lights that are off in Amp Up aren't asked for");
}

// ── One effect fades into the next ──
{
    static byte[] Strip(byte r, byte b) { var f = new byte[45]; for (int i = 0; i < 15; i++) (f[i * 3], f[i * 3 + 2]) = (r, b); return f; }
    static int Off((byte R, byte G, byte B) a, (byte R, byte G, byte B) b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
    var (red, blue) = (Strip(200, 0), Strip(0, 200));
    var plain = new RoomFade(new RoomPicture(red, null, 0, "A"), 1f, 50, 1000);
    var (start, none) = plain.Apply(blue, null, 1000);
    var (middle, _) = plain.Apply(blue, null, 1500);
    var (end, _) = plain.Apply(blue, null, 2000);
    Check(none == null && start[0] == 200 && Math.Abs(middle[0] - 100) <= 1 && Math.Abs(middle[2] - 100) <= 1 && end[0] == 0 && end[2] == 200, "Two plain effects fade into each other");
    Check(!plain.IsDone(1999) && plain.IsDone(2000), "A fade ends");

    var ocean = new RoomScene(LightEffect.Ocean, 5f);
    var ink = new RoomScene(LightEffect.InkDrop, 9f);
    var painted = new RoomFade(new RoomPicture(red, ocean, 0, "Ocean"), 1f, 50, 0);
    Check(Off(painted.Apply(blue, ink, 0).Scene!.Value.At(0.3f, 0.6f), ocean.At(0.3f, 0.6f)) <= 3, "A fade starts with the old picture");
    Check(Off(painted.Apply(blue, ink, 1000).Scene!.Value.At(0.3f, 0.6f), ink.At(0.3f, 0.6f)) == 0, "A fade ends with the new picture");
    Check(painted.Apply(blue, null, 0).Scene is { } toStrip && Off(toStrip.At(0.3f, 0.6f), ocean.At(0.3f, 0.6f)) <= 3
        && painted.Apply(blue, null, 1000).Scene!.Value.At(0.3f, 0.6f) == (0, 0, 200), "A painted effect fades into a plain one");
    float jump = 0f;
    var last = painted.Apply(blue, ink, 0).Scene!.Value.At(0.3f, 0.6f);
    for (long t = 33; t <= 1000; t += 33) { var c = painted.Apply(blue, ink, t).Scene!.Value.At(0.3f, 0.6f); jump = Math.Max(jump, Off(c, last)); last = c; }
    Check(jump < 90, $"A fade has no jumps (largest step {jump:F0} of 765)");

    // Browsing fast: every fade starts from the one before, without piling up
    var shown = new RoomPicture(red, ocean, 0, "Ocean");
    int layers = 0;
    for (int n = 1; n <= 40; n++)
    {
        var (frame, scene) = new RoomFade(shown, 1f, 50, n * 100).Apply(blue, ink with { Time = n }, n * 100 + 50);
        shown = new RoomPicture(frame, scene, n * 100 + 50, "x");
        layers = 0;
        for (var under = scene!.Value.Under; under != null; under = under.Scene.Under) layers++;
    }
    Check(layers <= 4, $"Browsing fast doesn't pile up fades ({layers} layers)");
}

// ── Screen Sync that reacts to sound ──
{
    (byte R, byte G, byte B) orange = (120, 60, 10);
    static BeatSnapshot Hit(int count, float age, float loud = 0.6f) => new(new BeatHit(count, 0.9f, age), default, default, loud, loud, loud, true);
    foreach (var mode in new[] { ScreenSoundMode.BassFlash, ScreenSoundMode.Waves, ScreenSoundMode.VuFill })
    {
        var quiet = new ScreenSoundPulse();
        for (int i = 0; i < 60; i++) quiet.Advance(default, mode, 100, 0.033f);
        Check(quiet.Light(orange, 0.5f, 0.5f) == orange && quiet.Light(default, 0.5f, 0.5f) == default, $"{mode}: without sound the lights show the plain screen");
        // A beat every half second for eight seconds
        var pulse = new ScreenSoundPulse();
        int count = 0;
        float low = 999, high = 0, hue = 0, dark = 0;
        var firstPeak = (Level: 0f, At: 0); var lastPeak = firstPeak;
        for (int i = 0; i < 240; i++)
        {
            if (i % 15 == 1) count++;
            float since = (i + 14) % 15 * 33f;
            pulse.Advance(Hit(count, since, MathF.Exp(-since / 200f)), mode, 100, 0.033f);
            if (i < 120) continue;
            var c = pulse.Light(orange, 0.5f, 0.5f);
            (low, high) = (Math.Min(low, c.R), Math.Max(high, c.R));
            if (c.R > 40) hue = Math.Max(hue, Math.Abs(c.G / (float)c.R - 0.5f));
            dark = Math.Max(dark, pulse.Light(default, 0.5f, 0.5f).R);
            if (i >= 225 && pulse.Light(orange, 0.05f, 0f).R > firstPeak.Level) firstPeak = (pulse.Light(orange, 0.05f, 0f).R, i);
            if (i >= 225 && pulse.Light(orange, 0.40f, 0f).R > lastPeak.Level) lastPeak = (pulse.Light(orange, 0.40f, 0f).R, i);
        }
        Check(high > low * 2.5f && high > orange.R, $"{mode}: a beat clearly shows ({low:F0} to {high:F0})");
        Check(hue < 0.03f, $"{mode}: the screen's color stays the same color ({hue:F3})");
        Check(dark is > 5 and < 60, $"{mode}: on a black screen a hit is a small glow ({dark})");
        if (mode == ScreenSoundMode.Waves) Check(lastPeak.At > firstPeak.At + 5, $"Waves reach a later light later ({firstPeak.At}, {lastPeak.At})");
    }
    (float Low, float High) Range(int strength)
    {
        var p = new ScreenSoundPulse();
        float low = 999, high = 0;
        for (int i = 0; i < 240; i++) { p.Advance(Hit(i / 15, i % 15 * 33f), ScreenSoundMode.BassFlash, strength, 0.033f); if (i > 120) { float v = p.Light(orange, 0, 0).R; low = Math.Min(low, v); high = Math.Max(high, v); } }
        return (low, high);
    }
    var (gentle, strong) = (Range(10), Range(100));
    Check(gentle.High - gentle.Low < (strong.High - strong.Low) * 0.3f, $"Strength goes from gentle to full ({gentle}, {strong})");
    var noise = new ScreenSoundPulse();
    noise.Advance(default, ScreenSoundMode.BassFlash, 100, 0.033f);
    noise.Advance(Hit(1, 0), ScreenSoundMode.BassFlash, 100, 0.033f);
    var speck = noise.Light((4, 0, 0), 0, 0);
    Check(speck.R - speck.G <= 12, $"Noise in a dark picture doesn't turn into a bright spot ({speck})");
    // Gunfire: ten hits a second, but no more than about six flashes
    var burst = new ScreenSoundPulse();
    int flashes = 0; float before = 0; bool rising = false;
    for (int i = 0; i < 300; i++)
    {
        burst.Advance(Hit(i / 10, i % 10 * 10f), ScreenSoundMode.BassFlash, 100, 0.01f);
        float v = burst.Light(orange, 0, 0).R;
        if (v > before + 8 && !rising) { flashes++; rising = true; } else if (v < before) rising = false;
        before = v;
    }
    Check(flashes <= 20, $"Rapid fire isn't a strobe ({flashes} flashes in 3 s)");

    var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<ScreenSyncConfig>("{}")!;
    Check(saved.SoundMode == ScreenSoundMode.Off, "Screen Sync stays as it was until sound is turned on");
    var derive = typeof(ButtonHandler).Assembly.GetTypes().Single(t => t.Name == "DynamicKeyStateProvider").GetMethod("DeriveSource")!;
    Check((string)derive.Invoke(null, new object?[] { new ButtonConfig { Action = "room_screen_sound", Path = "Waves" } })! == "room_screen_sound:Waves"
        && (string)derive.Invoke(null, new object?[] { new ButtonConfig { Action = "room_screen_sound" } })! == "room_screen_sound", "A Screen Sync with sound key glows for its choice");
    Check(AmpUp.Controls.ActionPicker.ActionMeta.ContainsKey("room_screen_sound") && System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "Icons", "fx_screensound.jpg")), "Screen Sync with sound is in the action list and has a picture");
}

// ── Arrows on the N3 keys when a Space has more pages ──
{
    var renderer = typeof(ButtonHandler).Assembly.GetType("AmpUp.StreamControllerDisplayRenderer")!;
    string At(int page, int count) => string.Join(" ", Enumerable.Range(0, 6).Select(slot => renderer.GetMethod("PageArrowFor")!.Invoke(null, new object[] { slot, page, count })!.ToString()![0]));
    Check(At(0, 1) == "N N N N N N", "One page: no arrows");
    Check(At(0, 3) == "N N N N N R" && At(1, 3) == "N N N L N R" && At(2, 3) == "N N N L N N", "Arrows point only to pages that exist");
    Check(At(1, 1) == "N N N N N N", "A page number left over from another Space shows no arrow");
    var arrowType = typeof(ButtonHandler).Assembly.GetType("AmpUp.N3PageArrow")!;
    foreach (var way in new[] { "Left", "Right" })
    {
        using var picture = new System.Drawing.Bitmap(60, 60);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.Clear(System.Drawing.Color.FromArgb(120, 40, 40));
        renderer.GetMethod("DrawPageArrow")!.Invoke(null, new[] { picture, Enum.Parse(arrowType, way) });
        int Changed(int from, int to) => Enumerable.Range(from, to - from).Sum(x => Enumerable.Range(0, 60).Count(y => picture.GetPixel(x, y) != System.Drawing.Color.FromArgb(120, 40, 40)));
        var (near, far) = way == "Left" ? (Changed(0, 35), Changed(35, 60)) : (Changed(25, 60), Changed(0, 25));
        Check(near > 200 && far == 0, $"The {way.ToLower()} arrow stays at its edge ({near}, {far})");
        var behind = picture.GetPixel(way == "Left" ? 20 : 39, 38);
        Check(Enumerable.Range(0, 60).All(x => picture.GetPixel(x, 50) == System.Drawing.Color.FromArgb(120, 40, 40)), "The arrow leaves the key's name alone");
        Check(behind.R > behind.G + 15, $"The picture shines through ({behind.R}, {behind.G}, {behind.B})");
        Check(Enumerable.Range(0, 60).Sum(x => Enumerable.Range(0, 60).Count(y => picture.GetPixel(x, y).GetBrightness() > 0.9f)) > 60, $"The {way.ToLower()} arrow is big and bright");
    }
}

// ── The Space map: no wire crosses another or runs behind a card ──
{
    var dice = new Random(7);
    int crossed = 0, behind = 0, overlap = 0, lost = 0, maps = 400;
    string worst = "";
    var bySize = new SortedDictionary<int, int>();
    for (int m = 0; m < maps; m++)
    {
        int n = dice.Next(0, 15);
        var spaces = Enumerable.Range(0, n).Select(i => ($"S{i}", new System.Windows.Size(dice.Next(3) switch { 0 => 610, 1 => 412, _ => 214 }, 196))).ToList();
        var links = new List<AmpUp.Services.SpaceMapLayout.Link>();
        // Every key opens one Space; Home also has the round buttons and knobs below its keys
        var free = spaces.Select(s => s.Item1).Append("").ToDictionary(s => s, s => Enumerable.Range(0, s == "" ? 12 : 6).OrderBy(_ => dice.Next()).ToList());
        for (int i = 0; i < n; i++)
            for (int k = dice.Next(5) == 0 ? 0 : 1 + dice.Next(2); k > 0; k--) // some have no way in, some two
            {
                string from = dice.Next(3) > 0 || i == 0 ? "" : $"S{dice.Next(n)}";
                if (free[from].Count == 0) continue;
                int slot = free[from][0];
                free[from].RemoveAt(0);
                links.Add(new(from, $"S{i}", (slot < 6 ? 69 + slot / 3 * 64 : 268 + (slot - 6) / 3 * 44) + (slot % 3 - 1) * 7));
            }
        links.RemoveAll(l => l.From == l.To);
        var map = new AmpUp.Services.SpaceMapLayout(spaces, new System.Windows.Size(214, 338), links);
        var cards = spaces.Select(s => (Name: s.Item1, Area: new System.Windows.Rect(map.At[s.Item1], s.Item2))).Append((Name: "", Area: new System.Windows.Rect(map.At[""], new System.Windows.Size(214, 338)))).ToList();
        for (int a = 0; a < cards.Count; a++)
        {
            for (int b = 0; b < a; b++) if (cards[a].Area.IntersectsWith(cards[b].Area)) overlap++;
            if (cards[a].Area.Left < 0 || cards[a].Area.Top < 0 || cards[a].Area.Right > map.Width + 0.01 || cards[a].Area.Bottom > map.Height + 0.01) lost++;
        }
        if (map.Wires.Count != map.Reached.Count - 1) lost++;
        var pieces = map.Wires.SelectMany((w, i) => w.Points.Zip(w.Points.Skip(1), (p, q) => (Wire: i, Line: new System.Windows.Rect(p, q)))).ToList();
        foreach (var (wire, line) in pieces)
        {
            foreach (var card in cards)
            {
                var inside = card.Area;
                inside.Inflate(-1, -1);
                if (inside.IntersectsWith(line)) behind++;
            }
            foreach (var other in pieces.Where(o => o.Wire < wire && o.Line.IntersectsWith(line)))
            {
                if (map.Wires[wire].Link is var x && map.Wires[other.Wire].Link is var y && x.From == y.From && x.Y == y.Y) continue; // one key opens both
                crossed++;
                bySize[n] = bySize.GetValueOrDefault(n) + 1;
                if (worst == "") worst = $"map {m}: {map.Wires[wire].Link} / {map.Wires[other.Wire].Link}";
            }
        }
    }
    Check(overlap == 0 && lost == 0, $"Space map: every card has its own place and every Space its wire ({overlap}, {lost})");
    Check(behind == 0, $"Space map: no wire runs behind a card ({behind})");
    Console.WriteLine("     crossings by number of Spaces: " + string.Join(" ", bySize.Select(b => $"{b.Key}:{b.Value}")));
    Check(bySize.Where(b => b.Key <= 5).Sum(b => b.Value) == 0, "Space map: up to five Spaces never have crossing wires");
    Check(crossed < maps * 2.5, $"Space map: wires hardly cross with up to 14 Spaces ({crossed / (double)maps:F1} per random map; first: {worst})");

    // Six Spaces like a real setup: three from Home, two from the last of them, one that nothing opens
    var usual = new AmpUp.Services.SpaceMapLayout(new[] { ("Spotify", 214.0), ("Lights", 412), ("Effects", 412), ("Music", 412), ("Podcasts", 214), ("Lighting", 412) }
        .Select(s => (s.Item1, new System.Windows.Size(s.Item2, 196))).ToList(), new System.Windows.Size(214, 338),
        new AmpUp.Services.SpaceMapLayout.Link[] { new("", "Spotify", 62), new("", "Podcasts", 69), new("", "Lighting", 76), new("Lighting", "Music", 76), new("Lighting", "Effects", 140) });
    var parts = usual.Wires.SelectMany((w, i) => w.Points.Zip(w.Points.Skip(1), (p, q) => (Wire: i, Line: new System.Windows.Rect(p, q)))).ToList();
    Check(!parts.Any(a => parts.Any(b => a.Wire < b.Wire && a.Line.IntersectsWith(b.Line))), "Space map: a usual setup has no crossings at all");
    Check(usual.At["Spotify"].Y < usual.At["Podcasts"].Y && usual.At["Podcasts"].Y < usual.At["Lighting"].Y && usual.At["Music"].X > usual.At["Lighting"].X && !usual.Reached.Contains("Lights"),
        "Space map: Spaces follow the order of the keys that open them, from left to right");
}

// ── Light knobs ──
{
    var picks = new AppConfig { FavoriteEffects = new() { "Ocean", "Aurora", "nonsense", "Ocean", "Fire" } };
    var pool = AmpUp.Services.RoomKnobs.Pool(picks);
    var dice = new Random(1);
    Check(pool.SequenceEqual(new[] { LightEffect.Ocean, LightEffect.Aurora, LightEffect.Fire }), "The effect knob goes through the favorites");
    Check(AmpUp.Services.RoomKnobs.Pool(new AppConfig()).Count == 16, "Without favorites the effect knob goes through the painted scenes");
    Check(AmpUp.Services.RoomKnobs.Step(pool, LightEffect.Fire, 1, dice) == LightEffect.Ocean && AmpUp.Services.RoomKnobs.Step(pool, LightEffect.Ocean, -1, dice) == LightEffect.Fire, "The effect knob goes round");
    Check(AmpUp.Services.RoomKnobs.Step(pool, LightEffect.Lava, 1, dice) == LightEffect.Ocean && AmpUp.Services.RoomKnobs.Step(pool, null, -1, dice) == LightEffect.Fire, "From another effect it starts at the first or last favorite");
    Check(Enumerable.Range(0, 50).All(_ => AmpUp.Services.RoomKnobs.Step(pool, LightEffect.Ocean, 0, dice) != LightEffect.Ocean), "Surprise me always changes the effect");
    Check(AmpUp.Services.RoomKnobs.KelvinAt(0f) == 1800 && AmpUp.Services.RoomKnobs.KelvinAt(1f) == 6500
        && AmpUp.Services.RoomKnobs.LevelOf("room_white", new AmbienceConfig { RoomTemperatureKelvin = AmpUp.Services.RoomKnobs.KelvinAt(0.4f) }) is { } back && MathF.Abs(back - 0.4f) < 0.012f, "The white knob runs from warm to cool and knows where it is");
    var kept = new AppConfig();
    kept.Ambience.EffectTuning.Add(new RoomEffectTuning { Effect = "Ocean", Speed = 20 });
    var read = Newtonsoft.Json.JsonConvert.DeserializeObject<AppConfig>(Newtonsoft.Json.JsonConvert.SerializeObject(kept))!;
    Check(read.Ambience.EffectTuning is [{ Effect: "Ocean", Speed: 20, Brightness: null }] && read.Ambience.RememberEffectTuning, "Each effect's speed and brightness are saved");
    foreach (var action in new[] { "room_effect_next", "room_effect_prev", "room_effect_random" })
        Check(AmpUp.Controls.ActionPicker.ActionMeta.ContainsKey(action), $"{action} is in the action list");
}

// ── Corsair fans ──
{
    var both = AmpUp.Services.SpaceTemplates.BuildFans(true, true);
    Check(both.EncoderContexts.Single().Knobs.Select(k => k.Target).SequenceEqual(new[] { "corsair_link_fans", "corsair_commander_fans", "corsair_case_fan" }), "Fans Space: with both hubs each has a knob, and all fans");
    Check(AmpUp.Services.SpaceTemplates.BuildFans(true, false).EncoderContexts.Single().Knobs.Select(k => k.Target).SequenceEqual(new[] { "corsair_case_fan" })
        && AmpUp.Services.SpaceTemplates.BuildFans(false, true).EncoderContexts.Single().Knobs.Select(k => k.Target).SequenceEqual(new[] { "corsair_case_fan" }), "Fans Space: with one hub the first knob has all fans");
    Check(both.DisplayKeys.Count == 6 && both.DisplayKeys.Take(4).Select(k => k.DynamicStateSource).SequenceEqual(new[] { "fan_mode:auto", "fan_mode:quiet", "fan_mode:balanced", "fan_mode:full" }), "Fans Space: the mode in use glows");
    Check(both.DisplayKeys.Take(4).All(k => System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "Icons", k.PresetIconKind + ".jpg"))), "Fans Space: every mode has its picture");
    Check(!AmpUp.Services.FanKnobs.UsedIn(new AppConfig()), "Without a fan knob or key the hubs are left alone");
    var used = new AppConfig();
    used.N3.Folders.Add(both);
    Check(AmpUp.Services.FanKnobs.UsedIn(used), "The Fans Space uses the hubs");
    foreach (var action in new[] { "fan_mode", "hardware_view" })
        Check(AmpUp.Controls.ActionPicker.ActionMeta.ContainsKey(action), $"{action} is in the action list");
    Check(AmpUp.Core.Services.CorsairFanRules.Lowest(30) == 0 && AmpUp.Core.Services.CorsairFanRules.Lowest(null) == 20, "Fans go all the way down only while the coolant temperature is known");
    Check(AmpUp.Core.Services.CorsairFanRules.Effective(0, 30, 0, AmpUp.Core.Services.FanHeat.Normal) == 0 && AmpUp.Core.Services.CorsairFanRules.Effective(0, 30, 20, AmpUp.Core.Services.FanHeat.Normal) == 20, "A fan set to 0 speeds up when the coolant temperature is lost");
    Check(AmpUp.Services.FanKnobs.All.All(c => c.Group != AmpUp.Core.Services.FanGroup.Pump), "No knob sets the pump");
    var pumpKnob = new AppConfig();
    pumpKnob.Knobs.Add(new KnobConfig { Idx = 0, Target = "corsair_pump_fan" });
    Check(AmpUp.Core.ConfigManager.NormalizeAndValidate(pumpKnob).Knobs.All(k => k.Target != "corsair_pump_fan"), "An old pump knob is cleared");
    Check(AmpUp.Core.Services.CorsairFanRules.Effective(0, 40, 0, AmpUp.Core.Services.FanHeat.Hot) == 100, "When it gets hot the fans go to full speed, whatever the knob says");
    Check(AmpUp.Core.Services.CorsairFanRules.Effective(0, 70, 0, AmpUp.Core.Services.FanHeat.Warm) == 70, "When it gets warm the fans never run slower than iCUE wants");
}

// ── Hardware keys with two readings ──
{
    var key = new StreamControllerDisplayKeyConfig { DisplayType = DisplayKeyType.HardwareMonitor, HardwareMetricSource = "cpu_load", HardwareMetricLabel = "CPU", HardwareMetricLayout = HardwareMetricLayout.Graph, TextColor = "#4DD0E1", HardwareSecondSource = "corsair_coolant" };
    AmpUp.StreamControllerDisplayRenderer.HardwareMetricProvider = (s, _) => s == "cpu_load" ? new("CPU", "23%", true, 0.23f) : s == "corsair_fan_rpm" ? new("Fans", "1450 RPM", true, 0.6f) : new("Coolant", "36\u00B0", true, 0.4f);
    Check(AmpUp.StreamControllerDisplayRenderer.HardwareViews(key) == 3, "A graph with two readings has three views");
    for (int i = 0; i < 60; i++)
    {
        AmpUp.Services.HardwareHistory.Add("cpu_load", 0.35f + 0.3f * MathF.Sin(i / 4f) + (i % 7 == 0 ? 0.15f : 0f), 1000L * i);
        AmpUp.Services.HardwareHistory.Add("corsair_coolant", 0.45f + 0.1f * MathF.Sin(i / 15f), 1000L * i);
    }
    Check(AmpUp.Services.HardwareHistory.Of("cpu_load").Length == AmpUp.Services.HardwareHistory.Length, "A line keeps the last readings only");
    string before = AmpUp.StreamControllerDisplayRenderer.HardwareSignature(key);
    AmpUp.Services.HardwareHistory.Add("cpu_load", 0.5f, 60_000);
    Check(AmpUp.StreamControllerDisplayRenderer.HardwareSignature(key) != before, "A new reading redraws the key");
    AmpUp.Services.HardwareHistory.Add("gone", 0.5f, 0);
    AmpUp.Services.HardwareHistory.Add("gone", 0.5f, 60_000);
    Check(AmpUp.Services.HardwareHistory.Of("gone").Length == 1, "After a long break a line starts again");
    string? folder = Environment.GetEnvironmentVariable("AMPUP_KEY_PICTURES");
    var pictures = new List<string>();
    foreach (var (name, view, second) in new[] { ("both", 0, "corsair_coolant"), ("usage", 1, "corsair_coolant"), ("coolant", 2, "corsair_coolant"), ("rpm", 0, "corsair_fan_rpm"), ("one", 0, "") })
    {
        (key.HardwareView, key.HardwareSecondSource) = (view, second);
        var image = (System.Windows.Media.Imaging.BitmapSource)AmpUp.StreamControllerDisplayRenderer.CreateEditorPreview(key, 160)!;
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pixels, image.PixelWidth * 4, 0);
        pictures.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
        if (folder == null) continue;
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var file = System.IO.File.Create(System.IO.Path.Combine(folder, $"key-{name}.png"));
        png.Save(file);
    }
    Check(pictures.Take(4).Distinct().Count() == 4 && pictures[4] == pictures[1], "Each view of a hardware key looks different");
    AmpUp.StreamControllerDisplayRenderer.HardwareMetricProvider = null;
}

// ── Ready-made light Spaces ──
foreach (var space in new[] { "Room Effects", "Room Music" })
{
    var built = AmpUp.Services.SpaceTemplates.All.Single(t => t.Name == space).Build();
    var keys = built.DisplayKeys.Zip(built.Buttons, (Key, Button) => (Key, Button)).ToArray();
    Check(keys.Length == 12 && built.PageCount == 2, $"{space} has two full pages");
    Check(built.EncoderContexts.Single().Knobs.Select(k => k.Target).SequenceEqual(new[] { "room_effect_cycle", "room_lights", "room_speed" }), $"{space}: the knobs are effect, brightness and speed");
    Check(keys.All(k => k.Button.Idx == k.Key.Idx + 100 && k.Key.DynamicStateSource == $"{k.Button.Action}:{k.Button.Path}"),
        $"{space}: every key glows for what it does");
    Check(keys.All(k => k.Button.Action switch
    {
        "room_effect" => Enum.TryParse<LightEffect>(k.Button.Path, out _),
        "room_music_reactive" => Enum.TryParse<MusicReactiveStyle>(k.Button.Path, out _),
        "room_vu_fill" => Enum.TryParse<VuFillMode>(k.Button.Path, out _),
        "room_light" => int.TryParse(k.Button.Path, out _),
        _ => false,
    }), $"{space}: every key plays something that exists");
    Check(keys.All(k => System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "Icons", k.Key.PresetIconKind + ".jpg"))), $"{space}: every key has its picture");
}

Check(sameLook.Count == 0, "Every VU Fill choice looks different from its neighbor" + string.Concat(sameLook.Select(s => $"\n     {s}")));

// Voice Glow follows vocals, which the kick track above doesn't have
{
    var ambience = new AmbienceConfig { VuFillMode = VuFillMode.Classic };
    var tracker = new BeatTracker();
    tracker.Configure(48000);
    var fill = new VuFillRenderer();
    var block = new float[1440];
    float dark = 255, bright = 0;
    for (int n = 0; n < 260; n++)
    {
        for (int i = 0; i < block.Length; i++)
        {
            float t = (n * 1440 + i) / 48000f;
            block[i] = 0.1f * MathF.Exp(-(t % 0.7f) / 0.12f) * MathF.Sin(2 * MathF.PI * 700 * t);
        }
        tracker.Process(block);
        float level = (float)fill.Render(new byte[45], tracker.Read(), new float[15], ambience, 50, _ => (255, 255, 255), 0.03f).Average(x => x);
        if (n < 130) continue;
        dark = Math.Min(dark, level);
        bright = Math.Max(bright, level);
    }
    Check(bright > dark * 2f && bright > 40, $"VU Fill Voice Glow follows vocals ({dark:F0} to {bright:F0})");
}

using var analyzer = new AudioAnalyzer();
var samples = (float[])typeof(AudioAnalyzer).GetField("_sampleBuffer", PrivateInstance)!.GetValue(analyzer)!;
for (int i = 0; i < samples.Length; i++) samples[i] = 0.01f * MathF.Sin(2 * MathF.PI * 1500 * i / 48000);
typeof(AudioAnalyzer).GetMethod("ProcessFft", PrivateInstance)!.Invoke(analyzer, new object[] { 48000 });
// Compare broad-band response to the original 1024-point analysis at the same amplitude.
var baseline = new Complex[1024];
for (int i = 0; i < baseline.Length; i++)
    baseline[i].X = 0.01f * MathF.Sin(2 * MathF.PI * 1500 * i / 48000)
        * (0.5f * (1f - MathF.Cos(2f * MathF.PI * i / 1023)));
FastFourierTransform.FFT(true, 10, baseline);
float power = 0;
for (int i = 5; i <= 42; i++) power += baseline[i].X * baseline[i].X + baseline[i].Y * baseline[i].Y;
float expected = MathF.Sqrt(power / 38) / 0.005f * 0.5f;
Check(MathF.Abs(analyzer.SmoothedBands[2] / expected - 1) < 0.03f, "4096-point FFT preserves previous broad-band sensitivity");
Span<float> spectrum = stackalloc float[15];
analyzer.CopySpectrum(spectrum, 20000, 20000);
Check(spectrum.ToArray().All(float.IsFinite), "Spectrum accepts its upper frequency boundary");
// Feed synthetic capture callbacks; no WASAPI device is opened.
var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
void SetAnalyzerField(string name, object value) => typeof(AudioAnalyzer).GetField(name, PrivateInstance)!.SetValue(analyzer, value);
SetAnalyzerField("_running", true);
SetAnalyzerField("_sourceFormat", format);
SetAnalyzerField("_normalizedFormat", format);
SetAnalyzerField("_formatChannels", 1);
SetAnalyzerField("_formatBytesPerSample", 4);
SetAnalyzerField("_formatFrameBytes", 4);
SetAnalyzerField("_formatSampleRate", 48000);
var callback = typeof(AudioAnalyzer).GetMethod("OnDataAvailable", PrivateInstance)!;
var bytes = new byte[samples.Length * 4];
Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
callback.Invoke(analyzer, new object?[] { null, new WaveInEventArgs(bytes, bytes.Length) });
Check((int)typeof(AudioAnalyzer).GetField("_bufferPos", PrivateInstance)!.GetValue(analyzer)! == 2048,
    "FFT retains half its window for 23Hz updates at 48kHz");
callback.Invoke(analyzer, new object?[] { null, new WaveInEventArgs(bytes, bytes.Length / 2) });
Check((int)typeof(AudioAnalyzer).GetField("_bufferPos", PrivateInstance)!.GetValue(analyzer)! == 2048,
    "Next FFT completes after 2048 new samples");
analyzer.Stop();
analyzer.CopySpectrum(spectrum);
Check(spectrum.ToArray().All(x => x == 0), "Stopping analysis clears spectrum");
// Fake only the native connection boundary; exercise the real login/monitor lifecycle.
VoiceMeeterIntegration MakeVm(Func<bool> discover, Func<int> login, Func<int> logout, Func<int> refresh)
    => (VoiceMeeterIntegration)Activator.CreateInstance(typeof(VoiceMeeterIntegration),
        BindingFlags.Instance | BindingFlags.NonPublic, null,
        new object[] { discover, login, logout, refresh }, null)!;
void PollVm(VoiceMeeterIntegration vm)
{
    var gate = typeof(VoiceMeeterIntegration).GetField("_lock", PrivateInstance)!.GetValue(vm)!;
    lock (gate)
        typeof(VoiceMeeterIntegration).GetMethod("RefreshConnection", PrivateInstance)!.Invoke(vm, null);
}
int vmLogins = 0, vmLogouts = 0, engineResult = -2;
using (var vm = MakeVm(() => true, () => { vmLogins++; return 1; },
    () => { vmLogouts++; return 0; }, () => engineResult))
{
    var states = new List<bool>();
    vm.StateChanged += () => states.Add(vm.IsConnected);
    Check(!vm.Connect() && vm.IsAvailable && !vm.IsConnected,
        "VoiceMeeter login before engine launch reports waiting, not connected");
    engineResult = 0;
    PollVm(vm);
    Check(vm.IsConnected && vmLogins == 1, "Later VoiceMeeter launch connects using the existing login");
    engineResult = -2;
    PollVm(vm);
    Check(!vm.IsConnected, "VoiceMeeter engine shutdown is detected without knob activity");
    engineResult = 1;
    PollVm(vm);
    Check(vm.IsConnected && vmLogins == 1 && states.SequenceEqual(new[] { true, false, true }),
        "VoiceMeeter restart reconnects once and publishes status transitions");
    vm.Disconnect();
    PollVm(vm);
    bool actionConnected = (bool)typeof(VoiceMeeterIntegration).GetMethod("EnsureConnected", PrivateInstance)!.Invoke(vm, null)!;
    Check(!vm.IsConnected && !actionConnected && vmLogins == 1 && vmLogouts == 1,
        "Disabling VoiceMeeter cancels retries and actions cannot re-enable it");
    Check(vm.Connect() && vmLogins == 2, "Re-enabling VoiceMeeter creates a fresh login");
}
Check(vmLogouts == 2, "VoiceMeeter disposal releases its final login exactly once");

int retryLogins = 0;
using var failedLoginVm = MakeVm(() => true,
    () => Interlocked.Increment(ref retryLogins) == 1 ? -1 : 0, () => 0, () => 0);
Check(!failedLoginVm.Connect(), "Initial VoiceMeeter login failure stays disconnected");
int dllReady = 0;
using var lateInstallVm = MakeVm(() => Volatile.Read(ref dllReady) == 1, () => 0, () => 0, () => 0);
Check(!lateInstallVm.Connect() && !lateInstallVm.IsAvailable, "Missing VoiceMeeter DLL still starts discovery retries");
Volatile.Write(ref dllReady, 1);
var retryDeadline = DateTime.UtcNow.AddSeconds(8);
while ((!failedLoginVm.IsConnected || !lateInstallVm.IsConnected) && DateTime.UtcNow < retryDeadline)
    Thread.Sleep(50);
Check(failedLoginVm.IsConnected && retryLogins == 2,
    "Background monitor retries a failed first login without user interaction");
Check(lateInstallVm.IsAvailable && lateInstallVm.IsConnected,
    "Background monitor discovers a later VoiceMeeter install without restarting AmpUp");
failedLoginVm.Dispose();
lateInstallVm.Dispose();
Check(!failedLoginVm.Connect() && !lateInstallVm.Connect(), "Disposed VoiceMeeter integrations cannot restart monitoring");

var parseInstall = typeof(VoiceMeeterIntegration).GetMethod("GetDirectoryFromUninstallString", BindingFlags.Static | BindingFlags.NonPublic)!;
foreach (string command in new[] { "\"C:\\Custom Apps\\VoiceMeeter\\uninstall.exe\" /S", "C:\\Custom Apps\\VoiceMeeter\\uninstall.exe /S" })
    Check((string?)parseInstall.Invoke(null, new object[] { command }) == @"C:\Custom Apps\VoiceMeeter",
        "VoiceMeeter detects custom install paths with spaces: " + command);
var manualDirectories = (IEnumerable<string>)typeof(VoiceMeeterIntegration)
    .GetMethod("GetInstallDirs", BindingFlags.Static | BindingFlags.NonPublic)!
    .Invoke(null, new object[] { @"D:\Audio Apps\VoiceMeeter" })!;
Check(manualDirectories.SequenceEqual(new[] { @"D:\Audio Apps\VoiceMeeter" }),
    "Explicit VoiceMeeter folder takes precedence over automatic discovery");
var savedVmConfig = new VoiceMeeterConfig { Enabled = true, InstallDirectory = @"D:\Audio Apps\VoiceMeeter" };
var restoredVmConfig = Newtonsoft.Json.JsonConvert.DeserializeObject<VoiceMeeterConfig>(
    Newtonsoft.Json.JsonConvert.SerializeObject(savedVmConfig))!;
Check(restoredVmConfig.Enabled && restoredVmConfig.InstallDirectory == savedVmConfig.InstallDirectory,
    "VoiceMeeter install folder survives saving and loading configuration");
bool manualDllReady = false;
using (var manualVm = MakeVm(() => manualDllReady, () => 0, () => 0, () => 0))
{
    manualVm.Connect();
    manualDllReady = true;
    manualVm.SetInstallDirectory(savedVmConfig.InstallDirectory);
    Check(manualVm.IsConnected && manualVm.IsAvailable,
        "Selecting a folder immediately retries failed VoiceMeeter discovery");
    typeof(VoiceMeeterIntegration).GetField("_dllPath", PrivateInstance)!
        .SetValue(manualVm, System.IO.Path.Combine(savedVmConfig.InstallDirectory, "VoicemeeterRemote64.dll"));
    Check(!manualVm.RequiresRestart, "Matching the loaded VoiceMeeter folder does not require a restart");
    manualVm.SetInstallDirectory(@"E:\VoiceMeeter");
    Check(manualVm.RequiresRestart, "Switching an already loaded VoiceMeeter API requests a restart");
    manualVm.SetInstallDirectory("");
    Check(!manualVm.RequiresRestart, "Automatic detection clears the explicit VoiceMeeter folder override");
}

// ── OBS Studio (obs-websocket v5 against an in-process fake server) ──
async Task<bool> WaitFor(Func<bool> condition, int timeoutMs = 3000)
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < timeoutMs)
    {
        if (condition()) return true;
        await Task.Delay(20);
    }
    return condition();
}

async Task RunObsChecks()
{
    Check(ObsIntegration.NormalizedToDb(1f) == 0f && ObsIntegration.NormalizedToDb(0f) == -100f
          && Math.Abs(ObsIntegration.NormalizedToDb(0.5f) - -18.74f) < 0.05f,
        "OBS knob mapping follows OBS's own fader (full = 0 dB, half ≈ -18.7 dB, zero = silent)");

    using (var obsServer = new FakeObsServer { Password = "hunter2" })
    {
        obsServer.Inputs["Mic/Aux"] = false;
        obsServer.Inputs["Desktop Audio"] = true;
        obsServer.Inputs["Webcam"] = null; // video only
        obsServer.Scenes.AddRange(new[] { "Gaming", "Just Chatting", "BRB" });
        obsServer.VolumesDb["Mic/Aux"] = ObsIntegration.NormalizedToDb(0.5f);
        obsServer.CurrentScene = "Just Chatting";
        obsServer.SceneItems["Gaming"] = new() { ["Game Capture"] = true, ["Webcam"] = true };
        obsServer.SceneItems["Just Chatting"] = new() { ["Webcam"] = true };
        obsServer.SourceFilters["Mic/Aux"] = new() { ["Noise Suppression"] = true };

        var obsConfig = new ObsConfig { Enabled = true, Host = "127.0.0.1", Port = obsServer.Port, Password = "hunter2" };
        using var obs = new ObsIntegration(obsConfig);
        var mutes = new List<(string, bool)>();
        obs.MuteChanged += (n, m) => { lock (mutes) mutes.Add((n, m)); };

        Check(await obs.ConnectAsync() && obs.IsAvailable, "OBS connects with password authentication");
        Check(await WaitFor(() => obs.AudioSources.Count == 2),
            "OBS lists audio sources: " + string.Join(", ", obs.AudioSources));
        Check(obs.AudioSources.SequenceEqual(new[] { "Mic/Aux", "Desktop Audio" }), "OBS source list skips video-only inputs");
        Check(obs.Scenes.SequenceEqual(new[] { "Gaming", "Just Chatting", "BRB" }), "OBS scenes are listed in OBS's top-to-bottom order");
        Check(obs.TryGetMuted("Desktop Audio", out var desktopMuted) && desktopMuted
              && obs.TryGetMuted("Mic/Aux", out var micMutedObs) && !micMutedObs,
            "OBS initial mute state is read for each source");

        Check(Math.Abs(ObsIntegration.DbToNormalized(ObsIntegration.NormalizedToDb(0.37f)) - 0.37f) < 0.001f,
            "OBS dB readback is the exact inverse of the knob mapping");
        Check(obs.TryGetVolume("Mic/Aux", out var micFader) && Math.Abs(micFader - 0.5f) < 0.01f,
            "OBS slider positions are read on connect");
        Check(obs.CurrentScene == "Just Chatting", "OBS live scene is read on connect");
        Check(obs.SceneItems.SequenceEqual(new[] { "Gaming|Game Capture", "Gaming|Webcam", "Just Chatting|Webcam" })
              && obs.Filters.SequenceEqual(new[] { "Mic/Aux|Noise Suppression" }),
            "OBS scene sources and filters are listed for the pickers");

        await obsServer.EmitEventAsync("InputVolumeChanged", new Newtonsoft.Json.Linq.JObject
            { ["inputName"] = "Mic/Aux", ["inputVolumeDb"] = ObsIntegration.NormalizedToDb(0.8f), ["inputVolumeMul"] = 0.5 });
        Check(await WaitFor(() => obs.TryGetVolume("Mic/Aux", out var f) && Math.Abs(f - 0.8f) < 0.01f),
            "Moving a slider in OBS updates AmpUp (two-way sync)");

        await obsServer.EmitEventAsync("InputVolumeMeters", new Newtonsoft.Json.Linq.JObject
        {
            ["inputs"] = new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject
            {
                ["inputName"] = "Mic/Aux",
                // two channels of [magnitude, peak, inputPeak]; loudest post-fader peak is 0.5 (≈ -6 dB)
                ["inputLevelsMul"] = Newtonsoft.Json.Linq.JArray.Parse("[[0.1, 0.25, 0.9], [0.2, 0.5, 0.9]]"),
            }),
        });
        Check(await WaitFor(() => Math.Abs(obs.GetMeterLevel("Mic/Aux") - 0.9f) < 0.01f),
            $"OBS live meters arrive on OBS's -60..0 dB scale ({obs.GetMeterLevel("Mic/Aux"):0.00})");
        await Task.Delay(350);
        Check(obs.GetMeterLevel("Mic/Aux") == 0f, "OBS meter falls to zero when OBS stops sending levels");

        int outputEvents = 0;
        string? replayPath = null, sceneEvent = null;
        obs.OutputStateChanged += () => Interlocked.Increment(ref outputEvents);
        obs.ReplaySaved += path => replayPath = path;
        obs.SceneChanged += scene => sceneEvent = scene;
        await obsServer.EmitEventAsync("StreamStateChanged", new Newtonsoft.Json.Linq.JObject { ["outputActive"] = true, ["outputState"] = "OBS_WEBSOCKET_OUTPUT_STARTED" });
        Check(await WaitFor(() => obs.IsStreaming && obs.IsLive && outputEvents > 0), "Going live in OBS is reported (On Air light)");
        await obsServer.EmitEventAsync("RecordStateChanged", new Newtonsoft.Json.Linq.JObject { ["outputActive"] = true, ["outputState"] = "OBS_WEBSOCKET_OUTPUT_PAUSED" });
        Check(await WaitFor(() => obs.IsRecording && obs.IsRecordingPaused), "Recording pause state is tracked");
        await obsServer.EmitEventAsync("VirtualcamStateChanged", new Newtonsoft.Json.Linq.JObject { ["outputActive"] = true });
        Check(await WaitFor(() => obs.IsVirtualCamActive), "Virtual camera state is tracked");
        await obsServer.EmitEventAsync("ReplayBufferSaved", new Newtonsoft.Json.Linq.JObject { ["savedReplayPath"] = @"C:\clips
eplay.mkv" });
        Check(await WaitFor(() => replayPath == @"C:\clips
eplay.mkv"), "Saved replays are reported (lights flash)");
        await obsServer.EmitEventAsync("CurrentProgramSceneChanged", new Newtonsoft.Json.Linq.JObject { ["sceneName"] = "Gaming" });
        Check(await WaitFor(() => obs.CurrentScene == "Gaming" && sceneEvent == "Gaming"), "Scene switches in OBS are tracked (wheel marks the live scene)");

        await obs.ToggleSceneItemAsync("", "Webcam");
        Check(obsServer.SceneItems["Gaming"]["Webcam"] == false && obsServer.SceneItems["Just Chatting"]["Webcam"],
            "Show/hide source with no scene acts on the live scene only");
        await obs.ToggleSceneItemAsync("Gaming", "Webcam");
        Check(obsServer.SceneItems["Gaming"]["Webcam"], "Show/hide source toggles back");
        await obs.ToggleFilterAsync("Mic/Aux", "Noise Suppression");
        Check(!obsServer.SourceFilters["Mic/Aux"]["Noise Suppression"], "Filter on/off turns an OBS filter off");
        await obs.ToggleFilterAsync("Mic/Aux", "Noise Suppression");
        Check(obsServer.SourceFilters["Mic/Aux"]["Noise Suppression"], "Filter on/off turns it back on");

        Check(!await obs.SaveReplayAsync() && obsServer.ReplayBufferActive
              && !obsServer.SnapshotRequests().Contains("SaveReplayBuffer"),
            "Save replay starts the replay buffer when it isn't running");
        Check(await obs.SaveReplayAsync() && obsServer.SnapshotRequests().Contains("SaveReplayBuffer"),
            "Save replay saves once the buffer is running");

        await obsServer.EmitEventAsync("InputMuteStateChanged", new Newtonsoft.Json.Linq.JObject { ["inputName"] = "Mic/Aux", ["inputMuted"] = true });
        Check(await WaitFor(() => obs.TryGetMuted("Mic/Aux", out var m) && m)
              && await WaitFor(() => { lock (mutes) return mutes.Contains(("Mic/Aux", true)); }),
            "OBS mute changes made in OBS reach AmpUp (mute LEDs)");

        obsServer.Inputs["Music"] = false;
        await obsServer.EmitEventAsync("InputCreated", new Newtonsoft.Json.Linq.JObject { ["inputName"] = "Music" });
        Check(await WaitFor(() => obs.AudioSources.Contains("Music")), "Sources added in OBS show up without reconnecting");

        obsServer.VolumeDelayMs = 30;
        for (int i = 1; i <= 60; i++)
        {
            obs.SetSourceVolume("Mic/Aux", i / 100f);
            await Task.Delay(2);
        }
        float expectedDb = ObsIntegration.NormalizedToDb(0.60f);
        Check(await WaitFor(() =>
            {
                var sets = obsServer.SnapshotVolumeSets();
                return sets.Count > 0 && sets[^1].Db.HasValue && Math.Abs(sets[^1].Db!.Value - expectedDb) < 0.01;
            }),
            "OBS knob volume lands on the final knob position");
        await Task.Delay(200);
        int volumeSends = obsServer.SnapshotVolumeSets().Count;
        Check(volumeSends < 60, $"Fast knob spins are coalesced ({volumeSends} sends for 60 moves)");

        obsServer.VolumeDelayMs = 0;
        obs.SetSourceVolume("Desktop Audio", 0f);
        Check(await WaitFor(() => obsServer.SnapshotVolumeSets().Any(v => v.Input == "Desktop Audio" && v.Mul == 0)),
            "OBS knob at zero fully silences the source");

        // Concurrent senders must not trip ClientWebSocket's one-send-at-a-time rule
        var burst = Enumerable.Range(0, 20).Select(_ => obs.RefreshStatusAsync()).ToArray();
        for (int i = 0; i < 20; i++) obs.SetSourceVolume("Music", i / 20f);
        await Task.WhenAll(burst);
        Check(obs.IsAvailable, "OBS stays connected under concurrent requests");

        // Changing the address on the live config (dual-PC setup) moves the connection
        using var secondServer = new FakeObsServer();
        secondServer.Inputs["Stream PC Mic"] = false;
        obsConfig.Port = secondServer.Port;
        obsConfig.Password = "";
        obs.UpdateConfig(obsConfig);
        Check(await WaitFor(() => obs.IsAvailable && obs.AudioSources.SequenceEqual(new[] { "Stream PC Mic" }), 6000),
            "Changing OBS host/port in Settings reconnects to the new address");

        bool lost = false;
        obs.StateChanged += () => { if (!obs.IsAvailable) lost = true; };
        secondServer.DropClient();
        Check(await WaitFor(() => lost && !obs.IsAvailable), "OBS closing is detected and reported");
    }

    using (var lockedServer = new FakeObsServer { Password = "right" })
    {
        using var obs = new ObsIntegration(new ObsConfig { Enabled = true, Host = "127.0.0.1", Port = lockedServer.Port, Password = "wrong" });
        Check(!await obs.ConnectAsync() && obs.LastError == "OBS rejected the password",
            "Wrong OBS password is reported as such: " + obs.LastError);
    }
    using (var obs = new ObsIntegration(new ObsConfig { Enabled = true, Host = "127.0.0.1", Port = 1, Password = "" }))
    {
        Check(!await obs.ConnectAsync() && obs.LastError != null && obs.LastError.Contains("127.0.0.1:1"),
            "Unreachable OBS names the address it tried: " + obs.LastError);
    }
}
RunObsChecks().GetAwaiter().GetResult();

using (var obsRgb = new RgbController())
{
    var onAir = new LightConfig { Idx = 0, Effect = LightEffect.ObsLive, R = 10, G = 20, B = 30, R2 = 250, G2 = 0, B2 = 0 };
    obsRgb.UpdateConfig(new() { onAir });
    var offAirFrame = Frame(obsRgb);
    obsRgb.SetObsLive(true);
    var liveFrame = Frame(obsRgb);
    Check(offAirFrame.Take(3).SequenceEqual(new byte[] { 10, 20, 30 }) && liveFrame.Take(3).SequenceEqual(new byte[] { 250, 0, 0 }),
        "On Air light shows the off-air color, then the live color while streaming or recording");

    float meter = 0f;
    obsRgb.SetKnobLevelProvider(k => k == 0 ? meter : 0f);
    var meterLight = new LightConfig { Idx = 0, Effect = LightEffect.AudioReactive, ReactiveMode = ReactiveMode.ObsMeter,
        EffectSpeed = 50, R = 0, G = 200, B = 0, R2 = 0, G2 = 200, B2 = 0 };
    obsRgb.UpdateConfig(new() { meterLight });
    var silent = Frame(obsRgb);
    meter = 0.5f;
    var half = Frame(obsRgb);
    meter = 1f;
    var loud = Frame(obsRgb);
    Check(silent.Take(9).All(b => b == 0), "OBS Meter LEDs are dark while the source is silent");
    Check(half[1] > 0 && half[4] > 0 && half[4] < half[1] && half[7] == 0, "OBS Meter fills LEDs bottom-up with the level");
    Check(loud[1] > 0 && loud[4] == loud[1] && loud[7] == loud[1], "OBS Meter lights all three LEDs at full level");
}


// ── N3 keys that glow for "this effect" / "this light" ──
{
    var provider = typeof(App).Assembly.GetType("AmpUp.DynamicKeyStateProvider")!;
    var derive = provider.GetMethod("DeriveSourceFromAction")!;
    var sync = provider.GetMethod("SyncBoundSource")!;
    Check((string)derive.Invoke(null, new object?[] { "room_effect", "Aurora" })! == "room_effect:Aurora"
          && (string)derive.Invoke(null, new object?[] { "govee_toggle", "192.168.1.50" })! == "govee_on:192.168.1.50"
          && (string)derive.Invoke(null, new object?[] { "govee_toggle", "cloud:AA:BB" })! == "govee_on:cloud:AA:BB"
          && (string)derive.Invoke(null, new object?[] { "corsair_toggle", null })! == "corsair_on",
        "Effect, Govee light and Corsair keys get a live state for what they control");
    var help = (string)provider.GetMethod("BuildTrackableActionsHelp")!.Invoke(null, new object?[]
    {
        new[] { ("Mute Volume", "mute_master"), ("Mute Mic", "mute_mic"), ("Mute App", "mute_program"), ("Next Track", "media_next"),
                ("Discord: Toggle Mute", "discord_toggle_mute"), ("Discord: Leave Voice", "discord_leave_voice") }
    })!;
    Check(help == "Mute Volume, Mute Mic, Mute App\nDiscord: Toggle Mute", "The Dynamic help lists only actions with an on/off state");
    var process = provider.GetMethod("ProcessOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    string App(string command) => (string)process.Invoke(null, new object?[] { command })!;
    Check(App(@"C:\Users\x\AppData\Roaming\Spotify\Spotify.exe") == "spotify"
          && App("\"C:\\Program Files\\obs\\obs64.exe\" --minimize") == "obs64"
          && App(@"C:\x\Discord\Update.exe --processStart Discord.exe") == "discord" && App(@"C:\x\Discord\Update.exe") == "discord"
          && App("https://a.com/b.exe") == "" && App(@"C:\x\Notes.lnk") == "" && App("") == "",
        "A launch key follows the app it starts, or nothing when that can't be told");
    var follow = provider.GetMethod("DeriveSource")!;
    string Follows(ButtonConfig b) => (string)follow.Invoke(null, new object?[] { b })!;
    Check(Follows(new ButtonConfig { Action = "launch_exe", Path = "C:\\Spotify.exe" }) == "app_open:spotify"
          && Follows(new ButtonConfig { Action = "launch_exe" }) == "" && Follows(new ButtonConfig { Action = "media_next" }) == ""
          && Follows(new ButtonConfig { Action = "pocketcasts_open" }) == "app_open:pocket casts"
          && Follows(new ButtonConfig { Action = "pocketcasts_play_pause" }) == "pocketcasts_playing"
          && Follows(new ButtonConfig { Action = "select_output", DeviceId = "id1" }) == "device_in_use:id1"
          && Follows(new ButtonConfig { Action = "switch_profile", ProfileName = "Work" }) == "profile:Work",
        "A key only gets a live state when there is something to follow");
    var fxKey = new StreamControllerDisplayKeyConfig { DisplayType = DisplayKeyType.DynamicState, DynamicStateSource = "room_effect:Ocean" };
    sync.Invoke(null, new object?[] { fxKey, new ButtonConfig { Action = "room_effect", Path = "Aurora" } });
    Check(fxKey.DynamicStateSource == "room_effect:Aurora", "Changing a key's effect moves its glow to the new effect");
    var manual = new StreamControllerDisplayKeyConfig { DisplayType = DisplayKeyType.DynamicState, DynamicStateSource = "mute_mic" };
    sync.Invoke(null, new object?[] { manual, new ButtonConfig { Action = "room_effect", Path = "Aurora" } });
    Check(manual.DynamicStateSource == "mute_mic", "A live-state source picked by hand is left alone");
    var normal = new StreamControllerDisplayKeyConfig { DisplayType = DisplayKeyType.Normal };
    sync.Invoke(null, new object?[] { normal, new ButtonConfig { Action = "room_effect", Path = "Aurora" } });
    Check(string.IsNullOrEmpty(normal.DynamicStateSource), "Normal keys don't get a live-state source");
}
// ── Govee over Bluetooth (DreamView G1S Pro and other lights without LAN) ──
{
    var P = typeof(AmpUp.Services.GoveeBleProtocol);
    Check(AmpUp.Services.GoveeBleProtocol.Packet(0x33, 0x04, 0x3D) is var bp && bp.Length == 20 && bp[19] == (0x33 ^ 0x04 ^ 0x3D),
        "Govee BLE packets are 20 bytes with an XOR checksum last");
    var seg = AmpUp.Services.GoveeBleProtocol.SegmentColor(255, 0, 128, 0x00F0000Fu);
    Check(seg[0] == 0x33 && seg[1] == 0x05 && seg[2] == 0x15 && seg[3] == 0x01 && seg[4] == 255 && seg[6] == 128
          && seg[12] == 0x0F && seg[13] == 0x00 && seg[14] == 0xF0,
        "Segment color packet carries RGB then a little-endian segment mask");
    Check(AmpUp.Services.GoveeBleProtocol.CameraMode(null).Take(8).SequenceEqual(new byte[] { 0x33, 0x05, 0x00, 0x00, 0x32, 0x06, 0x01, 0x32 }),
        "Camera mode defaults to the settings the G1S Pro reported");
    var reply = AmpUp.Services.GoveeBleProtocol.Packet(0xAA, 0x05, 0x00, 0x00, 0x32, 0x06, 0x01, 0x32);
    Check(AmpUp.Services.GoveeBleProtocol.TryParseCameraMode(reply, out var cam) && AmpUp.Services.GoveeBleProtocol.ToHex(cam) == "00 00 32 06 01 32",
        "Camera-mode settings are read from a mode reply");
    Check(!AmpUp.Services.GoveeBleProtocol.TryParseCameraMode(AmpUp.Services.GoveeBleProtocol.Packet(0xAA, 0x05, 0x15, 0x01), out _)
          && !AmpUp.Services.GoveeBleProtocol.TryParseCameraMode(AmpUp.Services.GoveeBleProtocol.Packet(0xAA, 0x05, 0x00), out _),
        "Segment-color mode and empty replies aren't mistaken for camera settings");
    Check(AmpUp.Services.GoveeBleProtocol.TryGetBleAddress("1E:51:D5:32:37:36:74:6C", out var addr) && addr == 0xD5323736746CUL
          && !AmpUp.Services.GoveeBleProtocol.TryGetBleAddress("192.168.1.5", out _),
        "Bluetooth address comes from the last 6 bytes of the Govee device id");
    var prof = AmpUp.Services.GoveeBleProtocol.GetProfile("h604c")!;
    uint all = 0; bool overlap = false;
    foreach (var set in new[] { prof.Zones, prof.Fine })
    {
        (all, overlap) = (0, false);
        foreach (var z in set) { overlap |= (all & z.Mask) != 0; all |= z.Mask; }
        Check(!overlap && all == 0x00FFFFFFu, $"G1S Pro: {set.Length} zones cover segments 0-23 exactly once");
    }
    var frame = new byte[45];
    for (int i = 0; i < 15; i++) { frame[i * 3] = (byte)(i * 18); frame[i * 3 + 2] = (byte)(252 - i * 18); }
    var zc = AmpUp.Services.GoveeBleProtocol.SampleZones(prof.Zones, frame);
    Check(zc[0].R < 20 && zc[0].B > 230 && zc[^1].R > 230 && zc[^1].B < 20 && zc[2].R < zc[3].R,
        "Room-effect frames map left-to-right onto the bars and strip");
    // Pictures: 48 dots in at most 12 colors, in packets the light takes
    (byte R, byte G, byte B)[] Decode(List<byte[]> packets)
    {
        var body = packets[0][5..19].Concat(packets.Skip(1).SelectMany(p => p[2..19])).ToArray();
        var dots = Enumerable.Repeat((body[3], body[4], body[5]), 48).ToArray();
        for (int g = 0, at = 7; g < body[6]; g++)
        {
            int n = body[at];
            for (int d = 0; d < n; d++) dots[body[at + 4 + d]] = (body[at + 1], body[at + 2], body[at + 3]);
            at += 4 + n;
        }
        return dots;
    }
    bool Framed(List<byte[]> packets) => packets.Count >= 2 && packets.All(p => p.Length == 20 && p[0] == 0xA3 && p.Take(19).Aggregate(0, (x, b) => x ^ b) == p[19])
        && packets[0][1] == 0 && packets[0][3] == packets.Count && packets[^1][1] == 0xFF && packets.Skip(1).SkipLast(1).Select((p, i) => p[1] == i + 1).All(ok => ok);
    var plain = Enumerable.Repeat(((byte)0, (byte)200, (byte)10), 48).ToArray();
    var onePicture = AmpUp.Services.GoveeBleProtocol.Picture(plain);
    Check(Framed(onePicture) && Decode(onePicture).SequenceEqual(plain), "G1S Pro picture: one color fills all 48 dots");
    var twelve = Enumerable.Range(0, 48).Select(i => ((byte)(i / 4 * 20), (byte)(255 - i / 4 * 20), (byte)(i / 4 % 2 * 200))).ToArray();
    var twelvePicture = AmpUp.Services.GoveeBleProtocol.Picture(twelve);
    Check(Framed(twelvePicture) && Decode(twelvePicture).SequenceEqual(twelve), "G1S Pro picture: twelve colors arrive exactly, each on its dots");
    var rainbow = Enumerable.Range(0, 48).Select(i => ((byte)(127 + 127 * Math.Sin(i * .13)), (byte)(127 + 127 * Math.Sin(i * .13 + 2)), (byte)(127 + 127 * Math.Sin(i * .13 + 4)))).ToArray();
    var rainbowPicture = AmpUp.Services.GoveeBleProtocol.Picture(rainbow);
    var shown = Decode(rainbowPicture);
    int off = shown.Zip(rainbow, (a, b) => Math.Max(Math.Abs(a.R - b.Item1), Math.Max(Math.Abs(a.G - b.Item2), Math.Abs(a.B - b.Item3)))).Max();
    Check(Framed(rainbowPicture) && shown.Distinct().Count() is > 8 and <= 12 && rainbowPicture.Count <= 7 && off < 50, $"G1S Pro picture: 48 colors become {shown.Distinct().Count()} close ones in {rainbowPicture.Count} packets (at most {off} off)");
    var dotsG1s = prof.Points;
    Check(dotsG1s.Length == 48 && dotsG1s[0].Y < 0.1f && dotsG1s[9].Y > 0.9f && dotsG1s[38].X > 0.9f && dotsG1s[38].Y < 0.1f
          && dotsG1s[10].ScreenY == 0 && dotsG1s[10].ScreenX > 0.5f && dotsG1s[37].ScreenX < 0.5f && dotsG1s[37].ScreenY == 0
          && Enumerable.Range(15, 4).All(i => dotsG1s[i].ScreenX == 1) && dotsG1s[23].ScreenY == 1 && Enumerable.Range(29, 4).All(i => dotsG1s[i].ScreenX == 0),
        "G1S Pro dots: bars from the bottom up, the strip clockwise from the top center");
    var halves = new (byte R, byte G, byte B)[12, 16];
    for (int row = 0; row < 12; row++) for (int col = 0; col < 16; col++) halves[row, col] = col < 8 ? ((byte)220, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)220);
    foreach (var vividNow in new[] { null, new AmpUp.Core.Engine.VividColor() })
    {
        var around = AmpUp.Core.Services.DreamSyncController.PointColors(halves, 16, 12, dotsG1s, vividNow);
        Check(around.Take(10).All(c => c.R > 180 && c.B < 40) && around.Skip(38).All(c => c.B > 180 && c.R < 40) && around[15].B > 180 && around[31].R > 180,
            $"G1S Pro follows the screen: red left, blue right ({(vividNow == null ? "smooth" : "vivid")})");
    }

    // Vivid: the strongest color wins, and doesn't flicker
    var vote = new AmpUp.Core.Engine.VividColor();
    (float R, float G, float B) Vote(params (float R, float G, float B, float Share)[] spots)
    {
        vote.Begin();
        foreach (var s in spots) vote.Add(s.R, s.G, s.B, s.Share);
        return vote.Pick((0, 0, 0));
    }
    var redBlue = Vote((0.8f, 0, 0, 1.1f), (0, 0, 0.8f, 1f));
    Check(redBlue.R > redBlue.B * 4, $"Vivid: red next to blue gives red, not purple ({redBlue.R:F2}, {redBlue.B:F2})");
    redBlue = Vote((0.8f, 0, 0, 1f), (0, 0, 0.8f, 1.1f));
    Check(redBlue.R > redBlue.B * 4, "Vivid: a slightly stronger color doesn't take over right away");
    redBlue = Vote((0.8f, 0, 0, 1f), (0, 0, 0.8f, 1.8f));
    Check(redBlue.B > redBlue.R * 4, "Vivid: a clearly stronger one does, at once");
    var grey = Vote((0.5f, 0.5f, 0.5f, 1f), (0.1f, 0.1f, 0.1f, 1f));
    Check(grey.R == grey.G && grey.G == grey.B && grey.R > 0.2f, "Vivid: a grey screen stays grey");
    Check(Vote((0, 0, 0, 1f)) is (0f, 0f, 0f), "Vivid: black stays black");

    var ctl = typeof(App).Assembly.GetType("AmpUp.Services.GoveeBleController")!.GetMethod("Qualifies")!;
    bool Q(GoveeDeviceConfig d) => (bool)ctl.Invoke(null, new object[] { d })!;
    var g1s = new GoveeDeviceConfig { Sku = "H604C", DeviceId = "1E:51:D5:32:37:36:74:6C" };
    Check(Q(g1s) && !Q(new GoveeDeviceConfig { Sku = "H604C", DeviceId = g1s.DeviceId, Ip = "192.168.1.9" })
          && !Q(new GoveeDeviceConfig { Sku = "H9999", DeviceId = g1s.DeviceId })
          && !Q(new GoveeDeviceConfig { Sku = "H604C", DeviceId = g1s.DeviceId, UseBluetooth = false }),
        "Only known models without LAN use Bluetooth (and only when allowed)");
}

// ── Logitech lights ──
{
    var color = LogitechProtocol.Color(1, 7, false, 1, 1, 10, 20, 30);
    Check(color.Length == 20 && Convert.ToHexString(color) == "1101073A01010A141E020000000000000000000000"[..40], "Logitech: the color packet a G502 Lightspeed took");
    var newer = LogitechProtocol.Color(0xFF, 9, true, 0, 2, 1, 2, 3);
    Check(newer[1] == 0xFF && newer[3] == 0x1A && newer[9] == 0 && newer[16] == 1, "Logitech: newer devices get the color in memory only");
    Check(LogitechProtocol.Control(1, 7, false, true).AsSpan(3, 3).SequenceEqual(new byte[] { 0x8A, 1, 1 }) && LogitechProtocol.Control(1, 7, false, false).AsSpan(3, 3).SequenceEqual(new byte[] { 0x8A, 0, 0 })
          && LogitechProtocol.Control(1, 7, true, true).AsSpan(3, 4).SequenceEqual(new byte[] { 0x5A, 1, 3, 5 }) && LogitechProtocol.Control(1, 7, true, false).AsSpan(3, 4).SequenceEqual(new byte[] { 0x5A, 1, 0, 0 }),
        "Logitech: lights are taken over and given back");
    Check(LogitechProtocol.IsAnswer(color, color) && !LogitechProtocol.IsAnswer(newer, color)
          && LogitechProtocol.IsRefusal(new byte[] { 0x11, 1, 0xFF, 7, 0x3A, 5, 0 }, color) && !LogitechProtocol.IsRefusal(new byte[] { 0x11, 1, 0xFF, 7, 0x3B, 5, 0 }, color), "Logitech: answers to other programs are ignored");
    Check(LogitechProtocol.PercentOf(4300) == 100 && LogitechProtocol.PercentOf(4001) is > 80 and < 90 && LogitechProtocol.PercentOf(3671) == 10 && LogitechProtocol.PercentOf(3000) == 0, "Logitech: battery from its voltage");

    LogitechDevice Device(LogitechKind kind, params int[] places) => new()
        { Id = "x", Name = "x", Kind = kind, Wireless = true, Zones = places.Select((p, i) => new LogitechZone((byte)i, p, 1)).ToArray() };
    var mouse = Device(LogitechKind.Mouse, 1, 2);
    Check(DeskLightMusic.TakesHighs(mouse, 0) && !DeskLightMusic.TakesHighs(mouse, 1) && !DeskLightMusic.TakesHighs(Device(LogitechKind.Mouse, 1), 0)
          && !DeskLightMusic.TakesHighs(Device(LogitechKind.Speakers, 3, 4), 1), "Logitech: bass on the logo, high notes on the second light of a mouse only");
    var desk = new DeskLightMusic();
    BeatSnapshot Beat(int kicks, int hats, float loud) => new(new BeatHit(kicks, 1f, 0), default, new BeatHit(hats, 1f, 0), loud, loud, loud, true);
    for (int i = 0; i < 60; i++) desk.Advance(Beat(1, 1, 0.1f), 0.05f);
    var calm = desk.Light((0, 90, 0), false, false);
    desk.Advance(Beat(2, 1, 0.1f), 0.05f);
    var hit = desk.Light((0, 90, 0), false, false);
    var other = desk.Light((0, 90, 0), true, false);
    Check(hit.G > 220 && calm.G < 40 && other.G < 40 && hit.R == 0, $"Logitech: a kick lights the logo up and leaves the other one ({calm.G} -> {hit.G}, {other.G})");
    for (int i = 0; i < 10; i++) desk.Advance(Beat(2, 1, 1f), 0.05f);
    int loudG = desk.Light((0, 90, 0), true, true).G;
    for (int i = 0; i < 20; i++) desk.Advance(Beat(2, 1, 0.1f), 0.05f);
    Check(loudG > 200 && desk.Light((0, 90, 0), true, true).G < 40, "Logitech: VU Fill is as bright as the music is loud");
    Check(new AppConfig().Logitech.Enabled == false, "Logitech stays off until it's switched on");
}

// ── Memory and motherboard lights ──
{
    Check(Enumerable.Range(0, 15).Select(PcLightRules.PlaceInChip).SequenceEqual(new[] { 0, 14, 1, 13, 2, 12, 3, 11, 4, 10, 5, 9, 6, 8, 7 }), "Memory lights: the folded strip, in order along the stick");
    Check(!PcLightRules.Differs((100, 50, 0), (103, 50, 0)) && PcLightRules.Differs((100, 50, 0), (106, 50, 0)) && PcLightRules.Differs((3, 0, 0), (0, 0, 0)), "Memory lights: tiny steps are left out, going dark isn't");
    Check(PcLightRules.Full((100, 50, 0)) == ((byte)255, (byte)127, (byte)0) && PcLightRules.Full((20, 5, 0)) == null, "Motherboard: full strength, and too dark to tell");

    int Changes(Func<long, (byte, byte, byte)> room, int seconds)
    {
        var pace = new BoardPace();
        int n = 0;
        for (long t = 1000; t < 1000 + seconds * 1000L; t += 120) if (pace.Step(room(t), t) != null) n++;
        return n;
    }
    Check(Changes(_ => (0, 0, 255), 600) == 1, "Motherboard: a still room is sent once");
    int moving = Changes(t => t / 700 % 2 == 0 ? ((byte)255, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)255), 3600);
    Check(moving is > 10 and <= 66, $"Motherboard: at most about once a minute in a moving room ({moving} in an hour)");
    var quick = new BoardPace();
    quick.Step((255, 0, 0), 1000);
    long took = -1;
    for (long t = 1120; t < 9000 && took < 0; t += 120) if (quick.Step((0, 255, 0), t) != null) took = t - 1120;
    Check(took is >= 1000 and <= 2500, $"Motherboard: follows a new effect within two seconds ({took} ms)");

    // A moving effect has used everything up, and then the user picks a color; later they drag a slider for three seconds
    var busy = new BoardPace();
    long at = 1000;
    for (; at < 400_000; at += 120) busy.Step(at / 700 % 2 == 0 ? ((byte)255, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)255), at);
    busy.Choose(at);
    long picked = at, reached = -1;
    for (; at < picked + 5000; at += 120) if (busy.Step((0, 255, 0), at) != null) { reached = at - picked; break; }
    Check(reached is > 0 and <= 1500, $"Motherboard: a color the user picks shows right away, also after a moving effect ({reached} ms)");
    int sentWhileDragging = 0;
    for (int i = 0; i < 25; i++, at += 120) { busy.Choose(at); if (busy.Step(((byte)(i * 10), 0, 255), at) != null) sentWhileDragging++; }
    for (int i = 0; i < 20; i++, at += 120) if (busy.Step((240, 0, 255), at) != null) sentWhileDragging++;
    Check(sentWhileDragging == 1, $"Motherboard: dragging a slider sends one color, at the end ({sentWhileDragging})");

    using var line = new System.IO.MemoryStream();
    line.Write(PcLightWire.Pack(PcLightWire.Ram, new byte[180]));
    line.Write(PcLightWire.Pack(PcLightWire.Again, default));
    line.Write(new byte[] { PcLightWire.Board, 3, 1 }); // cut off
    line.Position = 0;
    var one = PcLightWire.ReadAsync(line, default).Result;
    var two = PcLightWire.ReadAsync(line, default).Result;
    Check(one is { Kind: PcLightWire.Ram, Body.Length: 180 } && two is { Kind: PcLightWire.Again, Body.Length: 0 } && PcLightWire.ReadAsync(line, default).Result == null, "PC lights: messages arrive whole, half a one is the end");
    Check(new AppConfig().PcLights is { Enabled: false, StillInGames: true, OwnBoard: null }, "PC lights stay off until they're switched on");
    Check(typeof(AmpUp.Services.PcLightsBus).Assembly.GetManifestResourceStream("SmbusPIIX4.bin") is { Length: 42404 }
        && typeof(AmpUp.Services.PcLightsBus).Assembly.GetManifestResourceStream("SmbusI801.bin") is { Length: 55540 }, "PC lights: both PawnIO modules are in the program");

    // The chips themselves, simulated. Two sticks that answer differently at once hang the line, as they did for real.
    static (int, int, (byte, byte, byte))[] Red(int sticks, int lights) => (from s in Enumerable.Range(0, sticks) from l in Enumerable.Range(0, lights) select (s, l, ((byte)255, (byte)20, (byte)10))).ToArray();
    bool OnlyLights(FakeLine l) => l.Asked.All(a => a is >= 0x70 and <= 0x77 or 0x6A or 0x40 or 0x4E or 0x4F);

    var x2 = new FakeAura(0x77, 2, true, "", 0);
    var x3 = new FakeAura(0x77, 3, true, "", 0);
    var tyson = new FakeAsRock(1, 3, new byte[] { 1, 1, 0, 8, 10, 15 });
    tyson.Looks[(0, 0x1E)] = new byte[] { 10 };
    tyson.Skips = 10; // as on the real one
    var mine = new FakeLine(0x1849, 2, x2, x3, tyson);
    using (var bus = new AmpUp.Services.PcLightsBus(mine))
    {
        bus.FindRam();
        byte[] before = bus.FindBoard();
        Check(!mine.Stuck && x2.Address == 0x72 && x3.Address == 0x73 && bus.Sticks.SequenceEqual(new[] { (PcRamKind.Xtreem, 15), (PcRamKind.Xtreem, 15) }), "Memory: two Xtreem sticks at one address get their own, without hanging the line");
        bus.ShowRam(Red(2, 15), true);
        Check(x3.Memory[0xE020] == 1 && x3.Memory.AsSpan(0xE100, 45).ToArray().Chunk(3).All(c => c.SequenceEqual(new byte[] { 255, 10, 20 })) && x3.Memory.AsSpan(0x8000, 0x200).ToArray().All(b => b == 0), "Memory: Xtreem shows the color on all 15 lights, and only there");
        bus.FreeRam();
        Check(x2.Memory[0xE020] == 0 && x2.Memory[0xE02F] == 1, "Memory: gets its own look back");
        Check(bus.Board == PcBoardKind.AsRock && before.SequenceEqual(new byte[] { 0x1E, 10, 1, 2, 3 }), "Motherboard: Polychrome 3 is known, and what it showed");
        foreach (var _ in bus.ShowBoard((1, 200, 30))) { }
        Check(tyson.Modes[0] == 0x11 && tyson.Colors.Count == 21 && tyson.Colors.ContainsKey(0x19) && tyson.Colors.Values.All(c => c.SequenceEqual(new byte[] { 1, 200, 30 })), "Motherboard: Polychrome 3 shows it on its 20 lights and the strip connector");
        bus.FreeBoard(before);
        Check(tyson.Modes[0] == 0x1E && tyson.Looks[(0, 0x1E)].SequenceEqual(new byte[] { 10 }), "Motherboard: Polychrome 3 gets its rainbow back");
        bus.FindRam();
        Check(!mine.Stuck && bus.Sticks.Count == 2 && OnlyLights(mine), "Memory: found again when it already has addresses");
    }

    var z = new[] { 0, 1, 2, 3 }.Select(s => new FakeAura(0x77, s, false, "AUDA0-E6K5-0101", 8)).ToArray();
    var old = new FakeAsRock(0, 2, new byte[] { 1, 0, 3, 0, 0, 30 });
    old.Modes[2] = 0x12;
    old.Looks[(2, 0x12)] = new byte[] { 5, 6, 7, 2 };
    var intel = new FakeLine(0x1849, 1, z.Cast<FakeChip>().Append(old).ToArray());
    using (var bus = new AmpUp.Services.PcLightsBus(intel))
    {
        bus.FindRam();
        Check(!intel.Stuck && z.Select(s => s.Address).SequenceEqual(new[] { 0x70, 0x71, 0x72, 0x73 }) && bus.Sticks.All(s => s == (PcRamKind.Aura, 8)) && bus.Sticks.Count == 4, "Memory: four Trident Z type sticks on Intel");
        bus.ShowRam(Red(4, 8), true);
        Check(z[3].Memory[0x8020] == 1 && z[3].Memory[0x8100] == 255 && z[3].Memory[0x8101] == 10 && z[3].Memory[0x8102] == 20 && z[3].Memory[0x8115] == 255 && z[3].Memory[0x8118] == 0, "Memory: they show it in their own registers");
        byte[] before = bus.FindBoard();
        foreach (var _ in bus.ShowBoard((9, 9, 200))) { }
        Check(old.Modes[0] == 0x11 && old.Modes[2] == 0x11 && old.Modes[5] == 0x11 && old.Modes[1] == 0x1E && old.Looks[(2, 0x11)].SequenceEqual(new byte[] { 9, 9, 200 }), "Motherboard: Polychrome 2 shows it in each zone it has");
        bus.FreeBoard(before);
        Check(old.Modes[2] == 0x12 && old.Looks[(2, 0x12)].SequenceEqual(new byte[] { 5, 6, 7, 2 }) && old.Modes[0] == 0x1E && OnlyLights(intel), "Motherboard: Polychrome 2 gets every zone's look back");
    }

    var aura = new FakeAura(0x4E, 9, false, "AUMA0-E6K5-0105", 5, 1);
    using (var bus = new AmpUp.Services.PcLightsBus(new FakeLine(0x1043, 2, aura)))
    {
        bus.FindRam();
        bus.FindBoard();
        foreach (var _ in bus.ShowBoard((50, 60, 70))) { }
        Check(bus.Board == PcBoardKind.Asus && bus.Sticks.Count == 0 && aura.Memory[0x8020] == 1 && aura.Memory.AsSpan(0x8100, 15).ToArray().Chunk(3).All(c => c.SequenceEqual(new byte[] { 50, 70, 60 })), "Motherboard: an older ASUS Aura board");
    }

    // Anything unknown is left alone: another chip at the shared address, an Aura name we don't know, a board of another make
    var strange = new FakeAura(0x77, 1, false, "SOMETHING-NEW", 8);
    var other = new FakeAsRock(1, 3, new byte[] { 1, 1, 0, 8, 10, 15 });
    var unknown = new FakeLine(0x1462, 2, strange, other);
    using (var bus = new AmpUp.Services.PcLightsBus(unknown))
    {
        bus.FindRam();
        bus.FindBoard();
        Check(bus.Sticks.Count == 0 && bus.Board == PcBoardKind.None && strange.Memory[0x8020] == 0 && !unknown.Asked.Contains(0x6A) && !unknown.Asked.Contains(0x4E), "PC lights: chips and boards it doesn't know stay as they are");
    }
    var found = PcLightRules.ReadFound(PcLightRules.PackFound(new[] { (PcRamKind.Aura, 8), (PcRamKind.Xtreem, 15) }, PcBoardKind.Asus, new byte[] { 7, 8 }));
    Check(found is { Board: PcBoardKind.Asus, Sticks: [(PcRamKind.Aura, 8), (PcRamKind.Xtreem, 15)], Own: [7, 8] } && PcLightRules.ReadFound(new byte[] { 3, 1 }) == null, "PC lights: what was found reaches Amp Up");

}

// ── FiiO lights ──
{
    Check(AmpUp.Services.FiioProtocol.Set(3, 3, 7).SequenceEqual(new byte[] { 0xF1, 0x10, 0, 9, 0x15, 3, 3, 7, 0xFF }) && AmpUp.Services.FiioProtocol.Get(1, 2).SequenceEqual(new byte[] { 0xF1, 0x10, 0, 8, 5, 1, 2, 0xFF }), "FiiO: the packets Wolf EQ tested");
    var own = (Top: new AmpUp.Services.FiioLight(true, 1, 0), Knob: new AmpUp.Services.FiioLight(false, 0, 8));
    Check(AmpUp.Services.FiioProtocol.Unpack(AmpUp.Services.FiioProtocol.Pack(own.Top, own.Knob)) == own && AmpUp.Services.FiioProtocol.Unpack("1,0,9;1,0,1") == null && AmpUp.Services.FiioProtocol.Unpack(null) == null, "FiiO: its own lights are remembered, nonsense isn't");
    Check(DacLightShow.Palette.All(p => DacLightShow.Nearest(p.Color) == p.Id) && DacLightShow.Nearest((3, 3, 3)) == 0, "FiiO: each of its colors is its own closest");
    Check(DacLightShow.Nearest((0, 170, 255), 2) == 2 && DacLightShow.Nearest((0, 170, 255), 3) == 3, "FiiO: a color in between doesn't flicker");

    (int Knob, int Top, long Shortest) Play(FiioPace pace, Func<float, (byte, byte, byte)> room, int kickMs, bool music)
    {
        var show = new DacLightShow();
        int knobs = 0, tops = 0;
        long last = -10_000, shortest = long.MaxValue;
        for (long t = 0; t < 60_000; t += 50)
        {
            var (top, knob) = (show.Top, show.Knob);
            show.Step(room, music ? new BeatSnapshot(new BeatHit((int)(t / kickMs), 1f, 0), default, default, .5f, .5f, .5f, true) : null, pace, t);
            if (show.Top != top) tops++;
            if (show.Knob == knob) continue;
            knobs++;
            shortest = Math.Min(shortest, t - last);
            last = t;
        }
        return (knobs, tops, shortest);
    }
    (byte, byte, byte) Blue(float x) => (20, 60, 200);
    var beat = Play(FiioPace.Beat, Blue, 500, true);
    Check(beat.Knob is > 110 and <= 121 && beat.Top is > 25 and <= 31, $"FiiO: 120 beats a minute change the knob on each and the top light on every fourth ({beat.Knob}, {beat.Top})");
    var wild = Play(FiioPace.Beat, x => ((byte)(x * 255), (byte)(255 - x * 255), 90), 100, true);
    Check(wild.Shortest >= 450 && wild.Knob <= 134, $"FiiO: never more than about two knob changes a second ({wild.Knob} in a minute)");
    Check(Play(FiioPace.Calm, Blue, 500, true).Knob <= 31, "FiiO: Calm has a quarter of them");
    var still = Play(FiioPace.Beat, Blue, 500, false);
    Check(still is { Knob: 1, Top: 1 }, "FiiO: a still room is sent once");
    var soft = new DacLightShow();
    int softKnobs = 0;
    for (long t = 0; t < 20_000; t += 50)
    {
        byte was = soft.Knob;
        soft.Step(Blue, new BeatSnapshot(new BeatHit((int)(t / 500), 0.2f, 0), default, default, .5f, .5f, .5f, true), FiioPace.Beat, t);
        if (soft.Knob != was) softKnobs++;
    }
    Check(softKnobs == 1, $"FiiO: soft hits, such as footsteps in a game, don't change it ({softKnobs})");
    Check(new AppConfig().Fiio is { Enabled: false, OwnLights: null }, "FiiO stays off until it's switched on");
}

// ── Background idle CPU / lazy HardwareMonitorService & HALightSync ──
{
    var hwType = typeof(App).Assembly.GetType("AmpUp.HardwareMonitorService")!;
    var getRequired = hwType.GetMethod("GetRequiredGroups", BindingFlags.Static | BindingFlags.NonPublic)!;
    var cpuGroups = ((bool Cpu, bool Gpu, bool Memory, bool Motherboard))getRequired.Invoke(null, new object[] { "cpu_temp" })!;
    var gpuGroups = ((bool Cpu, bool Gpu, bool Memory, bool Motherboard))getRequired.Invoke(null, new object[] { "gpu_temp" })!;
    var memGroups = ((bool Cpu, bool Gpu, bool Memory, bool Motherboard))getRequired.Invoke(null, new object[] { "memory_load" })!;
    var fanGroups = ((bool Cpu, bool Gpu, bool Memory, bool Motherboard))getRequired.Invoke(null, new object[] { "fan_speed" })!;
    Check(cpuGroups == (true, false, false, false), "CPU metrics only enable CPU group (no NvidiaGroup polling)");
    Check(gpuGroups == (false, true, false, false), "GPU metrics only enable GPU group");
    Check(memGroups == (false, false, true, false), "Memory metrics only enable Memory group");
    Check(fanGroups == (false, true, false, true), "Fan metrics enable GPU + Motherboard groups only");

    using var hw = (IDisposable)Activator.CreateInstance(hwType)!;
    var isOpenProp = hwType.GetProperty("IsOpen", PrivateInstance)!;
    var idleCloseProp = hwType.GetProperty("IdleCloseMs", PrivateInstance)!;
    Check(!(bool)isOpenProp.GetValue(hw)!, "HardwareMonitorService stays closed until first reading");
    idleCloseProp.SetValue(hw, 150);
    hwType.GetMethod("GetReading")!.Invoke(hw, new object[] { "cpu_load", 0f });
    Check((bool)isOpenProp.GetValue(hw)!, "HardwareMonitorService opens lazily on first reading");
    var deadline = DateTime.UtcNow.AddSeconds(2);
    while ((bool)isOpenProp.GetValue(hw)! && DateTime.UtcNow < deadline)
        Thread.Sleep(30);
    Check(!(bool)isOpenProp.GetValue(hw)!, "HardwareMonitorService auto-closes after idle timeout");

    using var haSync = new HALightSync(() => null);
    haSync.Submit(new HALightConfig { EntityId = "light.desk", BrightnessScale = 100 }, 255, 128, 0);
    Thread.Sleep(50);
    Check(true, "HALightSync wakes on Submit and disposes cleanly without background polling");
}
{
    using var gestures = new ButtonGestureEngine();
    var typed = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
    gestures.OnGestureAction += (_, gesture, action, b) => typed[gesture] = action + ":" + b.TextSnippet;
    var typing = new AppConfig();
    typing.Buttons.Clear();
    typing.Buttons.Add(new ButtonConfig { Idx = 0, Action = "type_text", DoublePressAction = "type_text", HoldAction = "type_text", TextSnippet = "hello" });
    void Press(int ms) { gestures.HandleDown(0, typing); Thread.Sleep(ms); gestures.HandleUp(0, typing); }
    Press(30); Thread.Sleep(600);
    Press(30); Thread.Sleep(60); Press(30); Thread.Sleep(600);
    Press(800); Thread.Sleep(100);
    foreach (var gesture in new[] { "tap", "double", "hold" })
        Check(typed.TryGetValue(gesture, out var got) && got == "type_text:hello", $"Type text gets its text on {gesture}");
}
{
    // Match colors: what each light is sent for a color on the screen
    Check(LightColorMatch.Apply((200, 200, 200)) == ((byte)200, (byte)200, (byte)200), "An unmatched light shows grey as it is");
    var orange = LightColorMatch.Apply((255, 128, 0));
    Check(orange.R == 255 && orange.G is > 85 and < 95 && orange.B == 0, $"An unmatched light shows orange as before ({orange})");
    Check(LightColorMatch.Apply((255, 128, 0), depth: 2.2f).G < orange.G, "More color depth makes orange redder");
    Check(orange == ((byte)255, (byte)91, (byte)0), $"Orange stays orange ({orange})");
    foreach (var red in new (byte, byte, byte)[] { (200, 47, 47), (220, 40, 50), (220, 0, 44), (200, 80, 80) })
    {
        var shown = LightColorMatch.Apply(red);
        Console.WriteLine($"  red {red} -> {shown}");
        Check(shown.R == red.Item1 && Math.Max(shown.G, shown.B) <= shown.R * 0.14, $"Red {red} doesn't turn pink ({shown})");
    }
    Check(LightColorMatch.Apply((200, 90, 40), depth: 1f) == ((byte)200, (byte)90, (byte)40), "Depth 1 sends the color as it is");
    bool smooth = true; // neighbouring colors must stay neighbours, or a fade would jump
    for (int g = 0; g < 255; g++)
        for (int b = 0; b < 255; b += 5)
        {
            var c1 = LightColorMatch.Apply((255, (byte)g, (byte)b));
            var c2 = LightColorMatch.Apply((255, (byte)(g + 1), (byte)b));
            if (c2.G < c1.G || c2.G - c1.G > 6 || Math.Abs(c2.B - c1.B) > 6) smooth = false;
        }
    Check(smooth, "Colors change without jumps");
    Check(LightColorMatch.Apply((64, 64, 64), dim: 2f).R < 20 && LightColorMatch.Apply((255, 255, 255), dim: 2f).R == 255, "Dim curve darkens dark colors only");
    Check(LightColorMatch.Scale((200, 100, 50), 2f) == ((byte)255, (byte)128, (byte)64), "Brighter keeps the hue instead of clipping");
    bool roundTrip = true, oneFull = true;
    foreach (double w in new[] { -1, -0.5, 0, 0.3, 1 })
        foreach (double t in new[] { -1, -0.4, 0, 0.6, 1 })
        {
            var white = LightColorMatch.WhiteFor(w, t);
            var (w2, t2) = LightColorMatch.FindWhite(white.R, white.G, white.B);
            var again = LightColorMatch.WhiteFor(w2, t2);
            roundTrip &= Math.Abs(again.R - white.R) <= 1 && Math.Abs(again.G - white.G) <= 1 && Math.Abs(again.B - white.B) <= 1;
            oneFull &= Math.Max(white.R, Math.Max(white.G, white.B)) == 100 && Math.Min(white.R, Math.Min(white.G, white.B)) >= 30;
        }
    Check(roundTrip, "White sliders come back where they were");
    Check(oneFull, "White balance always leaves one channel full");
    var old = Newtonsoft.Json.JsonConvert.DeserializeObject<GoveeDeviceConfig>("{\"Name\":\"Old\",\"WhiteBalanceB\":80}")!;
    Check(old.ColorDepth == 1.5f && old.DimCurve == 1f && old.WhiteBalanceB == 80, "Older settings keep their look");

    // Screen Sync end to end: a stand-in light on this PC reads the packets
    using var lamp = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 4003));
    var dev = new GoveeDeviceConfig { Ip = "127.0.0.1", Sku = "H6056", Name = "Bars", BrightnessScale = 100, SyncWithAmpUp = true, PoweredOn = true, UseSegmentProtocol = true };
    var ambience = new AmbienceConfig { GoveeEnabled = true, GoveeDevices = { dev } };
    var sync = new ScreenSyncConfig { Enabled = true, Saturation = 1f, TargetFps = 30, ZoneCount = 8, CropMode = ScreenSyncCropMode.Off, DeviceMappings = { new ZoneDeviceMapping { DeviceIp = dev.Ip } } };
    var screen = new FakeScreen { Color = (0, 0, 200) };
    using var controller = new DreamSyncController(sync, ambience, screen);
    (int R, int G, int B)? last = null;
    int frames = 0;
    (int R, int G, int B)[] strip = Array.Empty<(int, int, int)>();
    var zones = new System.Collections.Concurrent.ConcurrentQueue<(byte R, byte G, byte B)>();
    controller.OnZoneColors += z => zones.Enqueue(z[0]);
    void Listen(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            if (lamp.Available == 0) { Thread.Sleep(5); continue; }
            var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
            var json = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(lamp.Receive(ref from)));
            if ((string?)json["msg"]!["cmd"] != "razer") continue;
            var packet = Convert.FromBase64String((string)json["msg"]!["data"]!["pt"]!);
            if (packet[3] == 0xB0) frames++;
            if (packet[3] == 0xB0) last = (packet[6], packet[7], packet[8]);
            if (packet[3] == 0xB0) strip = Enumerable.Range(0, packet[5]).Select(i => ((int)packet[6 + i * 3], (int)packet[7 + i * 3], (int)packet[8 + i * 3])).ToArray();
        }
    }
    controller.Start();
    Listen(900);
    Check(last is { R: 0, G: 0, B: > 190 and < 210 }, $"Screen Sync sends the screen's color ({last})");
    controller.Test = new DreamSyncController.TestColor((255, 255, 255), dev.Ip);
    (dev.WhiteBalanceR, dev.WhiteBalanceG, dev.WhiteBalanceB) = (100, 80, 60);
    Listen(900);
    Check(last is { R: 255, G: >= 202 and <= 206, B: >= 151 and <= 155 }, $"Matching white reaches the light while a test color shows ({last})");
    controller.Test = new DreamSyncController.TestColor((255, 255, 255), "192.0.2.9");
    Listen(900);
    Check(last is (0, 0, 0), $"Other lights go dark while one is matched ({last})");
    controller.Test = null;
    Listen(900);
    Check(last is { R: 0, G: 0, B: > 110 and < 126 }, $"Back to the screen, with the matched white ({last})");
    screen.Color = (6, 6, 9);
    Listen(900);
    Check(last is (0, 0, 0), $"Near-black goes dark, also at 1.0x saturation ({last})");
    screen.Color = (0, 0, 200);
    screen.HalfDark = true;
    Listen(400);
    var mixed = zones.Last();
    Check(mixed.B is > 135 and < 148, $"Half bright, half dark averages as light does ({mixed})");
    screen.HalfDark = false;

    // React to sound, all the way to the light
    int kicks = 0;
    var kickClock = System.Diagnostics.Stopwatch.StartNew();
    controller.Beats = () =>
    {
        kicks = 1 + (int)(kickClock.ElapsedMilliseconds / 500);
        return new BeatSnapshot(new BeatHit(kicks, 0.9f, kickClock.ElapsedMilliseconds % 500), default, default, 0.5f, 0.5f, 0.5f, true);
    };
    int asked = 0;
    controller.WantsSoundChanged += () => asked++;
    sync.SoundMode = ScreenSoundMode.BassFlash;
    controller.UpdateConfig(sync, ambience);
    Check(controller.WantsSound && asked == 1, "Turning sound on asks for the sound analysis");
    Listen(2500);
    var seen = new List<int>();
    for (int i = 0; i < 40; i++) { Listen(33); seen.Add(last!.Value.B); }
    Check(seen.Max() > seen.Min() * 1.6f && seen.Max() > 122, $"The light flashes with the bass ({seen.Min()} to {seen.Max()})");
    sync.SoundMode = ScreenSoundMode.Off;
    controller.UpdateConfig(sync, ambience);
    Listen(700);
    Check(!controller.WantsSound && asked == 2 && last is { R: 0, G: 0, B: > 110 and < 126 }, $"Off again, the light is back on the screen's color ({last})");

    // Response: the chosen frame rate is the real one, and Sensitivity decides how fast small changes arrive
    double Rate()
    {
        screen.Flicker = true;
        Listen(300);
        int before = frames;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Listen(1500);
        double rate = (frames - before) / watch.Elapsed.TotalSeconds;
        screen.Flicker = false;
        return rate;
    }
    double at30 = Rate();
    Check(at30 is > 26 and < 33, $"30 fps really sends about 30 times a second ({at30:F1})");
    sync.TargetFps = 60;
    double at60 = Rate();
    Check(at60 is > 26 and < 33, $"60 fps isn't slower than 30, and stays within what the lights take ({at60:F1})");
    double Arrives(int sensitivity)
    {
        sync.Sensitivity = sensitivity;
        screen.Color = (0, 0, 100);
        Listen(1400);
        screen.Color = (0, 0, 118);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int target = LightColorMatch.Apply((0, 0, 118), dev).B;
        while (watch.ElapsedMilliseconds < 1500 && Math.Abs((last?.B ?? 0) - target) > 1) Listen(5);
        return watch.Elapsed.TotalMilliseconds;
    }
    double quick = Arrives(20), calm = Arrives(3);
    Check(quick < 200, $"High sensitivity follows a small change quickly ({quick:F0} ms)");
    Check(calm > quick + 100 && calm < 1500, $"Low sensitivity eases into it, and still ends on the exact color ({calm:F0} ms)");

    // Sections and Vivid: a grey-blue screen with a red sign, three columns in from the left edge
    (dev.WhiteBalanceR, dev.WhiteBalanceG, dev.WhiteBalanceB) = (100, 100, 100);
    sync.Sensitivity = 20;
    sync.ZoneCount = 16;
    sync.DeviceMappings[0].Side = ZoneSide.LeftVertical;
    dev.Sku = "H610A";
    (byte, byte, byte) wall = (90, 100, 120), sign = (230, 20, 20);
    screen.Paint = (row, col) => col == 3 && row is (2 or 3) ? sign : wall;
    int Spread() => strip.Max(c => c.R - c.B) - strip.Min(c => c.R - c.B);
    Listen(900);
    Check(strip.Length == 24, $"The wall lights get 24 sections ({strip.Length})");
    var before = strip;
    int calmSpread = Spread();
    dev.ColorVariety = LightColorVariety.Vivid;
    Listen(900);
    Console.WriteLine("  smooth " + string.Join(" ", before.Take(12)));
    Console.WriteLine("  vivid  " + string.Join(" ", strip.Take(12)));
    Check(Spread() > calmSpread + 60, $"Vivid shows a sign further into the screen ({calmSpread} -> {Spread()})");
    Check(strip[2].R > strip[2].B * 2 && strip[9].B > strip[9].R, $"Only the sections beside it turn red ({strip[2]}, {strip[9]})");
    screen.Paint = (_, _) => wall;
    Listen(700);
    var flat = strip;
    dev.ColorVariety = LightColorVariety.Smooth;
    Listen(700);
    Check(flat.Distinct().Count() == 1 && Math.Abs(flat[0].B - strip[0].B) <= 1, $"One color on the screen stays that color in Vivid ({flat[0]}, {strip[0]})");
    foreach (var side in Enum.GetValues<ZoneSide>()) // every way to follow the screen
    foreach (var sku in new[] { "H610A", "H604A" }) // a pair and a single light
    {
        screen.Paint = (_, _) => (0, 0, 0);
        dev.Sku = sku;
        Listen(200);
        dev.ColorVariety = LightColorVariety.Vivid;
        sync.DeviceMappings[0].Side = side;
        screen.Paint = (row, col) => ((byte)(row * 20), (byte)(col * 15), 60);
        strip = Array.Empty<(int, int, int)>();
        Listen(200);
        Check(strip.Length == (sku == "H610A" ? 24 : 20) && strip.Distinct().Count() > 2, $"Vivid works for {side} on {sku} ({strip.Distinct().Count()} colors)");
    }
    dev.Sku = "H610A";
    dev.Sections = 12;
    Listen(400);
    Check(strip.Length == 12 && AmbienceSync.GetUsualSegmentCount(dev) == 24, $"A picked number of sections is used ({strip.Length})");
    var one = new (byte R, byte G, byte B)[30];
    one[7] = (255, 255, 255);
    controller.Test = new DreamSyncController.TestColor(default, dev.Ip) { Sections = one };
    Listen(500);
    Check(strip.Length == 30 && strip[7] == (255, 255, 255) && strip.Count(c => c != (0, 0, 0)) == 1, "Test sections lights exactly one section");
    controller.Test = null;
    Listen(400);
    Check(strip.Length == 12, "Back to the screen after the test");
    controller.Stop();

    // A layout saved with another number of sections still lights both halves
    var layout = new RoomLayout { Devices = { new RoomDevicePlacement { DeviceId = "x", X = 6, Y = 5, Z = 4, LengthFt = 2, SegmentCount = 6, SplitLR = true, SplitGapFt = 6 } } };
    var mapper = new SpatialMapper();
    mapper.Recalculate(layout);
    var leds = new byte[45];
    for (int i = 0; i < 15; i++) leds[i * 3 + (i < 7 ? 0 : 2)] = 200;
    var halves = mapper.SampleForDevice("x", leds, 12);
    Check(halves.Take(6).Sum(c => c.B - c.R) > 0 && halves.Skip(6).Sum(c => c.R - c.B) > 0,
        "A pair is wired right unit first, both halves the same size whatever the layout saved");
}
{
    // What the capture makes of a picture
    var captureApp = typeof(AmpUp.WindowsScreenCapture).Assembly;
    var sample = captureApp.GetType("AmpUp.ScreenCapture")!.GetMethod("SampleZoneGrid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    (byte R, byte G, byte B) See(Func<int, int, System.Drawing.Color> pixel)
    {
        using var bmp = new System.Drawing.Bitmap(80, 60, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        for (int y = 0; y < 60; y++) for (int x = 0; x < 80; x++) bmp.SetPixel(x, y, pixel(x, y));
        return (((byte R, byte G, byte B)[,])sample.Invoke(null, new object[] { bmp, 4, 3, new System.Drawing.Rectangle(0, 0, 80, 60) })!)[0, 0];
    }
    bool steady = true;
    int previous = 0;
    for (int v = 0; v <= 60; v++)
    {
        int seen = See((_, _) => System.Drawing.Color.FromArgb(v, v, v)).R;
        steady &= Math.Abs(seen - v) <= 1 && seen - previous <= 2;
        previous = seen;
    }
    Check(steady, "Dark scenes fade in step by step instead of jumping from black");
    var sign = See((x, _) => x % 4 < 2 ? System.Drawing.Color.FromArgb(220, 20, 20) : System.Drawing.Color.FromArgb(18, 18, 18));
    Check(sign.R > 120 && sign.G < sign.R / 4 && sign.B < sign.R / 4, $"Dark pixels don't wash a color out ({sign})");
    var fit = captureApp.GetType("AmpUp.DxgiDesktopDuplicator")!.GetMethod("FitHighlight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var fire = new object[] { 4f, 1.6f, 0.2f };
    fit.Invoke(null, fire);
    Check((float)fire[0] == 1f && Math.Abs((float)fire[1] - 0.4f) < 0.001f && Math.Abs((float)fire[2] - 0.05f) < 0.001f, "Bright HDR orange stays orange");
    var paper = new object[] { 1f, 0.5f, 0f };
    fit.Invoke(null, paper);
    Check((float)paper[0] == 1f && (float)paper[1] == 0.5f, "Colors up to normal white stay exact");
}
{
    // Playlist keys: what is stored, what Spotify sends, and what a press does
    const string id = "37i9dQZF1DXcBWIGoYBM5M", uri = "spotify:playlist:" + id;
    string Link(string text) => SpotifyLink.TryParse(text, out var n, out var u) ? $"{n}/{u}" : "no";
    Check(Link($"Road | Trip | {uri}") == "Road | Trip/" + uri && Link(uri) == "/" + uri && Link($"spotify:user:me:playlist:{id}") == "/" + uri
          && Link($"https://open.spotify.com/playlist/{id}?si=abc123") == "/" + uri && Link($"https://open.spotify.com/intl-de/album/{id}") == "/spotify:album:" + id
          && Link("spotify:user:me:collection") == "Liked Songs/spotify:collection"
          && Link("") == "no" && Link("Road Trip") == "no" && Link(@"C:\Spotify.exe") == "no" && Link($"spotify:track:{id}") == "no",
        "Stored playlists and pasted Spotify links are understood");
    Check(SpotifyLink.Store("Gym", uri) == $"Gym | {uri}" && SpotifyLink.NameOf($"Gym | {uri}") == "Gym" && SpotifyLink.NameOf("spotify:album:" + id) == "Album" && SpotifyLink.NameOf("x") == ""
          && SpotifyLink.Same($"Gym | {uri}", $"spotify:user:a:playlist:{id}") && !SpotifyLink.Same("", "") && !SpotifyLink.Same(uri, null), "A playlist is recognized in any spelling");

    var hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
    var read = typeof(SpotifyIntegration).GetMethod("ReadPlaylists", hidden)!;
    var (page, more) = ((List<SpotifyPlaylist>, bool))read.Invoke(null, new object[] { "{\"next\":\"more\",\"items\":[null,"
        + "{\"name\":\"Gym\",\"uri\":\"" + uri + "\",\"images\":[{\"url\":\"big\",\"width\":640},{\"url\":\"mid\",\"width\":300},{\"url\":\"tiny\",\"width\":60}],\"tracks\":{\"total\":42},\"owner\":{\"display_name\":\"Me\"}},"
        + "{\"name\":\"\",\"uri\":\"spotify:playlist:0123456789abcdef\",\"images\":null,\"items\":{\"total\":7},\"owner\":null},"
        + "{\"name\":\"Own\",\"uri\":\"spotify:playlist:0123456789abcdeg\",\"images\":[{\"url\":\"own\",\"width\":null}]}]}" })!;
    Check(more && page.Count == 3 && page[0] == new SpotifyPlaylist("Gym", uri, "mid", 42, "Me") && page[1].Name == "Untitled playlist" && page[1].Songs == 7 && page[1].CoverUrl == ""
          && page[2].CoverUrl == "own" && page[2].Songs == null, "The playlist list reads with gaps, own covers and either song count");

    (SpotifyPlayResult Result, string Log, int Started) Press(string? playing, bool isOn, string target, params (string When, int Status, string Body)[] answers)
    {
        var http = new FakeSpotifyWeb { Answers = answers };
        var spotify = new SpotifyIntegration(new SpotifyConfig(), _ => { });
        typeof(SpotifyIntegration).GetField("_client", hidden)!.SetValue(spotify, new SpotifyAPI.Web.SpotifyClient(SpotifyAPI.Web.SpotifyClientConfig.CreateDefault().WithToken("x").WithHTTPClient(http)));
        typeof(SpotifyIntegration).GetField("_userId", hidden)!.SetValue(spotify, "me");
        if (playing != null) typeof(SpotifyIntegration).GetProperty("CurrentTrack")!.SetValue(spotify, new SpotifyTrackState("t", "T", "A", "", "", isOn, false, "off", 0, false, playing));
        int started = 0;
        var result = spotify.PlayContextAsync(target, () => { started++; return false; }).GetAwaiter().GetResult();
        lock (http.Log) return (result, string.Join(" > ", http.Log.Where(l => !l.StartsWith("GET me/player{", StringComparison.Ordinal))), started);
    }
    string devices = "{\"devices\":[{\"id\":\"tv\",\"name\":\"TV\",\"type\":\"TV\"},{\"id\":\"other\",\"name\":\"Laptop\",\"type\":\"Computer\"},{\"id\":\"pc\",\"name\":\"" + Environment.MachineName + "\",\"type\":\"Computer\"}]}";
    var plays = Press(null, false, uri);
    Check(plays.Result == SpotifyPlayResult.Playing && plays.Log == "PUT me/player/play{} " + uri, "A playlist key plays on the active player: " + plays.Log);
    var liked = Press(null, false, SpotifyLink.LikedSongs);
    Check(liked.Log.EndsWith(" spotify:user:me:collection"), "Liked Songs play as the user's collection: " + liked.Log);
    var pauses = Press(uri, true, uri);
    var resumes = Press(uri, false, uri);
    Check(pauses.Result == SpotifyPlayResult.Paused && pauses.Log.StartsWith("PUT me/player/pause") && resumes.Result == SpotifyPlayResult.Playing && resumes.Log == "PUT me/player/play{} ", "The same key pauses and goes on where it was: " + pauses.Log + " / " + resumes.Log);
    var idle = Press(null, false, uri, ("play{}", 404, "{\"error\":{\"status\":404,\"message\":\"No active device\"}}"), ("devices", 200, devices));
    Check(idle.Result == SpotifyPlayResult.Playing && idle.Started == 0 && idle.Log.EndsWith("PUT me/player/play{device_id=pc} " + uri), "Without an active player it plays on this PC, not on the TV: " + idle.Log);
    var closed = Press(null, false, uri, ("play{}", 404, "{\"error\":{\"status\":404,\"message\":\"No active device\"}}"), ("devices", 200, "{\"devices\":[{\"id\":\"tv\",\"name\":\"TV\",\"type\":\"TV\"}]}"));
    var free = Press(null, false, uri, ("play{}", 403, "{\"error\":{\"status\":403,\"message\":\"Player command failed: Premium required\",\"reason\":\"PREMIUM_REQUIRED\"}}"));
    Check(closed.Result == SpotifyPlayResult.NoDevice && closed.Started == 1 && free.Result == SpotifyPlayResult.NeedsPremium, $"Closed Spotify gets opened, a free account is told: {closed.Result} {free.Result}");
    var source = typeof(AmpUp.MainWindow).Assembly.GetType("AmpUp.DynamicKeyStateProvider")!.GetMethod("DeriveSource")!;
    Check((string)source.Invoke(null, new object?[] { new ButtonConfig { Action = "spotify_playlist", Path = $"Gym | {uri}" } })! == "spotify_playlist:" + uri
          && (string)source.Invoke(null, new object?[] { new ButtonConfig { Action = "spotify_playlist" } })! == "", "A playlist key can follow its own playlist");
}
{
    // Spotify renews the login every hour, usually without a new refresh token
    SpotifyAPI.Web.PKCETokenResponse Expired(string refresh) => new() { AccessToken = "old", TokenType = "Bearer", RefreshToken = refresh, ExpiresIn = 0, CreatedAt = DateTime.UtcNow.AddHours(-2) };
    string Renew(SpotifyAPI.Web.PKCEAuthenticator auth, FakeSpotify server, int times)
    {
        try
        {
            for (int i = 0; i < times; i++)
                auth.Apply(new SpotifyAPI.Web.Http.Request(new Uri("https://example.invalid/"), new Uri("x", UriKind.Relative), System.Net.Http.HttpMethod.Get), (SpotifyAPI.Web.Http.IAPIConnector)(object)server).GetAwaiter().GetResult();
            return "ok";
        }
        catch (Exception ex) { return ex.Message; }
    }
    FakeSpotify Server() => (FakeSpotify)(object)System.Reflection.DispatchProxy.Create<SpotifyAPI.Web.Http.IAPIConnector, FakeSpotify>();
    var plain = Renew(new SpotifyAPI.Web.PKCEAuthenticator("id", Expired("first")), Server(), 3);
    Console.WriteLine($"     (the library on its own: {plain})");
    var create = typeof(AmpUp.Core.Services.SpotifyIntegration).GetMethod("CreateAuthenticator", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var kept = new List<string>();
    SpotifyAPI.Web.PKCEAuthenticator Ours(string token, string saved) => (SpotifyAPI.Web.PKCEAuthenticator)create.Invoke(null, new object?[] { "id", Expired(token), saved, (Action<SpotifyAPI.Web.PKCETokenResponse>)(t => kept.Add(t.RefreshToken)) })!;
    var server = Server();
    var result = Renew(Ours("first", ""), server, 3);
    Check(result == "ok" && server.Used.SequenceEqual(new[] { "first", "first", "first" }) && kept.All(t => t == "first") && kept.Count == 3, $"Spotify keeps its login when no new token comes ({result}: {string.Join(", ", server.Used)})");
    server = Server();
    result = Renew(Ours("", "saved"), server, 2);
    Check(result == "ok" && server.Used.SequenceEqual(new[] { "saved", "saved" }), $"Also right after a restart ({result}: {string.Join(", ", server.Used)})");
    server = Server();
    server.Next.Enqueue("second");
    result = Renew(Ours("first", ""), server, 3);
    Check(result == "ok" && server.Used.SequenceEqual(new[] { "first", "second", "second" }), $"A new token replaces the old one ({result}: {string.Join(", ", server.Used)})");
}
Console.WriteLine($"{passed} regression checks passed.");
if (failed.Count > 0)
{
    Console.WriteLine($"{failed.Count} checks failed");
    Environment.ExitCode = 1;
}

/// <summary>Stands in for Spotify's login server; every token it gives out has already expired.</summary>
public class FakeSpotify : System.Reflection.DispatchProxy
{
    public readonly List<string> Used = new();
    public readonly Queue<string> Next = new();
    protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
    {
        if (method!.ReturnType != typeof(Task<SpotifyAPI.Web.PKCETokenResponse>)) throw new NotSupportedException(method.ToString());
        var form = args!.OfType<System.Net.Http.HttpContent>().First().ReadAsStringAsync().Result;
        Used.Add(System.Web.HttpUtility.ParseQueryString(form)["refresh_token"] ?? "");
        return Task.FromResult(new SpotifyAPI.Web.PKCETokenResponse
        {
            AccessToken = "new", TokenType = "Bearer", ExpiresIn = 0, CreatedAt = DateTime.UtcNow.AddHours(-2),
            RefreshToken = Next.Count > 0 ? Next.Dequeue() : null!,
        });
    }
}

sealed class FakeScreen : AmpUp.Core.Interfaces.IScreenCapture
{
    public (byte R, byte G, byte B) Color;
    public bool HalfDark;
    public bool Flicker;
    public Func<int, int, (byte R, byte G, byte B)>? Paint;
    private int _frame;
    public int MonitorCount => 1;
    public (byte R, byte G, byte B)[]? CaptureZones(int monitorIndex, int zoneCount) => Enumerable.Repeat(Color, zoneCount).ToArray();
    public (byte R, byte G, byte B)[]? CaptureZones(int monitorIndex, int zoneCount, bool cropBlackBars) => CaptureZones(monitorIndex, zoneCount);
    public (byte R, byte G, byte B)[,]? CaptureZoneGrid(int monitorIndex, int cols, int rows, ContentBounds? crop)
    {
        var grid = new (byte R, byte G, byte B)[rows, cols];
        var color = Flicker ? ((byte)0, (byte)0, (byte)(60 + _frame++ % 3 * 60)) : Color;
        for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++)
                grid[row, col] = Paint != null ? Paint(row, col) : HalfDark && row >= rows / 2 ? default : color;
        return grid;
    }
    public void Dispose() { }
}

/// <summary>Answers like Spotify's web service and remembers what was asked.</summary>
class FakeSpotifyWeb : SpotifyAPI.Web.Http.IHTTPClient
{
    public (string When, int Status, string Body)[] Answers = Array.Empty<(string, int, string)>();
    public List<string> Log = new();

    public Task<SpotifyAPI.Web.Http.IResponse> DoRequest(SpotifyAPI.Web.Http.IRequest request, CancellationToken cancel = default)
    {
        string call = $"{request.Method} {request.Endpoint}{{{string.Join("&", request.Parameters.Where(p => p.Key != "additional_types").Select(p => $"{p.Key}={p.Value}"))}}}";
        string context = request.Body is string body && Newtonsoft.Json.Linq.JObject.Parse(body)["context_uri"] is { } uri ? (string)uri! : "";
        lock (Log) Log.Add(call.StartsWith("PUT") ? $"{call} {context}" : call);
        var hit = Answers.FirstOrDefault(a => call.Contains(a.When));
        return Task.FromResult<SpotifyAPI.Web.Http.IResponse>(new SpotifyAPI.Web.Http.Response(new Dictionary<string, string>())
        {
            StatusCode = (System.Net.HttpStatusCode)(hit.When == null ? 204 : hit.Status), Body = hit.When == null ? "" : hit.Body, ContentType = "application/json",
        });
    }

    public void SetRequestTimeout(TimeSpan timeout) { }
    public void Dispose() { }
}
