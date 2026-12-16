# 更新日志 · Changelog

## 0.0.5

第一次装，连上 PS5 手柄后，等快捷面板显示「Xbox 已连接」就能进游戏了。默认模拟 Xbox 360 手柄，不用先绑定游戏。游戏本身支持 DualSense 的话，点「直连」就行。

从旧版升级，原来的方案、游戏绑定和 PS 键设置都会保留。0.0.4 的更新入口还在「调试与支持」，升到这版后移到了「关于」。

### 这次改了什么

- 方案能改名了。点完整面板标题旁的铅笔就能改，留空保存会恢复原名。
- 快捷面板只留了 Xbox 和直连两种输出。DS4、DS5、DSE 和键盘移到了完整面板的「其他」里。
- 新方案按 PS 键默认不会弹出任何窗口。需要呼出 Game Bar 的话，可以在「按键映射」里改。
- 现在能分清「手柄已连上电脑」和「Xbox 转换已就绪」了。托盘图标也会跟着手柄和输出模式变化。感谢 [@AkiR1n](https://github.com/ExusiaiSkraCovenant/ControllerHelper/pull/5) 画的新图标。
- 只开快捷面板时不记录按键。完整面板的日志会随窗口高度调整行数，鼠标移上去时，底色和文字之间也留了些空隙。

### 修复

- 部分 Windows 11 电脑打开 Game Bar 后，虚拟 Xbox 手柄会断开。现在这段时间会继续从同一只手柄读取输入。
- 调整了鼠标跟随光效的计算方式，移除了上次崩溃时调用的 WinUI 查询。安装后也会通知 Windows 刷新图标。

### English

On a fresh install, connect your PS5 controller and wait for **Xbox 已连接** in the tray panel. You're ready to play. For games with native DualSense support, choose **直连** (Direct).

Upgrading keeps your profiles, game bindings and PS button settings. In 0.0.4, check for updates under **调试与支持**. In 0.0.5, updates have moved to **关于** (About).

- Click the pencil next to a profile name to rename it. Clear the field and save to restore the original name.
- The quick panel now offers Xbox and Direct. You'll find DS4, DS5, DSE and keyboard output under **其他** in the full panel.
- The PS button no longer opens anything by default in new profiles. You can still assign it to Game Bar.
- The panel shows when Windows sees the controller and when Xbox output is ready. Thanks to [@AkiR1n](https://github.com/ExusiaiSkraCovenant/ControllerHelper/pull/5) for the new tray icons.
- The quick panel alone no longer logs button presses. The full panel log fits the available space.
- Fixed a disconnect when opening Game Bar on some Windows 11 systems. Also changed how the hover effect works after a WinUI crash and added an icon refresh during setup.
