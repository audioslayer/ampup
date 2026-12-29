using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>User settings for <see cref="MusicReactiveRenderer"/>.</summary>
/// <param name="Style">How hits are drawn.</param>
/// <param name="Sensitivity">1–100. Low = gentle glow with soft swells, high = dark room with full punches.</param>
/// <param name="Speed">1–100. Sets fade length, wave speed, color movement and how often a hit may fire.</param>
/// <param name="MultiColor">True = a moving spread of colors; false = the room effect's own colors.</param>
public readonly record struct MusicReactiveSettings(
    MusicReactiveStyle Style, int Sensitivity, int Speed, bool MultiColor);

/// <summary>
/// Turns beats into room light. Bass Flash lights the whole room on bass hits only. In the other
/// styles kicks swell brightness and move the colors along, snares and vocals send a wave through
/// the room, and hats add sparkle. With no music playing it relaxes to a
/// calm glow. Time based, so it looks the same at any frame rate. Not thread-safe: one render
/// thread only.
/// </summary>
public sealed class MusicReactiveRenderer
{
    private const int Leds = 15;
    private const float Center = (Leds - 1) / 2f;

    private sealed class Wave
    {
        public float Distance, Strength;
        public bool Inward;
    }

    /// <summary>Accepts a band's hits: strong enough, and not too soon after the last one.</summary>
    private struct HitGate
    {
        private int _handled;
        private bool _primed;
        private float _wait;

        public void Advance(float dt) => _wait = Math.Max(0f, _wait - dt);

        public bool Accept(BeatHit hit, float minStrength, float gap)
        {
            if (!_primed) { _primed = true; _handled = hit.Count; return false; }
            if (hit.Count == _handled || hit.Strength < minStrength) return false;
            _handled = hit.Count;
            if (_wait > 0f || hit.AgeMs > 150f) return false;
            _wait = gap;
            return true;
        }
    }

    private readonly List<Wave> _waves = new();
    private readonly float[] _sparkle = new float[Leds];
    private readonly Random _random = new();
    private HitGate _kickGate, _snareGate, _hatGate;
    private float _kick, _kickTarget, _snare, _snareTarget;
    private float _loudness, _calm = 1f, _sinceKick = 10f;
    private float _shift, _shiftTarget; // color travel, in LEDs
    private float _dropHue = 200f, _dropFrom = 200f, _dropMix = 1f;
    private float _flow;
    private int _side = 1;
    private readonly float[] _sides = new float[2], _sideTargets = new float[2];
    private float _energy, _burst, _quiet;

    private sealed class Comet
    {
        public float At, Strength, Hue;
        public int Way;
    }

    private readonly List<Comet> _comets = new();

    /// <summary>The last frame as light only, to put on a room scene. Null when the style has its own colors.</summary>
    public BeatLight? Light { get; private set; }

    /// <param name="frame">45 bytes: 15 LEDs × RGB from the room effect.</param>
    /// <param name="beat">Latest reading from <see cref="BeatTracker"/>.</param>
    /// <param name="settings">Style, sensitivity, speed and color mode.</param>
    /// <param name="dt">Seconds since the previous frame.</param>
    public byte[] Render(byte[] frame, BeatSnapshot beat, MusicReactiveSettings settings, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        var style = settings.Style;
        float sense = Math.Clamp(settings.Sensitivity, 1, 100) / 100f;
        // 1% = 0.15, 50% = 0.45, 100% = 1.4
        float tempo = 0.45f * MathF.Pow(2f, (Math.Clamp(settings.Speed, 1, 100) / 100f - 0.5f) * 3.2f);

        bool bassOnly = style == MusicReactiveStyle.BassFlash;

        float minStrength = (bassOnly ? 0.40f : 0.55f) * (1f - sense * 0.9f);
        // A flash must land on every bass hit, so it only drops near-doubles
        float gap = (bassOnly ? 0.08f : 0.16f) / tempo;
        // Sensitivity trades a steady glow for contrast, so every step of the slider shows
        float rest = 0.42f - sense * 0.38f;
        float depth = 0.12f + sense * 0.88f;
        if (bassOnly)
        {
            rest = 0.24f - sense * 0.22f;
            depth = 0.35f + sense * 0.65f;
        }

        Advance(dt, tempo, bassOnly);

        _sinceKick += dt;
        if (_kickGate.Accept(beat.Kick, minStrength, gap))
        {
            _sinceKick = 0f;
            _kickTarget = 0.45f + 0.55f * beat.Kick.Strength;
            _shiftTarget += bassOnly ? 2.5f : 0.8f + tempo * 2f;
            OnKick(style, _kickTarget);
        }
        if (_snareGate.Accept(beat.Snare, minStrength, gap * 1.5f) && !bassOnly)
        {
            _snareTarget = 0.45f + 0.55f * beat.Snare.Strength;
            if (style is MusicReactiveStyle.Groove or MusicReactiveStyle.Waves) Launch(_snareTarget, inward: style == MusicReactiveStyle.Waves);
        }
        if (_hatGate.Accept(beat.Hat, minStrength, gap * 0.7f) && !bassOnly)
            _sparkle[_random.Next(Leds)] = 0.4f + 0.6f * beat.Hat.Strength;

        float target = beat.Low * 0.5f + beat.Mid * 0.4f + beat.High * 0.1f;
        _loudness += (target - _loudness) * Ease(dt, (target > _loudness ? 0.10f : 0.25f) / tempo);
        // Wake fast with the music, relax slowly so short gaps inside a song stay dark
        _calm = beat.Playing
            ? _calm * MathF.Exp(-dt / 0.3f)
            : _calm + (1f - _calm) * Ease(dt, 1.6f);

        AdvanceStyle(style, beat, tempo, dt);

        // No kick for a while (vocals, acoustic, breakdowns): let the snare band lead instead
        float lead = Math.Clamp((_sinceKick - 1f) / 1.5f, 0f, 1f);
        float punch = bassOnly ? _kick : Math.Max(_kick, _snare * lead);
        float glow = bassOnly ? 0f : _loudness * 0.18f;

        var output = new byte[Leds * 3];
        var (levels, whites) = (new float[Leds], new float[Leds]);
        for (int led = 0; led < Leds; led++)
        {
            float wave = WaveAt(led);
            var (comet, cometHue) = CometAt(led);
            float hit = style switch
            {
                MusicReactiveStyle.BassFlash => punch,
                // Paint that keeps running through the room between the drops
                MusicReactiveStyle.ColorDrop => 0.30f + punch * 0.45f + _snare * 0.15f + 0.30f * MathF.Sin(led * 0.85f - _flow),
                MusicReactiveStyle.PingPong => SideAt(led) + _snare * 0.55f * MathF.Exp(-MathF.Pow((led - Center) / 2.6f, 2f)),
                MusicReactiveStyle.Comets => comet + _snare * 0.18f,
                MusicReactiveStyle.Energy => EnergyAt(led) * (0.55f + 0.45f * punch) + _burst,
                MusicReactiveStyle.Waves => punch * 0.12f + wave * 0.90f,
                _ => punch * 0.65f + wave * 0.45f,
            };
            hit = Math.Clamp(hit, 0f, 1f) * depth;
            float bright = Math.Clamp(rest + glow + hit, 0f, 1f);
            bright = bright * (1f - _calm) + Math.Max(bright, 0.55f) * _calm;

            // Waves carry a different color with them instead of only being brighter
            var (r, g, b) = settings.MultiColor
                ? LedColor.Hue(style switch
                {
                    MusicReactiveStyle.ColorDrop => Drop() + (led - Center) * 16f + 26f * MathF.Sin(led * 0.55f + _flow), // one mood, not one flat color
                    MusicReactiveStyle.PingPong => (led < Center ? 320f : 190f) + _shift * 9f + led * 9f,
                    MusicReactiveStyle.Comets => comet > 0.05f ? cometHue : (led + _shift) * 17f,
                    // Blue while it's quiet, over violet and red to gold when it's all in
                    MusicReactiveStyle.Energy => 215f + _energy * 180f + MathF.Abs(led - Center) * 25f,
                    _ => (led + _shift) * 17f + wave * depth * 70f,
                })
                : EffectColor(frame, style == MusicReactiveStyle.ColorDrop ? led * 0.35f + Drop() / 24f : led + _shift, hit);

            float white = 255f * depth * (_sparkle[led] * 0.30f + (style == MusicReactiveStyle.Comets ? comet * comet * comet * 0.35f : _burst * 0.35f));
            (levels[led], whites[led]) = (bright, white);
            output[led * 3] = LedColor.ToByte(r * bright + white);
            output[led * 3 + 1] = LedColor.ToByte(g * bright + white);
            output[led * 3 + 2] = LedColor.ToByte(b * bright + white);
        }
        // Multicolor brings its own colors, so there is no picture to light up
        Light = settings.MultiColor ? null : new BeatLight(levels, whites, style == MusicReactiveStyle.ColorDrop ? Drop() / 137.5f * 1.7f : 0f, Travels: style == MusicReactiveStyle.Comets);
        return output;
    }

    private void OnKick(MusicReactiveStyle style, float strength)
    {
        switch (style)
        {
            case MusicReactiveStyle.Waves:
                Launch(strength, inward: false);
                break;
            case MusicReactiveStyle.ColorDrop:
                _dropFrom = Drop();
                _dropHue = _dropFrom + 137.5f; // the golden angle: never close to one of the last colors
                _dropMix = 0f;
                break;
            case MusicReactiveStyle.PingPong:
                _side = 1 - _side;
                _sideTargets[_side] = strength;
                break;
            case MusicReactiveStyle.Comets:
                _side = 1 - _side;
                if (_comets.Count >= 4) _comets.RemoveAt(0);
                _comets.Add(new Comet { At = _side == 0 ? -1f : Leds, Way = _side == 0 ? 1 : -1, Strength = strength, Hue = _shiftTarget * 40f });
                break;
            case MusicReactiveStyle.Energy when _quiet > 0.8f && _energy > 0.12f:
                _burst = 0.9f; // the bass is back after a break
                break;
        }
    }

    private void AdvanceStyle(MusicReactiveStyle style, BeatSnapshot beat, float tempo, float dt)
    {
        _flow = (_flow + dt * tempo * 8f) % MathF.Tau;
        _dropMix += (1f - _dropMix) * Ease(dt, 0.05f / Math.Max(tempo, 0.2f) * 0.45f);
        for (int i = 0; i < 2; i++) Follow(ref _sides[i], ref _sideTargets[i], dt, 0.012f / tempo, 0.26f / tempo);
        for (int i = _comets.Count - 1; i >= 0; i--)
        {
            _comets[i].At += _comets[i].Way * dt * 34f * tempo;
            if (_comets[i].At is >= -2f and <= Leds + 1f) continue;
            // Bounces off the wall, a little weaker each time
            _comets[i].Way = _comets[i].At < 0f ? 1 : -1;
            _comets[i].At += _comets[i].Way * 2f;
            _comets[i].Strength *= 0.6f;
            if (_comets[i].Strength < 0.12f) _comets.RemoveAt(i);
        }
        _quiet = beat.Low > 0.25f ? 0f : _quiet + dt;
        _burst *= MathF.Exp(-dt / 0.35f);
        // Builds over seconds, holds through short breaks
        float full = beat.Playing ? Math.Clamp(beat.Low * 0.45f + beat.Mid * 0.55f + beat.High * 0.35f, 0f, 1f) : 0f;
        _energy += (full - _energy) * Ease(dt, (full > _energy ? 2.2f : 3.5f) * 0.45f / tempo);
    }

    private float Drop() => _dropFrom + (_dropHue - _dropFrom) * _dropMix;

    /// <summary>One half of the room, with a soft edge across the middle.</summary>
    private float SideAt(int led)
    {
        float right = Math.Clamp((led - Center) / 3f * 0.5f + 0.5f, 0f, 1f);
        return Math.Clamp(_sides[0] * (1f - right) + _sides[1] * right, 0f, 1f);
    }

    private (float Level, float Hue) CometAt(int led)
    {
        float level = 0f, hue = 0f;
        foreach (var comet in _comets)
        {
            float behind = (comet.At - led) * comet.Way;
            float glow = comet.Strength * (behind < 0f ? MathF.Exp(-behind * behind / 0.5f) : MathF.Exp(-behind / 2.6f));
            if (glow > level) (level, hue) = (glow, comet.Hue + behind * 9f);
        }
        return (level, hue);
    }

    private float EnergyAt(int led)
    {
        float reach = 1.2f + _energy * (Center + 2f);
        return Math.Clamp(reach - Math.Abs(led - Center), 0f, 1f) * (0.55f + 0.45f * _energy);
    }

    private void Advance(float dt, float tempo, bool bassOnly)
    {
        _kickGate.Advance(dt);
        _snareGate.Advance(dt);
        _hatGate.Advance(dt);
        // A flash snaps on at any speed; Speed only sets how long it fades
        Follow(ref _kick, ref _kickTarget, dt, bassOnly ? 0.008f : 0.012f / tempo, (bassOnly ? 0.10f : 0.16f) / tempo);
        Follow(ref _snare, ref _snareTarget, dt, 0.012f / tempo, 0.13f / tempo);
        for (int i = 0; i < Leds; i++) _sparkle[i] *= MathF.Exp(-dt * tempo / 0.07f);

        _shiftTarget += dt * tempo * 1.5f; // colors keep drifting between beats
        _shift += (_shiftTarget - _shift) * Ease(dt, 0.10f / tempo);
        if (_shift > 7200f) { _shift -= 7200f; _shiftTarget -= 7200f; } // full color circles; stays precise after days of music

        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            _waves[i].Distance += dt * 24f * tempo;
            _waves[i].Strength *= MathF.Exp(-dt * tempo / 0.45f);
            if (_waves[i].Distance > Center + 3f) _waves.RemoveAt(i);
        }
    }

    /// <summary>Rises to a hit, then fades. Times are in seconds.</summary>
    private static void Follow(ref float value, ref float target, float dt, float attack, float fade)
    {
        if (target > value) value += (target - value) * Ease(dt, attack);
        else value *= MathF.Exp(-dt / fade);
        if (value >= target * 0.92f) target = 0f;
    }

    private void Launch(float strength, bool inward)
    {
        if (_waves.Count >= 4) _waves.RemoveAt(0);
        _waves.Add(new Wave { Strength = strength, Inward = inward });
    }

    private float WaveAt(int led)
    {
        float fromCenter = Math.Abs(led - Center);
        float level = 0f;
        foreach (var wave in _waves)
        {
            float front = wave.Inward ? Center - wave.Distance : wave.Distance;
            float offset = (fromCenter - front) * (wave.Inward ? -1f : 1f);
            // Sharper leading edge, soft tail
            float width = offset > 0f ? 1.4f : 2.8f;
            level = Math.Max(level, wave.Strength * MathF.Exp(-offset * offset / (width * width)));
        }
        return level;
    }

    private static float Ease(float dt, float seconds) => 1f - MathF.Exp(-dt / seconds);

    /// <summary>The effect's color, with its dark spots lifted on a hit so the whole room takes part.</summary>
    private static (float R, float G, float B) EffectColor(byte[] frame, float position, float hit)
    {
        // Mirrored at the ends so moving the colors along never shows a seam
        const float last = Leds - 1;
        position %= last * 2f;
        if (position < 0f) position += last * 2f;
        if (position > last) position = last * 2f - position;
        var (r, g, b) = LedColor.Sample(frame, position);
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak <= 8f) return (r, g, b);
        float lift = 1f + (255f / peak - 1f) * hit * 0.75f;
        return (r * lift, g * lift, b * lift);
    }
}
