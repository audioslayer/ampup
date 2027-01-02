<p align="center">
  <img src="Assets/icon/ampup-256.png" width="120" alt="Amp Up logo" />
</p>

<h1 align="center">Amp Up</h1>

<p align="center">
  Modern Windows control software for the original Turn Up USB volume mixer,<br />
  with native support for the TreasLin / VSDinside N3 stream controller.
</p>

<p align="center">
  <a href="https://github.com/audioslayer/ampup/releases/latest"><img src="https://img.shields.io/github/v/release/audioslayer/ampup?label=latest&color=00BFEF" alt="Latest release" /></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white" alt="Windows 10 and 11" />
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 8" />
  <img src="https://img.shields.io/badge/Turn%20Up-stable-00B875" alt="Stable Turn Up support" />
  <a href="https://discord.gg/QqVT2T4WQq"><img src="https://img.shields.io/badge/Discord-join-5865F2?logo=discord&logoColor=white" alt="Join the Discord" /></a>
</p>

<p align="center">
  <a href="#new-in-22">New in 2.2</a> ·
  <a href="#install">Install</a> ·
  <a href="#supported-hardware">Hardware</a> ·
  <a href="#features">Features</a> ·
  <a href="#quick-wheels-and-on-screen-display">Quick Wheels</a> ·
  <a href="#obs-studio">OBS</a> ·
  <a href="#integrations">Integrations</a> ·
  <a href="#build-from-source">Build</a> ·
  <a href="https://github.com/audioslayer/ampup/issues">Issues</a> ·
  <a href="https://discord.gg/QqVT2T4WQq">Discord</a>
</p>

<p align="center">
  <img src="docs/images/buttons-n3.png" width="900" alt="The Buttons page: an N3 drawn on screen, with a label on every key, button, and knob" />
</p>

Amp Up replaces the original Turn Up desktop software with a fast, modern Windows app. It maps physical controls to Windows audio, apps, profiles, lighting, macros, devices, and automations while keeping the original mixer responsive and useful as a daily driver.

The original **Turn Up mixer is the primary supported device**. Amp Up can also operate a TreasLin / VSDinside N3 natively, either by itself or alongside the Turn Up.

## New in 2.2

**More of your desk joins the lights,** and your playlists are one key away.

- **Logitech G lights,** without G HUB: your mouse, keyboard, headset, or speakers follow your room effects, music, and games.
- **FiiO K13 R2R lights** change color with the music and your room.
- **RAM and motherboard lights:** RGB memory (T-Force, G.Skill Trident Z and others) and ASRock or older ASUS Aura boards join the room too. Optional, needs the PawnIO driver.
- **Corsair fans on a knob,** next to iCUE, with a Fans Space for the N3.
- **Live graphs on N3 keys:** CPU usage and temperature in one picture, press to switch, hold to open a Space.
- **Spotify playlists on your keys,** each with its real cover.
- **Much finer colors on the Govee DreamView G1S Pro,** and a clearer Vivid mode in Screen Sync.
- **Fixed:** Amp Up could freeze after sleep on PCs with Corsair iCUE.

See the [2.2.0 release](https://github.com/audioslayer/ampup/releases/tag/v2.2.0) for everything that changed.

## New in 2.1

**Your whole room plays one picture.** Effects travel from light to light, and Screen Sync is faster and truer.

- **16 new room effects,** 50 older ones repainted, and eight new music modes.
- **Screen Sync and Game Mode react to sound:** the screen picks the colors, the bass flashes them.
- **Proper HDR in Screen Sync,** and **Match colors** to line up each light with your screen.
- **N3:** a Space map with every page, page arrows on the keys, and knobs for effects, speed, and white light.

See the [2.1.0 release](https://github.com/audioslayer/ampup/releases/tag/v2.1.0) for everything that changed.

## New in 2.0

**Every page is redesigned around your actual hardware.** Your Turn Up and N3 are drawn on screen with their real lights, keys, and knob positions. Click anything on them to change it.

| Mixer | Room |
| --- | --- |
| <img src="docs/images/mixer.png" alt="Mixer page with a Turn Up and a card under each knob" /> | <img src="docs/images/room.png" alt="Room page with each light drawn like the real product" /> |
| **Lights** | **Overview** |
| <img src="docs/images/lights.png" alt="Lights page with the effect list" /> | <img src="docs/images/overview.png" alt="Overview page with both controllers" /> |

- **Every app's volume in the overlay:** click the volume pop-up and it opens into all your apps.
- **Your keyboard's volume keys** can use Amp Up's overlay instead of the Windows one.
- **Music Reactive and VU Fill, rebuilt** to follow kicks, snares, and hats.
- **Smarter N3 keys** that light up while an app is open, something is muted, or an OBS scene is live.
- **About 300 online icon sets** for the N3, in any color.

See the [2.0.0 release](https://github.com/audioslayer/ampup/releases/tag/v2.0.0) for everything that changed.

## Install

1. Open the [latest Amp Up release](https://github.com/audioslayer/ampup/releases/latest).
2. Download the `AmpUp-Setup-{version}.exe` installer.
3. Run the installer and launch Amp Up.
4. Connect the Turn Up mixer, N3 stream controller, or both.

The Windows installer is self-contained, so users do not need to install the .NET runtime separately.

> [!IMPORTANT]
> Close the official Turn Up application before starting Amp Up. Only one application can own the Turn Up serial port at a time.

### In-app updates

After the first install, future releases can be installed without visiting GitHub. Amp Up downloads the matching installer, verifies its GitHub-reported size and SHA-256 digest, exits cleanly, installs the update after the normal Windows elevation prompt, and relaunches itself.

Updates can be started from the version label, **Settings → Check for Updates**, or the tray update banner.

## Supported hardware

<p align="center">
  <img src="Assets/devices/turnup.png" height="170" alt="Turn Up USB mixer" />
  &nbsp;&nbsp;&nbsp;&nbsp;
  <img src="Assets/devices/n3.png" height="170" alt="TreasLin N3 stream controller" />
</p>

| Device | Status | Support |
| --- | --- | --- |
| **Original Turn Up USB mixer** | Stable / primary | 5 knobs, 5 buttons, 15 RGB LEDs, native CH343 serial protocol, profiles, app groups, actions, and lighting |
| **TreasLin / VSDinside N3** and **N3E** | Beta | 6 LCD keys, 3 side buttons, 3 rotary encoders with press, native HID, pages, Spaces, dynamic displays, and sleep/wake |

Amp Up supports **Turn Up only**, **Stream Controller only**, and **Both** hardware modes. The N3 driver is built in; VSD Craft, OpenDeck, and other helper applications are not required for normal use.

The experimental macOS port has been discontinued. Current releases support **64-bit Windows 10 and Windows 11**.

## Features

### A modern interface

- A slim sidebar that expands on hover, with sections for Hardware, Lighting, and App and the profile switcher at the top.
- Your controllers are drawn on the page with their real lights, keys, and knob positions. Click a knob, button, or key to change it; its settings slide in and close again with a click on an empty spot.
- Jump between pages from the drawing: a button on the Mixer opens its action, a knob on Buttons opens its volume settings.
- **Overview** shows both controllers with what every knob, button, and key does next to them, and your profiles as tiles.
- **Settings** has four tabs: **Devices**, **General**, **Profiles**, and **Integrations**. Themes and accent colors show a preview before you pick them.
- **Integrations hub:** one sidebar lists Govee, Corsair iCUE, Logitech G, FiiO, RAM and motherboard, SignalRGB, Home Assistant, OBS Studio, VoiceMeeter, Discord, and Spotify with their logos and a Connected / On / Off status. Pick a service to see its settings, and use its **Setup guide** for a step-by-step walkthrough.
- **Groups** page to tick apps and devices from icon tiles, and see which knobs and buttons use each group.
- The same cards, switches, sliders, lists, and dialogs on every page, sized to fit your window.
- Searchable pickers with sections, friendly names, short descriptions, and real app icons.
- Small **?** help tips explain each feature on hover instead of filling pages with text.
- 22 themes plus a custom accent color.

### Windows audio and mixer control

- Control master output, microphone input, individual apps, app groups, active-window audio, and specific input/output devices.
- Pick what a knob or N3 encoder controls from searchable icon tiles, then set its curve, volume range, and sensitivity.
- Name app groups and share them between knobs and N3 encoders. An edit from any control updates the group everywhere it's used, and the **Groups** page lists every app group alongside your device groups.
- Match traditional desktop apps, games, browsers, UWP apps, and sessions whose display name differs from their process name.
- Move every audio session an app opens with one knob—apps such as Apple Music and Discord can show several sliders in the Windows volume mixer.
- Apply linear, logarithmic, or exponential response curves with custom minimum and maximum volume ranges. Range and curve work on every target, including monitor brightness, LED and room-light brightness, Govee, Home Assistant, VoiceMeeter, and fans.
- Use live VU meters, peak activity, mute state, and a tray mixer without opening the main window.
- Click the volume overlay to open every app's volume right there. It can also replace the Windows popup for your keyboard's volume keys.
- Detect newly connected, removed, or changed Windows audio devices while Amp Up remains open—including Bluetooth endpoints.
- Cycle all eligible devices or a user-selected subset, with unavailable selections retained until the device returns.

### Buttons, profiles, and automation

- Assign tap, double-press, and hold actions to each Turn Up button. A tap fires instantly when the button has no double-press action.
- Use media, mute, app, device, profile, macro, URL, text, screenshot, power, integration, toggle, and multi-action commands.
- Mute the default mic, or pick a specific microphone or output device, from any button or key. The Mic Status light follows the mic the button controls.
- **Macros with pauses:** the **Macro** category at the top of the action list builds multi-step keystroke sequences on a timeline. Record keys, hover between steps to drop in a pause (100 ms to 2 s, or any length), edit pauses in place, and drag steps to reorder. Press several keys together (like `T + Y`) to record a real chord. Sequences run in the background, so a long macro never freezes your knobs.
- **Keystroke recorder:** press **Record** and tap your hotkey. F1-F24 (including F13-F24), numpad, media, and punctuation keys all work, Windows shortcuts like `Win+V` and `Win+Ctrl+V` record without triggering Windows, and **Hold key** keeps keys down while you hold the button for push-to-talk. Macros can also be typed by hand (`ctrl+shift+m`, `win + ctrl + v`).
- **Chrome media buttons:** play/pause, next, and previous that control only Chrome (YouTube and friends) so they never grab your Spotify session.
- Build profiles, import/export configurations, back up settings, and switch profiles manually or by foreground application.
- Automatically duck selected apps when a voice or priority application becomes active.

### Quick Wheels and on-screen display

Hold a button, turn a knob, let go to pick. A Quick Wheel puts the things you switch often (profiles, audio devices, media keys, SignalRGB effects, OBS scenes, or your own actions) one gesture away.

- **Seven wheel types:** profiles, output devices, input devices, media controls, SignalRGB effects, OBS scenes, and fully custom wheels. Each wheel holds up to 12 items.
- **Pick what it shows:** every wheel type has a tick list. Choose the items and their order, or leave it empty to show everything.
- **Your own icons:** give any item a Material icon, an icon from a built-in or online pack, or your own image. "Open app" slots show the app's real icon automatically.
- **Custom actions:** switch, cycle, or mute a specific output or input device, launch apps, open URLs, send macros, switch profiles, take screenshots, control media and volume, and more. Slots named after a device or app label themselves.
- **Restyle the wheel:** start from a preset (Classic, Neon, Minimal, Glass, Compact, Bold), then adjust size, background transparency, color, ring thickness, spacing, glow, highlight style, center details, and the open animation (fade, pop, or spin).
- **Live preview:** click a slice on the wheel to change it, and see the wheel update as you edit.

The **OSD** page also controls the volume, profile, and device pop-ups: turn each one on or off, set how long it stays, hide it over fullscreen apps, and pick its monitor. To place it, click a spot on the drawing of your screen.

### OBS Studio

Mix your stream from the mixer. Amp Up talks to OBS Studio 28+ over its built-in WebSocket server, on the same PC or on a second streaming PC.

- **Knobs control OBS sources:** put any OBS audio source (mic, desktop audio, media, browser sources) on a knob or N3 encoder. The knob follows OBS's own fader scale, so its position matches the slider in OBS, and Volume Range and curve still apply.
- **Live OBS meters:** the Mixer meter shows what the stream actually hears, after OBS's filters and fader. Set a knob's lights to **Audio Reactive → OBS Meter** to watch your mic level on the knob itself.
- **Two-way sync:** move a slider in OBS and Amp Up follows; N3 encoders continue from OBS's real position.
- **OBS On Air lighting:** a light effect that switches color while you're streaming or recording, with its own animation for each state. Knob lights flash when a replay is saved.
- **Button actions:** switch scenes, mute sources, show or hide a source (your webcam, for example), turn a filter on or off (noise suppression, for example), start or stop streaming and recording, pause, add chapter markers, save replays, toggle the replay buffer and virtual camera, and run Studio Mode transitions. Pick scenes, sources, and filters from a list instead of typing them.
- **OBS scenes Quick Wheel:** hold a button and pick a scene, with the live scene marked.
- **Status everywhere:** mute LEDs follow OBS, and N3 keys can show recording, streaming, paused, replay buffer, and virtual camera states.

To connect, open **Tools → WebSocket Server Settings** in OBS, tick **Enable WebSocket server**, and copy the port and password into **Settings → Integrations → OBS Studio** in Amp Up. For a second PC, use that PC's IP address as the host.

### Turn Up RGB lighting

- Drive all 15 LEDs directly with per-knob or room-wide Scenes.
- Choose from more than 75 static, animated, audio-reactive, position-aware, and state-aware effects.
- Edit gradients and palettes, speed, effect direction, and per-channel gamma calibration.
- Set brightness for all knobs at once or per knob, with the LEDs updating as you drag, or turn a knob's LEDs **Off** completely.
- Add an **Activity Flash**: a temporary effect while you turn a knob or press its button.
- Use app-status lighting for running, muted, unmuted, and activity states. Each mute state (mic, device, app, app group) can run its own effect with its own left and right colors.
- Match the official Turn Up look with **Blend Sweep**: all three LEDs stay lit and your left color sweeps across the arc as you turn the knob up. Imported Turn Up configs use it automatically.
- Combine the active output-device color with physical knob position using **Dev+Pos** mode.
- Show when you're live with **OBS On Air**, or put an OBS source's live level on a knob with **OBS Meter**.
- Preview effects on the hardware while browsing the effect library.

### N3 stream controller

- Edit the device on a drawing of the real N3, with live keys and a label on everything that says what it does. **Map** shows all your Spaces and how you get to them.
- Pick actions from icon tiles, or type what you want, like "mute discord".
- Search about 300 free online icon sets, and give any icon any color.
- Design six LCD keys with titles, icons, custom images, colors, glow, text placement, and display modes.
- Organize actions into pages and Spaces, with Home navigation and automatic Back keys.
- Configure side buttons and encoder presses with tap, double-press, and hold gestures.
- Use encoder rotation for volume-style targets, page navigation, or Space navigation.
- Display clocks, Spotify now-playing art, hardware metrics, and **Dynamic** keys that light up while something is on: an open app, a mute, a stream, the active device, profile, or OBS scene.
- Render CPU, GPU, RAM, VRAM, temperature, usage, and fan values as text, gauges, or live graphs with one or two readings.
- Use smooth scrolling titles, animated displays, native sleep/wake, and automatic reconnect behavior.

### Room lighting

- Synchronize Govee, Corsair iCUE, Logitech G, FiiO K13 R2R, RAM, motherboard, Home Assistant, and Turn Up lighting from one Room workspace.
- Add **Home Assistant lights** from a searchable picker grouped by room, then control power, brightness, and white balance and let room effects, Music Reactive, and VU Fill drive them (best for static colors and slow effects; optional Screen Sync).
- Use static and animated room effects, Music Reactive (seven styles, from Bass Flash to Comets), VU Fill, Screen Sync, and Game Mode.
- Screen Sync uses GPU capture (DXGI Desktop Duplication) with HDR tone-mapping. It samples the screen edges, picks dominant colors, and adjusts brightness to the scene.
- Screen Sync and Game Mode can **react to sound**: screen colors that flash on bass hits, roll through the room or fill up with the loudness.
- Screen Sync **Crop bars: Auto** leaves video bars out of the colors only while a browser or video player is fullscreen, so fullscreen YouTube on an ultrawide looks right while games and the desktop use the whole screen.
- Set white balance per device and map light segments to screen edges, for example a rope light bent around a frame.
- See your lights drawn like the real products, playing the effect live, and hover an effect to preview it before you pick it.
- Let the knob lights pulse to the music while they keep their own effects.
- Control brightness, palettes, direction, temperature, device groups, and per-device participation.
- Dim the whole room from a Turn Up knob or N3 encoder with the **Room Lights** target; turning it to 0 switches the lights off.
- Support Govee LAN control, cloud-only devices, and compatible RGBIC segment effects.

### Reliability and performance

- Dedicated ordered input workers keep slow button actions from blocking Turn Up or N3 device reads.
- High-frequency absolute knob events are coalesced so stale input cannot build a latency backlog.
- Serial stall detection reconnects the Turn Up if its USB stream stops responding.
- Serial input, N3 input, and RGB rendering run on their own threads, and unchanged lighting frames are skipped instead of resent.
- Memory is trimmed while Amp Up sits in the tray, and off-screen previews pause.
- Audio-session and RGB refresh paths are non-reentrant and clean up Windows audio resources deterministically.
- Runtime logs rotate automatically, repeated offline-device messages are rate-limited, and failed Spotify refresh credentials stop retrying continuously.

## Integrations

| Integration | What Amp Up supports |
| --- | --- |
| **SignalRGB** | Free localhost bridge for Turn Up LEDs, layouts, effect actions, blackout/restore, and profile sync without surrendering the serial port |
| **Govee** | LAN and Cloud devices, scenes, brightness, color, temperature, groups, RGBIC segments, room effects, and screen/music sync |
| **Corsair iCUE** | Room lighting, static and reactive effects, device sync, and fan speed on iCUE LINK hubs and the Commander CORE XT |
| **Logitech G** | Color lights on mice, keyboards, headsets, and speakers, without G HUB: room effects, Music Reactive, VU Fill, and Screen Sync, with battery level and a rest mode for wireless devices. Tested with the G502 Lightspeed; other models are untested |
| **FiiO** | The two lights of the K13 R2R change color with the music, room effects, and Screen Sync, over Bluetooth while the sound stays on USB |
| **RAM and motherboard** | RGB memory with every light on its own (T-Force Xtreem and Delta, G.Skill Trident Z RGB and others with the same chip), and ASRock Polychrome or older ASUS Aura boards in one color. Tested with T-Force Xtreem and a B450M Steel Legend; others are untested. Needs PawnIO, which the setup guide installs; some anti-cheats, such as FACEIT, block it, so it's off by default |
| **Home Assistant** | Entity actions and controls from hardware buttons, knobs, and N3 keys, plus Home Assistant lights in the Room page driven by room effects |
| **OBS Studio** | Source volume knobs with live OBS meters and two-way sync, scene / mute / source / filter / stream / record / replay / virtual camera actions, On Air lighting, and a scene Quick Wheel, on this PC or a second streaming PC. See [OBS Studio](#obs-studio) |
| **VoiceMeeter** | Strip and bus gain and mute for Basic, Banana, and Potato; automatic detection or a chosen install folder, with automatic reconnect when VoiceMeeter restarts |
| **Spotify** | Playback actions, keys that play a playlist and show its cover (Premium), track state, and N3 now-playing artwork. Connect once: the session reconnects on its own after a reboot, even when Amp Up starts before the network is up |
| **Discord RPC** | Mute, deafen, push-to-talk, auto gain, echo cancellation, noise suppression, and leave-channel actions, plus Discord **input and output volume** as knob and N3 encoder targets, with live on/off state on N3 keys. Tester preview until Discord approves public access: open **Settings → Integrations → Discord → Setup guide**, send a friend request to **aud10sayer** on Discord asking for Amp Up tester access, and install the tester invite you get back |

Every integration has a **Setup guide** in **Settings → Integrations** that walks through connecting it, including Home Assistant tokens, OBS WebSocket, VoiceMeeter, iCUE, SignalRGB, Spotify, and Discord tester access.

Integration credentials and Amp Up configuration are stored locally under `%APPDATA%\AmpUp`.

## Release notes

See [GitHub Releases](https://github.com/audioslayer/ampup/releases) for what's new in each version.

## Configuration and logs

Amp Up keeps user data outside the installation directory:

| Data | Location |
| --- | --- |
| Configuration and profiles | `%APPDATA%\AmpUp` |
| Runtime log | `%APPDATA%\AmpUp\ampup.log` |
| Previous rotated log | `%APPDATA%\AmpUp\ampup.previous.log` |
| Downloaded update staging | `%TEMP%\AmpUp\Updates\{version}` |

## Troubleshooting

### Turn Up is not detected

- Close the official Turn Up app and any other software that may have opened its COM port.
- Unplug and reconnect the mixer, then allow a few seconds for Windows to restore the CH343 serial device.
- Check **Settings → Devices** if the configured port differs from the detected port.

### VoiceMeeter is not detected

- Open VoiceMeeter and enable the integration in **Settings → Connected Apps**. Either app can start first.
- If the status reads **Remote API not found**, click **Browse** and select the VoiceMeeter install folder, usually `C:\Program Files (x86)\VB\Voicemeeter`.

### OBS does not connect

- In OBS, open **Tools → WebSocket Server Settings**, tick **Enable WebSocket server**, and click **Show Connect Info** to check the port and password.
- The OBS card in **Settings → Connected Apps** says why a connection failed, such as a wrong password or an address it can't reach.
- If OBS runs on another PC, use that PC's IP address as the host and allow the WebSocket port (4455 by default) through its firewall.
- Amp Up reconnects on its own when OBS restarts.

### A Bluetooth or USB audio device is missing

- Confirm Windows shows the endpoint as connected and enabled.
- Allow a moment for Amp Up's debounced device refresh.
- Reopen the device picker if it was already expanded when the endpoint changed.

### Controls stop responding or the app reports an error

Include the following when opening a [GitHub issue](https://github.com/audioslayer/ampup/issues):

- Amp Up version
- Windows version
- Connected controller(s)
- Steps that reproduce the problem
- Relevant lines from `%APPDATA%\AmpUp\ampup.log`

Review logs before posting if they contain device or application names you prefer not to share.

## Build from source

### Requirements

- Windows 10 or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) only when building the installer

### Build and run

```powershell
git clone https://github.com/audioslayer/ampup.git
Set-Location ampup
dotnet build AmpUp.sln -c Debug
dotnet run --project AmpUp.csproj
```

### Build the installer

```powershell
.\build-installer.bat
```

The script publishes a self-contained `win-x64` build and creates:

```text
installer\output\AmpUp-Setup-{version}.exe
```

The version comes from `AmpUp.csproj`. For the in-app updater to recognize a release, its Git tag and installer filename must use the same version—for example, tag `v1.4` with `AmpUp-Setup-1.4.exe`.

## Project structure

| Path | Purpose |
| --- | --- |
| `AmpUp.Core/` | Shared models, configuration, serial/HID protocols, RGB engine, services, and integrations |
| `App.xaml.cs` | Application startup, hardware orchestration, profiles, integrations, tray, OSD, and runtime coordination |
| `AudioMixer.cs` | Windows Core Audio sessions, endpoints, peaks, mute, and volume targets |
| `ButtonHandler.cs` | Gesture recognition and action execution |
| `Views/` | Mixer, Buttons, Lights, Room, Groups, Overview, OSD, and Settings pages |
| `Controls/` | Custom WPF controls, tray mixer, action pickers, N3 tiles, effects, and editors |
| `installer/` | Inno Setup definition and generated installer output |

## Contributing

Bug reports and feature requests are welcome in [GitHub Issues](https://github.com/audioslayer/ampup/issues), and you can ask questions on [Discord](https://discord.gg/QqVT2T4WQq). Before submitting a change, build both configurations and keep unrelated local edits out of the commit:

```powershell
dotnet build AmpUp.sln -c Debug
dotnet build AmpUp.sln -c Release
```

Parts of Amp Up build on other open source work: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

---

<p align="center">
  Built by <a href="https://github.com/audioslayer">audio</a><br />
  <a href="https://discord.gg/QqVT2T4WQq">Join the Discord</a><br />
  <a href="https://www.buymeacoffee.com/audioslayer">Buy me a coffee</a>
</p>
