using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace ControllerHelper;

// Scheme A: High-translucency Living Dual-Orb Floating Island opened from the tray.
internal sealed class QuickFlyout : UserControl
{
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    readonly App app;
    readonly Window window;
    readonly GlassBackdrop backdrop;
    readonly Border shellBorder;
    readonly Border bloomLayer;
    readonly Grid rootGrid;

    // Header
    readonly Button profileButton;
    readonly Border profileDot;
    readonly TextBlock profileNameText;
    readonly MenuFlyout profileMenu;
    internal readonly ToggleButton PinButton;
    readonly Button pauseButton;
    readonly FontIcon pauseIcon;
    readonly Button hideButton;

    // Hero Dual-Orb Stage
    readonly Button shieldPill;
    readonly FontIcon shieldGlyph;
    readonly TextBlock shieldText;
    readonly Border hwPill;
    readonly TextBlock hwText;
    internal readonly DualCircleOrb Orb;
    readonly TextBlock readoutIn;
    readonly TextBlock readoutOut;
    readonly TextBlock readoutHint;

    // Dynamic 4/5-Orb Protocol Dock
    readonly Grid dockGrid;
    OutputMode[] activeModes = [];
    Button[] modeButtons = [];
    ProtocolSwatch[] modeDots = [];
    TextBlock[] modeLabels = [];

    // Context Banner + Warning
    readonly Border bindBanner;
    readonly TextBlock bindGameName;
    readonly Button quickBindButton;
    internal readonly InfoBar Notice;

    // Mode-Adaptive Bottom Cards
    readonly Border dockBorder;
    readonly Border virtualCard;
    internal readonly PageSlider RumbleSlider;
    readonly TextBlock rumbleVal;
    readonly Button virtualMicBtn;

    readonly Border directCard;
    readonly Button ch4StatusBtn;
    readonly Border ch4Dot;
    readonly TextBlock ch4Text;
    readonly Button testHapticBtn;
    readonly PageSlider speakerSlider;
    readonly TextBlock speakerVal;
    readonly Button directMicBtn;
    readonly TextBlock directFeedback;

    readonly Border keyboardCard;
    readonly Button keyboardMicBtn;

    // Footer
    readonly Button fullBtn;
    readonly Button radialBtn;
    readonly Button logBtn;
    readonly Button settingsBtn;

    bool syncing;
    bool dark = true;
    GlassLevel glassLevel = GlassLevel.High;
    OutputMode lastVirtualMode = OutputMode.XInput;
    long lastRumbleShakeTick;
    long nextAudioCheckTick;
    bool checkingAudio;
    AudioHealth lastAudio = new(false, false, false, 0, 0, false, 0, false, false, false, false, "");

    Profile Edited => app.Edited;
    internal bool OutputReady { get; private set; }
    internal bool IsProfileMenuOpen => profileMenu.IsOpen;

    internal QuickFlyout(App owner, Window host)
    {
        app = owner;
        window = host;

        backdrop = new GlassBackdrop(window, GlassRole.Flyout, dark, glassLevel);
        GlassBackdrop.ApplyWindowCorners(App.Handle(window), round: true);

        bloomLayer = new Border
        {
            CornerRadius = new CornerRadius(17),
            IsHitTestVisible = false
        };

        // ---- Header ----
        profileDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center
        };
        profileNameText = new TextBlock
        {
            Text = "全局默认",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 156,
            VerticalAlignment = VerticalAlignment.Center
        };
        profileMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        profileMenu.Opening += (_, _) => PopulateProfileMenu();
        profileButton = new Button
        {
            Padding = new Thickness(9, 5, 10, 5),
            MinHeight = 30,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Flyout = profileMenu,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Children =
                {
                    profileDot,
                    profileNameText,
                    new FontIcon { Glyph = "\uE70D", FontFamily = IconFont, FontSize = 9, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(profileButton, "切换或编辑游戏方案");

        PinButton = new ToggleButton
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Content = new FontIcon { Glyph = "\uE718", FontFamily = IconFont, FontSize = 13 }
        };
        AutomationProperties.SetName(PinButton, "固定并置顶");
        ToolTipService.SetToolTip(PinButton, "固定并置顶");
        PinButton.Click += (_, _) =>
        {
            if (window.AppWindow.Presenter is OverlappedPresenter p)
                p.IsAlwaysOnTop = PinButton.IsChecked == true;
        };

        pauseIcon = new FontIcon { Glyph = "\uE769", FontFamily = IconFont, FontSize = 12 };
        pauseButton = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = pauseIcon
        };
        AutomationProperties.SetName(pauseButton, "暂停或恢复");
        ToolTipService.SetToolTip(pauseButton, "暂停或恢复所有方案");
        pauseButton.Click += (_, _) => app.TogglePause();

        hideButton = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE8BB", FontFamily = IconFont, FontSize = 11 }
        };
        AutomationProperties.SetName(hideButton, "收至托盘");
        ToolTipService.SetToolTip(hideButton, "收至托盘");
        hideButton.Click += (_, _) => app.HideQuick();

        var dragHeader = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), ColumnSpacing = 6 };
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition());
        dragHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dragHeader.Children.Add(profileButton);
        var topRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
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
                e.Handled = true;
            }
        };

        // ---- Hero Living Dual-Orb Stage ----
        shieldGlyph = new FontIcon { Glyph = "\uEA18", FontFamily = IconFont, FontSize = 11 };
        shieldText = new TextBlock { Text = "未接管", FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        shieldPill = new Button
        {
            Padding = new Thickness(8, 3, 9, 3),
            MinHeight = 24,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { shieldGlyph, shieldText } }
        };
        AutomationProperties.SetName(shieldPill, "切换 HidHide 全局接管");
        ToolTipService.SetToolTip(shieldPill, "点击切换 HidHide 全局接管（隐藏实体手柄防止双输入）");
        shieldPill.Click += async (_, _) => await ToggleHidHideAsync();

        hwText = new TextBlock { Text = "扫描 USB / 蓝牙…", FontSize = 11, Opacity = 0.80 };
        hwPill = new Border
        {
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = hwText
        };

        Orb = new DualCircleOrb(OrbSize.Hero);
        Orb.OutputClicked += OnOutputOrbClicked;
        Orb.InputClicked += OnInputOrbClicked;
        Orb.ModeScrolled += OnOrbModeScrolled;

        readoutIn = new TextBlock { Text = "等待手柄", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        readoutOut = new TextBlock { Text = "Xbox 360", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        readoutHint = new TextBlock
        {
            Text = "点击前圆切换直连 · 滚轮滚动快速变色",
            FontSize = 11,
            Opacity = 0.62,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var readoutLine = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                readoutIn,
                new TextBlock { Text = "→", FontSize = 13, Opacity = 0.48 },
                readoutOut
            }
        };

        var orbStage = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        orbStage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(148) });
        orbStage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        orbStage.Children.Add(Orb);
        orbStage.Children.Add(shieldPill);
        orbStage.Children.Add(hwPill);
        var readoutStack = new StackPanel { Spacing = 2, Margin = new Thickness(0, -4, 0, 0), Children = { readoutLine, readoutHint } };
        Grid.SetRow(readoutStack, 1);
        orbStage.Children.Add(readoutStack);

        // ---- Dynamic 4/5-Orb Protocol Dock (Context-Aware: DS5=4, DSE=5) ----
        dockGrid = new Grid { ColumnSpacing = 2 };
        RebuildModeDock(ProtocolTheme.StandardModes);
        dockBorder = new Border
        {
            Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Child = dockGrid
        };

        // ---- Smart Unbound Foreground Game Context Banner ----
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
            app.NotifyHud($"已绑定「{app.Config.Profiles[idx].Title}」", "自动启用 Xbox 360 并开启自动切换");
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
            Padding = new Thickness(10, 7, 8, 7),
            CornerRadius = new CornerRadius(13),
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

        // ---- Mode-Adaptive Bottom Card 1: Virtual (Xbox / DS4 / DS5 / DSE) ----
        RumbleSlider = new PageSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(RumbleSlider, "震动强度");
        rumbleVal = new TextBlock { Text = "80%", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        virtualMicBtn = CreateMicPill();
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
        var vRow = new Grid { ColumnSpacing = 8 };
        vRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vRow.ColumnDefinitions.Add(new ColumnDefinition());
        vRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        vRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vRow.Children.Add(new TextBlock { Text = "震动强度", FontSize = 12, Opacity = 0.80, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(RumbleSlider, 1);
        Grid.SetColumn(rumbleVal, 2);
        Grid.SetColumn(virtualMicBtn, 3);
        vRow.Children.Add(RumbleSlider);
        vRow.Children.Add(rumbleVal);
        vRow.Children.Add(virtualMicBtn);
        virtualCard = new Border
        {
            Padding = new Thickness(12, 9, 10, 9),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Tag = "glass-card",
            Child = vRow
        };

        // ---- Mode-Adaptive Bottom Card 2: Direct Mode 4ch Haptics & Mic Guard ----
        directFeedback = new TextBlock { FontSize = 11, Opacity = 0.78, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        ch4Dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        ch4Text = new TextBlock { Text = "正在检测 DualSense 音频…", FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ch4StatusBtn = new Button
        {
            Padding = new Thickness(2, 2, 6, 2),
            MinHeight = 26,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { ch4Dot, ch4Text } }
        };
        ToolTipService.SetToolTip(ch4StatusBtn, "点击打开 Windows 声音播放设备配置（将 DualSense 设为四声道）");
        ch4StatusBtn.Click += (_, _) =>
        {
            try { AudioGuard.OpenSoundControlPanel(); }
            catch (Exception ex) { directFeedback.Text = ex.Message; directFeedback.Visibility = Visibility.Visible; }
        };

        testHapticBtn = new Button
        {
            Content = "测 4ch 触觉",
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 26,
            CornerRadius = new CornerRadius(13),
            FontSize = 11.5
        };
        testHapticBtn.Click += async (_, _) => await RunQuadHapticTestAsync();

        var dTop = new Grid { ColumnSpacing = 8 };
        dTop.ColumnDefinitions.Add(new ColumnDefinition());
        dTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dTop.Children.Add(ch4StatusBtn);
        Grid.SetColumn(testHapticBtn, 1);
        dTop.Children.Add(testHapticBtn);

        speakerSlider = new PageSlider { Minimum = -1, Maximum = 100, StepFrequency = 1, Value = -1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(speakerSlider, "触觉与扬声器音量");
        speakerVal = new TextBlock { Text = "保持", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        directMicBtn = CreateMicPill();
        speakerSlider.ValueChanged += (_, e) =>
        {
            int v = (int)e.NewValue;
            speakerVal.Text = v < 0 ? "保持" : v + "%";
            if (!syncing && Edited.Speaker != v)
            {
                Edited.Speaker = v;
                app.Change();
            }
        };
        var dVol = new Grid { ColumnSpacing = 8 };
        dVol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dVol.ColumnDefinitions.Add(new ColumnDefinition());
        dVol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        dVol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dVol.Children.Add(new TextBlock { Text = "触觉音量", FontSize = 12, Opacity = 0.80, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(speakerSlider, 1);
        Grid.SetColumn(speakerVal, 2);
        Grid.SetColumn(directMicBtn, 3);
        dVol.Children.Add(speakerSlider);
        dVol.Children.Add(speakerVal);
        dVol.Children.Add(directMicBtn);

        directCard = new Border
        {
            Padding = new Thickness(12, 9, 10, 9),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Tag = "glass-card",
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 7, Children = { dTop, dVol, directFeedback } }
        };

        // ---- Mode-Adaptive Bottom Card 3: Keyboard ----
        keyboardMicBtn = CreateMicPill();
        var kRow = new Grid { ColumnSpacing = 8 };
        kRow.ColumnDefinitions.Add(new ColumnDefinition());
        kRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        kRow.Children.Add(new TextBlock
        {
            Text = "仅向前台窗口发送按键 · 不隐藏实体手柄",
            FontSize = 11.5,
            Opacity = 0.78,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(keyboardMicBtn, 1);
        kRow.Children.Add(keyboardMicBtn);
        keyboardCard = new Border
        {
            Padding = new Thickness(12, 9, 10, 9),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Tag = "glass-card",
            Visibility = Visibility.Collapsed,
            Child = kRow
        };

        // ---- Ultra-Minimal Footer ----
        fullBtn = new Button
        {
            Content = "完整工作台 ↗",
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 28,
            FontSize = 12,
            CornerRadius = new CornerRadius(8),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        fullBtn.Click += (_, _) => { app.full.Navigate(0); app.ShowFull(); };

        radialBtn = FooterGlyph("\uE762", "打开极坐标轮盘浮窗", () => app.ToggleRadialOverlay(fromGamepad: false));
        logBtn = FooterGlyph("\uE81C", "操作日志", () => app.ShowPreview());
        settingsBtn = FooterGlyph("\uE713", "软件设置", () => { app.full.Navigate(7); app.ShowFull(); });

        var moreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        var retryItem = new MenuFlyoutItem { Text = "重新连接手柄", Icon = new FontIcon { Glyph = "\uE72C" } };
        retryItem.Click += (_, _) => { if (app.engine != null) app.engine.Restart = true; app.RefreshInfo(); };
        var diagItem = new MenuFlyoutItem { Text = "驱动与接管诊断", Icon = new FontIcon { Glyph = "\uE9D9" } };
        diagItem.Click += (_, _) => app.ShowFull(true);
        var quitItem = new MenuFlyoutItem { Text = "退出 ControllerHelper", Icon = new FontIcon { Glyph = "\uE7E8" } };
        quitItem.Click += (_, _) => app.Quit();
        moreMenu.Items.Add(retryItem);
        moreMenu.Items.Add(diagItem);
        moreMenu.Items.Add(new MenuFlyoutSeparator());
        moreMenu.Items.Add(quitItem);

        var moreBtn = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = "\uE712", FontFamily = IconFont, FontSize = 14 },
            Flyout = moreMenu
        };
        AutomationProperties.SetName(moreBtn, "更多操作");
        ToolTipService.SetToolTip(moreBtn, "更多操作");

        var footer = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        footer.Children.Add(fullBtn);
        footer.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { radialBtn, logBtn, settingsBtn, moreBtn }
        });

        var scrollBody = new StackPanel
        {
            Spacing = 10,
            Children = { dragHeader, orbStage, dockBorder, bindBanner, Notice, virtualCard, directCard, keyboardCard }
        };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Content = scrollBody
        };
        var frameLayout = new Grid { RowSpacing = 8, Padding = new Thickness(16, 14, 16, 12) };
        frameLayout.RowDefinitions.Add(new RowDefinition());
        frameLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frameLayout.Children.Add(scroller);
        Grid.SetRow(footer, 1);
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
            if (e.Key == VirtualKey.Escape && !profileMenu.IsOpen && !app.Busy)
                app.HideQuick();
        };

        ApplyLook(dark, glassLevel);
    }

    Button CreateMicPill()
    {
        var btn = new Button
        {
            Padding = new Thickness(8, 4, 8, 4),
            MinHeight = 26,
            CornerRadius = new CornerRadius(13),
            FontSize = 11.5
        };
        ToolTipService.SetToolTip(btn, "方案生效期间静音手柄麦克风");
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
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 13 }
        };
        AutomationProperties.SetName(btn, tip);
        ToolTipService.SetToolTip(btn, tip);
        btn.Click += (_, _) => click();
        return btn;
    }

    void PopulateProfileMenu()
    {
        profileMenu.Items.Clear();
        for (int i = 0; i < app.Config.Profiles.Count; i++)
        {
            int idx = i;
            var p = app.Config.Profiles[i];
            bool isActive = p == app.active;
            bool isEdited = idx == app.index;
            string prefix = isEdited ? "● " : isActive ? "▸ " : "   ";
            var item = new MenuFlyoutItem
            {
                Text = $"{prefix}{p.Title}  ·  {ProtocolTheme.OutputShortName(p.Mode)}"
            };
            item.Click += (_, _) => app.Select(idx);
            profileMenu.Items.Add(item);
        }
        profileMenu.Items.Add(new MenuFlyoutSeparator());
        var bindItem = new MenuFlyoutItem { Text = "+ 绑定新游戏…", Icon = new FontIcon { Glyph = "\uE710" } };
        bindItem.Click += async (_, _) => await app.PickGameAsync(window, XamlRoot, RequestedTheme);
        profileMenu.Items.Add(bindItem);
    }

    void ChooseMode(OutputMode mode)
    {
        if (app.Paused) app.TogglePause();
        if (mode != OutputMode.Direct) lastVirtualMode = mode;
        app.Mode(mode);
        Orb.FireSignalPulse(mode != OutputMode.Direct);
        app.NotifyHud($"{Edited.Title} · {ProtocolTheme.OutputFullName(mode)}",
            mode == OutputMode.Direct ? "原生直连 · 音频与 4 声道触觉护航中" : (app.Manage ? "HidHide 已接管" : "实体手柄未隐藏"));
    }

    void OnOutputOrbClicked()
    {
        if (app.Paused)
        {
            app.TogglePause();
            return;
        }
        ChooseMode(Edited.Mode == OutputMode.Direct ? lastVirtualMode : OutputMode.Direct);
    }

    async void OnInputOrbClicked()
    {
        Orb.FireSignalPulse(Edited.Mode != OutputMode.Direct);
        if (Edited.Mode == OutputMode.Direct)
        {
            await RunQuadHapticTestAsync();
        }
        else if (app.engine is { Current: { Virtual: true, Raw: not null } } eng && !app.Paused)
        {
            eng.TestRumble(0x6565);
            Orb.TriggerRumbleShake(260);
        }
    }

    void RebuildModeDock(OutputMode[] modes)
    {
        if (ReferenceEquals(modes, activeModes)) return;
        activeModes = modes;
        dockGrid.Children.Clear();
        dockGrid.ColumnDefinitions.Clear();
        modeButtons = new Button[modes.Length];
        modeDots = new ProtocolSwatch[modes.Length];
        modeLabels = new TextBlock[modes.Length];

        for (int i = 0; i < modes.Length; i++)
        {
            dockGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var mode = modes[i];
            var dot = modeDots[i] = new ProtocolSwatch(18, directBandWidth: 2.75, withGlint: false)
            {
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var lbl = modeLabels[i] = new TextBlock
            {
                Text = ProtocolTheme.OutputShortName(mode),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Opacity = 0.74
            };
            var btn = modeButtons[i] = new Button
            {
                Padding = new Thickness(2, 5, 2, 5),
                MinWidth = 0,
                MinHeight = 44,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Content = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, Children = { dot, lbl } }
            };
            AutomationProperties.SetName(btn, ProtocolTheme.OutputFullName(mode));
            ToolTipService.SetToolTip(btn, ProtocolTheme.OutputFullName(mode));
            btn.Click += (_, _) => ChooseMode(mode);
            Grid.SetColumn(btn, i);
            dockGrid.Children.Add(btn);
        }
        lastVisualKey = default;
    }

    void OnOrbModeScrolled(int step)
    {
        if (activeModes.Length == 0) return;
        int cur = Array.IndexOf(activeModes, Edited.Mode);
        if (cur < 0) cur = 0;
        int next = (cur + step + activeModes.Length) % activeModes.Length;
        ChooseMode(activeModes[next]);
    }

    async Task ToggleHidHideAsync()
    {
        if (app.Busy) return;
        if (!app.Manage && !App.Testing)
        {
            if (!Takeover.Available())
            {
                await app.ShowMessageAsync(XamlRoot, RequestedTheme, "需要 HidHide 驱动",
                    "请先在「软件设置 → 驱动与接管」安装官方 HidHide，关闭其配置器并确认未开启反向名单。");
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
        catch (Exception ex)
        {
            directFeedback.Text = "测试失败：" + ex.Message;
        }
        finally
        {
            testHapticBtn.IsEnabled = true;
        }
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
                ? $"4 声道已就绪 · 音量偏低 ({lastAudio.VolumePercent}%)"
                : $"4 声道触觉已就绪 · 音量 {lastAudio.VolumePercent}%";
        }
        else
        {
            ch4Dot.Background = new SolidColorBrush(ProtocolTheme.AmberWarn);
            ch4Text.Text = $"当前为 {lastAudio.Channels} 声道（点此配置四声道）";
        }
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

        dockBorder.Background = cardFill;
        dockBorder.BorderBrush = spec;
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
        if (p.Mode != OutputMode.Direct) lastVirtualMode = p.Mode;

        profileNameText.Text = p.Title;
        RumbleSlider.Value = p.Rumble;
        rumbleVal.Text = p.Rumble + "%";
        speakerSlider.Value = p.Speaker;
        speakerVal.Text = p.Speaker < 0 ? "保持" : p.Speaker + "%";

        pauseIcon.Glyph = app.Paused ? "\uE768" : "\uE769";
        ToolTipService.SetToolTip(pauseButton, app.Paused ? "恢复所有方案" : "暂停所有方案");

        string micGlyph = p.MuteMic ? "\uE74F" : "\uE720";
        string micLabel = p.MuteMic ? "已静音" : "麦开";
        foreach (var btn in new[] { virtualMicBtn, directMicBtn, keyboardMicBtn })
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

        virtualCard.Visibility = p.Virtual ? Visibility.Visible : Visibility.Collapsed;
        directCard.Visibility = p.Mode == OutputMode.Direct ? Visibility.Visible : Visibility.Collapsed;
        keyboardCard.Visibility = p.Mode == OutputMode.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        if (p.Mode == OutputMode.Direct) nextAudioCheckTick = 0;

        syncing = false;
    }

    (string Model, OutputMode Mode, bool Paused, bool Waiting, bool Direct, bool Dark, GlassLevel Glass)? lastVisualKey;

    internal void Render(Status s, string warning)
    {
        var p = Edited;
        bool paused = app.Paused;
        bool isDirect = !paused && (p.Mode == OutputMode.Direct || s.Released);
        bool waiting = !paused && !s.Released && s.Raw == null;
        string model = string.IsNullOrEmpty(s.Model) ? (s.ProbedConnected ? "DualSense" : "") : s.Model;

        OutputReady = !paused && !s.Released && s.Raw != null && s.Mode != OutputMode.Direct && s.Note != "键盘 · 等待前台";

        // Update Hero Dual-Orb reflecting Edited mode paired with real hardware model/battery/HidHide
        int bat = !paused && s.Raw is Frame rf ? rf.Battery : -1;
        bool chg = !paused && s.Raw is Frame rf2 && rf2.Charging;
        Orb.Update(model, p.Mode, paused, waiting && !isDirect, isDirect, bat, chg, !paused && p.Virtual && s.Managed, dark);

        var modes = ProtocolTheme.ModesFor(model, p.Mode);
        if (!ReferenceEquals(modes, activeModes)) RebuildModeDock(modes);

        var visualKey = (model, p.Mode, paused, waiting && !isDirect, isDirect, dark, glassLevel);
        if (lastVisualKey != visualKey)
        {
            lastVisualKey = visualKey;
            var inColor = ProtocolTheme.InputColor(model, paused, waiting && !isDirect);
            var outColor = ProtocolTheme.OutputColor(p.Mode, model, paused, waiting && !isDirect);
            bloomLayer.Background = GlassBackdrop.AmbientBloom(inColor, outColor, dark, paused || (waiting && !isDirect));
            profileDot.Background = new SolidColorBrush(outColor);

            for (int i = 0; i < activeModes.Length; i++)
            {
                var m = activeModes[i];
                bool selected = !paused && p.Mode == m;
                var c = m == OutputMode.Direct ? ProtocolTheme.InputColor(model, false, false) : ProtocolTheme.OutputColor(m, model, false, false);
                modeDots[i].Update(m, model, dark);
                modeButtons[i].Background = selected
                    ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, dark ? (byte)54 : (byte)42))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                modeButtons[i].BorderBrush = selected
                    ? new SolidColorBrush(ProtocolTheme.WithAlpha(c, 165))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                modeLabels[i].Opacity = selected ? 1.0 : 0.72;
                modeLabels[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        // Hardware & Shield Pills
        if (!paused && s.Raw is Frame f)
        {
            hwText.Text = (f.BT ? "蓝牙" : "USB")
                + (s.Rate > 0 ? $" · {s.Rate}Hz" : "")
                + (f.Battery >= 0 ? $" · {(f.Charging ? "⚡" : "")}{f.Battery}%" : "");
            ToolTipService.SetToolTip(hwPill, !f.BT && !ProtocolTheme.IsEdge(model) && s.Rate is > 0 and <= 350
                ? "当前 USB 约 250Hz · 可在「软件设置 → 驱动与接管」免关内存完整性一键开启 1000Hz 超频"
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

        bool shieldActive = !paused && p.Virtual && s.Managed;
        shieldText.Text = !p.Virtual ? (p.Mode == OutputMode.Direct ? "已释放" : "不隐藏") : s.Managed ? "已隐藏" : app.Manage ? "等待接管" : "未隐藏";
        shieldPill.Opacity = p.Virtual ? 1.0 : 0.55;
        shieldPill.BorderBrush = shieldActive
            ? new SolidColorBrush(ProtocolTheme.WithAlpha(ProtocolTheme.DS5, 165))
            : GlassBackdrop.SpecularBorder(dark);

        // Readout Line
        readoutIn.Text = string.IsNullOrEmpty(model) ? "等待手柄" : model;
        readoutOut.Text = paused ? "已暂停" : ProtocolTheme.OutputFullName(p.Mode);
        readoutOut.Foreground = new SolidColorBrush(ProtocolTheme.OutputTextColor(p.Mode, model, paused, waiting && !isDirect, dark));
        readoutHint.Text = paused
            ? "点击前圆或按暂停键恢复"
            : p.Mode == OutputMode.Direct
                ? "手柄直通游戏 · 音频与 4 声道触觉护航中"
                : "点击前圆切换直连 · 滚轮滚动快速变色";

        // Unbound recent foreground game quick-bind banner
        bool showQuickBind = !string.IsNullOrEmpty(app.Recent)
            && !app.Config.Profiles.Any(pr => pr.Exe.Equals(app.Recent, StringComparison.OrdinalIgnoreCase));
        bindBanner.Visibility = showQuickBind ? Visibility.Visible : Visibility.Collapsed;
        if (showQuickBind)
            bindGameName.Text = "刚在前台：" + Path.GetFileName(app.Recent);

        // Warning / Info notice
        bool problem = warning != "" || (waiting && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…"));
        string message = warning != "" ? warning : waiting && problem ? s.Note :
            app.index > 0 && !app.Config.Auto ? "自动切换已关闭，当前使用全局方案。" : "";
        if (Notice.Message != message) Notice.Message = message;
        Notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        Notice.IsOpen = message != "";
        Notice.Visibility = message != "" ? Visibility.Visible : Visibility.Collapsed;

        // Periodic 4ch audio health check when in Direct mode
        if (p.Mode == OutputMode.Direct && Environment.TickCount64 >= nextAudioCheckTick)
        {
            nextAudioCheckTick = Environment.TickCount64 + 3500;
            RefreshAudioHealthAsync();
        }
    }

    internal void Dispose() => backdrop.Dispose();
}
