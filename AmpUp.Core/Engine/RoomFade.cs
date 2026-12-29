namespace AmpUp.Core.Engine;

/// <summary>What the room lights showed last, before music was laid over it.</summary>
public sealed record RoomPicture(byte[] Frame, RoomScene? Scene, long Tick, string? Effect);

/// <summary>The picture a new one is fading in over.</summary>
/// <param name="Amount">How far the new one is in, 0–1.</param>
public sealed record SceneUnder(RoomScene Scene, float Amount);

/// <summary>
/// Blends from one room effect into the next. The old one keeps moving while it goes. Painted effects are blended
/// section by section; a plain 15-LED effect takes part as a strip, so any two effects can fade into each other.
/// </summary>
public sealed class RoomFade
{
    /// <summary>Quick browsing starts fades on top of fades; older ones than this no longer show.</summary>
    private const int MostLayers = 3;

    private readonly RoomPicture _from;
    private readonly RoomScene? _old;
    private readonly float _seconds, _rate;
    private readonly long _start;

    /// <param name="speed">The speed setting (1–100) the old effect ran at.</param>
    public RoomFade(RoomPicture from, float seconds, int speed, long now)
    {
        (_from, _seconds, _start) = (from, seconds, now);
        _rate = RgbController.SceneRate(speed);
        _old = from.Scene is { } scene ? Trim(scene, MostLayers) : null;
    }

    public bool IsDone(long now) => now - _start >= _seconds * 1000f;

    /// <summary>The frame and the scene to show now. The scene is null only when neither effect has one.</summary>
    public (byte[] Frame, RoomScene? Scene) Apply(byte[] frame, RoomScene? scene, long now)
    {
        float elapsed = Math.Max(0, now - _start) / 1000f, at = Math.Clamp(elapsed / _seconds, 0f, 1f);
        float amount = at * at * (3f - 2f * at);
        var mixed = new byte[45];
        for (int i = 0; i < 45; i++) mixed[i] = (byte)(_from.Frame[i] + (frame[i] - _from.Frame[i]) * amount + 0.5f);
        if (_old == null && scene == null) return (mixed, null);

        var old = _old is { } o ? o with { Time = o.Time + elapsed * _rate } : RoomScene.FromStrip(_from.Frame);
        var next = scene ?? RoomScene.FromStrip((byte[])frame.Clone());
        return (mixed, next with { Under = new SceneUnder(old, amount) });
    }

    private static RoomScene Trim(RoomScene scene, int layers) =>
        scene.Under == null ? scene
        : layers <= 1 ? scene with { Under = null }
        : scene with { Under = scene.Under with { Scene = Trim(scene.Under.Scene, layers - 1) } };
}
