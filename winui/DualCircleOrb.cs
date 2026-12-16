using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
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

internal sealed class DualCircleOrb : Grid
{
    sealed class OrbHitTarget : Grid
    {
        internal OrbHitTarget(double diameter)
        {
            Width = diameter;
            Height = diameter;
            Children.Add(new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            });
            try { ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand); }
            catch { }
        }
    }

    static readonly UISettings UiSettings = new();

    readonly OrbSize size;
    readonly double canvasW, canvasH, orbR, cutR, hollowStroke, rimStroke, batR, haloR;
    readonly double baseInX, baseInY, baseOutX, baseOutY;

    readonly Canvas stage;
    readonly Canvas inLayer;
    readonly XamlPath inSolidPath, inGlossPath, inHollowPath;
    readonly XamlPath? inCrossShadow, inCrossPath;

    readonly Grid outGroup;
    readonly Ellipse outSolidEllipse, outGlossEllipse, outHollowEllipse;
    readonly TextBlock? outGlyphShadow, outGlyphText;

    readonly Ellipse? inRipple, outRipple, hidHalo, batteryTrack;
    readonly XamlPath? batteryArc;
    readonly OrbHitTarget? inHitTarget, outHitTarget;

    DispatcherQueueTimer? morphTimer;
    double curInDx, curInDy, curOutDx, curOutDy;
    double startInDx, startInDy, startOutDx, startOutDy;
    double targetInDx, targetInDy, targetOutDx, targetOutDy;
    long morphStartTick;
    const double MorphDurationMs = 220;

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

    long lastWheelTick;
    long lastPulseTick;
    bool lastHaloVisible;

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
                orbR = 7.18;
                cutR = 8.70;
                hollowStroke = 2.65;
                rimStroke = 0.75;
                baseInX = 8.01;
                baseInY = 8.23;
                baseOutX = 15.99;
                baseOutY = 15.77;
                break;

            case OrbSize.Core:
                canvasW = 64;
                canvasH = 56;
                orbR = 15.84;
                cutR = 19.20;
                hollowStroke = 3.8;
                rimStroke = 1.0;
                baseInX = 23.20;
                baseInY = 19.68;
                baseOutX = 40.80;
                baseOutY = 36.32;
                break;

            default: // OrbSize.Hero
                canvasW = 174;
                canvasH = 146;
                orbR = 33.66;
                cutR = 40.80;
                hollowStroke = 6.2;
                rimStroke = 1.35;
                baseInX = 68.30;
                baseInY = 55.32;
                baseOutX = 105.70;
                baseOutY = 90.68;
                break;
        }

        batR = orbR + 6.5;
        haloR = orbR + 12.5;

        Width = canvasW;
        Height = canvasH;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        stage = new Canvas
        {
            Width = canvasW,
            Height = canvasH
        };
        Children.Add(stage);

        if (size == OrbSize.Hero)
        {
            inRipple = new Ellipse
            {
                Width = orbR * 2,
                Height = orbR * 2,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                StrokeThickness = 2.2,
                Opacity = 0,
                IsHitTestVisible = false
            };
            outRipple = new Ellipse
            {
                Width = orbR * 2,
                Height = orbR * 2,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                StrokeThickness = 2.2,
                Opacity = 0,
                IsHitTestVisible = false
            };
            hidHalo = new Ellipse
            {
                Width = haloR * 2,
                Height = haloR * 2,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                StrokeThickness = 1.6,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                Opacity = 0,
                IsHitTestVisible = false
            };
            batteryTrack = new Ellipse
            {
                Width = batR * 2,
                Height = batR * 2,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                StrokeThickness = 2.2,
                Opacity = 0,
                IsHitTestVisible = false
            };
            batteryArc = new XamlPath
            {
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };

            stage.Children.Add(inRipple);
            stage.Children.Add(outRipple);
            stage.Children.Add(hidHalo);
            stage.Children.Add(batteryTrack);
            stage.Children.Add(batteryArc);
        }

        inLayer = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            IsHitTestVisible = false
        };
        inSolidPath = new XamlPath
        {
            StrokeThickness = rimStroke,
            IsHitTestVisible = false
        };
        inGlossPath = new XamlPath
        {
            Fill = CreateInnerGloss(),
            IsHitTestVisible = false
        };
        inHollowPath = new XamlPath
        {
            StrokeThickness = hollowStroke,
            StrokeStartLineCap = PenLineCap.Flat,
            StrokeEndLineCap = PenLineCap.Flat,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        inLayer.Children.Add(inSolidPath);
        inLayer.Children.Add(inGlossPath);
        inLayer.Children.Add(inHollowPath);

        if (size != OrbSize.Mini)
        {
            double crossThickness = size == OrbSize.Hero ? 3.2 : 1.75;
            inCrossShadow = new XamlPath
            {
                Stroke = new SolidColorBrush(Color.FromArgb(62, 10, 18, 30)),
                StrokeThickness = crossThickness + 0.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            inCrossPath = new XamlPath
            {
                Stroke = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
                StrokeThickness = crossThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            inLayer.Children.Add(inCrossShadow);
            inLayer.Children.Add(inCrossPath);
        }

        stage.Children.Add(inLayer);

        outGroup = new Grid
        {
            Width = orbR * 2,
            Height = orbR * 2,
            IsHitTestVisible = false
        };
        outSolidEllipse = new Ellipse
        {
            Width = orbR * 2,
            Height = orbR * 2,
            StrokeThickness = rimStroke,
            IsHitTestVisible = false
        };
        outGlossEllipse = new Ellipse
        {
            Width = orbR * 2,
            Height = orbR * 2,
            Fill = CreateInnerGloss(),
            IsHitTestVisible = false
        };
        outHollowEllipse = new Ellipse
        {
            Width = orbR * 2,
            Height = orbR * 2,
            Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            StrokeThickness = hollowStroke,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        outGroup.Children.Add(outSolidEllipse);
        outGroup.Children.Add(outGlossEllipse);
        outGroup.Children.Add(outHollowEllipse);

        if (size != OrbSize.Mini)
        {
            double glyphSize = size == OrbSize.Hero ? 24 : 12.5;
            outGlyphShadow = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
                FontSize = glyphSize,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(66, 10, 18, 30)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1.5, 0, 0),
                IsTextScaleFactorEnabled = false,
                IsHitTestVisible = false
            };
            outGlyphText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
                FontSize = glyphSize,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(248, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsTextScaleFactorEnabled = false,
                IsHitTestVisible = false
            };
            outGroup.Children.Add(outGlyphShadow);
            outGroup.Children.Add(outGlyphText);
        }

        stage.Children.Add(outGroup);

        if (size == OrbSize.Hero)
        {
            inHitTarget = new OrbHitTarget(orbR * 2);
            inHitTarget.PointerEntered += (_, _) => AnimateScale(inLayer, 1.04f, (float)(baseInX + curInDx), (float)(baseInY + curInDy));
            inHitTarget.PointerExited += (_, _) => AnimateScale(inLayer, 1.0f, (float)(baseInX + curInDx), (float)(baseInY + curInDy));
            inHitTarget.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(inHitTarget).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                InputClicked?.Invoke();
            };
            ToolTipService.SetToolTip(inHitTarget, "点击查看实体手柄状态");

            outHitTarget = new OrbHitTarget(orbR * 2);
            outHitTarget.PointerEntered += (_, _) => AnimateScale(outGroup, 1.07f, (float)orbR, (float)orbR);
            outHitTarget.PointerExited += (_, _) => AnimateScale(outGroup, 1.0f, (float)orbR, (float)orbR);
            outHitTarget.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(outHitTarget).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                OutputClicked?.Invoke();
            };
            ToolTipService.SetToolTip(outHitTarget, "点击切换输出模式 · 滚轮快速切换");

            stage.Children.Add(inHitTarget);
            stage.Children.Add(outHitTarget);

            PointerWheelChanged += OnWheelChanged;
        }

        Unloaded += (_, _) => morphTimer?.Stop();

        ApplyColorsAndState();
        ApplyGeometry();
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

        ApplyColorsAndState();

        double nextInDx = 0, nextInDy = 0, nextOutDx = 0, nextOutDy = 0;
        if (size == OrbSize.Hero)
        {
            if (paused)
            {
                nextInDx = -4;
                nextInDy = -2;
                nextOutDx = 5;
                nextOutDy = 3;
            }
            else if (direct && !waiting)
            {
                nextInDx = 4;
                nextInDy = 2;
                nextOutDx = -7;
                nextOutDy = -5;
            }
        }

        TransitionPositions(nextInDx, nextInDy, nextOutDx, nextOutDy);
    }

    internal void FireSignalPulse(bool forwardOutput = true)
    {
        if (size != OrbSize.Hero || App.Testing || !IsLoaded || !UiSettings.AnimationsEnabled) return;
        long now = Environment.TickCount64;
        if (now - lastPulseTick < 120) return;
        lastPulseTick = now;

        if (inRipple != null)
            PlayRipple(inRipple, 0, 1.54f, 320);
        if (forwardOutput && outRipple != null)
            PlayRipple(outRipple, 65, 1.60f, 350);
    }

    internal void TriggerRumbleShake(int durationMs = 180)
    {
        if (size != OrbSize.Hero || App.Testing || !IsLoaded || !UiSettings.AnimationsEnabled) return;

        var visual = ElementCompositionPreview.GetElementVisual(outGroup);
        ElementCompositionPreview.SetIsTranslationEnabled(outGroup, true);
        var compositor = visual.Compositor;

        var anim = compositor.CreateVector3KeyFrameAnimation();
        anim.InsertKeyFrame(0.00f, Vector3.Zero);
        anim.InsertKeyFrame(0.16f, new Vector3(2.2f, -1.5f, 0));
        anim.InsertKeyFrame(0.34f, new Vector3(-2.1f, 1.6f, 0));
        anim.InsertKeyFrame(0.52f, new Vector3(1.7f, 1.2f, 0));
        anim.InsertKeyFrame(0.70f, new Vector3(-1.4f, -1.1f, 0));
        anim.InsertKeyFrame(0.86f, new Vector3(0.7f, -0.5f, 0));
        anim.InsertKeyFrame(1.00f, Vector3.Zero);
        anim.Duration = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 80, 600));
        visual.StartAnimation("Translation", anim);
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

    void ApplyColorsAndState()
    {
        Color inColor = ProtocolTheme.InputColor(model, paused, waiting);
        Color inHi = ProtocolTheme.InputHiColor(model, paused, waiting);
        Color outColor = ProtocolTheme.OutputColor(mode, model, paused, waiting);
        Color outHi = ProtocolTheme.OutputHiColor(mode, model, paused, waiting);

        bool inputHollow = waiting && !paused;
        bool outputHollow = !paused && (waiting || direct || mode == OutputMode.Direct);

        inSolidPath.Visibility = inputHollow ? Visibility.Collapsed : Visibility.Visible;
        inGlossPath.Visibility = inputHollow ? Visibility.Collapsed : Visibility.Visible;
        inHollowPath.Visibility = inputHollow ? Visibility.Visible : Visibility.Collapsed;

        if (!inputHollow)
        {
            inSolidPath.Fill = ProtocolTheme.OrbGradient(inColor, paused);
            inSolidPath.Stroke = ProtocolTheme.OrbRimGradient(inColor, paused);
        }
        else
        {
            inHollowPath.Stroke = new SolidColorBrush(inColor);
        }

        if (inCrossPath != null && inCrossShadow != null)
        {
            Visibility crossVis = inputHollow ? Visibility.Collapsed : Visibility.Visible;
            inCrossPath.Visibility = crossVis;
            inCrossShadow.Visibility = crossVis;
            inCrossPath.Opacity = paused ? 0.72 : 1.0;
        }

        outSolidEllipse.Visibility = outputHollow ? Visibility.Collapsed : Visibility.Visible;
        outGlossEllipse.Visibility = outputHollow ? Visibility.Collapsed : Visibility.Visible;
        outHollowEllipse.Visibility = outputHollow ? Visibility.Visible : Visibility.Collapsed;

        if (!outputHollow)
        {
            outSolidEllipse.Fill = ProtocolTheme.OrbGradient(outColor, paused);
            outSolidEllipse.Stroke = ProtocolTheme.OrbRimGradient(outColor, paused);
        }
        else
        {
            outHollowEllipse.Stroke = new SolidColorBrush(waiting ? ProtocolTheme.MutedGray : inColor);
        }

        if (outGlyphText != null && outGlyphShadow != null)
        {
            string glyph = outputHollow ? "" : ProtocolTheme.OutputGlyph(mode);
            bool showGlyph = glyph.Length > 0;
            outGlyphText.Text = glyph;
            outGlyphShadow.Text = glyph;
            outGlyphText.Visibility = showGlyph ? Visibility.Visible : Visibility.Collapsed;
            outGlyphShadow.Visibility = showGlyph ? Visibility.Visible : Visibility.Collapsed;
            outGlyphText.Opacity = paused ? 0.72 : 1.0;
        }

        if (size == OrbSize.Hero)
        {
            if (inRipple != null) inRipple.Stroke = new SolidColorBrush(inHi);
            if (outRipple != null) outRipple.Stroke = new SolidColorBrush(outputHollow ? inHi : outHi);

            if (hidHalo != null)
            {
                hidHalo.Stroke = new SolidColorBrush(inHi);
                bool showHalo = managed && !paused && !waiting;
                AnimateHalo(hidHalo, showHalo);
            }

            if (batteryTrack != null && batteryArc != null)
            {
                bool showBat = battery >= 0 && !paused && !waiting;
                batteryTrack.Stroke = new SolidColorBrush(dark
                    ? Color.FromArgb(40, 255, 255, 255)
                    : Color.FromArgb(40, 20, 30, 50));
                batteryTrack.Opacity = showBat ? 1.0 : 0.0;
                batteryArc.Visibility = showBat ? Visibility.Visible : Visibility.Collapsed;
                if (showBat)
                {
                    Color arcColor = battery <= 20 && !charging ? ProtocolTheme.AmberWarn : inHi;
                    batteryArc.Stroke = new SolidColorBrush(arcColor);
                }
            }
        }
    }

    void TransitionPositions(double nextInDx, double nextInDy, double nextOutDx, double nextOutDy)
    {
        bool unchanged =
            Math.Abs(nextInDx - targetInDx) < 0.01 &&
            Math.Abs(nextInDy - targetInDy) < 0.01 &&
            Math.Abs(nextOutDx - targetOutDx) < 0.01 &&
            Math.Abs(nextOutDy - targetOutDy) < 0.01;

        if (unchanged)
        {
            ApplyGeometry();
            return;
        }

        targetInDx = nextInDx;
        targetInDy = nextInDy;
        targetOutDx = nextOutDx;
        targetOutDy = nextOutDy;

        if (size != OrbSize.Hero || App.Testing || !IsLoaded || !UiSettings.AnimationsEnabled)
        {
            morphTimer?.Stop();
            curInDx = targetInDx;
            curInDy = targetInDy;
            curOutDx = targetOutDx;
            curOutDy = targetOutDy;
            ApplyGeometry();
            return;
        }

        startInDx = curInDx;
        startInDy = curInDy;
        startOutDx = curOutDx;
        startOutDy = curOutDy;
        morphStartTick = Environment.TickCount64;

        if (morphTimer == null)
        {
            morphTimer = DispatcherQueue.CreateTimer();
            morphTimer.Interval = TimeSpan.FromMilliseconds(16);
            morphTimer.IsRepeating = true;
            morphTimer.Tick += OnMorphTick;
        }
        morphTimer.Start();
    }

    void OnMorphTick(DispatcherQueueTimer sender, object args)
    {
        double t = Math.Clamp((Environment.TickCount64 - morphStartTick) / MorphDurationMs, 0, 1);
        double ease = 1 - Math.Pow(1 - t, 3); // Cubic ease-out

        curInDx = startInDx + (targetInDx - startInDx) * ease;
        curInDy = startInDy + (targetInDy - startInDy) * ease;
        curOutDx = startOutDx + (targetOutDx - startOutDx) * ease;
        curOutDy = startOutDy + (targetOutDy - startOutDy) * ease;

        ApplyGeometry();

        if (t >= 1.0) sender.Stop();
    }

    void ApplyGeometry()
    {
        double ix = baseInX + curInDx;
        double iy = baseInY + curInDy;
        double ox = baseOutX + curOutDx;
        double oy = baseOutY + curOutDy;

        bool inputHollow = waiting && !paused;
        if (!inputHollow)
        {
            inSolidPath.Data = BuildCrescentGeometry(ix, iy, orbR - rimStroke * 0.5, ox, oy, cutR + rimStroke * 0.5);
            inGlossPath.Data = BuildCrescentGeometry(ix, iy, orbR - rimStroke, ox, oy, cutR + rimStroke);
        }
        else
        {
            double ringR = orbR - hollowStroke * 0.5;
            inHollowPath.Data = BuildCutRingGeometry(ix, iy, ringR, ox, oy, cutR);
        }

        if (inCrossPath != null && inCrossShadow != null)
        {
            double arm = size == OrbSize.Hero ? 9.2 : 4.5;
            double cx = ix - orbR * 0.08;
            double cy = iy - orbR * 0.06;
            inCrossPath.Data = BuildCrossGeometry(cx, cy, arm);
            inCrossShadow.Data = BuildCrossGeometry(cx, cy + 1.2, arm);
        }

        Canvas.SetLeft(outGroup, ox - orbR);
        Canvas.SetTop(outGroup, oy - orbR);

        if (size == OrbSize.Hero)
        {
            if (inRipple != null)
            {
                Canvas.SetLeft(inRipple, ix - orbR);
                Canvas.SetTop(inRipple, iy - orbR);
            }
            if (outRipple != null)
            {
                Canvas.SetLeft(outRipple, ox - orbR);
                Canvas.SetTop(outRipple, oy - orbR);
            }
            if (hidHalo != null)
            {
                Canvas.SetLeft(hidHalo, ix - haloR);
                Canvas.SetTop(hidHalo, iy - haloR);
            }
            if (batteryTrack != null)
            {
                Canvas.SetLeft(batteryTrack, ix - batR);
                Canvas.SetTop(batteryTrack, iy - batR);
            }
            if (batteryArc != null && battery >= 0 && !paused && !waiting)
            {
                batteryArc.Data = BuildBatteryArcGeometry(ix, iy, batR, battery);
            }
            if (inHitTarget != null)
            {
                Canvas.SetLeft(inHitTarget, ix - orbR);
                Canvas.SetTop(inHitTarget, iy - orbR);
            }
            if (outHitTarget != null)
            {
                Canvas.SetLeft(outHitTarget, ox - orbR);
                Canvas.SetTop(outHitTarget, oy - orbR);
            }
        }
    }

    void AnimateHalo(Ellipse halo, bool visible)
    {
        float target = visible ? 0.78f : 0f;
        if (App.Testing || !IsLoaded || !UiSettings.AnimationsEnabled)
        {
            lastHaloVisible = visible;
            halo.Opacity = target;
            return;
        }
        if (visible == lastHaloVisible) return;
        float from = lastHaloVisible ? 0.78f : 0f;
        lastHaloVisible = visible;

        halo.Opacity = 1.0;
        var visual = ElementCompositionPreview.GetElementVisual(halo);
        visual.Opacity = from;
        var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(0.0f, from);
        anim.InsertKeyFrame(1.0f, target, visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0f), new Vector2(0.2f, 1f)));
        anim.Duration = TimeSpan.FromMilliseconds(240);
        visual.StartAnimation("Opacity", anim);
    }

    void AnimateScale(UIElement element, float targetScale, float cx, float cy)
    {
        if (App.Testing || !IsLoaded || !UiSettings.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3(cx, cy, 0);
        var anim = visual.Compositor.CreateVector3KeyFrameAnimation();
        anim.InsertKeyFrame(1.0f, new Vector3(targetScale, targetScale, 1f),
            visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0f), new Vector2(0.2f, 1f)));
        anim.Duration = TimeSpan.FromMilliseconds(160);
        visual.StartAnimation("Scale", anim);
    }

    void PlayRipple(Ellipse ripple, int delayMs, float endScale, int durationMs)
    {
        ripple.Opacity = 1.0;
        var visual = ElementCompositionPreview.GetElementVisual(ripple);
        visual.Opacity = 0f;
        visual.CenterPoint = new Vector3((float)orbR, (float)orbR, 0);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0.0f, new Vector3(0.96f, 0.96f, 1f));
        scale.InsertKeyFrame(1.0f, new Vector3(endScale, endScale, 1f), ease);
        scale.Duration = TimeSpan.FromMilliseconds(durationMs);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0.00f, 0.0f);
        fade.InsertKeyFrame(0.10f, 0.62f);
        fade.InsertKeyFrame(1.00f, 0.0f, ease);
        fade.Duration = TimeSpan.FromMilliseconds(durationMs);

        if (delayMs > 0)
        {
            scale.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            scale.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }

        visual.StartAnimation("Scale", scale);
        visual.StartAnimation("Opacity", fade);
    }

    static RadialGradientBrush CreateInnerGloss()
    {
        var gloss = new RadialGradientBrush
        {
            Center = new Point(0.30, 0.24),
            GradientOrigin = new Point(0.26, 0.20),
            RadiusX = 0.68,
            RadiusY = 0.68
        };
        gloss.GradientStops.Add(new GradientStop { Color = Color.FromArgb(88, 255, 255, 255), Offset = 0.0 });
        gloss.GradientStops.Add(new GradientStop { Color = Color.FromArgb(26, 255, 255, 255), Offset = 0.45 });
        gloss.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 255, 255, 255), Offset = 1.0 });
        return gloss;
    }

    static PathGeometry BuildFullCircleGeometry(double cx, double cy, double r, bool filled)
    {
        var geo = new PathGeometry();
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

    static PathGeometry BuildCrescentGeometry(double x1, double y1, double r1, double x2, double y2, double rCut)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double d = Math.Sqrt(dx * dx + dy * dy);

        if (d >= r1 + rCut - 0.01 || d < 0.001 || d + rCut <= r1 + 0.01)
            return BuildFullCircleGeometry(x1, y1, r1, filled: true);

        if (d + r1 <= rCut + 0.01)
            return new PathGeometry();

        double a = (r1 * r1 - rCut * rCut + d * d) / (2.0 * d);
        double b = d - a;
        double h = Math.Sqrt(Math.Max(0.0, r1 * r1 - a * a));
        double ux = dx / d;
        double uy = dy / d;
        double mx = x1 + a * ux;
        double my = y1 + a * uy;

        var p1 = new Point(mx - h * uy, my + h * ux);
        var p2 = new Point(mx + h * uy, my - h * ux);

        var geo = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = p1,
            IsClosed = true,
            IsFilled = true
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = p2,
            Size = new Size(r1, r1),
            IsLargeArc = a > 0,
            SweepDirection = SweepDirection.Clockwise
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = p1,
            Size = new Size(rCut, rCut),
            IsLargeArc = b < 0,
            SweepDirection = SweepDirection.Counterclockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    static PathGeometry BuildCutRingGeometry(double x1, double y1, double rRing, double x2, double y2, double rCut)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double d = Math.Sqrt(dx * dx + dy * dy);

        if (d >= rRing + rCut - 0.01 || d < 0.001 || d + rCut <= rRing + 0.01)
            return BuildFullCircleGeometry(x1, y1, rRing, filled: false);

        if (d + rRing <= rCut + 0.01)
            return new PathGeometry();

        double a = (rRing * rRing - rCut * rCut + d * d) / (2.0 * d);
        double h = Math.Sqrt(Math.Max(0.0, rRing * rRing - a * a));
        double ux = dx / d;
        double uy = dy / d;
        double mx = x1 + a * ux;
        double my = y1 + a * uy;

        var p1 = new Point(mx - h * uy, my + h * ux);
        var p2 = new Point(mx + h * uy, my - h * ux);

        var geo = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = p1,
            IsClosed = false,
            IsFilled = false
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = p2,
            Size = new Size(rRing, rRing),
            IsLargeArc = a > 0,
            SweepDirection = SweepDirection.Clockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }

    static PathGeometry BuildCrossGeometry(double cx, double cy, double arm)
    {
        var geo = new PathGeometry();

        var diag1 = new PathFigure
        {
            StartPoint = new Point(cx - arm, cy - arm),
            IsClosed = false,
            IsFilled = false
        };
        diag1.Segments.Add(new LineSegment { Point = new Point(cx + arm, cy + arm) });

        var diag2 = new PathFigure
        {
            StartPoint = new Point(cx + arm, cy - arm),
            IsClosed = false,
            IsFilled = false
        };
        diag2.Segments.Add(new LineSegment { Point = new Point(cx - arm, cy + arm) });

        geo.Figures.Add(diag1);
        geo.Figures.Add(diag2);
        return geo;
    }

    static PathGeometry BuildBatteryArcGeometry(double cx, double cy, double r, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (clamped <= 0) return new PathGeometry();

        double sweepDeg = clamped >= 100 ? 359.5 : clamped * 3.6;
        double startRad = -Math.PI * 0.5;
        double endRad = startRad + sweepDeg * Math.PI / 180.0;

        var geo = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad)),
            IsClosed = false,
            IsFilled = false
        };
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad)),
            Size = new Size(r, r),
            IsLargeArc = sweepDeg > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });
        geo.Figures.Add(fig);
        return geo;
    }
}
