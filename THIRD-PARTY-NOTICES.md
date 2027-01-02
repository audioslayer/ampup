# Third-party notices

Amp Up uses ideas and formats from these projects. Thank you!

- **[H6098 Bridge](https://github.com/unbvked/H6098-Bridge)**: how a picture is sent to a Govee light over Bluetooth, dot by dot (`Services/GoveeBleProtocol.cs`).
  Copyright (c) 2026 H6098 Bridge contributors
- **[govee-tv-backlight-sync](https://github.com/theoryofchao/govee-tv-backlight-sync)**: letting the strongest color on the screen win (`AmpUp.Core/Engine/VividColor.cs`).
  Copyright (c) 2026 theoryofchao

The two projects above are under the MIT License:

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

---

The Logitech lights are our own code. What the devices understand is documented by the work of
[Solaar](https://github.com/pwr-Solaar/Solaar), [libratbag](https://github.com/libratbag/libratbag) and
[OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB). No code of theirs is included. Logitech and G HUB are
trademarks of Logitech; Amp Up is not affiliated with them.

The commands for the FiiO K13 R2R lights match the documentation in
[fiio-k13-control](https://github.com/SmookeyDev/fiio-k13-control). No code of it is included. FiiO is a trademark
of its owner; Amp Up is not affiliated with it.

The RAM and motherboard lights are our own code. Which commands the chips understand is documented by the work of
[OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB). No code of it is included. T-Force is a trademark of Team Group and
Polychrome of ASRock, Aura of ASUS and Trident Z of G.Skill; Amp Up is not affiliated with them.

They use [PawnIO](https://pawnio.eu), which is not part of Amp Up: the setup guide downloads it from its maker. Amp Up does
include two unchanged modules, `SmbusPIIX4.bin` and `SmbusI801.bin` from [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12),
under the GNU Lesser General Public License 2.1 (see `licenses/PawnIO.Modules-LICENSE.txt`). Its source is at the link.
