using System;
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

internal enum OrbDrawerKind
{
    None = 0,
    Input = 1,
    Output = 2
}

// Primary Tray-First UI supporting two user-selectable layouts:
// 1) PanelLayout.Standard (392 DIP, default): clean Win11 Fluent 2 flyout with dual orbs, auto-reveal protocol rail,
//    real Hz telemetry, compact 3-row Direct audio card, and 2.5s A-tier mode switch guard.
// 2) PanelLayout.Orbs (272x188 resting): ultra-minimal pure dual-orb jewel with zero resting text;
//    clicking Back (Input) or Front (Output) orb expands a focused compact drawer downward while complex editors
//    open in the 448x552 side Companion window.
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
    readonly Grid frameLayout;

    // Header (Standard only)
    readonly Grid dragHeader;
    readonly Button profileButton;
    readonly ProtocolSwatch profileSwatch;
    readonly TextBlock profileNameText;
    readonly TextBlock profileAutoTag;
    internal readonly ToggleButton PinButton;
    readonly Button pauseButton;
    readonly FontIcon pauseIcon;
    readonly Button hideButton;

    // Pure-Orb hover/focus left rail + pinned dot indicator
    readonly StackPanel pureLeftRail;
    readonly Button purePauseBtn;
    readonly FontIcon purePauseIcon;
    readonly Button pureProfileBtn;
    readonly Button pureMoreBtn;
    readonly MenuFlyout pureMoreMenu;
    readonly ToggleMenuFlyoutItem purePinMenuItem;
    readonly FontIcon purePinBadge;

    // Hero Living Dual-Orb + Auto-Reveal Vertical Protocol Rail
    readonly Grid heroCanvasRow;
    internal readonly DualCircleOrb Orb;
    readonly StackPanel railPanel;
    OutputMode[] activeModes = [];
    Button[] railButtons = [];
    Border[] railRings = [];
    ProtocolSwatch[] railSwatches = [];
    bool railHovered;
    bool railFocused;
    bool orbOutputHovered;
    bool pureWindowHovered;
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer railHideTimer;

    // Standard Readout + 2.5s Candidate Banner
    readonly StackPanel readoutBlock;
    readonly TextBlock readoutIn;
    readonly TextBlock readoutOut;
    readonly StackPanel previewStatusLine;
    readonly TextBlock previewStatusText;
    readonly Button inlinePreviewBtn;

    readonly Border candidateBar;
    readonly TextBlock candidateText;
    readonly Button candidateConfirmBtn;
    readonly Button candidateCancelBtn;

    // Pure-Orb transient candidate badge (only visible during 2.5s countdown)
    readonly Border pureCandidatePill;
    readonly TextBlock pureCandidateText;

    // Standard Telemetry & HidHide Strip (HidHide collapsed in Direct/Keyboard/Paused/Waiting)
    readonly Grid telemetryRow;
    readonly ColumnDefinition telemetryShieldCol;
    readonly Border hwPill;
    readonly TextBlock hwText;
    readonly Button shieldPill;
    readonly FontIcon shieldGlyph;
    readonly TextBlock shieldText;

    internal readonly InfoBar Notice;

    // Standard Mode-Adaptive Inline Settings Cards
    readonly Border virtualCard;
    internal readonly PageSlider RumbleSlider;
    readonly TextBlock rumbleVal;
    readonly Button rumbleTestBtn;
    readonly PageSlider virtualSpeakerSlider;
    readonly TextBlock virtualSpeakerVal;
    readonly Button virtualMicBtn;
    readonly TextBlock touchStatusText;
    internal readonly Button MappingPopoutBtn;
    readonly TextBlock mappingBtnText;
    internal readonly Button FeelPopoutBtn;

    // Compact 3-row Direct Audio Card (Natural Chinese wording)
    readonly Border directCard;
    readonly StackPanel directUsbPanel;
    readonly TextBlock directBtOnlyText;
    readonly Border ch4Dot;
    readonly TextBlock ch4Text;
    readonly Button directPrimaryActionBtn;
    readonly Button directMoreBtn;
    readonly MenuFlyout directMoreMenu;
    readonly ToggleMenuFlyoutItem directAutoMuteMenuItem;
    readonly PageSlider directSpeakerSlider;
    readonly TextBlock directSpeakerVal;
    readonly Button direct100Btn;
    readonly Button directFollowBtn;
    readonly Button directMicBtn;
    long directTempStatusUntil;
    string directTempStatus = "";

    // Standard Keyboard Card
    readonly Border keyboardCard;
    readonly TextBlock kbdTriggerInfo;
    readonly Button kbdMicBtn;
    internal readonly Button KbdMappingPopoutBtn;
    readonly TextBlock kbdMapBtnText;
    readonly Button kbdPreviewBtn;

    // Pure-Orb Input (Hardware & Audio) Compact Drawer
    readonly Border pureInputDrawer;
    readonly TextBlock pureInTitle;
    readonly TextBlock pureInMeta;
    readonly Border pureInAudioBox;
    readonly TextBlock pureInAudioStatus;
    readonly Button pureInAudioActionBtn;
    readonly PageSlider pureInVolSlider;
    readonly TextBlock pureInVolVal;
    readonly Button pureInMicBtn;
    readonly Grid pureInHidRow;
    readonly TextBlock pureInHidText;
    readonly Button pureInHidBtn;
    readonly Button pureInOcBtn;

    // Pure-Orb Output Mode Compact Drawer
    readonly Border pureOutputDrawer;
    readonly TextBlock pureOutTitle;
    readonly Button pureOutProfileBtn;
    readonly Button pureOutDirectToggleBtn;
    readonly StackPanel pureOutVirtualPanel;
    readonly PageSlider pureOutRumbleSlider;
    readonly TextBlock pureOutRumbleVal;
    readonly Button pureOutRumbleTestBtn;
    readonly Button pureOutMapBtn;
    readonly Button pureOutFeelBtn;
    readonly StackPanel pureOutDirectPanel;
    readonly TextBlock pureOutDirectStatus;
    readonly Button pureOutDirectActionBtn;
    readonly Button pureOutDirectMicBtn;
    readonly StackPanel pureOutKbdPanel;
    readonly Button pureOutKbdMapBtn;
    readonly Button pureOutKbdPreviewBtn;

    // Standard Footer
    readonly Grid footer;
    internal readonly TextBlock SavedStatus;
    readonly Button radialBtn;
    readonly Button logBtn;
    internal readonly Button SettingsBtn;
    readonly Button moreBtn;
    readonly MenuFlyout moreMenu;

    bool syncing;
    bool dark = true;
    GlassLevel glassLevel = GlassLevel.High;
    PanelLayout layout = PanelLayout.Standard;
    OrbDrawerKind openDrawer = OrbDrawerKind.None;
    OutputMode lastVirtualMode = OutputMode.XInput;
    long lastRumbleShakeTick;
    long nextAudioCheckTick;
    long lastAudioDeviceGen = -1;
    int audioCheckSeq;
    bool checkingAudio;
    bool audioTestBusy;
    bool micToggleBusy;
    AudioHealth lastAudio = new(false, false, false, 0, 0, false, 0, false, false, false, false, "");

    Profile Edited => app.Edited;
    OutputMode CommittedMode => Edited.Mode;
    internal bool OutputReady { get; private set; }
    internal int RailCount => activeModes.Length;
    internal PanelLayout CurrentLayout => layout;
    internal OrbDrawerKind OpenDrawer => openDrawer;
    internal bool IsRailVisible => railPanel.Opacity > 0.5;

    internal QuickFlyout(App owner, Window host)
    {
        app = owner;
        window = host;

        backdrop = new GlassBackdrop(window, GlassRole.Flyout, dark, glassLevel);
        GlassBackdrop.ApplyChrome(App.Handle(window), dark);

        railHideTimer = window.DispatcherQueue.CreateTimer();
        railHideTimer.Interval = TimeSpan.FromMilliseconds(380);
        railHideTimer.IsRepeating = false;
        railHideTimer.Tick += (_, _) => UpdateRailVisibility();

        bloomLayer = new Border
        {
            CornerRadius = new CornerRadius(7),
            IsHitTestVisible = false
        };

        // ---- Standard Header (36 DIP) ----
        profileSwatch = new ProtocolSwatch(11, directBandWidth: 2.0, withGlint: false)
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        profileNameText = new TextBlock
        {
            Text = "全局默认",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 132,
            VerticalAlignment = VerticalAlignment.Center
        };
        profileAutoTag = new TextBlock
        {
            Text = "自动",
            FontSize = 10.5,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center
        };
        profileButton = new Button
        {
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 32,
            MaxWidth = 228,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    profileSwatch,
                    profileNameText,
                    profileAutoTag,
                    new FontIcon { Glyph = "\uE70D", FontFamily = IconFont, FontSize = 9, Opacity = 0.62, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(profileButton, "打开游戏自动方案弹出面板");
        ToolTipService.SetToolTip(profileButton, "切换、绑定或管理游戏自动方案");
        profileButton.Click += (_, _) =>
        {
            app.CancelModeCandidate();
            app.OpenCompanion(CompanionRoute.Profiles);
        };

        PinButton = new ToggleButton
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Content = new FontIcon { Glyph = "\uE718", FontFamily = IconFont, FontSize = 12.5 }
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
            CornerRadius = new CornerRadius(4),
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
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE8BB", FontFamily = IconFont, FontSize = 11 }
        };
        AutomationProperties.SetName(hideButton, "收至托盘");
        ToolTipService.SetToolTip(hideButton, "收至托盘");
        hideButton.Click += (_, _) => app.HideQuick();

        dragHeader = new Grid
        {
            Height = 36,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            ColumnSpacing = 4
        };
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition());
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.Children.Add(profileButton);
        var topRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { PinButton, pauseButton, hideButton }
        };
        Grid.SetColumn(topRight, 2);
        dragHeader.Children.Add(topRight);
        AttachWindowDrag(dragHeader);

        // ---- Pure-Orb Minimal Left Hover Action Rail ----
        purePauseIcon = new FontIcon { Glyph = "\uE769", FontFamily = IconFont, FontSize = 12 };
        purePauseBtn = MakeMiniRailBtn(purePauseIcon, "暂停 / 恢复", () => app.TogglePause());
        pureProfileBtn = MakeMiniRailBtn(new FontIcon { Glyph = "\uE7FC", FontFamily = IconFont, FontSize = 12 }, "游戏自动方案", () =>
        {
            app.CancelModeCandidate();
            app.OpenCompanion(CompanionRoute.Profiles);
        });

        pureMoreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        purePinMenuItem = new ToggleMenuFlyoutItem { Text = "固定并置顶" };
        purePinMenuItem.Click += (_, _) =>
        {
            bool next = purePinMenuItem.IsChecked;
            PinButton.IsChecked = next;
            app.Coordinator.SetPinned(next);
            UpdatePureChrome();
        };
        var pRadial = new MenuFlyoutItem { Text = "轮盘浮窗", Icon = new FontIcon { Glyph = "\uE762" } };
        pRadial.Click += (_, _) => app.ToggleRadialOverlay(fromGamepad: false);
        var pSettings = new MenuFlyoutItem { Text = "软件设置与 1000Hz", Icon = new FontIcon { Glyph = "\uE713" } };
        pSettings.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.SettingsGeneral); };
        var pLog = new MenuFlyoutItem { Text = "操作日志", Icon = new FontIcon { Glyph = "\uE81C" } };
        pLog.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Log); };
        var pSwitchStd = new MenuFlyoutItem { Text = "切换为标准面板", Icon = new FontIcon { Glyph = "\uE8A9" } };
        pSwitchStd.Click += (_, _) =>
        {
            app.Look.Layout = PanelLayout.Standard;
            app.ApplyAppearance();
        };
        var pQuit = new MenuFlyoutItem { Text = "退出 ControllerHelper", Icon = new FontIcon { Glyph = "\uE7E8" } };
        pQuit.Click += (_, _) => app.Quit();
        pureMoreMenu.Items.Add(purePinMenuItem);
        pureMoreMenu.Items.Add(pRadial);
        pureMoreMenu.Items.Add(pSettings);
        pureMoreMenu.Items.Add(pLog);
        pureMoreMenu.Items.Add(new MenuFlyoutSeparator());
        pureMoreMenu.Items.Add(pSwitchStd);
        pureMoreMenu.Items.Add(pQuit);

        pureMoreBtn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE712", FontFamily = IconFont, FontSize = 13 },
            Flyout = pureMoreMenu
        };
        AutomationProperties.SetName(pureMoreBtn, "更多选项");
        ToolTipService.SetToolTip(pureMoreBtn, "更多选项");

        pureLeftRail = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(4, 0, 0, 0),
            Opacity = 0,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) },
            Visibility = Visibility.Collapsed,
            Children = { purePauseBtn, pureProfileBtn, pureMoreBtn }
        };

        purePinBadge = new FontIcon
        {
            Glyph = "\uE840",
            FontFamily = IconFont,
            FontSize = 10,
            Opacity = 0.55,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, 4, 0, 0),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };

        // ---- Hero Living Dual-Orb + Auto-Reveal Vertical Protocol Rail ----
        Orb = new DualCircleOrb(OrbSize.Hero);
        Orb.OutputClicked += OnOutputOrbClicked;
        Orb.InputClicked += OnInputOrbClicked;
        Orb.ModeScrolled += OnOrbModeScrolled;
        Orb.OutputHoverChanged += hovered =>
        {
            orbOutputHovered = hovered;
            if (hovered)
            {
                railHideTimer.Stop();
                UpdateRailVisibility();
            }
            else
            {
                railHideTimer.Stop();
                railHideTimer.Start();
            }
        };

        railPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 4, 0),
            Opacity = 0,
            IsHitTestVisible = false,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) }
        };
        railPanel.PointerEntered += (_, _) =>
        {
            railHovered = true;
            railHideTimer.Stop();
            UpdateRailVisibility();
        };
        railPanel.PointerExited += (_, _) =>
        {
            railHovered = false;
            railHideTimer.Stop();
            railHideTimer.Start();
        };
        railPanel.GotFocus += (_, _) => { railFocused = true; UpdateRailVisibility(); };
        railPanel.LostFocus += (_, _) => { railFocused = false; railHideTimer.Start(); };
        RebuildProtocolRail(ProtocolTheme.StandardModes);

        heroCanvasRow = new Grid
        {
            Height = 160,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        heroCanvasRow.Children.Add(purePinBadge);
        heroCanvasRow.Children.Add(pureLeftRail);
        heroCanvasRow.Children.Add(Orb);
        heroCanvasRow.Children.Add(railPanel);
        AttachWindowDrag(heroCanvasRow);

        // ---- Standard Readout + Transient Preview / 2.5s Candidate Bar ----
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
                new TextBlock { Text = "→", FontSize = 13.5, Opacity = 0.45 },
                readoutOut
            }
        };

        previewStatusText = new TextBlock
        {
            FontSize = 11.5,
            Opacity = 0.72,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        inlinePreviewBtn = new Button
        {
            Content = "试玩",
            Padding = new Thickness(8, 2, 8, 2),
            MinHeight = 22,
            FontSize = 11,
            CornerRadius = new CornerRadius(4),
            Visibility = Visibility.Collapsed
        };
        inlinePreviewBtn.Click += (_, _) => app.TogglePreviewProfile();

        previewStatusLine = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Children = { previewStatusText, inlinePreviewBtn }
        };

        readoutBlock = new StackPanel { Spacing = 3, Children = { readoutLine, previewStatusLine } };

        // 2.5s A-tier Pending Mode Candidate Bar (Standard)
        candidateText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        candidateConfirmBtn = new Button
        {
            Content = "立即切换",
            Padding = new Thickness(9, 3, 9, 3),
            MinHeight = 26,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["AccentButtonStyle"]
        };
        candidateConfirmBtn.Click += (_, _) => app.ConfirmModeCandidateNow();

        candidateCancelBtn = new Button
        {
            Content = "取消",
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 26,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        candidateCancelBtn.Click += (_, _) => app.CancelModeCandidate();

        var candGrid = new Grid { ColumnSpacing = 6 };
        candGrid.ColumnDefinitions.Add(new ColumnDefinition());
        candGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        candGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        candGrid.Children.Add(candidateText);
        Grid.SetColumn(candidateConfirmBtn, 1);
        Grid.SetColumn(candidateCancelBtn, 2);
        candGrid.Children.Add(candidateConfirmBtn);
        candGrid.Children.Add(candidateCancelBtn);

        candidateBar = new Border
        {
            Padding = new Thickness(10, 6, 8, 6),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = candGrid
        };

        // Pure-Orb transient candidate badge (shown ONLY during 2.5s countdown in Orbs mode)
        pureCandidateText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        pureCandidatePill = new Border
        {
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = pureCandidateText
        };

        // ---- Standard Telemetry & HidHide Strip ----
        hwText = new TextBlock { Text = "等待手柄", FontSize = 12, Opacity = 0.84, TextTrimming = TextTrimming.CharacterEllipsis };
        hwPill = new Border
        {
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = hwText
        };

        shieldGlyph = new FontIcon { Glyph = "\uEA18", FontFamily = IconFont, FontSize = 11.5 };
        shieldText = new TextBlock { Text = "未隐藏", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        shieldPill = new Button
        {
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { shieldGlyph, shieldText } }
        };
        AutomationProperties.SetName(shieldPill, "切换实体手柄隐藏（HidHide）");
        ToolTipService.SetToolTip(shieldPill, "开启后在虚拟输出时自动隐藏实体手柄，避免游戏收到双输入");
        shieldPill.Click += async (_, _) => await ToggleHidHideAsync();

        telemetryRow = new Grid { ColumnSpacing = 8, MinHeight = 28 };
        telemetryRow.ColumnDefinitions.Add(new ColumnDefinition());
        telemetryShieldCol = new ColumnDefinition { Width = GridLength.Auto };
        telemetryRow.ColumnDefinitions.Add(telemetryShieldCol);
        telemetryRow.Children.Add(hwPill);
        Grid.SetColumn(shieldPill, 1);
        telemetryRow.Children.Add(shieldPill);

        Notice = new InfoBar
        {
            Visibility = Visibility.Collapsed,
            IsClosable = false,
            IsOpen = false,
            Severity = InfoBarSeverity.Warning
        };

        // ---- Standard Card 1: Virtual Mode (Xbox / DS4 / DS5) ----
        RumbleSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(RumbleSlider, "震动强度");
        rumbleVal = new TextBlock { Text = "80%", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        rumbleTestBtn = new Button
        {
            Content = "测试",
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(4),
            FontSize = 12
        };
        ToolTipService.SetToolTip(rumbleTestBtn, "发送短暂双侧震动测试");
        rumbleTestBtn.Click += (_, _) => TriggerVirtualRumbleTest();
        RumbleSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            rumbleVal.Text = v + "%";
            if (!syncing && Edited.Rumble != v)
            {
                Edited.Rumble = v;
                app.ChangeLive();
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
        AutomationProperties.SetName(virtualSpeakerSlider, "手柄音量");
        virtualSpeakerVal = new TextBlock { Text = "跟随", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        virtualMicBtn = CreateRealMicButton();
        virtualSpeakerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            virtualSpeakerVal.Text = v < 0 ? "跟随" : v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.ChangeLive();
            }
        };
        var vRow2 = MakeSliderActionRow("音量", virtualSpeakerSlider, virtualSpeakerVal, virtualMicBtn);

        touchStatusText = new TextBlock { Text = "触控板鼠标 · 关", FontSize = 12, Opacity = 0.78, VerticalAlignment = VerticalAlignment.Center };
        var touchEditBtn = new Button
        {
            Content = "调整 ›",
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 26,
            FontSize = 12,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        touchEditBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Feel); };
        var vRow3 = new Grid { ColumnSpacing = 8, MinHeight = 28 };
        vRow3.ColumnDefinitions.Add(new ColumnDefinition());
        vRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vRow3.Children.Add(touchStatusText);
        Grid.SetColumn(touchEditBtn, 1);
        vRow3.Children.Add(touchEditBtn);

        mappingBtnText = new TextBlock { Text = "按键与摇杆配置", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        MappingPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE765", mappingBtnText)
        };
        AutomationProperties.SetName(MappingPopoutBtn, "打开按键与摇杆配置弹出菜单");
        MappingPopoutBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Mapping); };

        FeelPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE9E9", new TextBlock { Text = "高级手感", FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center })
        };
        AutomationProperties.SetName(FeelPopoutBtn, "打开高级手感弹出菜单");
        FeelPopoutBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Feel); };

        var vRow4 = new Grid { ColumnSpacing = 8 };
        vRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        vRow4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        vRow4.Children.Add(MappingPopoutBtn);
        Grid.SetColumn(FeelPopoutBtn, 1);
        vRow4.Children.Add(FeelPopoutBtn);

        virtualCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 7, Children = { vRow1, vRow2, vRow3, vRow4 } }
        };

        // ---- Standard Card 2: Direct Mode (Compact 3-Row Natural Chinese Audio Card) ----
        ch4Dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        ch4Text = new TextBlock { Text = "正在检查声音…", FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

        directPrimaryActionBtn = new Button
        {
            Content = "测试左右振动",
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 30,
            FontSize = 12,
            CornerRadius = new CornerRadius(4)
        };
        directPrimaryActionBtn.Click += async (_, _) => await OnDirectPrimaryActionAsync();

        directMoreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var dChimeItem = new MenuFlyoutItem { Text = "试听扬声器", Icon = new FontIcon { Glyph = "\uE767" } };
        dChimeItem.Click += async (_, _) => await RunSpeakerChimeAsync();
        var dRefreshItem = new MenuFlyoutItem { Text = "重新检测", Icon = new FontIcon { Glyph = "\uE72C" } };
        dRefreshItem.Click += (_, _) => { directTempStatusUntil = 0; nextAudioCheckTick = 0; RefreshAudioHealthAsync(force: true); };
        var dSoundItem = new MenuFlyoutItem { Text = "打开 Windows 声音设置", Icon = new FontIcon { Glyph = "\uE713" } };
        dSoundItem.Click += (_, _) => OpenWindowsSound();
        directAutoMuteMenuItem = new ToggleMenuFlyoutItem { Text = "方案生效时自动静音麦克风" };
        directAutoMuteMenuItem.Click += (_, _) =>
        {
            Edited.MuteMic = directAutoMuteMenuItem.IsChecked;
            app.ChangeLive();
            Sync();
        };
        directMoreMenu.Items.Add(dChimeItem);
        directMoreMenu.Items.Add(dRefreshItem);
        directMoreMenu.Items.Add(dSoundItem);
        directMoreMenu.Items.Add(new MenuFlyoutSeparator());
        directMoreMenu.Items.Add(directAutoMuteMenuItem);

        directMoreBtn = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE712", FontFamily = IconFont, FontSize = 13 },
            Flyout = directMoreMenu
        };
        AutomationProperties.SetName(directMoreBtn, "更多声音选项");

        var dRow1 = new Grid { ColumnSpacing = 6, MinHeight = 32 };
        dRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow1.ColumnDefinitions.Add(new ColumnDefinition());
        dRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow1.Children.Add(ch4Dot);
        Grid.SetColumn(ch4Text, 1);
        Grid.SetColumn(directPrimaryActionBtn, 2);
        Grid.SetColumn(directMoreBtn, 3);
        dRow1.Children.Add(ch4Text);
        dRow1.Children.Add(directPrimaryActionBtn);
        dRow1.Children.Add(directMoreBtn);

        directSpeakerSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = 100, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(directSpeakerSlider, "手柄音量（同时影响扬声器和原生振动）");
        ToolTipService.SetToolTip(directSpeakerSlider, "同时影响手柄扬声器和原生振动强度");
        directSpeakerVal = new TextBlock { Text = "—", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        direct100Btn = new Button
        {
            Content = "100%",
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 28,
            FontSize = 12,
            CornerRadius = new CornerRadius(4)
        };
        ToolTipService.SetToolTip(direct100Btn, "将手柄音量设为 100%");
        direct100Btn.Click += (_, _) =>
        {
            Edited.Speaker = 100;
            app.ChangeLive();
            Sync();
            nextAudioCheckTick = Environment.TickCount64 + 350;
        };
        directSpeakerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            directSpeakerVal.Text = v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.ChangeLive();
                UpdateDirectFollowStyle();
            }
        };

        var dRow2 = new Grid { ColumnSpacing = 8, MinHeight = 32 };
        dRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow2.ColumnDefinitions.Add(new ColumnDefinition());
        dRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        dRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow2.Children.Add(new TextBlock { Text = "手柄音量", FontSize = 12.5, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(directSpeakerSlider, 1);
        Grid.SetColumn(directSpeakerVal, 2);
        Grid.SetColumn(direct100Btn, 3);
        dRow2.Children.Add(directSpeakerSlider);
        dRow2.Children.Add(directSpeakerVal);
        dRow2.Children.Add(direct100Btn);

        directFollowBtn = new Button
        {
            Content = "跟随系统",
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 30,
            FontSize = 12,
            CornerRadius = new CornerRadius(4)
        };
        ToolTipService.SetToolTip(directFollowBtn, "停止接管手柄音量，交还 Windows 系统音量");
        directFollowBtn.Click += (_, _) =>
        {
            Edited.Speaker = -1;
            app.ChangeLive();
            Sync();
            nextAudioCheckTick = Environment.TickCount64 + 350;
        };
        directMicBtn = CreateRealMicButton();

        var dRow3 = new Grid { ColumnSpacing = 8, MinHeight = 32 };
        dRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow3.ColumnDefinitions.Add(new ColumnDefinition());
        dRow3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dRow3.Children.Add(directFollowBtn);
        Grid.SetColumn(directMicBtn, 2);
        dRow3.Children.Add(directMicBtn);

        directUsbPanel = new StackPanel { Spacing = 6, Children = { dRow1, dRow2, dRow3 } };
        directBtOnlyText = new TextBlock
        {
            Text = "用 USB 连接可设置手柄声音与原生振动",
            FontSize = 12,
            Opacity = 0.78,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4),
            Visibility = Visibility.Collapsed
        };

        directCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Children = { directUsbPanel, directBtOnlyText } }
        };

        // ---- Standard Card 3: Keyboard Mode ----
        kbdTriggerInfo = new TextBlock { Text = "扳机触发死区 · 3%", FontSize = 12.5, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center };
        kbdMicBtn = CreateRealMicButton();
        var kRow1 = new Grid { ColumnSpacing = 8, MinHeight = 32 };
        kRow1.ColumnDefinitions.Add(new ColumnDefinition());
        kRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        kRow1.Children.Add(kbdTriggerInfo);
        Grid.SetColumn(kbdMicBtn, 1);
        kRow1.Children.Add(kbdMicBtn);

        kbdMapBtnText = new TextBlock { Text = "键盘映射配置", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        KbdMappingPopoutBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE765", kbdMapBtnText)
        };
        KbdMappingPopoutBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.KeyboardMapping); };

        kbdPreviewBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE9D2", new TextBlock { Text = "扳机与预览", FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center })
        };
        kbdPreviewBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Axes); };

        var kRow2 = new Grid { ColumnSpacing = 8 };
        kRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        kRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        kRow2.Children.Add(KbdMappingPopoutBtn);
        Grid.SetColumn(kbdPreviewBtn, 1);
        kRow2.Children.Add(kbdPreviewBtn);

        keyboardCard = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 8, Children = { kRow1, kRow2 } }
        };

        // ---- Pure-Orb Compact Drawer A: Input / Hardware & Audio (Back Orb) ----
        pureInTitle = new TextBlock { Text = "等待手柄", FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        pureInMeta = new TextBlock { Text = "USB · —", FontSize = 11.5, Opacity = 0.72, TextTrimming = TextTrimming.CharacterEllipsis };

        pureInAudioStatus = new TextBlock { Text = "正在检查声音…", FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        pureInAudioActionBtn = new Button { Content = "测振动", Padding = new Thickness(8, 3, 8, 3), MinHeight = 26, FontSize = 11.5, CornerRadius = new CornerRadius(4) };
        pureInAudioActionBtn.Click += async (_, _) => await OnDirectPrimaryActionAsync();
        var piAudioHead = new Grid { ColumnSpacing = 6 };
        piAudioHead.ColumnDefinitions.Add(new ColumnDefinition());
        piAudioHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        piAudioHead.Children.Add(pureInAudioStatus);
        Grid.SetColumn(pureInAudioActionBtn, 1);
        piAudioHead.Children.Add(pureInAudioActionBtn);

        pureInVolSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = 100, VerticalAlignment = VerticalAlignment.Center };
        pureInVolVal = new TextBlock { Text = "—", FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        pureInVolSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            pureInVolVal.Text = v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.ChangeLive();
            }
        };
        var piVolRow = new Grid { ColumnSpacing = 6 };
        piVolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        piVolRow.ColumnDefinitions.Add(new ColumnDefinition());
        piVolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        piVolRow.Children.Add(new TextBlock { Text = "音量", FontSize = 12, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(pureInVolSlider, 1);
        Grid.SetColumn(pureInVolVal, 2);
        piVolRow.Children.Add(pureInVolSlider);
        piVolRow.Children.Add(pureInVolVal);

        pureInMicBtn = CreateRealMicButton();
        pureInMicBtn.HorizontalAlignment = HorizontalAlignment.Stretch;

        pureInAudioBox = new Border
        {
            Padding = new Thickness(9, 8, 9, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 6, Children = { piAudioHead, piVolRow, pureInMicBtn } }
        };

        pureInHidText = new TextBlock { Text = "实体手柄未隐藏", FontSize = 12, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center };
        pureInHidBtn = new Button { Content = "切换", Padding = new Thickness(8, 3, 8, 3), MinHeight = 26, FontSize = 11.5, CornerRadius = new CornerRadius(4) };
        pureInHidBtn.Click += async (_, _) => await ToggleHidHideAsync();
        pureInHidRow = new Grid { ColumnSpacing = 6 };
        pureInHidRow.ColumnDefinitions.Add(new ColumnDefinition());
        pureInHidRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pureInHidRow.Children.Add(pureInHidText);
        Grid.SetColumn(pureInHidBtn, 1);
        pureInHidRow.Children.Add(pureInHidBtn);

        pureInOcBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 5, 8, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = MakePopoutBtnContent("\uE9D9", new TextBlock { Text = "USB 1000Hz 与驱动设置", FontSize = 12, VerticalAlignment = VerticalAlignment.Center })
        };
        pureInOcBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.SettingsDrivers); };

        pureInputDrawer = new Border
        {
            Padding = new Thickness(10, 9, 10, 9),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 7, Children = { new StackPanel { Spacing = 1, Children = { pureInTitle, pureInMeta } }, pureInAudioBox, pureInHidRow, pureInOcBtn } }
        };

        // ---- Pure-Orb Compact Drawer B: Output Mode Controls (Front Orb) ----
        pureOutTitle = new TextBlock { Text = "Xbox 360", FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        pureOutProfileBtn = new Button
        {
            Content = "全局默认 ›",
            Padding = new Thickness(7, 2, 7, 2),
            MinHeight = 24,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        pureOutProfileBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Profiles); };
        var poHead = new Grid { ColumnSpacing = 6 };
        poHead.ColumnDefinitions.Add(new ColumnDefinition());
        poHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        poHead.Children.Add(pureOutTitle);
        Grid.SetColumn(pureOutProfileBtn, 1);
        poHead.Children.Add(pureOutProfileBtn);

        pureOutDirectToggleBtn = new Button
        {
            Content = "切到原生直连",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 28,
            FontSize = 12,
            CornerRadius = new CornerRadius(4)
        };
        pureOutDirectToggleBtn.Click += (_, _) => OnDirectShortcutClicked();

        pureOutRumbleSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        pureOutRumbleVal = new TextBlock { Text = "80%", FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        pureOutRumbleTestBtn = new Button { Content = "测", Padding = new Thickness(8, 3, 8, 3), MinHeight = 26, FontSize = 11.5, CornerRadius = new CornerRadius(4) };
        pureOutRumbleTestBtn.Click += (_, _) => TriggerVirtualRumbleTest();
        pureOutRumbleSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            pureOutRumbleVal.Text = v + "%";
            if (!syncing && Edited.Rumble != v)
            {
                Edited.Rumble = v;
                app.ChangeLive();
            }
        };
        var poRumRow = MakeSliderActionRow("震动", pureOutRumbleSlider, pureOutRumbleVal, pureOutRumbleTestBtn);

        pureOutMapBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 5, 8, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE765", new TextBlock { Text = "按键与摇杆配置", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center })
        };
        pureOutMapBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Mapping); };

        pureOutFeelBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 5, 8, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE9E9", new TextBlock { Text = "高级手感", FontSize = 12, VerticalAlignment = VerticalAlignment.Center })
        };
        pureOutFeelBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Feel); };

        pureOutVirtualPanel = new StackPanel { Spacing = 6, Children = { poRumRow, pureOutMapBtn, pureOutFeelBtn } };

        pureOutDirectStatus = new TextBlock { Text = "手柄直通原生游戏", FontSize = 12, Opacity = 0.84, TextWrapping = TextWrapping.Wrap };
        pureOutDirectActionBtn = new Button { Content = "测试左右振动", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28, FontSize = 12, CornerRadius = new CornerRadius(4) };
        pureOutDirectActionBtn.Click += async (_, _) => await OnDirectPrimaryActionAsync();
        pureOutDirectMicBtn = CreateRealMicButton();
        pureOutDirectMicBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        pureOutDirectPanel = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed, Children = { pureOutDirectStatus, pureOutDirectActionBtn, pureOutDirectMicBtn } };

        pureOutKbdMapBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 5, 8, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE765", new TextBlock { Text = "键盘映射配置", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center })
        };
        pureOutKbdMapBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.KeyboardMapping); };
        pureOutKbdPreviewBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 5, 8, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            Content = MakePopoutBtnContent("\uE9D2", new TextBlock { Text = "扳机与预览", FontSize = 12, VerticalAlignment = VerticalAlignment.Center })
        };
        pureOutKbdPreviewBtn.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Axes); };
        pureOutKbdPanel = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed, Children = { pureOutKbdMapBtn, pureOutKbdPreviewBtn } };

        pureOutputDrawer = new Border
        {
            Padding = new Thickness(10, 9, 10, 9),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 7, Children = { poHead, pureOutDirectToggleBtn, pureOutVirtualPanel, pureOutDirectPanel, pureOutKbdPanel } }
        };

        // ---- Standard Footer (34 DIP) ----
        SavedStatus = new TextBlock
        {
            Text = "已保存",
            FontSize = 11.5,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        radialBtn = FooterGlyph("\uE762", "打开极坐标轮盘浮窗", () => app.ToggleRadialOverlay(fromGamepad: false));
        logBtn = FooterGlyph("\uE81C", "操作日志", () => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.Log); });
        SettingsBtn = FooterGlyph("\uE713", "软件设置与 1000Hz 超频", () => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.SettingsGeneral); });

        moreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        var retryItem = new MenuFlyoutItem { Text = "重新连接手柄", Icon = new FontIcon { Glyph = "\uE72C" } };
        retryItem.Click += (_, _) => { if (app.engine != null) app.engine.Restart = true; app.RefreshInfo(); };
        var driversItem = new MenuFlyoutItem { Text = "驱动与 1000Hz 超频", Icon = new FontIcon { Glyph = "\uE9D9" } };
        driversItem.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.SettingsDrivers); };
        var layoutItem = new MenuFlyoutItem { Text = "切换为纯双圆极简模式", Icon = new FontIcon { Glyph = "\uE73F" } };
        layoutItem.Click += (_, _) =>
        {
            app.Look.Layout = PanelLayout.Orbs;
            app.ApplyAppearance();
        };
        var appearItem = new MenuFlyoutItem { Text = "外观与关于", Icon = new FontIcon { Glyph = "\uE790" } };
        appearItem.Click += (_, _) => { app.CancelModeCandidate(); app.OpenCompanion(CompanionRoute.SettingsAbout); };
        var quitItem = new MenuFlyoutItem { Text = "退出 ControllerHelper", Icon = new FontIcon { Glyph = "\uE7E8" } };
        quitItem.Click += (_, _) => app.Quit();
        moreMenu.Items.Add(retryItem);
        moreMenu.Items.Add(driversItem);
        moreMenu.Items.Add(layoutItem);
        moreMenu.Items.Add(appearItem);
        moreMenu.Items.Add(new MenuFlyoutSeparator());
        moreMenu.Items.Add(quitItem);

        moreBtn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE712", FontFamily = IconFont, FontSize = 14 },
            Flyout = moreMenu
        };
        AutomationProperties.SetName(moreBtn, "更多操作");
        ToolTipService.SetToolTip(moreBtn, "更多操作");

        footer = new Grid { Height = 34, Margin = new Thickness(0, 2, 0, 0) };
        footer.Children.Add(SavedStatus);
        footer.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { radialBtn, logBtn, SettingsBtn, moreBtn }
        });

        var middleStack = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                heroCanvasRow,
                pureCandidatePill,
                readoutBlock,
                candidateBar,
                telemetryRow,
                Notice,
                virtualCard,
                directCard,
                keyboardCard,
                pureInputDrawer,
                pureOutputDrawer
            }
        };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Content = middleStack
        };

        frameLayout = new Grid { RowSpacing = 6, Padding = new Thickness(16, 10, 16, 10) };
        frameLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frameLayout.RowDefinitions.Add(new RowDefinition());
        frameLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frameLayout.Children.Add(dragHeader);
        Grid.SetRow(scroller, 1);
        frameLayout.Children.Add(scroller);
        Grid.SetRow(footer, 2);
        frameLayout.Children.Add(footer);

        rootGrid = new Grid { Children = { bloomLayer, frameLayout } };
        rootGrid.PointerEntered += (_, _) => { pureWindowHovered = true; UpdatePureChrome(); };
        rootGrid.PointerExited += (_, _) => { pureWindowHovered = false; UpdatePureChrome(); };
        rootGrid.GotFocus += (_, _) => UpdatePureChrome();
        rootGrid.LostFocus += (_, _) => UpdatePureChrome();

        shellBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = rootGrid
        };
        Content = shellBorder;

        KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && app.ModeCandidate.Active && !app.Busy)
            {
                app.ConfirmModeCandidateNow();
                e.Handled = true;
                return;
            }
            if (e.Key == VirtualKey.Escape && !app.Busy && !moreMenu.IsOpen && !pureMoreMenu.IsOpen && !directMoreMenu.IsOpen)
            {
                if (app.ModeCandidate.Active)
                {
                    app.CancelModeCandidate();
                    e.Handled = true;
                    return;
                }
                if (app.Coordinator.IsCompanionVisible)
                {
                    app.Coordinator.CloseCompanion();
                    e.Handled = true;
                    return;
                }
                if (layout == PanelLayout.Orbs && openDrawer != OrbDrawerKind.None)
                {
                    SetPureDrawer(OrbDrawerKind.None);
                    e.Handled = true;
                    return;
                }
                app.HideQuick();
                e.Handled = true;
            }
        };

        ApplyLook(dark, glassLevel, layout);
        Loaded += (_, _) =>
        {
            if (XamlRoot != null)
                shellBorder.BorderThickness = GlassBackdrop.HairlineThickness(XamlRoot.RasterizationScale);
        };
    }

    void AttachWindowDrag(FrameworkElement el)
    {
        el.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, el) && e.GetCurrentPoint(el).Properties.IsLeftButtonPressed)
            {
                Shell.ReleaseCapture();
                Shell.SendMessage(App.Handle(window), 0xA1, 2, 0);
                app.Coordinator.SyncCompanionPosition();
                e.Handled = true;
            }
        };
    }

    static Button MakeMiniRailBtn(IconElement icon, string tip, Action click)
    {
        var b = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = icon
        };
        AutomationProperties.SetName(b, tip);
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    static Grid MakeSliderActionRow(string label, PageSlider slider, TextBlock valueText, FrameworkElement trailing)
    {
        var row = new Grid { ColumnSpacing = 7, MinHeight = 32 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Opacity = 0.84, VerticalAlignment = VerticalAlignment.Center });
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

    Button CreateRealMicButton()
    {
        var btn = new Button
        {
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 30,
            CornerRadius = new CornerRadius(4),
            FontSize = 12
        };
        ToolTipService.SetToolTip(btn, "点击直接切换手柄 USB 麦克风静音状态");
        btn.Click += async (_, _) => await ToggleRealMicAsync();
        return btn;
    }

    static Button FooterGlyph(string glyph, string tip, Action click)
    {
        var btn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 13.5 }
        };
        AutomationProperties.SetName(btn, tip);
        ToolTipService.SetToolTip(btn, tip);
        btn.Click += (_, _) => click();
        return btn;
    }

    // ---- Auto-Reveal Vertical 4/5-Dot Protocol Rail ----

    internal void SetRailRevealForTesting(bool reveal)
    {
        orbOutputHovered = reveal;
        UpdateRailVisibility();
    }

    void UpdateRailVisibility()
    {
        bool show = orbOutputHovered || railHovered || railFocused || app.ModeCandidate.Active;
        railPanel.Opacity = show ? 1.0 : 0.0;
        railPanel.IsHitTestVisible = show;
    }

    void UpdatePureChrome()
    {
        bool isOrbs = layout == PanelLayout.Orbs;
        pureLeftRail.Visibility = isOrbs ? Visibility.Visible : Visibility.Collapsed;
        bool showLeft = isOrbs && (pureWindowHovered || pureMoreMenu.IsOpen || openDrawer != OrbDrawerKind.None);
        pureLeftRail.Opacity = showLeft ? 1.0 : 0.0;
        pureLeftRail.IsHitTestVisible = showLeft;

        bool pinned = app.Coordinator?.IsPinned == true;
        purePinMenuItem.IsChecked = pinned;
        purePinBadge.Visibility = isOrbs && pinned && !showLeft ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void SetPureDrawer(OrbDrawerKind drawer)
    {
        if (layout != PanelLayout.Orbs) drawer = OrbDrawerKind.None;
        if (openDrawer == drawer) return;
        openDrawer = drawer;
        if (drawer != OrbDrawerKind.None) nextAudioCheckTick = 0;
        ApplyLayoutChrome();
        Sync();
        Render(app.CurrentStatusSnapshot, app.CurrentWarningText);
    }

    internal void OnPrimaryOpened()
    {
        Orb.ResetPointerState();
        orbOutputHovered = false;
        railHovered = false;
        railFocused = false;
        if (layout == PanelLayout.Orbs) openDrawer = OrbDrawerKind.None;
        UpdateRailVisibility();
        ApplyLayoutChrome();
        nextAudioCheckTick = 0;
        Sync();
        Render(app.CurrentStatusSnapshot, app.CurrentWarningText);
    }

    internal void OnPrimaryHidden()
    {
        Orb.ResetPointerState();
        orbOutputHovered = false;
        railHovered = false;
        railFocused = false;
        pureWindowHovered = false;
        if (layout == PanelLayout.Orbs) openDrawer = OrbDrawerKind.None;
        UpdateRailVisibility();
        UpdatePureChrome();
    }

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
                Height = 30,
                MinWidth = 32,
                MinHeight = 30,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(15),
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

    // Choice 3A: Both scrolling and clicking a protocol dot share the 2.5s A-tier candidate countdown;
    // clicking the already-pending candidate dot a second time confirms immediately!
    void SelectFromRail(int targetIdx)
    {
        if (targetIdx < 0 || targetIdx >= activeModes.Length || app.Paused) return;
        var chosen = activeModes[targetIdx];
        if (app.ModeCandidate.Active && app.ModeCandidate.TargetMode == chosen)
        {
            app.ConfirmModeCandidateNow();
            return;
        }
        var currentDisplayed = app.ModeCandidate.Active ? app.ModeCandidate.TargetMode : CommittedMode;
        int curIdx = Array.IndexOf(activeModes, currentDisplayed);
        int dir = curIdx < 0 || targetIdx >= curIdx ? 1 : -1;
        app.StepModeCandidate(chosen, dir, fromTray: false);
    }

    void OnOrbModeScrolled(int steps)
    {
        if (activeModes.Length == 0 || steps == 0 || app.Paused) return;
        var baseMode = app.ModeCandidate.Active ? app.ModeCandidate.TargetMode : CommittedMode;
        int cur = Array.IndexOf(activeModes, baseMode);
        int nextIdx = cur < 0
            ? (steps > 0 ? 0 : activeModes.Length - 1)
            : ((cur + steps) % activeModes.Length + activeModes.Length) % activeModes.Length;
        var nextMode = activeModes[nextIdx];
        int dir = steps > 0 ? 1 : -1;
        app.StepModeCandidate(nextMode, dir, fromTray: false);
    }

    void OnOutputOrbClicked()
    {
        // Rule: if a 2.5s mode candidate is active, clicking the Front Orb confirms ONCE and swallows the click.
        if (app.ModeCandidate.Active)
        {
            app.ConfirmModeCandidateNow();
            return;
        }

        if (layout == PanelLayout.Orbs)
        {
            SetPureDrawer(openDrawer == OrbDrawerKind.Output ? OrbDrawerKind.None : OrbDrawerKind.Output);
            return;
        }

        OnDirectShortcutClicked();
    }

    void OnDirectShortcutClicked()
    {
        if (app.Paused)
        {
            app.TogglePause();
            return;
        }
        OutputMode next = CommittedMode == OutputMode.Direct ? lastVirtualMode : OutputMode.Direct;
        if (!activeModes.Contains(next)) next = activeModes.FirstOrDefault(m => m != OutputMode.Direct);
        int curIdx = Array.IndexOf(activeModes, CommittedMode);
        int nextIdx = Array.IndexOf(activeModes, next);
        int dir = curIdx >= 0 && nextIdx >= 0 && nextIdx < curIdx ? -1 : 1;
        app.StepModeCandidate(next, dir, fromTray: false);
    }

    void OnInputOrbClicked()
    {
        if (layout == PanelLayout.Orbs)
        {
            SetPureDrawer(openDrawer == OrbDrawerKind.Input ? OrbDrawerKind.None : OrbDrawerKind.Input);
            return;
        }
        // In Standard mode, clicking Back Orb opens hardware/drivers popout instead of surprise-vibrating the pad.
        app.CancelModeCandidate();
        app.OpenCompanion(CompanionRoute.SettingsDrivers);
    }

    internal void PreviewOrbTransition(OutputMode nextMode, int dir)
    {
        Orb.TransitionOutputMode(nextMode, dir);
        lastVisualKey = default;
        UpdateRailVisibility();
        Render(app.CurrentStatusSnapshot, app.CurrentWarningText);
    }

    internal void RefreshCandidateVisuals()
    {
        var cand = app.ModeCandidate;
        long now = Environment.TickCount64;
        if (cand.Active && !app.Paused)
        {
            double frac = cand.RemainingFraction(now);
            double secs = cand.RemainingSeconds(now);
            Orb.SetCountdown(frac, active: true);
            string targetName = ProtocolTheme.OutputFullName(cand.TargetMode);
            candidateText.Text = $"将切到 {targetName} · {secs:0.0} 秒";
            pureCandidateText.Text = $"→ {targetName} · {secs:0.0}s";
            candidateBar.Visibility = layout == PanelLayout.Standard ? Visibility.Visible : Visibility.Collapsed;
            pureCandidatePill.Visibility = layout == PanelLayout.Orbs ? Visibility.Visible : Visibility.Collapsed;
            UpdateRailVisibility();
        }
        else
        {
            Orb.SetCountdown(0, active: false);
            candidateBar.Visibility = Visibility.Collapsed;
            pureCandidatePill.Visibility = Visibility.Collapsed;
            UpdateRailVisibility();
        }
    }

    internal void OnCandidateCanceled()
    {
        Orb.SetCountdown(0, active: false);
        lastVisualKey = default;
        candidateBar.Visibility = Visibility.Collapsed;
        pureCandidatePill.Visibility = Visibility.Collapsed;
        UpdateRailVisibility();
        Sync();
        Render(app.CurrentStatusSnapshot, app.CurrentWarningText);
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
        try
        {
            AudioGuard.OpenSoundControlPanel();
            SetDirectTempStatus("请在播放页选中手柄扬声器 → 配置 → 四声道", 6500);
        }
        catch (Exception ex)
        {
            SetDirectTempStatus("无法打开声音设置：" + ex.Message, 4000);
        }
    }

    async Task OnDirectPrimaryActionAsync()
    {
        if (!lastAudio.Found || lastAudio.RenderState == EndpointState.Missing)
        {
            OpenWindowsSound();
            return;
        }
        if (lastAudio.RenderState == EndpointState.Ambiguous)
        {
            SetDirectTempStatus("请只连接一只 DualSense 手柄后再测试", 4000);
            return;
        }
        if (lastAudio.InspectFailed)
        {
            nextAudioCheckTick = 0;
            RefreshAudioHealthAsync(force: true);
            return;
        }
        if (!lastAudio.Quadraphonic)
        {
            OpenWindowsSound();
            return;
        }
        await RunQuadHapticTestAsync();
    }

    void SetDirectTempStatus(string msg, int durationMs = 4200)
    {
        directTempStatus = msg;
        directTempStatusUntil = Environment.TickCount64 + durationMs;
        ApplyAudioHealth();
    }

    async Task ToggleRealMicAsync()
    {
        if (micToggleBusy || App.Testing) return;
        micToggleBusy = true;
        try
        {
            // Choice 4A: explicit user action toggles the real DualSense USB capture endpoint mute state.
            bool targetMute = lastAudio.CaptureState == EndpointState.Unique && lastAudio.MicMuteValid
                ? !lastAudio.MicMuted
                : !Edited.MuteMic;
            var res = await Task.Run(() => AudioGuard.SetMicMuteExplicit(targetMute));
            if (res.Ok)
            {
                app.engine?.NotifyManualMicToggle();
                lastAudio = lastAudio with { CaptureState = EndpointState.Unique, HasCapture = true, MicMuteValid = true, MicMuted = res.Muted };
                if (res.Muted)
                {
                    app.NotifyHud("手柄麦克风已静音", Edited.Title);
                }
                else
                {
                    app.NotifyHud("手柄麦克风已开启", Edited.MuteMic ? "本次取消静音（不改自动静音偏好）" : Edited.Title);
                }
                ApplyMicButtons();
            }
            else
            {
                SetDirectTempStatus(res.Message, 3800);
            }
        }
        finally
        {
            micToggleBusy = false;
        }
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
            if (!await app.ConfirmAsync(XamlRoot, RequestedTheme, "开启实体手柄隐藏",
                "允许 ControllerHelper 在虚拟输出时通过 HidHide 自动隐藏实体手柄，避免游戏收到双输入？已有白名单程序不受影响。"))
                return;
        }
        app.SetManage(!app.Manage);
    }

    async Task RunQuadHapticTestAsync()
    {
        if (App.Testing || audioTestBusy) return;
        audioTestBusy = true;
        directPrimaryActionBtn.IsEnabled = false;
        pureInAudioActionBtn.IsEnabled = false;
        pureOutDirectActionBtn.IsEnabled = false;
        SetDirectTempStatus("正在发送先左后右振动…", 3500);
        Orb.FireSignalPulse(false);
        try
        {
            string msg = await Task.Run(AudioGuard.PlayQuadHapticsTest);
            SetDirectTempStatus(msg, 4500);
        }
        catch (Exception ex) { SetDirectTempStatus("振动测试失败：" + ex.Message, 4500); }
        finally
        {
            audioTestBusy = false;
            directPrimaryActionBtn.IsEnabled = true;
            pureInAudioActionBtn.IsEnabled = true;
            pureOutDirectActionBtn.IsEnabled = true;
        }
    }

    async Task RunSpeakerChimeAsync()
    {
        if (App.Testing || audioTestBusy) return;
        audioTestBusy = true;
        SetDirectTempStatus("正在试听手柄扬声器…", 3500);
        try
        {
            string msg = await Task.Run(AudioGuard.PlaySpeakerChime);
            SetDirectTempStatus(msg, 3500);
        }
        catch (Exception ex) { SetDirectTempStatus("试听失败：" + ex.Message, 3500); }
        finally { audioTestBusy = false; }
    }

    async void RefreshAudioHealthAsync(bool force = false)
    {
        if (checkingAudio || App.Testing) return;
        checkingAudio = true;
        int seq = ++audioCheckSeq;
        long devGen = app.CurrentStatusSnapshot.DeviceGeneration;
        try
        {
            var result = await Task.Run(AudioGuard.Inspect);
            if (seq != audioCheckSeq) return;
            if (!force && devGen != app.CurrentStatusSnapshot.DeviceGeneration) return;
            lastAudio = result;
            lastAudioDeviceGen = devGen;
            ApplyAudioHealth();
            ApplyMicButtons();
            if (!syncing && Edited.Speaker < 0 && lastAudio.RenderState == EndpointState.Unique && lastAudio.VolumeValid)
            {
                syncing = true;
                directSpeakerSlider.Value = lastAudio.VolumePercent;
                directSpeakerVal.Text = lastAudio.VolumePercent + "%";
                pureInVolSlider.Value = lastAudio.VolumePercent;
                pureInVolVal.Text = lastAudio.VolumePercent + "%";
                syncing = false;
            }
        }
        catch { }
        finally { checkingAudio = false; }
    }

    void ApplyAudioHealth()
    {
        bool tempActive = Environment.TickCount64 < directTempStatusUntil && !string.IsNullOrEmpty(directTempStatus);
        if (tempActive)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.DS5);
            ch4Text.Text = directTempStatus;
            pureInAudioStatus.Text = directTempStatus;
            pureOutDirectStatus.Text = directTempStatus;
            return;
        }

        if (lastAudio.InspectFailed)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = "暂时无法读取声音设置";
            directPrimaryActionBtn.Content = "重试";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        }
        else if (lastAudio.RenderState == EndpointState.Ambiguous)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = "检测到多个手柄扬声器";
            directPrimaryActionBtn.Content = "请只连一只";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        }
        else if (lastAudio.RenderState != EndpointState.Unique)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.MutedGray);
            ch4Text.Text = "未找到手柄扬声器";
            directPrimaryActionBtn.Content = "声音设置";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        }
        else if (!lastAudio.Quadraphonic)
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = lastAudio.Channels == 2 ? "当前为双声道" : $"当前 {lastAudio.Channels} 声道（需设四声道）";
            directPrimaryActionBtn.Content = "设置四声道 ↗";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        }
        else if (lastAudio.RenderMuted || (lastAudio.VolumeValid && lastAudio.VolumePercent == 0))
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = lastAudio.RenderMuted ? "手柄扬声器已静音" : "手柄音量为 0%";
            directPrimaryActionBtn.Content = "测试左右振动";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        }
        else
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.XInput);
            ch4Text.Text = lastAudio.ChannelMask == 0u ? "检测到 4 声道 · 请测试" : "四声道已就绪";
            directPrimaryActionBtn.Content = "测试左右振动";
            directPrimaryActionBtn.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        }

        pureInAudioStatus.Text = ch4Text.Text;
        pureInAudioActionBtn.Content = directPrimaryActionBtn.Content;
        pureOutDirectStatus.Text = ch4Text.Text;
        pureOutDirectActionBtn.Content = directPrimaryActionBtn.Content;
    }

    void ApplyMicButtons()
    {
        bool unique = lastAudio.CaptureState == EndpointState.Unique && lastAudio.MicMuteValid;
        bool ambiguous = lastAudio.CaptureState == EndpointState.Ambiguous;
        bool muted = unique ? lastAudio.MicMuted : Edited.MuteMic;

        string glyph = !unique ? "\uE720" : muted ? "\uE74F" : "\uE720";
        string label = ambiguous ? "麦克风 · 多设备"
            : !unique ? (Edited.MuteMic ? "自动静音 · 开" : "无 USB 麦克风")
            : muted ? "麦克风 · 已静音" : "麦克风 · 已开启";

        foreach (var btn in new[] { virtualMicBtn, directMicBtn, kbdMicBtn, pureInMicBtn, pureOutDirectMicBtn })
        {
            btn.IsEnabled = unique || App.Testing;
            btn.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 11.5 },
                    new TextBlock { Text = label, FontSize = 11.5 }
                }
            };
        }
        directAutoMuteMenuItem.IsChecked = Edited.MuteMic;
    }

    void UpdateDirectFollowStyle()
    {
        bool following = Edited.Speaker < 0;
        directFollowBtn.Style = (Style)Application.Current.Resources[following ? "AccentButtonStyle" : "DefaultButtonStyle"];
        direct100Btn.Style = (Style)Application.Current.Resources[Edited.Speaker == 100 ? "AccentButtonStyle" : "DefaultButtonStyle"];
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
        void StyleTrigger(Button btn, bool active) =>
            btn.Style = (Style)Application.Current.Resources[active ? "AccentButtonStyle" : "SubtleButtonStyle"];
        StyleTrigger(logBtn, route == CompanionRoute.Log);
        StyleTrigger(SettingsBtn, route is CompanionRoute.SettingsGeneral or CompanionRoute.SettingsDrivers or CompanionRoute.SettingsAbout);
    }

    void ApplyLayoutChrome()
    {
        bool isOrbs = layout == PanelLayout.Orbs;
        dragHeader.Visibility = isOrbs ? Visibility.Collapsed : Visibility.Visible;
        readoutBlock.Visibility = isOrbs ? Visibility.Collapsed : Visibility.Visible;
        telemetryRow.Visibility = isOrbs ? Visibility.Collapsed : Visibility.Visible;
        footer.Visibility = isOrbs ? Visibility.Collapsed : Visibility.Visible;

        frameLayout.Padding = isOrbs ? new Thickness(12, 10, 12, 10) : new Thickness(16, 10, 16, 10);
        frameLayout.RowSpacing = isOrbs ? 4 : 6;
        heroCanvasRow.Height = isOrbs ? 162 : 154;

        Orb.InputTooltip = isOrbs ? "点击展开手柄与声音设置" : "点击打开驱动与 1000Hz 设置";
        Orb.OutputTooltip = isOrbs ? "滚轮预选模式（2.5 秒后切换）· 点击展开输出设置" : "滚轮预选模式（2.5 秒后切换）· 单击快捷切换直连";

        if (isOrbs)
        {
            virtualCard.Visibility = Visibility.Collapsed;
            directCard.Visibility = Visibility.Collapsed;
            keyboardCard.Visibility = Visibility.Collapsed;
            pureInputDrawer.Visibility = openDrawer == OrbDrawerKind.Input ? Visibility.Visible : Visibility.Collapsed;
            pureOutputDrawer.Visibility = openDrawer == OrbDrawerKind.Output ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            pureInputDrawer.Visibility = Visibility.Collapsed;
            pureOutputDrawer.Visibility = Visibility.Collapsed;
        }

        UpdatePureChrome();
        RefreshCandidateVisuals();
        UpdateWindowTargetSize();
    }

    void UpdateWindowTargetSize()
    {
        if (app.Coordinator == null) return;
        if (layout == PanelLayout.Orbs)
        {
            int h = TrayCoordinator.PureOrbRestHeightDip;
            if (app.ModeCandidate.Active) h += 36;
            if (Notice.Visibility == Visibility.Visible) h += 46;
            if (openDrawer == OrbDrawerKind.Input)
            {
                h += 68;
                if (pureInAudioBox.Visibility == Visibility.Visible) h += 132;
                if (pureInHidRow.Visibility == Visibility.Visible) h += 38;
                if (pureInOcBtn.Visibility == Visibility.Visible) h += 40;
            }
            else if (openDrawer == OrbDrawerKind.Output)
            {
                h += CommittedMode switch
                {
                    OutputMode.Keyboard => 176,
                    OutputMode.Direct => 204,
                    _ => 232
                };
            }
            app.Coordinator.SetPrimarySize(TrayCoordinator.PureOrbWidthDip, h);
            return;
        }

        int baseH = CommittedMode switch
        {
            OutputMode.Direct => directBtOnlyText.Visibility == Visibility.Visible ? 416 : 478,
            OutputMode.Keyboard => 448,
            _ => 524
        };
        if (app.ModeCandidate.Active) baseH += 44;
        if (previewStatusLine.Visibility == Visibility.Visible) baseH += 22;
        if (Notice.Visibility == Visibility.Visible) baseH += 46;
        app.Coordinator.SetPrimarySize(TrayCoordinator.PrimaryWidthDip, baseH);
    }

    internal void ApplyLook(bool isDark, GlassLevel level, PanelLayout nextLayout)
    {
        bool layoutChanged = layout != nextLayout;
        dark = isDark;
        glassLevel = level;
        layout = nextLayout;
        if (layoutChanged)
        {
            openDrawer = OrbDrawerKind.None;
            app.CancelModeCandidate();
        }

        RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        backdrop.Apply(dark, level);

        double scale = XamlRoot?.RasterizationScale ?? 1.0;
        shellBorder.Background = GlassBackdrop.WindowFallbackFill(dark, level, backdrop.Supported);
        shellBorder.BorderThickness = GlassBackdrop.HairlineThickness(scale);
        shellBorder.BorderBrush = GlassBackdrop.WindowHairlineBrush(dark);

        var cardFill = GlassBackdrop.CardFill(dark, level);
        var cardStroke = GlassBackdrop.CardStroke(dark);
        hwPill.Background = cardFill;
        hwPill.BorderBrush = cardStroke;
        virtualCard.Background = directCard.Background = keyboardCard.Background = cardFill;
        virtualCard.BorderBrush = directCard.BorderBrush = keyboardCard.BorderBrush = cardStroke;
        pureInputDrawer.Background = pureOutputDrawer.Background = pureInAudioBox.Background = cardFill;
        pureInputDrawer.BorderBrush = pureOutputDrawer.BorderBrush = pureInAudioBox.BorderBrush = cardStroke;
        candidateBar.Background = pureCandidatePill.Background = cardFill;
        candidateBar.BorderBrush = pureCandidatePill.BorderBrush = new SolidColorBrush(ProtocolTheme.WithAlpha(ProtocolTheme.DS5, 140));

        lastVisualKey = default;
        ApplyLayoutChrome();
        ApplyAudioHealth();
        ApplyMicButtons();
    }

    internal void Sync()
    {
        syncing = true;
        var p = Edited;
        var mode = CommittedMode;
        if (mode != OutputMode.Direct) lastVirtualMode = mode;

        profileNameText.Text = p.Title;
        profileAutoTag.Text = app.Config.Auto ? "自动" : "手动";
        pureOutProfileBtn.Content = p.Title + " ›";

        RumbleSlider.Value = p.Rumble;
        rumbleVal.Text = p.Rumble + "%";
        pureOutRumbleSlider.Value = p.Rumble;
        pureOutRumbleVal.Text = p.Rumble + "%";

        virtualSpeakerSlider.Value = p.Speaker;
        virtualSpeakerVal.Text = p.Speaker < 0 ? "跟随" : p.Speaker + "%";

        if (p.Speaker >= 0)
        {
            directSpeakerSlider.Value = p.Speaker;
            directSpeakerVal.Text = p.Speaker + "%";
            pureInVolSlider.Value = p.Speaker;
            pureInVolVal.Text = p.Speaker + "%";
        }
        else if (lastAudio.RenderState == EndpointState.Unique && lastAudio.VolumeValid)
        {
            directSpeakerSlider.Value = lastAudio.VolumePercent;
            directSpeakerVal.Text = lastAudio.VolumePercent + "%";
            pureInVolSlider.Value = lastAudio.VolumePercent;
            pureInVolVal.Text = lastAudio.VolumePercent + "%";
        }
        else
        {
            directSpeakerVal.Text = "跟随";
            pureInVolVal.Text = "跟随";
        }
        UpdateDirectFollowStyle();

        touchStatusText.Text = p.TouchMouse ? $"触控板鼠标 · 开（惯性 {p.TouchInertia}%）" : "触控板鼠标 · 关";

        int modKeys = CountVirtualModifiedKeys(p);
        mappingBtnText.Text = modKeys > 0 ? $"按键与摇杆 · {modKeys} 改" : "按键与摇杆配置";

        kbdTriggerInfo.Text = $"扳机触发死区 · {p.Trigger}%";
        int boundKeys = CountKeyboardBoundKeys(p);
        kbdMapBtnText.Text = boundKeys > 0 ? $"键盘映射 · {boundKeys} 键" : "键盘映射配置";

        string pauseGlyph = app.Paused ? "\uE768" : "\uE769";
        pauseIcon.Glyph = pauseGlyph;
        purePauseIcon.Glyph = pauseGlyph;
        ToolTipService.SetToolTip(pauseButton, app.Paused ? "恢复所有方案" : "暂停所有方案");
        ToolTipService.SetToolTip(purePauseBtn, app.Paused ? "恢复所有方案" : "暂停所有方案");

        if (layout == PanelLayout.Standard)
        {
            bool isVirtual = mode is not (OutputMode.Direct or OutputMode.Keyboard);
            virtualCard.Visibility = isVirtual ? Visibility.Visible : Visibility.Collapsed;
            directCard.Visibility = mode == OutputMode.Direct ? Visibility.Visible : Visibility.Collapsed;
            keyboardCard.Visibility = mode == OutputMode.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            bool isVirtual = mode is not (OutputMode.Direct or OutputMode.Keyboard);
            pureOutVirtualPanel.Visibility = isVirtual ? Visibility.Visible : Visibility.Collapsed;
            pureOutDirectPanel.Visibility = mode == OutputMode.Direct ? Visibility.Visible : Visibility.Collapsed;
            pureOutKbdPanel.Visibility = mode == OutputMode.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        }

        pureOutDirectToggleBtn.Content = app.Paused
            ? "恢复当前方案"
            : mode == OutputMode.Direct ? $"切回 {ProtocolTheme.OutputShortName(lastVirtualMode)}" : "切到原生直连";

        ApplyMicButtons();
        syncing = false;
        UpdateWindowTargetSize();
    }

    (string Model, OutputMode OrbMode, OutputMode Committed, bool Paused, bool Waiting, bool Direct, bool Dark, GlassLevel Glass)? lastVisualKey;

    internal void Render(Status s, string warning)
    {
        var committed = CommittedMode;
        var orbMode = app.ModeCandidate.Active && !app.Paused ? app.ModeCandidate.TargetMode : committed;
        bool paused = app.Paused;
        bool connected = s.Connected;
        bool waiting = !paused && !connected;
        bool isDirectOrb = !paused && connected && orbMode == OutputMode.Direct;
        string model = string.IsNullOrEmpty(s.Model) ? (connected ? "DualSense" : "") : s.Model;

        OutputReady = !paused && connected && !s.Released && s.Raw != null && s.Mode != OutputMode.Direct && s.Note != "键盘 · 等待前台";

        int bat = !paused && connected ? s.EffectiveBattery : -1;
        bool chg = !paused && connected && s.EffectiveCharging;
        Orb.Update(model, orbMode, paused, waiting, isDirectOrb, bat, chg, !paused && committed is not (OutputMode.Direct or OutputMode.Keyboard) && s.Managed, dark);

        var modes = ProtocolTheme.ModesFor(model, orbMode);
        if (!ReferenceEquals(modes, activeModes)) RebuildProtocolRail(modes);

        var visualKey = (model, orbMode, committed, paused, waiting, isDirectOrb, dark, glassLevel);
        if (lastVisualKey != visualKey)
        {
            lastVisualKey = visualKey;
            var inColor = ProtocolTheme.InputColor(model, paused, waiting);
            var outColor = ProtocolTheme.OutputColor(orbMode, model, paused, waiting);
            bloomLayer.Background = GlassBackdrop.AmbientBloom(inColor, outColor, dark, paused || waiting);
            profileSwatch.Update(committed, model, dark);

            for (int i = 0; i < activeModes.Length; i++)
            {
                var m = activeModes[i];
                bool selected = !paused && orbMode == m;
                var c = m == OutputMode.Direct
                    ? ProtocolTheme.InputColor(model, false, false)
                    : ProtocolTheme.OutputColor(m, model, false, false);
                railSwatches[i].Update(m, model, dark);
                railRings[i].Width = selected ? 22 : 16;
                railRings[i].Height = selected ? 22 : 16;
                railRings[i].CornerRadius = new CornerRadius(selected ? 11 : 8);
                railRings[i].BorderBrush = selected
                    ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, 228))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                railButtons[i].Opacity = selected ? 1.0 : 0.68;
            }
        }

        // ---- Hardware Telemetry Text (Real Hz in BOTH Active and Direct modes; battery shown on outer ring!) ----
        bool isBt = s.Raw is Frame rf ? rf.BT : s.ProbedBluetooth;
        string linkLabel = isBt ? "蓝牙" : "USB";
        string rateText;
        if (paused)
            rateText = "已暂停";
        else if (!connected)
            rateText = "扫描 USB / 蓝牙…";
        else if (s.Raw != null)
            rateText = s.Rate > 0 ? $"{linkLabel} · {s.Rate} Hz" : $"{linkLabel} · 测量中";
        else if (s.Released)
        {
            if (s.PassiveFresh && s.Rate > 0) rateText = $"{linkLabel} · {s.Rate} Hz";
            else if (s.PassiveMeasuring) rateText = $"{linkLabel} · 测量中";
            else if (s.PassiveUnavailable) rateText = $"{linkLabel} · 速率不可用";
            else rateText = $"{linkLabel} · 暂无报告";
        }
        else
            rateText = $"{linkLabel} · 连接中";

        if (!paused && connected && bat is >= 0 and <= 15 && !chg)
            rateText += $" · 低电 {bat}%";

        hwText.Text = rateText;
        string batTip = bat >= 0 ? $" · 电量约 {bat}%{(chg ? "（充电中）" : "")}" : "";
        ToolTipService.SetToolTip(hwPill, connected
            ? $"{model} · {rateText}{batTip}\n近 1 秒收到的有效输入报告"
            : null);

        // ---- HidHide Visibility: STRICTLY hidden in Direct / Keyboard / Paused / Waiting ----
        bool showHidHide = !paused && connected && committed is not (OutputMode.Direct or OutputMode.Keyboard);
        shieldPill.Visibility = showHidHide ? Visibility.Visible : Visibility.Collapsed;
        telemetryShieldCol.Width = showHidHide ? GridLength.Auto : new GridLength(0);
        telemetryRow.ColumnSpacing = showHidHide ? 8 : 0;
        hwPill.HorizontalAlignment = showHidHide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        if (showHidHide)
        {
            shieldText.Text = s.Managed ? "实体手柄已隐藏" : app.Manage ? "正在隐藏…" : "未隐藏";
            shieldPill.Style = (Style)Application.Current.Resources[s.Managed ? "AccentButtonStyle" : "DefaultButtonStyle"];
        }

        // ---- Readout (Shows REAL committed mode; candidate bar shows pending target) ----
        readoutIn.Text = !connected ? "等待手柄" : model;
        readoutOut.Text = paused ? "已暂停" : ProtocolTheme.OutputFullName(committed);
        readoutOut.Foreground = new SolidColorBrush(ProtocolTheme.OutputTextColor(committed, model, paused, waiting, dark));

        bool editingOther = app.active != null && Edited != app.active;
        if (app.PreviewingProfile)
        {
            previewStatusText.Text = $"正在试玩「{Edited.Title}」";
            inlinePreviewBtn.Content = "停止";
            inlinePreviewBtn.Visibility = Visibility.Visible;
            previewStatusLine.Visibility = Visibility.Visible;
        }
        else if (editingOther)
        {
            previewStatusText.Text = $"编辑中 · 当前生效：{app.active!.Title}";
            inlinePreviewBtn.Content = "试玩";
            inlinePreviewBtn.Visibility = Visibility.Visible;
            previewStatusLine.Visibility = Visibility.Visible;
        }
        else
        {
            inlinePreviewBtn.Visibility = Visibility.Collapsed;
            previewStatusLine.Visibility = Visibility.Collapsed;
        }

        // ---- Direct USB vs Bluetooth Collapse ----
        bool btNoUsbAudio = connected && isBt && lastAudio.RenderState == EndpointState.Missing && lastAudio.CaptureState == EndpointState.Missing;
        directUsbPanel.Visibility = btNoUsbAudio ? Visibility.Collapsed : Visibility.Visible;
        directBtOnlyText.Visibility = btNoUsbAudio ? Visibility.Visible : Visibility.Collapsed;

        // ---- Pure-Orb Drawers Content Sync ----
        pureInTitle.Text = !connected ? "等待手柄接入" : model;
        pureInMeta.Text = connected
            ? rateText + (bat >= 0 ? $" · 约 {bat}%{(chg ? " ⚡" : "")}" : "")
            : "请通过 USB 或蓝牙连接 DualSense";
        pureInAudioBox.Visibility = !btNoUsbAudio && connected ? Visibility.Visible : Visibility.Collapsed;
        pureInHidRow.Visibility = showHidHide ? Visibility.Visible : Visibility.Collapsed;
        pureInHidText.Text = s.Managed ? "实体手柄已隐藏" : app.Manage ? "正在隐藏…" : "实体手柄未隐藏";
        pureInOcBtn.Visibility = !isBt && !ProtocolTheme.IsEdge(model) ? Visibility.Visible : Visibility.Collapsed;

        pureOutTitle.Text = paused ? "已暂停" : ProtocolTheme.OutputFullName(committed);
        pureOutTitle.Foreground = new SolidColorBrush(ProtocolTheme.OutputTextColor(committed, model, paused, waiting, dark));

        // Virtual rumble test enabled only when live virtual output is active
        bool canRumble = !paused && !s.Released && s.Virtual && s.Raw != null && Edited.Rumble > 0;
        rumbleTestBtn.IsEnabled = canRumble;
        pureOutRumbleTestBtn.IsEnabled = canRumble;

        // Actionable Warning / DS5 Prerequisite Notice
        bool waitingRaw = s.Raw == null && !s.Released && !app.Paused;
        bool needDs5Admin = committed is OutputMode.DS5 or OutputMode.DSE && !VirtualSense.Elevated;
        bool problem = warning != "" || needDs5Admin || (waitingRaw && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…"));
        string message = warning != "" ? warning
            : needDs5Admin ? $"{ProtocolTheme.OutputFullName(committed)} 需要管理员权限与 HIDMaestro 驱动。"
            : waitingRaw && problem ? s.Note
            : app.index > 0 && !app.Config.Auto ? "自动切换已关闭，当前使用全局方案。" : "";
        if (Notice.Message != message) Notice.Message = message;
        Notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        Notice.IsOpen = message != "";
        Notice.Visibility = message != "" ? Visibility.Visible : Visibility.Collapsed;

        // Invalidate cached audio health when controller device generation changes!
        if (lastAudioDeviceGen != s.DeviceGeneration)
        {
            lastAudioDeviceGen = s.DeviceGeneration;
            lastAudio = new(false, false, false, 0, 0, false, 0, false, false, false, false, "");
            nextAudioCheckTick = 0;
            ApplyAudioHealth();
            ApplyMicButtons();
        }

        bool needAudioRefresh = app.Coordinator?.IsPrimaryVisible == true && connected &&
            (committed == OutputMode.Direct || (layout == PanelLayout.Orbs && openDrawer == OrbDrawerKind.Input) ||
             (lastAudio.RenderState == EndpointState.Missing && lastAudio.CaptureState == EndpointState.Missing));
        if (needAudioRefresh && Environment.TickCount64 >= nextAudioCheckTick)
        {
            nextAudioCheckTick = Environment.TickCount64 + 6000;
            RefreshAudioHealthAsync();
        }

        RefreshCandidateVisuals();
        UpdatePureChrome();
        UpdateWindowTargetSize();
    }

    internal void Dispose()
    {
        railHideTimer.Stop();
        backdrop.Dispose();
    }
}
