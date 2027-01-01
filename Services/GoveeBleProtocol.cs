using AmpUp.Core.Engine;

namespace AmpUp.Services;

/// <summary>
/// Govee Bluetooth LE packet format and per-model layouts, for lights that never got Govee's
/// LAN API (e.g. the DreamView G1S Pro, H604C). Pure functions: no Bluetooth calls here.
///
/// Packets are 20 bytes: the command, zero padding, and a final byte that XORs the first 19.
/// Verified on an H604C:
///   33 01 01|00                      power on / off
///   33 04 &lt;0-100&gt;                    brightness
///   33 05 15 01 R G B 00×5 &lt;mask LE&gt;   color for every segment whose bit is set in the mask
///   33 05 00 &lt;5 bytes&gt;               camera (Video) mode; the light syncs itself from its camera
///   A3 .. / 33 05 0A 20 03            a picture: a color for each of its dots, in one go (see Picture)
///   AA 01 / AA 04 / AA 05 01         keep-alive + power / brightness / mode queries (answered on notify)
/// </summary>
public static class GoveeBleProtocol
{
    public static readonly Guid ServiceId = Guid.Parse("00010203-0405-0607-0809-0a0b0c0d1910");
    public static readonly Guid WriteCharId = Guid.Parse("00010203-0405-0607-0809-0a0b0c0d2b11");
    public static readonly Guid NotifyCharId = Guid.Parse("00010203-0405-0607-0809-0a0b0c0d2b10");

    /// <summary>Camera-mode settings an H604C reported before AmpUp touched it.</summary>
    public static readonly byte[] DefaultCameraMode = { 0x00, 0x00, 0x32, 0x06, 0x01, 0x32 };

    public static byte[] Packet(params byte[] head)
    {
        var p = new byte[20];
        Array.Copy(head, p, Math.Min(head.Length, 19));
        byte x = 0;
        for (int i = 0; i < 19; i++) x ^= p[i];
        p[19] = x;
        return p;
    }

    public static byte[] KeepAlive() => Packet(0xAA, 0x01);
    public static byte[] QueryMode() => Packet(0xAA, 0x05, 0x01);
    public static byte[] Power(bool on) => Packet(0x33, 0x01, (byte)(on ? 1 : 0));
    public static byte[] Brightness(int percent) => Packet(0x33, 0x04, (byte)Math.Clamp(percent, 1, 100));

    public static byte[] SegmentColor(byte r, byte g, byte b, uint mask) =>
        Packet(0x33, 0x05, 0x15, 0x01, r, g, b, 0, 0, 0, 0, 0,
            (byte)mask, (byte)(mask >> 8), (byte)(mask >> 16), (byte)(mask >> 24));

    // ── Pictures ──────────────────────────────────────────────────────────
    // The format was worked out by unbvked/H6098-Bridge (MIT, see THIRD-PARTY-NOTICES.md); the dots of the H604C
    // and how fast it takes pictures were measured on a real one.

    /// <summary>More colors than this take the light noticeably longer.</summary>
    public const int PictureColors = 12;

    /// <summary>Puts the picture that was just sent on the light.</summary>
    public static byte[] ShowPicture() => Packet(0x33, 0x05, 0x0A, 0x20, 0x03);

    /// <summary>
    /// The packets for a picture: 09 00 64, a background color, the number of groups, then for each group its dot count,
    /// color and dots. Alike colors are merged, and the one with the most dots becomes the background.
    /// </summary>
    public static List<byte[]> Picture((byte R, byte G, byte B)[] dots, int maxColors = PictureColors)
    {
        var groups = MergeColors(dots, maxColors);
        var (back, _) = groups[0];
        var body = new List<byte> { 9, 0, 100, back.R, back.G, back.B, (byte)Math.Max(groups.Count - 1, 1) };
        foreach (var (color, members) in groups.Count > 1 ? groups.Skip(1) : groups)
        {
            body.Add((byte)members.Count);
            body.Add(color.R); body.Add(color.G); body.Add(color.B);
            foreach (int dot in members) body.Add((byte)dot);
        }

        // 14 bytes in the first packet, 17 in the others, and always a last one (FF)
        int count = 1 + Math.Max(1, (body.Count - 14 + 16) / 17);
        var packets = new List<byte[]>(count);
        for (int i = 0, at = 0; i < count; i++)
        {
            byte[] head = i == 0 ? new byte[] { 0xA3, 0, 1, (byte)count, 3 } : new byte[] { 0xA3, (byte)(i == count - 1 ? 0xFF : i) };
            var part = body.Skip(at).Take(19 - head.Length).ToArray();
            at += part.Length;
            packets.Add(Packet(head.Concat(part).ToArray()));
        }
        return packets;
    }

    /// <summary>Brings the dots down to a few colors by joining the two that matter least, most dots first.</summary>
    internal static List<((byte R, byte G, byte B) Color, List<int> Dots)> MergeColors((byte R, byte G, byte B)[] dots, int maxColors)
    {
        const float same = 30f; // about 4 steps of a channel on a dot: nobody sees that
        var groups = new List<(float R, float G, float B, List<int> Dots)>();
        for (int i = 0; i < dots.Length; i++)
        {
            var d = dots[i];
            int g = groups.FindIndex(x => x.R == d.R && x.G == d.G && x.B == d.B);
            if (g >= 0) groups[g].Dots.Add(i); else groups.Add((d.R, d.G, d.B, new List<int> { i }));
        }
        while (groups.Count > 1)
        {
            float least = float.MaxValue; int a = 0, b = 1;
            for (int i = 0; i < groups.Count; i++)
                for (int j = i + 1; j < groups.Count; j++)
                {
                    float dr = groups[i].R - groups[j].R, dg = groups[i].G - groups[j].G, db = groups[i].B - groups[j].B;
                    float n = groups[i].Dots.Count, m = groups[j].Dots.Count, cost = (dr * dr + dg * dg + db * db) * n * m / (n + m);
                    if (cost < least) (least, a, b) = (cost, i, j);
                }
            if (groups.Count <= maxColors && least > same) break;
            var (x, y) = (groups[a], groups[b]);
            float p = x.Dots.Count, q = y.Dots.Count;
            x.Dots.AddRange(y.Dots);
            groups[a] = ((x.R * p + y.R * q) / (p + q), (x.G * p + y.G * q) / (p + q), (x.B * p + y.B * q) / (p + q), x.Dots);
            groups.RemoveAt(b);
        }
        return groups.OrderByDescending(g => g.Dots.Count)
            .Select(g => (((byte)(g.R + 0.5f), (byte)(g.G + 0.5f), (byte)(g.B + 0.5f)), g.Dots)).ToList();
    }

    /// <summary>33 05 + the mode bytes a mode query returned (byte 0 = mode 00, then its settings).</summary>
    public static byte[] CameraMode(byte[]? modeBytes)
    {
        var m = modeBytes is { Length: >= 2 } ? modeBytes : DefaultCameraMode;
        var head = new byte[2 + m.Length];
        head[0] = 0x33; head[1] = 0x05;
        Array.Copy(m, 0, head, 2, m.Length);
        return Packet(head);
    }

    /// <summary>
    /// A mode reply "AA 05 00 &lt;settings&gt;" means the light is in camera mode; returns those
    /// mode bytes (mode + settings) so AmpUp can switch back to exactly the user's camera setup.
    /// </summary>
    public static bool TryParseCameraMode(byte[] reply, out byte[] modeBytes)
    {
        modeBytes = Array.Empty<byte>();
        if (reply.Length < 8 || reply[0] != 0xAA || reply[1] != 0x05 || reply[2] != 0x00) return false;
        bool anySetting = false;
        for (int i = 3; i < 8; i++) anySetting |= reply[i] != 0;
        if (!anySetting) return false;
        modeBytes = reply[2..8];
        return true;
    }

    public static string ToHex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", " ");

    public static byte[]? FromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray(); }
        catch { return null; }
    }

    /// <summary>
    /// Govee device ids are 8 bytes: 2 bytes then the light's 6-byte Bluetooth address
    /// (1E:51:D5:32:37:36:74:6C advertises as D5:32:37:36:74:6C).
    /// </summary>
    public static bool TryGetBleAddress(string? deviceId, out ulong address)
    {
        address = 0;
        var parts = (deviceId ?? "").Split(':');
        if (parts.Length != 8) return false;
        try
        {
            for (int i = 2; i < 8; i++) address = (address << 8) | Convert.ToByte(parts[i], 16);
            return address != 0;
        }
        catch { return false; }
    }

    // ── Models ────────────────────────────────────────────────────────────

    /// <summary>A group of segments that gets one color, at a left-to-right room position (0-1).</summary>
    public sealed record Zone(string Name, uint Mask, float X, float Y = 0.5f);

    /// <param name="Fine">More, smaller zones for calm effects: prettier, but each one gets fewer updates.</param>
    /// <param name="Points">Every dot, for models that take pictures. They show those instead of zones.</param>
    public sealed record Profile(string Sku, Zone[] Zones, Zone[] Fine, LightPoint[] Points);

    /// <summary>
    /// The 48 dots of an H604C: 0-9 left bar, bottom to top; 10-37 the strip, from the top center down the right side,
    /// along the bottom and up the left side; 38-47 right bar, bottom to top.
    /// </summary>
    private static LightPoint[] DotsH604C()
    {
        const int bar = 10, strip = 28;
        var dots = new List<LightPoint>();
        void Bar(float x, float screenX)
        {
            for (int i = 0; i < bar; i++) { float y = (i + 0.5f) / bar; dots.Add(new(x, y, screenX, 1f - y)); }
        }
        Bar(0.03f, 0f);
        for (int i = 0; i < strip; i++)
        {
            // Around a screen twice as wide as it is high: half the top, a side, the bottom, a side, half the top
            float at = (i + 0.5f) / strip * 6f;
            var (x, y) = at < 1f ? (0.5f + at / 2f, 0f) : at < 2f ? (1f, at - 1f) : at < 4f ? (1f - (at - 2f) / 2f, 1f) : at < 5f ? (0f, 5f - at) : ((at - 5f) / 2f, 0f);
            dots.Add(new(0.2f + 0.6f * x, 0.95f - 0.9f * y, x, y));
        }
        Bar(0.97f, 1f);
        return dots.ToArray();
    }

    private static uint Bits(params int[] segments) => segments.Aggregate(0u, (m, s) => m | (1u << s));

    /// <summary>
    /// Models AmpUp can drive over Bluetooth. H604C layout (mapped on a real kit): strip 0-14 runs
    /// all the way round the monitor (0 = top center, down the right side, 7 = bottom center,
    /// up the left side); left bar 15 (bottom) to 18 (top); right bar 19 (bottom) to 23 (top).
    /// One packet colors one zone, and the light takes ~25 packets/s, so six zones keep room
    /// effects moving at a few updates per zone per second.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Profile> Profiles = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase)
    {
        ["H604C"] = new Profile("H604C", new[]
        {
            new Zone("Left bar",                 Bits(15, 16, 17, 18),     0.03f),
            new Zone("Strip left side",          Bits(10, 11, 12),         0.20f),
            new Zone("Strip top/bottom left",    Bits(13, 14, 8, 9),       0.38f),
            new Zone("Strip top/bottom right",   Bits(0, 1, 5, 6, 7),      0.62f),
            new Zone("Strip right side",         Bits(2, 3, 4),            0.80f),
            new Zone("Right bar",                Bits(19, 20, 21, 22, 23), 0.97f),
        }, new[]
        {
            new Zone("Left bar bottom",   Bits(15, 16),     0.02f, 0.15f),
            new Zone("Left bar top",      Bits(17, 18),     0.06f, 0.85f),
            new Zone("Strip left side",   Bits(9, 10, 11),  0.22f, 0.40f),
            new Zone("Strip top left",    Bits(12, 13, 14), 0.36f, 0.95f),
            new Zone("Strip top right",   Bits(0, 1, 2),    0.60f, 0.95f),
            new Zone("Strip right side",  Bits(3, 4, 5),    0.78f, 0.40f),
            new Zone("Strip bottom",      Bits(6, 7, 8),    0.50f, 0.05f),
            new Zone("Right bar bottom",  Bits(19, 20),     0.94f, 0.15f),
            new Zone("Right bar top",     Bits(21, 22, 23), 0.98f, 0.85f),
        }, DotsH604C()),
    };

    public static Profile? GetProfile(string? sku) =>
        sku != null && Profiles.TryGetValue(sku.Trim(), out var p) ? p : null;

    /// <summary>
    /// Color for each zone from a room-effect frame: 15 RGB LEDs laid out left to right
    /// (45 bytes), sampled at the zone's position with linear interpolation.
    /// </summary>
    public static (byte R, byte G, byte B)[] SampleZones(Zone[] zones, byte[] frame45) =>
        Sample(Array.ConvertAll(zones, z => z.X), frame45);

    public static (byte R, byte G, byte B)[] Sample(float[] places, byte[] frame45)
    {
        var result = new (byte, byte, byte)[places.Length];
        int leds = frame45.Length / 3;
        if (leds == 0) return result;
        for (int z = 0; z < places.Length; z++)
        {
            float pos = Math.Clamp(places[z], 0f, 1f) * (leds - 1);
            int a = (int)Math.Floor(pos), b = Math.Min(a + 1, leds - 1);
            float t = pos - a;
            byte Lerp(int ch) => (byte)Math.Round(frame45[a * 3 + ch] * (1 - t) + frame45[b * 3 + ch] * t);
            result[z] = (Lerp(0), Lerp(1), Lerp(2));
        }
        return result;
    }
}
