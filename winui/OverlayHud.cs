using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace ControllerHelper;

internal sealed class OverlayHud : IDisposable
{
    const int GwlExStyle = -20;
    const nint WsExTopmost = 0x00000008;
    const nint WsExTransparent = 0x00000020;
    const nint WsExToolWindow = 0x00000080;
    const nint WsExNoActivate = 0x08000000;
    const int SwHide = 0;
    const int SwShowNoActivate = 4;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoActivate = 0x0010;
    const uint SwpFrameChanged = 0x0020;
    const int HudWidthDip = 304;
    const int HudHeightDip = 62;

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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint hwnd);

    static readonly UISettings UiSettings = new();

    readonly Window window;
    readonly nint hwnd;
    readonly GlassBackdrop backdrop;
    readonly Border shellBorder;
    readonly Border bloomLayer;
    readonly DualCircleOrb orb;
    readonly TextBlock titleText;
    readonly TextBlock subtitleText;
    readonly DispatcherQueueTimer hideTimer;

    bool dark;
    GlassLevel level;
    bool disposed;

    internal bool IsVisible { get; private set; }
    internal FrameworkElement VisualRoot => shellBorder;

    internal OverlayHud(bool dark = true, GlassLevel level = GlassLevel.Ultra)
    {
        this.dark = dark;
        this.level = level;

        window = new Window { Title = "ControllerHelper HUD" };
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

        var appWindow = window.AppWindow;
        try { appWindow.IsShownInSwitchers = false; } catch (NotImplementedException) { }

        appWindow.Closing += (_, e) =>
        {
            if (disposed) return;
            e.Cancel = true;
            Hide();
        };

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        ApplyOverlayExStyles();

        backdrop = new GlassBackdrop(window, GlassRole.Hud, dark, level);
        GlassBackdrop.ApplyChrome(hwnd, dark);

        orb = new DualCircleOrb(OrbSize.Mini);
        titleText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            LineHeight = 18,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        subtitleText = new TextBlock
        {
            FontSize = 11.5,
            LineHeight = 16,
            Padding = new Thickness(0, 0, 0, 1),
            Opacity = 0.78,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var labels = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { titleText, subtitleText }
        };

        var contentGrid = new Grid
        {
            ColumnSpacing = 11,
            Padding = new Thickness(14, 9, 16, 9),
            VerticalAlignment = VerticalAlignment.Center
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(orb, 0);
        Grid.SetColumn(labels, 1);
        contentGrid.Children.Add(orb);
        contentGrid.Children.Add(labels);

        bloomLayer = new Border
        {
            CornerRadius = new CornerRadius(7),
            IsHitTestVisible = false
        };

        var layers = new Grid { Children = { bloomLayer, contentGrid } };

        shellBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            Child = layers
        };

        window.Content = shellBorder;
        ApplySurfaceTheme();

        hideTimer = window.DispatcherQueue.CreateTimer();
        hideTimer.Interval = TimeSpan.FromMilliseconds(1800);
        hideTimer.IsRepeating = false;
        hideTimer.Tick += (_, _) => Hide();
    }

    void ApplyOverlayExStyles()
    {
        if (hwnd == 0) return;
        try
        {
            nint style = GetWindowLongPtrW(hwnd, GwlExStyle);
            nint next = style | WsExTopmost | WsExTransparent | WsExToolWindow | WsExNoActivate;
            SetWindowLongPtrW(hwnd, GwlExStyle, next);
            SetWindowPos(hwnd, new nint(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }
        catch { }
    }

    internal void SetTheme(bool dark, GlassLevel level)
    {
        this.dark = dark;
        this.level = level;
        if (disposed) return;

        backdrop.Apply(dark, level);
        shellBorder.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        ApplySurfaceTheme();
    }

    void ApplySurfaceTheme()
    {
        double scale = shellBorder.XamlRoot?.RasterizationScale ?? 1.0;
        shellBorder.Background = GlassBackdrop.WindowFallbackFill(dark, level, backdrop.Supported);
        shellBorder.BorderThickness = GlassBackdrop.HairlineThickness(scale);
        shellBorder.BorderBrush = GlassBackdrop.WindowHairlineBrush(dark);
    }

    internal void Show(string title, string subtitle, Status s, bool paused = false, int durationMs = 1800)
    {
        bool connected = s.Connected;
        bool waiting = !paused && !connected;
        bool direct = !paused && connected && s.Released;
        Show(title, subtitle, s.Model, s.Released ? OutputMode.Direct : s.Mode, paused, waiting, direct, durationMs);
    }

    internal void Show(
        string title,
        string subtitle,
        string? model,
        OutputMode mode,
        bool paused = false,
        bool waiting = false,
        bool direct = false,
        int durationMs = 1800)
    {
        if (disposed) return;

        hideTimer.Stop();

        titleText.Text = title;
        subtitleText.Text = subtitle;
        subtitleText.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;

        orb.Update(model, mode, paused, waiting, direct, dark: dark);

        var inColor = ProtocolTheme.InputColor(model, paused, waiting);
        var outColor = ProtocolTheme.OutputColor(mode, model, paused, waiting);
        bloomLayer.Background = GlassBackdrop.AmbientBloom(inColor, outColor, dark, paused || waiting);

        PositionTopRight();
        ApplyOverlayExStyles();

        if (!App.Testing)
        {
            ShowWindow(hwnd, SwShowNoActivate);
            PlayEntrance();
        }
        else
        {
            window.AppWindow.Show(false);
        }

        IsVisible = true;
        hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 400, 6000));
        hideTimer.Start();
    }

    internal void Hide()
    {
        if (disposed) return;
        hideTimer.Stop();
        if (!IsVisible) return;
        IsVisible = false;
        try
        {
            if (App.Testing) window.AppWindow.Hide();
            else ShowWindow(hwnd, SwHide);
        }
        catch { }
    }

    void PositionTopRight()
    {
        GetCursorPos(out var cursor);
        var area = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Primary).WorkArea;

        if (!App.Testing && !IsVisible)
            window.AppWindow.Move(new PointInt32(area.X + 8, area.Y + 8));

        double scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
        int w = Math.Min(area.Width - 16, (int)Math.Ceiling(HudWidthDip * scale));
        int h = Math.Min(area.Height - 16, (int)Math.Ceiling(HudHeightDip * scale));
        int margin = (int)Math.Round(16 * scale);
        int x = area.X + area.Width - w - margin;
        int y = area.Y + margin;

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

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0.0f, 0.0f);
        fade.InsertKeyFrame(1.0f, 1.0f);
        fade.Duration = TimeSpan.FromMilliseconds(160);
        visual.StartAnimation("Opacity", fade);

        ElementCompositionPreview.SetIsTranslationEnabled(shellBorder, true);
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0.0f, new Vector3(14f, 0f, 0f));
        slide.InsertKeyFrame(1.0f, Vector3.Zero,
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.18f, 0.9f), new Vector2(0.24f, 1f)));
        slide.Duration = TimeSpan.FromMilliseconds(190);
        visual.StartAnimation("Translation", slide);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        hideTimer.Stop();
        IsVisible = false;
        backdrop.Dispose();
        try { window.Close(); } catch { }
    }
}
