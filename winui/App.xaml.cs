using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--filter-guard")
        {
            if (args.Length != 2 || !int.TryParse(args[1], out int pid) || pid <= 0) return 87;
            try { Takeover.Watch(pid); return 0; }
            catch (Exception e) { Log.Write("手柄恢复失败：" + e.Message); return 1; }
        }
        if (args.Length > 0 && args[0] is "--test" or "--device" or "--loopback" or "--gamebar-test" or "--overclock-test")
        {
            return Tests.Run(args[0]);
        }
        StartUi();
        return Environment.ExitCode;
    }
    static void StartUi()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}

public partial class App : Application
{
    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    internal static string FileInApp(string name) => Path.Combine(AppContext.BaseDirectory, name);
    internal static bool Testing { get; } = Environment.GetCommandLineArgs().Contains("--smoke");

    Mutex? mutex;
    EventWaitHandle? updateRequest;
    bool trayLaunch;
    internal Settings Config = new();
    internal Engine? engine;
    internal Profile Edited => Config.Profiles[index];
    internal Profile? active;
    internal bool Paused, Busy, Manage;
    internal bool PreviewingProfile { get; private set; }
    Profile? radialTarget;
    long radialEpoch;

    internal int index;
    internal QuickFlyout quickView = null!;
    internal Dashboard companion = null!;
    internal Window quickWindow = null!, companionWindow = null!;
    internal TrayCoordinator Coordinator = null!;
    internal OverlayHud? hud;
    internal RadialOverlay? radial;
    Shell? shell;
    DispatcherQueueTimer? timer;
    bool quitting, dirty, dark;
    long nextFocus, nextInfo, saveAt;
    string focused = "", conflict = "", saveError = "";
    internal string Audio = "";
    internal string Recent { get; private set; } = "";
    internal bool RecentIsForeground => Recent != "" && focused == Recent;
    bool lowBatteryNotified;
    Profile? lastHudActive;

    internal Status CurrentStatusSnapshot => engine?.Current ?? (Testing ? Demo : new Status());
    internal string CurrentWarningText
    {
        get
        {
            var s = CurrentStatusSnapshot;
            return saveError != "" ? saveError : s.Warning != "" ? s.Warning : s.Released ? "" : conflict;
        }
    }

    internal void TogglePreviewProfile()
    {
        PreviewingProfile = !PreviewingProfile;
        Apply(true);
        RefreshViews();
        if (PreviewingProfile) NotifyHud($"正在试玩「{Edited.Title}」", $"{ProtocolTheme.OutputFullName(Edited.Mode)} · 收起面板或切游戏自动恢复");
    }

    internal void SetManage(bool value)
    {
        if (!Testing)
        {
            Directory.CreateDirectory(Settings.Folder);
            if (value) File.WriteAllText(Takeover.Preference, "1");
            else File.Delete(Takeover.Preference);
        }
        Manage = value;
        Apply(true); RefreshViews(); companion.BuildEditor();
    }

    void Observe(string path)
    {
        focused = path;
        if (Settings.IsOverlay(path)) return;
        if (path.Length == 0) return;
        string name = Path.GetFileName(path);
        if (name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("ControllerHelper.exe", StringComparison.OrdinalIgnoreCase)) return;
        Recent = path;
    }

    string ThemeFile => Path.Combine(Settings.Folder, "appearance.txt");

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => { Report(e.Exception); };
    }

    static void Report(Exception ex)
    {
        if (Testing) File.WriteAllText(FileInApp("smoke-error.txt"), ex.ToString());
        else Log.Write(ex.ToString());
    }

    internal async Task ShowMessageAsync(XamlRoot? xamlRoot, ElementTheme theme, string title, string message)
    {
        if (Testing) return;
        if (xamlRoot == null) { Shell.MessageBox(Handle(quickWindow), message, title, 48); return; }
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = theme,
            Title = title,
            Content = message,
            CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    internal async Task<bool> ConfirmAsync(XamlRoot? xamlRoot, ElementTheme theme, string heading, string message)
    {
        if (Testing) return true;
        if (xamlRoot == null) return Shell.MessageBox(Handle(quickWindow), message, heading, 0x134) == 6;
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = theme,
            Title = heading,
            Content = message,
            PrimaryButtonText = "确认",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    internal async Task PickGameAsync(Window host, XamlRoot xamlRoot, ElementTheme theme)
    {
        var picker = new GamePicker(Config, Recent) { XamlRoot = xamlRoot, RequestedTheme = theme };
        var result = await picker.ShowAsync();
        string? path = picker.Accepted ? picker.SelectedPath : result switch
        {
            ContentDialogResult.Primary => picker.SelectedPath,
            ContentDialogResult.Secondary => (await new Microsoft.Windows.Storage.Pickers.FileOpenPicker(host.AppWindow.Id) { FileTypeFilter = { ".exe" } }.PickSingleFileAsync())?.Path,
            _ => null
        };
        if (string.IsNullOrEmpty(path)) return;
        Reload(Config.Bind(path));
        Change();
    }

    internal void NotifyHud(string title, string subtitle)
    {
        if (quitting || !General.HudEnabled || hud == null) return;
        var s = CurrentStatusSnapshot;
        hud.Show(title, subtitle, s, Paused);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs();
        string mode = command.Skip(1).FirstOrDefault() ?? "";
        bool restart = mode == "--restart-admin";
        trayLaunch = mode == "--tray" || (restart && command.Contains("--tray"));
        try
        {
            if (mode == "--install-sony")
            {
                if (!VirtualSense.Elevated) { Shell.MessageBox(0, "安装驱动需要管理员权限。", "ControllerHelper", 48); Exit(); return; }
                if (Shell.MessageBox(0, "安装 HIDMaestro 2.4.2 的虚拟手柄驱动和本机受信任签名证书？此操作会更改 Windows 驱动和证书存储，仅虚拟 DS5 需要。", "确认安装驱动", 0x134) == 6)
                {
                    using var ctx = new HIDMaestro.HMContext();
                    ctx.InstallDriver();
                    Shell.MessageBox(0, "驱动已安装。使用虚拟 DS5 时，请在软件设置 → 通用中申请管理员权限。", "ControllerHelper", 64);
                }
                Exit(); return;
            }
            if (mode is "--test" or "--device" or "--loopback" or "--gamebar-test" or "--overclock-test")
            {
                Environment.ExitCode = Tests.Run(mode); Exit(); return;
            }
            if (!Testing)
            {
                if (restart) AwaitPrevious(command);
                LoadGeneral();
                trayLaunch = StartInTray(mode, General.Silent, trayLaunch);
                mutex = new Mutex(true, @"Local\ControllerHelper.Desktop", out bool owner);
                if (!owner)
                {
                    if (!trayLaunch) Shell.MessageBox(0, "已有 ControllerHelper 在运行，请先从托盘退出旧版。", "ControllerHelper", 64);
                    Environment.ExitCode = 32; Exit(); return;
                }
                Paused = (trayLaunch || restart) && command.Contains("--paused");
                try { if (File.Exists(PermissionFile)) AlwaysAdmin = ParsePermission(File.ReadAllText(PermissionFile)); }
                catch (IOException e) { Log.Write(e.Message); }
                bool setup = trayLaunch && command.Contains("--setup-start");
                bool elevated = VirtualSense.Elevated;
                permissionPending = setup && AlwaysAdmin == true && !elevated;
                if (AutoRequest(AlwaysAdmin, elevated, setup) && RequestAdmin(trayLaunch)) return;
                if (!Takeover.Recover()) throw new IOException("无法恢复手柄，请关闭 HidHide 配置器后重试。");
                Manage = File.Exists(Takeover.Preference);
                Config = Settings.Load(Settings.FileName);
                LoadTriggers();
                StartUpdates();
                engine = new(autoStart: false) { RadialMode = General.RadialTrigger };
            }

            dark = RequestedTheme == ApplicationTheme.Dark;
            if (!Testing && File.Exists(ThemeFile)) dark = File.ReadAllText(ThemeFile) == "dark";
            LoadAppearance();

            quickWindow = CreateQuickWindow();
            companionWindow = CreateCompanionWindow();
            Coordinator = new TrayCoordinator(quickWindow, companionWindow)
            {
                IsModalBusy = () => Busy,
                GroupDismissing = () =>
                {
                    quickView.FlushPendingMode();
                    companion.FlushPendingTriggerCommit();
                    if (PreviewingProfile)
                    {
                        PreviewingProfile = false;
                        Apply(true);
                    }
                },
                RouteChanged = route =>
                {
                    companion.ShowRoute(route);
                    quickView.HighlightActiveRoute(route);
                    if (route == CompanionRoute.Log) Tick();
                }
            };
            hud = new OverlayHud(dark, Look.Glass);
            radial = CreateRadialOverlay();

            if (engine != null)
            {
                engine.RadialOpenRequested = epoch => quickWindow.DispatcherQueue.TryEnqueue(() => OpenRadialFromGamepad(epoch));
                engine.RadialCloseRequested = epoch => quickWindow.DispatcherQueue.TryEnqueue(() => radial?.Close(epoch));
                engine.RadialWakeUi = () => quickWindow.DispatcherQueue.TryEnqueue(() => radial?.WakeFromReducer());
                engine.Start();
            }

            SetTheme(dark, false);
            Reload(0);
            if (Testing)
            {
                shell = new(Handle(quickWindow), _ => { });
                RegisterShortcuts();
                await Smoke(); Quit(); return;
            }
            Log.Write("ControllerHelper " + DebugReport.Version + " 启动，管理员=" + VirtualSense.Elevated);
            shell = new(Handle(quickWindow), id => quickWindow.DispatcherQueue.TryEnqueue(() => TrayAction(id)));
            if (!shell.HasTray)
            {
                try { quickWindow.AppWindow.IsShownInSwitchers = true; } catch (NotImplementedException) { }
            }
            RegisterShortcuts();
            timer = quickWindow.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(40);
            timer.Tick += (_, _) => Tick();
            timer.Start();
            try { Windows.Gaming.UI.GameBar.IsInputRedirectedChanged += BarChanged; } catch (Exception) { }
            Observe(Native.Foreground());
            if (restart && command.Contains("--permissions"))
            {
                ShowQuick();
                OpenCompanion(CompanionRoute.SettingsGeneral, toggleIfSame: false);
            }
            else if (!trayLaunch || !shell.HasTray)
            {
                ShowQuick();
            }
            Tick();
            updateRequest = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\ControllerHelper.Update." + Environment.ProcessId);
        }
        catch (Exception ex)
        {
            Report(ex);
            if (!Testing && !trayLaunch) Shell.MessageBox(0, ex.Message, "ControllerHelper", 16);
            Quit(); Environment.ExitCode = 1;
        }
    }

    internal static nint Handle(Window w) => WinRT.Interop.WindowNative.GetWindowHandle(w);

    Window CreateQuickWindow()
    {
        var window = new Window { Title = "ControllerHelper" };
        quickView = new QuickFlyout(this, window);
        window.Content = quickView;
        var appWin = window.AppWindow;
        appWin.SetIcon(Shell.Icon);
        try { appWin.IsShownInSwitchers = false; } catch (NotImplementedException) { }
        var presenter = (OverlappedPresenter)appWin.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        appWin.Closing += (_, e) =>
        {
            if (quitting) return;
            if (shell is { HasTray: false }) { window.DispatcherQueue.TryEnqueue(Quit); return; }
            e.Cancel = true;
            if (!Busy) HideQuick();
        };
        return window;
    }

    Window CreateCompanionWindow()
    {
        var window = new Window { Title = "ControllerHelper · 弹出配置" };
        companion = new Dashboard(this, window);
        window.Content = companion;
        var appWin = window.AppWindow;
        appWin.SetIcon(Shell.Icon);
        try { appWin.IsShownInSwitchers = false; } catch (NotImplementedException) { }
        var presenter = (OverlappedPresenter)appWin.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        appWin.Closing += (_, e) =>
        {
            if (quitting) return;
            e.Cancel = true;
            if (!Busy) Coordinator.CloseCompanion();
        };
        return window;
    }

    RadialOverlay CreateRadialOverlay()
    {
        var r = new RadialOverlay(dark, Look.Glass);
        r.ModeChosen += (epoch, mode) =>
        {
            if (epoch != 0 && radialEpoch != 0 && epoch != radialEpoch) return;
            var target = radialTarget != null && Config.Profiles.Contains(radialTarget) ? radialTarget : active ?? Edited;
            if (Paused) Paused = false;
            target.Mode = mode;
            Change();
            if (companion.Route is CompanionRoute.Mapping or CompanionRoute.Axes or CompanionRoute.Feel or CompanionRoute.KeyboardMapping or CompanionRoute.Profiles)
                companion.BuildEditor();
            NotifyHud($"{target.Title} · {ProtocolTheme.OutputFullName(mode)}",
                mode == OutputMode.Direct ? "原生直连 · 音频与 4 声道触觉护航中" : (Manage ? "HidHide 已接管" : "轮盘切换已生效"));
        };
        r.IntensityChanged += (epoch, val) =>
        {
            if (epoch != 0 && radialEpoch != 0 && epoch != radialEpoch) return;
            var target = radialTarget != null && Config.Profiles.Contains(radialTarget) ? radialTarget : active ?? Edited;
            if (target.Mode == OutputMode.Direct) target.Speaker = val;
            else if (target.Mode != OutputMode.Keyboard) target.Rumble = val;
            Change();
        };
        r.PauseToggled += _ => TogglePause();
        r.MicToggled += epoch =>
        {
            if (epoch != 0 && radialEpoch != 0 && epoch != radialEpoch) return;
            var target = radialTarget != null && Config.Profiles.Contains(radialTarget) ? radialTarget : active ?? Edited;
            target.MuteMic = !target.MuteMic;
            Change();
            NotifyHud(target.MuteMic ? "手柄麦克风已静音" : "手柄麦克风已开启", target.Title);
        };
        r.HidHideToggled += _ =>
        {
            if (Manage)
            {
                SetManage(false);
                NotifyHud("HidHide 全局接管已关闭", "已撤销实体手柄隐藏规则");
                return;
            }
            r.Close();
            ShowQuick();
            OpenCompanion(CompanionRoute.SettingsDrivers, toggleIfSame: false);
            NotifyHud("请在「软件设置 → 驱动」中确认开启", "开启 HidHide 全局接管需要一次确认");
        };
        r.HapticTestRequested += async epoch =>
        {
            if (epoch != 0 && radialEpoch != 0 && epoch != radialEpoch) return;
            var target = radialTarget != null && Config.Profiles.Contains(radialTarget) ? radialTarget : active ?? Edited;
            if (target.Mode == OutputMode.Direct)
            {
                string msg = await Task.Run(AudioGuard.PlayQuadHapticsTest);
                NotifyHud("4 声道触觉测试", msg);
            }
            else if (engine is { Current: { Virtual: true, Raw: not null } } eng && !Paused)
            {
                eng.TestRumble(0x6565);
                NotifyHud($"震动测试 · {target.Rumble}%", "双侧马达 0.35 秒");
            }
        };
        r.Closed += epoch =>
        {
            radialTarget = null;
            radialEpoch = 0;
            engine?.EndRadial(epoch);
            Apply();
        };
        return r;
    }

    void OpenRadialFromGamepad(long epoch)
    {
        if (Busy || radial == null || quitting)
        {
            engine?.RejectRadialOpen(epoch);
            return;
        }
        if (radial.IsOpen)
        {
            radial.Close();
            engine?.RejectRadialOpen(epoch);
            return;
        }

        nint fgHwnd = GetForegroundWindow();
        var s = CurrentStatusSnapshot;
        var target = radialTarget = active ?? Edited;
        radialEpoch = epoch;
        var modes = ProtocolTheme.ModesFor(s.Model, target.Mode);
        bool waiting = !Paused && !s.Released && (s.Raw == null && !s.ProbedConnected);
        int intensity = target.Mode == OutputMode.Direct ? target.Speaker : target.Rumble;

        if (engine != null && !engine.ConfirmRadialOpen(epoch, modes, target.Mode,
            intensity < 0 ? 100 : intensity, target.Mode != OutputMode.Keyboard))
        {
            radialTarget = null;
            radialEpoch = 0;
            return;
        }

        radial.Open(s.Model, target.Mode, target.Title, Paused, waiting, target.MuteMic, Manage, intensity,
            fromGamepad: true, epoch: epoch, reducer: engine?.Radial, foregroundHwnd: fgHwnd);
    }

    internal void ToggleRadialOverlay(bool fromGamepad)
    {
        if (Busy || radial == null) return;
        if (radial.IsOpen)
        {
            radial.Close();
            return;
        }
        var s = CurrentStatusSnapshot;
        var target = radialTarget = active ?? Edited;
        var modes = ProtocolTheme.ModesFor(s.Model, target.Mode);
        bool waiting = !Paused && !s.Released && (s.Raw == null && !s.ProbedConnected);
        int intensity = target.Mode == OutputMode.Direct ? target.Speaker : target.Rumble;
        long epoch = engine?.BeginUiRadial(modes, target.Mode,
            intensity < 0 ? 100 : intensity, target.Mode != OutputMode.Keyboard) ?? 1;
        radialEpoch = epoch;
        radial.Open(s.Model, target.Mode, target.Title, Paused, waiting, target.MuteMic, Manage, intensity,
            fromGamepad: fromGamepad, epoch: epoch, reducer: engine?.Radial, foregroundHwnd: fromGamepad ? GetForegroundWindow() : 0);
    }

    void TrayAction(int id)
    {
        if (Busy && id != 3) return;
        switch (id)
        {
            case 0:
                if (Coordinator.IsPrimaryVisible) HideQuick();
                else if (Environment.TickCount64 - Coordinator.LastDismissedTick > 260) ShowQuick();
                break;
            case 1: ShowQuick(); break;
            case 2:
                ShowQuick();
                OpenCompanion(CompanionRoute.SettingsGeneral, toggleIfSame: false);
                break;
            case 3: TogglePause(); break;
            case 4: Quit(); break;
            case 5:
                ShowQuick();
                OpenCompanion(CompanionRoute.Log, toggleIfSame: false);
                break;
            case 6: ToggleRadialOverlay(fromGamepad: false); break;
        }
    }

    internal void ShowQuick()
    {
        if (Busy) return;
        nextInfo = 0;
        Coordinator.ShowPrimary(activate: true);
        Dashboard.Rise(quickView);
        OfferPermission(quickView, quickWindow);
    }

    internal void OpenCompanion(CompanionRoute route, bool toggleIfSame = true)
    {
        if (Busy) return;
        nextInfo = 0;
        Coordinator.OpenRoute(route, toggleIfSame);
        if (Coordinator.IsCompanionVisible)
        {
            companion.PrepareEditor();
            OfferPermission(companion, companionWindow);
        }
    }

    internal void HideQuick()
    {
        if (shell is { HasTray: false }) return;
        Coordinator.HideAll(recordDismissTime: false);
    }

    internal void Quit()
    {
        if (quitting) return;
        quitting = true;
        quickView?.FlushPendingMode();
        companion?.FlushPendingTriggerCommit();
        updateJob?.Cancel();
        updateRequest?.Dispose(); updateRequest = null;
        SaveAppearance();
        if (!Testing) try { Windows.Gaming.UI.GameBar.IsInputRedirectedChanged -= BarChanged; } catch (Exception) { }
        timer?.Stop(); shell?.Dispose(); engine?.Dispose();
        if (dirty) Save();
        hud?.Dispose();
        radial?.Dispose();
        Coordinator?.Dispose();
        quickView?.Dispose();
        companion?.Dispose();
        companionWindow?.Close(); quickWindow?.Close();
        if (!Testing && mutex != null) Log.Write("ControllerHelper 退出");
        mutex?.Dispose(); Exit();
    }

    internal void SetTheme(bool value, bool save = true)
    {
        dark = value;
        quickView.RequestedTheme = value ? ElementTheme.Dark : ElementTheme.Light;
        companion.RequestedTheme = value ? ElementTheme.Dark : ElementTheme.Light;
        ApplyAppearance(save);
        if (save && companion.Tab == 6) companion.BuildEditor();
        if (save && !Testing) try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(ThemeFile + ".tmp", value ? "dark" : "light");
            File.Move(ThemeFile + ".tmp", ThemeFile, true);
        }
        catch (Exception e) { Log.Write(e.Message); }
    }

    internal void Reload(int i)
    {
        index = i;
        Select(i);
    }

    internal void RenameProfile(string name)
    {
        name = name.Trim();
        if (Edited.Name == name) return;
        if (name.Length > Profile.MaxNameLength || name.Any(char.IsControl)) throw new ArgumentException("方案名称无效");
        Edited.Name = name;
        RefreshViews();
        QueueSave();
    }

    internal void Select(int i)
    {
        if (i < 0 || i >= Config.Profiles.Count) return;
        quickView?.CancelPendingMode();
        companion?.FlushPendingTriggerCommit();
        index = i;
        if (PreviewingProfile) Apply(true);
        quickView?.Sync();
        companion?.Sync();
        if (companion != null && Coordinator?.IsCompanionVisible == true && companion.Route != CompanionRoute.Profiles)
            companion.BuildEditor();
    }

    internal void TogglePause(bool silent = false)
    {
        Paused = !Paused; Apply(true); RefreshViews();
        if (!silent)
        {
            NotifyHud(Paused ? "已暂停所有方案" : $"已恢复 · {ProtocolTheme.OutputFullName((active ?? Edited).Mode)}",
                Paused ? "实体手柄已暂时释放" : (active ?? Edited).Title);
        }
    }

    internal void Mode(OutputMode mode)
    {
        Edited.Mode = mode; Change();
        if (Coordinator.IsCompanionVisible)
        {
            if (mode == OutputMode.Direct && companion.Route is CompanionRoute.Mapping or CompanionRoute.Axes or CompanionRoute.Feel or CompanionRoute.KeyboardMapping)
                Coordinator.CloseCompanion();
            else if (mode == OutputMode.Keyboard && companion.Route is CompanionRoute.Mapping or CompanionRoute.Feel)
                Coordinator.OpenRoute(CompanionRoute.KeyboardMapping, toggleIfSame: false);
            else if (mode != OutputMode.Keyboard && companion.Route == CompanionRoute.KeyboardMapping)
                Coordinator.OpenRoute(CompanionRoute.Mapping, toggleIfSame: false);
            else if (companion.Route != CompanionRoute.Log)
                companion.BuildEditor();
        }
    }

    internal void RefreshViews() { quickView.Sync(); companion.Sync(); }

    void QueueSave()
    {
        dirty = true;
        saveAt = Environment.TickCount64 + 350;
        quickView.SavedStatus.Text = "正在保存…";
        companion.Saved.Text = "正在保存…";
    }

    internal void Change()
    {
        QueueSave(); Apply(true); RefreshViews();
    }

    void Save()
    {
        try
        {
            if (!Testing) Config.Save(Settings.FileName);
            dirty = false; saveError = "";
            quickView.SavedStatus.Text = "已保存";
            companion.Saved.Text = "已保存";
        }
        catch (Exception e)
        {
            quickView.SavedStatus.Text = "未保存";
            companion.Saved.Text = "未保存";
            saveError = "保存失败 · " + e.Message;
            saveAt = Environment.TickCount64 + 3000;
        }
    }

    void BarChanged(object? sender, object? args)
    {
        if (engine != null) engine.GameBarFocused = BarInput();
        Interlocked.Exchange(ref nextFocus, 0);
    }

    static bool BarInput()
    {
        try { return Windows.Gaming.UI.GameBar.IsInputRedirected; }
        catch (Exception) { return false; }
    }

    void Apply(bool force = false)
    {
        if (radial?.IsOpen == true && radialTarget != null && Config.Profiles.Contains(radialTarget))
        {
            if (force && engine != null) engine.Desired = radialTarget.Effective(Manage, Paused, Triggers);
            active = radialTarget;
            return;
        }
        if (PreviewingProfile && !string.IsNullOrEmpty(focused))
        {
            var fgMatch = Config.Match(focused);
            if (fgMatch != Config.Profiles[0] && fgMatch != Edited)
                PreviewingProfile = false;
        }
        var p = PreviewingProfile && Coordinator.IsAnyVisible
            ? Edited
            : Config.Resolve(focused, active, RunningPath);
        if (!force && p == active) return;
        bool switchedAuto = !force && active != null && p != active && !PreviewingProfile;
        if (engine != null) engine.Desired = p.Effective(Manage, Paused, Triggers);
        active = p;
        if (switchedAuto && lastHudActive != p)
        {
            lastHudActive = p;
            NotifyHud($"{p.Title} · {ProtocolTheme.OutputFullName(p.Mode)}",
                p.Mode == OutputMode.Direct ? "原生直连 · 音频与 4 声道触觉护航中" : (Manage ? "自动切换 · HidHide 已接管" : "自动切换方案已生效"));
        }
    }

    static bool RunningPath(string path)
    {
        var ps = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            foreach (var proc in ps) try
            {
                if (string.Equals(Native.ImagePath(proc.Id), path, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
            return false;
        }
        finally { foreach (var proc in ps) proc.Dispose(); }
    }

    static bool Running(string name)
    {
        var procs = Process.GetProcessesByName(name);
        foreach (var proc in procs) proc.Dispose();
        return procs.Length > 0;
    }

    bool infoQuerying;
    async void RefreshDiagnosticsAsync(bool xbox, bool needAudio)
    {
        if (infoQuerying) return;
        infoQuerying = true;
        try
        {
            var (nextConflict, nextAudio) = await Task.Run(() =>
            {
                int count = Native.Count();
                string c = count > (xbox ? 1 : 0) ? "有其他 XInput 手柄，请留意玩家顺序。" :
                    Running("DSX") || Running("DS4Windows") ? "其他映射软件正在运行，可能出现重复输入。" : "";
                string? a = null;
                if (needAudio)
                {
                    try { a = $"XInput 在线设备    {count} / 4\n手柄音频    {AudioGuard.Describe()}"; }
                    catch { a = "无法读取音频设备"; }
                }
                return (c, a);
            });
            conflict = nextConflict;
            if (nextAudio != null) Audio = nextAudio;
        }
        catch (Exception e) { if (!Testing) Log.Write(e.Message); }
        finally { infoQuerying = false; }
    }

    internal void RefreshInfo() => nextInfo = 0;
    (string Model, bool? Bluetooth, bool Released, OutputMode Mode, bool Managed, bool Paused, OutputMode? Requested, bool Warn)? lastReport;

    internal readonly InputEvents Events = new();
    bool logging;
    void UpdateLog(bool visible)
    {
        if (logging != visible)
        {
            logging = visible;
            if (engine != null) engine.ObserveInput = visible ? Events.Push : null;
            if (!visible) Events.Clear(true);
        }
        if (visible) Events.Drain();
    }

    internal void Tick()
    {
        if (!Busy && updateRequest?.WaitOne(0) == true)
        {
            updateRequest.Reset();
            if (autoHandoff)
            {
                Observe(Native.Foreground()); Apply();
                if (!Automatic || !Idle()) { Log.Write("操作已恢复，取消自动更新"); return; }
            }
            if (dirty) Save();
            if (dirty) { Log.Write("未能保存配置，取消更新"); return; }
            if (Paused && EventWaitHandle.TryOpenExisting(@"Local\ControllerHelper.Paused." + Environment.ProcessId, out var ack))
                using (ack) ack.Set();
            Quit();
            return;
        }
        long now = Environment.TickCount64;
        if (themeDue > 0 && now >= themeDue) SaveAppearance();
        if (dirty && now >= saveAt) Save();
        bool opening = engine != null && Interlocked.Read(ref engine.GuideUntil) > now;
        if (now >= Interlocked.Read(ref nextFocus) || opening || engine?.GameBarFocused == true)
        {
            bool due = now >= Interlocked.Read(ref nextFocus);
            if (due) Interlocked.Exchange(ref nextFocus, now + 220);
            string before = focused;
            if (!Testing)
            {
                string path = Native.Foreground();
                bool bar = Settings.IsOverlay(path) || BarInput();
                if (engine != null) engine.GameBarFocused = bar;
                Observe(bar || (opening && (path == "" || Path.GetFileName(path).Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase))) ? "GameBar.exe" : path);
            }
            if (due || before != focused) Apply();
        }

        var s = CurrentStatusSnapshot;
        bool quick = Coordinator.IsPrimaryVisible;
        bool comp = Coordinator.IsCompanionVisible;
        bool wheelOpen = radial?.IsOpen == true;
        bool visible = quick || comp || wheelOpen;

        if (now >= nextInfo)
        {
            if (!Testing && visible) _ = RefreshPalette();
            nextInfo = now + 3000;
            if (!Testing)
            {
                if (engine != null) engine.UseGameBarShortcut = GuideSwitch.SystemEnabled() == false;
                if (visible)
                {
                    bool diagTab = comp && companion.Route == CompanionRoute.SettingsDrivers;
                    if (diagTab) companion.RefreshComponents();
                    RefreshDiagnosticsAsync(s.Xbox, diagTab);
                }
            }
        }

        if (!Testing)
        {
            var current = (s.Model, s.Raw?.BT, s.Released, s.Mode, s.Managed, Paused, active?.Mode, s.Warning.Length > 0);
            if (current != lastReport)
            {
                lastReport = current;
                Log.Write($"设备={s.Model} 连接={(s.Raw == null ? "无" : s.Raw.Value.BT ? "蓝牙" : "USB")} 方案={active?.Mode} 输出={(s.Released ? "直连" : s.Mode == OutputMode.Direct ? "未就绪" : s.Mode.ToString())} 接管={s.Managed} 暂停={Paused} {s.Warning}");
            }
            if (s.Raw is Frame bf && bf.Battery is >= 0 and <= 15 && !bf.Charging)
            {
                if (!lowBatteryNotified)
                {
                    lowBatteryNotified = true;
                    NotifyHud($"{s.Model} 电量低 ({bf.Battery}%)", "请连接 USB 充电");
                }
            }
            else if (s.Raw is Frame bf2 && (bf2.Battery > 25 || bf2.Charging))
            {
                lowBatteryNotified = false;
            }
        }

        string trayState = ProtocolTheme.TrayIconName(s, Paused);
        shell?.SetTrayIcon(trayState);

        string linkInfo = s.Raw is Frame tf
            ? $"{(tf.BT ? "蓝牙" : "USB")}{(tf.Battery >= 0 ? $" · {tf.Battery}%" : "")}"
            : s.Released ? "原生直连" : "等待连接";
        string topTip = string.IsNullOrEmpty(s.Model)
            ? $"ControllerHelper · {(Paused ? "已暂停" : s.Note)}"
            : $"{s.Model} ({linkInfo}) → {(Paused ? "已暂停" : ProtocolTheme.OutputShortName(s.Released ? OutputMode.Direct : s.Mode))}";
        string botTip = $"方案：{(active ?? Edited).Title}{(s.Managed ? " · HidHide 已接管" : "")}";
        shell?.Tip(topTip + "\n" + botTip);

        UpdateLog(comp && companion.Route == CompanionRoute.Log);
        if (!Testing) ScheduleUpdates(now);
        if (!visible) return;
        string alert = CurrentWarningText;
        if (quick) quickView.Render(s, alert);
        if (comp) companion.Render(s, alert);
        if (wheelOpen && radial != null)
        {
            var target = radialTarget ?? active ?? Edited;
            bool waiting = !Paused && !s.Released && (s.Raw == null && !s.ProbedConnected);
            int intensity = target.Mode == OutputMode.Direct ? target.Speaker : target.Rumble;
            radial.SyncState(s.Model, target.Mode, target.Title, Paused, waiting, target.MuteMic, Manage, intensity);
        }
    }
}
