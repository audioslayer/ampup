using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Maps 15 Turn Up LEDs to room device positions based on 3D spatial layout.
/// Projects device positions onto an effect direction axis, then samples
/// the LED buffer at each device's projected position with interpolation.
/// </summary>
public class SpatialMapper
{
    // Per-device: normalized position range on the 0–14 LED strip
    // For segment devices, Start..End spans the device's physical extent
    // For single-color devices, Start == End (point sample)
    private readonly Dictionary<string, (float Start, float End)> _deviceLedPositions = new();
    private readonly Dictionary<string, bool> _deviceReversed = new();
    // Split devices: stores the segment count for the left half (right half = total - left)
    private RoomLayout _layout = new();

    public bool HasLayout => _layout.Devices.Count > 0;

    /// <summary>
    /// Recalculate LED position mappings when room layout or direction changes.
    /// </summary>
    public void Recalculate(RoomLayout layout)
    {
        _layout = layout;
        _deviceLedPositions.Clear();
        _deviceReversed.Clear();
        if (layout.Devices.Count == 0) return;

        var direction = layout.Direction;

        foreach (var dev in layout.Devices)
        {
            float center = ProjectPosition(dev.X, dev.Y, dev.Z, direction,
                layout.WidthFt, layout.DepthFt, layout.HeightFt);

            // Physical extent along the direction axis (for segment devices)
            float halfExtent = 0;
            bool autoReverse = false;
            if (dev.SegmentCount > 1 && dev.LengthFt > 0)
            {
                // Project the device's length onto the direction axis based on rotation
                double rotRad = dev.Rotation * Math.PI / 180.0;

                // Use signed cos/sin to detect direction — negative = device faces opposite
                float dirComponent = direction switch
                {
                    EffectDirection.LeftToRight => (float)Math.Abs(Math.Cos(rotRad)),
                    EffectDirection.FrontToBack => (float)Math.Abs(Math.Sin(rotRad)),
                    EffectDirection.Diagonal => (float)(Math.Abs(Math.Cos(rotRad - Math.PI / 4)) * 0.707),
                    _ => 0.5f // Radial/BottomToTop: spread evenly
                };

                // Auto-detect reversal from rotation: 90–270° means device points "backwards"
                float signedDir = direction switch
                {
                    EffectDirection.LeftToRight => (float)Math.Cos(rotRad),
                    EffectDirection.FrontToBack => (float)Math.Sin(rotRad),
                    EffectDirection.Diagonal => (float)Math.Cos(rotRad - Math.PI / 4),
                    _ => 1f
                };
                autoReverse = signedDir < 0;

                float extentFt = (float)(dev.LengthFt * dirComponent);
                float roomExtent = direction switch
                {
                    EffectDirection.LeftToRight => (float)layout.WidthFt,
                    EffectDirection.FrontToBack => (float)layout.DepthFt,
                    EffectDirection.BottomToTop => (float)layout.HeightFt,
                    EffectDirection.Diagonal => (float)Math.Sqrt(layout.WidthFt * layout.WidthFt + layout.DepthFt * layout.DepthFt),
                    _ => (float)Math.Max(layout.WidthFt, layout.DepthFt) / 2
                };
                halfExtent = roomExtent > 0 ? extentFt / roomExtent / 2f : 0;
            }

            // Reversed = explicit flag XOR auto-detected from rotation
            _deviceReversed[dev.DeviceId] = dev.Reversed ^ autoReverse;

            if (dev.SplitLR && dev.SegmentCount > 1)
            {
                // Split device: two separate positions (left half and right half)
                // Left half is centered at (center - gap/2), right at (center + gap/2)
                float roomExtentForGap = direction switch
                {
                    EffectDirection.LeftToRight => (float)layout.WidthFt,
                    EffectDirection.FrontToBack => (float)layout.DepthFt,
                    _ => (float)Math.Max(layout.WidthFt, layout.DepthFt)
                };
                float gapNorm = roomExtentForGap > 0 ? (float)(dev.SplitGapFt / roomExtentForGap / 2) : 0.1f;

                float leftCenter = center - gapNorm;
                float rightCenter = center + gapNorm;
                float halfBarExtent = halfExtent * 0.4f; // each half is ~40% of total extent

                float lStart = Math.Clamp((leftCenter - halfBarExtent) * 14f, 0, 14);
                float lEnd = Math.Clamp((leftCenter + halfBarExtent) * 14f, 0, 14);
                float rStart = Math.Clamp((rightCenter - halfBarExtent) * 14f, 0, 14);
                float rEnd = Math.Clamp((rightCenter + halfBarExtent) * 14f, 0, 14);

                _deviceLedPositions[dev.DeviceId] = (lStart, lEnd);         // left half
                _deviceLedPositions[dev.DeviceId + ":R"] = (rStart, rEnd);  // right half
                _deviceReversed[dev.DeviceId + ":R"] = dev.Reversed ^ autoReverse;
            }
            else
            {
                float start = Math.Clamp((center - halfExtent) * 14f, 0, 14);
                float end = Math.Clamp((center + halfExtent) * 14f, 0, 14);
                if (dev.SegmentCount <= 1) end = start;
                _deviceLedPositions[dev.DeviceId] = (start, end);
            }
        }
        UseWholeStrip();
    }

    private const float MinSpread = 3f; // LEDs a light with sections covers at least

    /// <summary>A strip effect has one color per LED, so a light with sections shows this much of it. With only the
    /// few LEDs next to it, a whole wall light would have two colors.</summary>
    private const float StripSpread = 9f;

    /// <summary>
    /// The strip covers the lights, not the empty walls around them: the outermost lights get its ends, and a light
    /// with sections always gets a few LEDs, or a small light in a big room would only ever show one flat color.
    /// </summary>
    private void UseWholeStrip()
    {
        float low = _deviceLedPositions.Values.Min(p => p.Start), high = _deviceLedPositions.Values.Max(p => p.End);
        float span = high - low;
        foreach (var (id, p) in _deviceLedPositions.ToArray())
        {
            // Lights all in one spot stay there
            float Place(float at) => span < 1f ? at : (at - low) / span * 14f;
            float start = Place(p.Start), end = Place(p.End);
            var device = _layout.Devices.FirstOrDefault(d => id == d.DeviceId || id == d.DeviceId + ":R");
            if (device?.SegmentCount > 1 && end - start < MinSpread)
            {
                float middle = Math.Clamp((start + end) / 2f, MinSpread / 2f, 14f - MinSpread / 2f);
                (start, end) = (middle - MinSpread / 2f, middle + MinSpread / 2f);
            }
            _deviceLedPositions[id] = (start, end);
        }
    }

    /// <summary>
    /// Where each section of a light sits: X = place in the room, Y = place on the light (per half of a pair), both 0–1.
    /// Lights without a place in the layout span the whole room. Pairs are wired right unit first, bottom to top
    /// (checked on a real H610A), the same as Screen Sync has it.
    /// </summary>
    public (float X, float Y)[] SpotsOf(string deviceId, int sections)
    {
        return Array.ConvertAll(PlacesOf(deviceId, sections, 0f), p => (p.Led / 14f, p.Along));
    }

    /// <summary>
    /// One path through these lights: along the walls, all the way round the room (or by the direction picked for the
    /// room, if that isn't left to right). A light without a place comes first, a monitor light hangs where the monitor is.
    /// </summary>
    public LightPath PathThrough(IEnumerable<(string Id, int Sections, bool AtMonitor)> lights)
    {
        var stops = new List<LightPath.Stop>();
        float? monitor = _layout.Monitor is { } m && _layout.Devices.Count > 0 ? Order(m.X, m.Y, m.Z) : null;
        foreach (var (id, sections, atMonitor) in lights)
        {
            bool reversed = _deviceReversed.TryGetValue(id, out var r) && r;
            if (_layout.Devices.FirstOrDefault(d => d.DeviceId == id) is not { } place)
                stops.Add(new(id, false, sections, false, atMonitor && monitor is { } at ? at : -1f));
            else if (sections > 1 && place.SplitLR && place.SegmentCount > 1)
            {
                // The first half of the sections is the right unit
                stops.Add(new(id, false, sections / 2, reversed, Order(place.X + place.SplitGapFt / 2, place.Y, place.Z)));
                stops.Add(new(id, true, sections - sections / 2, reversed, Order(place.X - place.SplitGapFt / 2, place.Y, place.Z)));
            }
            else stops.Add(new(id, false, sections, reversed, Order(place.X, place.Y, place.Z)));
        }
        if (_layout.Direction == EffectDirection.LeftToRight) StartAfterWidestGap(stops, 2f * (float)(_layout.WidthFt + _layout.DepthFt));
        return new LightPath(stops);
    }

    private float Order(double x, double y, double z)
    {
        double w = _layout.WidthFt, d = _layout.DepthFt;
        if (_layout.Direction != EffectDirection.LeftToRight) return ProjectPosition(x, y, z, _layout.Direction, w, d, _layout.HeightFt);
        // Feet along the walls to the spot nearest to it: front wall, right wall, back wall, left wall
        (x, y) = (Math.Clamp(x, 0, w), Math.Clamp(y, 0, d));
        double front = y, right = w - x, back = d - y, left = x, nearest = Math.Min(Math.Min(front, right), Math.Min(back, left));
        return (float)(nearest == front ? x : nearest == right ? w + y : nearest == back ? w + d + (w - x) : 2 * w + d + (d - y));
    }

    /// <summary>The walls go round, so the path begins where the widest stretch without a light ends.</summary>
    private static void StartAfterWidestGap(List<LightPath.Stop> stops, float round)
    {
        var at = stops.Where(s => s.Order >= 0f).Select(s => s.Order).Order().ToArray();
        if (at.Length < 2) return;
        float widest = at[0] + round - at[^1], start = at[0];
        for (int i = 1; i < at.Length; i++)
            if (at[i] - at[i - 1] > widest) (widest, start) = (at[i] - at[i - 1], at[i]);
        for (int i = 0; i < stops.Count; i++)
            if (stops[i].Order >= 0f && stops[i].Order < start) stops[i] = stops[i] with { Order = stops[i].Order + round };
    }

    /// <summary>The LED (0–14) and the place on the light (0–1) of each section.</summary>
    private (float Led, float Along)[] PlacesOf(string deviceId, int sections, float spread)
    {
        var spots = new (float Led, float Along)[sections];
        bool placed = _deviceLedPositions.TryGetValue(deviceId, out var whole);
        if (!placed) whole = (0f, 14f);
        bool pair = _deviceLedPositions.TryGetValue(deviceId + ":R", out var right) && sections > 1;
        bool reversed = _deviceReversed.TryGetValue(deviceId, out var r) && r;
        int half = pair ? sections / 2 : sections;
        for (int s = 0; s < sections; s++)
        {
            bool second = pair && s >= half;
            int count = second ? sections - half : half, i = second ? s - half : s;
            if (reversed) i = count - 1 - i;
            var range = Widen(pair && !second ? right : whole, sections > 3 ? spread : 0f);
            float along = count > 1 ? i / (float)(count - 1) : 0.5f;
            spots[s] = (range.Start + along * (range.End - range.Start), along);
        }
        return spots;

        static (float Start, float End) Widen((float Start, float End) range, float least)
        {
            if (range.End - range.Start >= least) return range;
            float middle = Math.Clamp((range.Start + range.End) / 2f, least / 2f, 14f - least / 2f);
            return (middle - least / 2f, middle + least / 2f);
        }
    }

    /// <summary>
    /// Project a 3D position onto a 0–1 axis based on effect direction.
    /// </summary>
    private static float ProjectPosition(double x, double y, double z,
        EffectDirection direction, double roomW, double roomD, double roomH)
    {
        return direction switch
        {
            EffectDirection.LeftToRight => roomW > 0 ? (float)(x / roomW) : 0.5f,
            EffectDirection.FrontToBack => roomD > 0 ? (float)(y / roomD) : 0.5f,
            EffectDirection.BottomToTop => roomH > 0 ? (float)(z / roomH) : 0.5f,
            EffectDirection.Radial => ProjectRadial(x, y, roomW, roomD),
            EffectDirection.Diagonal => ProjectDiagonal(x, y, roomW, roomD),
            _ => 0.5f
        };
    }

    private static float ProjectRadial(double x, double y, double roomW, double roomD)
    {
        double cx = roomW / 2, cy = roomD / 2;
        double dx = x - cx, dy = y - cy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double maxDist = Math.Sqrt(cx * cx + cy * cy);
        return maxDist > 0 ? Math.Clamp((float)(dist / maxDist), 0, 1) : 0;
    }

    private static float ProjectDiagonal(double x, double y, double roomW, double roomD)
    {
        double diagLen = Math.Sqrt(roomW * roomW + roomD * roomD);
        double proj = (x / roomW + y / roomD) / 2.0;
        return Math.Clamp((float)proj, 0, 1);
    }

    /// <summary>
    /// Sample colors for a specific device from the 15-LED buffer.
    /// Returns one color per segment (or 1 for single-color devices).
    /// </summary>
    public (int R, int G, int B)[] SampleForDevice(string deviceId, byte[] linear45, int segmentCount)
    {
        if (!_deviceLedPositions.TryGetValue(deviceId, out var pos))
        {
            // Not in the layout: the whole strip along the light
            return segmentCount <= 1 ? SampleAtPosition(linear45, 7f, 1) : SampleAtPosition(linear45, 0f, segmentCount);
        }

        if (segmentCount <= 1)
        {
            // Single-color device: point sample at its position
            return SampleAtPosition(linear45, pos.Start, 1);
        }
        var places = PlacesOf(deviceId, segmentCount, StripSpread);
        var colors = new (int R, int G, int B)[segmentCount];
        for (int s = 0; s < segmentCount; s++) colors[s] = SampleAtPosition(linear45, places[s].Led, 1)[0];
        return colors;
    }

    /// <summary>
    /// Sample from the 15-LED buffer at a fractional position with interpolation.
    /// </summary>
    private static (int R, int G, int B)[] SampleAtPosition(byte[] linear45, float ledPos, int count)
    {
        var result = new (int R, int G, int B)[count];
        for (int i = 0; i < count; i++)
        {
            float pos = count > 1
                ? ledPos + i * (14f - ledPos) / Math.Max(count - 1, 1)
                : ledPos;
            pos = Math.Clamp(pos, 0, 14);

            int lo = Math.Min((int)pos, 13);
            int hi = Math.Min(lo + 1, 14);
            float frac = pos - lo;

            int r = (int)(linear45[lo * 3] * (1 - frac) + linear45[hi * 3] * frac);
            int g = (int)(linear45[lo * 3 + 1] * (1 - frac) + linear45[hi * 3 + 1] * frac);
            int b = (int)(linear45[lo * 3 + 2] * (1 - frac) + linear45[hi * 3 + 2] * frac);
            result[i] = (r, g, b);
        }
        return result;
    }

    /// <summary>
    /// Get the normalized LED position for a device (for UI visualization).
    /// Returns (start, end) in 0–14 range.
    /// </summary>
    public (float Start, float End)? GetDevicePosition(string deviceId)
    {
        return _deviceLedPositions.TryGetValue(deviceId, out var pos) ? pos : null;
    }
}
