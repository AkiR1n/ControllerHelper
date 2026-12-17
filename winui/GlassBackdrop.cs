using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using WinRT;

namespace ControllerHelper;

internal sealed class GlassBackdrop : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(
        [In] DispatcherQueueOptions options,
        out nint dispatcherQueueController);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    const int GwlStyle = -16;
    const nint WsBorder = 0x00800000;
    const nint WsDlgFrame = 0x00400000;
    const nint WsThickFrame = 0x00040000;
    const nint WsFrameMask = WsBorder | WsDlgFrame | WsThickFrame;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;
    const uint SwpFrameChanged = 0x0020;

    static nint dispatcherQueueController;

    static void EnsureDispatcherQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
        if (dispatcherQueueController != 0) return;
        var options = new DispatcherQueueOptions
        {
            dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
            threadType = 2,    // DQTYPE_THREAD_CURRENT
            apartmentType = 2  // DQTAT_COM_STA
        };
        _ = CreateDispatcherQueueController(options, out dispatcherQueueController);
    }

    const int DwmwaUseImmersiveDarkMode = 20;
    const int DwmwaWindowCornerPreference = 33;
    const int DwmwaBorderColor = 34;
    const int DwmwaColorNone = unchecked((int)0xFFFFFFFEu);
    const int DwmwaColorDefault = unchecked((int)0xFFFFFFFFu);

    readonly Window window;
    readonly Windows.UI.ViewManagement.AccessibilitySettings access = new();
    DesktopAcrylicController? controller;
    SystemBackdropConfiguration? config;
    bool disposed;

    internal GlassRole Role { get; }
    internal bool Supported { get; private set; }
    internal bool Dark { get; private set; }
    internal GlassLevel Level { get; private set; }

    internal GlassBackdrop(Window window, GlassRole role, bool dark = true, GlassLevel level = GlassLevel.Ultra)
    {
        this.window = window;
        Role = role;
        Dark = dark;
        Level = level;

        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;

        Attach(dark, level);
    }

    void Attach(bool dark, GlassLevel level)
    {
        if (App.Testing) return;
        try
        {
            if (!DesktopAcrylicController.IsSupported()) return;
            EnsureDispatcherQueue();

            config = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light
            };

            controller = new DesktopAcrylicController
            {
                Kind = Role is GlassRole.Hud or GlassRole.Flyout or GlassRole.Radial
                    ? DesktopAcrylicKind.Thin
                    : DesktopAcrylicKind.Base
            };

            ApplyVisual(dark, level);

            var target = window.As<ICompositionSupportsSystemBackdrop>();
            if (!controller.AddSystemBackdropTarget(target))
            {
                ReleaseController();
                return;
            }

            controller.SetSystemBackdropConfiguration(config);
            Supported = true;
        }
        catch
        {
            ReleaseController();
        }
    }

    internal void Apply(bool dark, GlassLevel level)
    {
        Dark = dark;
        Level = level;
        if (disposed) return;
        ApplyChrome(WinRT.Interop.WindowNative.GetWindowHandle(window), dark, access.HighContrast);
        if (!Supported || controller == null || config == null) return;
        try
        {
            config.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
            ApplyVisual(dark, level);
        }
        catch
        {
            ReleaseController();
        }
    }

    void ApplyVisual(bool dark, GlassLevel level)
    {
        if (controller == null) return;

        bool workbench = Role == GlassRole.Workbench;
        controller.TintColor = dark
            ? (workbench ? Color.FromArgb(255, 18, 22, 30) : Color.FromArgb(255, 14, 18, 26))
            : (workbench ? Color.FromArgb(255, 245, 248, 253) : Color.FromArgb(255, 248, 250, 255));

        controller.FallbackColor = dark
            ? Color.FromArgb(255, 20, 24, 34)
            : Color.FromArgb(255, 242, 246, 252);

        switch (level)
        {
            case GlassLevel.Ultra:
                controller.TintOpacity = dark
                    ? (workbench ? 0.24f : 0.18f)
                    : (workbench ? 0.30f : 0.24f);
                controller.LuminosityOpacity = dark
                    ? (workbench ? 0.50f : 0.44f)
                    : (workbench ? 0.58f : 0.52f);
                break;

            case GlassLevel.High:
                controller.TintOpacity = dark ? 0.36f : 0.44f;
                controller.LuminosityOpacity = dark ? 0.62f : 0.72f;
                break;

            default: // GlassLevel.Solid — genuinely opaque surface
                controller.TintOpacity = 1.0f;
                controller.LuminosityOpacity = 1.0f;
                break;
        }
    }

    void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (config != null)
        {
            // Keep acrylic glassy even when unfocused over games or while switching panels.
            config.IsInputActive = true;
        }
    }

    void OnWindowClosed(object sender, WindowEventArgs args) => Dispose();

    void ReleaseController()
    {
        Supported = false;
        if (controller != null)
        {
            try { controller.Dispose(); } catch { }
            controller = null;
        }
        config = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { window.Activated -= OnWindowActivated; } catch { }
        try { window.Closed -= OnWindowClosed; } catch { }
        ReleaseController();
    }

    internal static Brush WindowFallbackFill(bool dark, GlassLevel level, bool acrylicActive)
    {
        if (acrylicActive && level != GlassLevel.Solid) return new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        Color fill = dark
            ? level switch
            {
                GlassLevel.Ultra => Color.FromArgb(236, 20, 23, 30),
                GlassLevel.High => Color.FromArgb(244, 24, 27, 34),
                _ => Color.FromArgb(255, 28, 31, 38)
            }
            : level switch
            {
                GlassLevel.Ultra => Color.FromArgb(238, 246, 248, 252),
                GlassLevel.High => Color.FromArgb(246, 243, 245, 249),
                _ => Color.FromArgb(255, 243, 243, 243)
            };

        return new SolidColorBrush(fill);
    }

    internal static Brush CardFill(bool dark, GlassLevel level)
    {
        Color fill = dark
            ? level switch
            {
                GlassLevel.Ultra => Color.FromArgb(88, 34, 38, 48),
                GlassLevel.High => Color.FromArgb(128, 36, 40, 50),
                _ => Color.FromArgb(255, 38, 41, 48)
            }
            : level switch
            {
                GlassLevel.Ultra => Color.FromArgb(156, 255, 255, 255),
                GlassLevel.High => Color.FromArgb(196, 255, 255, 255),
                _ => Color.FromArgb(255, 252, 252, 252)
            };

        return new SolidColorBrush(fill);
    }

    internal static Thickness WindowBorderThickness(bool highContrast, double scale) =>
        highContrast ? HairlineThickness(scale) : new Thickness(0);

    internal static Brush? WindowBorderBrush(bool dark, bool highContrast)
    {
        if (!highContrast) return null;
        try { return (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"]; }
        catch { return WindowHairlineBrush(dark); }
    }

    internal static CornerRadius WindowCornerRadius(double testingRadius = 8.0) =>
        App.Testing ? new CornerRadius(testingRadius) : new CornerRadius(0);

    internal static bool IsHighContrast()
    {
        try { return new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast; }
        catch { return false; }
    }

    // Native Windows 11 single 1-physical-pixel fallback hairline (used only for high-contrast/accessibility).
    internal static Brush WindowHairlineBrush(bool dark) =>
        new SolidColorBrush(dark
            ? Color.FromArgb(0x18, 255, 255, 255)
            : Color.FromArgb(0x16, 0, 0, 0));

    // Native Windows 11 subtle card border (Fluent 2 CardStrokeColorDefault).
    internal static Brush CardStroke(bool dark) =>
        new SolidColorBrush(dark
            ? Color.FromArgb(0x18, 255, 255, 255)
            : Color.FromArgb(0x12, 0, 0, 0));

    // Ultra-delicate horizontal section separator for frameless acrylic flyout surfaces.
    internal static Brush SubtleDividerBrush(bool dark) =>
        new SolidColorBrush(dark
            ? Color.FromArgb(0x14, 255, 255, 255)
            : Color.FromArgb(0x14, 0, 0, 0));

    internal static Thickness HairlineThickness(double scale)
    {
        double px = 1.0 / Math.Max(1.0, scale);
        return new Thickness(px);
    }

    // Kept for legacy callers; softened to subtle Win11 Fluent 2 elevation stroke (no bright white edge).
    internal static Brush SpecularBorder(bool dark) => CardStroke(dark);

    internal static Brush AmbientBloom(Color inColor, Color outColor, bool dark, bool muted)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0)
        };

        if (muted)
        {
            byte a = dark ? (byte)14 : (byte)10;
            Color neutral = ProtocolTheme.WithAlpha(ProtocolTheme.MutedGray, a);
            brush.GradientStops.Add(new GradientStop { Color = neutral, Offset = 0.0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, neutral.R, neutral.G, neutral.B), Offset = 1.0 });
            return brush;
        }

        byte edgeIn = dark ? (byte)32 : (byte)20;
        byte center = dark ? (byte)10 : (byte)7;
        byte edgeOut = dark ? (byte)34 : (byte)22;
        Color mid = ProtocolTheme.Mix(inColor, outColor, 0.5);

        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(inColor, edgeIn), Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(mid, center), Offset = 0.50 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(outColor, edgeOut), Offset = 1.0 });
        return brush;
    }

    internal static string ApplyChrome(nint hwnd, bool dark, bool highContrast = false, bool round = true)
    {
        if (hwnd == 0) return "hwnd=0";

        nint styleAfter = 0;
        try
        {
            // WindowsAppSDK 1.6-1.8 OverlappedPresenter.SetBorderAndTitleBar(false, false) can retain
            // WS_BORDER / WS_DLGFRAME / WS_THICKFRAME on non-resizable windows, producing a white outer rim.
            nint style = GetWindowLongPtrW(hwnd, GwlStyle);
            nint cleaned = style & ~WsFrameMask;
            if (cleaned != style)
            {
                SetWindowLongPtrW(hwnd, GwlStyle, cleaned);
                SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            }
            styleAfter = GetWindowLongPtrW(hwnd, GwlStyle);
        }
        catch { }

        int hrDark = -1, hrCorner = -1, hrBorder = -1;
        try
        {
            int darkVal = dark ? 1 : 0;
            hrDark = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkVal, sizeof(int));
        }
        catch { }

        try
        {
            int pref = round ? 2 : 1; // DWMWCP_ROUND = 2, DWMWCP_DONOTROUND = 1
            hrCorner = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch { }

        try
        {
            // Suppress Windows 11's default bright/accent DWM outer border on borderless acrylic flyouts;
            // restore OS default border under High Contrast for accessibility.
            int border = highContrast ? DwmwaColorDefault : DwmwaColorNone;
            hrBorder = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
        }
        catch { }

        return $"style=0x{styleAfter:X} hrDark=0x{hrDark:X} hrCorner=0x{hrCorner:X} hrBorder=0x{hrBorder:X}";
    }

    internal static void ApplyWindowCorners(nint hwnd, bool round = true) =>
        _ = ApplyChrome(hwnd, dark: true, highContrast: false, round: round);
}
