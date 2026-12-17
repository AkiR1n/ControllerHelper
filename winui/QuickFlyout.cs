using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace ControllerHelper;

// Primary Tray-First UI (392x552): the single main surface of ControllerHelper.
// Scroll the Output Orb (with top-to-bottom / bottom-to-top vertical color-gradient wipe)
// or click the right vertical rail to switch modes; mode-specific settings sit directly below;
// Button Mapping, Per-Game Profiles, Advanced Feel, Settings, and Logs pop out in the Companion panel.
internal sealed class QuickFlyout : UserControl
{
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly Profile DefaultProfileRef = new();

    readonly App app;
    readonly Window window;
    readonly GlassBackdrop backdrop;
    readonly Border shellBorder;
    readonly Border bloomLayer;
    readonly Grid rootGrid;

    // Row 1: Header
    readonly Button profileButton;
    readonly ProtocolSwatch profileSwatch;
    readonly TextBlock profileNameText;
    readonly TextBlock profileAutoTag;
    internal readonly ToggleButton PinButton;
    readonly Button pauseButton;
    readonly FontIcon pauseIcon;
    readonly Button hideButton;

    // Row 2: Hero Living Dual-Orb + Vertical Protocol Rail
    internal readonly DualCircleOrb Orb;
    readonly StackPanel railPanel;
    OutputMode[] activeModes = [];
    Button[] railButtons = [];
    Border[] railRings = [];
    ProtocolSwatch[] railSwatches = [];

    // Row 3: Readout + Preview/Hint
    readonly TextBlock readoutIn;
    readonly TextBlock readoutOut;
    readonly TextBlock readoutHint;
    readonly Button inlinePreviewBtn;

    // Row 4: Telemetry & HidHide Strip
    readonly Border hwPill;
    readonly TextBlock hwText;
    readonly Button shieldPill;
    readonly FontIcon shieldGlyph;
    readonly TextBlock shieldText;

    // Contextual Banners
    readonly Border bindBanner;
    readonly TextBlock bindGameName;
    readonly Button quickBindButton;
    internal readonly InfoBar Notice;

    // Row 5: Mode-Adaptive Inline Settings Cards
    readonly Border virtualCard;
    internal readonly PageSlider RumbleSlider;
    readonly TextBlock rumbleVal;
    readonly Button rumbleTestBtn;
    readonly PageSlider virtualSpeakerSlider;
    readonly TextBlock virtualSpeakerVal;
    readonly Button virtualMicBtn;
    readonly ToggleSwitch touchMouseToggle;
    readonly Button inertiaLinkBtn;
    internal readonly Button MappingPopoutBtn;
    readonly TextBlock mappingBtnText;
    internal readonly Button FeelPopoutBtn;

    readonly Border directCard;
    readonly Button ch4StatusBtn;
    readonly Border ch4Dot;
    readonly TextBlock ch4Text;
    readonly Button ch4RefreshBtn;
    readonly Button ch4SoundBtn;
    readonly Button testHapticBtn;
    readonly Button testChimeBtn;
    readonly PageSlider directSpeakerSlider;
    readonly TextBlock directSpeakerVal;
    readonly Button directBoost100Btn;
    readonly Button directKeepVolBtn;
    readonly Button directMicBtn;
    readonly TextBlock directFeedback;

    readonly Border keyboardCard;
    readonly PageSlider kbdTriggerSlider;
    readonly TextBlock kbdTriggerVal;
    readonly ToggleSwitch kbdMicToggle;
    internal readonly Button KbdMappingPopoutBtn;
    readonly TextBlock kbdMapBtnText;
    readonly Button kbdPreviewBtn;
    readonly TextBlock kbdHintText;

    // Row 6: Footer
    internal readonly TextBlock SavedStatus;
    readonly Button radialBtn;
    readonly Button logBtn;
    internal readonly Button SettingsBtn;
    readonly Button moreBtn;
    readonly MenuFlyout moreMenu;

    // Scroll-commit debounce (visual wipe starts immediately; engine commit fires 100 ms after last wheel detent)
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer scrollCommitTimer;
    OutputMode? pendingMode;

    bool syncing;
    bool dark = true;
    GlassLevel glassLevel = GlassLevel.High;
    OutputMode lastVirtualMode = OutputMode.XInput;
    long lastRumbleShakeTick;
    long nextAudioCheckTick;
    bool checkingAudio;
    AudioHealth lastAudio = new(false, false, false, 0, 0, false, 0, false, false, false, false, "");

    Profile Edited => app.Edited;
    OutputMode DisplayedMode => pendingMode ?? Edited.Mode;
    internal bool OutputReady { get; private set; }
    internal int RailCount => activeModes.Length;

    internal QuickFlyout(App owner, Window host)
    {
        app = owner;
        window = host;

        backdrop = new GlassBackdrop(window, GlassRole.Flyout, dark, glassLevel);
        GlassBackdrop.ApplyWindowCorners(App.Handle(window), round: true);

        scrollCommitTimer = window.DispatcherQueue.CreateTimer();
        scrollCommitTimer.Interval = TimeSpan.FromMilliseconds(100);
        scrollCommitTimer.IsRepeating = false;
        scrollCommitTimer.Tick += (_, _) => FlushPendingMode();

        bloomLayer = new Border
        {
            CornerRadius = new CornerRadius(17),
            IsHitTestVisible = false
        };

        // ---- Row 1: Header (40 DIP) ----
        profileSwatch = new ProtocolSwatch(12, directBandWidth: 2.0, withGlint: false)
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        profileNameText = new TextBlock
        {
            Text = "全局默认",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 128,
            VerticalAlignment = VerticalAlignment.Center
        };
        profileAutoTag = new TextBlock
        {
            Text = "自动",
            FontSize = 10.5,
            Opacity = 0.68,
            VerticalAlignment = VerticalAlignment.Center
        };
        profileButton = new Button
        {
            Padding = new Thickness(9, 5, 9, 5),
            MinHeight = 32,
            MaxWidth = 226,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    profileSwatch,
                    profileNameText,
                    profileAutoTag,
                    new FontIcon { Glyph = "\uE70D", FontFamily = IconFont, FontSize = 9, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(profileButton, "打开游戏自动方案弹出面板");
        ToolTipService.SetToolTip(profileButton, "切换、绑定或管理游戏自动方案");
        profileButton.Click += (_, _) =>
        {
            FlushPendingMode();
            app.OpenCompanion(CompanionRoute.Profiles);
        };

        PinButton = new ToggleButton
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Content = new FontIcon { Glyph = "\uE718", FontFamily = IconFont, FontSize = 13 }
        };
        AutomationProperties.SetName(PinButton, "固定并置顶");
        ToolTipService.SetToolTip(PinButton, "固定并置顶");
        PinButton.Click += (_, _) => app.Coordinator.SetPinned(PinButton.IsChecked == true);

        pauseIcon = new FontIcon { Glyph = "\uE769", FontFamily = IconFont, FontSize = 12 };
        pauseButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = pauseIcon
        };
        AutomationProperties.SetName(pauseButton, "暂停或恢复");
        ToolTipService.SetToolTip(pauseButton, "暂停或恢复所有方案");
        pauseButton.Click += (_, _) => app.TogglePause();

        hideButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE8BB", FontFamily = IconFont, FontSize = 11 }
        };
        AutomationProperties.SetName(hideButton, "收至托盘");
        ToolTipService.SetToolTip(hideButton, "收至托盘");
        hideButton.Click += (_, _) => app.HideQuick();

        var dragHeader = new Grid
        {
            Height = 40,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            ColumnSpacing = 6
        };
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition());
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.Children.Add(profileButton);
        var topRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { PinButton, pauseButton, hideButton }
        };
        Grid.SetColumn(topRight, 2);
        dragHeader.Children.Add(topRight);
        dragHeader.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, dragHeader) && e.GetCurrentPoint(dragHeader).Properties.IsLeftButtonPressed)
            {
                Shell.ReleaseCapture();
                Shell.SendMessage(App.Handle(window), 0xA1, 2, 0);
                app.Coordinator.SyncCompanionPosition();
                e.Handled = true;
            }
        };

        // ---- Row 2: Hero Living Dual-Orb + Vertical Protocol Rail (156 DIP) ----
        Orb = new DualCircleOrb(OrbSize.Hero);
        Orb.OutputClicked += OnOutputOrbClicked;
        Orb.InputClicked += OnInputOrbClicked;
        Orb.ModeScrolled += OnOrbModeScrolled;

        railPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 8, 0)
        };
        RebuildProtocolRail(ProtocolTheme.StandardModes);

        var heroCanvasRow = new Grid { Height = 152 };
        heroCanvasRow.Children.Add(Orb);
        heroCanvasRow.Children.Add(railPanel);

        // ---- Row 3: Centered Readout + Hint/Preview Line ----
        readoutIn = new TextBlock { Text = "等待手柄", FontSize = 14, FontWeight = FontWeights.SemiBold };
        readoutOut = new TextBlock { Text = "Xbox 360", FontSize = 14, FontWeight = FontWeights.SemiBold };
        var readoutLine = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                readoutIn,
                new TextBlock { Text = "→", FontSize = 13.5, Opacity = 0.48 },
                readoutOut
            }
        };

        readoutHint = new TextBlock
        {
            Text = "滚轮滚动前圆切换 · 单击直连",
            FontSize = 11.5,
            Opacity = 0.66,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        inlinePreviewBtn = new Button
        {
            Content = "试玩",
            Padding = new Thickness(8, 1, 8, 2),
            MinHeight = 20,
            FontSize = 10.5,
            CornerRadius = new CornerRadius(10),
            Visibility = Visibility.Collapsed
        };
        inlinePreviewBtn.Click += (_, _) => app.TogglePreviewProfile();

        var hintLine = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { readoutHint, inlinePreviewBtn }
        };
        var readoutBlock = new StackPanel { Spacing = 2, Children = { readoutLine, hintLine } };

        // ---- Row 4: Telemetry & HidHide Strip (28 DIP) ----
        hwText = new TextBlock { Text = "扫描 USB / 蓝牙…", FontSize = 11.5, Opacity = 0.84, TextTrimming = TextTrimming.CharacterEllipsis };
        hwPill = new Border
        {
            Padding = new Thickness(9, 4, 9, 4),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = hwText
        };

        shieldGlyph = new FontIcon { Glyph = "\uEA18", FontFamily = IconFont, FontSize = 11 };
        shieldText = new TextBlock { Text = "未隐藏", FontSize = 11.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        shieldPill = new Button
        {
            Padding = new Thickness(9, 3, 9, 3),
            MinHeight = 26,
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { shieldGlyph, shieldText } }
        };
        AutomationProperties.SetName(shieldPill, "切换 HidHide 全局接管");
        ToolTipService.SetToolTip(shieldPill, "点击切换 HidHide 全局接管（隐藏实体手柄防止双输入）");
        shieldPill.Click += async (_, _) => await ToggleHidHideAsync();

        var telemetryRow = new Grid { ColumnSpacing = 8, MinHeight = 28 };
        telemetryRow.ColumnDefinitions.Add(new ColumnDefinition());
        telemetryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        telemetryRow.Children.Add(hwPill);
        Grid.SetColumn(shieldPill, 1);
        telemetryRow.Children.Add(shieldPill);

        // ---- Contextual Banners ----
        bindGameName = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        quickBindButton = new Button
        {
            Content = "+ 绑定",
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 26,
            CornerRadius = new CornerRadius(13),
            FontSize = 11.5
        };
        quickBindButton.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(app.Recent)) return;
            int idx = app.Config.Bind(app.Recent);
            app.Reload(idx);
            app.Change();
            app.NotifyHud($"已绑定「{app.Config.Profiles[idx].Title}」", "默认启用 Xbox 360 并开启自动切换");
        };
        var bindGrid = new Grid { ColumnSpacing = 8 };
        bindGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bindGrid.ColumnDefinitions.Add(new ColumnDefinition());
        bindGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bindGrid.Children.Add(new FontIcon { Glyph = "\uE7FC", FontFamily = IconFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(bindGameName, 1);
        Grid.SetColumn(quickBindButton, 2);
        bindGrid.Children.Add(bindGameName);
        bindGrid.Children.Add(quickBindButton);
        bindBanner = new Border
        {
            Padding = new Thickness(10, 6, 8, 6),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = bindGrid
        };

        Notice = new InfoBar
        {
            Visibility = Visibility.Collapsed,
            IsClosable = false,
            IsOpen = false,
            Severity = InfoBarSeverity.Warning
        };

        // ---- Row 5: Mode-Adaptive Inline Settings Card 1 (Virtual: Xbox / DS4 / DS5) ----
        RumbleSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(RumbleSlider, "震动强度");
        rumbleVal = new TextBlock { Text = "80%", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        rumbleTestBtn = new Button
        {
            Content = "测试",
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(14),
            FontSize = 11.5
        };
        ToolTipService.SetToolTip(rumbleTestBtn, "发送 0.35 秒双侧震动测试");
        rumbleTestBtn.Click += (_, _) => TriggerVirtualRumbleTest();
        RumbleSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            rumbleVal.Text = v + "%";
            if (!syncing && Edited.Rumble != v)
            {
                Edited.Rumble = v;
                app.Change();
                long now = Environment.TickCount64;
                if (v > 0 && now - lastRumbleShakeTick >= 110)
                {
                    lastRumbleShakeTick = now;
                    Orb.TriggerRumbleShake(140);
                }
            }
        };
        var vRow1 = MakeSliderActionRow("震动", RumbleSlider, rumbleVal, rumbleTestBtn);

        virtualSpeakerSlider = new PageSlider { Minimum = -1, Maximum = 100, StepFrequency = 1, Value = -1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(virtualSpeakerSlider, "扬声器音量");
        virtualSpeakerVal = new TextBlock { Text = "保持", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        virtualMicBtn = CreateMicPill();
        virtualSpeakerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            virtualSpeakerVal.Text = v < 0 ? "保持" : v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.Change();
            }
        };
        var vRow2 = MakeSliderActionRow("扬声器", virtualSpeakerSlider, virtualSpeakerVal, virtualMicBtn);

        touchMouseToggle = new ToggleSwitch { OffContent = "", OnContent = "", MinWidth = 0, Width = 40, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(touchMouseToggle, "触控板鼠标");
        touchMouseToggle.Toggled += (_, _) =>
        {
            if (syncing) return;
            Edited.TouchMouse = touchMouseToggle.IsOn;
            app.Change();
        };
        inertiaLinkBtn = new Button
        {
            Content = "惯性 35% ›",
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 26,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(13),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        ToolTipService.SetToolTip(inertiaLinkBtn, "打开高级手感面板调节触控惯性、陀螺仪与自适应扳机");
        inertiaLinkBtn.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.Feel); };
        var vRow3 = new Grid { ColumnSpacing = 8, MinHeight = 32 };
        vRow3.ColumnDefinitions.Add(new ColumnDefinition());
        vRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vRow3.Children.Add(new TextBlock { Text = "触控板鼠标", FontSize = 12.5, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(inertiaLinkBtn, 1);
        Grid.SetColumn(touchMouseToggle, 2);
        vRow3.Children.Add(inertiaLinkBtn);
        vRow3.Children.Add(touchMouseToggle);

        mappingBtnText = new TextBlock { Text = "按键与摇杆配置", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        MappingPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(11, 6, 9, 6),
            MinHeight = 34,
            CornerRadius = new CornerRadius(10),
            Content = MakePopoutBtnContent("\uE765", mappingBtnText)
        };
        AutomationProperties.SetName(MappingPopoutBtn, "打开按键与摇杆配置弹出菜单");
        MappingPopoutBtn.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.Mapping); };

        FeelPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 34,
            CornerRadius = new CornerRadius(10),
            Content = MakePopoutBtnContent("\uE9E9", new TextBlock { Text = "高级手感", FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center })
        };
        AutomationProperties.SetName(FeelPopoutBtn, "打开高级手感弹出菜单（陀螺仪、自适应扳机与灯条）");
        FeelPopoutBtn.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.Feel); };

        var vRow4 = new Grid { ColumnSpacing = 8 };
        vRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.65, GridUnitType.Star) });
        vRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        vRow4.Children.Add(MappingPopoutBtn);
        Grid.SetColumn(FeelPopoutBtn, 1);
        vRow4.Children.Add(FeelPopoutBtn);

        virtualCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 7, Children = { vRow1, vRow2, vRow3, vRow4 } }
        };

        // ---- Row 5: Mode-Adaptive Inline Settings Card 2 (Direct: 4ch Haptics & Audio Guard) ----
        directFeedback = new TextBlock { FontSize = 11, Opacity = 0.78, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        ch4Dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        ch4Text = new TextBlock { Text = "正在检测 DualSense 音频…", FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ch4StatusBtn = new Button
        {
            Padding = new Thickness(2, 2, 6, 2),
            MinHeight = 28,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { ch4Dot, ch4Text } }
        };
        ToolTipService.SetToolTip(ch4StatusBtn, "点击打开 Windows 声音播放设备配置四声道");
        ch4StatusBtn.Click += (_, _) => OpenWindowsSound();

        ch4RefreshBtn = new Button
        {
            Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(8),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE72C", FontFamily = IconFont, FontSize = 12 }
        };
        ToolTipService.SetToolTip(ch4RefreshBtn, "刷新 4 声道音频状态");
        ch4RefreshBtn.Click += (_, _) => { nextAudioCheckTick = 0; RefreshAudioHealthAsync(); };

        ch4SoundBtn = new Button
        {
            Content = "声音设置",
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 28,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(8)
        };
        ch4SoundBtn.Click += (_, _) => OpenWindowsSound();

        var dRow1 = new Grid { ColumnSpacing = 4 };
        dRow1.ColumnDefinitions.Add(new ColumnDefinition());
        dRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow1.Children.Add(ch4StatusBtn);
        Grid.SetColumn(ch4RefreshBtn, 1);
        Grid.SetColumn(ch4SoundBtn, 2);
        dRow1.Children.Add(ch4RefreshBtn);
        dRow1.Children.Add(ch4SoundBtn);

        testHapticBtn = new Button
        {
            Content = "测 4ch 左右触觉",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            CornerRadius = new CornerRadius(10),
            FontSize = 12,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"]
        };
        testHapticBtn.Click += async (_, _) => await RunQuadHapticTestAsync();

        testChimeBtn = new Button
        {
            Content = "试听双音",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            CornerRadius = new CornerRadius(10),
            FontSize = 12
        };
        testChimeBtn.Click += async (_, _) => await RunSpeakerChimeAsync();

        var dRow2 = new Grid { ColumnSpacing = 8 };
        dRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        dRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        dRow2.Children.Add(testHapticBtn);
        Grid.SetColumn(testChimeBtn, 1);
        dRow2.Children.Add(testChimeBtn);

        directSpeakerSlider = new PageSlider { Minimum = -1, Maximum = 100, StepFrequency = 1, Value = -1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(directSpeakerSlider, "触觉与扬声器音量");
        directSpeakerVal = new TextBlock { Text = "保持", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        directSpeakerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            directSpeakerVal.Text = v < 0 ? "保持" : v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.Change();
            }
        };
        var dRow3 = new Grid { ColumnSpacing = 8 };
        dRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        dRow3.ColumnDefinitions.Add(new ColumnDefinition());
        dRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        dRow3.Children.Add(new TextBlock { Text = "触觉音量", FontSize = 12, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(directSpeakerSlider, 1);
        Grid.SetColumn(directSpeakerVal, 2);
        dRow3.Children.Add(directSpeakerSlider);
        dRow3.Children.Add(directSpeakerVal);

        directBoost100Btn = new Button { Content = "拉满 100%", Padding = new Thickness(9, 4, 9, 4), MinHeight = 28, CornerRadius = new CornerRadius(14), FontSize = 11.5 };
        directBoost100Btn.Click += (_, _) => { directSpeakerSlider.Value = 100; };
        directKeepVolBtn = new Button { Content = "保持原音量", Padding = new Thickness(9, 4, 9, 4), MinHeight = 28, CornerRadius = new CornerRadius(14), FontSize = 11.5 };
        directKeepVolBtn.Click += (_, _) => { directSpeakerSlider.Value = -1; };
        directMicBtn = CreateMicPill();
        var dRow4 = new Grid { ColumnSpacing = 6 };
        dRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow4.ColumnDefinitions.Add(new ColumnDefinition());
        dRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow4.Children.Add(directBoost100Btn);
        Grid.SetColumn(directKeepVolBtn, 1);
        Grid.SetColumn(directMicBtn, 3);
        dRow4.Children.Add(directKeepVolBtn);
        dRow4.Children.Add(directMicBtn);

        directCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 7, Children = { dRow1, dRow2, dRow3, dRow4, directFeedback } }
        };

        // ---- Row 5: Mode-Adaptive Inline Settings Card 3 (Keyboard) ----
        kbdTriggerSlider = new PageSlider { Minimum = 0, Maximum = 90, StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(kbdTriggerSlider, "扳机触发死区");
        kbdTriggerVal = new TextBlock { Text = "3%", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        kbdTriggerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            kbdTriggerVal.Text = v + "%";
            if (!syncing && Edited.Trigger != v)
            {
                Edited.Trigger = v;
                app.Change();
            }
        };
        var kRow1 = new Grid { ColumnSpacing = 8 };
        kRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        kRow1.ColumnDefinitions.Add(new ColumnDefinition());
        kRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        kRow1.Children.Add(new TextBlock { Text = "扳机死区", FontSize = 12, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(kbdTriggerSlider, 1);
        Grid.SetColumn(kbdTriggerVal, 2);
        kRow1.Children.Add(kbdTriggerSlider);
        kRow1.Children.Add(kbdTriggerVal);

        kbdMicToggle = new ToggleSwitch { OffContent = "", OnContent = "", MinWidth = 0, Width = 40, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(kbdMicToggle, "键盘模式静音手柄麦克风");
        kbdMicToggle.Toggled += (_, _) =>
        {
            if (syncing) return;
            Edited.MuteMic = kbdMicToggle.IsOn;
            app.Change();
        };
        var kRow2 = new Grid { ColumnSpacing = 8, MinHeight = 32 };
        kRow2.ColumnDefinitions.Add(new ColumnDefinition());
        kRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        kRow2.Children.Add(new TextBlock { Text = "静音手柄 USB 麦克风", FontSize = 12.5, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(kbdMicToggle, 1);
        kRow2.Children.Add(kbdMicToggle);

        kbdMapBtnText = new TextBlock { Text = "键盘映射配置", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        KbdMappingPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(11, 6, 9, 6),
            MinHeight = 34,
            CornerRadius = new CornerRadius(10),
            Content = MakePopoutBtnContent("\uE765", kbdMapBtnText)
        };
        KbdMappingPopoutBtn.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.KeyboardMapping); };

        kbdPreviewBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 34,
            CornerRadius = new CornerRadius(10),
            Content = MakePopoutBtnContent("\uE9D2", new TextBlock { Text = "扳机预览", FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center })
        };
        kbdPreviewBtn.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.Axes); };

        var kRow3 = new Grid { ColumnSpacing = 8 };
        kRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        kRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        kRow3.Children.Add(KbdMappingPopoutBtn);
        Grid.SetColumn(kbdPreviewBtn, 1);
        kRow3.Children.Add(kbdPreviewBtn);

        kbdHintText = new TextBlock
        {
            Text = "仅向前台窗口发送按键 · 实体手柄保持可见",
            FontSize = 11,
            Opacity = 0.68,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        keyboardCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 7, Children = { kRow1, kRow2, kRow3, kbdHintText } }
        };

        // ---- Row 6: Footer (36 DIP — NO "完整工作台" button!) ----
        SavedStatus = new TextBlock
        {
            Text = "已保存",
            FontSize = 11.5,
            Opacity = 0.66,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        radialBtn = FooterGlyph("\uE762", "打开极坐标轮盘浮窗", () => app.ToggleRadialOverlay(fromGamepad: false));
        logBtn = FooterGlyph("\uE81C", "操作日志", () => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.Log); });
        SettingsBtn = FooterGlyph("\uE713", "软件设置与 1000Hz 超频", () => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.SettingsGeneral); });

        moreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        var retryItem = new MenuFlyoutItem { Text = "重新连接手柄", Icon = new FontIcon { Glyph = "\uE72C" } };
        retryItem.Click += (_, _) => { if (app.engine != null) app.engine.Restart = true; app.RefreshInfo(); };
        var driversItem = new MenuFlyoutItem { Text = "驱动与 1000Hz 超频", Icon = new FontIcon { Glyph = "\uE9D9" } };
        driversItem.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.SettingsDrivers); };
        var appearItem = new MenuFlyoutItem { Text = "外观与关于", Icon = new FontIcon { Glyph = "\uE790" } };
        appearItem.Click += (_, _) => { FlushPendingMode(); app.OpenCompanion(CompanionRoute.SettingsAbout); };
        var quitItem = new MenuFlyoutItem { Text = "退出 ControllerHelper", Icon = new FontIcon { Glyph = "\uE7E8" } };
        quitItem.Click += (_, _) => app.Quit();
        moreMenu.Items.Add(retryItem);
        moreMenu.Items.Add(driversItem);
        moreMenu.Items.Add(appearItem);
        moreMenu.Items.Add(new MenuFlyoutSeparator());
        moreMenu.Items.Add(quitItem);

        moreBtn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE712", FontFamily = IconFont, FontSize = 14 },
            Flyout = moreMenu
        };
        AutomationProperties.SetName(moreBtn, "更多操作");
        ToolTipService.SetToolTip(moreBtn, "更多操作");

        var footer = new Grid { Height = 36, Margin = new Thickness(0, 2, 0, 0) };
        footer.Children.Add(SavedStatus);
        footer.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { radialBtn, logBtn, SettingsBtn, moreBtn }
        });

        var middleStack = new StackPanel
        {
            Spacing = 8,
            Children = { heroCanvasRow, readoutBlock, telemetryRow, Notice, bindBanner, virtualCard, directCard, keyboardCard }
        };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Content = middleStack
        };

        var frameLayout = new Grid { RowSpacing = 6, Padding = new Thickness(16, 12, 16, 10) };
        frameLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frameLayout.RowDefinitions.Add(new RowDefinition());
        frameLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frameLayout.Children.Add(dragHeader);
        Grid.SetRow(scroller, 1);
        frameLayout.Children.Add(scroller);
        Grid.SetRow(footer, 2);
        frameLayout.Children.Add(footer);

        rootGrid = new Grid { Children = { bloomLayer, frameLayout } };
        shellBorder = new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Child = rootGrid
        };
        Content = shellBorder;

        KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && !app.Busy && !moreMenu.IsOpen)
            {
                if (app.Coordinator.IsCompanionVisible) app.Coordinator.CloseCompanion();
                else app.HideQuick();
                e.Handled = true;
            }
        };

        ApplyLook(dark, glassLevel);
    }

    static Grid MakeSliderActionRow(string label, PageSlider slider, TextBlock valueText, FrameworkElement trailing)
    {
        var row = new Grid { ColumnSpacing = 7, MinHeight = 32 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 12, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(valueText, 2);
        Grid.SetColumn(trailing, 3);
        row.Children.Add(slider);
        row.Children.Add(valueText);
        row.Children.Add(trailing);
        return row;
    }

    static Grid MakePopoutBtnContent(string glyph, TextBlock label)
    {
        var g = new Grid { ColumnSpacing = 7 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85 });
        Grid.SetColumn(label, 1);
        g.Children.Add(label);
        var chev = new FontIcon { Glyph = "\uE76C", FontFamily = IconFont, FontSize = 10, Opacity = 0.56, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chev, 2);
        g.Children.Add(chev);
        return g;
    }

    Button CreateMicPill()
    {
        var btn = new Button
        {
            Padding = new Thickness(8, 4, 8, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(14),
            FontSize = 11.5
        };
        ToolTipService.SetToolTip(btn, "方案生效期间静音手柄 USB 麦克风");
        btn.Click += (_, _) =>
        {
            Edited.MuteMic = !Edited.MuteMic;
            app.Change();
            app.NotifyHud(Edited.MuteMic ? "手柄麦克风已静音" : "手柄麦克风已开启",
                Edited.Mode == OutputMode.Direct ? "原生直连护航持续生效" : Edited.Title);
        };
        return btn;
    }

    static Button FooterGlyph(string glyph, string tip, Action click)
    {
        var btn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 13.5 }
        };
        AutomationProperties.SetName(btn, tip);
        ToolTipService.SetToolTip(btn, tip);
        btn.Click += (_, _) => click();
        return btn;
    }

    // ---- Vertical 4/5-Dot Protocol Rail Beside Output Orb ----

    void RebuildProtocolRail(OutputMode[] modes)
    {
        if (ReferenceEquals(modes, activeModes)) return;
        activeModes = modes;
        railPanel.Children.Clear();
        railButtons = new Button[modes.Length];
        railRings = new Border[modes.Length];
        railSwatches = new ProtocolSwatch[modes.Length];

        for (int i = 0; i < modes.Length; i++)
        {
            int idx = i;
            var mode = modes[i];
            var swatch = railSwatches[i] = new ProtocolSwatch(14, directBandWidth: 2.3, withGlint: false)
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var ring = railRings[i] = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = swatch
            };
            var btn = railButtons[i] = new Button
            {
                Width = 32,
                Height = modes.Length == 5 ? 28 : 32,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(14),
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Content = ring
            };
            AutomationProperties.SetName(btn, $"{ProtocolTheme.OutputFullName(mode)} ({i + 1}/{modes.Length})");
            ToolTipService.SetToolTip(btn, ProtocolTheme.OutputFullName(mode));
            btn.Click += (_, _) => SelectFromRail(idx);
            btn.KeyDown += (_, e) => OnRailKeyDown(idx, e);
            railPanel.Children.Add(btn);
        }
        lastVisualKey = default;
    }

    void OnRailKeyDown(int idx, KeyRoutedEventArgs e)
    {
        if (activeModes.Length == 0) return;
        int next = idx;
        switch (e.Key)
        {
            case VirtualKey.Down: next = (idx + 1) % activeModes.Length; break;
            case VirtualKey.Up: next = (idx - 1 + activeModes.Length) % activeModes.Length; break;
            case VirtualKey.Home: next = 0; break;
            case VirtualKey.End: next = activeModes.Length - 1; break;
            default: return;
        }
        e.Handled = true;
        railButtons[next].Focus(FocusState.Keyboard);
        SelectFromRail(next);
    }

    void SelectFromRail(int targetIdx)
    {
        if (targetIdx < 0 || targetIdx >= activeModes.Length) return;
        var nextMode = activeModes[targetIdx];
        var fromMode = DisplayedMode;
        if (nextMode == fromMode && !app.Paused) return;

        int curIdx = Array.IndexOf(activeModes, fromMode);
        int dir = curIdx < 0 || targetIdx >= curIdx ? 1 : -1;

        scrollCommitTimer.Stop();
        pendingMode = null;
        CommitModeWithWipe(nextMode, dir);
    }

    // Scroll wheel directly on the Output Orb -> immediate directional vertical gradient wipe + 100 ms commit debounce
    void OnOrbModeScrolled(int steps)
    {
        if (activeModes.Length == 0 || steps == 0) return;
        var baseMode = DisplayedMode;
        int cur = Array.IndexOf(activeModes, baseMode);
        int nextIdx;
        if (cur < 0) nextIdx = steps > 0 ? 0 : activeModes.Length - 1;
        else nextIdx = ((cur + steps) % activeModes.Length + activeModes.Length) % activeModes.Length;

        var nextMode = activeModes[nextIdx];
        if (nextMode == baseMode && !app.Paused) return;

        int dir = steps > 0 ? 1 : -1;
        if (app.Paused)
        {
            // Scroll while paused resumes + commits cleanly in one transaction.
            scrollCommitTimer.Stop();
            pendingMode = null;
            CommitModeWithWipe(nextMode, dir);
            return;
        }

        pendingMode = nextMode;
        Orb.TransitionOutputMode(nextMode, dir);
        Sync();
        lastVisualKey = default;
        Render(app.CurrentStatusSnapshot, app.CurrentWarningText);

        scrollCommitTimer.Stop();
        scrollCommitTimer.Start();
    }

    internal void FlushPendingMode()
    {
        if (pendingMode is not OutputMode chosen) return;
        scrollCommitTimer.Stop();
        pendingMode = null;
        if (chosen == Edited.Mode) return;
        if (chosen != OutputMode.Direct) lastVirtualMode = chosen;
        app.Mode(chosen);
        app.NotifyHud($"{Edited.Title} · {ProtocolTheme.OutputFullName(chosen)}",
            chosen == OutputMode.Direct ? "原生直连 · 音频与 4 声道触觉护航中" : (app.Manage ? "HidHide 已接管" : "实体手柄未隐藏"));
    }

    internal void CancelPendingMode()
    {
        scrollCommitTimer.Stop();
        pendingMode = null;
    }

    void CommitModeWithWipe(OutputMode mode, int dir)
    {
        if (app.Paused) app.TogglePause(silent: true);
        if (mode != OutputMode.Direct) lastVirtualMode = mode;
        Orb.TransitionOutputMode(mode, dir);
        app.Mode(mode);
        app.NotifyHud($"{Edited.Title} · {ProtocolTheme.OutputFullName(mode)}",
            mode == OutputMode.Direct ? "原生直连 · 音频与 4 声道触觉护航中" : (app.Manage ? "HidHide 已接管" : "实体手柄未隐藏"));
    }

    void OnOutputOrbClicked()
    {
        FlushPendingMode();
        if (app.Paused)
        {
            app.TogglePause();
            return;
        }
        OutputMode next = Edited.Mode == OutputMode.Direct ? lastVirtualMode : OutputMode.Direct;
        int curIdx = Array.IndexOf(activeModes, Edited.Mode);
        int nextIdx = Array.IndexOf(activeModes, next);
        int dir = curIdx >= 0 && nextIdx >= 0 && nextIdx < curIdx ? -1 : 1;
        CommitModeWithWipe(next, dir);
    }

    async void OnInputOrbClicked()
    {
        Orb.FireSignalPulse(Edited.Mode != OutputMode.Direct);
        if (Edited.Mode == OutputMode.Direct)
            await RunQuadHapticTestAsync();
        else
            TriggerVirtualRumbleTest();
    }

    void TriggerVirtualRumbleTest()
    {
        if (app.engine is { Current: { Virtual: true, Raw: not null } } eng && !app.Paused && Edited.Rumble > 0)
        {
            eng.TestRumble(0x6565);
            Orb.TriggerRumbleShake(260);
        }
    }

    void OpenWindowsSound()
    {
        try { AudioGuard.OpenSoundControlPanel(); }
        catch (Exception ex) { directFeedback.Text = ex.Message; directFeedback.Visibility = Visibility.Visible; }
    }

    async Task ToggleHidHideAsync()
    {
        if (app.Busy) return;
        if (!app.Manage && !App.Testing)
        {
            if (!Takeover.Available())
            {
                await app.ShowMessageAsync(XamlRoot, RequestedTheme, "需要 HidHide 驱动",
                    "请先在「软件设置 → 驱动」安装官方 HidHide，关闭其配置器并确认未开启反向名单。");
                return;
            }
            if (!await app.ConfirmAsync(XamlRoot, RequestedTheme, "开启全局接管",
                "允许 ControllerHelper 通过 HidHide 隐藏当前实体手柄，避免游戏收到双输入？已有白名单程序不受影响。"))
                return;
        }
        app.SetManage(!app.Manage);
        app.NotifyHud(app.Manage ? "HidHide 全局接管已开启" : "HidHide 全局接管已关闭",
            app.Manage ? "虚拟手柄生效时自动隐藏实体手柄" : "部分游戏可能同时收到双输入");
    }

    async Task RunQuadHapticTestAsync()
    {
        if (App.Testing) return;
        testHapticBtn.IsEnabled = false;
        directFeedback.Visibility = Visibility.Visible;
        directFeedback.Text = "正在发送 4 声道左右触觉脉冲…";
        Orb.FireSignalPulse(false);
        try
        {
            string msg = await Task.Run(AudioGuard.PlayQuadHapticsTest);
            directFeedback.Text = msg;
            app.NotifyHud("4 声道触觉测试", msg);
        }
        catch (Exception ex) { directFeedback.Text = "测试失败：" + ex.Message; }
        finally { testHapticBtn.IsEnabled = true; }
    }

    async Task RunSpeakerChimeAsync()
    {
        if (App.Testing) return;
        testChimeBtn.IsEnabled = false;
        directFeedback.Visibility = Visibility.Visible;
        directFeedback.Text = "正在播放手柄双音…";
        try { directFeedback.Text = await Task.Run(AudioGuard.PlaySpeakerChime); }
        catch (Exception ex) { directFeedback.Text = "试听失败：" + ex.Message; }
        finally { testChimeBtn.IsEnabled = true; }
    }

    async void RefreshAudioHealthAsync()
    {
        if (checkingAudio || App.Testing) return;
        checkingAudio = true;
        try
        {
            lastAudio = await Task.Run(AudioGuard.Inspect);
            ApplyAudioHealth();
        }
        catch { }
        finally { checkingAudio = false; }
    }

    void ApplyAudioHealth()
    {
        if (!lastAudio.Found || !lastAudio.HasRender)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.MutedGray);
            ch4Text.Text = "未检测到 DualSense USB 音频";
            return;
        }
        if (lastAudio.Quadraphonic)
        {
            bool lowVol = lastAudio.RenderMuted || lastAudio.VolumePercent < 50;
            ch4Dot.Background = new SolidColorBrush(lowVol ? ProtocolTheme.AmberWarn : ProtocolTheme.XInput);
            ch4Text.Text = lowVol
                ? $"4 声道就绪 · 音量偏低 ({lastAudio.VolumePercent}%)"
                : $"4 声道触觉已就绪 · {lastAudio.VolumePercent}%";
        }
        else
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = $"当前 {lastAudio.Channels} 声道（需设四声道）";
        }
    }

    static int CountVirtualModifiedKeys(Profile p)
    {
        int count = 0;
        for (int i = 0; i < Profile.Sources.Length; i++)
            if (p.Keys[i] != DefaultProfileRef.Keys[i] || p.Alternate[i] >= 0 || p.Hold[i] >= 0)
                count++;
        return count;
    }

    static int CountKeyboardBoundKeys(Profile p) => p.KeyboardKeys.Count(k => k > 0);

    internal void HighlightActiveRoute(CompanionRoute route)
    {
        void StyleTrigger(Button btn, bool active)
        {
            btn.Style = (Style)Application.Current.Resources[active ? "AccentButtonStyle" : "SubtleButtonStyle"];
        }
        StyleTrigger(logBtn, route == CompanionRoute.Log);
        StyleTrigger(SettingsBtn, route is CompanionRoute.SettingsGeneral or CompanionRoute.SettingsDrivers or CompanionRoute.SettingsAbout);
    }

    internal void ApplyLook(bool isDark, GlassLevel level)
    {
        dark = isDark;
        glassLevel = level;
        RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        backdrop.Apply(dark, level);

        shellBorder.Background = GlassBackdrop.WindowFallbackFill(dark, level, backdrop.Supported);
        shellBorder.BorderBrush = GlassBackdrop.SpecularBorder(dark);

        var cardFill = GlassBackdrop.CardFill(dark, level);
        var spec = GlassBackdrop.SpecularBorder(dark);
        profileButton.Background = cardFill;
        profileButton.BorderBrush = spec;
        hwPill.Background = cardFill;
        hwPill.BorderBrush = spec;
        shieldPill.Background = cardFill;
        shieldPill.BorderBrush = spec;
        virtualCard.Background = directCard.Background = keyboardCard.Background = cardFill;
        virtualCard.BorderBrush = directCard.BorderBrush = keyboardCard.BorderBrush = spec;

        lastVisualKey = default;

        bindBanner.Background = new SolidColorBrush(dark
            ? Color.FromArgb(62, 40, 130, 237)
            : Color.FromArgb(46, 40, 130, 237));
        bindBanner.BorderBrush = spec;
    }

    internal void Sync()
    {
        syncing = true;
        var p = Edited;
        var displayMode = DisplayedMode;
        if (displayMode != OutputMode.Direct) lastVirtualMode = displayMode;

        profileNameText.Text = p.Title;
        profileAutoTag.Text = app.Config.Auto ? "自动" : "手动";

        RumbleSlider.Value = p.Rumble;
        rumbleVal.Text = p.Rumble + "%";
        virtualSpeakerSlider.Value = p.Speaker;
        virtualSpeakerVal.Text = p.Speaker < 0 ? "保持" : p.Speaker + "%";
        directSpeakerSlider.Value = p.Speaker;
        directSpeakerVal.Text = p.Speaker < 0 ? "保持" : p.Speaker + "%";
        touchMouseToggle.IsOn = p.TouchMouse;
        inertiaLinkBtn.Content = p.TouchMouse ? $"惯性 {p.TouchInertia}% ›" : "惯性 ›";
        inertiaLinkBtn.Visibility = p.TouchMouse ? Visibility.Visible : Visibility.Collapsed;

        int modKeys = CountVirtualModifiedKeys(p);
        mappingBtnText.Text = modKeys > 0 ? $"按键与摇杆 · {modKeys} 改" : "按键与摇杆配置";

        kbdTriggerSlider.Value = p.Trigger;
        kbdTriggerVal.Text = p.Trigger + "%";
        kbdMicToggle.IsOn = p.MuteMic;
        int boundKeys = CountKeyboardBoundKeys(p);
        kbdMapBtnText.Text = boundKeys > 0 ? $"键盘映射 · {boundKeys} 键" : "键盘映射配置";

        pauseIcon.Glyph = app.Paused ? "\uE768" : "\uE769";
        ToolTipService.SetToolTip(pauseButton, app.Paused ? "恢复所有方案" : "暂停所有方案");

        string micGlyph = p.MuteMic ? "\uE74F" : "\uE720";
        string micLabel = p.MuteMic ? "已静音" : "麦开";
        foreach (var btn in new[] { virtualMicBtn, directMicBtn })
        {
            btn.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children =
                {
                    new FontIcon { Glyph = micGlyph, FontFamily = IconFont, FontSize = 11 },
                    new TextBlock { Text = micLabel, FontSize = 11.5 }
                }
            };
            btn.Background = p.MuteMic
                ? new SolidColorBrush(Color.FromArgb(72, 244, 127, 130))
                : GlassBackdrop.CardFill(dark, glassLevel);
            btn.BorderBrush = p.MuteMic
                ? new SolidColorBrush(Color.FromArgb(165, 244, 127, 130))
                : GlassBackdrop.SpecularBorder(dark);
        }

        bool isVirtual = displayMode is not (OutputMode.Direct or OutputMode.Keyboard);
        virtualCard.Visibility = isVirtual ? Visibility.Visible : Visibility.Collapsed;
        directCard.Visibility = displayMode == OutputMode.Direct ? Visibility.Visible : Visibility.Collapsed;
        keyboardCard.Visibility = displayMode == OutputMode.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        if (displayMode == OutputMode.Direct) nextAudioCheckTick = 0;

        syncing = false;
    }

    (string Model, OutputMode Mode, bool Paused, bool Waiting, bool Direct, bool Dark, GlassLevel Glass)? lastVisualKey;

    internal void Render(Status s, string warning)
    {
        var p = Edited;
        var displayMode = DisplayedMode;
        bool paused = app.Paused;
        bool isDirect = !paused && displayMode == OutputMode.Direct;
        bool waiting = !paused && !s.Released && s.Raw == null && !s.ProbedConnected;
        string model = string.IsNullOrEmpty(s.Model) ? (s.ProbedConnected ? "DualSense" : "") : s.Model;

        OutputReady = !paused && !s.Released && s.Raw != null && s.Mode != OutputMode.Direct && s.Note != "键盘 · 等待前台";

        int bat = !paused && s.Raw is Frame rf ? rf.Battery : -1;
        bool chg = !paused && s.Raw is Frame rf2 && rf2.Charging;
        Orb.Update(model, displayMode, paused, waiting && !isDirect, isDirect, bat, chg, !paused && displayMode is not (OutputMode.Direct or OutputMode.Keyboard) && s.Managed, dark);

        var modes = ProtocolTheme.ModesFor(model, displayMode);
        if (!ReferenceEquals(modes, activeModes)) RebuildProtocolRail(modes);

        var visualKey = (model, displayMode, paused, waiting && !isDirect, isDirect, dark, glassLevel);
        if (lastVisualKey != visualKey)
        {
            lastVisualKey = visualKey;
            var inColor = ProtocolTheme.InputColor(model, paused, waiting && !isDirect);
            var outColor = ProtocolTheme.OutputColor(displayMode, model, paused, waiting && !isDirect);
            bloomLayer.Background = GlassBackdrop.AmbientBloom(inColor, outColor, dark, paused || (waiting && !isDirect));
            profileSwatch.Update(displayMode, model, dark);

            for (int i = 0; i < activeModes.Length; i++)
            {
                var m = activeModes[i];
                bool selected = !paused && displayMode == m;
                var c = m == OutputMode.Direct
                    ? ProtocolTheme.InputColor(model, false, false)
                    : ProtocolTheme.OutputColor(m, model, false, false);
                railSwatches[i].Update(m, model, dark);
                railRings[i].Width = selected ? 22 : 16;
                railRings[i].Height = selected ? 22 : 16;
                railRings[i].CornerRadius = new CornerRadius(selected ? 11 : 8);
                railRings[i].BorderBrush = selected
                    ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, 225))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                railButtons[i].Opacity = selected ? 1.0 : 0.68;
            }
        }

        // Hardware & Shield Strip
        if (!paused && s.Raw is Frame f)
        {
            hwText.Text = (f.BT ? "蓝牙" : "USB")
                + (s.Rate > 0 ? $" · {s.Rate}Hz" : "")
                + (f.Battery >= 0 ? $" · {(f.Charging ? "⚡" : "")}{f.Battery}%" : "");
            ToolTipService.SetToolTip(hwPill, !f.BT && !ProtocolTheme.IsEdge(model) && s.Rate is > 0 and <= 350
                ? "当前 USB 约 250Hz · 可在「软件设置 → 驱动」免关内存完整性一键开启 1000Hz 超频"
                : null);
        }
        else if (s.Released && s.ProbedConnected)
        {
            hwText.Text = (s.ProbedBluetooth ? "蓝牙" : "USB") + " · 原生直连";
            ToolTipService.SetToolTip(hwPill, null);
        }
        else
        {
            hwText.Text = paused ? "已暂停转换" : s.Released ? "原生直连" : "扫描 USB / 蓝牙…";
            ToolTipService.SetToolTip(hwPill, null);
        }

        bool isVirtualDisplay = displayMode is not (OutputMode.Direct or OutputMode.Keyboard);
        bool shieldActive = !paused && isVirtualDisplay && s.Managed;
        shieldText.Text = !isVirtualDisplay ? (displayMode == OutputMode.Direct ? "已释放" : "不隐藏") : s.Managed ? "已隐藏" : app.Manage ? "等待接管" : "未隐藏";
        shieldPill.Opacity = isVirtualDisplay ? 1.0 : 0.55;
        shieldPill.BorderBrush = shieldActive
            ? new SolidColorBrush(ProtocolTheme.WithAlpha(ProtocolTheme.DS5, 165))
            : GlassBackdrop.SpecularBorder(dark);

        // Readout + Inactive-Profile Preview Hint
        readoutIn.Text = string.IsNullOrEmpty(model) ? "等待手柄" : model;
        readoutOut.Text = paused ? "已暂停" : ProtocolTheme.OutputFullName(displayMode);
        readoutOut.Foreground = new SolidColorBrush(ProtocolTheme.OutputTextColor(displayMode, model, paused, waiting && !isDirect, dark));

        bool editingOther = app.active != null && Edited != app.active;
        if (app.PreviewingProfile)
        {
            readoutHint.Text = $"正在试玩「{Edited.Title}」";
            inlinePreviewBtn.Content = "停止";
            inlinePreviewBtn.Visibility = Visibility.Visible;
        }
        else if (editingOther)
        {
            readoutHint.Text = $"编辑中 · 当前生效：{app.active!.Title}";
            inlinePreviewBtn.Content = "试玩";
            inlinePreviewBtn.Visibility = Visibility.Visible;
        }
        else
        {
            inlinePreviewBtn.Visibility = Visibility.Collapsed;
            readoutHint.Text = paused
                ? "点击前圆或按暂停键恢复"
                : displayMode == OutputMode.Direct
                    ? "手柄直通游戏 · 音频与 4 声道触觉护航中"
                    : "滚轮滚动前圆切换 · 单击直连";
        }

        // Virtual rumble test enabled only when live virtual output is active
        rumbleTestBtn.IsEnabled = !paused && !s.Released && s.Virtual && s.Raw != null && Edited.Rumble > 0;

        // Unbound recent foreground game quick-bind banner
        bool showQuickBind = !string.IsNullOrEmpty(app.Recent)
            && !app.Config.Profiles.Any(pr => pr.Exe.Equals(app.Recent, StringComparison.OrdinalIgnoreCase));
        bindBanner.Visibility = showQuickBind ? Visibility.Visible : Visibility.Collapsed;
        if (showQuickBind)
            bindGameName.Text = (app.RecentIsForeground ? "前台：" : "最近前台：") + Path.GetFileName(app.Recent);

        // Actionable Warning / DS5 Prerequisite Notice
        bool waitingRaw = s.Raw == null && !s.Released && !app.Paused;
        bool needDs5Admin = displayMode is OutputMode.DS5 or OutputMode.DSE && !VirtualSense.Elevated;
        bool problem = warning != "" || needDs5Admin || (waitingRaw && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…"));
        string message = warning != "" ? warning
            : needDs5Admin ? $"{ProtocolTheme.OutputFullName(displayMode)} 需要管理员权限与 HIDMaestro 驱动。"
            : waitingRaw && problem ? s.Note
            : app.index > 0 && !app.Config.Auto ? "自动切换已关闭，当前使用全局方案。" : "";
        if (Notice.Message != message) Notice.Message = message;
        Notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        Notice.IsOpen = message != "";
        Notice.Visibility = message != "" ? Visibility.Visible : Visibility.Collapsed;

        // Grow primary upward cleanly if banner or notice is visible
        int extraH = (showQuickBind ? 44 : 0) + (message != "" ? 46 : 0);
        app.Coordinator?.SetPrimaryHeight(TrayCoordinator.PrimaryBaseHeightDip + extraH);

        // Periodic 4ch audio health check when in Direct mode
        if (displayMode == OutputMode.Direct && Environment.TickCount64 >= nextAudioCheckTick)
        {
            nextAudioCheckTick = Environment.TickCount64 + 3500;
            RefreshAudioHealthAsync();
        }
    }

    internal void Dispose()
    {
        scrollCommitTimer.Stop();
        backdrop.Dispose();
    }
}
