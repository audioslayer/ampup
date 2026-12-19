namespace AmpUp.Core.Engine;

/// <summary>One detected hit. <see cref="Count"/> goes up by one per hit; <see cref="Strength"/>
/// can keep rising for a few ms after the hit is first reported.</summary>
public readonly record struct BeatHit(int Count, float Strength, float AgeMs);

/// <summary>What the music is doing right now. Levels are 0–1 relative to the recent peak of each band.</summary>
public readonly record struct BeatSnapshot(
    BeatHit Kick, BeatHit Snare, BeatHit Hat,
    float Low, float Mid, float High, bool Playing,
    BeatHit Focus = default, float FocusLevel = 0f);

/// <summary>
/// Low-latency beat tracker. Splits the signal with biquad filters into kick / snare+vocal / hat
/// bands and follows each one in 5 ms blocks, so a hit is known within a few ms instead of after
/// an FFT window. Every band has its own auto gain, so quiet sources and multi-channel outputs
/// (where stereo music is averaged over 8 channels) react the same as loud ones.
/// <see cref="Process"/> runs on the capture thread; <see cref="Read"/> is safe from any thread.
/// </summary>
public sealed class BeatTracker
{
    private const float BlockMs = 5f;
    // WASAPI loopback stops delivering data when nothing plays, so old values must expire.
    private const int StaleMs = 200;

    private readonly object _lock = new();
    private readonly Band _low = new(release: 0.08f, floor: 0.0005f, refractoryMs: 130f);
    private readonly Band _mid = new(release: 0.12f, floor: 0.0005f, refractoryMs: 130f);
    private readonly Band _high = new(release: 0.20f, floor: 0.0002f, refractoryMs: 80f);
    // VU Fill's Beat Freq / Band Width window
    private readonly Band _focus = new(release: 0.08f, floor: 0.0002f, refractoryMs: 130f);
    private float _focusLow = 40f, _focusHigh = 180f;
    private int _sampleRate;
    private float _mixSumSq, _mixPeak;
    private int _blockSize;
    private int _blockPos;
    private long _lastBlockTick;

    /// <summary>Set up the filters for a capture format. Clears all state.</summary>
    public void Configure(int sampleRate)
    {
        lock (_lock)
        {
            _blockSize = sampleRate < 8000 ? 0 : Math.Max(1, (int)(sampleRate * BlockMs / 1000f));
            _blockPos = 0;
            _lastBlockTick = 0;
            _mixSumSq = _mixPeak = 0f;
            if (_blockSize == 0) return;
            _sampleRate = sampleRate;
            ConfigureFocus();
            float top = sampleRate * 0.45f;
            float hat = Math.Min(6500f, top);
            _low.Configure(Biquad.HighPass(sampleRate, 30f), Biquad.LowPass(sampleRate, 130f), Biquad.LowPass(sampleRate, 130f));
            _mid.Configure(Biquad.HighPass(sampleRate, 300f), Biquad.LowPass(sampleRate, Math.Min(3000f, top)), Biquad.Pass);
            _high.Configure(Biquad.HighPass(sampleRate, hat), Biquad.HighPass(sampleRate, hat), Biquad.Pass);
        }
    }

    /// <summary>Choose the frequency window reported as Focus. Cheap to call every frame.</summary>
    public void SetFocus(float lowHz, float highHz)
    {
        lock (_lock)
        {
            if (lowHz == _focusLow && highHz == _focusHigh) return;
            (_focusLow, _focusHigh) = (lowHz, highHz);
            ConfigureFocus();
        }
    }

    private void ConfigureFocus()
    {
        if (_sampleRate == 0) return;
        float low = Math.Clamp(_focusLow, 20f, _sampleRate * 0.4f);
        float high = Math.Clamp(_focusHigh, low + 10f, _sampleRate * 0.45f);
        _focus.Configure(Biquad.HighPass(_sampleRate, low), Biquad.LowPass(_sampleRate, high), Biquad.LowPass(_sampleRate, high));
    }

    public void Reset()
    {
        lock (_lock)
        {
            _focus.Reset();
            _low.Reset();
            _mid.Reset();
            _high.Reset();
            _blockPos = 0;
            _lastBlockTick = 0;
            _mixSumSq = _mixPeak = 0f;
        }
    }

    /// <summary>Feed mono samples. Does nothing until <see cref="Configure"/> has been called.</summary>
    public void Process(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            if (_blockSize == 0) return;
            foreach (float raw in samples)
            {
                // One NaN would stay in the filter state forever
                float sample = float.IsFinite(raw) ? raw : 0f;
                _mixSumSq += sample * sample;
                _low.Push(sample);
                _mid.Push(sample);
                _high.Push(sample);
                _focus.Push(sample);
                if (++_blockPos < _blockSize) continue;
                float mix = MathF.Sqrt(_mixSumSq / _blockSize);
                _mixSumSq = 0f;
                _mixPeak += (mix - _mixPeak) * (mix > _mixPeak ? 0.25f : 0.0012f);
                // Auto gain must not blow up the trace of a voice that leaks into the bass band
                _low.EndBlock(_blockSize, _mixPeak * 0.15f);
                _mid.EndBlock(_blockSize, 0f);
                _high.EndBlock(_blockSize, 0f);
                _focus.EndBlock(_blockSize, _mixPeak * 0.08f); // lower bar: the window can be narrow
                _blockPos = 0;
                _lastBlockTick = Environment.TickCount64;
            }
        }
    }

    public BeatSnapshot Read()
    {
        lock (_lock)
        {
            long age = Environment.TickCount64 - _lastBlockTick;
            bool live = _lastBlockTick != 0 && age < StaleMs;
            return new BeatSnapshot(
                _low.Hit(age), _mid.Hit(age), _high.Hit(age),
                live ? _low.Level : 0f, live ? _mid.Level : 0f, live ? _high.Level : 0f,
                live && (_low.Audible || _mid.Audible || _high.Audible),
                _focus.Hit(age), live ? _focus.Level : 0f);
        }
    }

    private sealed class Band(float release, float floor, float refractoryMs)
    {
        private Biquad _first, _second, _third;
        private readonly float _floor = floor;
        private float _sumSq, _fast, _slow, _peak = floor, _noveltyAverage;
        private float _sinceHitMs = 10_000f, _strength;
        private int _count;
        private bool _armed = true;

        public float Level => Audible ? Math.Clamp(_fast / _peak, 0f, 1f) : 0f;
        public bool Audible => _fast > _floor * 0.5f;
        public BeatHit Hit(long extraMs) => new(_count, _strength, _sinceHitMs + extraMs);

        public void Configure(Biquad first, Biquad second, Biquad third)
        {
            _first = first;
            _second = second;
            _third = third;
            Reset();
        }

        // The hit count survives a reset so a reader never mistakes the restart for a hit.
        public void Reset()
        {
            _first.Clear();
            _second.Clear();
            _third.Clear();
            _sumSq = _fast = _slow = _noveltyAverage = _strength = 0f;
            _peak = _floor;
            _sinceHitMs = 10_000f;
            _armed = true;
        }

        public void Push(float sample)
        {
            float filtered = _third.Next(_second.Next(_first.Next(sample)));
            _sumSq += filtered * filtered;
        }

        public void EndBlock(int count, float minPeak)
        {
            float rms = MathF.Sqrt(_sumSq / count);
            _sumSq = 0f;

            _fast += (rms - _fast) * (rms > _fast ? 0.6f : release);
            _slow += (_fast - _slow) * 0.03f; // ~165 ms: what the ear already got used to
            // Auto gain: quick to accept a louder song, ~4 s to settle on a quieter one
            _peak += (_fast - _peak) * (_fast > _peak ? 0.25f : 0.0012f);
            _peak = Math.Max(_peak, Math.Max(_floor, minPeak));

            // Novelty = how far the band jumped above its recent level. A held bass note has none,
            // so a kick on top of it still stands out.
            float novelty = Math.Max(0f, (_fast - _slow) / _peak);
            float threshold = 0.12f + _noveltyAverage * 1.2f;
            _noveltyAverage += (novelty - _noveltyAverage) * 0.005f;
            _sinceHitMs = Math.Min(_sinceHitMs + BlockMs, 10_000f);

            if (_armed && novelty > threshold && _sinceHitMs >= refractoryMs && Audible
                && _fast > minPeak * 0.6f)
            {
                _count++;
                _sinceHitMs = 0f;
                _strength = 0f;
                _armed = false;
            }
            else if (novelty < threshold * 0.7f)
            {
                _armed = true;
            }

            if (_sinceHitMs <= 40f)
                _strength = Math.Max(_strength, Math.Clamp(novelty / 0.65f, 0f, 1f));
        }
    }

    /// <summary>Second-order Butterworth filter (RBJ cookbook).</summary>
    private struct Biquad
    {
        private float _b0, _b1, _b2, _a1, _a2, _z1, _z2;

        public static Biquad Pass => new() { _b0 = 1f };

        public static Biquad LowPass(float sampleRate, float hz)
        {
            var (cos, alpha) = Prepare(sampleRate, hz);
            return Make((1f - cos) / 2f, 1f - cos, (1f - cos) / 2f, cos, alpha);
        }

        public static Biquad HighPass(float sampleRate, float hz)
        {
            var (cos, alpha) = Prepare(sampleRate, hz);
            return Make((1f + cos) / 2f, -(1f + cos), (1f + cos) / 2f, cos, alpha);
        }

        private static (float Cos, float Alpha) Prepare(float sampleRate, float hz)
        {
            float w = 2f * MathF.PI * hz / sampleRate;
            return (MathF.Cos(w), MathF.Sin(w) / MathF.Sqrt(2f));
        }

        private static Biquad Make(float b0, float b1, float b2, float cos, float alpha)
        {
            float a0 = 1f + alpha;
            return new Biquad
            {
                _b0 = b0 / a0, _b1 = b1 / a0, _b2 = b2 / a0,
                _a1 = -2f * cos / a0, _a2 = (1f - alpha) / a0,
            };
        }

        public void Clear() => _z1 = _z2 = 0f;

        public float Next(float x)
        {
            float y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }
}
