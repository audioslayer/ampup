# Changelog

All notable changes to Amp Up are documented here.

Format follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

---

## [Unreleased] - 2.3.0

### Added
- **RAM and motherboard lights** (Settings > Integrations > RAM and motherboard): RGB memory joins your room effects, Music Reactive, VU Fill and Screen Sync with every light on each stick, and VU Fill climbs the sticks like a meter. ASRock Polychrome motherboards and older ASUS Aura boards show one color that fits the room: what you pick shows right away, and a moving effect changes it about once a minute. Both have a brightness and an on/off switch in Room > Devices, and get their own lighting back when Amp Up closes. The memory holds still while a full-screen game runs. Works with AMD and Intel. Tested with a B450M Steel Legend and two T-Force Xtreem sticks; T-Force Delta, G.Skill Trident Z RGB and other memory with the same light chip should work too, as should the other boards, but they haven't been tried yet.
- These lights are off until you turn them on, because they need **PawnIO**, a driver that some anti-cheats block (FACEIT does). The setup guide explains it, downloads the original, checks it and installs it. Remove it again in the same place at any time.

### Fixed
- **Corsair fan control could leave lights on a Commander CORE XT dark or stuck on an old color.** Amp Up now talks to the hub much less often, and if the hub refuses new colors, Amp Up gets it going again within a few seconds and sends the color once more.

## [2.2.0] - 2027-01-01

### Added
- **Corsair fan control, next to iCUE:** a Turn Up or N3 knob can set the speed of your Corsair fans, on an iCUE LINK hub or a Commander CORE XT. iCUE keeps running and keeps your lights. The pump of a liquid cooler always stays with iCUE. Fans go as low as they can while the coolant temperature is known, otherwise not below 20%. If the coolant or the graphics card gets hot, the fans speed up by themselves, and everything goes back to iCUE when Amp Up closes.
- **Fans Space template** for the N3: knobs for the speeds, keys for Auto (iCUE decides), Quiet, Balanced and Full, and live lines of fan speed and coolant temperature.
- **Live graph on N3 hardware keys:** the new Graph layout draws the last 45 seconds as a line, with a second reading over it if you like, such as CPU usage and coolant temperature. Press the key to switch between both, only the first and only the second.
- **Screen keys have Double and Hold too,** like the side buttons. One key can switch its reading on a press and open a Space when you hold it.
- **New readings for N3 hardware keys:** Corsair coolant temperature, fan speed and pump speed.
- **Logitech G lights, without G HUB** (Settings > Integrations > Logitech): a Logitech G mouse, keyboard, headset or speakers with color lights joins your room effects, Music Reactive, VU Fill, Screen Sync and Game Mode. On a mouse the bass flashes the logo and the high notes the second light. Each device has its own brightness and on/off switch in Room > Devices, and wireless ones show their battery. They go dark after three minutes without input or when the battery is low, and get their own lighting back when Amp Up closes. Tested with the G502 Lightspeed; other models with color lights should work too, but haven't been tried yet. A keyboard shows one color per lighting zone, not one per key. Close G HUB if you have it, because both would set the lights.
- **FiiO K13 R2R lights** (Settings > Integrations > FiiO): the ring around the knob changes color on the bass and the top light every few beats, in the colors of your room effect. They follow plain room effects, Screen Sync and Game Mode too, and change on the bass there if React to sound is on. The K13 has seven colors and can't fade, so Amp Up picks the closest one. Choose how often they change in Room > Devices. The lights go over Bluetooth while the sound stays on USB, nothing has to be paired, and the K13 gets its own lights back afterwards. Other FiiO models aren't supported yet.
- **Play a playlist** (Spotify): set an N3 key, side button, knob press or Turn Up button to one of your Spotify playlists. Choose it by its cover, and the N3 key shows that cover. Press to play, press again to pause. Liked Songs works too, and so does a pasted link to any playlist, album or artist. If nothing is playing yet, it starts on this PC and opens Spotify when needed. Set the key to Dynamic and it lights up while its playlist is on. Spotify needs a Premium account for this.
- **DreamView G1S Pro can follow your screen without its camera** (Room > Screen Sync, on its card: Follows > Screen). Amp Up sends it the colors of the screen around the monitor and on both bars, in Smooth or Vivid. The camera stays the default, because it reacts faster.

### Changed
- **Room effects, Music Reactive and VU Fill look much finer on the DreamView G1S Pro:** each of its 48 dots gets its own place in the picture, with up to 12 colors at once instead of 6 or 9 blocks, and they all change together.
- **Vivid (Screen Sync) picks the strongest color instead of mixing:** a red sign in front of a blue sky now gives red or blue, no longer purple, and two equally strong colors don't flicker.
- Thanks to the makers of H6098 Bridge and govee-tv-backlight-sync, whose open source work showed how (see THIRD-PARTY-NOTICES.md).

### Fixed
- The Corsair fan choices for knobs did nothing. They work now.
- Copying an N3 key to another place left some of its settings behind.
- **Amp Up could freeze after the PC woke from sleep** if Corsair iCUE is installed. The window stopped at the next setting you changed, whatever it was, because iCUE never answered. Amp Up no longer waits for it.
- With Corsair lights switched off in Amp Up, iCUE keeps control of them, also after sleep.

## [2.1.0] - 2026-12-29

### Added
- **16 new room effects**, painted across the whole room: Synthwave, Hologram, Glow Tide, Ink Drop, Molten Gold, Storm Front, Neon City, Fusion Core, Neon Rain, Crystal Cave, Sakura, Circuit, Clash, Night Drive, Jellyfish and Toxic. Every section of a Govee light shows its own part of the picture.
- **Four new Music Reactive styles:** Color Drop (every beat pours a new color over the room), Ping Pong (beats jump from side to side), Comets, and Energy (grows from calm blue to gold as the song builds).
- **Four new VU Fill modes:** Sound River, Head-On (bass and high notes crash into each other), Beat Pads and Ripples.
- **Keys and buttons for one music mode:** Music Reactive and VU Fill actions can now start a specific style. Press again to stop, and N3 keys glow for the one that's playing.
- **Screen Sync and Game Mode can react to sound** (Room > Screen Sync > React to sound): the screen picks the colors and the sound the brightness. Bass flash lights the whole room on a bass hit, Waves sends each hit through your lights one after the other, and VU fill fills them up with the loudness. A slider goes from a gentle pulse to a full flash, and without sound the lights just follow the screen. There is an action for it too, for N3 keys and buttons.
- **The Space map shows every page:** Spaces with more pages have them side by side, with the keys and wires of each. It now reads from left to right, Home first and then what it opens, and the wires run between the cards instead of across them.
- **N3 page arrows:** when a Space has more pages, the bottom left or right key, above round buttons 1 and 3, lights up along its edge with an arrow that points to the page before or after this one.
- **Light knobs:** an N3 knob can go through your favorite room effects, with the name and a small picture of the room on screen. The lights change when you stop turning. On the N3 and the Turn Up, a knob can also set the effect speed, or a white light from warm to cool.
- **Next, previous and surprise me** actions for room effects. They use your favorites, or the 16 new effects if you have fewer than two.
- **All lights on** action: every room light in plain cool, bright, warm or candle white.
- **New neon pictures for N3 light keys:** 77 icons for every effect in the pack, the music modes, Screen Sync, Game Mode and white light.
- **Room Music** Space template with twelve music modes.
- **Match colors** (Room > Screen Sync): match each Govee light and Corsair iCUE to your screen by eye. The dialog shows white, orange and a dark color, only the light you're matching is lit, and simple sliders (cooler to warmer, redder to yellower, darker to brighter) bring it closer. A last step shows colors on all lights together, with the saturation next to them.
- **Vivid colors** (Room > Screen Sync, on each light with sections): the light looks further into the screen, and bright, colorful things get their own spot, so it shows more colors at once. Smooth, the look so far, stays the default.
- **Test sections** (⋯ on a light's card in Room > Screen Sync): light up one section of a Govee light at a time to find out how many separate colors it can show, and set that number.

### Changed
- **The Room Effects Space template** is now the ten best effects plus cool and warm white, on two pages, instead of 40 effects on seven. Spaces you already have stay as they are.
- In the Room Effects and Room Music Space templates, the three knobs are now effect, brightness and speed.
- **What moves in a room effect now travels through all your lights,** one after the other along the walls of your room layout, instead of crossing every light at the same time: the wave in Ocean, the pulses in Circuit, comets, scanners, racers and more. They also move slower, so you can follow them.
- **Room effects fade into each other** instead of switching with a cut.
- **Each room effect remembers its own speed and brightness.** Turn it off in Room > Colors if you want the same for all.
- **Every section of every light gets used.** Each wall panel and light bar shows most of an effect instead of two or three colors of it, and a light that isn't in your room layout shows the whole effect instead of half.
- **Ocean, Aurora and Nebula are repainted for the room:** about twice the colors on lights with sections, and about twice as bright. On the knobs they stay as they were.
- **50 older effects are repainted for the room too**, from Fire, Candle and Lightning to Black Hole, Fireflies, Spots and Lava Lamp. Every section shows its own color, the dark ones are two to ten times as bright, and each has a set of colors of its own. They still follow a palette if you pick one, except the few with fixed colors such as Matrix and Inferno. On the knobs they stay as they were.
- **Music Reactive keeps the whole picture of a room effect** and lets the beat play on it, section by section.
- Corsair fans show room scenes by where each LED really is, and the DreamView G1S Pro shows nine zones instead of six in calm effects.
- A room effect key turns the lights on when they're all off.
- **New effect tiles, playing on the real thing.** Lights shows every effect on a small knob, Global on a small Turn Up, and Room on a small room with a lamp, light bars, wall lights, screen and PC. They run on the same engine as your lights, so what you see is what you get. Picking an effect on Lights opens its colors and speed.
- **Mixer: choose what a knob controls from small knobs.** Their rings show how loud each app and device is right now, with the Turn Up's half ring or the N3's full one.
- Room opens on your favorite effects if you have any, unless the effect that's playing isn't one of them.
- **The light cards in Room > Screen Sync** show your real lights, glowing in the colors they get. The part of the screen is only there to pick when Auto is off (or the light isn't in your room layout yet), and choices that did nothing are gone.
- Room: lights that are on show their full colors, like on the box, and grey means off. While a room effect plays, the lights on the Room effect tab show that effect.
- Room > Devices: removing a light is now a small bin at the bottom of its card, and asks first.
- New picture for the Govee DreamView gaming lights.
- **Screen Sync and Game Mode react much faster.** The lights now really get 30 updates per second (it was about 21, and choosing 60 fps made it slower instead of faster), and small changes no longer trail behind.
- Screen Sync: **Sensitivity** now sets how fast the lights follow small changes. Lower is calmer, higher is quicker.
- Screen Sync: the lights follow the real brightness of the screen. They no longer get extra bright or extra dark for a few seconds after a scene change.

### Fixed
- **Volume pop-ups that appeared on their own:** a worn Turn Up knob that flickers a little while nobody touches it no longer shows the pop-up or changes anything.
- **Music Reactive, VU Fill and Screen Sync with sound follow your speakers:** after switching to another output device they heard nothing until you restarted Amp Up.
- Turning Screen Sync off brings back the room effect that was playing before, also from a key. So does the Amp Up knob mirror, after Screen Sync and after a game in Game Mode.
- A Turn Up knob turned down slowly could stop just above zero.
- Room lights that are all in Home Assistant: keys for them now glow while the lights are on.
- Restoring a backup no longer leaves Spotify with the old account until you restart.
- **Room palettes:** a color you changed, added or removed didn't reach the lights, which showed the first and last color or the original palette instead.
- The room palette is remembered when you restart Amp Up. It went back to Fire each time. If you never pick one again, effects play in their own colors.
- Room effects ran through a pair of wall lights or light bars in the wrong order: left and right were swapped.
- **Screen Sync: red no longer looks pink on the lights** - the white mixed into a color is taken out more strongly, orange stays as it was
- Screen Sync on HDR monitors: very bright colors keep their hue, so fire and explosions stay orange instead of turning yellow.
- Screen Sync: dark scenes fade smoothly instead of jumping between off and lit, and lights that follow half or all of the screen mix colors more cleanly.
- **Screen Sync and Game Mode on HDR monitors** saw an overexposed picture: grey was read as white, orange as yellow and dark green as bright green. They now read the real HDR picture. If you turned Saturation up to make up for it, try it closer to 1.0×.
- Spotify no longer stops updating after an hour or more until you restart Amp Up or connect it again.
- Game Mode stays on when you click a window on another monitor while the game is still fullscreen.
- Screen Sync: Corsair, Turn Up and Home Assistant lights get the same color correction as Govee lights, so they match better, and bright colors no longer change hue on Corsair.
- Screen Sync: single-color lights such as bulbs follow **Auto** (their place in the room) like other lights do.
- Screen Sync: near-black scenes go dark also at 1.0× saturation, and no longer flicker around the cut-off.

## [2.0.0] - 2026-12-23

The biggest update yet: every page is redesigned around your actual hardware. Your Turn Up and N3 are drawn on screen with their real lights, keys and knob positions, and you click them to change things.

### Added
- N3 **Dynamic keys follow much more**: apps (lit while Spotify is open, also on a key that opens a Space named after the app), Pocket Casts open or playing, muted apps and devices, the speaker or mic in use, the active profile, OBS scenes and sources, and VoiceMeeter mutes. The panel says what the key follows and whether that's on right now.
- **Every app's volume in the overlay**: click the volume overlay (or its arrow) and it opens into the main volume and all your apps, with mute buttons and live levels. It stays until you click somewhere else; if you don't click it, it fades as before.
- **Any color for any icon**: the N3 icon picker has a color row, and a key's icon can be recolored later under **Icon and text**. Logos keep their white details.
- **Far more icons**: the picker now searches about 300 free online sets instead of 20, shows full-color logos first, and brings online icons for each category too.
- On-Screen Display: the volume overlay can also show when you use your keyboard's volume keys, in place of the Windows volume popup. Turn on **Keyboard volume keys too** on the Volume card.
- Discord: Join Voice Channel button action (tester preview). Enter the voice channel ID in the action path (Discord Developer Mode > right-click the channel > Copy Channel ID).
- Support for the Mirabox / VSDinside N3E Stream Dock (VID 0x6603, PID 0x1003); it uses the same layout and protocol as the N3. Confirmed working on real hardware by the reporter of #34.
- N3 editor: double-click a key that opens a Space to go into that Space. Double-click the Back key, or a key set to open Home, to return.

### Changed
- **N3 Buttons page redesigned.** Your N3 sits in the middle, lit in the color of the Space you're in, and every key, button and knob has a label that says what it does. Click any key, button or knob and its settings slide in from the right. Click an empty spot or press Esc to put them away. The bar's **Icon and text** button shows a key's look, and the button next to it changes the action's own detail, like **Change app** or **Change keys**.
  - **All actions** opens the full list as icon tiles, sorted into categories. Or type what you want in the bar at the bottom, like "mute discord", and press Enter. Knobs get their own list of things to control.
  - **Map** shows all your Spaces at once with colored wires from each key, button and knob press to the Space it opens. A Space nothing opens is marked "No way in".
  - Spaces are a row of miniature N3s along the bottom, showing their keys. **New Space** offers a blank one and the ready-made ones. Right-click one to rename or delete it.
  - An empty key takes the icon and name of the action you give it. Keys you styled yourself are left alone.
  - Picking what a knob controls changes the setting that is in effect in the current Space, so it no longer needs an override first.
  - Discord actions have their own icons.
  - Each device group is listed in All actions, so a key can turn a specific group on or off.
  - An action that still needs something says so in orange, and the bar shows the next step: **Record keys** for a keystroke, Choose app, Choose device and so on. A recorded keystroke shows its keys on the label.
  - Hover a label or its key, button or knob and both light up, joined by a line.
  - The page fills the window, and outlines stay sharp at any size.
- **Turn Up Buttons page redesigned** to match. Your Turn Up sits in the middle with its real light colors and knob positions, and a card under each button says what Tap, Double press and Hold do. Click one and its settings slide in; click an empty spot to close them. It has the same bar and **All actions** list as the N3 page.
  - An action that still needs something says so in orange, including the two that need a knob chosen (Mute app group and Add focused app to group).
  - The panel only opens when the action has something to set. Otherwise the bar has a **Rename** button.
  - Type text now has a field for the text. It also works on Double press and Hold, on both the Turn Up and the N3; before, those typed nothing.
- Overview shows the same Turn Up drawing as the Buttons page, with live lights and what each button does, and uses the same action and app names.
- **Turn Up Mixer redesigned** to match: your Turn Up at the top, and a card under each knob to pick what it controls, with its live volume. Click a card for its name, apps, curve and volume range.
  - Each button shows its icon. Click one, here or on Lights or Overview, to open that button's settings on the Buttons page.
  - Click a knob on the Buttons page or Overview to open its settings here.
- **N3 Mixer redesigned** the same way: your N3 with its live knobs and Home keys, and a card wired to each knob. Click one for its name, apps, sensitivity and volume range.
  - Click a key or round button to open its settings on the Buttons page. Round buttons show the icon of what they do.
- **What a knob controls is picked from tiles** below the device in Mixer, like the effects on Lights, with categories and search. Click a knob to open them, then a tile; they stay out of the way until then. Speakers, monitors and smart lights open their own list in the same place.
  - **App group** opens a list of your apps to tick: playing now, open and not running, or type a name. Amp Up makes and names the group for you, and saved groups are one click away. A knob on a single app keeps it as the first one.
- **Overview** redesigned: both controllers drawn as they are on your desk, with what every knob, button and key does next to them. Point at one to light up the other, click to edit it. The N3 shows its real keys and knobs instead of a photo and counters. Profiles are tiles at the top; preview, duplicate and move are in their "…" menu.
- **Room redesigned.** Your lights are drawn at the top, playing the effect live. Hover an effect to preview it there, and click to play it. The pictures look like the real products, such as a coiled neon rope, light bars on their stands and Corsair controllers with their fans. On Devices, every light has its own card with live colors, power, brightness and sync. Screen Sync shows your monitor in its real shape, and you pick the part each light follows from small screen pictures.
- **Settings redesigned.** Devices shows your Turn Up and N3 as they look now, with your own lights and keys. Themes and accent colors show a preview before you pick them, and profiles show their light colors. Every integration has the same layout, with its status and what you can do with it.
- **Groups redesigned.** Tick apps and devices from icon tiles with search, and see which knobs and buttons use each group. Click one to open it.
- **Mixer: Smart mix and Audio sessions redesigned.** Voice ducking shows who gets quieter and by how much, and auto profile rules are app and profile tiles.
- **On-Screen Display redesigned.** See your overlays on a drawing of your own screen, click where they should appear, and watch how long they stay. For Quick Wheels, click a slice on the wheel to change it, reorder slices, and pick the button that opens it on a picture of your controller. The overlays themselves follow your theme and accent color.
- **Tray mixer redesigned:** real app icons, volume bars that show the live sound, and one-click buttons to put an app on a knob. The right-click menu matches.
- **Dialogs and setup guides** share one look. Esc closes them and Enter does the main thing. Setup guides show all their steps at a glance and tell you what's wrong when something is missing. The icon picker, Home Assistant light picker and Turn Up import use tiles.
- Lists, menus and sliders look and work the same across the app, with search and arrow keys, and short lists no longer open in a big empty box.
- **Pick an app** window redesigned: icon tiles with proper names, everything in your Start menu instead of a short fixed list, Browse for any other app, and no Windows background processes.
- **Turn Up / N3 tabs** at the top of Mixer and Buttons when you use both controllers. Amp Up remembers which one you were on, and Overview shows both. This replaces "Show in Mixer, Buttons & Lights" in Settings.
- Every page is drawn a little smaller, so more fits on screen.
- Page titles line up on every page, and Settings and On-Screen Display use the full width.
- Long drop-down lists fill instantly. Home Assistant lists with many devices could freeze the page for several seconds.
- Room **Music Reactive** is rebuilt. It now detects kicks, snares and hats separately and makes the selected room effect dance, instead of only raising and lowering brightness. Pick a style: **Bass Flash** (the whole room flashes on each bass hit and ignores everything else), **Groove** (kicks punch the room, snares ripple outward, hats sparkle) or **Waves** (a dark room with kicks rolling outward). **Multicolor** fills the room with a moving spread of colors, or keep the effect's own colors. Sensitivity sets how hard beats hit and Speed sets how fast everything moves and fades. It adjusts itself to quiet and loud music, lets vocals lead in Groove when there is no kick drum, and relaxes to a calm version of the effect when the music stops.
- **VU Fill** runs on the same beat detection as Music Reactive, so all six modes hit on the beat and adjust to quiet or loud music. The settings now work in every mode (Gravimeter, Beat Rain and Bass Bloom ignored some of them), Sensitivity has a wider range, and Speed also moves Gravimeter's peak dot. New **Multicolor** option.
- **VU Fill settings** are redone. The dials are gone; each mode now has a few plain choices such as Movement (Snappy, Balanced, Smooth, Slow), Reacts To (Sub bass, Kick drum, Bass + drums, Snare) and Quiet Sounds, each with a "?" that explains it. Mode, colors and settings share one compact card. Values you tuned before are kept as "Custom" until you pick something else.
- Music Reactive, VU Fill and audio-reactive effects follow the sound with less delay.
- The Room Speed slider is saved when you move it, and no longer changes an effect's automatic colors.
- The room layout preview shows Music Reactive and VU Fill, not just the effect underneath.
- **Pulse Knobs to Music** (Room > Devices > Turn Up): your knobs keep their own effects, like Fill, and pulse to the beat while Music Reactive or VU Fill is on.
- **Lights page redesigned** to match. Your Turn Up shows its real lights, with a card under each knob for its effect and brightness, and the effects fill the space below. Click a knob for its colors, brightness, speed and other settings; click an empty spot to close them.
  - Global works the same way: one effect for all knobs, with an On / Off switch on each knob's card.
  - Hover an effect to see it play on the Turn Up and on the drawing, before you pick it. The drawing plays effects even with no Turn Up connected.
  - Presets are a tab next to the effect categories.
  - Effects have full names (Position Blend instead of PosBlend), and one that needs an app or device says so in orange and opens the panel to choose it.
- Lights > Calibration fits on one row, with the explanations behind "?".
- N3 Buttons page: the knobs show the real volume, the same as on the Mixer.
- Action names on Quick Wheels and in the overlay are written like the rest of the app, such as "Mute speakers".
- The installer lets Amp Up through Windows Firewall for Govee lights on your local network, so Windows doesn't ask.

### Fixed
- Govee: Amp Up now hears the lights' own status answers. Working lights could be marked "Not responding", and turning one on or off in another app was only noticed through the cloud.
- N3 Dynamic keys: the icon for "while on" can now also be an online icon or one from the icon packs. Those were ignored before.
- N3 Dynamic keys no longer dim when their action has nothing to follow, and Dynamic is greyed out for actions that can't be on or off. Turning Dynamic on always starts as lit while on.
- Room: Music Reactive and VU Fill stay on after restarting Amp Up.
- Buttons: a button kept showing its knob's old name after the knob was renamed in Mixer.
- Room no longer counts Govee groups and removed lights as lights.
- A new overlay could disappear right away when the one before it was fading out.
- Quick Wheel opened off-center on screens with display scaling.
- A Quick Wheel's button no longer changes by itself when its controller is turned off in Settings.
- Closing the Govee setup guide while it was connecting could crash.
- Turn Up import: a knob you give another target no longer keeps its old name.
- Mixer: an app put on a knob from Audio sessions could be lost at the next save, or replace the apps of a group that knob used earlier.
- Switching profile from Settings could bring back old Corsair and Spotify settings.
- Settings moved from another PC or Windows user: icons and apps saved with the old user folder are found in yours, so keys aren't blank and apps open.
- Lights: after a restart, the next change on the Lights page no longer replaces your Global palette with the default one.
- Lights: the idle effect for Audio + Blend in Global always showed the default instead of the one you picked.
- iCUE: changing a fan type or count in iCUE is picked up within a few seconds. Before, the new lights stayed dark until Amp Up was restarted.
- N3 hardware keys: the Layout choices are no longer cut off in the editor.
- Effect picker: the selected effect stays highlighted on the Favorites tab; before, the highlight vanished when the mouse left the tile.
- N3: the device drawing had the large knob and the bottom-left knob swapped. Existing knob assignments still work the same; they now show on the right knob (#34).
- N3 Multi-Action: steps that target a device (Mute Device, Mute Input Device, Mute Mic, Set Output, Set Input) have a device dropdown (#34).
- N3 Multi-Action: editing steps on a key inside a Space works; before, it looked for the key on Home.
- N3 Dynamic keys: a "?" next to State Source lists the actions that have an on/off state (#34).
- N3: a keep-alive message could land in the middle of a key image and freeze the N3 until it was unplugged.
- N3: a frozen N3 no longer flips between connected and disconnected; it stays disconnected, and the log says to replug it.
- Govee lights that only work through the cloud (such as the DreamView G1S Pro) are no longer treated as off at startup. Settings reloads were cutting off the status request, which logged "Cannot access a disposed object".
- VU Fill no longer freezes with the lights on when the audio stops, or stutters while the app window is busy.
- Lower idle CPU while minimized to the tray: hardware monitoring (LibreHardwareMonitor) now opens only when a hardware metric is actually used, only for the groups it needs, and closes after 30s idle; the connection-dot pulse is stopped instead of paused while hidden; the Mixer, Bindings, Room and hardware widget timers stay off until the window is shown (including `--minimized` starts); Home Assistant light sync and Govee BLE polling no longer wake when unused; removed an unused global keyboard raw-input hook. Thanks to Jon Deibel for the profiling and write-up (#33).
- Fewer idle wakeups: the SignalRGB bridge timeout timer only runs while frames arrive, the Discord state poll and Spotify poll slow down when nothing is using them, and serial reconnect waits wake less often.

---

## [1.5.0] - 2026-12-01

### Added
- Screen Sync **Crop bars: Off / Auto / Always** (replaces the Crop black bars switch). **Auto** crops only while a browser or video player is fullscreen on the Screen Sync monitor, even when you're working on another screen, so fullscreen YouTube on an ultrawide leaves its bars out of the light colors while games and the desktop use the whole screen. Auto also recognizes YouTube's grey (not black) side bars, and snaps to standard video shapes so dark game scenes can't pass for bars. Existing setups keep their behavior (switch on = Always).
- **Mute Mic** has a device dropdown: "Default microphone" or any specific mic.

### Fixed
- **Mute Mic** works when your default mic and default communications mic are different devices, and the **Mic Status** light now follows the mic the button controls.

## [1.4.9] - 2026-11-24

### Added
- Lights > Per Knob has an **Off** effect that turns that knob's LEDs off.

### Changed
- Lights > Per Knob has an all-knobs brightness slider in the page header; before, it was only on the Global tab. All Lights brightness and speed sliders now update the LEDs while you drag.
- Lights > Activity Flash has a "?" explaining that it temporarily replaces the knob's effect, and the colors it uses now always show (as FLASH / FLASH 2 when only the flash uses them).

### Fixed
- Room Lights knob / encoder: turning down to 0 and back up no longer leaves lights ignoring brightness for up to 30 seconds. Frames resume at once, the room effect restarts if it wasn't running, and late "off" commands can't undo turning back on.
- Govee lights no longer dim two or three times over in room effects and Screen Sync: 64% now means 64% (it was about 41%, less on single-color lights). Lights below 100% look brighter than before.
- Segment (RGBIC) Govee lights no longer flash their own stored color (such as a white set in Google Home) just before turning off.
- Turning Room Lights down to 0 no longer saves 1% brightness, which left lights almost black when switched on another way.
- N3 Room Lights encoders continue from the real room brightness instead of jumping to each Space's own last position.
- Changing a Lights setting no longer undoes an LED brightness set by a knob or button.
- The Discord invite in Settings works again (the old one had expired).
- Waking the PC no longer overwrites the saved brightness of segment (RGBIC) Govee lights.

## [1.4.8] - 2026-11-21

### Added
- **Blend Sweep** lighting effect: a port of the official Turn Up "Position Blend". All 3 LEDs stay lit and the Left color sweeps across the arc as the knob turns up (0% = all Right, 100% = all Left). Also available as a Mute / Device Mute state effect. The existing Position Blend is unchanged. (#31)
- Turn Up config import maps "Position Blend" to Blend Sweep instead of Solid.

### Changed
- Lights: for Mic / Device Mute / App Mute / App Group Mute / OBS Live, each state's colors now sit together (UNMUTED, UNMUTED 2, MUTED, MUTED 2), and the pills read LEFT / RIGHT when that state uses a left-to-right effect (Position Blend, Blend Sweep, Gradient). Plain Position Blend / Blend Sweep / Gradient label their colors LEFT / RIGHT too.

## [1.4.7] - 2026-11-15

### Fixed
- Lights and the Stream Controller could freeze after waking from sleep with Corsair iCUE running: the iCUE session callback called back into the SDK and deadlocked it, and the next key that touched Corsair blocked all input behind it.
- Light toggle keys (group / room / room white / Corsair) run their iCUE calls on a background task so a slow SDK can't block other key presses.

### Added
- Spotify Like key shows an on-screen confirmation: "Added to Liked Songs" (green heart) or "Removed from Liked Songs", with the track and artist.

### Changed
- N3 Buttons tab: hover any knob or button on the blueprint for a tooltip card with its Twist / Press / Tap / Double / Hold actions. Knobs show their live position as a ring and pointer, and side buttons show where they go (Spotify, Home, Lights, Effects) instead of a generic folder icon. The dashed leader lines and labels are gone.

### Fixed
- Spotify Like key works again ("Missing required field: uris"), and the N3 heart follows the liked state so a second press unlikes.
- No profile pop-up when Amp Up launches: auto profile switching no longer "switches" to the profile that's already active, and profile pop-ups are skipped for the first few seconds after launch.

## [1.4.6] - 2026-11-12

### Added
- Home Assistant lights in Room > Devices: a discovery window scans Home Assistant and shows your lights as a searchable grid grouped by room, with on/off state and color support, so you can tick the ones to add. Control power, brightness and white balance from cards like the Govee ones.
- Room effects (static colors, animated effects, Music Reactive, VU Fill) now drive Home Assistant lights. Updates are capped at a few per second, so this works best for static colors and slow effects, not real-time mirroring.
- Home Assistant lights can optionally follow Screen Sync (off by default; slower than Govee).

### Changed
- Room, Lights, On-Screen Display and Settings now have the compact page header with icon + label tabs on the right (accent underline on the active tab; Left/Right arrows switch tabs), replacing the old centered tab bars.
- Calmer look across every page: card outlines are barely visible, there are no boxes inside boxes or colored stripes on cards, section headings are quiet grey labels, tiles and rows inside a card use a soft lighter shade instead of a near-black "hole", small labels are 12px, and the line under page titles is gone.
- Mixer: knob rings keep each knob's LED hue but in a softer shade instead of full-brightness neon; the duplicate channel name under the percentage is gone; Sensitivity shows its live value.
- Settings → Devices: the "Your devices" card is replaced by a status pill next to the title, and the mode and device cards are fill-only.
- Overview: the active profile is a plain page heading instead of a card.
- Groups: every device and app in a group is shown (no more "+N more"), and the "?" help sits next to the page title.
- Page scrollbars sit on the window's right edge.

### Fixed
- Button taps fire instantly when the button has no double-press action. Every tap used to wait 300 ms for a possible second press, so buttons felt laggy; buttons that do have a double-press action keep the short wait.
- Spotify no longer needs reconnecting after a reboot: if Amp Up starts before the network is up, it keeps retrying (and retries the moment the network comes back) instead of giving up after one try. Settings shows Connected / Reconnecting / can't reach Spotify.
- Macros typed with spaces around `+` (e.g. `win + ctrl + v`) work again; 1.4.5 split them into separate key presses.
- The keystroke recorder captures Windows shortcuts such as Win+V and Win+Ctrl+V (and a bare Win key) instead of Windows acting on them.
- The macro editor no longer shows two Record buttons.
- Clicking an empty spot on a page no longer draws a white focus box around it.

## [1.4.5] - 2026-11-10

### Added
- Keystroke and hotkey actions send F1-F24 (including F13-F24), numpad, media and punctuation keys, using scan codes so games and apps accept them.
- Record button in the keystroke editor captures a hotkey for you.
- Hold-key action keeps keys held while the button is held (push-to-talk).
- Chrome media button actions (Play/Pause, Next, Prev) control only Chrome's media session (e.g. YouTube), so they no longer grab Spotify the way the global media key can. Spotify actions already use the Spotify API directly.
- Macro sequences with pauses: Send keystroke can now chain steps and waits (e.g. Ctrl+1, wait 500ms, 2) using a timeline builder: hover between steps to record keys or drop in a pause (100ms to 2s presets or a custom length) at exactly that spot, click a pause to edit it or scroll to adjust, drag steps to reorder, × to delete, plus a step count / total duration footer; sequences run in the background and a press while one is running is ignored.
- Discord setup guide (Settings → Integrations → Discord → Setup guide): walks you through getting tester access (friend-request audio, wait for the tester invite, accept it) and then connects.
- More Discord controls (tester preview): Discord input volume (0-100%) and output volume (0-200%, knob center = 100%) as knob and N3 encoder targets with OSD and Mixer readout; new button actions Toggle Push to Talk, Toggle Auto Gain Control and Toggle Echo Cancellation; Discord mute/deafen/PTT/AGC/echo/noise state now stays live (checked every 2s while Discord is in use), so N3 keys glow and knob mute lights follow changes made in Discord.

### Changed
- The macro action is now labeled "Send keystroke / hotkey" and runs on the new input engine.
- New app group and Rename group dialogs redesigned in the app's modern modal style: glowing accent icon header, large name field with placeholder, inline red hint for blank or duplicate names (Create / Save stays disabled until the name is valid), quick-pick chips for new app groups (Games, Browsers, Music, Chat, Streaming), Enter to confirm and Esc to cancel. Info, warning, confirm and prompt dialogs across the app now use the same chrome (theme colours, icon tile, close button) instead of the old green glass look.
- Groups page redesigned: header with group count pill, help tip and New group button; larger rounded glass group cards with a color-tinted header, glowing color strip and hover lift; members of every group shown as compact wrapping chips instead of table rows (app chips show the real app icon and a subtle accent equalizer + ring while playing, × on hover) with an Add apps chip, a Browse installed apps… option, and clickable "Used by" knob/encoder pills that open the Mixer; big friendly empty states with Create your first group buttons.
- Overview page redesigned: hero header with the active profile, live device status pills and Preview OSD / Switch profile quick actions; Turn Up and Stream Controller sections with large device photos and accent glow; glass profile cards with an LED-colour strip, a glowing Active pill, hover lift, full detail for the active profile and compact knob/button/key chips for the rest (click any chip to edit it in that profile).
- Settings → Integrations: Discord and Spotify pages redesigned with a connection card (status and Connect / Disconnect), Discord's tester-preview info card with Setup guide and Join WolfDen Discord buttons, and Spotify's Client ID in a collapsible Advanced card.
- Settings: Lighting apps and Connected apps are merged into one Integrations tab. A sidebar lists every service under Lighting and Apps & Services with its icon and a Connected / On / Off / Not set up status, and the selected service shows its settings under a header with a Setup guide button. Home Assistant, OBS Studio, VoiceMeeter, Corsair iCUE and SignalRGB now have step-by-step setup guides that turn the integration on (and save, test or install the plugin) when you click Finish.
- Settings: the General and Profiles pages match the new Devices look, with a hero header, large glass cards, setting rows with hints, a polished About card with the app icon, and side-by-side Discord / coffee community cards.
- Settings → Devices redesigned: a header shows your current setup and connection status, Hardware mode is now four large cards with the active one highlighted, and Turn Up and Stream Controller each get a large card with a device picture, Connected / Not found status, and their port, detect and screen-sleep settings. Real product photos appear automatically once added to Assets/devices.
- Keystroke recorder redesigned: keycap preview and a big Record button now lead the Send keystroke / Hold key options (Turn Up, Stream Controller and multi-action steps), with typing moved to an "Edit as text" fallback. The recorder dialog uses the app's modal style, shows a pulsing recording state, and supports Re-record, Clear, Esc to stop recording, and Save / Cancel.

## [1.4.4] - 2026-10-27

### Added
- Govee lights without LAN support (DreamView G1S Pro / H604C) are driven over Bluetooth from the PC: Screen Sync switches them to their own camera mode, and room effects, Music Reactive, VU Fill, power and the Room Lights knob work without the cloud rate limit.
- Lighting mode button actions (Screen Sync, VU Fill, Music Reactive, Game Mode) with live on/off on N3 keys, plus a new "Lighting" Space template.
- N3 effect and light keys glow while the effect they start is playing or the light they control is on.
- Monitor pickers number screens left to right ("2 · VS32254K") and have an Identify button that shows each screen's number on it.
- Neon icons: rope light, Glide wall light, smart bulb, White Out and RGB sync.

### Fixed
- Issue #29: brightness knobs, Screen Sync and the OSD stay on the same monitor after screens are switched off and on, and two monitors of the same model can be told apart. Re-pick a brightness knob's monitors once to switch it to the new identity.
- A mirrored screen (e.g. a monitor plus an AV receiver) shows once in monitor pickers instead of twice.
- Room effects, Music Reactive, VU Fill and lights coming back on no longer fight Screen Sync for the same lights.
- N3 encoders no longer stall at one step when the target has no audio playing.
- A single-light Govee toggle keeps the light's power state, so room effects stop switching it back on.
- A Govee LAN scan no longer forgets saved lights that didn't answer.
- The N3 stays asleep when live-state keys refresh.
- The welcome screen only shows on fresh installs, not after every update.

### Changed
- Settings tabs sit at the top of the page in a card, matching the OSD page.
- Thinner, softer glow ring on N3 live-state keys.
- A failing OBS connection is logged once instead of every retry.

---

## [1.4.3] - 2026-10-19

### Added
- OBS Studio audio sources as knob and N3 encoder targets, following OBS's own fader scale, with live OBS meters in the Mixer and two-way slider sync. Works with OBS on a second streaming PC.
- OBS On Air light effect (separate animation per state) and an OBS Meter audio-reactive mode; knob lights flash when a replay is saved.
- OBS button actions grouped together: scenes, source mute, stream/record, save replay, replay buffer, virtual camera, record pause, chapter markers, Studio Mode transitions, source show/hide and filter on/off, with names picked from a list.
- OBS scenes Quick Wheel, and N3 keys that show OBS recording, streaming, paused, replay buffer and virtual camera states.

### Fixed
- Volume Range and curve now apply to every knob target (monitor, LED and room brightness, Govee, device groups, Home Assistant, VoiceMeeter, fans).
- OBS connected but couldn't control anything.

### Changed
- The OBS Settings card explains the OBS-side setup, says why a connection failed, and reconnects on its own.

---

## [1.4.2] - 2026-10-14

### Added
- Custom icons on any Quick Wheel item (Material icons, icon packs or your own image); "Open app" slots use the app's own icon.
- Pick and order the items on Media and Profile wheels; device actions (switch, cycle, mute a specific device) and more actions on custom wheels.
- Quick Wheel styling: six presets plus size, transparency, glow, color, ring, center and open-animation options.
- "Mute a specific mic" button action.

### Changed
- OSD page split into OVERLAYS and QUICK WHEELS tabs, with click-to-place pop-ups on a live mini monitor.
- Redesigned icon picker shared by N3 keys and Quick Wheels.
- Slot labels are edited in a dialog with a live preview of the wheel center.

---

## [1.4.0] - 2026-10-08

### Added
- Named app groups that can be shared between knobs, listed on the Groups page.
- Halo Quick Wheel design, Input Device and SignalRGB Effect wheels, and up to 12 items per wheel.
- GPU screen capture with HDR support, edge lighting, adaptive brightness and per-device white balance for Screen Sync.

### Changed
- Redesigned interface: hover-expand sidebar with the profile switcher, compact page headers, consistent controls, searchable pickers with app icons and "?" help tips.
- Mixer cards per knob and N3 encoder; blueprint-style N3 editor with live key previews and a page mini map.
- Smoother input, fewer duplicate lighting frames and lower memory use.

### Fixed
- Segment layouts for Govee wall panels, light bars and rope lights.

---

## [1.3.8] - 2026-10-02

### Added
- VoiceMeeter Basic, Banana and Potato support, including portable and custom installs, with an install-folder picker, automatic reconnect and clear connection status.
- Real app icons on integration cards.

### Fixed
- App-group knobs move every audio session of an app (e.g. Apple Music, Discord), match helper processes by display name, and drop stale process-numbered entries automatically. Mute App Group catches the same sessions.

### Changed
- Settings split into Devices, General, Profiles, Lighting Apps and Connected Apps tabs, one card per integration.

---

## [1.3.7] - 2026-09-19

### Added
- 22 room effects, including Firefly Garden, Sparkler, Black Hole, Lava Lamp, Hyperdrive, Laser Grid, Sunrise and Shimmer.
- Six reworked VU modes (Voice Glow, Mirror EQ, Beat Rain, Bass Bloom, Prism EQ, Gravimeter) with rotary tuning controls.
- Pos+Mute and Blend+Mute light effects that follow the knob's linked VoiceMeeter strip/bus, app group, master, mic or device.

### Fixed
- App-group mute detection for names such as Apple Music; clearing an app group clears stale mute lighting.
- FFT scaling and a spectrum frequency-boundary error; better bass resolution at ~23 updates/s.
- Corsair discovery recursion crash; Govee H61A0 rope-light power-off.

---

## [1.3.5] - 2026-08-29

### Added
- Contextual N3 encoder bindings for Home and each Space, including Space and page cycling, with a redesigned rotation editor.

### Fixed
- N3 Quick Wheel trigger lookup.
- N3 boot artwork is cleared before Amp Up draws, the first page sync retries so all six keys return, and dynamic-state glow no longer leaks onto normal keys.
- VoiceMeeter mute handling and lighting integration behavior.

---

## [1.3.4] - 2026-08-08

### Added
- Pocket Casts desktop controls (open, play/pause, skip back, skip forward).

### Fixed
- Process picker crash when choosing an app for Mute App (#25).
- First-run Turn Up import uses an untouched Default profile instead of creating an extra one (#26).
- Govee power state refreshes when lights are changed outside Amp Up.
- Corsair iCUE solid color for QX fans and LINK cooler lighting.

### Changed
- Settings redesigned into focused tabs with separate integration cards.

---

## [1.3.3] - 2026-08-01

### Fixed
- Fixed a Core Audio deadlock introduced by v1.3.2 endpoint-cache invalidation. Windows audio-device callbacks now return immediately and schedule endpoint disposal through the existing debounced refresh instead of disposing native audio objects while Windows holds its notification lock.
- Prevented the tray mixer UI, Turn Up worker, N3 worker, and audio-session refresh from becoming blocked behind the same Core Audio lock after a device-state notification.

---

## [1.3.2] - 2026-08-01

### Fixed
- Reworked issue #23 recovery so a validated Turn Up COM handle is retained, the last working port gets a fast reconnect attempt, and transient CH343 failures no longer incur the old multi-second retry delay.
- Refreshed cached DDC/CI monitor handles after display power/topology changes, checked native brightness-write failures, and retried per-monitor writes once with fresh handles.
- Stopped absent N3 hardware from being probed and logged every five seconds: Auto mode now retries quietly at low frequency and USB arrival triggers immediate discovery.
- Added live blocked-input-handler diagnostics and default-audio-device change logging for future hardware and Bluetooth troubleshooting.

---

## [1.3.1] - 2026-07-25

### Fixed
- Fixed issue #24: Turn Up and N3 buttons now retain independent output-device assignments across buttons, profiles, and N3 tap/double/hold gestures.

---

## [1.3] - 2026-07-20

### Added
- Added a one-click in-app updater that downloads the matching GitHub release installer, verifies its size and SHA-256 digest, installs it after a normal Windows elevation prompt, and relaunches Amp Up.
- Added live Windows audio-endpoint notifications so newly connected, removed, changed, and default Bluetooth or USB devices refresh without restarting Amp Up.

### Changed
- The tray update banner now starts the in-app update flow instead of opening the GitHub releases page.
- Turn Up and N3 events now use independent ordered input workers so slow actions cannot block hardware reads; high-frequency absolute knob positions are coalesced to the newest value.
- Audio device cycling now uses a fresh Windows device enumerator, while device-dependent views refresh through a short debounce instead of rebuilding unrelated UI.
- Runtime logging now rotates at 1 MB and rate-limits repeated missing-device and refresh failures.
- Tightened resource ownership across Windows audio sessions, tray rows, HTTP integrations, Govee UDP writes, process handles, timers, and animated UI elements.

### Fixed
- Fixed issue #22: Bluetooth and other audio devices connected after startup now remain available to output cycling, selection lists, and device-color lighting.
- Fixed issue #23: prevented stalled controls, multi-second hardware-input latency, and stale knob-event backlogs during slow actions or refresh work.
- Added Turn Up serial read-stall detection and reconnect handling, stopped unnecessary COM scanning in Stream Controller-only mode, and made RGB refresh non-reentrant.
- Preserved temporarily unavailable selected audio devices and disconnected-device color mappings instead of silently discarding them.
- Stopped invalid Spotify refresh credentials from retrying continuously and cleared the stale saved session after the first failed restore.
- Made audio-session refresh non-reentrant and cleaned up stale session wrappers after errors.
- Hardened configuration and profile writes so the last known-good file remains available if replacement fails.

---

## [1.1] - 2026-06-18

### Added
- Added Discord RPC authorization flow, token refresh handling, and persistent Discord auth across profile switches. Discord actions are currently tester-gated: users must DM audio on Discord so they can be added as a friend/tester until official Discord support is available.
- Added direct Discord RPC actions for mute, deafen, explicit voice states, leave voice, and noise suppression.
- Added settings backup and restore.
- Added N3 hardware monitoring tiles for CPU, GPU, RAM, VRAM, temperatures, usage, and fan metrics.
- Added gauge display options for N3 hardware metrics, including max overrides, color-by-value, label overrides, and dimmed tracks.
- Added smooth N3 title auto-scrolling and wraparound behavior for long labels.
- Added state-specific App Status lighting effects for unmuted, muted, not-running, and activity-flash states.
- Added automatic effect colors and 15 room-bright ambient LED effects.

### Changed
- Renamed Global Span lighting to Scenes.
- Replaced the state-effect dropdown with a compact effect chip grid.
- Reworked and polished N3 hardware metric editor layout and options.
- Improved hot-path performance across engines, UI, and I/O.

### Fixed
- Fixed Discord RPC redirect and PKCE verifier handling for tester authorization.
- Fixed App Status sub-effects ignoring the knob dead zone.
- Fixed N3 editor bugs around title scrolling, maximize button bubbling, and clearing icon styling.
- Improved hardware monitoring with VRAM fixes, HWiNFO fallbacks, and fan picker refinements.

---

## [1.0.9.5] - 2026-06-09

### Added
- App Status lighting can now use separate effects for unmuted, muted, and not-running app states, including an explicit Off option.

---

## [1.0.9.3] - 2026-06-05

### Added
- Added direct Discord RPC button actions for toggle mute, toggle deafen, explicit mute/deafen on/off, leave voice, and noise suppression.

### Changed
- Hid Discord RPC credential fields from normal Settings UI for public builds; credentials remain local/env-only for test configurations.

---

## [1.0.9.2] - 2026-06-04

### Added
- Added SignalRGB bridge support for driving Turn Up LEDs through a bundled local SignalRGB plugin.
- Added SignalRGB button/N3 actions for applying effects, cycling effects, blackout, restore, and profile-to-effect/layout sync.
- Added Room Temperature mode with a Kelvin slider and expanded warm-to-cool preset pills.

### Changed
- Tuned warm room-temperature colors to better match Govee-style amber/candle lighting.
- Expanded N3 integration actions and effect/template helpers.

### Fixed
- Improved Govee RGBIC segment handling for wall lights, rope lights, and Flow Plus light bars in Temperature mode.
- Fixed Home Assistant light color actions for stream-controller workflows.

---

## [1.0.4-beta] - 2026-05-17

### Fixed
- Added a Restore Removed action for Govee devices so users can clear the hidden-device list and rescan lights they previously removed.
- Clarified Govee scan status when discovered devices are filtered because they were removed, instead of reporting that as a LAN scan failure.

---

## [1.0.3-beta] - 2026-05-15

### Changed
- Discontinued and removed the experimental macOS alpha due to lack of user interest and the maintenance cost of keeping a separate Core Audio/Avalonia port healthy.
- Updated public documentation to present Amp Up as a Windows 10/11 app.

### Fixed
- Hardened Govee startup power handling so stale saved state does not wake lights unexpectedly.
- Added Turn Up serial stall recovery when the USB serial stream stops delivering data.
- Decoupled Turn Up and N3 hardware input handling from low-level read loops so slow actions cannot block device reads.
- Added sampled hardware-input logging and N3 reconnect attempts after disconnected states.

---

## [1.0.2-beta] - 2026-05-12

### Added
- Added **Dev+Pos** / `DevicePositionFill` lighting mode, combining active default output-device colors with Turn Up knob position fill.

### Fixed
- Fixed position-fill lighting briefly showing 100% on startup when a saved knob position is zero.

---

## [1.0.1-beta] - 2026-05-10

### Changed
- Improved App Group discoverability in the Mixer target picker by showing overflow scrolling and moving App Group to the top of the Apps section.
- Added app-group controls to the Mixer Audio Sessions list so running apps can be added to or removed from knob app groups directly from the session rows.

---

## [1.0.0-beta] — 2026-05-03

This is the big one: Amp Up graduates into a 1.0 beta for Windows with a polished Turn Up mixer experience, native beta support for the TreasLin / VSDinside N3 stream controller, and a serious pass on performance, reliability, lighting, release packaging, and everyday feel.

### 🚀 Added
- **TreasLin / VSDinside N3 stream controller support** — native HID support for the N3 surface, including 6 LCD keys, 3 tap buttons, and 3 rotary buttons with press support.
- **N3 visual designer** — LCD key previews, title/icon/glow styling, pages, Spaces, side buttons, encoder actions, page navigation, and device sleep/wake controls.
- **Stream-controller actions** — page next/previous/home, jump to page, open Space/folder, page cycle, Space cycle, and encoder-friendly action routing.
- **Room lighting control center** — Room Effect, Layout, and Devices tabs with Govee, Corsair iCUE, Turn Up, Music Reactive, VU Fill, Screen Sync, and Game Mode workflows.
- **Corsair iCUE room sync** — room effects can drive Corsair devices alongside Govee and Turn Up lighting.
- **DreamView-style screen sync** — spatial screen color capture with device placement and per-device sync behavior.
- **Unified tray mixer popup** — app volume sliders, live activity bars, output/input switching, app assignment, update banner, and DPI-aware taskbar positioning.
- **Quick Wheel and OSD polish** — profile/device radial switching, configurable OSD monitor/position/durations, and cleaner profile/device notifications.
- **Release packaging** — manual installer packaging, updater prerelease handling, and safer beta distribution defaults.

### ✨ Changed
- **Hardware Mode now defaults to Turn Up** for new users, while still exposing Stream Controller and Both modes when users connect an N3.
- **Active Surface controls the UI more clearly** so users with only a Turn Up mixer see Turn Up-first pages, and N3 controls appear when the stream controller is selected.
- **Start with Windows stays enabled by default** for new installs, with a Settings toggle for users who prefer to launch Amp Up manually.
- **Room actions respect per-device sync toggles** so all-white and room effects do not hit Govee devices that users turned off in the Devices tab.
- **Lighting effects are more complete** with 60+ effects, animated previews, premium palettes, gradient editing, gamma calibration, and hardware hover preview.
- **README and release docs now present N3 as a supported beta device** with a clear setup story and hardware table.

### 🧠 Optimized
- **Reduced idle CPU use** by trimming unnecessary timers, polling, redraws, and audio-session refreshes while the app is idle or minimized.
- **Lowered memory churn** by cleaning up view handlers, audio resources, OSD subscriptions, N3 display work, and device/session references.
- **Improved tray behavior** with smarter popup lifetime management, DPI conversion, and taskbar-edge detection.
- **Improved Govee throughput** with global rate limiting and safer multi-session LAN sync.
- **Improved screen/audio work scheduling** so expensive loops run only when the related feature is active.

### 🛠️ Fixed
- **Program picker no longer crashes** after assigning an app to a button, and assigned program names display correctly.
- **Room tab effects now control Corsair iCUE lights again** when Aura or room effects are selected.
- **All-white lighting no longer affects disabled Govee devices** when their sync toggle is off.
- **Tray popup positioning no longer opens off-screen** on shifted, scaled, or edge-mounted taskbars.
- **Taskbar icon now appears correctly** instead of falling back to the generic WPF icon.
- **Audio source changes are more resilient** with safer audio-device/session refresh and COM cleanup.
- **N3 disconnects are surfaced instead of silently failing**.
- **Corsair callbacks, Govee sync, AudioMixer disposal, OSD subscriptions, and shutdown flow** now fail more gracefully.
- **Bundled font and app manifest issues were cleaned up** for release packaging.

### ⚠️ Beta Notes
- N3 support is new and marked beta while more real-world hardware setups are tested.
- The Windows installer is the supported 1.0 beta artifact.

---

## Earlier Alpha Highlights

### 🎨 v0.9.8
- Animated effect tile previews, Phosphor icon polish, card layout cleanup, and visual hierarchy improvements.

### 🏠 v0.9.7
- Room Effect redesign, Favorites, premium palettes, VU Fill modes, Music Reactive sensitivity, and lighting fixes.

### 🔥 v0.9.6
- Unified Room tab, Corsair controls, Govee menus, global groups, settings footer, and OSD fixes.

### ⚡ v0.9.x
- Tray mixer, audio sessions in Mixer, profile overview, Quick Wheel, DreamView screen sync, and smart automations.

### 🌱 v0.5.x
- Auto-ducking, auto-profile switching, tray quick mixer, app groups, profile import/export, and first major UI polish.

### 💡 v0.4.x
- Audio-reactive RGB, global lighting, response curves, custom sliders, and effect/action picker redesigns.

### 🐣 v0.3.x
- Project renamed from WolfMixer to Amp Up, app icon added, GitHub releases started, and the updater landed.

---

[1.3.3]: https://github.com/audioslayer/ampup/releases/tag/v1.3.3
[1.3.2]: https://github.com/audioslayer/ampup/releases/tag/v1.3.2
[1.3.1]: https://github.com/audioslayer/ampup/releases/tag/v1.3.1
[1.3]: https://github.com/audioslayer/ampup/releases/tag/v1.3
[1.0.3-beta]: https://github.com/audioslayer/ampup/releases/tag/v1.0.3-beta
[1.0.2-beta]: https://github.com/audioslayer/ampup/releases/tag/v1.0.2-beta
[1.0.1-beta]: https://github.com/audioslayer/ampup/releases/tag/v1.0.1-beta
[1.0.0-beta]: https://github.com/audioslayer/ampup/releases/tag/v1.0.0-beta
