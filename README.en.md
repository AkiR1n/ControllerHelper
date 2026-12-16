<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

**Give each game its own DualSense or DualSense Edge profile.**

Windows 11 x64　·　USB / Bluetooth　·　WinUI 3

[简体中文](README.md) · **English**

[**Download stable**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[All releases and previews](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases)　·　[Report an issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="Live output on the left, button mapping on the right" width="940">

</div>

## One profile per game

Use direct input for games with native DualSense support and XInput for Xbox-only titles. Bind the game's executable to switch profiles when it starts and restore the previous one on exit. Foreground-only activation is also available. The app UI is currently in Simplified Chinese.

| Goal | Control |
| :--- | :--- |
| Let a game use the physical controller | **直连 / Direct** releases the controller and stops mapping. Use `Ctrl + Alt + F12` (customizable) to pause or resume all profiles. |
| Remap buttons | **按键映射 / Mapping** supports single presses, holds and chords. Choose XInput, DS4, DS5, DSE or keyboard output. |
| Tune sticks and triggers | **摇杆与扳机 / Sticks & triggers** adjusts dead zones, response curves and trigger travel. Link L2 and R2 or set constant, progressive or pulsing resistance independently. |
| Move the pointer | **体感与触控 / Motion & touch** adjusts glide after lifting a finger. Touch again to stop. Route motion to the mouse or right stick. |

<table>
<tr><td width="50%"><img src="docs/images/log.png" alt="Input, output and submission time"></td><td width="50%"><img src="docs/images/triggers.png" alt="Linked adaptive triggers"></td></tr>
<tr><td><b>Check your mapping</b><br>Click the log to compare physical input and submitted output. Timestamps show submission, not receipt by the game.</td><td><b>Tune the triggers</b><br>Save per game or override globally. Click Apply to send changes to the controller.</td></tr>
</table>

### Preview dead zones and response curves

Open **完整面板 → 摇杆与扳机 (Full panel → Sticks & triggers)**. Move a stick or squeeze a trigger while adjusting the sliders. Blue represents the left side and orange the right. Rings and vertical marks show raw input. Solid dots and bars show the values after applying the selected profile’s dead zones and curve. Keyboard mode shows trigger thresholds only.

<img src="docs/images/axes.png" alt="Stick dead zones, live input and output, response curves and trigger travel" width="940">

## First run

1. Download **ControllerHelper-…-Setup.exe** from [Releases](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest). Run it and open the app from the system tray. Runtimes are bundled.
2. Connect your controller and try Direct. To switch automatically, click **绑定** and select the actual game executable rather than its launcher.
3. Choose an output mode before starting the game. If inputs register twice, check whether Steam Input or another mapper is also active.

> [!IMPORTANT]
> Setup installs **ViGEmBus** and **HidHide** if missing and may request Windows elevation. ViGEmBus is [retired](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). DS5 and DSE require separate approval to install the HIDMaestro driver and trusted certificate, and administrator privileges to run. Uninstalling the app retains settings and standalone drivers. Follow your game's peripheral and third-party software policies.

## Updates and support

<img align="right" width="40%" src="docs/images/updates.png" alt="Startup options and global shortcuts in General">

Select the gear at the bottom left to open **通用 / General**. Select it again to return to your profile. Customize global shortcuts, launch at sign-in, start silently in the tray, and manage permissions and update preferences here.

Open **关于** (About) for update checks, update channel and automatic update settings, release notes, and support. Startup checks are on by default. Automatic installation is opt-in. Preview includes both prereleases and stable builds. Each round allows at most three requests and stops on timeout.

Click **复制环境信息** to copy an environment summary for a [new issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new). Include steps and expected results. Review any locally exported debug ZIP before sharing: it may include logs and key events.

Screenshots use simulated data. No personal profiles or logs are bundled.

<br clear="right">

## Build from source

On Windows 11 x64 with the .NET 10 SDK, run in PowerShell:

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[Packaging and tests (Chinese)](docs/GUIDE.zh-CN.md) · [Release channels](docs/RELEASING.md) · [Notices](THIRD-PARTY.txt)
