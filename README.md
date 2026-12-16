<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

**为每款游戏单独设置 DualSense 和 DualSense Edge。**

Windows 11 x64　·　USB / 蓝牙　·　WinUI 3

**简体中文** · [English](README.en.md)

[**下载最新正式版**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[所有版本与预览版](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases)　·　[使用指南](docs/GUIDE.zh-CN.md)　·　[反馈问题](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="完整面板：左侧查看输入与输出，右侧设置按键映射" width="940">

</div>

## 一款游戏，一个方案

原生支持 DualSense 的游戏保留直连，只识别 Xbox 手柄的游戏切到 XInput。绑定游戏的 `.exe` 后，ControllerHelper 可以在游戏启动时切换，退出后恢复；也可以只在该窗口位于前台时生效。

| 想做什么 | 在哪里设置 |
| :--- | :--- |
| 让游戏直接读取实体手柄 | **直连** 释放手柄并停止映射。临时停用所有方案默认按 `Ctrl + Alt + F12`。 |
| 改键或更换输出协议 | **按键映射** 支持普通按键、长按和组合层。可输出 XInput、DS4、DS5、DSE 或键盘。 |
| 调整瞄准与扳机手感 | **摇杆与扳机** 可调死区、曲线和扳机行程。L2 / R2 可同步或独立设置固定阻力、渐进阻力与脉冲。 |
| 用触控板移动鼠标 | **体感与触控** 可调滑动惯性。再次触碰立即停止滑行。陀螺仪也可映射为鼠标或右摇杆。 |

<table>
<tr><td width="50%"><img src="docs/images/log.png" alt="同一行显示原始输入、映射输出与输出时间"></td><td width="50%"><img src="docs/images/triggers.png" alt="两侧同步自适应扳机"></td></tr>
<tr><td><b>确认改键是否生效</b><br>点左上角日志，对照按下、松开与实际提交时间。它显示软件提交的输出，不代表游戏已接收。</td><td><b>调节两侧扳机</b><br>按游戏分别保存，或用全局设置覆盖。调整后点「应用」生效。</td></tr>
</table>

### 实时预览死区与响应曲线

打开 **完整面板 → 摇杆与扳机**，推摇杆或按扳机，拖动滑块就能对照调整前后的数值。蓝色代表左侧，橙色代表右侧。空心点和竖线表示原始输入，实心点和彩条表示当前方案处理后的值。键盘模式只显示扳机触发状态。

<img src="docs/images/axes.png" alt="左右摇杆的死区、输入与输出点位、响应曲线及 L2 和 R2 行程" width="940">

## 第一次使用

1. 在 [Releases](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest) 下载 **ControllerHelper-…-Setup.exe**，双击安装。完成后从系统托盘打开。运行库已包含在安装包里。
2. 接入手柄，先试直连。需要转换时，在「应用方案」中点「绑定」，选择实际运行游戏的程序，而不是启动器。
3. 选择输出模式，再启动游戏。遇到重复输入时，先检查 Steam Input 或其他映射工具是否也在处理这只手柄。

> [!IMPORTANT]
> 安装器会检查并补装缺失的 **ViGEmBus** 和 **HidHide**，Windows 可能请求管理员确认。ViGEmBus 已[停止维护](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)。DS5 / DSE 需另外确认安装 HIDMaestro 驱动及其受信任证书，并以管理员权限运行。卸载应用会保留设置和独立驱动。请遵守游戏的外设和第三方软件规则。

## 更新与反馈

<img align="right" width="40%" src="docs/images/updates.png" alt="通用设置中的启动选项和全局快捷键">

左下角齿轮打开**软件设置 → 通用**，再点一次返回方案页。这里可以自定义全局快捷键，分别开启开机自启动、静默启动，并设置权限和更新偏好。

**关于** 提供检查更新、更新渠道与自动更新设置、发布记录和反馈入口。启动检查默认开，自动安装默认关。预览渠道同时接收预览版和正式版。超时即停止，每轮最多 3 个请求。

遇到问题时，点「复制环境信息」并粘贴到 [新 Issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)，附上复现步骤和预期结果。调试 ZIP 保存在本机，可能包含按键记录和日志，请先检查再分享。

截图使用模拟数据。安装包不含个人方案或操作记录。

<br clear="right">

## 从源码构建

Windows 11 x64、.NET 10 SDK。使用 PowerShell：

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[打包与测试](docs/GUIDE.zh-CN.md#源码与测试) · [发布渠道约定](docs/RELEASING.md) · [第三方声明](THIRD-PARTY.txt)
