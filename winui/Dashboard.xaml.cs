using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;

namespace ControllerHelper;

public sealed partial class Dashboard : UserControl
{
    readonly App app;
    readonly Window window;
    internal readonly GlassBackdrop backdrop;
    internal readonly DualCircleOrb LiveOrb;
    internal readonly DualCircleOrb FooterOrb;
    readonly Button[] modeOrbButtons = new Button[ProtocolTheme.AllModes.Length];
    readonly Border[] modeOrbDots = new Border[ProtocolTheme.AllModes.Length];
    readonly TextBlock[] modeOrbLabels = new TextBlock[ProtocolTheme.AllModes.Length];
    readonly bool editor = true;

    bool syncing;
    bool preferences;
    bool navigating;
    OutputMode lastVirtualMode = OutputMode.XInput;

    internal bool EditorPending { get; private set; }
    internal void PrepareEditor()
    {
        if (EditorPending) BuildEditor();
    }

    // Tabs mapping:
    // Profile tabs: 0 = 按键映射, 1 = 摇杆与曲线, 2 = 反馈与扩展
    // Settings tabs: 0 -> 7 (通用与快捷键), 1 -> 4 (驱动与接管), 2 -> 6 (外观与关于)
    internal int Tab => preferences
        ? SettingsTabs.Items.IndexOf(SettingsTabs.SelectedItem) switch { 1 => 4, 2 => 6, _ => 7 }
        : Math.Max(0, Tabs.Items.IndexOf(Tabs.SelectedItem));

    internal void Navigate(int tab)
    {
        navigating = true;
        preferences = tab >= 4;
        DeviceScroll.Visibility = preferences ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(Editor, preferences ? 0 : 1);
        Grid.SetColumnSpan(Editor, preferences ? 2 : 1);
        BackToProfile.Visibility = preferences ? Visibility.Visible : Visibility.Collapsed;
        BackToProfile.KeyboardAccelerators[0].IsEnabled = preferences;
        Rename.Visibility = ProfilePath.Visibility = ProfileHeaderTools.Visibility = ProtocolBarHost.Visibility =
            preferences ? Visibility.Collapsed : Visibility.Visible;
        if (preferences)
        {
            PreviewBanner.Visibility = Visibility.Collapsed;
            ProfileIconHost.Visibility = Visibility.Collapsed;
        }
        Tabs.Visibility = preferences || Edited.Mode == OutputMode.Direct ? Visibility.Collapsed : Visibility.Visible;
        SettingsTabs.Visibility = preferences ? Visibility.Visible : Visibility.Collapsed;
        Describe(Preferences, preferences ? "返回方案" : "软件设置");
        Preferences.Style = (Style)Application.Current.Resources[preferences ? "AccentButtonStyle" : "SubtleButtonStyle"];
        if (preferences)
        {
            int settingsIdx = tab switch { 4 => 1, 5 or 6 => 2, _ => 0 };
            SettingsTabs.SelectedItem = SettingsTabs.Items[settingsIdx];
        }
        else
        {
            Tabs.SelectedItem = Tabs.Items[Math.Clamp(tab, 0, Tabs.Items.Count - 1)];
        }
        navigating = false;
        Sync();
        BuildEditor();
    }

    void Heading()
    {
        ProfileTitle.Text = preferences ? "软件设置" : Edited.Title;
        string path = app.index == 0 ? "没有匹配的游戏时使用此方案" : Edited.Exe;
        if (path != ProfilePath.Text)
        {
            ProfilePath.Text = path;
            ToolTipService.SetToolTip(ProfilePath, path);
        }
        if (!preferences)
        {
            var icon = app.index > 0 ? ExeIcon.Get(Edited.Exe, large: true) : null;
            ProfileIconHost.Visibility = Visibility.Visible;
            ProfileIconHost.Background = GlassBackdrop.CardFill(ActualTheme == ElementTheme.Dark, app.Look.Glass);
            ProfileIconHost.Child = icon != null
                ? new Image { Source = icon, Width = 22, Height = 22 }
                : new FontIcon { Glyph = app.index == 0 ? "\uE774" : "\uE7FC", FontSize = 16, Opacity = 0.85 };
        }
    }

    Profile Edited => app.Edited;
    internal Slider? motor;
    internal OperationLog Journal => Activity;
    internal Button QuickButton => Quick;
    internal bool OutputReady { get; private set; }

    internal Dashboard(App owner, Window host)
    {
        app = owner;
        window = host;
        InitializeComponent();

        backdrop = new GlassBackdrop(window, GlassRole.Workbench, true, app.Look.Glass);
        GlassBackdrop.ApplyWindowCorners(App.Handle(window), round: true);

        Activity.Setup();

        // Mount Living Dual-Orb in Left Live Card & Mini Dual-Orb in Footer
        LiveOrb = new DualCircleOrb(OrbSize.Hero);
        LiveOrbHost.Children.Add(LiveOrb);
        LiveOrb.OutputClicked += () =>
        {
            if (app.Paused) app.TogglePause();
            else app.Mode(Edited.Mode == OutputMode.Direct ? lastVirtualMode : OutputMode.Direct);
        };
        LiveOrb.InputClicked += async () =>
        {
            LiveOrb.FireSignalPulse(Edited.Mode != OutputMode.Direct);
            if (Edited.Mode == OutputMode.Direct)
            {
                string msg = await Task.Run(AudioGuard.PlayQuadHapticsTest);
                app.NotifyHud("4 声道触觉测试", msg);
            }
            else if (app.engine is { Current: { Virtual: true, Raw: not null } } eng && !app.Paused)
            {
                eng.TestRumble(0x6565);
                LiveOrb.TriggerRumbleShake(240);
            }
        };
        LiveOrb.ModeScrolled += step =>
        {
            int cur = Array.IndexOf(ProtocolTheme.AllModes, Edited.Mode);
            int next = (Math.Max(0, cur) + step + ProtocolTheme.AllModes.Length) % ProtocolTheme.AllModes.Length;
            SelectModeFromBar(ProtocolTheme.AllModes[next]);
        };

        FooterOrb = new DualCircleOrb(OrbSize.Mini);
        FooterOrbHost.Children.Add(FooterOrb);

        // Build Right-Side 6-Orb Protocol Selector Bar
        for (int i = 0; i < ProtocolTheme.AllModes.Length; i++)
        {
            ProtocolOrbGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var mode = ProtocolTheme.AllModes[i];
            var dot = modeOrbDots[i] = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                VerticalAlignment = VerticalAlignment.Center
            };
            var lbl = modeOrbLabels[i] = new TextBlock
            {
                Text = ProtocolTheme.OutputFullName(mode),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var btn = modeOrbButtons[i] = new Button
            {
                Height = 34,
                MinWidth = 0,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 7,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { dot, lbl }
                }
            };
            Describe(btn, ProtocolTheme.OutputFullName(mode));
            btn.Click += (_, _) => SelectModeFromBar(mode);
            Grid.SetColumn(btn, i);
            ProtocolOrbGrid.Children.Add(btn);
        }

        ProfileMoreMenu.Opening += (_, _) => PopulateProfileMoreMenu();

        LogButton.Click += (_, _) => app.ShowPreview();
        Art.Click += (_, _) => app.ShowPreview();
        RadialBtn.Click += (_, _) => app.ToggleRadialOverlay(fromGamepad: false);
        Quick.Click += (_, _) => app.ShowQuick();
        Retry.Click += (_, _) => { if (app.engine != null) app.engine.Restart = true; app.RefreshInfo(); };
        Quit.Click += (_, _) => app.Quit();
        Theme.Click += async (_, _) => { app.Look.FollowSystem = false; await app.SwitchTheme(RequestedTheme != ElementTheme.Dark); };

        ShieldButton.Click += async (_, _) => await Guard(ToggleHidHideAsync);
        Pause.Click += (_, _) => app.TogglePause();
        PreviewButton.Click += (_, _) => app.TogglePreviewProfile();

        BackToProfile.KeyboardAccelerators[0].IsEnabled = false;
        BackToProfile.Click += (_, _) =>
        {
            if (!preferences || app.Busy) return;
            Navigate(Math.Max(0, Tabs.Items.IndexOf(Tabs.SelectedItem)));
            Tabs.SelectedItem?.Focus(FocusState.Programmatic);
        };

        Preferences.Click += (_, _) =>
        {
            if (app.Busy) return;
            if (preferences) Navigate(Math.Max(0, Tabs.Items.IndexOf(Tabs.SelectedItem)));
            else Navigate(7);
        };

        ConnectLight();
        DeviceScroll.SizeChanged += (_, _) => FitJournal();
        DeviceStack.SizeChanged += (_, _) => FitJournal();

        Tabs.SelectedItem = Tabs.Items[0];
        Tabs.SelectionChanged += (_, _) => { if (!navigating && !preferences) BuildEditor(); };
        SettingsTabs.SelectionChanged += (_, _) => { if (!navigating && preferences) BuildEditor(); };
        Loaded += (_, _) => Rise(Root);

        void FitStatus()
        {
            double side = Math.Max(Tools.ActualWidth, FooterActions.ActualWidth) + 8;
            StatusGroup.MaxWidth = Math.Max(0, FooterRow.ActualWidth - 2 * side);
        }
        FooterRow.SizeChanged += (_, _) => FitStatus();
        FooterActions.SizeChanged += (_, _) => FitStatus();
        Tools.SizeChanged += (_, _) => FitStatus();

        Lifetime.SelectionChanged += (_, _) =>
        {
            if (!syncing && app.index > 0 && Lifetime.SelectedIndex >= 0)
            {
                Edited.WhileRunning = Lifetime.SelectedIndex == 1;
                app.Change();
            }
        };
        Auto.Toggled += (_, _) =>
        {
            if (!syncing && app.Config.Auto != Auto.IsOn)
            {
                app.Config.Auto = Auto.IsOn;
                app.Change();
            }
        };
        Rename.Click += async (_, _) => await Guard(RenameCurrent);
        Bind.Click += async (_, _) => await Guard(Pick);
        RecentApp.Click += async (_, _) => await Guard(async () =>
        {
            if (!string.IsNullOrEmpty(app.Recent) &&
                !app.Config.Profiles.Any(p => p.Exe.Equals(app.Recent, StringComparison.OrdinalIgnoreCase)))
            {
                int idx = app.Config.Bind(app.Recent);
                app.Reload(idx);
                app.Change();
                app.NotifyHud($"已绑定「{app.Config.Profiles[idx].Title}」", "已启用 Xbox 360 自动切换");
                return;
            }
            await Pick();
        });
        Reset.Click += async (_, _) => await Guard(ResetCurrentProfileAsync);
        Import.Click += async (_, _) => await Guard(ImportAllAsync);
        Export.Click += async (_, _) => await Guard(ExportAllAsync);
    }

    void SelectModeFromBar(OutputMode mode)
    {
        if (app.Paused) app.TogglePause();
        if (mode != OutputMode.Direct) lastVirtualMode = mode;
        app.Mode(mode);
        LiveOrb.FireSignalPulse(mode != OutputMode.Direct);
    }

    void PopulateProfileMoreMenu()
    {
        ProfileMoreMenu.Items.Clear();

        if (app.Config.Profiles.Count > 1)
        {
            var copySub = new MenuFlyoutSubItem { Text = "从其他方案复制参数", Icon = new FontIcon { Glyph = "\uE8C8" } };
            for (int i = 0; i < app.Config.Profiles.Count; i++)
            {
                if (i == app.index) continue;
                int srcIdx = i;
                var src = app.Config.Profiles[i];
                var item = new MenuFlyoutItem { Text = $"{src.Title} ({ProtocolTheme.OutputShortName(src.Mode)})" };
                item.Click += async (_, _) => await Guard(async () =>
                {
                    if (!await Confirm("复制参数", $"将「{src.Title}」的映射、摇杆、反馈与输出模式复制到「{Edited.Title}」？")) return;
                    app.Config.Profiles[app.index] = Edited.WithParametersFrom(src);
                    app.Reload(app.index);
                    app.Change();
                });
                copySub.Items.Add(item);
            }
            ProfileMoreMenu.Items.Add(copySub);
        }

        var exportOne = new MenuFlyoutItem { Text = "导出当前单个方案…", Icon = new FontIcon { Glyph = "\uEDE1" } };
        exportOne.Click += async (_, _) => await Guard(async () =>
        {
            var picker = new FileSavePicker(window.AppWindow.Id) { SuggestedFileName = Edited.Title };
            picker.FileTypeChoices.Add("单方案配置", new[] { ".json" });
            var file = await picker.PickSaveFileAsync();
            if (file != null) File.WriteAllText(file.Path, Edited.ToSingleJson());
        });
        ProfileMoreMenu.Items.Add(exportOne);

        var importOne = new MenuFlyoutItem { Text = "导入单方案覆盖当前…", Icon = new FontIcon { Glyph = "\uE8B5" } };
        importOne.Click += async (_, _) => await Guard(async () =>
        {
            var file = await Open(".json");
            if (file == null) return;
            var loaded = Profile.FromSingleJson(File.ReadAllText(file));
            if (!await Confirm("覆盖当前方案参数", $"用导入的参数覆盖「{Edited.Title}」的映射、摇杆与反馈设置？（保留应用绑定）")) return;
            app.Config.Profiles[app.index] = Edited.WithParametersFrom(loaded);
            app.Reload(app.index);
            app.Change();
        });
        ProfileMoreMenu.Items.Add(importOne);

        if (app.index > 0)
        {
            ProfileMoreMenu.Items.Add(new MenuFlyoutSeparator());
            var unbind = new MenuFlyoutItem { Text = "解除游戏绑定", Icon = new FontIcon { Glyph = "\uE74D" } };
            unbind.Click += async (_, _) => await Guard(async () =>
            {
                if (app.index == 0 || !await Confirm("解除绑定", "删除 " + Edited.Title + " 的应用方案？")) return;
                app.Config.Profiles.RemoveAt(app.index);
                app.Reload(0);
                app.Change();
            });
            ProfileMoreMenu.Items.Add(unbind);
        }
    }

    async Task ResetCurrentProfileAsync()
    {
        if (!await Confirm("恢复默认", "保留名称、输出模式和绑定，恢复当前方案的所有参数？")) return;
        app.Config.Profiles[app.index] = new() { Exe = Edited.Exe, Name = Edited.Name, Mode = Edited.Mode, WhileRunning = Edited.WhileRunning };
        app.Reload(app.index);
        app.Change();
    }

    async Task ImportAllAsync()
    {
        var file = await Open(".json");
        if (file == null) return;
        var imported = Settings.Load(file);
        if (!await Confirm("替换所有方案", "导入可能启用键盘、鼠标、反馈及音频控制。导入后会暂停，恢复后生效。")) return;
        app.Config = imported;
        app.Paused = true;
        app.Reload(0);
        app.Change();
    }

    async Task ExportAllAsync()
    {
        var picker = new FileSavePicker(window.AppWindow.Id) { SuggestedFileName = "ControllerHelper" };
        picker.FileTypeChoices.Add("配置文件", new[] { ".json" });
        var file = await picker.PickSaveFileAsync();
        if (file != null) app.Config.Save(file.Path);
    }

    async Task ToggleHidHideAsync()
    {
        if (!app.Manage && !App.Testing)
        {
            if (!Takeover.Available())
            {
                await app.ShowMessageAsync(XamlRoot, RequestedTheme, "需要 HidHide 驱动",
                    "请先在「软件设置 → 驱动与接管」安装官方 HidHide，关闭其配置器并确认没有开启反向名单。");
                return;
            }
            if (!await Confirm("开启全局接管", "允许 ControllerHelper 调整 HidHide 规则，隐藏当前实体手柄并允许本程序访问？已有白名单程序仍可访问。已连接的游戏可能需要重启。"))
                return;
        }
        app.SetManage(!app.Manage);
    }

    static readonly Windows.UI.ViewManagement.UISettings UiSettings = new();
    internal static void Rise(FrameworkElement view)
    {
        if (!view.IsLoaded || !UiSettings.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(view);
        var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(0, .32f); anim.InsertKeyFrame(1, 1);
        anim.Duration = TimeSpan.FromMilliseconds(170);
        visual.StartAnimation("Opacity", anim);
        var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(0, 7, 0)); slide.InsertKeyFrame(1, Vector3.Zero);
        slide.Duration = TimeSpan.FromMilliseconds(190);
        ElementCompositionPreview.SetIsTranslationEnabled(view, true);
        visual.StartAnimation("Translation", slide);
    }

    async Task Guard(Func<Task> action)
    {
        if (app.Busy) return;
        app.Busy = true;
        app.quickView.IsEnabled = false;
        try { await action(); }
        catch (Exception e) { await app.ShowMessageAsync(XamlRoot, RequestedTheme, "操作未完成", e.Message); }
        finally { app.quickView.IsEnabled = true; app.Busy = false; }
    }

    internal FileOpenPicker CreatePicker(params string[] extensions)
    {
        var picker = new FileOpenPicker(window.AppWindow.Id);
        foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
        return picker;
    }
    async Task<string?> Open(params string[] extensions) =>
        (await CreatePicker(extensions).PickSingleFileAsync())?.Path;

    async Task<bool> Confirm(string heading, string message) =>
        await app.ConfirmAsync(XamlRoot, RequestedTheme, heading, message);

    internal ContentDialog RenameDialog(out TextBox input)
    {
        var field = input = new TextBox
        {
            Header = "方案名称",
            Text = Edited.Name,
            PlaceholderText = Edited.DefaultTitle,
            MaxLength = Profile.MaxNameLength,
            AcceptsReturn = false
        };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(field);
        Hint(content, "留空恢复为「" + Edited.DefaultTitle + "」。");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = RequestedTheme,
            Title = "重命名方案",
            Content = content,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) => { field.Focus(FocusState.Programmatic); field.SelectAll(); };
        return dialog;
    }

    async Task RenameCurrent()
    {
        var dialog = RenameDialog(out var field);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) app.RenameProfile(field.Text);
    }

    async Task Pick() => await app.PickGameAsync(window, XamlRoot, RequestedTheme);

    internal void LoadProfiles(string[] titles) => RebuildProfileSidebar();

    void RebuildProfileSidebar()
    {
        ProfileList.Children.Clear();
        bool isDark = ActualTheme == ElementTheme.Dark;
        for (int i = 0; i < app.Config.Profiles.Count; i++)
        {
            int idx = i;
            var p = app.Config.Profiles[i];
            bool selected = idx == app.index;
            bool isLive = p == app.active;
            var modeColor = ProtocolTheme.OutputColor(p.Mode, app.engine?.Current.Model, false, false);

            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left active live indicator bar
            var liveBar = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(isLive ? modeColor : Microsoft.UI.Colors.Transparent)
            };

            // App Icon
            var iconImg = idx > 0 ? ExeIcon.Get(p.Exe, large: false) : null;
            FrameworkElement iconEl = iconImg != null
                ? new Image { Source = iconImg, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }
                : new FontIcon { Glyph = idx == 0 ? "\uE774" : "\uE7FC", FontSize = 14, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center };

            var title = new TextBlock
            {
                Text = p.Title,
                FontSize = 12.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            // Right protocol orb dot + short label
            var dot = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center,
                Background = p.Mode == OutputMode.Direct
                    ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
                    : new SolidColorBrush(modeColor),
                BorderBrush = new SolidColorBrush(modeColor),
                BorderThickness = new Thickness(p.Mode == OutputMode.Direct ? 2 : 0)
            };
            var tag = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { dot, new TextBlock { Text = ProtocolTheme.OutputShortName(p.Mode), FontSize = 11, Opacity = 0.72, VerticalAlignment = VerticalAlignment.Center } }
            };

            row.Children.Add(liveBar);
            Grid.SetColumn(iconEl, 1); row.Children.Add(iconEl);
            Grid.SetColumn(title, 2); row.Children.Add(title);
            Grid.SetColumn(tag, 3); row.Children.Add(tag);

            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(6, 6, 8, 6),
                MinHeight = 34,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Background = selected
                    ? new SolidColorBrush(isDark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderBrush = selected
                    ? new SolidColorBrush(ProtocolTheme.WithAlpha(modeColor, 140))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Content = row
            };
            ToolTipService.SetToolTip(btn, idx == 0 ? "全局默认方案" : $"{p.Title}\n{p.Exe}{(isLive ? "\n（当前生效）" : "")}");
            btn.Click += (_, _) => app.Select(idx);
            ProfileList.Children.Add(btn);
        }
    }

    internal void Sync()
    {
        syncing = true;
        var p = Edited;
        if (p.Mode != OutputMode.Direct) lastVirtualMode = p.Mode;
        Auto.IsOn = app.Config.Auto;
        if (motor != null) motor.Value = p.Rumble;
        Heading();
        Lifetime.Visibility = !preferences && app.index > 0 ? Visibility.Visible : Visibility.Collapsed;
        Lifetime.SelectedIndex = (p.WhileRunning ?? app.Config.KeepRunning) ? 1 : 0;
        Pause.Content = app.Paused ? "恢复" : "暂停";
        Tabs.Visibility = !preferences && p.Mode != OutputMode.Direct ? Visibility.Visible : Visibility.Collapsed;

        // Update 6-orb protocol bar for Edited profile
        bool isDark = ActualTheme == ElementTheme.Dark;
        string model = app.engine?.Current.Model ?? "";
        for (int i = 0; i < ProtocolTheme.AllModes.Length; i++)
        {
            var m = ProtocolTheme.AllModes[i];
            bool selected = p.Mode == m;
            var c = m == OutputMode.Direct ? ProtocolTheme.InputColor(model, false, false) : ProtocolTheme.OutputColor(m, model, false, false);
            var dot = modeOrbDots[i];
            if (m == OutputMode.Direct)
            {
                dot.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                dot.BorderBrush = new SolidColorBrush(c);
                dot.BorderThickness = new Thickness(2.5);
            }
            else
            {
                dot.Background = new SolidColorBrush(c);
                dot.BorderThickness = new Thickness(0);
            }
            modeOrbButtons[i].Background = selected
                ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, isDark ? (byte)56 : (byte)42))
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            modeOrbButtons[i].BorderBrush = selected
                ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, 180))
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            modeOrbLabels[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            modeOrbLabels[i].Opacity = selected ? 1.0 : 0.78;
        }
        ProtocolDock.Background = GlassBackdrop.CardFill(isDark, app.Look.Glass);
        ProtocolDock.BorderBrush = GlassBackdrop.SpecularBorder(isDark);

        // Just-in-time guidance for DS5 / DSE if not elevated
        if (!preferences && p.Mode is OutputMode.DS5 or OutputMode.DSE && !VirtualSense.Elevated)
        {
            ModeGuidance.Severity = InfoBarSeverity.Warning;
            ModeGuidance.Message = $"{p.ModeName} 虚拟手柄需要管理员权限与 HIDMaestro 驱动。";
            var act = new Button { Content = "去安装 / 申请管理员", Padding = new Thickness(10, 4, 10, 4) };
            act.Click += (_, _) => Navigate(4);
            ModeGuidance.ActionButton = act;
            ModeGuidance.IsOpen = true;
            ModeGuidance.Visibility = Visibility.Visible;
        }
        else
        {
            ModeGuidance.IsOpen = false;
            ModeGuidance.Visibility = Visibility.Collapsed;
        }

        // Preview / Non-active editing banner
        bool editingOther = !preferences && app.active != null && Edited != app.active;
        bool previewing = !preferences && app.PreviewingProfile;
        if (previewing)
        {
            PreviewBanner.Visibility = Visibility.Visible;
            PreviewBanner.Background = new SolidColorBrush(Color.FromArgb(isDark ? (byte)54 : (byte)40, 22, 175, 87));
            PreviewBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 22, 175, 87));
            PreviewText.Text = $"正在临时试玩「{Edited.Title}」（收起窗口或切换游戏后自动恢复自动切换）";
            PreviewButton.Content = "停止试玩";
        }
        else if (editingOther)
        {
            PreviewBanner.Visibility = Visibility.Visible;
            PreviewBanner.Background = new SolidColorBrush(Color.FromArgb(isDark ? (byte)48 : (byte)36, 239, 146, 17));
            PreviewBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 239, 146, 17));
            PreviewText.Text = $"正在编辑「{Edited.Title}」（当前生效：{app.active!.Title}）";
            PreviewButton.Content = "临时试玩此方案";
        }
        else
        {
            PreviewBanner.Visibility = Visibility.Collapsed;
        }

        RebuildProfileSidebar();
        syncing = false;
    }

    void FitJournal()
    {
        if (DeviceScroll.ActualHeight <= 0 || DeviceStack.DesiredSize.Height <= 0 || preferences) return;
        double space = DeviceScroll.ActualHeight - DeviceStack.DesiredSize.Height + Activity.RowsHeight;
        Activity.Fit(Math.Clamp((int)((space - 4) / OperationLog.RowHeight), 2, 5), app.Events);
    }

    string? lastFocus, lastState;
    string footerState = "", footerProfile = "";
    int lastPressedBits;
    (Color In, Color Out, bool Dark, bool Muted, bool HasPhoto)? lastBloomKey;

    internal void Render(Status s, string warning)
    {
        bool isDark = ActualTheme == ElementTheme.Dark;
        if (!preferences) Activity.Render(app.Events, s);
        AxisView?.Render(s.Released || app.Paused ? null : s.Raw);

        // Live button press highlight on mapping tiles
        int bits = !app.Paused && !s.Released && s.Raw is Frame rf ? rf.Bits : 0;
        if (bits != lastPressedBits)
        {
            lastPressedBits = bits;
            HighlightPressedSources(bits);
            if (bits != 0) LiveOrb.FireSignalPulse(!s.Released && s.Mode != OutputMode.Direct);
        }

        // Update Live Dual-Orb & Ambient Chromatic Bloom
        LiveOrb.Update(s, app.Paused, isDark);
        FooterOrb.Update(s, app.Paused, isDark);

        bool waiting = !app.Paused && !s.Released && (s.Raw == null || s.Mode == OutputMode.Direct);
        var inColor = ProtocolTheme.InputColor(s.Model, app.Paused, waiting);
        var outColor = ProtocolTheme.OutputColor(s.Released ? OutputMode.Direct : s.Mode, s.Model, app.Paused, waiting);
        var bloomKey = (inColor, outColor, isDark, app.Paused || waiting, app.BackgroundPhoto != null);
        if (lastBloomKey != bloomKey)
        {
            lastBloomKey = bloomKey;
            BloomLayer.Background = app.BackgroundPhoto == null
                ? GlassBackdrop.AmbientBloom(inColor, outColor, isDark, app.Paused || waiting)
                : null;
        }

        Model.Text = app.Paused ? "已暂停" : s.Released ? (string.IsNullOrEmpty(s.Model) ? "原生直连" : s.Model) : s.Model == "" ? "等待手柄" : s.Model;
        string current = app.Paused ? "已暂停" : s.Released ? "原生直连" : s.Raw == null ? "未连接" :
            s.Mode == OutputMode.Direct ? "转换未就绪" : s.Note;

        OutputReady = !app.Paused && !s.Released && s.Raw != null && s.Mode != OutputMode.Direct && s.Note != "键盘 · 等待前台";
        if (current != lastState)
        {
            lastState = current;
            State.Text = current == "XInput · 已连接" ? "Xbox 已连接" : current;
            State.Foreground = new SolidColorBrush(ProtocolTheme.OutputTextColor(s.Released ? OutputMode.Direct : s.Mode, s.Model, app.Paused, waiting, isDark));
            ToolTipService.SetToolTip(State, current);
        }

        ShieldText.Text = !app.Manage ? "未隐藏" : s.Released ? "已释放" : s.Managed ? "HidHide 已隐藏" : "等待接管";
        ShieldButton.BorderBrush = app.Manage && s.Managed
            ? new SolidColorBrush(ProtocolTheme.WithAlpha(ProtocolTheme.DS5, 165))
            : GlassBackdrop.SpecularBorder(isDark);

        if (managedState != null) managedState.Text = !app.Manage ? "已关闭" : s.Released ? "已释放   ·   " + current :
            s.Mode == OutputMode.Keyboard ? "键盘模式   ·   不隐藏实体手柄" : s.Managed ? "已接管   ·   " + s.Mode : s.Raw == null ? s.Note : s.Warning == "" ? "等待接管" : "未接管   ·   " + s.Warning;

        string profile = app.active?.Title ?? "全局默认";
        if (current != footerState || profile != footerProfile)
        {
            footerState = current;
            footerProfile = profile;
            Active.Text = current + " · " + profile;
            ToolTipService.SetToolTip(Active, current + " · " + profile);
            RebuildProfileSidebar();
        }

        bool unboundRecent = !string.IsNullOrEmpty(app.Recent) &&
            !app.Config.Profiles.Any(p => p.Exe.Equals(app.Recent, StringComparison.OrdinalIgnoreCase));
        string focus = app.Recent == "" ? "选择正在运行的应用" :
            (unboundRecent ? "一键绑定   " : app.RecentIsForeground ? "前台   " : "最近前台   ") + Path.GetFileName(app.Recent);
        if (focus != lastFocus)
        {
            lastFocus = FocusText.Text = focus;
            ToolTipService.SetToolTip(RecentApp, app.Recent == "" ? "查看运行中的程序" : app.Recent);
        }

        bool waitingRaw = s.Raw == null && !s.Released && !app.Paused;
        bool problem = warning != "" || (waitingRaw && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…"));
        string message = warning != "" ? warning : waitingRaw && problem ? s.Note :
            app.index > 0 && !app.Config.Auto ? "自动切换已关闭，当前使用全局方案。" : "";
        if (Notice.Message != message) Notice.Message = message;
        Notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        Notice.IsOpen = message != "";
        Notice.Visibility = message != "" ? Visibility.Visible : Visibility.Collapsed;

        if (!app.Paused && !s.Released && s.Raw is Frame f)
        {
            Connection.Text = (f.BT ? "蓝牙" : "USB") + (s.Rate > 0 ? " · " + s.Rate + " Hz" : "") +
                (f.Battery >= 0 ? " · " + (f.Charging ? "⚡" : "") + f.Battery + "%" : "");
            if (Tab == 4 && readings != null)
            {
                var o = s.Mapped;
                readings.Text = $"原始摇杆   {f.LX}, {f.LY}   /   {f.RX}, {f.RY}\n陀螺仪   {f.Pitch}, {f.Yaw}\n映射摇杆   {o.LX}, {o.LY}   /   {o.RX}, {o.RY}\n按键   0x{o.Buttons:X4}      LT / RT   {o.LT} / {o.RT}";
            }
        }
        else if (s.Released && s.ProbedConnected)
        {
            Connection.Text = (s.ProbedBluetooth ? "蓝牙" : "USB") + " · 由游戏直接读取手柄";
            if (readings != null) readings.Text = "已停止采集";
        }
        else
        {
            Connection.Text = app.Paused ? "恢复后继续转换" : s.Released ? "由游戏直接读取手柄" : "通过 USB 或蓝牙连接";
            if (readings != null) readings.Text = s.Released ? "已停止采集" : "等待输入";
        }
        if (diag != null) diag.Text = $"{app.Audio}\n实体手柄    {s.Note}\n当前方案    {s.Name}\n{s.Warning}".Trim();
    }

    internal void Dispose() => backdrop.Dispose();
}
