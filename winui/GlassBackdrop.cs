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

    readonly Window window;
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
        if (disposed || !Supported || controller == null || config == null) return;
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

            default: // GlassLevel.Solid
                controller.TintOpacity = dark ? 0.90f : 0.92f;
                controller.LuminosityOpacity = dark ? 0.95f : 0.96f;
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
        if (acrylicActive) return new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        Color fill = dark
            ? level switch
            {
                GlassLevel.Ultra => Color.FromArgb(236, 16, 20, 30),
                GlassLevel.High => Color.FromArgb(244, 18, 22, 32),
                _ => Color.FromArgb(255, 22, 26, 36)
            }
            : level switch
            {
                GlassLevel.Ultra => Color.FromArgb(238, 245, 248, 253),
                GlassLevel.High => Color.FromArgb(246, 243, 246, 252),
                _ => Color.FromArgb(255, 240, 244, 250)
            };

        return new SolidColorBrush(fill);
    }

    internal static Brush CardFill(bool dark, GlassLevel level)
    {
        Color fill = dark
            ? level switch
            {
                GlassLevel.Ultra => Color.FromArgb(92, 28, 34, 48),
                GlassLevel.High => Color.FromArgb(136, 26, 32, 46),
                _ => Color.FromArgb(228, 30, 35, 48)
            }
            : level switch
            {
                GlassLevel.Ultra => Color.FromArgb(146, 255, 255, 255),
                GlassLevel.High => Color.FromArgb(184, 255, 255, 255),
                _ => Color.FromArgb(238, 255, 255, 255)
            };

        return new SolidColorBrush(fill);
    }

    internal static Brush SpecularBorder(bool dark)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.15, 0.0),
            EndPoint = new Point(0.85, 1.0)
        };

        if (dark)
        {
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(68, 255, 255, 255), Offset = 0.0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(22, 255, 255, 255), Offset = 0.45 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(16, 255, 255, 255), Offset = 1.0 });
        }
        else
        {
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(192, 255, 255, 255), Offset = 0.0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(46, 25, 40, 70), Offset = 0.55 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(32, 20, 35, 65), Offset = 1.0 });
        }

        return brush;
    }

    internal static Brush AmbientBloom(Color inColor, Color outColor, bool dark, bool muted)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.12, 0.10),
            EndPoint = new Point(0.88, 0.90)
        };

        if (muted)
        {
            byte a = dark ? (byte)18 : (byte)12;
            Color neutral = ProtocolTheme.WithAlpha(ProtocolTheme.MutedGray, a);
            brush.GradientStops.Add(new GradientStop { Color = neutral, Offset = 0.0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, neutral.R, neutral.G, neutral.B), Offset = 1.0 });
            return brush;
        }

        byte edgeIn = dark ? (byte)44 : (byte)28;
        byte center = dark ? (byte)18 : (byte)12;
        byte edgeOut = dark ? (byte)46 : (byte)30;
        Color mid = ProtocolTheme.Mix(inColor, outColor, 0.5);

        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(inColor, edgeIn), Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(mid, center), Offset = 0.50 });
        brush.GradientStops.Add(new GradientStop { Color = ProtocolTheme.WithAlpha(outColor, edgeOut), Offset = 1.0 });
        return brush;
    }

    internal static void ApplyWindowCorners(nint hwnd, bool round = true)
    {
        if (hwnd == 0) return;
        int pref = round ? 2 : 1; // DWMWCP_ROUND = 2, DWMWCP_DONOTROUND = 1
        try { _ = DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int)); }
        catch { }
    }
}
