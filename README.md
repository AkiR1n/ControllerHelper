<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

我手上只有 PS5 手柄，偏偏有些 PC 游戏只认 Xbox 手柄。写这个工具，就是为了让这些游戏也能用 DualSense 和 DualSense Edge。

Windows 11 x64　·　USB / 蓝牙　·　WinUI 3

**简体中文** · [English](README.en.md) · [0.0.5 更新日志](CHANGELOG.md)

[**下载最新正式版**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[所有版本与预览版](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases)　·　[使用指南](docs/GUIDE.zh-CN.md)　·　[反馈问题](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="完整面板：左侧查看输入与输出，右侧设置按键映射" width="940">

</div>

## 第一次用

<img src="docs/images/compact.png" align="right" width="34%" alt="快捷面板，Xbox 已连接">

装好后，点系统托盘里的手柄图标，打开快捷面板。用 USB 或蓝牙连上手柄，等面板显示 **Xbox 已连接**，就可以进游戏了。默认模拟 Xbox 360 手柄（XInput），不用先建方案。

游戏里如果显示 Xbox 键位，可以按位置对照。

| 游戏提示 | A | B | X | Y |
| --- | --- | --- | --- | --- |
| PS 手柄 | × | ○ | □ | △ |

如果游戏本身就支持 PS 手柄，点 **直连**。按一次跳两格时，先看看 Steam 输入或别的改键软件是不是也在处理这只手柄。

<br clear="right">

## 切换游戏时自动换方案

比如一款游戏要用 Xbox 模式，另一款想保留原生扳机效果。可以把 Xbox 设为全局默认，再点 **绑定游戏**，选中第二款游戏的 `.exe`，把它的输出改成 **直连**。以后启动这款游戏就会自动切换，退出后恢复。

方案名默认是程序文件名。要是列表里全是 `Game.exe` 之类的名字，点完整面板标题旁的铅笔，改成游戏名就好。

## 改键和手感

在 **按键映射** 里点右侧图标改键，也可以设置长按和组合键。**体感与触控** 里可以把触控板当鼠标用，或把陀螺仪映射到右摇杆。需要 DS4、DS5、DSE 或键盘输出时，在完整面板点 **其他**。

<table>
<tr><td width="50%"><img src="docs/images/log.png" alt="同一行显示原始输入、映射输出与输出时间"></td><td width="50%"><img src="docs/images/triggers.png" alt="两侧同步自适应扳机"></td></tr>
<tr><td><b>确认改键是否生效</b><br>点左上角的操作日志，看看按下和松开时分别发出了什么。游戏是否收到输入，还得进游戏确认。</td><td><b>调节两侧扳机</b><br>按游戏分别保存，或用全局设置覆盖。调整后点「应用」生效。</td></tr>
</table>

### 实时预览死区与响应曲线

打开 **完整面板 → 摇杆与扳机**，推摇杆或按扳机，拖动滑块就能对照调整前后的数值。蓝色代表左侧，橙色代表右侧。空心点和竖线表示原始输入，实心点和彩条表示当前方案处理后的值。键盘模式只显示扳机触发状态。

<img src="docs/images/axes.png" alt="左右摇杆的死区、输入与输出点位、响应曲线及 L2 和 R2 行程" width="940">

## 安装与驱动

运行库已包含在安装包中。若能看到手柄型号，但提示「转换未就绪」，请查看输出模式下方的提示和「软件设置 → 设备诊断」。

> [!IMPORTANT]
> 安装器会检查并补装缺失的 **ViGEmBus** 和 **HidHide**，Windows 可能请求管理员确认。ViGEmBus 已[停止维护](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)。DS5 / DSE 需另外确认安装 HIDMaestro 驱动及其受信任证书，并以管理员权限运行。卸载应用会保留设置和独立驱动。请遵守游戏的外设和第三方软件规则。

## 更新与反馈

<img align="right" width="40%" src="docs/images/updates.png" alt="通用设置中的启动选项和全局快捷键">

点左下角的齿轮，在 **通用** 里改快捷键、设置开机自启和静默启动。默认按 `Ctrl + Alt + F12` 暂停或恢复转换。

在 **关于** 里检查更新或切换到预览渠道。默认启动时检查，有新版会提示，自动安装需要自己开启。

[提 Issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new) 时，可以点「复制环境信息」贴到正文里，再写一下在哪个游戏里遇到了什么问题、怎样能重现。调试包可能包含按键记录和日志，公开前请先检查。

截图用的是模拟输入。安装包里没有个人方案或操作记录。

<br clear="right">

## 从源码构建

Windows 11 x64、.NET 10 SDK。使用 PowerShell：

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[打包与测试](docs/GUIDE.zh-CN.md#源码与测试) · [发布渠道约定](docs/RELEASING.md) · [第三方声明](THIRD-PARTY.txt)
