using System;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace ControllerHelper;

internal enum OrbSize
{
    Mini,
    Core,
    Hero
}

internal enum OrbState
{
    Connected,
    Direct,
    Waiting,
    Paused
}

internal static class OrbGeometry
{
    internal static double RoundHalfUp(double value) => Math.Floor(value + 0.5);

    internal static PathGeometry FullCircle(double cx, double cy, double r, bool filled = true)
    {
        var geo = new PathGeometry();
        if (r <= 1e-6) return geo;
        var fig = new PathFigure
        {
            StartPoint = new Point(cx - r, cy),
            IsClosed = true,
            IsFilled = filled
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(cx + r, cy),
            Size = new Size(r, r),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(cx - r, cy),
            Size = new Size(r, r),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    internal static PathGeometry Crescent(double x1, double y1, double r1, double x2, double y2, double rCut)
    {
        const double eps = 1e-6;
        if (r1 <= eps) return new PathGeometry();

        double dx = x2 - x1;
        double dy = y2 - y1;
        double d = Math.Sqrt(dx * dx + dy * dy);

        // Input completely inside cutter (including coincident equal radii)
        if (d + r1 <= rCut + eps)
            return new PathGeometry();

        // Completely disjoint
        if (d >= r1 + rCut - eps)
            return FullCircle(x1, y1, r1, filled: true);

        // Cutter completely inside input -> full disc with EvenOdd hole
        if (d + rCut <= r1 + eps)
        {
            var outer = FullCircle(x1, y1, r1, filled: true);
            outer.FillRule = FillRule.EvenOdd;
            if (rCut > eps)
            {
                var hole = FullCircle(x2, y2, rCut, filled: true);
                MoveFigures(hole, outer);
            }
            return outer;
        }

        double a = (r1 * r1 - rCut * rCut + d * d) / (2.0 * d);
        double b = d - a;
        double h = Math.Sqrt(Math.Max(0.0, r1 * r1 - a * a));
        double ux = dx / d;
        double uy = dy / d;
        double mx = x1 + a * ux;
        double my = y1 + a * uy;

        // n = (-uy, ux): P = M + h*n, Q = M - h*n
        var p = new Point(mx - h * uy, my + h * ux);
        var q = new Point(mx + h * uy, my - h * ux);

        var geo = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = p,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = q,
            Size = new Size(r1, r1),
            IsLargeArc = a > 0,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = p,
            Size = new Size(rCut, rCut),
            IsLargeArc = b < 0,
            SweepDirection = SweepDirection.Counterclockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    internal static PathGeometry Band(double outer, double width, Func<double, PathGeometry> body)
    {
        if (width <= 0 || width >= outer) return body(outer);
        var g = body(outer);
        g.FillRule = FillRule.EvenOdd;
        var hole = body(outer - width);
        MoveFigures(hole, g);
        return g;
    }

    internal static PathGeometry CircleBand(double cx, double cy, double outerR, double innerR)
    {
        var g = FullCircle(cx, cy, outerR, filled: true);
        g.FillRule = FillRule.EvenOdd;
        if (innerR > 1e-6 && innerR < outerR)
            MoveFigures(FullCircle(cx, cy, innerR, filled: true), g);
        return g;
    }

    internal static PathGeometry Glint(Point c, double q, double delta, double halfDeg)
    {
        double t = Math.Atan2(ProtocolTheme.LightY, ProtocolTheme.LightX);
        double g = halfDeg * Math.PI / 180.0;
        double den = q * (1.0 - Math.Cos(g)) - delta;
        if (den <= 1e-6 || delta <= 0 || halfDeg <= 0 || halfDeg >= 90)
            return new PathGeometry();

        double s = (2.0 * q * delta - delta * delta) / (2.0 * den);
        double ri = q + s - delta;
        Point At(double a) => new(c.X + q * Math.Cos(a), c.Y + q * Math.Sin(a));

        var p = At(t - g);
        var fig = new PathFigure
        {
            StartPoint = p,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = At(t + g),
            Size = new Size(q, q),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = p,
            Size = new Size(ri, ri),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Counterclockwise
        });
        var path = new PathGeometry();
        path.Figures.Add(fig);
        return path;
    }

    internal static PathGeometry OpenArc(Point c, double r, double startDeg, double sweepDeg)
    {
        var g = new PathGeometry();
        if (sweepDeg <= 0.01) return g;
        double clamped = Math.Min(sweepDeg, 359.5);
        Point At(double deg)
        {
            double a = deg * Math.PI / 180.0;
            return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        }
        var f = new PathFigure
        {
            StartPoint = At(startDeg),
            IsClosed = false,
            IsFilled = false
        };
        f.Segments.Add(new ArcSegment
        {
            Point = At(startDeg + clamped),
            Size = new Size(r, r),
            IsLargeArc = clamped > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });
        g.Figures.Add(f);
        return g;
    }

    internal static PathGeometry MultiOpenArcs(Point c, double r, params (double StartDeg, double SweepDeg)[] arcs)
    {
        var g = new PathGeometry();
        foreach (var (start, sweep) in arcs)
        {
            var single = OpenArc(c, r, start, sweep);
            MoveFigures(single, g);
        }
        return g;
    }

    internal static PathGeometry Cross(double cx, double cy, double arm)
    {
        var geo = new PathGeometry();
        var d1 = new PathFigure { StartPoint = new Point(cx - arm, cy - arm), IsClosed = false, IsFilled = false };
        d1.Segments.Add(new LineSegment { Point = new Point(cx + arm, cy + arm) });
        var d2 = new PathFigure { StartPoint = new Point(cx + arm, cy - arm), IsClosed = false, IsFilled = false };
        d2.Segments.Add(new LineSegment { Point = new Point(cx - arm, cy + arm) });
        geo.Figures.Add(d1);
        geo.Figures.Add(d2);
        return geo;
    }

    internal static PathGeometry? OutputGlyphFill(OutputMode mode, Point o, bool isCore)
    {
        double scale = isCore ? 0.50 : 1.0;
        switch (mode)
        {
            case OutputMode.XInput:
            {
                var origin = new Point(o.X, o.Y - 0.45 * scale);
                var g = new PathGeometry { FillRule = FillRule.EvenOdd };
                AddPolygon(g, origin, scale,
                    (-10.0, 9.0), (-2.25, -10.0), (2.25, -10.0), (10.0, 9.0),
                    (6.25, 9.0), (4.55, 4.60), (-4.55, 4.60), (-6.25, 9.0));
                if (isCore)
                {
                    // Widened counter for crisp negative space at 100% Core scale
                    AddPolygon(g, origin, scale,
                        (-3.60, 1.55), (-0.85, -5.90), (0.85, -5.90), (3.60, 1.55));
                }
                else
                {
                    AddPolygon(g, origin, scale,
                        (-3.38, 1.55), (-0.45, -6.05), (0.45, -6.05), (3.38, 1.55));
                }
                return g;
            }
            case OutputMode.DS4:
            {
                double outerR = isCore ? 5.10 : 10.15;
                double innerR = isCore ? 3.45 : 7.05;
                return CircleBand(o.X, o.Y, outerR, innerR);
            }
            case OutputMode.DSE:
            {
                var origin = new Point(o.X + 0.55 * scale, o.Y);
                var g = new PathGeometry();
                AddPolygon(g, origin, scale,
                    (-7.2, -9.4), (7.2, -9.4), (7.2, -6.3), (-3.8, -6.3),
                    (-3.8, -1.65), (5.55, -1.65), (5.55, 1.45), (-3.8, 1.45),
                    (-3.8, 6.3), (7.2, 6.3), (7.2, 9.4), (-7.2, 9.4));
                return g;
            }
            case OutputMode.Keyboard:
            {
                var origin = new Point(o.X + 0.35 * scale, o.Y);
                var g = new PathGeometry();
                AddPolygon(g, origin, scale,
                    (-8.1, -9.4), (-4.7, -9.4), (-4.7, -0.85), (3.9, -9.4),
                    (8.4, -9.4), (0.15, -1.12), (8.75, 9.4), (4.32, 9.4),
                    (-2.25, 1.25), (-4.7, 3.68), (-4.7, 9.4), (-8.1, 9.4));
                return g;
            }
            default:
                return null;
        }
    }

    internal static PathGeometry? OutputGlyphStroke(OutputMode mode, Point o, bool isCore)
    {
        if (mode != OutputMode.DS5) return null;
        double scale = isCore ? 0.50 : 1.0;
        var origin = new Point(o.X, o.Y - 0.25 * scale);
        var g = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = new Point(origin.X, origin.Y - 10.4 * scale),
            IsClosed = true,
            IsFilled = false
        };
        fig.Segments.Add(new LineSegment { Point = new Point(origin.X + 10.15 * scale, origin.Y + 7.35 * scale) });
        fig.Segments.Add(new LineSegment { Point = new Point(origin.X - 10.15 * scale, origin.Y + 7.35 * scale) });
        g.Figures.Add(fig);
        return g;
    }

    static void AddPolygon(PathGeometry g, Point origin, double scale, params (double X, double Y)[] pts)
    {
        var f = new PathFigure
        {
            StartPoint = new Point(origin.X + pts[0].X * scale, origin.Y + pts[0].Y * scale),
            IsClosed = true,
            IsFilled = true
        };
        for (int i = 1; i < pts.Length; i++)
            f.Segments.Add(new LineSegment { Point = new Point(origin.X + pts[i].X * scale, origin.Y + pts[i].Y * scale) });
        g.Figures.Add(f);
    }

    static void MoveFigures(PathGeometry from, PathGeometry to)
    {
        while (from.Figures.Count > 0)
        {
            var f = from.Figures[0];
            from.Figures.RemoveAt(0);
            to.Figures.Add(f);
        }
    }
}

// Unified satin-enamel protocol orb swatch used in QuickFlyout (18), RadialOverlay (24), and Workbench (14).
internal sealed class ProtocolSwatch : Canvas
{
    readonly double diameter;
    readonly double directBandWidth;
    readonly bool withGlint;

    readonly XamlPath bodyPath;
    readonly XamlPath? glintPath;

    readonly PathGeometry solidGeo;
    readonly PathGeometry directGeo;
    readonly PathGeometry? glintGeo;

    (OutputMode Mode, bool IsEdge, bool Dark)? lastKey;

    internal ProtocolSwatch(double diameter, double directBandWidth, bool withGlint = false)
    {
        this.diameter = diameter;
        this.directBandWidth = directBandWidth;
        this.withGlint = withGlint;

        Width = diameter;
        Height = diameter;
        UseLayoutRounding = false;
        IsHitTestVisible = false;

        double r = diameter * 0.5;
        var c = new Point(r, r);

        solidGeo = OrbGeometry.FullCircle(r, r, r, filled: true);
        directGeo = OrbGeometry.Band(r, directBandWidth, rad => OrbGeometry.FullCircle(r, r, rad, filled: true));

        bodyPath = new XamlPath
        {
            Width = diameter,
            Height = diameter,
            Stretch = Stretch.None,
            StrokeThickness = 0,
            IsHitTestVisible = false
        };
        Children.Add(bodyPath);

        if (withGlint)
        {
            glintGeo = OrbGeometry.Glint(c, r - 0.45, 0.80, 42.0);
            glintPath = new XamlPath
            {
                Width = diameter,
                Height = diameter,
                Stretch = Stretch.None,
                StrokeThickness = 0,
                Data = glintGeo,
                IsHitTestVisible = false
            };
            Children.Add(glintPath);
        }
    }

    internal void Update(OutputMode mode, string? model, bool dark)
    {
        bool isEdge = ProtocolTheme.IsEdge(model);
        var key = (mode, isEdge, dark);
        if (lastKey == key) return;
        lastKey = key;

        double r = diameter * 0.5;
        var c = new Point(r, r);
        Color baseColor = mode == OutputMode.Direct
            ? ProtocolTheme.InputColor(model, false, false)
            : ProtocolTheme.OutputColor(mode, model, false, false);
        Color hiColor = mode == OutputMode.Direct
            ? ProtocolTheme.InputHiColor(model, false, false)
            : ProtocolTheme.OutputHiColor(mode, model, false, false);

        if (mode == OutputMode.Direct)
        {
            bodyPath.Data = directGeo;
            bodyPath.Fill = ProtocolTheme.CreateDirectBandBrush(c, r, baseColor, hiColor, dark);
            if (glintPath != null) glintPath.Visibility = Visibility.Collapsed;
        }
        else
        {
            bodyPath.Data = solidGeo;
            bodyPath.Fill = ProtocolTheme.CreateSwatchFaceBrush(c, r, baseColor, hiColor, false, dark);
            if (glintPath != null)
            {
                glintPath.Visibility = Visibility.Visible;
                glintPath.Fill = ProtocolTheme.CreateGlintBrush(hiColor, dark ? (byte)68 : (byte)54);
            }
        }
    }
}

internal sealed class DualCircleOrb : Grid
{
    sealed class StageHitOverlay : Grid
    {
        internal StageHitOverlay(double width, double height)
        {
            Width = width;
            Height = height;
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        internal void SetHandCursor(bool hand)
        {
            try
            {
                ProtectedCursor = hand ? InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
            }
            catch { }
        }
    }

    enum HitZone { None, Input, Output }

    static readonly UISettings UiSettings = new();
    static readonly AccessibilitySettings AccessSettings = new();

    readonly OrbSize size;
    readonly double canvasW, canvasH;

    // Live geometry metrics (fixed for Hero/Core; DPI-snapped for Mini)
    double ix, iy, ox, oy, orbR, cutR, directBandW, waitBandW;
    double miniBuiltScale = -1;
    XamlRoot? subscribedRoot;

    // Cached immutable geometries for current size/scale
    PathGeometry inCrescentGeo = null!;
    PathGeometry inWaitingGeo = null!;
    PathGeometry outSolidGeo = null!;
    PathGeometry outDirectGeo = null!;
    PathGeometry outWaitingGeo = null!;
    PathGeometry? inContactGeo, inGlintGeo, inGlintPulseGeo, outSolidGlintGeo, outDirectGlintGeo, outSolidPulseGlintGeo, outDirectPulseGlintGeo;
    PathGeometry? inCrossGeo;
    PathGeometry? batteryTrackGeo, batteryFullValueGeo, managedArcsGeo;
    readonly PathGeometry?[] outGlyphFills = new PathGeometry?[6];
    readonly PathGeometry?[] outGlyphStrokes = new PathGeometry?[6];

    // Persistent 10-layer paint stack (back to front)
    readonly Canvas stage;
    readonly Ellipse? rearShadowEllipse, frontShadowEllipse;
    readonly XamlPath? batteryTrackPath, batteryValuePath, managedArcsPath;
    readonly XamlPath inBodyPath;
    readonly XamlPath? inContactPath, inGlintPath, inGlintPulsePath, inCrossPath;
    readonly XamlPath outBodyPath;
    readonly XamlPath? outGlintPath, outGlintPulsePath, outGlyphFillPath, outGlyphStrokePath;
    readonly StageHitOverlay? hitOverlay;

    // State
    string model = "";
    OutputMode mode = OutputMode.XInput;
    bool paused;
    bool waiting = true;
    bool direct;
    int battery = -1;
    bool charging;
    bool managed;
    bool dark = true;
    bool stateApplied;

    (bool IsEdge, OutputMode Mode, OrbState State, bool Dark, bool HighContrast, double Scale)? lastPaletteKey;
    (int Battery, bool Charging, bool ShowBattery, bool IsEdge, bool Dark, bool HighContrast)? lastBatteryKey;
    (bool ShowManaged, bool IsEdge, bool Dark, bool HighContrast)? lastManagedKey;

    HitZone hoveredZone = HitZone.None;
    long lastWheelTick;
    long lastPulseTick;

    internal event Action? InputClicked;
    internal event Action? OutputClicked;
    internal event Action<int>? ModeScrolled;

    internal DualCircleOrb(OrbSize size = OrbSize.Hero)
    {
        this.size = size;
        switch (size)
        {
            case OrbSize.Mini:
                canvasW = 24;
                canvasH = 24;
                break;
            case OrbSize.Core:
                canvasW = 64;
                canvasH = 56;
                break;
            default:
                canvasW = 174;
                canvasH = 146;
                break;
        }

        Width = canvasW;
        Height = canvasH;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        stage = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            UseLayoutRounding = false,
            IsHitTestVisible = false
        };
        Children.Add(stage);

        // Layer 1: Hero local depth pools (kept clear of the opening)
        if (size == OrbSize.Hero)
        {
            rearShadowEllipse = new Ellipse { IsHitTestVisible = false };
            frontShadowEllipse = new Ellipse { IsHitTestVisible = false };
            stage.Children.Add(rearShadowEllipse);
            stage.Children.Add(frontShadowEllipse);

            // Layer 2: Hero telemetry (236° exposed battery arc + 3-dash HidHide indicator)
            batteryTrackPath = MakeStrokedLayer(2.0);
            batteryValuePath = MakeStrokedLayer(2.0);
            managedArcsPath = MakeStrokedLayer(1.5);
            stage.Children.Add(batteryTrackPath);
            stage.Children.Add(batteryValuePath);
            stage.Children.Add(managedArcsPath);
        }

        // Layer 3: Input body (filled crescent or EvenOdd cut waiting band; NO stroke)
        inBodyPath = MakeFilledLayer();
        stage.Children.Add(inBodyPath);

        // Layer 4: Input modeling (Hero contact shade + Hero/Core convex glint + Hero pulse)
        if (size == OrbSize.Hero)
        {
            inContactPath = MakeFilledLayer();
            stage.Children.Add(inContactPath);
        }
        if (size != OrbSize.Mini)
        {
            inGlintPath = MakeFilledLayer();
            stage.Children.Add(inGlintPath);
            if (size == OrbSize.Hero)
            {
                inGlintPulsePath = MakeFilledLayer();
                stage.Children.Add(inGlintPulsePath);
            }

            // Layer 5: Input vector × (no shadow, clean clearance to cut)
            inCrossPath = MakeStrokedLayer(size == OrbSize.Hero ? 3.2 : 1.75);
            stage.Children.Add(inCrossPath);
        }

        // Layer 6: Output body (filled circle or EvenOdd annulus; NO stroke)
        outBodyPath = MakeFilledLayer();
        stage.Children.Add(outBodyPath);

        // Layer 7 & 8: Output modeling + crisp geometric vector inlays
        if (size != OrbSize.Mini)
        {
            outGlintPath = MakeFilledLayer();
            stage.Children.Add(outGlintPath);
            if (size == OrbSize.Hero)
            {
                outGlintPulsePath = MakeFilledLayer();
                stage.Children.Add(outGlintPulsePath);
            }

            outGlyphFillPath = MakeFilledLayer();
            outGlyphStrokePath = new XamlPath
            {
                Width = canvasW,
                Height = canvasH,
                Stretch = Stretch.None,
                Fill = null,
                StrokeThickness = size == OrbSize.Hero ? 3.0 : 1.65,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            stage.Children.Add(outGlyphFillPath);
            stage.Children.Add(outGlyphStrokePath);
        }

        // Layer 9: Hero analytic pointer hit overlay (Output priority including Direct hole; neutral gap)
        if (size == OrbSize.Hero)
        {
            hitOverlay = new StageHitOverlay(canvasW, canvasH);
            hitOverlay.PointerMoved += OnStagePointerMoved;
            hitOverlay.PointerExited += OnStagePointerExited;
            hitOverlay.PointerPressed += OnStagePointerPressed;
            hitOverlay.PointerWheelChanged += OnWheelChanged;
            Children.Add(hitOverlay);

            InitHeroGlintOpacities();
        }

        BuildGeometry(scale: 1.0);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        ApplyAll(force: true);
    }

    XamlPath MakeFilledLayer() => new()
    {
        Width = canvasW,
        Height = canvasH,
        Stretch = Stretch.None,
        Stroke = null,
        StrokeThickness = 0,
        IsHitTestVisible = false
    };

    XamlPath MakeStrokedLayer(double thickness) => new()
    {
        Width = canvasW,
        Height = canvasH,
        Stretch = Stretch.None,
        Fill = null,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        IsHitTestVisible = false
    };

    void InitHeroGlintOpacities()
    {
        if (App.Testing)
        {
            if (inGlintPath != null) inGlintPath.Opacity = 0.85;
            if (outGlintPath != null) outGlintPath.Opacity = 0.85;
            if (inGlintPulsePath != null) inGlintPulsePath.Opacity = 0.0;
            if (outGlintPulsePath != null) outGlintPulsePath.Opacity = 0.0;
            return;
        }
        SetCompositionOpacity(inGlintPath, 0.85f);
        SetCompositionOpacity(outGlintPath, 0.85f);
        SetCompositionOpacity(inGlintPulsePath, 0.0f);
        SetCompositionOpacity(outGlintPulsePath, 0.0f);
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (size == OrbSize.Hero && !App.Testing)
            InitHeroGlintOpacities();

        if (size == OrbSize.Mini && XamlRoot != null)
        {
            if (subscribedRoot != null) subscribedRoot.Changed -= OnXamlRootChanged;
            subscribedRoot = XamlRoot;
            subscribedRoot.Changed += OnXamlRootChanged;
            double s = XamlRoot.RasterizationScale;
            if (Math.Abs(s - miniBuiltScale) > 0.001)
            {
                BuildGeometry(s);
                ApplyAll(force: true);
            }
        }
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (subscribedRoot != null)
        {
            subscribedRoot.Changed -= OnXamlRootChanged;
            subscribedRoot = null;
        }
        StopAllMotion();
    }

    void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (size != OrbSize.Mini) return;
        double s = sender.RasterizationScale;
        if (Math.Abs(s - miniBuiltScale) > 0.001)
        {
            BuildGeometry(s);
            ApplyAll(force: true);
        }
    }

    void BuildGeometry(double scale)
    {
        if (size == OrbSize.Mini)
        {
            scale = scale > 0.2 ? scale : 1.0;
            miniBuiltScale = scale;
            double nPx = OrbGeometry.RoundHalfUp(24.0 * scale);
            double aPx = OrbGeometry.RoundHalfUp(8.0 * scale);
            double rPx = OrbGeometry.RoundHalfUp(7.0 * scale);
            double kPx = rPx + Math.Max(1.75, rPx / 4.0);
            double directPx = Math.Max(2.0, OrbGeometry.RoundHalfUp(2.0 * 2.50 * scale) / 2.0);
            double waitPx = Math.Max(1.5, OrbGeometry.RoundHalfUp(2.0 * 1.75 * scale) / 2.0);

            ix = aPx / scale;
            iy = aPx / scale;
            ox = (nPx - aPx) / scale;
            oy = (nPx - aPx) / scale;
            orbR = rPx / scale;
            cutR = kPx / scale;
            directBandW = directPx / scale;
            waitBandW = waitPx / scale;
        }
        else if (size == OrbSize.Core)
        {
            ix = 23.20;
            iy = 19.68;
            ox = 40.80;
            oy = 36.32;
            orbR = 15.84;
            cutR = 19.20;
            directBandW = 3.20;
            waitBandW = 2.00;
        }
        else // Hero
        {
            ix = 68.30;
            iy = 55.32;
            ox = 105.70;
            oy = 90.68;
            orbR = 33.66;
            cutR = 40.80;
            directBandW = 5.40;
            waitBandW = 3.00;
        }

        var inPt = new Point(ix, iy);
        var outPt = new Point(ox, oy);

        inCrescentGeo = OrbGeometry.Crescent(ix, iy, orbR, ox, oy, cutR);
        inWaitingGeo = OrbGeometry.Band(orbR, waitBandW, r => OrbGeometry.Crescent(ix, iy, r, ox, oy, cutR));
        outSolidGeo = OrbGeometry.FullCircle(ox, oy, orbR, filled: true);
        outDirectGeo = OrbGeometry.Band(orbR, directBandW, r => OrbGeometry.FullCircle(ox, oy, r, filled: true));
        outWaitingGeo = OrbGeometry.Band(orbR, waitBandW, r => OrbGeometry.FullCircle(ox, oy, r, filled: true));

        if (size == OrbSize.Hero)
        {
            // Local depth pools (strictly clear of the cutout opening)
            double rRx = 0.45 * orbR, rRy = 0.45 * orbR;
            double rCx = ix - 0.62 * orbR, rCy = iy + 0.48 * orbR;
            rearShadowEllipse!.Width = rRx * 2;
            rearShadowEllipse.Height = rRy * 2;
            Canvas.SetLeft(rearShadowEllipse, rCx - rRx);
            Canvas.SetTop(rearShadowEllipse, rCy - rRy);

            double fRx = 0.93 * orbR, fRy = 0.67 * orbR;
            double fCx = ox + 0.36 * orbR, fCy = oy + 0.67 * orbR;
            frontShadowEllipse!.Width = fRx * 2;
            frontShadowEllipse.Height = fRy * 2;
            Canvas.SetLeft(frontShadowEllipse, fCx - fRx);
            Canvas.SetTop(frontShadowEllipse, fCy - fRy);

            // Subtle Hero rear-face occlusion shade inside the surviving crescent
            inContactGeo = OrbGeometry.Crescent(ix, iy, orbR - 0.35, ox, oy, cutR + 0.35);
            inContactPath!.Data = inContactGeo;

            // Tapered convex glints (never entering the concave cutout; dedicated instances per Path!)
            inGlintGeo = OrbGeometry.Glint(inPt, orbR - 0.58, 1.25, 48.0);
            inGlintPulseGeo = OrbGeometry.Glint(inPt, orbR - 0.58, 1.25, 48.0);
            outSolidGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.58, 1.25, 48.0);
            outDirectGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.55, 0.95, 44.0);
            outSolidPulseGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.58, 1.25, 48.0);
            outDirectPulseGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.55, 0.95, 44.0);
            inGlintPath!.Data = inGlintGeo;
            inGlintPulsePath!.Data = inGlintPulseGeo;

            // 236° Exposed-Sector Hero Telemetry (leaves ±62° wedge around I->O empty)
            double phiDeg = Math.Atan2(oy - iy, ox - ix) * 180.0 / Math.PI;
            batteryTrackGeo = OrbGeometry.OpenArc(inPt, 40.0, phiDeg + 62.0, 236.0);
            batteryFullValueGeo = OrbGeometry.OpenArc(inPt, 40.0, phiDeg + 62.0, 236.0);
            batteryTrackPath!.Data = batteryTrackGeo;

            double opp = phiDeg + 180.0;
            managedArcsGeo = OrbGeometry.MultiOpenArcs(inPt, 45.0,
                (opp - 12.0 - 3.5, 7.0),
                (opp - 3.5, 7.0),
                (opp + 12.0 - 3.5, 7.0));
            managedArcsPath!.Data = managedArcsGeo;
        }
        else if (size == OrbSize.Core)
        {
            inGlintGeo = OrbGeometry.Glint(inPt, orbR - 0.45, 0.90, 43.0);
            outSolidGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.45, 0.90, 43.0);
            outDirectGlintGeo = OrbGeometry.Glint(outPt, orbR - 0.40, 0.72, 41.0);
            inGlintPath!.Data = inGlintGeo;
        }

        if (size != OrbSize.Mini)
        {
            double dx = ox - ix, dy = oy - iy;
            double d = Math.Sqrt(dx * dx + dy * dy);
            double ux = dx / d, uy = dy / d;
            double shift = size == OrbSize.Hero ? 6.20 : 3.20;
            double arm = size == OrbSize.Hero ? 8.10 : 3.70;
            inCrossGeo = OrbGeometry.Cross(ix - shift * ux, iy - shift * uy, arm);
            inCrossPath!.Data = inCrossGeo;

            bool isCore = size == OrbSize.Core;
            for (int i = 0; i < ProtocolTheme.AllModes.Length; i++)
            {
                var m = ProtocolTheme.AllModes[i];
                outGlyphFills[(int)m] = OrbGeometry.OutputGlyphFill(m, outPt, isCore);
                outGlyphStrokes[(int)m] = OrbGeometry.OutputGlyphStroke(m, outPt, isCore);
            }
        }
    }

    internal void Update(Status s, bool paused, bool dark)
    {
        bool isDirect = !paused && s.Released;
        bool isWaiting = !paused && !s.Released && (s.Raw == null || s.Mode == OutputMode.Direct);
        int bat = !paused && !s.Released && s.Raw is Frame f ? f.Battery : -1;
        bool isCharging = !paused && !s.Released && s.Raw is Frame f2 && f2.Charging;
        Update(
            s.Model,
            s.Released ? OutputMode.Direct : s.Mode,
            paused,
            isWaiting,
            isDirect,
            bat,
            isCharging,
            !paused && s.Managed,
            dark);
    }

    internal void Update(
        string? model,
        OutputMode mode,
        bool paused,
        bool waiting,
        bool direct,
        int battery = -1,
        bool charging = false,
        bool managed = false,
        bool dark = true)
    {
        string nextModel = model ?? "";
        if (stateApplied &&
            this.model == nextModel &&
            this.mode == mode &&
            this.paused == paused &&
            this.waiting == waiting &&
            this.direct == direct &&
            this.battery == battery &&
            this.charging == charging &&
            this.managed == managed &&
            this.dark == dark)
        {
            return;
        }

        stateApplied = true;
        this.model = nextModel;
        this.mode = mode;
        this.paused = paused;
        this.waiting = waiting;
        this.direct = direct;
        this.battery = battery;
        this.charging = charging;
        this.managed = managed;
        this.dark = dark;

        ApplyAll(force: false);
    }

    OrbState ResolveState() =>
        paused ? OrbState.Paused
        : waiting ? OrbState.Waiting
        : direct || mode == OutputMode.Direct ? OrbState.Direct
        : OrbState.Connected;

    void ApplyAll(bool force)
    {
        OrbState state = ResolveState();
        bool isEdge = ProtocolTheme.IsEdge(model);
        bool hc = AccessSettings.HighContrast;
        double scaleKey = size == OrbSize.Mini ? miniBuiltScale : 1.0;

        var palKey = (isEdge, mode, state, dark, hc, scaleKey);
        if (force || lastPaletteKey != palKey)
        {
            lastPaletteKey = palKey;
            ApplyPaletteAndShapes(state, hc);
            UpdateAccessibilityLabel(state);
        }

        if (size == OrbSize.Hero)
        {
            bool showBat = state == OrbState.Connected && battery >= 0;
            var batKey = (battery, charging, showBat, isEdge, dark, hc);
            if (force || lastBatteryKey != batKey)
            {
                lastBatteryKey = batKey;
                ApplyBatteryTelemetry(showBat, hc);
            }

            bool showManaged = state == OrbState.Connected && managed;
            var manKey = (showManaged, isEdge, dark, hc);
            if (force || lastManagedKey != manKey)
            {
                lastManagedKey = manKey;
                ApplyManagedTelemetry(showManaged, hc);
            }
        }
    }

    void ApplyPaletteAndShapes(OrbState state, bool hc)
    {
        var inPt = new Point(ix, iy);
        var outPt = new Point(ox, oy);

        bool isPaused = state == OrbState.Paused;
        bool isWaiting = state == OrbState.Waiting;
        bool isDirect = state == OrbState.Direct;
        bool isConnected = state == OrbState.Connected;

        Color inBase = ProtocolTheme.InputColor(model, isPaused, isWaiting);
        Color inHi = ProtocolTheme.InputHiColor(model, isPaused, isWaiting);
        Color outBase = ProtocolTheme.OutputColor(mode, model, isPaused, isWaiting);
        Color outHi = ProtocolTheme.OutputHiColor(mode, model, isPaused, isWaiting);

        // Input & Output body geometry + satin-enamel brush
        if (hc)
        {
            Brush fg = (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"];
            Brush bg = (Brush)Application.Current.Resources["SystemControlBackgroundChromeMediumLowBrush"];

            inBodyPath.Data = isWaiting ? inWaitingGeo : inCrescentGeo;
            inBodyPath.Fill = fg;
            outBodyPath.Data = isWaiting ? outWaitingGeo : isDirect ? outDirectGeo : outSolidGeo;
            outBodyPath.Fill = fg;

            if (rearShadowEllipse != null) rearShadowEllipse.Visibility = Visibility.Collapsed;
            if (frontShadowEllipse != null) frontShadowEllipse.Visibility = Visibility.Collapsed;
            if (inContactPath != null) inContactPath.Visibility = Visibility.Collapsed;
            if (inGlintPath != null) inGlintPath.Visibility = Visibility.Collapsed;
            if (outGlintPath != null) outGlintPath.Visibility = Visibility.Collapsed;
            if (inGlintPulsePath != null) inGlintPulsePath.Visibility = Visibility.Collapsed;
            if (outGlintPulsePath != null) outGlintPulsePath.Visibility = Visibility.Collapsed;

            ApplyGlyphs(state, bg);
            return;
        }

        // Input body
        if (isWaiting)
        {
            inBodyPath.Data = inWaitingGeo;
            inBodyPath.Fill = ProtocolTheme.CreateWaitingBandBrush(inPt, orbR, dark);
        }
        else
        {
            inBodyPath.Data = inCrescentGeo;
            inBodyPath.Fill = size == OrbSize.Mini
                ? ProtocolTheme.CreateSwatchFaceBrush(inPt, orbR, inBase, inHi, isPaused, dark)
                : ProtocolTheme.CreateFaceBrush(inPt, orbR, inBase, isPaused, dark);
        }

        // Output body
        if (isWaiting)
        {
            outBodyPath.Data = outWaitingGeo;
            outBodyPath.Fill = ProtocolTheme.CreateWaitingBandBrush(outPt, orbR, dark);
        }
        else if (isDirect)
        {
            outBodyPath.Data = outDirectGeo;
            outBodyPath.Fill = ProtocolTheme.CreateDirectBandBrush(outPt, orbR, inBase, inHi, dark);
        }
        else
        {
            outBodyPath.Data = outSolidGeo;
            outBodyPath.Fill = size == OrbSize.Mini
                ? ProtocolTheme.CreateSwatchFaceBrush(outPt, orbR, outBase, outHi, isPaused, dark)
                : ProtocolTheme.CreateFaceBrush(outPt, orbR, outBase, isPaused, dark);
        }

        // Local depth pools & contact shade (Hero only)
        if (size == OrbSize.Hero)
        {
            bool showRearShadow = isConnected || isDirect;
            rearShadowEllipse!.Visibility = showRearShadow ? Visibility.Visible : Visibility.Collapsed;
            if (showRearShadow)
                rearShadowEllipse.Fill = ProtocolTheme.CreateLocalShadowBrush(inBase, isFront: false, dark);

            bool showFrontShadow = isConnected;
            frontShadowEllipse!.Visibility = showFrontShadow ? Visibility.Visible : Visibility.Collapsed;
            if (showFrontShadow)
                frontShadowEllipse.Fill = ProtocolTheme.CreateLocalShadowBrush(outBase, isFront: true, dark);

            inContactPath!.Visibility = isConnected ? Visibility.Visible : Visibility.Collapsed;
            if (isConnected)
                inContactPath.Fill = ProtocolTheme.CreateContactShadeBrush(outPt, cutR, dark);
        }

        // Tapered convex glints (Hero & Core; disabled in Waiting/Paused)
        if (size != OrbSize.Mini)
        {
            bool showInGlint = isConnected || isDirect;
            inGlintPath!.Visibility = showInGlint ? Visibility.Visible : Visibility.Collapsed;
            if (showInGlint)
            {
                byte tableAlpha = size == OrbSize.Hero
                    ? (dark ? (byte)112 : (byte)88)
                    : (dark ? (byte)88 : (byte)68);
                byte restingAlpha = size == OrbSize.Hero ? CompensateRestingAlpha(tableAlpha) : tableAlpha;
                inGlintPath.Fill = ProtocolTheme.CreateGlintBrush(inHi, restingAlpha);
                if (inGlintPulsePath != null)
                {
                    inGlintPulsePath.Visibility = Visibility.Visible;
                    inGlintPulsePath.Fill = ProtocolTheme.CreateGlintBrush(inHi, tableAlpha);
                }
            }
            else if (inGlintPulsePath != null)
            {
                inGlintPulsePath.Visibility = Visibility.Collapsed;
            }

            bool showOutGlint = isConnected || isDirect;
            outGlintPath!.Visibility = showOutGlint ? Visibility.Visible : Visibility.Collapsed;
            if (showOutGlint)
            {
                outGlintPath.Data = isDirect ? outDirectGlintGeo : outSolidGlintGeo;
                Color glintHi = isDirect ? inHi : outHi;
                byte tableAlpha = size == OrbSize.Hero
                    ? (isDirect ? (dark ? (byte)90 : (byte)70) : (dark ? (byte)112 : (byte)88))
                    : (isDirect ? (dark ? (byte)74 : (byte)58) : (dark ? (byte)88 : (byte)68));
                byte restingAlpha = size == OrbSize.Hero ? CompensateRestingAlpha(tableAlpha) : tableAlpha;
                outGlintPath.Fill = ProtocolTheme.CreateGlintBrush(glintHi, restingAlpha);
                if (outGlintPulsePath != null)
                {
                    outGlintPulsePath.Visibility = Visibility.Visible;
                    outGlintPulsePath.Data = isDirect ? outDirectPulseGlintGeo : outSolidPulseGlintGeo;
                    outGlintPulsePath.Fill = ProtocolTheme.CreateGlintBrush(glintHi, tableAlpha);
                }
            }
            else if (outGlintPulsePath != null)
            {
                outGlintPulsePath.Visibility = Visibility.Collapsed;
            }
        }

        // Vector inlays (crisp opaque white; no drop-shadow)
        ApplyGlyphs(state, new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)));
    }

    void ApplyGlyphs(OrbState state, Brush glyphBrush)
    {
        if (size == OrbSize.Mini) return;

        bool showInputCross = state != OrbState.Waiting;
        inCrossPath!.Visibility = showInputCross ? Visibility.Visible : Visibility.Collapsed;
        if (showInputCross) inCrossPath.Stroke = glyphBrush;

        bool showOutputGlyph = (state == OrbState.Connected || state == OrbState.Paused) && mode != OutputMode.Direct;
        var fillGeo = showOutputGlyph ? outGlyphFills[(int)mode] : null;
        var strokeGeo = showOutputGlyph ? outGlyphStrokes[(int)mode] : null;

        outGlyphFillPath!.Visibility = fillGeo != null ? Visibility.Visible : Visibility.Collapsed;
        if (fillGeo != null)
        {
            outGlyphFillPath.Data = fillGeo;
            outGlyphFillPath.Fill = glyphBrush;
        }

        outGlyphStrokePath!.Visibility = strokeGeo != null ? Visibility.Visible : Visibility.Collapsed;
        if (strokeGeo != null)
        {
            outGlyphStrokePath.Data = strokeGeo;
            outGlyphStrokePath.Stroke = glyphBrush;
        }
    }

    void ApplyBatteryTelemetry(bool showBattery, bool hc)
    {
        if (batteryTrackPath == null || batteryValuePath == null) return;
        if (!showBattery)
        {
            batteryTrackPath.Visibility = Visibility.Collapsed;
            batteryValuePath.Visibility = Visibility.Collapsed;
            return;
        }

        batteryTrackPath.Visibility = Visibility.Visible;
        if (hc)
        {
            var fg = (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"];
            batteryTrackPath.Stroke = fg;
            batteryValuePath.Stroke = fg;
        }
        else
        {
            batteryTrackPath.Stroke = new SolidColorBrush(dark
                ? Color.FromArgb(40, 255, 255, 255)
                : Color.FromArgb(42, 0x17, 0x23, 0x37));

            Color valColor;
            if (battery <= 20 && !charging)
            {
                valColor = dark ? ProtocolTheme.AmberWarn : ProtocolTheme.AmberWarnDarkText;
            }
            else if (dark)
            {
                valColor = ProtocolTheme.WithAlpha(ProtocolTheme.InputHiColor(model, false, false), 208);
            }
            else
            {
                valColor = ProtocolTheme.WithAlpha(ProtocolTheme.InputTextColor(model, false, false, dark: false), 220);
            }
            batteryValuePath.Stroke = new SolidColorBrush(valColor);
        }

        int pct = Math.Clamp(battery, 0, 100);
        if (pct <= 0)
        {
            batteryValuePath.Visibility = Visibility.Collapsed;
            return;
        }

        batteryValuePath.Visibility = Visibility.Visible;
        if (pct >= 100)
        {
            // Identical 236° math with its own dedicated PathGeometry instance
            batteryValuePath.Data = batteryFullValueGeo;
        }
        else
        {
            double phiDeg = Math.Atan2(oy - iy, ox - ix) * 180.0 / Math.PI;
            batteryValuePath.Data = OrbGeometry.OpenArc(new Point(ix, iy), 40.0, phiDeg + 62.0, 236.0 * pct / 100.0);
        }
    }

    void ApplyManagedTelemetry(bool showManaged, bool hc)
    {
        if (managedArcsPath == null) return;
        managedArcsPath.Visibility = showManaged ? Visibility.Visible : Visibility.Collapsed;
        if (!showManaged) return;

        if (hc)
        {
            managedArcsPath.Stroke = (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"];
            return;
        }

        Color dashColor = dark
            ? ProtocolTheme.WithAlpha(ProtocolTheme.InputHiColor(model, false, false), 166)
            : ProtocolTheme.WithAlpha(ProtocolTheme.InputTextColor(model, false, false, dark: false), 186);
        managedArcsPath.Stroke = new SolidColorBrush(dashColor);
    }

    void UpdateAccessibilityLabel(OrbState state)
    {
        string inName = string.IsNullOrEmpty(model) ? "未连接手柄" : model;
        string outName = state switch
        {
            OrbState.Paused => "已暂停",
            OrbState.Waiting => "等待连接",
            OrbState.Direct => "原生直连",
            _ => ProtocolTheme.OutputFullName(mode)
        };
        string extra = state == OrbState.Connected && battery >= 0 ? $" · 电量 {battery}%" : "";
        if (state == OrbState.Connected && managed) extra += " · HidHide 已接管";
        AutomationProperties.SetName(this, $"{inName} → {outName}{extra}");
    }

    // ---- Motion: Restrained Glint Pulses & Hover Brightening (Zero Silhouette Shift) ----

    bool MotionAllowed => size == OrbSize.Hero && !App.Testing && IsLoaded && UiSettings.AnimationsEnabled && !AccessSettings.HighContrast;

    internal void FireSignalPulse(bool forwardOutput = true)
    {
        if (!MotionAllowed) return;
        long now = Environment.TickCount64;
        if (now - lastPulseTick < 120) return;
        lastPulseTick = now;

        if (inGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(inGlintPulsePath, delayMs: 0, durationMs: 180);
        if (forwardOutput && outGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(outGlintPulsePath, delayMs: 55, durationMs: 180);
    }

    internal void TriggerRumbleShake(int durationMs = 180)
    {
        if (!MotionAllowed) return;
        if (outGlintPulsePath is { Visibility: Visibility.Visible })
            PlayGlintPulse(outGlintPulsePath, delayMs: 0, durationMs: Math.Clamp(durationMs, 100, 260));
    }

    static void PlayGlintPulse(UIElement overlay, int delayMs, int durationMs)
    {
        var v = ElementCompositionPreview.GetElementVisual(overlay);
        v.StopAnimation("Opacity");
        v.Opacity = 0f;

        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0.0f, 0.0f);
        a.InsertKeyFrame(Math.Clamp(40f / durationMs, 0.1f, 0.5f), 0.45f);
        a.InsertKeyFrame(1.0f, 0.0f);
        if (delayMs > 0)
        {
            a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        a.Duration = TimeSpan.FromMilliseconds(durationMs);
        v.StartAnimation("Opacity", a);
    }

    void AnimateHoverGlint(UIElement? glint, bool active)
    {
        if (glint == null || !MotionAllowed) return;
        var v = ElementCompositionPreview.GetElementVisual(glint);
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1.0f, active ? 1.0f : 0.85f);
        a.Duration = TimeSpan.FromMilliseconds(100);
        v.StartAnimation("Opacity", a);
    }

    void StopAllMotion()
    {
        if (size != OrbSize.Hero || App.Testing) return;
        SetCompositionOpacity(inGlintPath, 0.85f);
        SetCompositionOpacity(outGlintPath, 0.85f);
        SetCompositionOpacity(inGlintPulsePath, 0.0f);
        SetCompositionOpacity(outGlintPulsePath, 0.0f);
    }

    static void SetCompositionOpacity(UIElement? el, float opacity)
    {
        if (el == null) return;
        var v = ElementCompositionPreview.GetElementVisual(el);
        v.StopAnimation("Opacity");
        v.Opacity = opacity;
    }

    static byte CompensateRestingAlpha(byte tableAlpha) =>
        (byte)Math.Min(255, (int)Math.Round(tableAlpha / 0.85));

    // ---- Analytic Circular Hit Testing (Hero Only) ----

    HitZone HitTest(Point pos)
    {
        double odx = pos.X - ox, ody = pos.Y - oy;
        if (odx * odx + ody * ody <= orbR * orbR)
            return HitZone.Output;

        double idx = pos.X - ix, idy = pos.Y - iy;
        if (idx * idx + idy * idy <= orbR * orbR && odx * odx + ody * ody >= cutR * cutR)
            return HitZone.Input;

        return HitZone.None;
    }

    void OnStagePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        var zone = HitTest(e.GetCurrentPoint(hitOverlay).Position);
        if (zone == hoveredZone) return;

        var prev = hoveredZone;
        hoveredZone = zone;
        hitOverlay.SetHandCursor(zone != HitZone.None);

        ToolTipService.SetToolTip(hitOverlay, zone switch
        {
            HitZone.Output => "点击切换输出模式 · 滚轮快速切换",
            HitZone.Input => "点击测试实体手柄震动 / 4ch 触觉",
            _ => null
        });

        if (prev == HitZone.Input) AnimateHoverGlint(inGlintPath, false);
        else if (prev == HitZone.Output) AnimateHoverGlint(outGlintPath, false);

        if (zone == HitZone.Input) AnimateHoverGlint(inGlintPath, true);
        else if (zone == HitZone.Output) AnimateHoverGlint(outGlintPath, true);
    }

    void OnStagePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        if (hoveredZone == HitZone.Input) AnimateHoverGlint(inGlintPath, false);
        else if (hoveredZone == HitZone.Output) AnimateHoverGlint(outGlintPath, false);
        hoveredZone = HitZone.None;
        hitOverlay.SetHandCursor(false);
    }

    void OnStagePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (hitOverlay == null) return;
        var pt = e.GetCurrentPoint(hitOverlay);
        if (!pt.Properties.IsLeftButtonPressed) return;

        var zone = HitTest(pt.Position);
        if (zone == HitZone.Output)
        {
            e.Handled = true;
            OutputClicked?.Invoke();
        }
        else if (zone == HitZone.Input)
        {
            e.Handled = true;
            InputClicked?.Invoke();
        }
    }

    void OnWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (size != OrbSize.Hero) return;
        int delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        if (delta == 0) return;

        e.Handled = true;
        long now = Environment.TickCount64;
        if (now - lastWheelTick < 110) return;
        lastWheelTick = now;
        ModeScrolled?.Invoke(delta > 0 ? -1 : 1);
    }
}
