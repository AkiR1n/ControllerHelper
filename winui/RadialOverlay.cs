using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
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

    // 4 modes (Standard DS5): Cardinal Compass (N=Xbox, E=DS4, S=Direct, W=Keyboard)
    // 5 modes (DualSense Edge): Regular Pentagon (Top=Xbox, UR=DS4, LR=DS5, LL=Direct, UL=Keyboard)
    static readonly double[] FourModeAngles = [-90, 0, 90, 180];
    static readonly double[] FiveModeAngles = [-90, -18, 54, 126, 198];
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly UISettings UiSettings = new();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint hwnd);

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
    readonly GlassBackdrop backdrop;
    readonly Border shellBorder;
    readonly Border bloomLayer;
    readonly Grid rootGrid;

    // Left vertical meter
    readonly FontIcon meterIcon;
    readonly Grid meterTrack;
    readonly Border meterTrackBg;
    readonly Border meterFill;
    readonly Border meterThumb;
    readonly TextBlock meterReadout;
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

    // Right satellites
    readonly Button pauseBtn, micBtn, hidHideBtn, hapticBtn;
    readonly FontIcon pauseGlyph, micGlyph, hidHideGlyph, hapticGlyph;

    // State
    bool dark;
    GlassLevel level;
    string model = "";
    string profileName = "全局默认";
    OutputMode currentMode = OutputMode.XInput;
    OutputMode previewMode = OutputMode.XInput;
    bool paused;
    bool waiting;
    bool micMuted;
    bool managed;
    int intensity = 80;

    // Gamepad tracking
    bool primed;
    bool stickTilted;
    int prevBits;
    long lastRightStickTick;
    long openedAt;

    bool disposed;

    internal bool IsOpen { get; private set; }
    internal OutputMode PreviewMode => previewMode;
    internal FrameworkElement VisualRoot => shellBorder;

    internal event Action<OutputMode>? ModeChosen;
    internal event Action<int>? IntensityChanged;
    internal event Action? PauseToggled;
    internal event Action? MicToggled;
    internal event Action? HidHideToggled;
    internal event Action? HapticTestRequested;
    internal event Action? Closed;

    internal RadialOverlay(bool dark = true, GlassLevel level = GlassLevel.Ultra)
    {
        this.dark = dark;
        this.level = level;

        window = new Window { Title = "ControllerHelper · 快捷轮盘" };
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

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
            if (!App.Testing && !disposed && IsOpen &&
                e.WindowActivationState == WindowActivationState.Deactivated &&
                Environment.TickCount64 - openedAt > 200)
            {
                Close();
            }
        };

        backdrop = new GlassBackdrop(window, GlassRole.Radial, dark, level);
        GlassBackdrop.ApplyWindowCorners(hwnd, round: true);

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
        ToolTipService.SetToolTip(meterTrack, "拖动或滚轮调节震动 / 音量强度（右摇杆上下）");
        meterTrack.PointerPressed += OnMeterPointerPressed;
        meterTrack.PointerMoved += OnMeterPointerMoved;
        meterTrack.PointerReleased += OnMeterPointerReleased;
        meterTrack.PointerCaptureLost += (_, _) => draggingMeter = false;
        meterTrack.PointerWheelChanged += (_, e) =>
        {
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

        var leftColumn = new StackPanel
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

        sectorBeam = new XamlPath
        {
            IsHitTestVisible = false
        };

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
            MaxWidth = 110,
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

        // Build dynamic 4/5 polar protocol orb buttons
        RebuildWheelNodes(ProtocolTheme.StandardModes);

        // --- Right column: 4 circular glass satellite buttons ---
        (pauseBtn, pauseGlyph) = CreateSatelliteButton("\uE769", "暂停 / 恢复 (L1)", () => PauseToggled?.Invoke());
        (micBtn, micGlyph) = CreateSatelliteButton("\uE720", "静音麦克风 (△)", () => MicToggled?.Invoke());
        (hidHideBtn, hidHideGlyph) = CreateSatelliteButton("\uE83D", "HidHide 全局接管 (□)", () => HidHideToggled?.Invoke());
        (hapticBtn, hapticGlyph) = CreateSatelliteButton("\uE945", "测试触觉 / 震动 (R1)", () => HapticTestRequested?.Invoke());

        var rightColumn = new StackPanel
        {
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { pauseBtn, micBtn, hidHideBtn, hapticBtn }
        };

        // --- Assemble main grid ---
        var mainColumns = new Grid();
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mainColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        Grid.SetColumn(leftColumn, 0);
        Grid.SetColumn(wheelCanvas, 1);
        Grid.SetColumn(rightColumn, 2);
        mainColumns.Children.Add(leftColumn);
        mainColumns.Children.Add(wheelCanvas);
        mainColumns.Children.Add(rightColumn);

        var hintBar = new TextBlock
        {
            Text = "左摇杆/鼠标选色球 · 松手或 × 确认 · 右摇杆调强度 · ○ 关闭",
            FontSize = 11,
            Opacity = 0.68,
            HorizontalAlignment = HorizontalAlignment.Center,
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

        bloomLayer = new Border
        {
            CornerRadius = new CornerRadius(15),
            IsHitTestVisible = false
        };

        shellBorder = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            Child = new Grid { Children = { bloomLayer, rootGrid } }
        };

        window.Content = shellBorder;
        RefreshVisuals();
    }

    static (Button Button, FontIcon Glyph) CreateSatelliteButton(string glyphCode, string tooltip, Action onClick)
    {
        var icon = new FontIcon
        {
            Glyph = glyphCode,
            FontFamily = IconFont,
            FontSize = 15
        };
        var btn = new Button
        {
            Width = 40,
            Height = 40,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1.2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = icon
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
        bool micMuted,
        bool managed,
        int intensity)
    {
        string nextModel = model ?? "";
        string nextProfile = string.IsNullOrWhiteSpace(profileName) ? "全局默认" : profileName;
        int nextIntensity = Math.Clamp(intensity, 0, 100);
        OutputMode nextPreview = IsOpen ? previewMode : currentMode;

        if (this.model == nextModel &&
            this.currentMode == currentMode &&
            this.previewMode == nextPreview &&
            this.profileName == nextProfile &&
            this.paused == paused &&
            this.waiting == waiting &&
            this.micMuted == micMuted &&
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
        this.micMuted = micMuted;
        this.managed = managed;
        this.intensity = nextIntensity;

        RefreshVisuals();
    }

    internal void Open(
        string? model,
        OutputMode currentMode,
        string? profileName,
        bool paused,
        bool waiting,
        bool micMuted,
        bool managed,
        int intensity)
    {
        if (disposed) return;

        primed = false;
        stickTilted = false;
        prevBits = 0;
        lastRightStickTick = 0;
        openedAt = Environment.TickCount64;

        this.model = model ?? "";
        this.currentMode = currentMode;
        this.previewMode = currentMode;
        this.profileName = string.IsNullOrWhiteSpace(profileName) ? "全局默认" : profileName;
        this.paused = paused;
        this.waiting = waiting;
        this.micMuted = micMuted;
        this.managed = managed;
        this.intensity = Math.Clamp(intensity, 0, 100);

        RefreshVisuals();
        PositionCentered();

        IsOpen = true;
        window.AppWindow.Show(!App.Testing);
        if (!App.Testing)
        {
            window.Activate();
            Shell.SetForegroundWindow(hwnd);
            rootGrid.Focus(FocusState.Programmatic);
            PlayEntrance();
        }
    }

    internal void Close()
    {
        if (disposed || !IsOpen) return;
        IsOpen = false;
        primed = false;
        stickTilted = false;
        draggingMeter = false;
        try { window.AppWindow.Hide(); } catch { }
        Closed?.Invoke();
    }

    internal void FeedGamepad(Frame frame)
    {
        if (!IsOpen || disposed) return;

        if (!primed)
        {
            prevBits = frame.Bits;
            primed = true;
            return;
        }

        int newlyPressed = frame.Bits & ~prevBits;
        prevBits = frame.Bits;

        // Left stick: polar selection & release-to-confirm
        double dx = (frame.LX - 127.5) / 127.5;
        double dy = (frame.LY - 127.5) / 127.5;
        double mag = Math.Sqrt(dx * dx + dy * dy);
        if (mag > 0.45)
        {
            stickTilted = true;
            double angleDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            SetPreview(NearestMode(angleDeg));
        }
        else if (stickTilted && mag < 0.25)
        {
            stickTilted = false;
            ConfirmMode(previewMode);
            return;
        }

        // Right stick Y: rate-limited intensity adjustment
        double ry = (frame.RY - 127.5) / 127.5;
        if (Math.Abs(ry) > 0.35)
        {
            long now = Environment.TickCount64;
            if (now - lastRightStickTick >= 50)
            {
                lastRightStickTick = now;
                int step = Math.Abs(ry) > 0.78 ? 4 : 2;
                AdjustIntensity(ry < 0 ? step : -step);
            }
        }

        // Edge-triggered buttons
        if ((newlyPressed & (1 << 1)) != 0) // × confirm
        {
            ConfirmMode(previewMode);
            return;
        }
        if ((newlyPressed & (1 << 2)) != 0) // ○ close
        {
            Close();
            return;
        }
        if ((newlyPressed & (1 << 3)) != 0) // △ toggle Mic
            MicToggled?.Invoke();
        if ((newlyPressed & (1 << 0)) != 0) // □ toggle HidHide
            HidHideToggled?.Invoke();
        if ((newlyPressed & (1 << 10)) != 0) // L1 toggle Pause
            PauseToggled?.Invoke();
        if ((newlyPressed & (1 << 11)) != 0) // R1 test haptics / rumble
            HapticTestRequested?.Invoke();

        // D-pad steps around the 6 polar orbs
        if ((newlyPressed & ((1 << 7) | (1 << 5))) != 0) // Right or Down
            StepPreview(+1);
        else if ((newlyPressed & ((1 << 6) | (1 << 4))) != 0) // Left or Up
            StepPreview(-1);
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsOpen) return;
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
                e.Handled = true;
                AdjustIntensity(-5);
                break;

            case VirtualKey.E:
                e.Handled = true;
                AdjustIntensity(+5);
                break;

            case VirtualKey.Escape:
                e.Handled = true;
                Close();
                break;
        }
    }

    void OnMeterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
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
        IntensityChanged?.Invoke(intensity);
    }

    void AdjustIntensity(int delta)
    {
        int next = Math.Clamp(intensity + delta, 0, 100);
        if (next == intensity) return;
        intensity = next;
        UpdateMeterVisual();
        IntensityChanged?.Invoke(intensity);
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
            btn.PointerEntered += (_, _) => SetPreview(capturedMode);
            btn.Click += (_, _) => ConfirmMode(capturedMode);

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

    void ConfirmMode(OutputMode chosen)
    {
        currentMode = chosen;
        previewMode = chosen;
        Close();
        ModeChosen?.Invoke(chosen);
    }

    OutputMode NearestMode(double angleDeg)
    {
        if (modeNodes.Count == 0) return OutputMode.XInput;
        int bestIdx = 0;
        double bestDiff = double.MaxValue;
        for (int i = 0; i < modeNodes.Count; i++)
        {
            double diff = Math.Abs(NormalizeAngle(angleDeg - modeNodes[i].AngleDeg));
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIdx = i;
            }
        }
        return modeNodes[bestIdx].Mode;
    }

    static double NormalizeAngle(double deg)
    {
        double a = (deg + 180.0) % 360.0;
        if (a < 0) a += 360.0;
        return a - 180.0;
    }

    void RefreshVisuals()
    {
        shellBorder.Background = GlassBackdrop.WindowFallbackFill(dark, level, backdrop.Supported);
        shellBorder.BorderBrush = GlassBackdrop.SpecularBorder(dark);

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

        // Update polar sector beam & center pointer ray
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

        // Update center glass core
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
        coreSubCaption.Text = previewMode != currentMode ? "松手或按 × 确认" : profileName;

        // Update 6 polar orb nodes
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
                node.Button.BorderBrush = GlassBackdrop.SpecularBorder(dark);
                node.Label.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        // Update left meter & right satellites
        UpdateMeterVisual();
        UpdateSatelliteVisuals();
    }

    void UpdateMeterVisual()
    {
        bool directMode = previewMode == OutputMode.Direct;
        meterIcon.Glyph = directMode ? "\uE767" : "\uE877";
        Color accent = ProtocolTheme.OutputColor(previewMode, model, paused, false);

        meterTrackBg.Background = new SolidColorBrush(
            dark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(42, 20, 32, 54));
        meterFill.Background = new SolidColorBrush(accent);
        meterThumb.Background = new SolidColorBrush(ProtocolTheme.OutputHiColor(previewMode, model, paused, false));

        double fillH = Math.Max(4.0, MeterTrackHeight * intensity / 100.0);
        meterFill.Height = fillH;
        double thumbBottom = Math.Clamp(fillH - meterThumb.Height * 0.5, 0, MeterTrackHeight - meterThumb.Height);
        meterThumb.Margin = new Thickness(0, 0, 0, thumbBottom);
        meterReadout.Text = intensity + "%";
    }

    void UpdateSatelliteVisuals()
    {
        pauseGlyph.Glyph = paused ? "\uE768" : "\uE769";
        StyleSatellite(pauseBtn, paused, ProtocolTheme.Keyboard);

        micGlyph.Glyph = micMuted ? "\uF781" : "\uE720";
        StyleSatellite(micBtn, micMuted, ProtocolTheme.DS4);

        StyleSatellite(hidHideBtn, managed, ProtocolTheme.DS5);

        StyleSatellite(hapticBtn, false, ProtocolTheme.XInput);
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
            btn.BorderBrush = GlassBackdrop.SpecularBorder(dark);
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
        var fig = new PathFigure
        {
            StartPoint = pInner1,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new LineSegment { Point = pOuter1 });
        fig.Segments.Add(new ArcSegment
        {
            Point = pOuter2,
            Size = new Size(rOuter, rOuter),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new LineSegment { Point = pInner2 });
        fig.Segments.Add(new ArcSegment
        {
            Point = pInner1,
            Size = new Size(rInner, rInner),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Counterclockwise
        });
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
        brush.GradientStops.Add(new GradientStop
        {
            Color = ProtocolTheme.WithAlpha(color, dark ? (byte)76 : (byte)52),
            Offset = 0.0
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = ProtocolTheme.WithAlpha(color, dark ? (byte)28 : (byte)18),
            Offset = 0.65
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = ProtocolTheme.WithAlpha(color, 0),
            Offset = 1.0
        });
        return brush;
    }

    void PositionCentered()
    {
        GetCursorPos(out var cursor);
        var area = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Primary).WorkArea;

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
        if (!shellBorder.IsLoaded || !UiSettings.AnimationsEnabled) return;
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
        backdrop.Dispose();
        try { window.Close(); } catch { }
    }
}
