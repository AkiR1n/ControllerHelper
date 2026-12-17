using System;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace ControllerHelper;

internal enum GlassLevel
{
    Ultra = 0,
    High = 1,
    Solid = 2
}

internal enum GlassRole
{
    Hud,
    Flyout,
    Workbench,
    Radial
}

internal static class ProtocolTheme
{
    internal static readonly Color DS5 = Rgb(0x28, 0x82, 0xED);
    internal static readonly Color DS5Hi = Rgb(0x56, 0xD7, 0xF5);
    internal static readonly Color DS5DarkText = Rgb(0x1A, 0x66, 0xC7);

    internal static readonly Color DSE = Rgb(0x97, 0x50, 0xED);
    internal static readonly Color DSEHi = Rgb(0xD1, 0x99, 0xFF);
    internal static readonly Color DSEDarkText = Rgb(0x72, 0x2E, 0xD1);

    internal static readonly Color XInput = Rgb(0x16, 0xAF, 0x57);
    internal static readonly Color XInputHi = Rgb(0x7E, 0xE9, 0xA8);
    internal static readonly Color XInputDarkText = Rgb(0x0F, 0x8A, 0x43);

    internal static readonly Color DS4 = Rgb(0xF4, 0x7F, 0x82);
    internal static readonly Color DS4Hi = Rgb(0xFF, 0xB9, 0xBC);
    internal static readonly Color DS4DarkText = Rgb(0xC8, 0x4C, 0x52);

    internal static readonly Color Keyboard = Rgb(0xEF, 0x92, 0x11);
    internal static readonly Color KeyboardHi = Rgb(0xFF, 0xCA, 0x70);
    internal static readonly Color KeyboardDarkText = Rgb(0xB8, 0x64, 0x00);

    internal static readonly Color MutedGray = Rgb(0x83, 0x90, 0xA0);
    internal static readonly Color MutedGrayHi = Rgb(0xB2, 0xBD, 0xCB);
    internal static readonly Color MutedGrayDarkText = Rgb(0x58, 0x64, 0x75);

    internal static readonly Color AmberWarn = Rgb(0xF5, 0x9E, 0x0B);
    internal static readonly Color AmberWarnDarkText = Rgb(0xB4, 0x53, 0x09);

    internal static readonly Color DeepInk = Rgb(0x10, 0x16, 0x27);
    internal static readonly Color ShadowInk = Rgb(0x0B, 0x10, 0x20);
    internal static readonly Color ContactInk = Rgb(0x10, 0x14, 0x27);

    // Unified upper-left studio light direction L = (-0.6, -0.8), angle 233.13°
    internal const double LightX = -0.6;
    internal const double LightY = -0.8;

    static readonly double[] FaceOffsets = [0.00, 0.14, 0.32, 0.56, 0.84, 1.00];
    static readonly double[] LightInkMix = [0.025, 0.035, 0.050, 0.065, 0.085, 0.105];

    static readonly Color[] DseFaceStops =
    [
        Rgb(0xB1, 0x6F, 0xF6), Rgb(0xA3, 0x5D, 0xEF), Rgb(0x97, 0x50, 0xED),
        Rgb(0x88, 0x45, 0xD7), Rgb(0x73, 0x38, 0xBC), Rgb(0x64, 0x2E, 0xAB)
    ];
    static readonly Color[] Ds5FaceStops =
    [
        Rgb(0x39, 0x96, 0xDC), Rgb(0x30, 0x8D, 0xEE), Rgb(0x28, 0x82, 0xED),
        Rgb(0x24, 0x74, 0xD9), Rgb(0x1B, 0x60, 0xBA), Rgb(0x16, 0x50, 0xA7)
    ];
    static readonly Color[] XInputFaceStops =
    [
        Rgb(0x32, 0xA4, 0x60), Rgb(0x1E, 0xA3, 0x54), Rgb(0x15, 0x9C, 0x4C),
        Rgb(0x11, 0x8B, 0x47), Rgb(0x0C, 0x73, 0x3E), Rgb(0x08, 0x65, 0x39)
    ];
    static readonly Color[] Ds4FaceStops =
    [
        Rgb(0xE9, 0x67, 0x73), Rgb(0xE5, 0x5C, 0x6A), Rgb(0xDC, 0x53, 0x63),
        Rgb(0xCD, 0x48, 0x5C), Rgb(0xB2, 0x3B, 0x51), Rgb(0xA1, 0x32, 0x4C)
    ];
    static readonly Color[] KeyboardFaceStops =
    [
        Rgb(0xCF, 0x7A, 0x10), Rgb(0xC7, 0x73, 0x09), Rgb(0xBE, 0x6A, 0x08),
        Rgb(0xAD, 0x58, 0x07), Rgb(0x99, 0x46, 0x05), Rgb(0x85, 0x39, 0x04)
    ];
    static readonly Color[] PausedFaceStops =
    [
        Rgb(0x86, 0x91, 0xA0), Rgb(0x80, 0x8B, 0x9D), Rgb(0x78, 0x84, 0x98),
        Rgb(0x6B, 0x79, 0x8D), Rgb(0x5F, 0x6B, 0x80), Rgb(0x52, 0x5F, 0x74)
    ];

    internal static readonly OutputMode[] AllModes =
    [
        OutputMode.XInput,
        OutputMode.DS4,
        OutputMode.DS5,
        OutputMode.Direct,
        OutputMode.DSE,
        OutputMode.Keyboard
    ];

    internal static readonly OutputMode[] StandardModes =
    [
        OutputMode.XInput,
        OutputMode.DS4,
        OutputMode.Direct,
        OutputMode.Keyboard
    ];

    internal static readonly OutputMode[] EdgeModes =
    [
        OutputMode.XInput,
        OutputMode.DS4,
        OutputMode.DS5,
        OutputMode.Direct,
        OutputMode.Keyboard
    ];

    // Context-aware output modes:
    // - DualSense Edge connected -> 5 modes (allows downgrading DSE -> virtual DS5 for older games)
    // - Standard DualSense connected -> 4 modes (Xbox / DS4 / Direct / Keyboard; hides DS5 & DSE)
    // - Disconnected/waiting -> 4 modes unless the edited profile is already DS5
    internal static OutputMode[] ModesFor(string? model, OutputMode currentMode = OutputMode.Direct)
    {
        if (IsEdge(model)) return EdgeModes;
        if (string.IsNullOrEmpty(model) && currentMode == OutputMode.DS5) return EdgeModes;
        return StandardModes;
    }

    internal static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    internal static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    internal static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    internal static bool IsEdge(string? model) =>
        !string.IsNullOrEmpty(model) && model.Contains("Edge", StringComparison.OrdinalIgnoreCase);

    internal static Color InputColor(string? model, bool paused, bool waiting) =>
        paused || waiting ? MutedGray : IsEdge(model) ? DSE : DS5;

    internal static Color InputHiColor(string? model, bool paused, bool waiting) =>
        paused || waiting ? MutedGrayHi : IsEdge(model) ? DSEHi : DS5Hi;

    internal static Color InputTextColor(string? model, bool paused, bool waiting, bool dark)
    {
        if (paused || waiting) return dark ? MutedGrayHi : MutedGrayDarkText;
        return IsEdge(model)
            ? (dark ? DSEHi : DSEDarkText)
            : (dark ? DS5Hi : DS5DarkText);
    }

    internal static Color OutputColor(OutputMode mode, string? model, bool paused, bool waiting)
    {
        if (paused || waiting) return MutedGray;
        return mode switch
        {
            OutputMode.XInput => XInput,
            OutputMode.DS4 => DS4,
            OutputMode.DS5 => DS5,
            OutputMode.DSE => DSE,
            OutputMode.Keyboard => Keyboard,
            OutputMode.Direct => InputColor(model, false, false),
            _ => MutedGray
        };
    }

    internal static Color OutputHiColor(OutputMode mode, string? model, bool paused, bool waiting)
    {
        if (paused || waiting) return MutedGrayHi;
        return mode switch
        {
            OutputMode.XInput => XInputHi,
            OutputMode.DS4 => DS4Hi,
            OutputMode.DS5 => DS5Hi,
            OutputMode.DSE => DSEHi,
            OutputMode.Keyboard => KeyboardHi,
            OutputMode.Direct => InputHiColor(model, false, false),
            _ => MutedGrayHi
        };
    }

    internal static Color OutputTextColor(OutputMode mode, string? model, bool paused, bool waiting, bool dark)
    {
        if (paused || waiting) return dark ? MutedGrayHi : MutedGrayDarkText;
        return mode switch
        {
            OutputMode.XInput => dark ? XInputHi : XInputDarkText,
            OutputMode.DS4 => dark ? DS4Hi : DS4DarkText,
            OutputMode.DS5 => dark ? DS5Hi : DS5DarkText,
            OutputMode.DSE => dark ? DSEHi : DSEDarkText,
            OutputMode.Keyboard => dark ? KeyboardHi : KeyboardDarkText,
            OutputMode.Direct => InputTextColor(model, false, false, dark),
            _ => dark ? MutedGrayHi : MutedGrayDarkText
        };
    }

    // ---- Satin-Enamel Studio Material Factories (Single Upper-Left Light) ----

    static Color[] ResolveFaceStops(Color baseColor, bool paused)
    {
        if (paused) return PausedFaceStops;
        if (baseColor == DSE) return DseFaceStops;
        if (baseColor == DS5) return Ds5FaceStops;
        if (baseColor == XInput) return XInputFaceStops;
        if (baseColor == DS4) return Ds4FaceStops;
        if (baseColor == Keyboard) return KeyboardFaceStops;
        if (baseColor == MutedGray) return PausedFaceStops;

        return
        [
            Mix(baseColor, Rgb(255, 255, 255), 0.20),
            Mix(baseColor, Rgb(255, 255, 255), 0.10),
            baseColor,
            Mix(baseColor, DeepInk, 0.12),
            Mix(baseColor, DeepInk, 0.24),
            Mix(baseColor, DeepInk, 0.34)
        ];
    }

    internal static RadialGradientBrush CreateFaceBrush(Point center, double radius, Color baseColor, bool paused, bool dark)
    {
        Color[] stops = ResolveFaceStops(baseColor, paused);
        var focus = new Point(center.X + 0.55 * radius * LightX, center.Y + 0.55 * radius * LightY);
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = focus,
            GradientOrigin = focus,
            RadiusX = 1.55 * radius,
            RadiusY = 1.55 * radius
        };
        for (int i = 0; i < FaceOffsets.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = FaceOffsets[i],
                Color = dark ? stops[i] : Mix(stops[i], DeepInk, LightInkMix[i])
            });
        }
        return brush;
    }

    // Simplified 3-stop radial enamel field for Mini (24px) and ProtocolSwatches (14/18/24px).
    internal static RadialGradientBrush CreateSwatchFaceBrush(Point center, double radius, Color baseColor, Color hiColor, bool paused, bool dark)
    {
        Color b = paused ? MutedGray : baseColor;
        Color h = paused ? MutedGrayHi : hiColor;
        Color[] raw = [Mix(b, h, 0.32), b, Mix(b, DeepInk, 0.21)];
        double[] offsets = [0.0, 0.36, 1.0];
        double[] lightMix = [0.04, 0.07, 0.12];

        var focus = new Point(center.X + 0.55 * radius * LightX, center.Y + 0.55 * radius * LightY);
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = focus,
            GradientOrigin = focus,
            RadiusX = 1.55 * radius,
            RadiusY = 1.55 * radius
        };
        for (int i = 0; i < raw.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = offsets[i],
                Color = dark ? raw[i] : Mix(raw[i], DeepInk, lightMix[i])
            });
        }
        return brush;
    }

    internal static LinearGradientBrush CreateDirectBandBrush(Point center, double radius, Color baseColor, Color hiColor, bool dark)
    {
        Color[] raw =
        [
            Mix(baseColor, hiColor, 0.44),
            Mix(baseColor, hiColor, 0.13),
            baseColor,
            Mix(baseColor, DeepInk, 0.23)
        ];
        double[] offsets = [0.0, 0.32, 0.66, 1.0];
        double[] lightMix = [0.10, 0.09, 0.08, 0.08];

        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(center.X + radius * LightX, center.Y + radius * LightY),
            EndPoint = new Point(center.X - radius * LightX, center.Y - radius * LightY)
        };
        for (int i = 0; i < raw.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = offsets[i],
                Color = dark ? raw[i] : Mix(raw[i], DeepInk, lightMix[i])
            });
        }
        return brush;
    }

    internal static LinearGradientBrush CreateWaitingBandBrush(Point center, double radius, bool dark)
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(center.X + radius * LightX, center.Y + radius * LightY),
            EndPoint = new Point(center.X - radius * LightX, center.Y - radius * LightY)
        };
        brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = dark ? Rgb(0xA2, 0xAE, 0xBC) : Rgb(0x73, 0x7F, 0x92) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = dark ? Rgb(0x73, 0x7F, 0x91) : Rgb(0x56, 0x63, 0x77) });
        return brush;
    }

    internal static SolidColorBrush CreateGlintBrush(Color hiColor, byte alpha)
    {
        Color tint = Mix(hiColor, Rgb(255, 255, 255), 0.78);
        return new SolidColorBrush(WithAlpha(tint, alpha));
    }

    internal static RadialGradientBrush CreateLocalShadowBrush(Color baseColor, bool isFront, bool dark)
    {
        Color rgb = Mix(ShadowInk, baseColor, isFront ? 0.12 : 0.16);
        double peak = isFront ? (dark ? 86.0 : 56.0) : (dark ? 58.0 : 38.0);
        double[] offsets = [0.0, 0.48, 0.74, 1.0];
        double[] mult = [1.0, 0.84, 0.36, 0.0];

        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        for (int i = 0; i < offsets.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = offsets[i],
                Color = WithAlpha(rgb, (byte)Math.Round(peak * mult[i]))
            });
        }
        return brush;
    }

    internal static RadialGradientBrush CreateContactShadeBrush(Point outputCenter, double cutRadius, bool dark)
    {
        double outerR = cutRadius + 6.0;
        double scale = dark ? 1.0 : 0.8;
        double[] dists = [cutRadius + 0.35, cutRadius + 1.35, cutRadius + 3.20, outerR];
        double[] alphas = [0.0, 20.0, 10.0, 0.0];

        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = outputCenter,
            GradientOrigin = outputCenter,
            RadiusX = outerR,
            RadiusY = outerR
        };
        for (int i = 0; i < dists.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = Math.Clamp(dists[i] / outerR, 0.0, 1.0),
                Color = WithAlpha(ContactInk, (byte)Math.Round(alphas[i] * scale))
            });
        }
        return brush;
    }

    // Legacy fallback radial brush (consistent upper-left light) for any simple circle controls.
    internal static RadialGradientBrush OrbGradient(Color baseColor, bool paused, bool dark = true)
    {
        Color[] stops = ResolveFaceStops(baseColor, paused);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.34, 0.28),
            GradientOrigin = new Point(0.34, 0.28),
            RadiusX = 0.78,
            RadiusY = 0.78
        };
        for (int i = 0; i < FaceOffsets.Length; i++)
        {
            brush.GradientStops.Add(new GradientStop
            {
                Offset = FaceOffsets[i],
                Color = dark ? stops[i] : Mix(stops[i], DeepInk, LightInkMix[i])
            });
        }
        return brush;
    }

    internal static string OutputShortName(OutputMode mode) => mode switch
    {
        OutputMode.XInput => "Xbox",
        OutputMode.Direct => "直连",
        OutputMode.DS4 => "DS4",
        OutputMode.DS5 => "DS5",
        OutputMode.DSE => "DSE",
        OutputMode.Keyboard => "键盘",
        _ => mode.ToString()
    };

    internal static string OutputFullName(OutputMode mode) => mode switch
    {
        OutputMode.XInput => "Xbox 360",
        OutputMode.Direct => "原生直连",
        OutputMode.DS4 => "DualShock 4",
        OutputMode.DS5 => "DualSense",
        OutputMode.DSE => "DualSense Edge",
        OutputMode.Keyboard => "键盘模式",
        _ => mode.ToString()
    };

    internal static string OutputGlyph(OutputMode mode) => mode switch
    {
        OutputMode.XInput => "A",
        OutputMode.Direct => "",
        OutputMode.DS4 => "○",
        OutputMode.DS5 => "△",
        OutputMode.DSE => "E",
        OutputMode.Keyboard => "K",
        _ => ""
    };

    internal static string TrayIconName(Status s, bool paused)
    {
        if (paused) return "Paused";
        if (!s.Connected) return "Waiting";
        if (s.Released) return IsEdge(s.Model) ? "DSE-Direct" : "Direct";
        if (s.Raw == null || s.Mode == OutputMode.Direct) return "Waiting";

        string suffix = s.Mode switch
        {
            OutputMode.XInput => "XInput",
            OutputMode.DS4 => "DS4",
            OutputMode.DS5 => "DS5",
            OutputMode.DSE => "DSE",
            OutputMode.Keyboard => "Keyboard",
            _ => ""
        };
        return suffix.Length == 0 ? "Waiting" : (IsEdge(s.Model) ? "DSE-" : "DS5-") + suffix;
    }
}
