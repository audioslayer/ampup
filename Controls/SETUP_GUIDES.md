# Integration setup guides

All ten guides (Corsair, Discord, FiiO, Govee, Home Assistant, Logitech, OBS, SignalRGB, Spotify, VoiceMeeter) share
`IntegrationSetupGuide` (Controls/IntegrationSetupGuide.cs), which sits on `DialogFrame`. A guide adds its steps in the
constructor (`AddStep`, `AddLink`, `AddCopy`, `AddNote`, `AddField`) and calls `Init()`. Each has a parameterless
constructor, is shown with `ShowDialog()`, and exposes `bool WasSuccessful`:

```csharp
var guide = new AmpUp.Controls.XxxSetupGuide { Owner = Window.GetWindow(this) };
if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
// copy results into the fields/config, then run the integration's Connect/Test
```

Each wiring needs a `<ui:Button x:Name="BtnXxxSetupGuide" Content="Setup guide" Style="{StaticResource SButton}" />`
in the section, plus `BtnXxxSetupGuide.Click += OnXxxSetupGuide;` next to that section's other handlers.

| Guide | Results | Button | Settings section | On Finish |
|-|-|-|-|-|
| `HomeAssistantSetupGuide` | `Url`, `Token` (const `DefaultUrl`) | `BtnHaSetupGuide` | Home Assistant (`HaSettingsPanel`) | `ChkHaEnabled.IsChecked = true; TxtHaUrl.Text = guide.Url; TxtHaToken.Password = guide.Token; CollectAndSave(); OnHaTest(this, e);` |
| `ObsSetupGuide` | `Host`, `Port` (int), `Password` (consts `DefaultHost`, `DefaultPort`) | `BtnObsSetupGuide` | OBS Studio (`ObsSettingsPanel`) | `ChkObsEnabled.IsChecked = true; TxtObsHost.Text = guide.Host; TxtObsPort.Text = guide.Port.ToString(); TxtObsPassword.Password = guide.Password; CollectAndSave(); OnObsTest(this, e);` |
| `VoiceMeeterSetupGuide` | none (const `DefaultInstallFolder`) | `BtnVmSetupGuide` | VoiceMeeter (`VmSettingsPanel`; could replace the `VmSetupGuide` Expander, whose text it covers) | `ChkVmEnabled.IsChecked = true;` (the Checked handler saves) |
| `CorsairSetupGuide` | none | `BtnCorsairSetupGuide` | Corsair iCUE (card header; `CorsairDeviceList` is hidden until enabled, so put the button where it shows while disabled) | `ChkCorsairEnabled.IsChecked = true;` |
| `SignalRgbSetupGuide` | none | `BtnSignalRgbSetupGuide` | SignalRGB (`SignalRgbSettingsPanel`, next to `BtnSignalRgbInstallPlugin`) | `ChkSignalRgbEnabled.IsChecked = true; OnSignalRgbInstallPlugin(this, e);` |

Notes:
- Set the enable switch before CollectAndSave so the saved config has `Enabled = true`. Check whether
  `_loading` guards apply to that handler.
- The guide text says Finish saves, tests, or installs, so the wiring must do that.
- Override `TryFinishAsync` to check the last step; `Reject(field, why)` keeps the guide open. HA and OBS refuse an empty
  URL, token or host, and a port outside 1-65535. The OBS password may be empty. Govee tries its key first (`ValidateKeyAsync`).

Wiring status: all guides are opened from the single header button `BtnIntegrationSetupGuide` on the
Settings → Integrations page (`OnIntegrationSetupGuide` in Views/SettingsView.Integrations.cs), which
dispatches on the selected service. Per-section `BtnXxxSetupGuide` buttons are not used for the five new
guides; the `VmSetupGuide` Expander was removed.
