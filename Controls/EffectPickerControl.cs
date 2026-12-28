using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AmpUp.Controls
{
    public class EffectPickerControl : Border
    {
        // ── Events ───────────────────────────────────────────────────────
        public event EventHandler? SelectionChanged;
        public event EventHandler<LightEffect>? EffectHovered;
        public event EventHandler? EffectHoverEnd;
        /// <summary>Fired when the user toggles a tile's favorite star. Args = full updated favorites list.</summary>
        public event EventHandler<List<LightEffect>>? FavoritesChanged;

        // Special category index for the Favorites view.
        public const int FavoritesCategoryIndex = 4;

        // ── Public properties ────────────────────────────────────────────
        private Color _accentColor = ThemeManager.Accent;
        public Color AccentColor
        {
            get => _accentColor;
            set
            {
                _accentColor = value;
                UpdateAllVisuals();
            }
        }

        private int _selectedIndex = -1;
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (value < -1 || value >= _tiles.Count) return;
                if (_selectedIndex == value) return;
                _selectedIndex = value;
                UpdateAllVisuals();
                // Don't fire event from setter — only from user clicks
            }
        }

        public object? SelectedTag => _selectedIndex >= 0 && _selectedIndex < _tiles.Count
            ? (object)_tiles[_selectedIndex].Effect
            : null;

        public LightEffect SelectedEffect
        {
            get => _selectedIndex >= 0 && _selectedIndex < _tiles.Count
                ? _tiles[_selectedIndex].Effect
                : LightEffect.SingleColor;
            set
            {
                for (int i = 0; i < _tiles.Count; i++)
                {
                    if (_tiles[i].Effect == value)
                    {
                        SelectedIndex = i;
                        return;
                    }
                }
            }
        }

        /// <summary>The name an effect goes by in this picker.</summary>
        public string LabelOf(LightEffect effect) => _tiles.FirstOrDefault(t => t.Effect == effect)?.Label.Text ?? effect.ToString();

        // ── Category visibility ──────────────────────────────────────────
        private readonly List<TextBlock> _categoryHeaders = new();
        private readonly List<FlowColumns> _categoryPanels = new();
        private int _visibleCategory = -1;

        public int VisibleCategory => _visibleCategory;

        /// <summary>
        /// Show only the specified category: 0=static, 1=animated, 2=reactive, 3=global, 4=favorites.
        /// Pass -1 to show all categories.
        /// </summary>
        public void SetVisibleCategory(int cat)
        {
            _visibleCategory = cat;

            bool showFavorites = cat == FavoritesCategoryIndex;
            for (int i = 0; i < _categoryHeaders.Count; i++)
            {
                bool thisOne = cat == -1 || cat == i;
                var vis = (thisOne && !showFavorites) ? Visibility.Visible : Visibility.Collapsed;
                _categoryHeaders[i].Visibility = vis;
                _categoryPanels[i].Visibility = vis;
            }

            if (_favoritesHeader != null && _favoritesPanel != null)
            {
                var vis = showFavorites ? Visibility.Visible : Visibility.Collapsed;
                _favoritesHeader.Visibility = vis;
                _favoritesPanel.Visibility = vis;
                if (showFavorites) RebuildFavoritesPanel();
            }
        }

        // ── Favorites ────────────────────────────────────────────────────
        private readonly HashSet<LightEffect> _favorites = new();
        private TextBlock? _favoritesHeader;
        private FlowColumns? _favoritesPanel;
        /// <summary>Placeholder message shown in the favorites panel when the list is empty.</summary>
        private TextBlock? _favoritesEmpty;

        /// <summary>Get or set the favorited effects. Setting rebuilds visuals.</summary>
        public IReadOnlyCollection<LightEffect> Favorites => _favorites;

        public void SetFavorites(IEnumerable<LightEffect> favorites)
        {
            _favorites.Clear();
            foreach (var f in favorites) _favorites.Add(f);
            UpdateAllVisuals();
            if (_visibleCategory == FavoritesCategoryIndex)
                RebuildFavoritesPanel();
        }

        public bool IsFavorite(LightEffect effect) => _favorites.Contains(effect);

        private void ToggleFavorite(LightEffect effect)
        {
            if (_favorites.Contains(effect)) _favorites.Remove(effect);
            else _favorites.Add(effect);

            // Update star visuals on all real tiles matching this effect
            foreach (var t in _tiles)
            {
                if (t.Effect == effect && t.FavoriteDot != null)
                    UpdateStarVisual(t);
            }

            if (_visibleCategory == FavoritesCategoryIndex)
                RebuildFavoritesPanel();

            FavoritesChanged?.Invoke(this, new List<LightEffect>(_favorites));
        }

        // ── Internals ────────────────────────────────────────────────────
        private readonly bool _showGlobal;
        private readonly MiniLights.Scene _scene;
        private readonly bool _showFavorites;
        private readonly List<EffectTile> _tiles = new();
        /// <summary>Duplicate tiles created for the Favorites view (separate from _tiles).</summary>
        private readonly List<EffectTile> _favoriteTiles = new();

        private class EffectTile
        {
            public Border Container = null!;
            public MiniLights Preview = null!;
            public TextBlock Label = null!;
            public Ellipse? FavoriteDot; // small gold dot shown only when favorited
            public LightEffect Effect;
            public bool IsHovered;
            public bool OwnColors; // shown in the user's colors
        }

        // Per-effect colors — each tile gets its own personality
        public static readonly Dictionary<LightEffect, Color> EffectColors = new()
        {
            { LightEffect.Off,          Color.FromRgb(0x88, 0x88, 0x88) }, // grey
            { LightEffect.SingleColor,  Color.FromRgb(0x64, 0xB5, 0xF6) }, // soft blue
            { LightEffect.ColorBlend,   Color.FromRgb(0xBA, 0x68, 0xC8) }, // purple
            { LightEffect.ColorBlendMute, Color.FromRgb(0xCE, 0x93, 0xD8) }, // whole-dial blend + mute
            { LightEffect.PositionFill, Color.FromRgb(0x4D, 0xD0, 0xE1) }, // cyan
            { LightEffect.GradientFill, Color.FromRgb(0xAE, 0xD5, 0x81) }, // lime green
            { LightEffect.Blink,        Color.FromRgb(0xFF, 0xD5, 0x4F) }, // gold
            { LightEffect.Pulse,        Color.FromRgb(0xE0, 0x6C, 0x9F) }, // pink
            { LightEffect.Breathing,    Color.FromRgb(0x80, 0xCB, 0xC4) }, // teal
            { LightEffect.Fire,         Color.FromRgb(0xFF, 0x8A, 0x3D) }, // orange
            { LightEffect.Comet,        Color.FromRgb(0x7C, 0x8C, 0xF8) }, // indigo
            { LightEffect.Sparkle,      Color.FromRgb(0xFF, 0xF1, 0x76) }, // bright yellow
            { LightEffect.RainbowWave,  Color.FromRgb(0xEF, 0x53, 0x50) }, // red
            { LightEffect.RainbowCycle, Color.FromRgb(0x66, 0xBB, 0x6A) }, // green
            { LightEffect.MicStatus,    Color.FromRgb(0x42, 0xA5, 0xF5) }, // blue
            { LightEffect.DeviceMute,   Color.FromRgb(0xEF, 0x53, 0x50) }, // red
            { LightEffect.ObsLive,      Color.FromRgb(0xFF, 0x17, 0x44) }, // on-air red
            { LightEffect.AudioReactive,ThemeManager.Accent }, // accent green
            { LightEffect.AudioPositionBlend, Color.FromRgb(0x00, 0xBF, 0xA5) }, // teal

            // New static effects
            { LightEffect.PositionBlend,    Color.FromRgb(0x80, 0xDE, 0xEA) }, // light cyan
            { LightEffect.BlendSweep,       Color.FromRgb(0x41, 0xC8, 0xE8) }, // cyan, sweeps to companion pink
            { LightEffect.PositionBlendMute,Color.FromRgb(0xFF, 0x70, 0x43) }, // orange-red (blend + mute)
            { LightEffect.CycleFill,        Color.FromRgb(0xE0, 0x6C, 0x9F) }, // pink
            { LightEffect.RainbowFill,      Color.FromRgb(0xFF, 0xD5, 0x4F) }, // gold

            // New per-knob 3-LED effects
            { LightEffect.PingPong,     Color.FromRgb(0x29, 0xB6, 0xF6) }, // light blue
            { LightEffect.Stack,        Color.FromRgb(0x66, 0xBB, 0x6A) }, // green
            { LightEffect.Wave,         Color.FromRgb(0x26, 0xC6, 0xDA) }, // cyan
            { LightEffect.Candle,       Color.FromRgb(0xFF, 0xCA, 0x28) }, // amber
            { LightEffect.Wheel,        Color.FromRgb(0xB3, 0x9D, 0xDB) }, // lavender
            { LightEffect.RainbowWheel, Color.FromRgb(0xEF, 0x53, 0x50) }, // red
            { LightEffect.Heartbeat,    Color.FromRgb(0xE5, 0x39, 0x35) }, // deep red
            { LightEffect.Plasma,       Color.FromRgb(0xCE, 0x93, 0xD8) }, // light purple
            { LightEffect.Drip,         Color.FromRgb(0x42, 0xA5, 0xF5) }, // blue

            // Reactive/Status effects
            { LightEffect.ProgramMute,   Color.FromRgb(0xFF, 0x8A, 0x65) }, // deep orange
            { LightEffect.ProgramStatus, Color.FromRgb(0x00, 0x96, 0xFF) }, // blue
            { LightEffect.AppGroupMute,  Color.FromRgb(0xAB, 0x47, 0xBC) }, // purple
            { LightEffect.DeviceSelect,  Color.FromRgb(0x4D, 0xD0, 0xE1) }, // cyan
            { LightEffect.DevicePositionFill, Color.FromRgb(0x26, 0xC6, 0xDA) }, // cyan

            // Global-spanning effects
            { LightEffect.Scanner,       Color.FromRgb(0xEF, 0x53, 0x50) }, // red
            { LightEffect.MeteorRain,    Color.FromRgb(0x7C, 0x8C, 0xF8) }, // indigo
            { LightEffect.ColorWave,     Color.FromRgb(0xBA, 0x68, 0xC8) }, // purple
            { LightEffect.Segments,      Color.FromRgb(0xFF, 0x8A, 0x3D) }, // orange
            { LightEffect.TheaterChase,  Color.FromRgb(0x26, 0xC6, 0xDA) }, // cyan
            { LightEffect.RainbowScanner,Color.FromRgb(0xEC, 0x40, 0x7A) }, // pink-red
            { LightEffect.SparkleRain,   Color.FromRgb(0xFF, 0xF1, 0x76) }, // bright yellow
            { LightEffect.BreathingSync, Color.FromRgb(0x80, 0xCB, 0xC4) }, // teal
            { LightEffect.FireWall,      Color.FromRgb(0xFF, 0x57, 0x22) }, // deep orange

            // New global-spanning effects
            { LightEffect.DualRacer,     Color.FromRgb(0x42, 0xA5, 0xF5) }, // blue
            { LightEffect.Lightning,     Color.FromRgb(0xFF, 0xF1, 0x76) }, // bright yellow
            { LightEffect.Fillup,        Color.FromRgb(0x66, 0xBB, 0x6A) }, // green
            { LightEffect.Ocean,         Color.FromRgb(0x29, 0xB6, 0xF6) }, // ocean blue
            { LightEffect.Collision,     Color.FromRgb(0xFF, 0x8A, 0x3D) }, // orange
            { LightEffect.DNA,           Color.FromRgb(0xBA, 0x68, 0xC8) }, // purple
            { LightEffect.Rainfall,      Color.FromRgb(0x4D, 0xD0, 0xE1) }, // cyan
            { LightEffect.PoliceLights,  Color.FromRgb(0xEF, 0x53, 0x50) }, // red
            { LightEffect.Aurora,        Color.FromRgb(0x69, 0xF0, 0xAE) }, // aurora green
            { LightEffect.Matrix,        Color.FromRgb(0x00, 0xE6, 0x76) }, // matrix green
            { LightEffect.Starfield,     Color.FromRgb(0xB3, 0x9D, 0xDB) }, // lavender
            { LightEffect.Equalizer,     Color.FromRgb(0x00, 0xE6, 0x76) }, // green (VU)
            { LightEffect.Waterfall,     Color.FromRgb(0x40, 0xC4, 0xFF) }, // sky blue
            { LightEffect.Lava,          Color.FromRgb(0xFF, 0x6E, 0x40) }, // deep orange
            { LightEffect.VuWave,        Color.FromRgb(0xE0, 0x40, 0xFB) }, // magenta
            { LightEffect.NebulaDrift,   Color.FromRgb(0xCE, 0x93, 0xD8) }, // nebula purple
            { LightEffect.OpalWave,      Color.FromRgb(0xD1, 0xC4, 0xE9) }, // pearlescent lilac
            { LightEffect.Bloom,         Color.FromRgb(0xF4, 0x8F, 0xB1) }, // blooming pink
            { LightEffect.ColorTwinkle,  Color.FromRgb(0xFF, 0xF5, 0x9D) }, // pastel gold
            { LightEffect.AuroraVeil,       Color.FromRgb(0x64, 0xFF, 0xDA) }, // mint aurora
            { LightEffect.SolarStorm,       Color.FromRgb(0xFF, 0xB3, 0x00) }, // solar gold
            { LightEffect.StarlightCanopy,  Color.FromRgb(0xD6, 0xCA, 0xFF) }, // violet starlight
            { LightEffect.PlasmaBloom,      Color.FromRgb(0xFF, 0x4F, 0xC8) }, // hot plasma
            { LightEffect.RippleRoom,       Color.FromRgb(0x40, 0xC4, 0xFF) }, // cyan ripple
            { LightEffect.PrismDrift,       Color.FromRgb(0xFF, 0xF5, 0x9D) }, // prism white
            { LightEffect.NebulaRain,       Color.FromRgb(0x9C, 0x7B, 0xFF) }, // nebula violet
            { LightEffect.ReactiveAurora,   Color.FromRgb(0x00, 0xE6, 0x76) }, // reactive green
            { LightEffect.LiquidGlass,      Color.FromRgb(0xB2, 0xEB, 0xF2) }, // glass aqua
            { LightEffect.ChromaLayerStack, Color.FromRgb(0xFF, 0x40, 0x81) }, // chroma pink

            // Room-bright ambient effects
            { LightEffect.ColorMelt,        Color.FromRgb(0xFF, 0x5E, 0x9E) }, // magenta-orange melt
            { LightEffect.GradientFlow,     Color.FromRgb(0x4F, 0xC3, 0xF7) }, // flowing cyan
            { LightEffect.Kaleidoscope,     Color.FromRgb(0xBA, 0x68, 0xC8) }, // kaleido purple
            { LightEffect.NeonFlux,         Color.FromRgb(0x39, 0xFF, 0x14) }, // neon green
            { LightEffect.PastelDrift,      Color.FromRgb(0xF8, 0xBB, 0xD0) }, // pastel pink
            { LightEffect.DuetChase,        Color.FromRgb(0xFF, 0xA7, 0x26) }, // duet orange
            { LightEffect.CloudShift,       Color.FromRgb(0x90, 0xCA, 0xF9) }, // soft cloud blue
            { LightEffect.SunsetGlow,       Color.FromRgb(0xFF, 0x70, 0x43) }, // sunset orange
            { LightEffect.CometTrail,       Color.FromRgb(0x7C, 0x4D, 0xFF) }, // comet violet
            { LightEffect.SpectrumPulse,    Color.FromRgb(0x00, 0xE5, 0xFF) }, // bright cyan
            { LightEffect.Heatwave,         Color.FromRgb(0xFF, 0x6E, 0x40) }, // heat orange
            { LightEffect.Mirage,           Color.FromRgb(0x64, 0xB5, 0xF6) }, // mirage blue
            { LightEffect.CandyStripe,      Color.FromRgb(0xFF, 0x4F, 0x9E) }, // candy pink
            { LightEffect.Riptide,          Color.FromRgb(0x26, 0xC6, 0xDA) }, // riptide teal
            { LightEffect.Moonbeam,         Color.FromRgb(0xCF, 0xD8, 0xDC) }, // moon silver
            { LightEffect.ColorClouds,      Color.FromRgb(0x7E, 0xD6, 0xFF) }, // sky cyan
            { LightEffect.FireflyGarden,    Color.FromRgb(0xD9, 0xFF, 0x6A) }, // firefly lime
            { LightEffect.Sparkler,         Color.FromRgb(0xFF, 0xD1, 0x66) }, // hot gold
            { LightEffect.DancingShadows,   Color.FromRgb(0x7C, 0x4D, 0xFF) }, // velvet violet
            { LightEffect.NovaBurst,        Color.FromRgb(0xFF, 0x5C, 0xD6) }, // nova magenta
            { LightEffect.ChromaticSpring,  Color.FromRgb(0x39, 0xFF, 0xD0) }, // chroma mint
            { LightEffect.RgbOverdrive,     Color.FromRgb(0xFF, 0x17, 0x74) }, // overdrive red
            { LightEffect.LaserGrid,        Color.FromRgb(0x00, 0xFF, 0xE5) }, // laser cyan
            { LightEffect.Hyperdrive,       Color.FromRgb(0x7C, 0x4D, 0xFF) }, // warp violet
            { LightEffect.PrismPulse,       Color.FromRgb(0xFF, 0xEA, 0x00) }, // prism gold
            { LightEffect.ColorJuggle,      Color.FromRgb(0xFF, 0x40, 0xC8) }, // juggling pink
            { LightEffect.SpectrumSurge,    Color.FromRgb(0x00, 0xE5, 0xFF) }, // surge cyan

            // Curated spatial scenes inspired by public WLED/OpenRGB catalogs.
            // Every one follows the selected palette instead of forcing rainbow hues.
            { LightEffect.BlackHole,        Color.FromRgb(0x7C, 0x4D, 0xFF) }, // gravity violet
            { LightEffect.LavaLamp,         Color.FromRgb(0xFF, 0x70, 0x43) }, // molten orange
            { LightEffect.Bubbles,          Color.FromRgb(0x40, 0xC4, 0xFF) }, // aqua glass
            { LightEffect.FractalMotion,    Color.FromRgb(0xE0, 0x40, 0xFB) }, // fractal magenta
            { LightEffect.NoiseMap,         Color.FromRgb(0x26, 0xA6, 0x9A) }, // organic teal
            { LightEffect.MovingPanes,      Color.FromRgb(0xFF, 0xCA, 0x28) }, // warm panels
            { LightEffect.Sunrise,          Color.FromRgb(0xFF, 0x8A, 0x65) }, // dawn coral
            { LightEffect.Shimmer,          Color.FromRgb(0xFF, 0xF5, 0x9D) }, // soft gold
            { LightEffect.SpotsFade,        Color.FromRgb(0x69, 0xF0, 0xAE) }, // mint spots
            { LightEffect.StreamDual,       Color.FromRgb(0x44, 0x8A, 0xFF) }, // electric blue

            // Room scenes (RoomScenes.cs): they always play in their own colors, these are for icons
            { LightEffect.Synthwave,        Color.FromRgb(0xFF, 0x2D, 0x95) },
            { LightEffect.NeonCity,         Color.FromRgb(0x00, 0xDC, 0xFF) },
            { LightEffect.StormFront,       Color.FromRgb(0x5C, 0x7C, 0xFF) },
            { LightEffect.GlowTide,         Color.FromRgb(0x00, 0xE5, 0xD0) },
            { LightEffect.FusionCore,       Color.FromRgb(0x2E, 0x9B, 0xFF) },
            { LightEffect.Hologram,         Color.FromRgb(0xB1, 0x6C, 0xFF) },
            { LightEffect.InkDrop,          Color.FromRgb(0xFF, 0x3D, 0x7A) },
            { LightEffect.MoltenGold,       Color.FromRgb(0xFF, 0xB4, 0x28) },
            { LightEffect.NeonRain,         Color.FromRgb(0xA0, 0x4C, 0xFF) },
            { LightEffect.CrystalCave,      Color.FromRgb(0x4C, 0xC9, 0xFF) },
            { LightEffect.Sakura,           Color.FromRgb(0xFF, 0x7E, 0xB0) },
            { LightEffect.Circuit,          Color.FromRgb(0x00, 0xD7, 0xFF) },
            { LightEffect.Clash,            Color.FromRgb(0xFF, 0x3B, 0x30) },
            { LightEffect.MidnightDrive,    Color.FromRgb(0xFF, 0x8A, 0x2A) },
            { LightEffect.Jellyfish,        Color.FromRgb(0xE0, 0x5C, 0xFF) },
            { LightEffect.Toxic,            Color.FromRgb(0x9C, 0xFF, 0x1E) },
        };

        // ── Constructor ──────────────────────────────────────────────────
        /// <param name="scene">What the effects are shown on.</param>
        public EffectPickerControl(bool showGlobal = false, bool showFavorites = true, MiniLights.Scene scene = MiniLights.Scene.Knob)
        {
            _showGlobal = showGlobal;
            _scene = scene;
            _showFavorites = showFavorites;
            Background = Brushes.Transparent;
            BorderThickness = new Thickness(0);
            SnapsToDevicePixels = true;

            var mainPanel = new StackPanel();
            Child = mainPanel;

            if (_showFavorites)
            {
                // Favorites panel (populated dynamically, shown only when category 4 is selected)
                _favoritesHeader = new TextBlock
                {
                    Text = "Favorites",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 6, 0, 4),
                    Visibility = Visibility.Collapsed,
                };
                _favoritesHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
                mainPanel.Children.Add(_favoritesHeader);

                _favoritesPanel = MakePanel();
                _favoritesPanel.Visibility = Visibility.Collapsed;
                mainPanel.Children.Add(_favoritesPanel);

                _favoritesEmpty = new TextBlock
                {
                    Text = "No favorites yet. Right-click any effect tile to add it here.",
                    FontSize = 11,
                    FontStyle = FontStyles.Italic,
                    Margin = new Thickness(4, 6, 0, 6),
                    Visibility = Visibility.Collapsed,
                };
                _favoritesEmpty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
                mainPanel.Children.Add(_favoritesEmpty);
            }

            // Off is a per-knob choice; Global and Room have their own on/off
            var offTile = _showGlobal
                ? Array.Empty<(LightEffect, string, string, bool)>()
                : new[] { (LightEffect.Off, "○", "Off", false) };
            AddCategory(mainPanel, "Static", offTile.Concat(new[]
            {
                (LightEffect.SingleColor,  "●",   "Solid",    false),
                (LightEffect.ColorBlend,   "◑",   "Blend",    false),
                (LightEffect.ColorBlendMute,   "◑⊘",  "Blend + Mute",false),
                (LightEffect.PositionFill, "▂▅█", "Fill",     false),
                (LightEffect.PositionBlend,    "▂▄▇", "Position Blend",  false),
                (LightEffect.BlendSweep,       "◧▸",  "Sweep",     false),
                (LightEffect.PositionBlendMute,"▂▄⊘", "Position Mute",false),
                (LightEffect.CycleFill,    "▂▅⟳", "Cycle Fill", false),
                (LightEffect.RainbowFill,  "▂▅🌈","Rainbow Fill",   false),
                (LightEffect.GradientFill, "◐",   "Gradient", false),
            }).ToArray());

            AddCategory(mainPanel, "Animated", new[]
            {
                (LightEffect.Blink,        "⚡",  "Blink",   false),
                (LightEffect.Pulse,        "◉",   "Pulse",   false),
                (LightEffect.Breathing,    "〰",  "Breathe", false),
                (LightEffect.Fire,         "♨",   "Fire",    false),
                (LightEffect.Comet,        "☄",   "Comet",   false),
                (LightEffect.Sparkle,      "✦",   "Sparkle", false),
                (LightEffect.PingPong,     "⟷",  "Ping Pong",    false),
                (LightEffect.Stack,        "▁▃▆", "Stack",   false),
                (LightEffect.Wave,         "∿",   "Wave",    false),
                (LightEffect.Candle,       "♢",   "Candle",  false),
                (LightEffect.RainbowWave,  "≈",   "Rainbow", false),
                (LightEffect.RainbowCycle, "⟳",   "Cycle",   false),
                (LightEffect.Wheel,        "⟲",   "Wheel",   false),
                (LightEffect.RainbowWheel, "⊚",   "Rainbow Wheel", false),
                (LightEffect.Heartbeat,    "♥",   "Heartbeat",   false),
                (LightEffect.Plasma,       "◈",   "Plasma",  false),
                (LightEffect.Drip,         "◊",   "Drip",    false),
            });

            AddCategory(mainPanel, "Reactive", new[]
            {
                (LightEffect.MicStatus,     "⏦",   "Mic",      false),
                (LightEffect.DeviceMute,    "⊘",   "Mute",     false),
                (LightEffect.ObsLive,       "●",   "OBS On Air", false),
                (LightEffect.AudioReactive, "♫",   "Audio",    false),
                (LightEffect.AudioPositionBlend, "♫⬍", "Audio + Blend", false),
                (LightEffect.ProgramMute,   "⊗",   "App Mute", false),
                (LightEffect.ProgramStatus, "▂●×", "App Status", false),
                (LightEffect.AppGroupMute,  "⊞",   "Group",    false),
                (LightEffect.DeviceSelect,  "⬡",   "Device",   false),
                (LightEffect.DevicePositionFill, "⬡▂", "Device + Fill", false),
            });

            if (_showGlobal)
            {
                AddCategory(mainPanel, "Scenes", new[]
                {
                    (LightEffect.Synthwave,      "",    "Synthwave", false),
                    (LightEffect.Hologram,       "",    "Hologram",  false),
                    (LightEffect.GlowTide,       "",    "Glow Tide", false),
                    (LightEffect.InkDrop,        "",    "Ink Drop",  false),
                    (LightEffect.MoltenGold,     "",    "Molten Gold", false),
                    (LightEffect.StormFront,     "",    "Storm Front", false),
                    (LightEffect.NeonCity,       "",    "Neon City", false),
                    (LightEffect.FusionCore,     "",    "Fusion Core", false),
                    (LightEffect.NeonRain,       "",    "Neon Rain", false),
                    (LightEffect.CrystalCave,    "",    "Crystal Cave", false),
                    (LightEffect.Sakura,         "",    "Sakura",    false),
                    (LightEffect.Circuit,        "",    "Circuit",   false),
                    (LightEffect.Clash,          "",    "Clash",     false),
                    (LightEffect.MidnightDrive,  "",    "Night Drive", false),
                    (LightEffect.Jellyfish,      "",    "Jellyfish", false),
                    (LightEffect.Toxic,          "",    "Toxic",     false),
                    (LightEffect.Scanner,        "▬",   "Scanner",  false),
                    (LightEffect.MeteorRain,     "☄",   "Meteor",   false),
                    (LightEffect.ColorWave,      "≋",   "Wave",     false),
                    (LightEffect.Segments,       "▮▯",  "Bands",    false),
                    (LightEffect.TheaterChase,   "⋯",   "Chase",    false),
                    (LightEffect.RainbowScanner, "⟿",   "Rainbow Scan",   false),
                    (LightEffect.SparkleRain,    "✧",   "Sparkle",  false),
                    (LightEffect.BreathingSync,  "≈",   "Breath",   false),
                    (LightEffect.FireWall,       "♨",   "Inferno",  false),
                    (LightEffect.DualRacer,      "⇌",   "Racers",   false),
                    (LightEffect.Lightning,      "⚡",  "Bolt",     false),
                    (LightEffect.Fillup,         "▁▃▅▇","Fill Up",  false),
                    (LightEffect.Ocean,          "∿",   "Ocean",    false),
                    (LightEffect.Collision,      "⊕",   "Collide",  false),
                    (LightEffect.DNA,            "⧖",   "Helix",    false),
                    (LightEffect.Rainfall,       "⋮",   "Rain",     false),
                    (LightEffect.PoliceLights,   "⊘",   "Police",   false),
                    (LightEffect.Aurora,         "≈",   "Aurora",   false),
                    (LightEffect.Matrix,         "⋮",   "Matrix",   false),
                    (LightEffect.Starfield,      "✦",   "Stars",    false),
                    (LightEffect.Equalizer,      "▁▃▅",  "EQ",       false),
                    (LightEffect.Waterfall,      "≋",   "Waterfall",false),
                    (LightEffect.Lava,           "◉",   "Lava",     false),
                    (LightEffect.VuWave,         "∿",   "VU Wave",  false),
                    (LightEffect.NebulaDrift,    "✧",   "Nebula",   false),
                    (LightEffect.Vortex,         "◎",   "Vortex",   false),
                    (LightEffect.Shockwave,      "◉",   "Shockwave",false),
                    (LightEffect.Tidal,          "≈",   "Tidal",    false),
                    (LightEffect.Prism,          "▽",   "Prism",    false),
                    (LightEffect.EmberDrift,     "✧",   "Embers",   false),
                    (LightEffect.Glitch,         "⌇",   "Glitch",   false),
                    (LightEffect.OpalWave,       "≈",   "Opal",     false),
                    (LightEffect.Bloom,          "◌",   "Bloom",    false),
                    (LightEffect.ColorTwinkle,   "✦",   "Twinkle",  false),
                    (LightEffect.AuroraVeil,       "AV", "Aurora Veil",   false),
                    (LightEffect.SolarStorm,       "SS", "Solar",    false),
                    (LightEffect.StarlightCanopy,  "SC", "Canopy",   false),
                    (LightEffect.PlasmaBloom,      "PB", "Plasma Bloom",  false),
                    (LightEffect.RippleRoom,       "RR", "Ripple",   false),
                    (LightEffect.PrismDrift,       "PD", "Prism Drift",  false),
                    (LightEffect.NebulaRain,       "NR", "Nebula Rain",   false),
                    (LightEffect.ReactiveAurora,   "RA", "Live Aurora", false),
                    (LightEffect.LiquidGlass,      "LG", "Glass",    false),
                    (LightEffect.ChromaLayerStack, "CL", "Chroma",   false),
                    (LightEffect.ColorMelt,        "◉",  "Melt",     false),
                    (LightEffect.GradientFlow,     "≋",  "Gradient Flow",false),
                    (LightEffect.Kaleidoscope,     "❖",  "Kaleido",  false),
                    (LightEffect.NeonFlux,         "NF", "Neon Flux",false),
                    (LightEffect.PastelDrift,      "✿",  "Pastel",   false),
                    (LightEffect.DuetChase,        "⇄",  "Duet",     false),
                    (LightEffect.CloudShift,       "☁",  "Clouds",   false),
                    (LightEffect.SunsetGlow,       "☀",  "Sunset",   false),
                    (LightEffect.CometTrail,       "⤳",  "Comet Trail",  false),
                    (LightEffect.SpectrumPulse,    "♫",  "Spectrum", false),
                    (LightEffect.Heatwave,         "♨",  "Heatwave", false),
                    (LightEffect.Mirage,           "≈",  "Mirage",   false),
                    (LightEffect.CandyStripe,      "▥",  "Candy",    false),
                    (LightEffect.Riptide,          "∿",  "Riptide",  false),
                    (LightEffect.Moonbeam,         "☾",  "Moonbeam", false),
                    (LightEffect.ColorClouds,      "☁",  "Color Clouds",  false),
                    (LightEffect.FireflyGarden,    "✣",  "Fireflies",false),
                    (LightEffect.Sparkler,         "✺",  "Sparkler", false),
                    (LightEffect.DancingShadows,   "◐",  "Shadows",  false),
                    (LightEffect.NovaBurst,        "✹",  "Nova",     false),
                    (LightEffect.ChromaticSpring,  "≋",  "Chroma Spring", false),
                    (LightEffect.RgbOverdrive,     "⚡",  "Overdrive",false),
                    (LightEffect.LaserGrid,        "╳",  "Lasers",   false),
                    (LightEffect.Hyperdrive,       "»",  "Hyperdrive",false),
                    (LightEffect.PrismPulse,       "◇",  "Prism Pulse",  false),
                    (LightEffect.ColorJuggle,      "●",  "Juggle",   false),
                    (LightEffect.SpectrumSurge,    "≋",  "Surge",    false),
                    (LightEffect.BlackHole,        "●",  "Black Hole",false),
                    (LightEffect.LavaLamp,         "◉",  "Lava Lamp",false),
                    (LightEffect.Bubbles,          "○",  "Bubbles",  false),
                    (LightEffect.FractalMotion,    "⌁",  "Fractal",  false),
                    (LightEffect.NoiseMap,         "░",  "Noise Map",false),
                    (LightEffect.MovingPanes,      "▥",  "Panes",    false),
                    (LightEffect.Sunrise,          "☀",  "Sunrise",  false),
                    (LightEffect.Shimmer,          "✧",  "Shimmer",  false),
                    (LightEffect.SpotsFade,        "••", "Spots",    false),
                    (LightEffect.StreamDual,       "⇄",  "Dual Flow",false),
                });
            }
        }

        // ── Category builder ─────────────────────────────────────────────
        private void AddCategory(StackPanel parent, string title, (LightEffect effect, string icon, string label, bool isEmoji)[] items)
        {
            var header = new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 6, 0, 4),
            };
            header.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            parent.Children.Add(header);
            _categoryHeaders.Add(header);

            var wrap = MakePanel();
            foreach (var (effect, icon, label, isEmoji) in items)
            {
                var tile = BuildTile(effect, icon, label, isEmoji);
                wrap.Children.Add(tile.Container);
            }
            parent.Children.Add(wrap);
            _categoryPanels.Add(wrap);
        }

        private const double TileGap = 4, TileExtraHeight = 32, HeaderHeight = 27;
        private double TileWidth => MiniLights.SizeOf(_scene).Width + 12;

        private FlowColumns MakePanel() => new() { MinColumnWidth = TileWidth, MaxColumnWidth = TileWidth * 1.5, Gap = TileGap };

        /// <summary>The largest scale (1 to <paramref name="max"/>) at which the effects fit without scrolling.
        /// Pickers with Scenes are sized for the group that's showing, since those differ a lot.</summary>
        public double FitScale(double width, double height, double max)
        {
            var groups = !_showGlobal || _visibleCategory < 0 ? _categoryPanels
                : new List<FlowColumns> { _visibleCategory == FavoritesCategoryIndex ? _favoritesPanel! : _categoryPanels[_visibleCategory] };
            for (double scale = max; scale > 1; scale -= 0.05)
            {
                int columns = Math.Max(1, (int)((width / scale + TileGap) / (TileWidth + TileGap)));
                double need = groups.Sum(g => HeaderHeight + Math.Ceiling(g.Children.Count / (double)columns) * (MiniLights.SizeOf(_scene).Height + TileExtraHeight + TileGap));
                if (need * scale <= height) return scale;
            }
            return 1;
        }

        /// <summary>Play the selected effect in the colors it really has; the others keep their own.</summary>
        public void SetSelectedColors(Color c1, Color c2)
        {
            foreach (var tile in _tiles.Concat(_favoriteTiles))
            {
                bool own = IsSelected(tile);
                if (own) tile.Preview.SetColors(c1, c2);
                else if (tile.OwnColors) tile.Preview.ResetColors();
                tile.OwnColors = own;
            }
        }

        // ── Tile builder ─────────────────────────────────────────────────
        private EffectTile BuildTile(LightEffect effect, string icon, string label, bool isEmoji, bool addStar = true, bool addToTiles = true)
        {
            var info = new EffectTile { Effect = effect };
            var preview = new MiniLights(_scene, effect) { HorizontalAlignment = HorizontalAlignment.Center };
            info.Preview = preview;

            var labelBlock = new TextBlock
            {
                Text = label,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
            };
            info.Label = labelBlock;
            labelBlock.Margin = new Thickness(0, 2, 0, 0);

            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            stack.Children.Add(preview);
            stack.Children.Add(labelBlock);

            // Grid lets us overlay the favorite-dot badge in the top-right corner
            var content = new Grid();
            content.Children.Add(stack);

            if (addStar && _showFavorites)
            {
                // Small gold dot — shown only when this effect is favorited.
                // No always-visible control; users right-click the tile to toggle.
                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x00)), // gold
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 3, 3, 0),
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed,
                };
                info.FavoriteDot = dot;
                content.Children.Add(dot);
            }

            var container = new Border
            {
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(2, 5, 2, 5),
                Cursor = Cursors.Hand,
                Child = content,
                SnapsToDevicePixels = true,
                ToolTip = _showFavorites ? "Right-click to add to or remove from favorites" : null,
            };
            info.Container = container;

            if (addToTiles)
            {
                _tiles.Add(info);
            }
            if (info.FavoriteDot != null) UpdateStarVisual(info);

            // Right-click toggles favorite — sleek, no extra UI clutter
            if (_showFavorites && addStar)
            {
                container.MouseRightButtonUp += (_, e) =>
                {
                    ToggleFavorite(info.Effect);
                    e.Handled = true;
                };
            }

            // Mouse handlers
            container.MouseLeftButtonUp += (_, _) =>
            {
                // Favorite-panel copies aren't in _tiles — resolve by effect instead.
                int idx = _tiles.IndexOf(info);
                if (idx < 0)
                {
                    // Find the real tile for this effect and select it
                    for (int j = 0; j < _tiles.Count; j++)
                    {
                        if (_tiles[j].Effect == info.Effect) { idx = j; break; }
                    }
                    if (idx < 0) return;
                }
                if (idx != _selectedIndex)
                {
                    _selectedIndex = idx;
                    UpdateAllVisuals();
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    // Already selected — still fire so callers can react
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            };

            container.MouseEnter += (_, _) =>
            {
                info.IsHovered = true;
                if (!IsSelected(info))
                    ApplyHoverVisual(info);
                EffectHovered?.Invoke(this, info.Effect);
            };

            container.MouseLeave += (_, _) =>
            {
                info.IsHovered = false;
                if (!IsSelected(info))
                    ApplyNormalVisual(info);
                EffectHoverEnd?.Invoke(this, EventArgs.Empty);
            };

            ApplyNormalVisual(info);
            return info;
        }

        // ── Visual state helpers ─────────────────────────────────────────

        /// <summary>Favorites are copies that aren't in _tiles, so those are matched by effect.</summary>
        private bool IsSelected(EffectTile info)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _tiles.Count) return false;
            int idx = _tiles.IndexOf(info);
            return idx >= 0 ? idx == _selectedIndex : _tiles[_selectedIndex].Effect == info.Effect;
        }

        private void UpdateAllVisuals()
        {
            for (int i = 0; i < _tiles.Count; i++)
            {
                if (i == _selectedIndex)
                    ApplySelectedVisual(_tiles[i]);
                else if (_tiles[i].IsHovered)
                    ApplyHoverVisual(_tiles[i]);
                else
                    ApplyNormalVisual(_tiles[i]);

                if (_tiles[i].FavoriteDot != null) UpdateStarVisual(_tiles[i]);
            }

            // Also refresh favorite-panel copies if present
            var selEffect = _selectedIndex >= 0 && _selectedIndex < _tiles.Count
                ? _tiles[_selectedIndex].Effect : (LightEffect?)null;
            foreach (var fav in _favoriteTiles)
            {
                if (selEffect.HasValue && fav.Effect == selEffect.Value)
                    ApplySelectedVisual(fav);
                else if (fav.IsHovered)
                    ApplyHoverVisual(fav);
                else
                    ApplyNormalVisual(fav);
            }
        }

        private static void ApplyNormalVisual(EffectTile info)
        {
            info.Container.Background = info.Container.BorderBrush = Brushes.Transparent; // still catches the mouse
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        }

        private static void ApplyHoverVisual(EffectTile info)
        {
            info.Container.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            info.Container.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }

        private static void ApplySelectedVisual(EffectTile info)
        {
            info.Container.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2E));
            info.Container.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }

        // Companion (secondary) color used for effects that blend between two colors.
        // Falls back to a warm pink so gradient effects still read as intentional.
        public static Color GetCompanionColor(LightEffect effect, Color primary)
        {
            return effect switch
            {
                LightEffect.ColorBlend       => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.ColorBlendMute   => Color.FromRgb(0x55, 0x55, 0x55),
                LightEffect.GradientFill     => Color.FromRgb(0xE0, 0x6C, 0x9F),
                LightEffect.PositionBlend    => Color.FromRgb(0xE0, 0x6C, 0x9F),
                LightEffect.BlendSweep       => Color.FromRgb(0xE0, 0x6C, 0x9F),
                LightEffect.PositionBlendMute=> Color.FromRgb(0x55, 0x55, 0x55),
                LightEffect.CycleFill        => Color.FromRgb(0x66, 0xBB, 0x6A),
                LightEffect.ProgramStatus    => Color.FromRgb(0xFF, 0x40, 0x40),
                LightEffect.Fire             => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.FireWall         => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.Lava             => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.Ocean            => Color.FromRgb(0x80, 0xDE, 0xEA),
                LightEffect.Aurora           => Color.FromRgb(0xBA, 0x68, 0xC8),
                LightEffect.DNA              => Color.FromRgb(0x26, 0xC6, 0xDA),
                LightEffect.PoliceLights     => Color.FromRgb(0x42, 0xA5, 0xF5),
                LightEffect.DualRacer        => Color.FromRgb(0xEF, 0x53, 0x50),
                LightEffect.Collision        => Color.FromRgb(0xFF, 0xF1, 0x76),
                LightEffect.NebulaDrift      => Color.FromRgb(0x64, 0xB5, 0xF6),
                LightEffect.VuWave           => Color.FromRgb(0x00, 0xE6, 0x76),
                LightEffect.Vortex           => Color.FromRgb(0xCE, 0x93, 0xD8),
                LightEffect.Shockwave        => Color.FromRgb(0xFF, 0xAB, 0x40),
                LightEffect.Tidal            => Color.FromRgb(0x4D, 0xD0, 0xE1),
                LightEffect.Prism            => Color.FromRgb(0xFF, 0xFF, 0xFF),
                LightEffect.EmberDrift       => Color.FromRgb(0xFF, 0xB7, 0x4D),
                LightEffect.Glitch           => Color.FromRgb(0x00, 0xFF, 0xC8),
                LightEffect.OpalWave         => Color.FromRgb(0xD1, 0xC4, 0xE9),
                LightEffect.Bloom            => Color.FromRgb(0xF4, 0x8F, 0xB1),
                LightEffect.ColorTwinkle     => Color.FromRgb(0xFF, 0xF5, 0x9D),
                LightEffect.AuroraVeil       => Color.FromRgb(0x64, 0xFF, 0xDA),
                LightEffect.SolarStorm       => Color.FromRgb(0xFF, 0xB3, 0x00),
                LightEffect.StarlightCanopy  => Color.FromRgb(0xD6, 0xCA, 0xFF),
                LightEffect.PlasmaBloom      => Color.FromRgb(0xFF, 0x4F, 0xC8),
                LightEffect.RippleRoom       => Color.FromRgb(0x40, 0xC4, 0xFF),
                LightEffect.PrismDrift       => Color.FromRgb(0xFF, 0xF5, 0x9D),
                LightEffect.NebulaRain       => Color.FromRgb(0x9C, 0x7B, 0xFF),
                LightEffect.ReactiveAurora   => Color.FromRgb(0x00, 0xE6, 0x76),
                LightEffect.LiquidGlass      => Color.FromRgb(0xB2, 0xEB, 0xF2),
                LightEffect.ChromaLayerStack => Color.FromRgb(0xFF, 0x40, 0x81),
                LightEffect.ColorMelt        => Color.FromRgb(0xFF, 0x8A, 0x3D),
                LightEffect.GradientFlow     => Color.FromRgb(0xBA, 0x68, 0xC8),
                LightEffect.Kaleidoscope     => Color.FromRgb(0x4D, 0xD0, 0xE1),
                LightEffect.NeonFlux         => Color.FromRgb(0xFF, 0x2D, 0xCE),
                LightEffect.PastelDrift      => Color.FromRgb(0xB3, 0xE5, 0xFC),
                LightEffect.DuetChase        => Color.FromRgb(0x40, 0xC4, 0xFF),
                LightEffect.CloudShift       => Color.FromRgb(0xE1, 0xBE, 0xE7),
                LightEffect.SunsetGlow       => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.CometTrail       => Color.FromRgb(0x18, 0xFF, 0xFF),
                LightEffect.SpectrumPulse    => Color.FromRgb(0xE0, 0x40, 0xFB),
                LightEffect.Heatwave         => Color.FromRgb(0xFF, 0xC4, 0x00),
                LightEffect.Mirage           => Color.FromRgb(0xCE, 0x93, 0xD8),
                LightEffect.CandyStripe      => Color.FromRgb(0x82, 0xB1, 0xFF),
                LightEffect.Riptide          => Color.FromRgb(0x00, 0xBF, 0xA5),
                LightEffect.Moonbeam         => Color.FromRgb(0x90, 0xA4, 0xAE),
                LightEffect.ColorClouds      => Color.FromRgb(0xD6, 0xA8, 0xFF),
                LightEffect.FireflyGarden    => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.Sparkler         => Color.FromRgb(0x40, 0xC4, 0xFF),
                LightEffect.DancingShadows   => Color.FromRgb(0x00, 0xE5, 0xFF),
                LightEffect.NovaBurst        => Color.FromRgb(0x82, 0xB1, 0xFF),
                LightEffect.ChromaticSpring  => Color.FromRgb(0xFF, 0x40, 0xC8),
                LightEffect.RgbOverdrive     => Color.FromRgb(0x00, 0xE5, 0xFF),
                LightEffect.LaserGrid        => Color.FromRgb(0xFF, 0x2D, 0x95),
                LightEffect.Hyperdrive       => Color.FromRgb(0x00, 0xE5, 0xFF),
                LightEffect.PrismPulse       => Color.FromRgb(0x7C, 0x4D, 0xFF),
                LightEffect.ColorJuggle      => Color.FromRgb(0x39, 0xFF, 0x14),
                LightEffect.SpectrumSurge    => Color.FromRgb(0xFF, 0x40, 0xC8),
                LightEffect.BlackHole        => Color.FromRgb(0x00, 0xE5, 0xFF),
                LightEffect.LavaLamp         => Color.FromRgb(0xE0, 0x40, 0xFB),
                LightEffect.Bubbles          => Color.FromRgb(0xB2, 0xEB, 0xF2),
                LightEffect.FractalMotion    => Color.FromRgb(0x40, 0xC4, 0xFF),
                LightEffect.NoiseMap         => Color.FromRgb(0xFF, 0xCA, 0x28),
                LightEffect.MovingPanes      => Color.FromRgb(0x7C, 0x4D, 0xFF),
                LightEffect.Sunrise          => Color.FromRgb(0xFF, 0xD5, 0x4F),
                LightEffect.Shimmer          => Color.FromRgb(0xCE, 0x93, 0xD8),
                LightEffect.SpotsFade        => Color.FromRgb(0x40, 0xC4, 0xFF),
                LightEffect.StreamDual       => Color.FromRgb(0xFF, 0x40, 0x81),
                _ => primary,
            };
        }

        /// <summary>Show the gold dot only when this effect is in favorites.</summary>
        private void UpdateStarVisual(EffectTile info)
        {
            if (info.FavoriteDot == null) return;
            bool fav = _favorites.Contains(info.Effect);
            info.FavoriteDot.Visibility = fav ? Visibility.Visible : Visibility.Collapsed;
            info.Container.ToolTip = fav ? "Right-click to unfavorite" : "Right-click to favorite";
        }

        /// <summary>Rebuild the favorites panel with clones of the real tiles for each favorite effect.</summary>
        private void RebuildFavoritesPanel()
        {
            if (_favoritesPanel == null || _favoritesEmpty == null) return;
            _favoritesPanel.Children.Clear();
            _favoriteTiles.Clear();

            if (_favorites.Count == 0)
            {
                _favoritesEmpty.Visibility = Visibility.Visible;
                return;
            }
            _favoritesEmpty.Visibility = Visibility.Collapsed;

            foreach (var fav in _favorites)
            {
                // Find the source tile so we can copy its icon + label text
                var src = _tiles.FirstOrDefault(t => t.Effect == fav);
                if (src == null) continue;

                // Build a duplicate tile (no star overlay — click the tile to select)
                var copy = BuildTile(fav, "", src.Label.Text, false,
                    addStar: false, addToTiles: false);
                _favoriteTiles.Add(copy);
                _favoritesPanel.Children.Add(copy.Container);

                // Reflect the real tile's selection state onto the copy
                if (_selectedIndex >= 0 && _selectedIndex < _tiles.Count &&
                    _tiles[_selectedIndex].Effect == fav)
                    ApplySelectedVisual(copy);
                else
                    ApplyNormalVisual(copy);
            }
        }
    }
}
