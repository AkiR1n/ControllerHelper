# 更新日志 · Changelog

## 0.0.5

### 接上 PS 手柄就能玩

- 首次使用默认输出 Xbox 360 手柄（XInput）。快捷面板可切换 Xbox 和直连、暂停转换、调节震动和绑定游戏。其他输出模式保留在完整面板的「其他」菜单。
- 实体手柄连接与虚拟输出分开显示。看到「Xbox 已连接」后再启动游戏。转换未就绪时，驱动提示就在输出选项旁边。
- 新方案的 PS / Guide 键默认不呼出任何功能。普通转换默认使用标准权限，安装驱动时 Windows 仍可能请求管理员确认。

### 方案和界面

- 点完整面板标题旁的铅笔可重命名全局或游戏方案。留空保存可恢复默认名称，绑定和按键映射保持不变。
- 新的应用和托盘图标可以区分输入设备、输出模式、暂停和等待状态。感谢 [@AkiR1n 的图标贡献](https://github.com/ExusiaiSkraCovenant/ControllerHelper/pull/5)。
- 设置页独占内容区，按 Alt + ← 或再次点齿轮返回。更新渠道、自动更新和反馈入口集中在「关于」。
- 仅显示快捷面板时停止记录按键。完整面板的日志随窗口高度调整行数，悬停高亮改为带留白的圆角背景。

### 连接与稳定性

- 修复部分 Windows 11 系统打开 Xbox Game Bar 后 XInput 断开的问题。覆盖层接管输入期间，可从同一只实体手柄继续读取报告。
- 调整鼠标跟随光效的控件定位方式，移除一次崩溃涉及的 WinUI 查询路径。安装器会通知 Windows 刷新程序和快捷方式图标。

**升级**　0.0.4 用户可在「软件设置 → 调试与支持」检查更新，也可以直接运行下方安装包。已有方案、绑定和 PS 键选择会保留。0.0.5 预览版用户也可以升级到本次正式版。

### English

- New installations default to Xbox 360 emulation. Connect a DualSense or DualSense Edge and wait for **Xbox 已连接** before starting the game. Standard use no longer prompts for elevation. New profiles leave PS / Guide unassigned.
- Switch between Xbox and Direct in the quick panel. The full panel keeps the other output modes and lets you rename profiles without changing bindings. Clear a name to reset it.
- Physical input and virtual output now have separate indicators. Updated tray icons show the current device and mode. Settings have a dedicated view, with updates and support under About.
- The quick panel alone no longer records button events. The full panel log adapts to the available height and has a padded, rounded hover highlight.
- Fixed XInput disconnects when Xbox Game Bar takes over input on affected Windows 11 systems. Reworked pointer highlighting after a WinUI crash and added icon refresh notifications during setup.

**Upgrading**　Use Check for updates or run the installer. Existing profiles, bindings and PS button preferences are preserved. This stable build supersedes the 0.0.5 previews.
