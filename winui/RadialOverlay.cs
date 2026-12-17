using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace ControllerHelper;

internal sealed class RadialOverlay : IDisposable
{
    const int WindowWidthDip = 488;
    const int WindowHeightDip = 392;
    const double WheelSize = 344;
    const double WheelCenter = 172;
    const double OrbitRadius = 118;
    const double InnerRingRadius = 76;
    const double CoreDiameter = 134;
    const double CoreRadius = CoreDiameter * 0.5;
    const double OrbButtonSize = 58;
    const double MeterTrackHeight = 196;
    const int GamepadIdleTimeoutMs = 12000;

    const int GwlExStyle = -20;
    const nint WsExTopmost = 0x00000008;
    const nint WsExToolWindow = 0x00000080;
    const nint WsExNoActivate = 0x08000000;
    const uint WmMouseActivate = 0x0021;
    const uint WmDpiChanged = 0x02E0;
    const nint MaNoActivate = 3;
    const int SwHide = 0;
    const int SwShowNoActivate = 4;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoActivate = 0x0010;
    const uint SwpFrameChanged = 0x0020;
    const uint MonitorDefaultToNearest = 2;

    static readonly double[] FourModeAngles = [-90, 0, 90, 180];
    static readonly double[] FiveModeAngles = [-90, -18, 54, 126, 198];
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly UISettings UiSettings = new();

    delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data);

    [StructLayout(LayoutKind.Sequential)]
    struct WinRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public uint Size; public WinRect Monitor; public WinRect Work; public uint Flags; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtrW(nint hwnd, int index, nint newLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    sealed class ModeNode
    {
        internal required OutputMode Mode { get; init; }
        internal required double AngleDeg { get; init; }
        internal required Button Button { get; init; }
        internal required ProtocolSwatch Swatch { get; init; }
        internal required TextBlock Label { get; init; }
        internal required SolidColorBrush HoverBg { get; init; }
        internal required SolidColorBrush HoverBorder { get; init; }
        internal required SolidColorBrush PressedBg { get; init; }
    }

    readonly Window window;
    readonly nint hwnd;
    readonly SubclassProc subclassProc;
    readonly bool subclassed;
    readonly GlassBackdrop backdrop;
    readonly Border shellBorder;
    readonly Border bloomLayer;
    readonly Grid rootGrid;
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer drainTimer;

    // Left vertical meter (always tied to committed mode, never preview)
    readonly FontIcon meterIcon;
    readonly Grid meterTrack;
    readonly Border meterTrackBg;
    readonly Border meterFill;
    readonly Border meterThumb;
    readonly TextBlock meterReadout;
    readonly StackPanel leftColumn;
    bool draggingMeter;

    // Center polar wheel
    readonly Canvas wheelCanvas;
    readonly Ellipse orbitGuide;
    readonly Ellipse innerGuide;
    readonly XamlPath sectorBeam;
    readonly Line pointerRay;
    readonly Border coreBorder;
    readonly DualCircleOrb coreOrb;
    readonly TextBlock coreModeName;
    readonly TextBlock coreSubCaption;
    readonly List<ModeNode> modeNodes = new();
    OutputMode[] activeModes = [];

    // Right satellites (△ Pause, □ HidHide, × Save game profile, R1 Button Remap)
    readonly Button pauseBtn, hidHideBtn, saveGameBtn, remapBtn;
    readonly FontIcon pauseGlyph, hidHideGlyph, saveGameGlyph, remapGlyph;
    readonly TextBlock hintBar;

    // Local test reducer (used by --smoke synthetic feed)
    readonly RadialReducer testReducer = new();
    readonly List<RadialAction> drainBuffer = new(16);
    RadialReducer? boundReducer;

    // State
    bool dark;
    GlassLevel level;
    string model = "";
    string profileName = "全局默认";
    OutputMode currentMode = OutputMode.Direct;
    OutputMode previewMode = OutputMode.Direct;
    bool paused;
    bool waiting;
    bool managed;
    int intensity = 80; // -1 allowed in Direct mode ("保持")
    bool gamepadMode;
    bool stickArmed = true;
    long activeEpoch;
    long openedAt;
    long lastActivityAt;
    nint anchorForegroundHwnd;
    bool pendingEntrance;
    bool disposed;

    internal bool IsOpen { get; private set; }
    internal bool OpenedByGamepad => gamepadMode;
    internal long ActiveEpoch => activeEpoch;
    internal OutputMode PreviewMode => previewMode;
    internal bool StickArmed => stickArmed;
    internal nint AnchorForegroundHwnd => anchorForegroundHwnd;
    internal FrameworkElement VisualRoot => shellBorder;

    internal event Action<long, OutputMode>? ModeChosen;
    internal event Action<long, int>? IntensityChanged;
    internal event Action<long>? PauseToggled;
    internal event Action<long>? HidHideToggled;
    internal event Action<long, OutputMode>? SaveGameProfileRequested;
    internal event Action<long>? OpenMappingRequested;
    internal event Action<long>? Closed;

    internal RadialOverlay(bool dark = true, GlassLevel level = GlassLevel.Ultra)
    {
        this.dark = dark;
        this.level = level;

        window = new Window { Title = "ControllerHelper · 快捷轮盘" };
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

        subclassProc = HandleWindowMessage;
        subclassed = hwnd != 0 && SetWindowSubclass(hwnd, subclassProc, 2, 0);

        var appWindow = window.AppWindow;
        try { appWindow.IsShownInSwitchers = false; } catch (NotImplementedException) { }

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        appWindow.Closing += (_, e) =>
        {
            if (disposed) return;
            e.Cancel = true;
            Close();
        };

        window.Activated += (_, e) =>
        {
            // Never auto-close on Deactivated when opened in non-activating gamepad mode over a game.
            if (!App.Testing && !disposed && IsOpen && !gamepadMode &&
                e.WindowActivationState == WindowActivationState.Deactivated &&
                Environment.TickCount64 - openedAt > 200)
            {
                Close();
            }
        };

        backdrop = new GlassBackdrop(window, GlassRole.Radial, dark, level);
        GlassBackdrop.ApplyChrome(hwnd, dark);

        // --- Left column: vertical glass meter ---
        meterIcon = new FontIcon
        {
            Glyph = "\uE877",
            FontFamily = IconFont,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        meterTrackBg = new Border
        {
            Width = 10,
            Height = MeterTrackHeight,
            CornerRadius = new CornerRadius(5),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        meterFill = new Border
        {
            Width = 10,
            Height = MeterTrackHeight * 0.8,
            CornerRadius = new CornerRadius(5),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        meterThumb = new Border
        {
            Width = 18,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255))
        };

        meterTrack = new Grid
        {
            Width = 34,
            Height = MeterTrackHeight,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { meterTrackBg, meterFill, meterThumb }
        };
        ToolTipService.SetToolTip(meterTrack, "拖动或滚轮调节震动 / 音量强度（左摇杆上下）");
        meterTrack.PointerPressed += OnMeterPointerPressed;
        meterTrack.PointerMoved += OnMeterPointerMoved;
        meterTrack.PointerReleased += OnMeterPointerReleased;
        meterTrack.PointerCaptureLost += (_, _) => draggingMeter = false;
        meterTrack.PointerWheelChanged += (_, e) =>
        {
            if (gamepadMode || currentMode == OutputMode.Keyboard) return;
            int delta = e.GetCurrentPoint(meterTrack).Properties.MouseWheelDelta;
            if (delta == 0) return;
            e.Handled = true;
            AdjustIntensity(delta > 0 ? 5 : -5);
        };

        meterReadout = new TextBlock
        {
            Text = "80%",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        leftColumn = new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { meterIcon, meterTrack, meterReadout }
        };

        // --- Center column: 344x344 Polar Wheel Canvas ---
        wheelCanvas = new Canvas
        {
            Width = WheelSize,
            Height = WheelSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        orbitGuide = new Ellipse
        {
            Width = OrbitRadius * 2,
            Height = OrbitRadius * 2,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 4 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(orbitGuide, WheelCenter - OrbitRadius);
        Canvas.SetTop(orbitGuide, WheelCenter - OrbitRadius);

        innerGuide = new Ellipse
        {
            Width = InnerRingRadius * 2,
            Height = InnerRingRadius * 2,
            StrokeThickness = 1,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(innerGuide, WheelCenter - InnerRingRadius);
        Canvas.SetTop(innerGuide, WheelCenter - InnerRingRadius);

        sectorBeam = new XamlPath { IsHitTestVisible = false };
        pointerRay = new Line
        {
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };

        wheelCanvas.Children.Add(orbitGuide);
        wheelCanvas.Children.Add(innerGuide);
        wheelCanvas.Children.Add(sectorBeam);
        wheelCanvas.Children.Add(pointerRay);

        coreOrb = new DualCircleOrb(OrbSize.Core);
        coreModeName = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        coreSubCaption = new TextBlock
        {
            FontSize = 10,
            Opacity = 0.74,
            MaxWidth = 114,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        coreBorder = new Border
        {
            Width = CoreDiameter,
            Height = CoreDiameter,
            CornerRadius = new CornerRadius(CoreRadius),
            BorderThickness = new Thickness(1.2),
            Child = new StackPanel
            {
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { coreOrb, coreModeName, coreSubCaption }
            }
        };
        Canvas.SetLeft(coreBorder, WheelCenter - CoreRadius);
        Canvas.SetTop(coreBorder, WheelCenter - CoreRadius);
        wheelCanvas.Children.Add(coreBorder);

        RebuildWheelNodes(ProtocolTheme.StandardModes);

        // --- Right column: circular glass satellite buttons mapped to △ / □ / × / R1 ---
        (pauseBtn, pauseGlyph) = CreateSatelliteButton("\uE769", "△", "暂停 / 恢复 (△)", () => { if (!gamepadMode) PauseToggled?.Invoke(activeEpoch); });
        (hidHideBtn, hidHideGlyph) = CreateSatelliteButton("\uE83D", "□", "HidHide 全局接管 (□)", () => { if (!gamepadMode) HidHideToggled?.Invoke(activeEpoch); });
        (saveGameBtn, saveGameGlyph) = CreateSatelliteButton("\uE74E", "×", "为当前游戏保存当前方案 (×)", () => { if (!gamepadMode) SaveGameProfileRequested?.Invoke(activeEpoch, previewMode); });
        (remapBtn, remapGlyph) = CreateSatelliteButton("\uE765", "R1", "按键映射配置 (R1)", () =>
        {
            if (gamepadMode || currentMode == OutputMode.Direct) return;
            long closing = activeEpoch;
            HideInternal();
            OpenMappingRequested?.Invoke(closing);
            Closed?.Invoke(closing);
        });

        var rightColumn = new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { pauseBtn, hidHideBtn, saveGameBtn, remapBtn }
        };

        var mainColumns = new Grid();
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });

        Grid.SetColumn(leftColumn, 0);
        Grid.SetColumn(wheelCanvas, 1);
        Grid.SetColumn(rightColumn, 2);
        mainColumns.Children.Add(leftColumn);
        mainColumns.Children.Add(wheelCanvas);
        mainColumns.Children.Add(rightColumn);

        hintBar = new TextBlock
        {
            Text = "左摇杆调音量/震动 · 右摇杆选模式松手确认 · △暂停 □接管 ×存方案 · R1改键 · ○退出",
            FontSize = 10.5,
            Opacity = 0.68,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 0)
        };

        rootGrid = new Grid
        {
            Padding = new Thickness(12, 10, 12, 10),
            IsTabStop = true
        };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(mainColumns, 0);
        Grid.SetRow(hintBar, 1);
        rootGrid.Children.Add(mainColumns);
        rootGrid.Children.Add(hintBar);

        rootGrid.PreviewKeyDown += OnKeyDown;

        var corner = GlassBackdrop.WindowCornerRadius(8);
        bloomLayer = new Border
        {
            CornerRadius = corner,
            IsHitTestVisible = false
        };

        shellBorder = new Border
        {
            CornerRadius = corner,
            BorderThickness = new Thickness(0),
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            Child = new Grid { Children = { bloomLayer, rootGrid } }
        };
        shellBorder.Loaded += (_, _) =>
        {
            if (pendingEntrance && IsOpen && !App.Testing)
            {
                pendingEntrance = false;
                PlayEntrance();
            }
        };

        window.Content = shellBorder;

        drainTimer = window.DispatcherQueue.CreateTimer();
        drainTimer.Interval = TimeSpan.FromMilliseconds(16);
        drainTimer.Tick += (_, _) => DrainBoundReducer();

        RefreshVisuals();
    }

    nint HandleWindowMessage(nint h, uint msg, nint w, nint l, nuint id, nuint data)
    {
        if (msg == WmMouseActivate && gamepadMode)
            return MaNoActivate;
        if (msg == WmDpiChanged && IsOpen)
            window.DispatcherQueue.TryEnqueue(() => PositionCentered(anchorForegroundHwnd));
        return DefSubclassProc(h, msg, w, l);
    }

    void ApplyExStyles(bool noActivate)
    {
        if (hwnd == 0) return;
        try
        {
            nint style = GetWindowLongPtrW(hwnd, GwlExStyle);
            nint next = (style | WsExTopmost | WsExToolWindow) & ~WsExNoActivate;
            if (noActivate) next |= WsExNoActivate;
            SetWindowLongPtrW(hwnd, GwlExStyle, next);
            SetWindowPos(hwnd, new nint(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }
        catch { }
    }

    static (Button Button, FontIcon Glyph) CreateSatelliteButton(string glyphCode, string keyTag, string tooltip, Action onClick)
    {
        var icon = new FontIcon
        {
            Glyph = glyphCode,
            FontFamily = IconFont,
            FontSize = 14
        };
        var badge = new TextBlock
        {
            Text = keyTag,
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.74,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, -1, 0, 0)
        };
        var btn = new Button
        {
            Width = 44,
            Height = 44,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(22),
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Spacing = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { icon, badge }
            }
        };
        AutomationProperties.SetName(btn, tooltip);
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return (btn, icon);
    }

    internal void SetTheme(bool dark, GlassLevel level)
    {
        this.dark = dark;
        this.level = level;
        if (disposed) return;

        backdrop.Apply(dark, level);
        shellBorder.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        RefreshVisuals();
    }

    internal void SyncState(
        string? model,
        OutputMode currentMode,
        string? profileName,
        bool paused,
        bool waiting,
        bool managed,
        int intensity)
    {
        string nextModel = model ?? "";
        string nextProfile = string.IsNullOrWhiteSpace(profileName) ? "全局默认" : profileName;
        int nextIntensity = currentMode == OutputMode.Direct ? Math.Clamp(intensity, -1, 100) : Math.Clamp(intensity, 0, 100);
        OutputMode nextPreview = IsOpen ? previewMode : currentMode;

        if (this.model == nextModel &&
            this.currentMode == currentMode &&
            this.previewMode == nextPreview &&
            this.profileName == nextProfile &&
            this.paused == paused &&
            this.waiting == waiting &&
            this.managed == managed &&
            this.intensity == nextIntensity)
        {
            return;
        }

        this.model = nextModel;
        this.currentMode = currentMode;
        this.previewMode = nextPreview;
        this.profileName = nextProfile;
        this.paused = paused;
        this.waiting = waiting;
        this.managed = managed;
        this.intensity = nextIntensity;

        boundReducer?.SyncIntensity(nextIntensity < 0 ? 100 : nextIntensity, currentMode != OutputMode.Keyboard);
        RefreshVisuals();
    }

    internal void Open(
        string? model,
        OutputMode currentMode,
        string? profileName,
        bool paused,
        bool waiting,
        bool managed,
        int intensity,
        bool fromGamepad = false,
        long epoch = 0,
        RadialReducer? reducer = null,
        nint foregroundHwnd = 0)
    {
        if (disposed) return;

        long now = Environment.TickCount64;
        activeEpoch = epoch;
        gamepadMode = fromGamepad;
        boundReducer = reducer;
        anchorForegroundHwnd = fromGamepad ? (foregroundHwnd != 0 ? foregroundHwnd : GetForegroundWindow()) : 0;
        openedAt = now;
        lastActivityAt = now;
        stickArmed = !fromGamepad;

        this.model = model ?? "";
        this.currentMode = currentMode;
        this.previewMode = currentMode;
        this.profileName = string.IsNullOrWhiteSpace(profileName) ? "全局默认" : profileName;
        this.paused = paused;
        this.waiting = waiting;
        this.managed = managed;
        this.intensity = currentMode == OutputMode.Direct ? Math.Clamp(intensity, -1, 100) : Math.Clamp(intensity, 0, 100);

        if (reducer == null)
        {
            var modes = ProtocolTheme.ModesFor(this.model, this.currentMode);
            testReducer.Begin(epoch, modes, this.currentMode, this.intensity < 0 ? 100 : this.intensity,
                this.currentMode != OutputMode.Keyboard, 0, now);
        }

        // Disable mouse hit-testing inside the wheel when opened in non-activating gamepad mode
        // so stationary cursor hover never fights the player's stick selection.
        rootGrid.IsHitTestVisible = !fromGamepad;

        RefreshVisuals();
        ApplyExStyles(noActivate: fromGamepad);
        GlassBackdrop.ApplyChrome(hwnd, dark, GlassBackdrop.IsHighContrast(), round: true);
        PositionCentered(anchorForegroundHwnd);

        IsOpen = true;
        pendingEntrance = false;

        if (App.Testing)
        {
            window.AppWindow.Show(false);
            ResetVisualTransform();
            return;
        }

        if (fromGamepad)
        {
            // Non-activating topmost overlay: floats cleanly above borderless/windowed games
            // without stealing focus or causing fullscreen minimization.
            ShowWindow(hwnd, SwShowNoActivate);
            SetWindowPos(hwnd, new nint(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }
        else
        {
            window.AppWindow.Show(true);
            window.Activate();
            Shell.SetForegroundWindow(hwnd);
            rootGrid.Focus(FocusState.Programmatic);
        }

        if (shellBorder.IsLoaded) PlayEntrance();
        else pendingEntrance = true;

        drainTimer.Start();
    }

    internal void WakeFromReducer()
    {
        if (!IsOpen || disposed) return;
        DrainBoundReducer();
    }

    void DrainBoundReducer()
    {
        if (!IsOpen || disposed) return;

        var source = boundReducer;
        if (source != null)
        {
            drainBuffer.Clear();
            var snap = source.Drain(drainBuffer);
            if (snap.Epoch == activeEpoch)
            {
                ApplySnapshotAndActions(snap, drainBuffer);
            }
        }

        if (IsOpen && gamepadMode && !App.Testing &&
            Environment.TickCount64 - lastActivityAt >= GamepadIdleTimeoutMs)
        {
            Close();
        }
    }

    void ApplySnapshotAndActions(RadialVisualSnapshot snap, List<RadialAction> actions)
    {
        bool visualDirty = false;
        if (snap.PreviewMode != previewMode)
        {
            previewMode = snap.PreviewMode;
            visualDirty = true;
        }
        if (snap.StickArmed != stickArmed)
        {
            stickArmed = snap.StickArmed;
            visualDirty = true;
        }
        if (snap.LastActivityMs > lastActivityAt)
            lastActivityAt = snap.LastActivityMs;

        if (visualDirty) RefreshVisuals();

        for (int i = 0; i < actions.Count; i++)
        {
            var act = actions[i];
            if (act.Epoch != activeEpoch) continue;
            switch (act.Kind)
            {
                case RadialActionKind.Cancel:
                    Close();
                    return;
                case RadialActionKind.Confirm:
                    ConfirmMode(act.Mode);
                    return;
                case RadialActionKind.TogglePause:
                    PauseToggled?.Invoke(activeEpoch);
                    break;
                case RadialActionKind.ToggleHidHide:
                    if (!paused && !waiting && currentMode is not (OutputMode.Direct or OutputMode.Keyboard))
                        HidHideToggled?.Invoke(activeEpoch);
                    break;
                case RadialActionKind.SaveGameProfile:
                    SaveGameProfileRequested?.Invoke(activeEpoch, act.Mode);
                    break;
                case RadialActionKind.OpenMapping:
                    if (!paused && currentMode != OutputMode.Direct)
                    {
                        long closingEpoch = activeEpoch;
                        HideInternal();
                        OpenMappingRequested?.Invoke(closingEpoch);
                        Closed?.Invoke(closingEpoch);
                        return;
                    }
                    break;
                case RadialActionKind.SetIntensity:
                    if (currentMode != OutputMode.Keyboard)
                    {
                        intensity = act.Intensity;
                        UpdateMeterVisual();
                        IntensityChanged?.Invoke(activeEpoch, intensity);
                    }
                    break;
            }
        }
    }

    // Deterministic synchronous feed helper for --smoke & unit verification.
    internal void FeedGamepad(Frame frame, long? nowMs = null)
    {
        if (!IsOpen || disposed) return;
        var source = boundReducer ?? testReducer;
        source.Feed(frame, nowMs ?? Environment.TickCount64, out _);
        drainBuffer.Clear();
        var snap = source.Drain(drainBuffer);
        ApplySnapshotAndActions(snap, drainBuffer);
    }

    internal void Close(long? expectedEpoch = null)
    {
        if (disposed || !IsOpen) return;
        if (expectedEpoch.HasValue && expectedEpoch.Value != 0 && expectedEpoch.Value != activeEpoch) return;
        long closingEpoch = activeEpoch;
        HideInternal();
        Closed?.Invoke(closingEpoch);
    }

    void HideInternal()
    {
        IsOpen = false;
        pendingEntrance = false;
        draggingMeter = false;
        boundReducer = null;
        drainTimer.Stop();
        ResetVisualTransform();
        try
        {
            if (App.Testing) window.AppWindow.Hide();
            else ShowWindow(hwnd, SwHide);
        }
        catch { }
    }

    void ResetVisualTransform()
    {
        try
        {
            var v = ElementCompositionPreview.GetElementVisual(shellBorder);
            v.StopAnimation("Scale");
            v.StopAnimation("Opacity");
            v.Scale = Vector3.One;
            v.Opacity = 1f;
        }
        catch { }
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsOpen || gamepadMode) return;
        switch (e.Key)
        {
            case VirtualKey.Right:
            case VirtualKey.D:
            case VirtualKey.Down:
            case VirtualKey.S:
                e.Handled = true;
                StepPreview(+1);
                break;

            case VirtualKey.Left:
            case VirtualKey.A:
            case VirtualKey.Up:
            case VirtualKey.W:
                e.Handled = true;
                StepPreview(-1);
                break;

            case VirtualKey.Enter:
            case VirtualKey.Space:
                e.Handled = true;
                ConfirmMode(previewMode);
                break;

            case VirtualKey.Q:
                if (currentMode != OutputMode.Keyboard)
                {
                    e.Handled = true;
                    AdjustIntensity(-5);
                }
                break;

            case VirtualKey.E:
                if (currentMode != OutputMode.Keyboard)
                {
                    e.Handled = true;
                    AdjustIntensity(+5);
                }
                break;

            case VirtualKey.Escape:
                e.Handled = true;
                Close();
                break;
        }
    }

    void OnMeterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (gamepadMode || currentMode == OutputMode.Keyboard) return;
        if (!e.GetCurrentPoint(meterTrack).Properties.IsLeftButtonPressed) return;
        draggingMeter = meterTrack.CapturePointer(e.Pointer);
        ApplyMeterPointer(e.GetCurrentPoint(meterTrack).Position.Y);
        e.Handled = true;
    }

    void OnMeterPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!draggingMeter) return;
        ApplyMeterPointer(e.GetCurrentPoint(meterTrack).Position.Y);
        e.Handled = true;
    }

    void OnMeterPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!draggingMeter) return;
        draggingMeter = false;
        meterTrack.ReleasePointerCapture(e.Pointer);
        ApplyMeterPointer(e.GetCurrentPoint(meterTrack).Position.Y);
        e.Handled = true;
    }

    void ApplyMeterPointer(double y)
    {
        double ratio = 1.0 - Math.Clamp(y / MeterTrackHeight, 0.0, 1.0);
        int next = (int)Math.Round(ratio * 100.0);
        if (next == intensity) return;
        intensity = next;
        UpdateMeterVisual();
        IntensityChanged?.Invoke(activeEpoch, intensity);
    }

    void AdjustIntensity(int delta)
    {
        if (currentMode == OutputMode.Keyboard) return;
        int baseVal = intensity < 0 ? 100 : intensity;
        int next = Math.Clamp(baseVal + delta, 0, 100);
        if (next == intensity) return;
        intensity = next;
        UpdateMeterVisual();
        IntensityChanged?.Invoke(activeEpoch, intensity);
    }

    void SetPreview(OutputMode next)
    {
        if (previewMode == next) return;
        previewMode = next;
        RefreshVisuals();
    }

    void RebuildWheelNodes(OutputMode[] modes)
    {
        if (ReferenceEquals(modes, activeModes)) return;
        foreach (var node in modeNodes)
            wheelCanvas.Children.Remove(node.Button);
        modeNodes.Clear();
        activeModes = modes;

        double[] angles = modes.Length == 5 ? FiveModeAngles : FourModeAngles;
        for (int i = 0; i < modes.Length; i++)
        {
            OutputMode m = modes[i];
            double angle = angles[i];
            double rad = angle * Math.PI / 180.0;
            double cx = WheelCenter + OrbitRadius * Math.Cos(rad);
            double cy = WheelCenter + OrbitRadius * Math.Sin(rad);

            var swatch = new ProtocolSwatch(24, directBandWidth: 3.25, withGlint: true)
            {
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = ProtocolTheme.OutputShortName(m),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var btn = new Button
            {
                Width = OrbButtonSize,
                Height = OrbButtonSize,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(OrbButtonSize * 0.5),
                BorderThickness = new Thickness(1.4),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = new StackPanel
                {
                    Spacing = 3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { swatch, label }
                }
            };
            AutomationProperties.SetName(btn, ProtocolTheme.OutputFullName(m));
            ToolTipService.SetToolTip(btn, ProtocolTheme.OutputFullName(m));

            var hoverBg = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
            var hoverBorder = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
            var pressedBg = new SolidColorBrush(Color.FromArgb(88, 255, 255, 255));
            btn.Resources["ButtonBackgroundPointerOver"] = hoverBg;
            btn.Resources["ButtonBorderBrushPointerOver"] = hoverBorder;
            btn.Resources["ButtonBackgroundPressed"] = pressedBg;
            btn.Resources["ButtonBorderBrushPressed"] = hoverBorder;

            OutputMode capturedMode = m;
            btn.PointerEntered += (_, _) => { if (!gamepadMode) SetPreview(capturedMode); };
            btn.Click += (_, _) => { if (!gamepadMode) ConfirmMode(capturedMode); };

            Canvas.SetLeft(btn, cx - OrbButtonSize * 0.5);
            Canvas.SetTop(btn, cy - OrbButtonSize * 0.5);
            wheelCanvas.Children.Add(btn);

            modeNodes.Add(new ModeNode
            {
                Mode = m,
                AngleDeg = angle,
                Button = btn,
                Swatch = swatch,
                Label = label,
                HoverBg = hoverBg,
                HoverBorder = hoverBorder,
                PressedBg = pressedBg
            });
        }
    }

    void StepPreview(int delta)
    {
        if (activeModes.Length == 0) return;
        int idx = Array.IndexOf(activeModes, previewMode);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + delta + activeModes.Length) % activeModes.Length;
        SetPreview(activeModes[nextIdx]);
    }

    // Commit choice BEFORE firing Closed so App still owns the captured radialTarget for foreground-only profiles!
    void ConfirmMode(OutputMode chosen)
    {
        if (!IsOpen) return;
        long closingEpoch = activeEpoch;
        currentMode = chosen;
        previewMode = chosen;
        HideInternal();
        ModeChosen?.Invoke(closingEpoch, chosen);
        Closed?.Invoke(closingEpoch);
    }

    void RefreshVisuals()
    {
        double scale = shellBorder.XamlRoot?.RasterizationScale ?? 1.0;
        bool hc = GlassBackdrop.IsHighContrast();
        var corner = GlassBackdrop.WindowCornerRadius(8);
        shellBorder.CornerRadius = corner;
        bloomLayer.CornerRadius = corner;
        shellBorder.Background = GlassBackdrop.WindowFallbackFill(dark, level, backdrop.Supported);
        shellBorder.BorderThickness = GlassBackdrop.WindowBorderThickness(hc, scale);
        shellBorder.BorderBrush = GlassBackdrop.WindowBorderBrush(dark, hc);

        Color inColor = ProtocolTheme.InputColor(model, paused, waiting);
        Color previewColor = ProtocolTheme.OutputColor(previewMode, model, false, false);
        Color previewHi = ProtocolTheme.OutputHiColor(previewMode, model, false, false);
        Color previewText = ProtocolTheme.OutputTextColor(previewMode, model, false, false, dark);

        bloomLayer.Background = GlassBackdrop.AmbientBloom(inColor, previewColor, dark, paused);

        Color guideColor = dark ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(42, 20, 32, 54);
        orbitGuide.Stroke = new SolidColorBrush(guideColor);
        innerGuide.Stroke = new SolidColorBrush(Color.FromArgb(
            dark ? (byte)32 : (byte)28, guideColor.R, guideColor.G, guideColor.B));

        var modes = ProtocolTheme.ModesFor(model, currentMode);
        if (!ReferenceEquals(modes, activeModes)) RebuildWheelNodes(modes);

        ModeNode? previewNode = modeNodes.Find(n => n.Mode == previewMode);
        if (previewNode != null)
        {
            double angleDeg = previewNode.AngleDeg;
            double halfSpan = modeNodes.Count == 4 ? 38.0 : 30.0;
            sectorBeam.Visibility = Visibility.Visible;
            pointerRay.Visibility = Visibility.Visible;
            sectorBeam.Data = BuildSectorBeamGeometry(angleDeg, halfSpan);
            sectorBeam.Fill = BuildBeamBrush(previewColor, dark);

            double rad = angleDeg * Math.PI / 180.0;
            pointerRay.X1 = WheelCenter + (CoreRadius + 3) * Math.Cos(rad);
            pointerRay.Y1 = WheelCenter + (CoreRadius + 3) * Math.Sin(rad);
            pointerRay.X2 = WheelCenter + (OrbitRadius - 30) * Math.Cos(rad);
            pointerRay.Y2 = WheelCenter + (OrbitRadius - 30) * Math.Sin(rad);
            pointerRay.Stroke = new SolidColorBrush(previewHi);
        }
        else
        {
            sectorBeam.Visibility = Visibility.Collapsed;
            pointerRay.Visibility = Visibility.Collapsed;
        }

        coreBorder.Background = GlassBackdrop.CardFill(dark, level);
        coreBorder.BorderBrush = new SolidColorBrush(ProtocolTheme.WithAlpha(previewColor, dark ? (byte)165 : (byte)145));
        coreOrb.Update(
            model,
            previewMode,
            paused,
            waiting,
            direct: previewMode == OutputMode.Direct,
            dark: dark);
        coreModeName.Text = ProtocolTheme.OutputFullName(previewMode);
        coreModeName.Foreground = new SolidColorBrush(previewText);
        coreSubCaption.Text = gamepadMode && !stickArmed
            ? "右摇杆回中选模式"
            : previewMode != currentMode
                ? "松开右摇杆确认"
                : profileName;

        foreach (var node in modeNodes)
        {
            Color nodeColor = ProtocolTheme.OutputColor(node.Mode, model, false, false);
            bool isPreview = node.Mode == previewMode;
            bool isCurrent = node.Mode == currentMode;

            node.Swatch.Update(node.Mode, model, dark);

            node.HoverBg.Color = ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)64 : (byte)42);
            node.HoverBorder.Color = ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)228 : (byte)204);
            node.PressedBg.Color = ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)92 : (byte)64);

            if (isPreview)
            {
                node.Button.Background = new SolidColorBrush(
                    ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)58 : (byte)36));
                node.Button.BorderBrush = new SolidColorBrush(
                    ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)220 : (byte)195));
                node.Label.Foreground = new SolidColorBrush(
                    ProtocolTheme.OutputTextColor(node.Mode, model, false, false, dark));
            }
            else if (isCurrent)
            {
                node.Button.Background = GlassBackdrop.CardFill(dark, level);
                node.Button.BorderBrush = new SolidColorBrush(
                    ProtocolTheme.WithAlpha(nodeColor, dark ? (byte)120 : (byte)110));
                node.Label.ClearValue(TextBlock.ForegroundProperty);
            }
            else
            {
                node.Button.Background = new SolidColorBrush(
                    dark ? Color.FromArgb(52, 24, 30, 44) : Color.FromArgb(105, 255, 255, 255));
                node.Button.BorderBrush = GlassBackdrop.CardStroke(dark);
                node.Label.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        UpdateMeterVisual();
        UpdateSatelliteVisuals();
    }

    void UpdateMeterVisual()
    {
        bool directMode = currentMode == OutputMode.Direct;
        bool kbdMode = currentMode == OutputMode.Keyboard;
        leftColumn.Opacity = kbdMode ? 0.36 : 1.0;
        meterIcon.Glyph = directMode ? "\uE767" : "\uE877";
        Color accent = ProtocolTheme.OutputColor(currentMode, model, paused || kbdMode, false);

        meterTrackBg.Background = new SolidColorBrush(
            dark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(42, 20, 32, 54));
        meterFill.Background = new SolidColorBrush(accent);
        meterThumb.Background = new SolidColorBrush(ProtocolTheme.OutputHiColor(currentMode, model, paused || kbdMode, false));

        int displayVal = intensity < 0 ? 100 : Math.Clamp(intensity, 0, 100);
        double fillH = Math.Max(4.0, MeterTrackHeight * displayVal / 100.0);
        meterFill.Height = fillH;
        double thumbBottom = Math.Clamp(fillH - meterThumb.Height * 0.5, 0, MeterTrackHeight - meterThumb.Height);
        meterThumb.Margin = new Thickness(0, 0, 0, thumbBottom);
        meterReadout.Text = kbdMode ? "—" : intensity < 0 ? "保持" : intensity + "%";
    }

    void UpdateSatelliteVisuals()
    {
        pauseGlyph.Glyph = paused ? "\uE768" : "\uE769";
        StyleSatellite(pauseBtn, paused, ProtocolTheme.Keyboard);

        bool showHidHide = !paused && !waiting && currentMode is not (OutputMode.Direct or OutputMode.Keyboard);
        hidHideBtn.Visibility = showHidHide ? Visibility.Visible : Visibility.Collapsed;
        hidHideBtn.IsEnabled = showHidHide;
        if (showHidHide) StyleSatellite(hidHideBtn, managed, ProtocolTheme.DS5);

        StyleSatellite(saveGameBtn, false, ProtocolTheme.XInput);

        bool showRemap = !paused && currentMode != OutputMode.Direct;
        remapBtn.Visibility = showRemap ? Visibility.Visible : Visibility.Collapsed;
        remapBtn.IsEnabled = showRemap;
        if (showRemap) StyleSatellite(remapBtn, false, ProtocolTheme.DS4);

        hintBar.Text = currentMode == OutputMode.Direct
            ? "左摇杆调音量 · 右摇杆选模式松手确认 · △暂停 ×存方案 · ○退出"
            : currentMode == OutputMode.Keyboard
                ? "右摇杆选模式松手确认 · △暂停 ×存方案 · R1改键 · ○退出"
                : "左摇杆调震动 · 右摇杆选模式松手确认 · △暂停 □接管 ×存方案 · R1改键 · ○退出";
    }

    void StyleSatellite(Button btn, bool active, Color activeColor)
    {
        if (active)
        {
            btn.Background = new SolidColorBrush(
                ProtocolTheme.WithAlpha(activeColor, dark ? (byte)64 : (byte)40));
            btn.BorderBrush = new SolidColorBrush(
                ProtocolTheme.WithAlpha(activeColor, dark ? (byte)215 : (byte)185));
        }
        else
        {
            btn.Background = GlassBackdrop.CardFill(dark, level);
            btn.BorderBrush = GlassBackdrop.CardStroke(dark);
        }
    }

    static PathGeometry BuildSectorBeamGeometry(double centerDeg, double halfSpanDeg = 30.0)
    {
        double rInner = CoreRadius + 2;
        double rOuter = OrbitRadius + 18;
        double a1 = (centerDeg - halfSpanDeg) * Math.PI / 180.0;
        double a2 = (centerDeg + halfSpanDeg) * Math.PI / 180.0;

        var pInner1 = new Point(WheelCenter + rInner * Math.Cos(a1), WheelCenter + rInner * Math.Sin(a1));
        var pOuter1 = new Point(WheelCenter + rOuter * Math.Cos(a1), WheelCenter + rOuter * Math.Sin(a1));
        var pOuter2 = new Point(WheelCenter + rOuter * Math.Cos(a2), WheelCenter + rOuter * Math.Sin(a2));
        var pInner2 = new Point(WheelCenter + rInner * Math.Cos(a2), WheelCenter + rInner * Math.Sin(a2));

        var geo = new PathGeometry();
        var fig = new PathFigure { StartPoint = pInner1, IsClosed = true, IsFilled = true };
        fig.Segments.Add(new LineSegment { Point = pOuter1 });
        fig.Segments.Add(new ArcSegment { Point = pOuter2, Size = new Size(rOuter, rOuter), IsLargeArc = false, SweepDirection = SweepDirection.Clockwise });
        fig.Segments.Add(new LineSegment { Point = pInner2 });
        fig.Segments.Add(new ArcSegment { Point = pInner1, Size = new Size(rInner, rInner), IsLargeArc = false, SweepDirection = SweepDirection.Counterclockwise });
        geo.Figures.Add(fig);
        return geo;
    }

    static RadialGradientBrush BuildBeamBrush(Color color, bool dark)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.72,
            RadiusY = 0.72
        };
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(color, dark ? (byte)76 : (byte)52), Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(color, dark ? (byte)28 : (byte)18), Offset = 0.65 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(color, 0), Offset = 1.0 });
        return brush;
    }

    RectInt32 ResolveTargetWorkArea(nint targetHwnd)
    {
        if (targetHwnd != 0)
        {
            nint monitor = MonitorFromWindow(targetHwnd, MonitorDefaultToNearest);
            if (monitor != 0)
            {
                var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                {
                    int w = info.Work.Right - info.Work.Left;
                    int h = info.Work.Bottom - info.Work.Top;
                    if (w > 200 && h > 200)
                        return new RectInt32(info.Work.Left, info.Work.Top, w, h);
                }
            }
        }
        GetCursorPos(out var cursor);
        return DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Primary).WorkArea;
    }

    void PositionCentered(nint targetHwnd)
    {
        var area = ResolveTargetWorkArea(targetHwnd);

        if (!App.Testing && !IsOpen)
            window.AppWindow.Move(new PointInt32(area.X + 8, area.Y + 8));

        double scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
        int w = Math.Min(area.Width - 16, (int)Math.Ceiling(WindowWidthDip * scale));
        int h = Math.Min(area.Height - 16, (int)Math.Ceiling(WindowHeightDip * scale));
        int x = area.X + (area.Width - w) / 2;
        int y = area.Y + (area.Height - h) / 2;

        window.AppWindow.MoveAndResize(new RectInt32(
            App.Testing ? -22000 : x,
            App.Testing ? -22000 : y,
            w,
            h));
    }

    void PlayEntrance()
    {
        if (!shellBorder.IsLoaded || !UiSettings.AnimationsEnabled) { ResetVisualTransform(); return; }
        var visual = ElementCompositionPreview.GetElementVisual(shellBorder);
        var compositor = visual.Compositor;

        visual.CenterPoint = new Vector3(
            (float)(shellBorder.ActualWidth > 0 ? shellBorder.ActualWidth * 0.5 : WindowWidthDip * 0.5),
            (float)(shellBorder.ActualHeight > 0 ? shellBorder.ActualHeight * 0.5 : WindowHeightDip * 0.5),
            0f);

        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.18f, 0.9f), new Vector2(0.24f, 1f));

        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0.0f, new Vector3(0.94f, 0.94f, 1f));
        scale.InsertKeyFrame(1.0f, Vector3.One, ease);
        scale.Duration = TimeSpan.FromMilliseconds(180);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0.0f, 0.0f);
        fade.InsertKeyFrame(1.0f, 1.0f, ease);
        fade.Duration = TimeSpan.FromMilliseconds(150);

        visual.StartAnimation("Scale", scale);
        visual.StartAnimation("Opacity", fade);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        IsOpen = false;
        drainTimer.Stop();
        if (subclassed && hwnd != 0) RemoveWindowSubclass(hwnd, subclassProc, 2);
        backdrop.Dispose();
        try { window.Close(); } catch { }
    }
}
