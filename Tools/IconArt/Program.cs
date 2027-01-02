using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using Material.Icons;
using static Neon;

// The art stays in the upper four fifths: the key's name goes below it.
static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

/// A smooth line through y = f(x)
static string Curve(double from, double to, Func<double, double> f, int steps = 48)
{
    var s = new StringBuilder();
    for (int i = 0; i <= steps; i++)
    {
        double x = from + (to - from) * i / steps;
        s.Append(F($"{(i == 0 ? 'M' : 'L')}{x:F1},{f(x):F1} "));
    }
    return s.ToString();
}

static string Bars(double left, double gap, double middle, params double[] heights) =>
    string.Concat(heights.Select((h, i) => F($"M{left + i * gap:F1},{middle - h:F1} V{middle + h:F1} ")));

static string Petal(double cx, double cy, double angle, double length, double width)
{
    double a = angle * Math.PI / 180, ux = Math.Cos(a), uy = Math.Sin(a), vx = -uy, vy = ux;
    string P(double along, double side) => F($"{cx + ux * along + vx * side:F1},{cy + uy * along + vy * side:F1}");
    return $"M{P(length * 0.16, 0)} C{P(length * 0.35, width)} {P(length * 0.85, width)} {P(length, width * 0.28)} L{P(length * 0.90, 0)} L{P(length, -width * 0.28)} C{P(length * 0.85, -width)} {P(length * 0.35, -width)} {P(length * 0.16, 0)} Z ";
}

// A fan: blades that lean into the turn, and its hub
static string Blades(double cx, double cy, double radius, int count = 5, double turn = -90)
{
    var s = new StringBuilder();
    for (int i = 0; i < count; i++)
    {
        double a = (turn + i * 360.0 / count) * Math.PI / 180;
        string P(double r, double by) => F($"{cx + radius * r * Math.Cos(a + by):F1},{cy + radius * r * Math.Sin(a + by):F1}");
        s.Append($"M{P(0.26, 0)} C{P(0.5, -0.42)} {P(0.8, -0.38)} {P(1, -0.12)} C{P(1.03, 0.2)} {P(1.0, 0.48)} {P(0.9, 0.62)} C{P(0.7, 0.5)} {P(0.45, 0.5)} {P(0.26, 0.75)} Z ");
    }
    return s.ToString();
}

var icons = new Dictionary<string, Func<Neon>>
{
    // ── Fans ──
    ["fans"] = () => new Neon(0x0096C8)
        .Ring(256, 214, 166, 166, B(0x50F0FF, 0x1E8CFF), 13).Fill(Blades(256, 214, 136), B(0x8CF5FF, 0x1EA0FF, 0x5A5AFF), 0.75).Line(Blades(256, 214, 136), B(0xB4FAFF, 0x3CB4FF), 7)
        .Dot(256, 214, 24, B(0xFFFFFF)),
    ["fanauto"] = () => new Neon(0x00965A)
        .Fill(Blades(256, 214, 104), B(0xB4FFD2, 0x1EDC8C), 0.8).Line(Blades(256, 214, 104), B(0xC8FFE1, 0x3CF0A0), 6).Dot(256, 214, 18, B(0xFFFFFF))
        .Line("M102,262 A162,162 0 0 1 374,103 M410,166 A162,162 0 0 1 138,325", B(0x69F0AE, 0x00DCC8), 14)
        .Line("M330,100 L378,106 L382,56 M182,328 L134,322 L130,372", B(0x69F0AE, 0x00DCC8), 14),
    ["fanquiet"] = () => new Neon(0x1E46DC)
        .Fill(Blades(212, 232, 128), B(0xA0C8FF, 0x3C78FF), 0.7).Line(Blades(212, 232, 128), B(0xC8DCFF, 0x5C9CFF), 7).Dot(212, 232, 22, B(0xFFFFFF))
        .Fill("M392,54 A62,62 0 1 0 444,142 A50,50 0 0 1 392,54 Z", B(0xFFF5C8, 0xFFD25A), 0.95)
        .Dot(436, 62, 6, B(0xFFFFFF)).Dot(456, 212, 6, B(0xC8DCFF)).Dot(330, 62, 5, B(0xFFFFFF)),
    ["fanbalanced"] = () => new Neon(0x0096AA)
        .Fill(Blades(256, 230, 104), B(0xB4FFFA, 0x28C8DC), 0.8).Line(Blades(256, 230, 104), B(0xC8FFFF, 0x4DD0E1), 6).Dot(256, 230, 18, B(0xFFFFFF))
        .Line("M130,345 A170,170 0 1 1 382,345", Across(0x3CF0AA, 0x4DD0E1, 0xFFB43C), 15)
        .Line("M256,60 V92", B(0xFFFFFF), 13),
    ["fanfull"] = () => new Neon(0xDC2800)
        .Fill(Blades(290, 214, 142), B(0xFFE650, 0xFF7828, 0xFF2850), 0.85).Line(Blades(290, 214, 142), B(0xFFF0A0, 0xFF6432), 7).Dot(290, 214, 24, B(0xFFFFFF))
        .Line("M44,126 H132 M70,186 H118 M40,246 H116 M72,306 H140", Across(0xFF3C5A, 0xFFAA32), 13)
        .Line("M330,56 A164,164 0 0 1 452,234", B(0xFFC83C, 0xFF3C50), 12),

    // ── Room scenes ──
    ["aurora"] = () => new Neon(0x00B478)
        .Fill("M60,250 C110,150 150,300 214,206 C270,120 318,262 372,176 C400,132 430,130 456,150 V60 C420,44 396,52 366,92 C318,158 276,44 214,122 C150,204 116,70 60,160 Z", B(0xC83CFF, 0x3C78FF, 0x00FFA0), 0.42)
        .Line("M60,250 C110,150 150,300 214,206 C270,120 318,262 372,176 C400,132 430,130 456,150", Across(0x00FF8C, 0x00FFD2, 0x3CA0FF), 15)
        .Line("M60,160 C116,70 150,204 214,122 C276,44 318,158 366,92 C396,52 420,44 456,60", Across(0xA046FF, 0xFF46C8, 0xC850FF), 11)
        .Line("M112,132 V194 M166,176 V240 M262,104 V158 M312,130 V196 M408,76 V132", B(0xB482FF, 0x50FFD2), 7, 0.75)
        .Line("M44,372 L140,286 L196,336 L288,262 L372,340 L416,306 L470,372 Z", B(0x50C8FF, 0x2850C8), 10)
        .Dot(98, 60, 6, B(0xFFFFFF)).Dot(196, 50, 5, B(0xBEFFF0)).Dot(318, 50, 6, B(0xFFFFFF)),
    ["ocean"] = () => new Neon(0x0082DC)
        .Fill("M56,330 C70,170 170,76 290,84 C370,90 424,140 426,196 C400,160 352,154 322,184 C284,222 312,290 372,300 C410,306 440,300 462,288 C440,350 350,372 256,372 C160,372 80,364 56,330 Z", B(0x3CF0FF, 0x0078FF, 0x0032C8), 0.45)
        .Line("M56,330 C70,170 170,76 290,84 C370,90 424,140 426,196 C400,160 352,154 322,184 C284,222 312,290 372,300 C410,306 440,300 462,288", B(0x78FFFF, 0x00B4FF, 0x1E78FF), 15)
        .Line("M112,324 C124,220 186,142 268,134 M168,334 C172,262 206,204 256,186 M226,340 C222,302 232,268 252,248", B(0x00FFD2, 0x0096FF), 9, 0.85)
        .Line("M44,362 Q92,334 140,362 T236,362 T332,362 T428,362 L470,352", B(0x50FFE6), 11)
        .Dot(426, 214, 9, B(0xFFFFFF)).Dot(452, 178, 7, B(0xDCFFFF)).Dot(398, 78, 7, B(0xDCFFFF)).Dot(446, 124, 5, B(0xFFFFFF)).Dot(356, 56, 6, B(0xFFFFFF)),
    ["synthwave"] = () => new Neon(0x8A00FF)
        .Fill("M138,232 A118,118 0 0 1 374,232 Z M0,0", B(0xFFD23C, 0xFF7A3C, 0xFF1E8C), 0.95)
        .Fill("M166,150 H346 V160 H166 Z M147,182 H365 V194 H147 Z M139,212 H373 V227 H139 Z", B(0x12041E))
        .Line("M56,252 H456", B(0xFF3CC8), 9)
        .Line("M60,290 H452 M60,344 H452", B(0x18E0FF), 7, 0.9)
        .Line("M256,252 V385 M214,252 L150,385 M298,252 L362,385 M170,252 L50,365 M342,252 L462,365", B(0x18E0FF), 7, 0.9),
    ["neoncity"] = () => new Neon(0x5A00B4)
        .Line("M62,350 V210 H132 V350", B(0xFF1E8C)).Line("M132,350 V110 L172,82 L212,110 V350", B(0x00DCFF)).Line("M212,350 V170 H290 V350", B(0xA03CFF))
        .Line("M290,350 V64 H362 V350", B(0xFF1E8C)).Line("M362,350 V190 H450 V350", B(0x00DCFF)).Line("M46,350 H466", B(0xFF8C28), 9)
        .Fill("M84,240 H108 V256 H84 Z M84,286 H108 V302 H84 Z M156,140 H188 V156 H156 Z M156,186 H188 V202 H156 Z M156,280 H188 V296 H156 Z M238,206 H264 V222 H238 Z M238,252 H264 V268 H238 Z M312,98 H340 V114 H312 Z M312,144 H340 V160 H312 Z M312,236 H340 V252 H312 Z M390,226 H422 V242 H390 Z M390,272 H422 V288 H390 Z", B(0xFFD264)),
    ["stormfront"] = () => new Neon(0x3C28FF)
        .Line("M150,232 H128 A62,62 0 0 1 126,108 A92,92 0 0 1 300,82 A74,74 0 0 1 398,150 A42,42 0 0 1 388,232 H346", B(0x6E8CFF, 0x4650FF), 14)
        .Fill("M270,150 L186,276 H244 L212,384 L326,240 H262 L300,150 Z", B(0xFFFFFF, 0xC8AAFF)).Line("M270,150 L186,276 H244 L212,384 L326,240 H262 L300,150 Z", B(0xC896FF, 0x8C46FF), 8)
        .Line("M126,276 L108,316 M392,276 L374,316", B(0x46A0FF), 9),
    ["glowtide"] = () => new Neon(0x0050C8)
        .Line(Curve(52, 460, x => 172 + 34 * Math.Sin((x - 52) / 58)), Across(0x00FFC8, 0x78FFF0, 0x00B4FF), 16)
        .Line(Curve(52, 460, x => 244 + 30 * Math.Sin((x - 20) / 58)), Across(0x00B4FF, 0x00FFD2, 0x0082FF), 13)
        .Line(Curve(52, 460, x => 312 + 24 * Math.Sin((x + 20) / 58)), Across(0x0050FF, 0x0096FF, 0x0046E6), 11)
        .Dot(118, 96, 8, B(0x96FFF0)).Dot(196, 70, 5, B(0x00DCFF)).Dot(280, 102, 9, B(0x96FFF0)).Dot(352, 66, 6, B(0x00FFC8)).Dot(412, 112, 7, B(0x00DCFF)).Dot(240, 128, 4, B(0xFFFFFF)),
    ["fusioncore"] = () => new Neon(0x0050FF)
        .Ring(256, 214, 172, 60, B(0x28A0FF), 11).Ring(256, 214, 172, 60, B(0x7850FF), 11, 60).Ring(256, 214, 172, 60, B(0x00DCFF), 11, 120)
        .Dot(256, 214, 40, B(0xDCF5FF)).Ring(256, 214, 52, 52, B(0x00B4FF), 9)
        .Dot(428, 214, 12, B(0xFF8228)).Dot(170, 65, 12, B(0xFF8228)).Dot(170, 363, 12, B(0xFF8228)),
    ["hologram"] = () => new Neon(0x8C28FF)
        .Fill("M164,92 H348 L432,190 L256,382 L80,190 Z", Across(0x00E5FF, 0x7850FF, 0xFF3CC8, 0x3CFFD2), 0.38)
        .Line("M164,92 H348 L432,190 L256,382 L80,190 Z", Across(0x00E5FF, 0x8C5AFF, 0xFF46C8, 0x3CFFD2), 13)
        .Line("M80,190 H432 M164,92 L196,190 L256,382 L316,190 L348,92 M196,190 L256,92 L316,190", Across(0x3CFFD2, 0xB48CFF, 0xFF78D2, 0x00E5FF), 8),
    ["inkdrop"] = () => new Neon(0xFF0A5A)
        .Fill("M210,62 C276,150 318,202 318,262 A108,108 0 0 1 102,262 C102,202 144,150 210,62 Z", B(0xFF8228, 0xFF1E6E, 0x8C1EFF), 0.55)
        .Line("M210,62 C276,150 318,202 318,262 A108,108 0 0 1 102,262 C102,202 144,150 210,62 Z", B(0xFF8228, 0xFF1E6E, 0x8C1EFF), 13)
        .Line("M150,262 A60,60 0 0 0 204,318", B(0xFFB4C8), 10)
        .Fill("M380,96 C408,134 424,156 424,180 A44,44 0 0 1 336,180 C336,156 352,134 380,96 Z", B(0x1E96FF), 0.7).Line("M380,96 C408,134 424,156 424,180 A44,44 0 0 1 336,180 C336,156 352,134 380,96 Z", B(0x28B4FF), 10)
        .Fill("M388,272 C406,298 416,312 416,328 A28,28 0 0 1 360,328 C360,312 370,298 388,272 Z", B(0x00DCB4), 0.7).Line("M388,272 C406,298 416,312 416,328 A28,28 0 0 1 360,328 C360,312 370,298 388,272 Z", B(0x00F0C8), 9),
    ["moltengold"] = () => new Neon(0xC85A00)
        .Fill("M70,96 H442 V176 C442,214 396,214 396,176 C396,160 366,160 366,178 V300 C366,342 312,342 312,300 V206 C312,186 280,186 280,206 V246 C280,284 230,284 230,246 V190 C230,170 198,170 198,190 V336 C198,380 142,380 142,336 V184 C142,166 118,166 118,184 C118,216 70,214 70,176 Z", B(0xFFF0AA, 0xFFB41E, 0xF06400), 0.80)
        .Line("M70,96 H442 V176 C442,214 396,214 396,176 C396,160 366,160 366,178 V300 C366,342 312,342 312,300 V206 C312,186 280,186 280,206 V246 C280,284 230,284 230,246 V190 C230,170 198,170 198,190 V336 C198,380 142,380 142,336 V184 C142,166 118,166 118,184 C118,216 70,214 70,176 Z", B(0xFFE678, 0xFF9614), 9)
        .Line("M104,128 H250", B(0xFFFFE6), 9),
    ["neonrain"] = () => new Neon(0x6400C8)
        .Line("M92,70 V190 M92,262 V300", B(0xFF1E96)).Line("M158,130 V290", B(0x00D2FF)).Line("M224,60 V160 M224,238 V350", B(0xA046FF)).Line("M290,150 V262", B(0xFF1E96)).Line("M356,72 V210 M356,280 V330", B(0x00D2FF)).Line("M422,140 V300", B(0xA046FF))
        .Dot(92, 300, 11, B(0xFFFFFF)).Dot(158, 290, 11, B(0xFFFFFF)).Dot(224, 350, 11, B(0xFFFFFF)).Dot(290, 262, 11, B(0xFFFFFF)).Dot(356, 330, 11, B(0xFFFFFF)).Dot(422, 300, 11, B(0xFFFFFF)),
    ["crystalcave"] = () => new Neon(0x0064FF)
        .Fill("M206,360 L176,160 L240,56 L304,160 L290,360 Z", B(0x64F0FF, 0x2878FF), 0.42).Line("M206,360 L176,160 L240,56 L304,160 L290,360 Z M240,56 L248,360 M176,160 L246,186 L304,160", B(0x8CF5FF, 0x3C8CFF), 10)
        .Fill("M180,360 L92,268 L98,186 L156,214 L200,320 Z", B(0xB478FF, 0x6428FF), 0.45).Line("M180,360 L92,268 L98,186 L156,214 L206,340", B(0xC896FF, 0x783CFF), 10)
        .Fill("M306,360 L322,240 L388,158 L418,238 L352,360 Z", B(0xDC78FF, 0x5032FF), 0.45).Line("M304,360 L322,240 L388,158 L418,238 L352,360 Z M388,158 L372,250 L330,360", B(0xF0A0FF, 0x6E46FF), 10)
        .Line("M120,360 H410", B(0x46C8FF), 8),
    ["sakura"] = () =>
    {
        var n = new Neon(0xC81E64);
        for (int p = 0; p < 5; p++)
        {
            string petal = Petal(236, 212, -90 + p * 72, 140, 66);
            n.Fill(petal, B(0xFF96BE, 0xFF4682), 0.42).Line(petal, B(0xFFAAC8, 0xFF5A96), 9);
        }
        for (int p = 0; p < 5; p++)
        {
            double a = (-90 + p * 72) * Math.PI / 180;
            n.Dot(236 + 44 * Math.Cos(a), 212 + 44 * Math.Sin(a), 6, B(0xFFE696));
        }
        return n.Dot(236, 212, 11, B(0xFFF0B4)).Fill(Petal(404, 128, 35, 62, 26), B(0xFFA0C3)).Fill(Petal(420, 306, 120, 56, 24), B(0xFF78AA)).Fill(Petal(80, 330, -20, 54, 22), B(0xFF8CB4));
    },
    ["circuit"] = () => new Neon(0x006E96)
        .Line("M176,134 H336 V294 H176 Z", B(0x00D7FF), 13).Fill("M218,176 H294 V252 H218 Z", B(0xFF6414), 0.9)
        .Line("M206,134 V92 H140 M256,134 V62 M306,134 V92 H380 M206,294 V340 H140 M256,294 V372 M306,294 V340 H380", B(0x00D7FF), 9)
        .Line("M176,164 H112 V130 M176,214 H84 M176,264 H112 V300 M336,164 H400 V130 M336,214 H428 M336,264 H400 V300", B(0xFF7828), 9)
        .Dot(140, 92, 10, B(0x96F0FF)).Dot(256, 58, 10, B(0x96F0FF)).Dot(380, 92, 10, B(0x96F0FF)).Dot(140, 340, 10, B(0x96F0FF)).Dot(256, 374, 10, B(0x96F0FF)).Dot(380, 340, 10, B(0x96F0FF))
        .Dot(80, 214, 10, B(0xFFC896)).Dot(432, 214, 10, B(0xFFC896)).Dot(112, 126, 10, B(0xFFC896)).Dot(400, 126, 10, B(0xFFC896)).Dot(112, 304, 10, B(0xFFC896)).Dot(400, 304, 10, B(0xFFC896)),
    ["clash"] = () => new Neon(0x6400A0)
        .Line("M112,330 L372,72", B(0xFF1E28), 22).Line("M400,330 L140,72", B(0x1E78FF), 22)
        .Line("M112,330 L78,364", B(0x8C96AA), 20, 0.8).Line("M400,330 L434,364", B(0x8C96AA), 20, 0.8)
        .Dot(256, 188, 30, B(0xFFFFFF)).Line("M256,108 V128 M256,248 V268 M176,188 H196 M316,188 H336", B(0xFFE6FF), 8),
    ["midnightdrive"] = () => new Neon(0x1428C8)
        .Line("M226,190 L78,372 M286,190 L434,372", B(0x4678FF), 13).Line("M256,204 V228 M256,256 V288 M256,322 V372", B(0xFFC83C), 13)
        .Line("M44,190 H468", B(0x5A46FF), 8, 0.8)
        .Line("M120,186 V84 Q120,66 142,66 H164", B(0xFF8C28), 9).Dot(172, 70, 14, B(0xFFDC8C)).Line("M392,186 V84 Q392,66 370,66 H348", B(0xFF8C28), 9).Dot(340, 70, 14, B(0xFFDC8C))
        .Fill("M262,70 A40,40 0 1 0 290,136 A32,32 0 1 1 262,70 Z", B(0xDCE6FF)),
    ["jellyfish"] = () => new Neon(0x7814FF)
        .Fill("M120,204 A136,132 0 0 1 392,204 Q370,226 347,204 Q324,226 301,204 Q278,226 256,204 Q234,226 211,204 Q188,226 165,204 Q142,226 120,204 Z", B(0xFF78DC, 0x8C28FF), 0.45)
        .Line("M120,204 A136,132 0 0 1 392,204 Q370,226 347,204 Q324,226 301,204 Q278,226 256,204 Q234,226 211,204 Q188,226 165,204 Q142,226 120,204 Z", B(0xFF82E1, 0xA03CFF), 12)
        .Line("M165,236 C190,280 140,310 168,362 M226,236 C250,290 200,320 226,384 M286,236 C312,290 262,320 290,384 M347,236 C372,280 322,310 350,362", B(0xC850FF, 0x00D2FF), 10)
        .Dot(204, 140, 9, B(0xFFFFFF)).Dot(256, 118, 7, B(0xFFD2FA)).Dot(306, 150, 8, B(0xFFFFFF)),
    ["toxic"] = () => new Neon(0x329600)
        .Fill("M150,262 Q200,240 256,262 T362,262 L408,344 Q418,372 388,372 H124 Q94,372 104,344 Z", B(0xD2FF3C, 0x3CDC00), 0.72)
        .Line("M206,72 H306 M224,72 V176 L104,344 Q94,372 124,372 H388 Q418,372 408,344 L288,176 V72", B(0xC8FF46, 0x6EFF00), 13)
        .Dot(206, 316, 15, B(0xF0FFB4)).Dot(284, 298, 11, B(0xF0FFB4)).Dot(332, 334, 14, B(0xF0FFB4)).Ring(256, 214, 13, 13, B(0xD2FF64), 7).Ring(330, 120, 16, 16, B(0xB43CFF), 7).Ring(372, 74, 10, 10, B(0xB43CFF), 6),

    // ── Modes ──
    ["screensync"] = () => new Neon(0x3C28C8)
        .Line("M112,96 H400 Q414,96 414,110 V278 Q414,292 400,292 H112 Q98,292 98,278 V110 Q98,96 112,96 Z", Across(0x00DCFF, 0x8C46FF, 0xFF3CA0), 14)
        .Fill("M130,128 H382 V260 H130 Z", Across(0x00DCFF, 0x8C46FF, 0xFF3CA0), 0.30).Line("M216,340 H296 M256,298 V336", B(0x96AAD2), 11)
        .Line("M60,130 V258", B(0x00DCFF), 10, 0.8).Line("M452,130 V258", B(0xFF3CA0), 10, 0.8).Line("M150,56 H362", B(0x8C46FF), 10, 0.8),
    ["screensound"] = () => new Neon(0x5A1EC8)
        .Line("M112,96 H400 Q414,96 414,110 V278 Q414,292 400,292 H112 Q98,292 98,278 V110 Q98,96 112,96 Z", Across(0x00DCFF, 0x8C46FF, 0xFF3CA0), 14)
        .Line(Bars(148, 36, 194, 22, 48, 30, 70, 44, 58, 24), Across(0x00FFD2, 0xB478FF, 0xFFB43C), 15)
        .Line("M216,340 H296 M256,298 V336", B(0x96AAD2), 11)
        .Line("M62,150 V238 M30,176 V212", B(0x00DCFF), 10, 0.9).Line("M450,150 V238 M482,176 V212", B(0xFF3CA0), 10, 0.9),
    ["gamemode"] = () => new Neon(0xC83C00)
        .Line("M170,120 H342 C412,120 440,196 444,272 C446,326 396,340 366,300 L340,266 H172 L146,300 C116,340 66,326 68,272 C72,196 100,120 170,120 Z", B(0xFFC83C, 0xFF5A1E, 0xFF286E), 14)
        .Line("M168,168 V224 M140,196 H196", B(0xFFFFFF), 13).Dot(346, 170, 12, B(0x00DCFF)).Dot(346, 222, 12, B(0x3CFF82)).Dot(320, 196, 12, B(0xFFDC28)).Dot(372, 196, 12, B(0xFF3C8C)),
    ["alllights"] = () => new Neon(0x00966E)
        .Lamp(B(0xF0FFE6, 0x64FFB4), B(0x3CFFAA)),
    ["effects"] = () => new Neon(0x8C14C8)
        .Fill(Star(226, 232, 142, 34), B(0xFF96F0, 0xA03CFF, 0x3C8CFF), 0.8).Line(Star(226, 232, 142, 34), B(0xFFBEFA, 0xB45AFF, 0x5AAAFF), 9)
        .Fill(Star(384, 118, 74, 18), B(0xFFE678, 0xFFAA28)).Fill(Star(392, 316, 54, 13), B(0x64FFDC, 0x00C8FF)).Fill(Star(104, 104, 46, 11), B(0xFF78B4)),

    // ── White light ──
    ["coolwhite"] = () => new Neon(0x5AA0FF).Lamp(B(0xF0FAFF, 0x8CD2FF), B(0x96DCFF)),
    ["warmwhite"] = () => new Neon(0xFF7814).Lamp(B(0xFFF0BE, 0xFFA03C), B(0xFFAA46)),

    // ── Music Reactive ──
    ["bassflash"] = () => new Neon(0xFF1464)
        .Ring(256, 214, 74, 74, B(0xFF2878), 15).Dot(256, 214, 30, B(0xFFC8DC))
        .Line("M158,116 A139,139 0 0 0 158,312 M354,116 A139,139 0 0 1 354,312", B(0xFF5AA0), 13).Line("M108,72 A200,200 0 0 0 108,356 M404,72 A200,200 0 0 1 404,356", B(0xA03CFF), 11),
    ["groove"] = () => new Neon(0x7814FF)
        .Ring(256, 214, 150, 150, B(0xB43CFF), 13).Ring(256, 214, 104, 104, B(0x7850FF), 6, 0, 0.8).Ring(256, 214, 72, 72, B(0x7850FF), 6, 0, 0.8)
        .Dot(256, 214, 34, B(0xFF46A0)).Dot(256, 214, 8, B(0x12041E)).Line("M430,70 L404,196 L330,262", B(0x00DCFF), 12).Dot(430, 70, 14, B(0xBEF5FF)),
    ["waves"] = () => new Neon(0x0078FF)
        .Dot(256, 214, 18, B(0xFFFFFF)).Line("M214,150 A76,76 0 0 0 214,278 M298,150 A76,76 0 0 1 298,278", B(0x00F0FF), 14)
        .Line("M168,104 A140,140 0 0 0 168,324 M344,104 A140,140 0 0 1 344,324", B(0x2896FF), 13).Line("M120,62 A206,206 0 0 0 120,366 M392,62 A206,206 0 0 1 392,366", B(0x6E46FF), 12),
    ["colordrop"] = () => new Neon(0xB400C8)
        .Line("M256,62 C310,134 344,178 344,226 A88,88 0 0 1 168,226 C168,178 202,134 256,62 Z", B(0xFFD23C, 0xFF3C82, 0x8C3CFF), 15)
        .Line("M222,196 V252 M256,170 V272 M290,204 V244", B(0xFFFFFF), 11, 0.95)
        .Line("M96,332 Q256,398 416,332", Across(0x00DCFF, 0x00FFB4, 0xFFD23C), 11).Dot(96, 170, 13, B(0x00DCFF)).Dot(416, 170, 13, B(0xFFB428)).Dot(70, 250, 9, B(0x00FFB4)).Dot(442, 250, 9, B(0xFF5078)),
    ["musicpingpong"] = () => new Neon(0x5000C8)
        .Line("M84,120 V308", B(0xFF1E96), 24).Line("M428,120 V308", B(0x00D2FF), 24)
        .Line("M112,300 Q190,60 268,214", B(0xFFFFFF), 6, 0.45).Dot(300, 250, 26, B(0xFFFFFF)).Line("M256,72 V104 M256,138 V170 M256,300 V332", B(0x8C64FF), 8, 0.8)
        .Line("M340,226 L380,190", B(0xBEF0FF), 7, 0.6),
    ["musiccomets"] = () => new Neon(0x0064C8)
        .Line("M70,330 L300,150", Across(0x3C28FF, 0xFF1E96, 0xFFA03C), 16).Dot(316, 138, 24, B(0xFFFFFF)).Line("M120,350 L286,218", Across(0x5028FF, 0xFF3CA0), 7, 0.7).Line("M72,268 L238,142", Across(0x5028FF, 0xFF3CA0), 7, 0.7)
        .Line("M440,300 L346,370", B(0x00DCFF), 13).Dot(334, 378, 15, B(0xDCFFFF)).Dot(404, 84, 7, B(0xFFFFFF)).Dot(440, 170, 5, B(0x96DCFF)).Dot(120, 96, 6, B(0xFFC8E6)),
    ["musicenergy"] = () => new Neon(0xC83200)
        .Line("M88,344 V290", B(0x2882FF), 28).Line("M156,344 V244", B(0x8C46FF), 28).Line("M224,344 V196", B(0xFF1E96), 28).Line("M292,344 V148", B(0xFF5028), 28).Line("M360,344 V104", B(0xFFB41E), 28)
        .Line("M424,52 V84 M424,140 V172 M368,60 L386,78 M480,60 L462,78", B(0xFFE678), 8).Dot(424, 112, 16, B(0xFFFFE6)),

    // ── VU Fill ──
    ["voiceglow"] = () => new Neon(0xFF288C).Glyph(MaterialIconKind.MicrophoneVariant, B(0xFFA0D2, 0xFF288C)),
    ["mirroreq"] = () => new Neon(0x6E14FF).Line(Bars(76, 40, 214, 26, 48, 84, 122, 158, 158, 122, 84, 48, 26), Across(0x00DCFF, 0x8C46FF, 0xFF1E96, 0x8C46FF, 0x00DCFF), 20),
    ["beatrain"] = () => new Neon(0x0078C8)
        .Line("M88,80 V150 M88,214 V300 M172,130 V240 M256,64 V120 M256,186 V310 M340,110 V220 M424,72 V140 M424,206 V290", Across(0x00DCFF, 0x5082FF, 0xB446FF, 0xFF3CA0), 15)
        .Line("M60,346 H116 M144,300 H200 M228,358 H284 M312,284 H368 M396,340 H452", Across(0x00DCFF, 0x5082FF, 0xB446FF, 0xFF3CA0), 10),
    ["bassbloom"] = () =>
    {
        var n = new Neon(0xC81496);
        for (int p = 0; p < 8; p++) n.Line(Petal(256, 214, p * 45, 158, 38), p % 2 == 0 ? B(0xFF46A0) : B(0xA046FF), 9);
        return n.Dot(256, 214, 26, B(0xFFE6FA));
    },
    ["prismeq"] = () => new Neon(0x5A5AFF).Line(Bars(84, 49, 214, 60, 130, 96, 150, 74, 112, 52, 88), Across(0xFF2846, 0xFFA01E, 0xE6FF28, 0x28FF78, 0x1EC8FF, 0x6446FF, 0xFF32DC), 24),
    ["gravimeter"] = () => new Neon(0x00A064)
        .Line("M186,352 H326 M186,308 H326 M186,264 H326 M186,220 H326", B(0xFFDC28, 0x00FF8C), 24).Line("M186,176 H326", B(0xFFB428), 24, 0.35).Dot(256, 92, 22, B(0xFFFFFF)).Line("M256,128 V146", B(0xB4FFDC), 7, 0.6),
    ["soundriver"] = () => new Neon(0x0064C8)
        .Line(Curve(40, 472, x => 150 + 62 * Math.Sin(x / 38) * Math.Exp(-Math.Pow((x - 256) / 170, 2))), Across(0x00FFC8, 0x00B4FF, 0x8C46FF, 0xFF32A0), 15)
        .Line(Curve(40, 472, x => 222 + 74 * Math.Sin(x / 30 + 1) * Math.Exp(-Math.Pow((x - 230) / 160, 2))), Across(0x00C8FF, 0x5064FF, 0xDC3CFF, 0xFF7846), 13)
        .Line(Curve(40, 472, x => 300 + 46 * Math.Sin(x / 44 + 2) * Math.Exp(-Math.Pow((x - 280) / 180, 2))), Across(0x0078FF, 0x8C3CFF, 0xFF3C8C, 0xFFB43C), 11),
    ["headon"] = () => new Neon(0x781478)
        .Line("M70,130 L150,214 L70,298 M138,130 L218,214 L138,298", B(0xFF1E50), 20).Line("M442,130 L362,214 L442,298 M374,130 L294,214 L374,298", B(0x1E96FF), 20)
        .Fill("M256,96 L268,196 L300,214 L268,232 L256,332 L244,232 L212,214 L244,196 Z", B(0xFFFFFF)),
    ["beatpads"] = () =>
    {
        var n = new Neon(0x5014B4);
        uint[] colors = { 0xFF1E8C, 0x3C46A0, 0x00DCFF, 0x3C46A0, 0xFFB41E, 0x7846FF, 0x00FFA0, 0x3C46A0, 0xFF5028 };
        for (int i = 0; i < 9; i++)
        {
            double x = 108 + i % 3 * 104, y = 66 + i / 3 * 104;
            bool lit = colors[i] != 0x3C46A0;
            string pad = F($"M{x + 14},{y} H{x + 74} Q{x + 88},{y} {x + 88},{y + 14} V{y + 74} Q{x + 88},{y + 88} {x + 74},{y + 88} H{x + 14} Q{x},{y + 88} {x},{y + 74} V{y + 14} Q{x},{y} {x + 14},{y} Z");
            n.Fill(pad, B(colors[i]), lit ? 0.75 : 0.14).Line(pad, B(colors[i]), 7, lit ? 1 : 0.6);
        }
        return n;
    },
    ["ripples"] = () => new Neon(0x0064B4)
        .Ring(256, 268, 44, 15, B(0xDCFFFF), 12).Ring(256, 268, 104, 38, B(0x00E6FF), 12).Ring(256, 268, 164, 62, B(0x288CFF), 11).Ring(256, 268, 214, 86, B(0x6446FF), 9, 0, 0.75)
        .Fill("M256,70 C276,102 292,122 292,146 A36,36 0 0 1 220,146 C220,122 236,102 256,70 Z", B(0xFFFFFF, 0x00DCFF)).Line("M256,196 V222", B(0x96F0FF), 7, 0.7),

    // ── The older effects ──
    ["blackhole"] = () => new Neon(0x5A1EFF)
        .Ring(256, 214, 196, 52, Across(0xFF7828, 0xFFD28C, 0xFF46A0, 0x7846FF), 17, -14).Fill(new EllipseGeometry(new System.Windows.Point(256, 214), 84, 84), B(0x020208)).Ring(256, 214, 88, 88, B(0xC8AAFF, 0x783CFF), 12)
        .Line("M70,254 Q180,292 300,246 Q400,206 440,168", Across(0xFF7828, 0xFFE6B4, 0xFF50A0), 15).Dot(92, 92, 5, B(0xFFFFFF)).Dot(404, 92, 6, B(0xFFFFFF)).Dot(410, 330, 5, B(0xC8B4FF)).Dot(130, 344, 6, B(0xC8B4FF)),
    ["lavalamp"] = () => new Neon(0xC81E50)
        .Line("M214,92 H298 L340,296 H172 Z", B(0xFF6EBE, 0xFF5A28), 12).Line("M184,330 H328 L346,376 H166 Z", B(0xB43CFF), 11).Line("M218,60 H294 V88 H218 Z", B(0xB43CFF), 10)
        .Dot(248, 142, 18, B(0xFFB428)).Dot(276, 196, 27, B(0xFF7828)).Dot(232, 254, 34, B(0xFF3C5A)).Dot(302, 268, 13, B(0xFFA028)),
    ["bubbles"] = () => new Neon(0x0078C8)
        .Ring(206, 238, 96, 96, B(0x64E6FF, 0x5078FF), 13).Line("M152,204 A64,64 0 0 1 200,170", B(0xFFFFFF), 10).Ring(362, 142, 58, 58, B(0xC896FF, 0x5A8CFF), 11).Line("M330,122 A38,38 0 0 1 358,104", B(0xFFFFFF), 8)
        .Ring(366, 308, 38, 38, B(0x50FFDC), 9).Ring(262, 84, 24, 24, B(0x8CD2FF), 8).Ring(106, 96, 17, 17, B(0xFF8CE6), 7),
    ["fractalmotion"] = () =>
    {
        var n = new Neon(0x8C14DC);
        void Tri(double x, double y, double s, int depth)
        {
            if (depth == 0) { n.Line(F($"M{x},{y} L{x + s},{y} L{x + s / 2},{y - s * 0.866} Z"), B(0xFF78F0, 0xA03CFF, 0x28A0FF), 8); return; }
            Tri(x, y, s / 2, depth - 1); Tri(x + s / 2, y, s / 2, depth - 1); Tri(x + s / 4, y - s * 0.433, s / 2, depth - 1);
        }
        Tri(76, 364, 360, 2);
        return n;
    },
    ["noisemap"] = () => new Neon(0x009682)
        .Line("M256,72 C340,70 420,130 410,214 C402,300 330,352 250,346 C160,342 96,290 104,206 C112,128 176,74 256,72 Z", B(0x00FFD2, 0x00A0FF), 11)
        .Line("M262,122 C326,124 368,166 358,222 C350,276 296,304 244,296 C186,288 150,254 158,204 C166,152 208,120 262,122 Z", B(0x64FF96, 0x00D2C8), 11)
        .Line("M266,172 C300,176 316,198 306,226 C296,252 262,258 236,248 C208,236 204,212 214,194 C224,176 244,170 266,172 Z", B(0xFFE650, 0x96FF50), 11).Dot(260, 214, 10, B(0xFFFFFF)),
    ["movingpanes"] = () => new Neon(0xB47800)
        .Fill("M92,110 L176,76 V322 L92,356 Z", B(0xFFC83C), 0.5).Line("M92,110 L176,76 V322 L92,356 Z", B(0xFFD250), 10).Fill("M214,110 L298,76 V322 L214,356 Z", B(0xFF5A78), 0.5).Line("M214,110 L298,76 V322 L214,356 Z", B(0xFF648C), 10)
        .Fill("M336,110 L420,76 V322 L336,356 Z", B(0x7850FF), 0.5).Line("M336,110 L420,76 V322 L336,356 Z", B(0x8C64FF), 10),
    ["sunrise"] = () => new Neon(0xDC5000)
        .Fill("M156,272 A100,100 0 0 1 356,272 Z", B(0xFFE678, 0xFF7828), 0.85).Line("M156,272 A100,100 0 0 1 356,272", B(0xFFDC5A, 0xFF8232), 11).Line("M256,82 V130 M140,128 L170,162 M372,128 L342,162 M82,218 L126,232 M430,218 L386,232", B(0xFFC83C), 13)
        .Line("M60,300 H452", B(0xFF7850), 12).Line("M110,338 H402", B(0xFF508C), 11).Line("M176,374 H336", B(0xB450FF), 10),
    ["shimmer"] = () => new Neon(0xB4963C)
        .Fill(Star(236, 224, 150, 34), B(0xFFFFE6, 0xFFD250), 0.8).Line(Star(236, 224, 150, 34), B(0xFFF0A0, 0xFFC83C), 8).Fill(Star(394, 108, 62, 15), B(0xFFC8F0)).Fill(Star(396, 322, 46, 11), B(0xA0E6FF)).Fill(Star(98, 98, 40, 10), B(0xC8AAFF)),
    ["spotsfade"] = () => new Neon(0x00965A)
        .Dot(180, 160, 62, B(0x50FFAA), 0.95).Dot(336, 120, 40, B(0x28B4FF), 0.75).Dot(348, 270, 72, B(0x3CDCFF), 0.6).Dot(190, 312, 44, B(0xA0FF64), 0.45).Dot(90, 256, 24, B(0x50FFD2), 0.35).Dot(430, 180, 20, B(0x78A0FF), 0.35),
    ["streamdual"] = () => new Neon(0x3C1EDC)
        .Line("M72,164 H400 M346,104 L408,164 L346,224", B(0x1EB4FF), 20).Line("M440,284 H112 M166,224 L104,284 L166,344", B(0xFF3C96), 20),
    ["colorclouds"] = () => new Neon(0x5A64DC)
        .Fill("M128,322 A66,66 0 0 1 130,190 A102,102 0 0 1 322,152 A82,82 0 0 1 402,322 Z", Across(0x3CC8FF, 0xA078FF, 0xFF82C8), 0.45).Line("M128,322 A66,66 0 0 1 130,190 A102,102 0 0 1 322,152 A82,82 0 0 1 402,322 Z", Across(0x50DCFF, 0xAA8CFF, 0xFF8CD2), 14)
        .Line("M330,98 A60,60 0 0 1 438,150", B(0xFFC896), 11),
    ["fireflygarden"] = () => new Neon(0x3C7800)
        .Line("M120,372 Q110,300 70,262 M170,372 Q172,270 136,206 M246,372 Q240,300 268,236 M320,372 Q322,280 366,222 M382,372 Q388,322 432,290", B(0x46C85A, 0x148C3C), 10)
        .Dot(136, 122, 17, B(0xF0FF78)).Dot(250, 84, 13, B(0xFFE664)).Dot(334, 146, 20, B(0xDCFF50)).Dot(430, 110, 11, B(0xFFDC50)).Dot(212, 186, 10, B(0xF0FF96)).Dot(424, 218, 14, B(0xDCFF64)).Dot(66, 196, 9, B(0xFFE678)),
    ["sparkler"] = () =>
    {
        var n = new Neon(0xC87800).Line("M286,232 L150,384", B(0x96A0B4), 11, 0.9);
        for (int i = 0; i < 16; i++)
        {
            double a = i * Math.PI / 8, near = 38, far = i % 2 == 0 ? 158 : 104, cx = 296, cy = 206;
            n.Line(F($"M{cx + near * Math.Cos(a):F1},{cy + near * Math.Sin(a):F1} L{cx + far * Math.Cos(a):F1},{cy + far * Math.Sin(a):F1}"), i % 2 == 0 ? B(0xFFC83C) : B(0xFF8232), 7);
        }
        return n.Dot(296, 206, 24, B(0xFFFFF0));
    },
    ["dancingshadows"] = () => new Neon(0x5014DC)
        .Line("M214,86 V340", B(0x00DCFF), 30, 0.9).Line("M130,130 Q90,214 130,298", B(0x8C46FF), 20).Line("M298,130 Q338,214 298,298", B(0x8C46FF), 20).Line("M372,96 Q436,214 372,332", B(0x5028DC), 14, 0.7).Line("M62,96 Q0,214 62,332", B(0x5028DC), 14, 0.7),
    ["novaburst"] = () =>
    {
        var n = new Neon(0xC81EB4);
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6 + 0.13, far = i % 2 == 0 ? 176 : 128;
            n.Line(F($"M{256 + 76 * Math.Cos(a):F1},{214 + 76 * Math.Sin(a):F1} L{256 + far * Math.Cos(a):F1},{214 + far * Math.Sin(a):F1}"), i % 2 == 0 ? B(0xFF5AD2) : B(0x6E96FF), 12);
        }
        return n.Dot(256, 214, 40, B(0xFFF0FF)).Ring(256, 214, 54, 54, B(0xFF5AD2), 9);
    },
    ["chromaticspring"] = () => new Neon(0x00A08C)
        .Line(Coil(90, 422, 214, 74, 5), Across(0x00FFD2, 0x3CB4FF, 0xB45AFF, 0xFF46B4), 15),
    ["rgboverdrive"] = () => new Neon(0xB40050)
        .Line("M98,310 A166,166 0 1 1 414,310", Across(0x00E5FF, 0x8C46FF, 0xFF1E78, 0xFF7828), 20).Line("M256,232 L358,140", B(0xFFFFFF), 14).Dot(256, 232, 20, B(0xFF1E78)).Line("M190,330 H322", B(0xFF1E78), 13),
    ["lasergrid"] = () => new Neon(0x640096)
        .Line("M70,78 L442,340 M60,220 L450,150 M130,372 L330,56", B(0x00FFE5), 11).Line("M442,78 L70,340 M60,150 L450,268 M382,372 L190,56", B(0xFF2D95), 11).Dot(256, 209, 16, B(0xFFFFFF)),
    ["hyperdrive"] = () =>
    {
        var n = new Neon(0x3C28DC);
        for (int i = 0; i < 18; i++)
        {
            double a = i * Math.PI / 9 + 0.09, near = 44 + i * 37 % 50, far = near + 74 + i * 53 % 70;
            n.Line(F($"M{256 + near * Math.Cos(a):F1},{214 + near * 0.86 * Math.Sin(a):F1} L{256 + far * Math.Cos(a):F1},{214 + far * 0.86 * Math.Sin(a):F1}"), (i % 3) switch { 0 => B(0x00E5FF), 1 => B(0x9664FF), _ => B(0xC8DCFF) }, 9);
        }
        return n.Dot(256, 214, 13, B(0xFFFFFF));
    },
    ["prismpulse"] = () => new Neon(0x5A5ABE)
        .Line("M256,84 L356,300 H156 Z", B(0xE6F0FF, 0x96AAFF), 13).Line("M40,250 L200,206", B(0xFFFFFF), 10)
        .Line("M312,196 L472,140", B(0xFF3246), 9).Line("M318,206 L474,176", B(0xFFB41E), 9).Line("M322,216 L476,212", B(0x3CFF78), 9).Line("M326,226 L474,248", B(0x1EB4FF), 9).Line("M330,238 L470,284", B(0xAA3CFF), 9),
    ["colorjuggle"] = () => new Neon(0x9614A0)
        .Line("M108,300 Q256,-30 404,300", B(0x8C78FF), 6, 0.55).Dot(108, 296, 34, B(0xFF3CC8)).Dot(178, 168, 34, B(0xFFC81E)).Dot(334, 168, 34, B(0x3CFF50)).Dot(404, 296, 34, B(0x1EB4FF)).Dot(256, 116, 34, B(0xFF6428)),
    ["spectrumsurge"] = () => new Neon(0x006EB4)
        .Line(Bars(76, 40, 240, 30, 62, 110, 74, 140, 96, 126, 58, 84, 34), Across(0x00E5FF, 0x5078FF, 0xC83CFF, 0xFF3CA0), 18),
    ["starfield"] = () => new Neon(0x28329B)
        .Fill(Star(256, 206, 104, 22), B(0xFFFFFF, 0xA0C8FF)).Fill(Star(120, 116, 52, 12), B(0x96BEFF)).Fill(Star(402, 124, 44, 10), B(0xC8AAFF)).Fill(Star(392, 316, 58, 13), B(0x8CDCFF)).Fill(Star(118, 312, 40, 9), B(0xFFDCB4))
        .Dot(194, 72, 6, B(0xFFFFFF)).Dot(324, 74, 5, B(0xBED2FF)).Dot(76, 218, 5, B(0xBED2FF)).Dot(448, 224, 6, B(0xFFFFFF)).Dot(250, 356, 6, B(0xBED2FF)),
    ["plasma"] = () => new Neon(0x9614DC)
        .Ring(256, 200, 142, 142, B(0xB46EFF, 0x5A3CFF), 13).Dot(256, 200, 20, B(0xFFFFFF)).Line("M256,200 L210,150 L222,112 L186,86 M256,200 L318,168 L330,122 L366,112 M256,200 L236,262 L262,296 L244,336 M256,200 L326,232 L352,274 M256,200 L186,222 L136,206", B(0xFF78F0, 0xDC46FF), 8).Line("M196,372 H316", B(0x7850FF), 15),
    ["nebuladrift"] = () => new Neon(0x5A1EC8)
        .Line(Spiral(256, 214, 18, 176, 1.75, 0), B(0xC896FF, 0x6E3CFF), 14).Line(Spiral(256, 214, 18, 176, 1.75, Math.PI), B(0xFF78C8, 0x3C8CFF), 14).Dot(256, 214, 19, B(0xFFF0FF)).Dot(92, 92, 6, B(0xFFFFFF)).Dot(424, 338, 7, B(0xFFFFFF)).Dot(420, 96, 5, B(0xC8AAFF)),
    ["breathingsync"] = () => new Neon(0x465AB4)
        .Line(Curve(56, 456, x => 218 - 120 * Math.Pow(Math.Sin((x - 56) / 400 * Math.PI * 2), 2) + 50), Across(0x50C8FF, 0xA0B4FF, 0xC88CFF), 17).Line("M56,330 H456", B(0x5A6EC8), 7, 0.6),
    ["fire"] = () => Flame(new Neon(0xDC3C00)),
    ["lava"] = () => new Neon(0xC82800)
        .Line("M60,366 L188,146 H324 L452,366", B(0xB4646E, 0x8C465A), 14).Fill("M196,146 Q226,176 224,232 Q222,284 188,366 H296 Q272,300 288,250 Q302,190 318,146 Z", B(0xFFE650, 0xFF5A00, 0xDC1E00), 0.9)
        .Line("M256,120 V66 M218,122 L196,82 M294,122 L318,82", B(0xFFA01E), 11).Dot(160, 70, 9, B(0xFF6E1E)).Dot(354, 66, 10, B(0xFFB428)).Dot(256, 38, 8, B(0xFFDC50)),
    ["lightning"] = () => new Neon(0x8C7800)
        .Fill("M296,46 L142,232 H244 L204,384 L372,180 H268 Z", B(0xFFFFDC, 0xFFDC28), 0.85).Line("M296,46 L142,232 H244 L204,384 L372,180 H268 Z", B(0xFFF078, 0xFFB414), 11),
    ["police"] = () => new Neon(0x46148C)
        .Line("M120,318 H392 V356 H120 Z", B(0x96AAD2), 11).Fill("M144,296 V214 A106,106 0 0 1 250,108 V296 Z", B(0xFF1E32), 0.65).Line("M144,296 V214 A106,106 0 0 1 250,108 V296 Z", B(0xFF3C46), 12)
        .Fill("M262,296 V108 A106,106 0 0 1 368,214 V296 Z", B(0x1E5AFF), 0.65).Line("M262,296 V108 A106,106 0 0 1 368,214 V296 Z", B(0x3C82FF), 12).Line("M96,124 L66,96 M80,196 H42", B(0xFF3C46), 10).Line("M416,124 L446,96 M432,196 H470", B(0x3C82FF), 10),
    ["scanner"] = () => new Neon(0xB40014)
        .Line("M64,214 H448", Across(0x500008, 0xA0001E, 0xFF1E28, 0xFF3C3C), 26).Dot(392, 214, 34, B(0xFFDCDC)).Line("M64,140 H448 M64,288 H448", B(0x78283C), 8, 0.7),
    ["matrix"] = () => new Neon(0x007832)
        .Line("M84,70 V340 M170,130 V270 M256,60 V372 M342,110 V310 M428,76 V240", B(0x003C1E, 0x00FF78), 12, 0.35)
        .Line("M72,92 H98 M72,150 H98 V176 M84,214 V250 M72,300 H98 M158,160 H184 M170,200 V226 M158,252 H184 M244,84 H270 M256,124 V160 M244,196 H270 V226 M244,268 H270 M256,304 V340 M330,136 H356 M342,176 V206 M330,244 H356 V276 M416,104 H442 M428,140 V170 M416,206 H442", B(0x00FF82), 11).Dot(84, 340, 12, B(0xDCFFE6)).Dot(256, 372, 12, B(0xDCFFE6)).Dot(342, 310, 12, B(0xDCFFE6)).Dot(170, 276, 12, B(0xDCFFE6)).Dot(428, 244, 12, B(0xDCFFE6)),
    ["colorwave"] = () => new Neon(0x00788C)
        .Line(Curve(50, 462, x => 214 + 96 * Math.Sin((x - 50) / 412 * Math.PI * 3)), Across(0x00FFC8, 0x00B4FF, 0x8C46FF, 0xFF3CA0), 24),
    ["rainfall"] = () => new Neon(0x00508C)
        .Line("M150,206 H126 A56,56 0 0 1 126,94 A88,88 0 0 1 292,72 A70,70 0 0 1 390,132 A38,38 0 0 1 384,206 H150", B(0x8CD2FF, 0x3C96FF), 13)
        .Line("M156,246 L132,302 M226,246 L186,340 M296,246 L272,302 M366,246 L326,340", B(0x28C8FF), 13),
    ["waterfall"] = () => new Neon(0x00648C)
        .Line("M60,110 H190 V300 M452,110 H322 V300", B(0x6E8CA0), 12, 0.85).Line("M222,110 V290 M256,96 V306 M290,110 V290", B(0xBEFAFF, 0x00B4FF), 16).Line("M120,344 Q170,312 220,344 T320,344 T420,344", B(0x50F0FF), 12).Dot(180, 304, 8, B(0xDCFFFF)).Dot(332, 304, 8, B(0xDCFFFF)).Dot(256, 330, 7, B(0xFFFFFF)),
    ["rainbow"] = () => new Neon(0x6E3CA0)
        .Line("M70,322 A186,186 0 0 1 442,322", B(0xFF3246), 21).Line("M102,322 A154,154 0 0 1 410,322", B(0xFFA01E), 21).Line("M134,322 A122,122 0 0 1 378,322", B(0xF0F028), 21).Line("M166,322 A90,90 0 0 1 346,322", B(0x28E678), 21).Line("M198,322 A58,58 0 0 1 314,322", B(0x288CFF), 21),
    ["meteor"] = () => new Neon(0xB45000)
        .Line("M96,76 L300,254", B(0xFF5A1E, 0xFFD250), 24).Line("M178,66 L340,206 M76,160 L250,308", B(0xFF8228), 11, 0.8).Dot(328, 280, 50, B(0xFFF0C8)).Ring(328, 280, 58, 58, B(0xFFA028), 9),
    ["heartbeat"] = () => new Neon(0xBE0046)
        .Line("M256,362 L108,216 A84,84 0 0 1 256,122 A84,84 0 0 1 404,216 Z", B(0xFF5A96, 0xFF1450), 14).Line("M48,226 H176 L208,168 L250,292 L284,206 L304,226 H464", B(0xFFDCE6), 11),
};

static Geometry Star(double x, double y, double r, double waist) => Geometry.Parse(F($"M{x},{y - r} Q{x + waist * 0.55:F1},{y - waist * 0.55:F1} {x + r},{y} Q{x + waist * 0.55:F1},{y + waist * 0.55:F1} {x},{y + r} Q{x - waist * 0.55:F1},{y + waist * 0.55:F1} {x - r},{y} Q{x - waist * 0.55:F1},{y - waist * 0.55:F1} {x},{y - r} Z"));

static string Spiral(double cx, double cy, double from, double to, double turns, double start)
{
    var s = new StringBuilder();
    for (int i = 0; i <= 80; i++)
    {
        double p = i / 80.0, a = start + p * turns * Math.PI, r = from + (to - from) * p;
        s.Append(F($"{(i == 0 ? 'M' : 'L')}{cx + r * Math.Cos(a):F1},{cy + r * 0.82 * Math.Sin(a):F1} "));
    }
    return s.ToString();
}

static string Coil(double from, double to, double y, double r, int loops)
{
    var s = new StringBuilder();
    for (int i = 0; i <= 200; i++)
    {
        double p = i / 200.0, a = p * loops * Math.PI * 2;
        s.Append(F($"{(i == 0 ? 'M' : 'L')}{from + (to - from) * p - 34 * Math.Sin(a):F1},{y - r * Math.Cos(a) * 1.35:F1} "));
    }
    return s.ToString();
}

static Neon Flame(Neon n) => n
    .Fill("M262,48 C280,126 374,160 374,258 A118,118 0 0 1 138,258 C138,206 168,180 184,142 C204,160 210,178 212,196 C242,160 262,112 262,48 Z", B(0xFFB41E, 0xFF500A, 0xDC1400), 0.55)
    .Line("M262,48 C280,126 374,160 374,258 A118,118 0 0 1 138,258 C138,206 168,180 184,142 C204,160 210,178 212,196 C242,160 262,112 262,48 Z", B(0xFFC828, 0xFF5A0A, 0xFF280A), 13)
    .Fill("M262,214 C272,250 312,266 312,310 A56,56 0 0 1 200,310 C200,272 248,256 262,214 Z", B(0xFFFFD2, 0xFFD23C));

string folder = args.Length > 0 ? args[0] : "Icons";
Directory.CreateDirectory(folder);
var only = args.Skip(1).ToHashSet();
var drawing = new Thread(() =>
{
    foreach (var (name, draw) in icons)
        if (only.Count == 0 || only.Contains(name)) draw().Save(Path.Combine(folder, $"fx_{name}.jpg"));
    Console.WriteLine($"{(only.Count == 0 ? icons.Count : only.Count)} icons in {Path.GetFullPath(folder)}");
});
drawing.SetApartmentState(ApartmentState.STA);
drawing.Start();
drawing.Join();

static class Shapes
{
    /// <summary>A light bulb with rays.</summary>
    public static Neon Lamp(this Neon n, Brush glass, Brush rays) => n
        .Fill("M222,286 C222,250 178,234 178,176 A78,78 0 0 1 334,176 C334,234 290,250 290,286 Z", glass, 0.80)
        .Line("M222,286 C222,250 178,234 178,176 A78,78 0 0 1 334,176 C334,234 290,250 290,286 Z", glass, 11)
        .Line("M226,322 H286 M236,354 H276", rays, 12)
        .Line("M256,34 V62 M140,66 L160,88 M372,66 L352,88 M92,176 H122 M420,176 H390 M130,272 L152,254 M382,272 L360,254", rays, 12);
}
