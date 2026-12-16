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

    internal static readonly OutputMode[] AllModes =
    [
        OutputMode.XInput,
        OutputMode.DS4,
        OutputMode.DS5,
        OutputMode.Direct,
        OutputMode.DSE,
        OutputMode.Keyboard
    ];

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

    internal static LinearGradientBrush OrbGradient(Color baseColor, bool paused)
    {
        var (deep, mid, hi) = paused
            ? (Rgb(0x6B, 0x77, 0x87), MutedGray, MutedGrayHi)
            : ResolveOrbStops(baseColor);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.14645, 0.14645),
            EndPoint = new Point(0.85355, 0.85355)
        };
        brush.GradientStops.Add(new GradientStop { Color = deep, Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = mid, Offset = 0.48 });
        brush.GradientStops.Add(new GradientStop { Color = hi, Offset = 1.0 });
        return brush;
    }

    internal static LinearGradientBrush OrbRimGradient(Color baseColor, bool paused)
    {
        var (deep, _, hi) = paused
            ? (Rgb(0x6B, 0x77, 0x87), MutedGray, MutedGrayHi)
            : ResolveOrbStops(baseColor);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.14645, 0.14645),
            EndPoint = new Point(0.85355, 0.85355)
        };
        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(Mix(hi, Rgb(255, 255, 255), 0.55), 175), Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(deep, 70), Offset = 0.52 });
        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(Mix(hi, Rgb(255, 255, 255), 0.35), 140), Offset = 1.0 });
        return brush;
    }

    static (Color Deep, Color Mid, Color Hi) ResolveOrbStops(Color baseColor)
    {
        if (baseColor == DS5) return (Rgb(0x18, 0x6C, 0xE3), Rgb(0x2D, 0x9B, 0xE7), DS5Hi);
        if (baseColor == DSE) return (Rgb(0x74, 0x32, 0xD6), DSE, DSEHi);
        if (baseColor == XInput) return (Rgb(0x13, 0x96, 0x4E), Rgb(0x3B, 0xB8, 0x6C), XInputHi);
        if (baseColor == DS4) return (Rgb(0xDC, 0x5A, 0x62), DS4, DS4Hi);
        if (baseColor == Keyboard) return (Rgb(0xD4, 0x76, 0x08), Keyboard, KeyboardHi);
        if (baseColor == MutedGray) return (Rgb(0x6B, 0x77, 0x87), MutedGray, MutedGrayHi);

        return (
            Mix(baseColor, Rgb(12, 16, 26), 0.22),
            baseColor,
            Mix(baseColor, Rgb(255, 255, 255), 0.38));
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
