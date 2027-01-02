using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using AmpUp.Controls;
using Material.Icons;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Path = System.IO.Path;

namespace AmpUp.Views;

// Profiles tab: a tile per profile with its lights, actions for the one in use, files and backups.
public partial class SettingsView
{
    private void InitProfilesPage()
    {
        SideBySide(ProfilesPage, ProfilesCard, ProfilesSide, 2, 1, 900);
        AutoColumns(ProfileTiles, 210, 6);
        AutoColumns(ImportTiles, 230, 2);
        AutoColumns(BackupTiles, 230, 2);
        AddHelp(ProfilesHead, "A profile remembers what your knobs, buttons, screens and lights do. Click one to switch to it. Changes you make are saved in the profile that's in use.", "Profiles");
        AddHelp(BackupHead, "One file with all settings and every profile. It also holds your access tokens and API keys, so don't share it.", "Backup");

        BtnSaveProfile.Click += OnSaveProfile;
        BtnLoadProfile.Click += OnLoadProfile;
        BtnEditProfile.Click += (_, _) => OnEditProfile?.Invoke(_config?.ActiveProfile ?? "Default");
        BtnDeleteProfile.Click += OnDeleteProfile;
        BtnExportProfile.Click += OnExportProfile;
        BtnOverview.Click += (_, _) => OnNavigateToOverview?.Invoke();
    }

    private void BuildFileTiles()
    {
        void Add(Panel host, string title, string description, MaterialIconKind kind, RoutedEventHandler run)
            => host.Children.Add(CatalogPanel.BuildTile(Item(title, description, kind), false, false, () => run(this, new RoutedEventArgs())));
        ImportTiles.Children.Clear();
        Add(ImportTiles, "Open a profile file", "A .json someone shared", MaterialIconKind.FileImportOutline, OnImportProfile);
        Add(ImportTiles, "Import from Turn Up", "From the official app", MaterialIconKind.Knob, OnImportTurnUp);
        BackupTiles.Children.Clear();
        Add(BackupTiles, "Back up now", "Save it all in one file", MaterialIconKind.ContentSaveAllOutline, OnBackupSettings);
        Add(BackupTiles, "Restore a backup", "Replaces your settings", MaterialIconKind.BackupRestore, OnRestoreSettings);
    }

    // ── Tiles ──────────────────────────────────────────────────────────

    private void BuildProfileTiles()
    {
        if (_config == null) return;
        ProfileTiles.Children.Clear();
        var lights = new Dictionary<string, Ellipse[]>();
        foreach (string profile in _config.Profiles)
            ProfileTiles.Children.Add(BuildProfileTile(profile, lights));
        ProfileTiles.Children.Add(BuildNewProfileTile());

        string active = _config.ActiveProfile;
        TxtProfileActions.Text = $"{active} (in use)";
        BtnDeleteProfile.IsEnabled = !string.Equals(active, "Default", StringComparison.OrdinalIgnoreCase);

        // The lights of the profile in use are at hand; the others are in their files
        if (lights.Remove(active, out var own)) ShowLights(own, _config.Lights.Where(l => l.Idx is >= 0 and < 5)
            .ToDictionary(l => l.Idx, l => l.Effect == LightEffect.Off ? Colors.Transparent : Color.FromRgb((byte)l.R, (byte)l.G, (byte)l.B)));
        if (lights.Count == 0 || ProfilesPage.Visibility != Visibility.Visible) return;
        Task.Run(() =>
        {
            foreach (var (profile, rings) in lights)
                if (ReadLights(profile) is { } colors) Dispatcher.BeginInvoke(() => ShowLights(rings, colors));
        });
    }

    private Border BuildProfileTile(string profile, Dictionary<string, Ellipse[]> lights)
    {
        bool on = profile == _config!.ActiveProfile;
        var look = _config.ProfileIcons.GetValueOrDefault(profile) ?? new ProfileIconConfig();
        Color color = ThemeManager.Accent;
        try { color = (Color)ColorConverter.ConvertFromString(look.Color); } catch { }
        var kind = Enum.TryParse<MaterialIconKind>(look.Symbol, out var parsed) ? parsed : MaterialIconKind.AccountCircleOutline;

        var tile = BuildBigTile(profile, on ? "In use now" : "Click to switch", kind, color, on, () => SwitchProfile(profile), out var stack);
        if (_mode == HardwareMode.StreamControllerOnly) return tile; // no lights to show

        var knobs = new UniformGrid { Rows = 1, Columns = 5 };
        var rings = new Ellipse[5];
        for (int i = 0; i < 5; i++)
        {
            var knob = new Grid { Width = 22, Height = 22 };
            knob.Children.Add(rings[i] = new Ellipse { StrokeThickness = 3, Stroke = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22)) });
            knob.Children.Add(new Ellipse { Margin = new Thickness(5), Fill = new SolidColorBrush(Color.FromRgb(0x2A, 0x2D, 0x34)) });
            knobs.Children.Add(knob);
        }
        lights[profile] = rings;
        var plate = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(0, 8, 0, 0), Child = knobs, ToolTip = "Its knob lights" };
        plate.SetResourceReference(Border.BackgroundProperty, "BgBaseBrush");
        stack.Children.Add(plate);
        return tile;
    }

    private Border BuildNewProfileTile()
    {
        return BuildBigTile("New profile", "Starts as a copy of this one", MaterialIconKind.Plus, ThemeManager.Accent, false, () => OnNewProfile(this, new RoutedEventArgs()), out _);
    }

    /// <summary>An icon tile like <see cref="CatalogPanel.BuildTile"/>, with room for a picture below.</summary>
    private static Border BuildBigTile(string title, string description, MaterialIconKind kind, Color color, bool on, Action onClick, out StackPanel stack)
    {
        var icon = UiKit.IconTile(color, kind, 36);
        icon.Margin = new Thickness(0, 0, 10, 0);
        var name = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var sub = UiKit.MutedText(description, 11);
        sub.Margin = new Thickness(0, 1, 0, 0);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        if (on) sub.Foreground = new SolidColorBrush(color);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(name);
        text.Children.Add(sub);
        var row = new DockPanel { MinHeight = 36 };
        row.Children.Add(icon);
        row.Children.Add(text);
        stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(row);

        var tile = new Border { Margin = new Thickness(4), Padding = new Thickness(9), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = stack };
        void Paint(bool hover)
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(color, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (on || hover) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            icon.Effect = on || hover ? new DropShadowEffect { Color = color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.75 } : null;
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return tile;
    }

    private static void ShowLights(Ellipse[] rings, Dictionary<int, Color> colors)
    {
        foreach (var (knob, color) in colors)
            if (color.A > 0 && color.R + color.G + color.B > 0) rings[knob].Stroke = new SolidColorBrush(color);
    }

    /// <summary>Knob colors from a profile's file, without loading the whole profile. Null when it can't be read.</summary>
    private static Dictionary<int, Color>? ReadLights(string profile)
    {
        try
        {
            string path = ConfigManager.GetProfilePath(profile);
            if (!File.Exists(path)) return null;
            var root = JObject.Parse(File.ReadAllText(path));
            var colors = new Dictionary<int, Color>();
            foreach (var light in root.GetValue("lights", StringComparison.OrdinalIgnoreCase)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                byte Part(string name) => (byte)Math.Clamp((int?)light.GetValue(name, StringComparison.OrdinalIgnoreCase) ?? 0, 0, 255);
                int idx = (int?)light.GetValue("idx", StringComparison.OrdinalIgnoreCase) ?? -1;
                bool off = string.Equals((string?)light.GetValue("effect", StringComparison.OrdinalIgnoreCase), nameof(LightEffect.Off), StringComparison.OrdinalIgnoreCase);
                if (idx is >= 0 and < 5) colors[idx] = off ? Colors.Transparent : Color.FromRgb(Part("r"), Part("g"), Part("b"));
            }
            return colors;
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings: can't read the lights of a profile: {ex.Message}");
            return null;
        }
    }

    // ── Switch, save, delete ───────────────────────────────────────────

    /// <summary>
    /// Carry over global settings (OSD, serial, startup, integrations) from current config to a loaded profile.
    /// </summary>
    private void PreserveGlobalSettings(AppConfig loaded)
    {
        if (_config == null) return;
        loaded.Osd = _config.Osd;
        loaded.Serial = _config.Serial;
        loaded.StartWithWindows = _config.StartWithWindows;
        loaded.HomeAssistant = _config.HomeAssistant;
        loaded.Obs = _config.Obs;
        loaded.Profiles = _config.Profiles;
        loaded.ProfileIcons = _config.ProfileIcons;
        loaded.Ducking = _config.Ducking;
        loaded.AutoSwitch = _config.AutoSwitch;
        loaded.Ambience = _config.Ambience;
        loaded.VoiceMeeter = _config.VoiceMeeter;
        loaded.Corsair = _config.Corsair;
        loaded.Logitech = _config.Logitech;
        loaded.Fiio = _config.Fiio;
        loaded.PcLights = _config.PcLights;
        loaded.SignalRgb = _config.SignalRgb;
        loaded.DiscordRpc = _config.DiscordRpc;
        loaded.Spotify = _config.Spotify;
        loaded.Groups = _config.Groups;
    }

    private void SwitchProfile(string selected)
    {
        if (_config == null || selected == _config.ActiveProfile) return;

        _config.ActiveProfile = selected;

        // Load the profile data
        var loaded = ConfigManager.LoadProfile(selected);
        if (loaded != null)
        {
            loaded.ActiveProfile = selected;
            PreserveGlobalSettings(loaded);
            _config = loaded;
            _onSave?.Invoke(_config);
            LoadConfig(_config, _onSave!);
        }
        else
        {
            BuildProfileTiles();
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();
    }

    private void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var profileName = _config.ActiveProfile;
        CollectAndSave();
        ConfigManager.SaveProfile(_config, profileName);

        GlassDialog.ShowInfo($"Profile \"{profileName}\" saved.", owner: Window.GetWindow(this));
    }

    private void OnLoadProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var profileName = _config.ActiveProfile;
        var loaded = ConfigManager.LoadProfile(profileName);
        if (loaded != null)
        {
            loaded.ActiveProfile = profileName;
            PreserveGlobalSettings(loaded);
            _config = loaded;
            _onSave?.Invoke(_config);
            LoadConfig(_config, _onSave!);

            GlassDialog.ShowInfo($"Profile \"{profileName}\" loaded.", owner: Window.GetWindow(this));
        }
        else
        {
            GlassDialog.ShowWarning($"Profile \"{profileName}\" not found on disk.", owner: Window.GetWindow(this));
        }
    }

    private void OnNewProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var name = GlassDialog.Prompt("Enter profile name:", "New profile", owner: Window.GetWindow(this));
        if (!string.IsNullOrWhiteSpace(name))
        {
            name = name.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (!ConfigManager.IsProfileNameAvailable(_config.Profiles, name))
            {
                GlassDialog.ShowWarning($"Profile \"{name}\" already exists.", owner: Window.GetWindow(this));
                return;
            }

            _config.Profiles.Add(name);
            _config.ActiveProfile = name;
            CollectAndSave();
            ConfigManager.SaveProfile(_config, name);

            BuildProfileTiles();
            (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();
        }
    }

    private void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var profileName = _config.ActiveProfile;
        if (string.Equals(profileName, "Default", StringComparison.OrdinalIgnoreCase))
        {
            GlassDialog.ShowWarning("Cannot delete the Default profile.", owner: Window.GetWindow(this));
            return;
        }

        if (!GlassDialog.Confirm($"Delete profile \"{profileName}\"? This cannot be undone.",
            "Delete profile", dangerYes: true, owner: Window.GetWindow(this)))
            return;

        var remainingProfiles = _config.Profiles.Where(name =>
            !string.Equals(name, profileName, StringComparison.Ordinal)).ToList();
        try
        {
            ConfigManager.DeleteProfileFiles(profileName, remainingProfiles);
        }
        catch (Exception ex)
        {
            Logger.Log($"Failed to delete profile {profileName}: {ex.Message}");
            GlassDialog.ShowWarning($"Could not delete profile: {ex.Message}", owner: Window.GetWindow(this));
            return;
        }

        _config.Profiles.Remove(profileName);
        _config.ProfileIcons.Remove(profileName);

        var loadedDefault = ConfigManager.LoadProfile("Default");
        if (loadedDefault != null)
        {
            loadedDefault.ActiveProfile = "Default";
            PreserveGlobalSettings(loadedDefault);
            _config = loadedDefault;
        }
        else
        {
            _config.ActiveProfile = "Default";
        }

        CollectAndSave();
        LoadConfig(_config, _onSave!);

        BuildProfileTiles();
        (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();
    }

    private void OnImportTurnUp(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        bool importIntoDefault = _config.Profiles.Count == 1
            && string.Equals(_config.Profiles[0], "Default", StringComparison.OrdinalIgnoreCase)
            && ConfigManager.IsTurnUpProfileEmpty(_config);

        var wizard = new ImportWizardWindow
        {
            Owner = Window.GetWindow(this),
            ExistingProfileNames = _config.Profiles.ToList(),
            ImportIntoDefault = importIntoDefault,
        };
        wizard.ShowDialog();

        if (wizard.ImportedProfileName != null)
        {
            var profileName = wizard.ImportedProfileName;

            // Add to profile list if not already there
            if (ConfigManager.IsProfileNameAvailable(_config.Profiles, profileName))
                _config.Profiles.Add(profileName);

            // Switch to the imported profile
            var loaded = ConfigManager.LoadProfile(profileName);
            if (loaded != null)
            {
                loaded.ActiveProfile = profileName;
                PreserveGlobalSettings(loaded);
                _config = loaded;
                _onSave?.Invoke(_config);
                LoadConfig(_config, _onSave!);

                (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();
            }
        }
    }

    private void OnExportProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var profileName = _config.ActiveProfile;
        var srcPath = ConfigManager.GetProfilePath(profileName);

        // Save current state first
        CollectAndSave();
        ConfigManager.SaveProfile(_config, profileName);

        var dlg = new SaveFileDialog
        {
            Title = $"Export Profile \"{profileName}\"",
            FileName = $"ampup_profile_{profileName.ToLowerInvariant()}.json",
            Filter = "JSON profile (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                File.Copy(srcPath, dlg.FileName, overwrite: true);
                GlassDialog.ShowInfo($"Profile \"{profileName}\" exported.", owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                GlassDialog.ShowWarning($"Export failed: {ex.Message}", owner: Window.GetWindow(this));
            }
        }
    }

    private void OnImportProfile(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var dlg = new OpenFileDialog
        {
            Title = "Import Profile",
            Filter = "JSON profile (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var json = File.ReadAllText(dlg.FileName);
            var imported = ConfigManager.DeserializeAndNormalize(json);

            // Derive a profile name from the filename
            var baseName = Path.GetFileNameWithoutExtension(dlg.FileName);
            // Strip "ampup_profile_" prefix if present
            if (baseName.StartsWith("ampup_profile_", StringComparison.OrdinalIgnoreCase))
                baseName = baseName["ampup_profile_".Length..];
            // Capitalise first letter
            var profileName = baseName.Length > 0
                ? char.ToUpperInvariant(baseName[0]) + baseName[1..]
                : "Imported";

            // Make unique if needed
            var finalName = ConfigManager.GetUniqueProfileName(_config.Profiles, profileName);

            _config.Profiles.Add(finalName);
            imported.ActiveProfile = finalName;
            PreserveGlobalSettings(imported);
            ConfigManager.SaveProfile(imported, finalName);

            _config.ActiveProfile = finalName;
            _config = imported;
            _onSave?.Invoke(_config);
            LoadConfig(_config, _onSave!);
            (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();

            GlassDialog.ShowInfo($"Profile imported as \"{finalName}\".", owner: Window.GetWindow(this));
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Import failed: {ex.Message}", owner: Window.GetWindow(this));
        }
    }
    private void OnBackupSettings(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        CollectAndSave();
        ConfigManager.SaveProfile(_config, _config.ActiveProfile);

        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        var dlg = new SaveFileDialog
        {
            Title = "Backup Amp Up Settings",
            FileName = $"AmpUp-Backup-{timestamp}.ampupbackup",
            Filter = "Amp Up backup (*.ampupbackup)|*.ampupbackup|Zip archive (*.zip)|*.zip|All files (*.*)|*.*",
            DefaultExt = "ampupbackup"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            ConfigManager.CreateBackup(dlg.FileName, _config);
            GlassDialog.ShowInfo("Amp Up settings backup saved.", owner: Window.GetWindow(this));
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Backup failed: {ex.Message}", owner: Window.GetWindow(this));
        }
    }

    private void OnRestoreSettings(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        var dlg = new OpenFileDialog
        {
            Title = "Restore Amp Up Settings",
            Filter = "Amp Up backup (*.ampupbackup;*.zip)|*.ampupbackup;*.zip|All files (*.*)|*.*",
            DefaultExt = "ampupbackup"
        };

        if (dlg.ShowDialog() != true) return;

        if (!GlassDialog.Confirm(
            "Restore this backup? Current app settings and saved profiles will be replaced.",
            "Restore a backup",
            dangerYes: true,
            owner: Window.GetWindow(this)))
            return;

        try
        {
            CollectAndSave();
            var preRestorePath = Path.Combine(
                ConfigManager.AppDataDir,
                $"AmpUp-Before-Restore-{DateTime.Now:yyyyMMdd-HHmmss}.ampupbackup");
            ConfigManager.CreateBackup(preRestorePath, _config);

            var restored = ConfigManager.RestoreBackup(dlg.FileName);
            // The Spotify connection keeps the settings object it started with
            var spotify = _config!.Spotify;
            Newtonsoft.Json.JsonConvert.PopulateObject(Newtonsoft.Json.JsonConvert.SerializeObject(restored.Spotify), spotify);
            restored.Spotify = spotify;
            _config = restored;
            _onSave?.Invoke(_config);
            LoadConfig(_config, _onSave!);
            (Window.GetWindow(this) as MainWindow)?.RefreshProfilePicker();
            (Window.GetWindow(this) as MainWindow)?.RefreshViews(_config);

            GlassDialog.ShowInfo(
                $"Amp Up settings restored.\n\nA safety backup of the previous settings was saved to:\n{preRestorePath}",
                owner: Window.GetWindow(this));
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Restore failed: {ex.Message}", owner: Window.GetWindow(this));
        }
    }
}
