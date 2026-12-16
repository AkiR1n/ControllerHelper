<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

I only had a PS5 controller, and a few PC games I wanted to play only recognized Xbox controllers. I wrote ControllerHelper so I could use my DualSense in those games. It also works with the DualSense Edge.

Windows 11 x64　·　USB / Bluetooth　·　WinUI 3

[简体中文](README.md) · **English** · [What’s new in 0.0.5](CHANGELOG.md#english)

[**Download stable**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[All releases and previews](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases)　·　[Report an issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="Live output on the left, button mapping on the right" width="940">

</div>

## Getting started

<img src="docs/images/compact.png" align="right" width="34%" alt="Quick panel showing Xbox connected">

Open the quick panel from the system tray and connect your controller over USB or Bluetooth. Once you see **Xbox 已连接** (Xbox connected), start the game. A fresh install emulates an Xbox 360 controller through XInput. You can leave the default profile alone.

| In-game prompt | A | B | X | Y |
| --- | --- | --- | --- | --- |
| PS5 button | × | ○ | □ | △ |

For games with native DualSense support, choose **直连** (Direct). If one press moves the cursor twice, check whether Steam Input or another mapper is also active. The app UI is in Simplified Chinese.

<br clear="right">

## Switching profiles when a game starts

Say most of your games need XInput, but one supports adaptive triggers natively. Keep Xbox as your default, click **绑定游戏** (Bind game), select that game's `.exe` and choose **直连**. ControllerHelper switches to Direct when the game starts and back to Xbox when it closes.

If several entries look like `Game.exe`, use the pencil beside the profile title in the full panel to give each one a name.

## Remapping and tuning

In **按键映射** (Mapping), click the output icon to remap a button, hold or chord. Under **体感与触控** (Motion & touch), you can use the touchpad as a mouse or map the gyro to the right stick. DS4, DS5, DSE and keyboard output are under **其他** (Other) in the full panel.

<table>
<tr><td width="50%"><img src="docs/images/log.png" alt="Input, output and submission time"></td><td width="50%"><img src="docs/images/triggers.png" alt="Linked adaptive triggers"></td></tr>
<tr><td><b>Check your mapping</b><br>Click the log to compare physical input and submitted output. Timestamps show submission, not receipt by the game.</td><td><b>Tune the triggers</b><br>Save per game or override globally. Click Apply to send changes to the controller.</td></tr>
</table>

### Preview dead zones and response curves

Open **完整面板 → 摇杆与扳机 (Full panel → Sticks & triggers)**. Move a stick or squeeze a trigger while adjusting the sliders. Blue represents the left side and orange the right. Rings and vertical marks show raw input. Solid dots and bars show the values after applying the selected profile’s dead zones and curve. Keyboard mode shows trigger thresholds only.

<img src="docs/images/axes.png" alt="Stick dead zones, live input and output, response curves and trigger travel" width="940">

## Installation and drivers

Runtimes are bundled. If you see the controller model but output is unavailable, check the warning below the mode selector and open **软件设置 → 设备诊断** (Device diagnostics).

> [!IMPORTANT]
> Setup installs **ViGEmBus** and **HidHide** if missing and may request Windows elevation. ViGEmBus is [retired](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). DS5 and DSE require separate approval to install the HIDMaestro driver and trusted certificate, and administrator privileges to run. Uninstalling the app retains settings and standalone drivers. Follow your game's peripheral and third-party software policies.

## Updates and support

<img align="right" width="40%" src="docs/images/updates.png" alt="Startup options and global shortcuts in General">

Click the gear in the lower left and open **通用** (General) to change shortcuts or start the app at sign-in. The default shortcut to pause and resume is `Ctrl + Alt + F12`.

In **关于** (About), you can check for updates or join the preview channel. The app checks at startup by default and asks before installing unless you enable automatic updates.

When [reporting a bug](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new), use **复制环境信息** to copy your system details. Include the game title and steps to reproduce the issue. Check any diagnostic ZIP before posting it publicly. It may contain logs and button presses.

Screenshots use simulated input. No personal profiles or logs are bundled.

<br clear="right">

## Build from source

On Windows 11 x64 with the .NET 10 SDK, run in PowerShell:

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[Packaging and tests (Chinese)](docs/GUIDE.zh-CN.md) · [Release channels](docs/RELEASING.md) · [Notices](THIRD-PARTY.txt)
