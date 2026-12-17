using System;
using System.Collections.Generic;
using System.Threading;

namespace ControllerHelper;

// Holds PS presses for up to 90 ms when the active radial chord uses PS so PS+Options / PS+Create
// never leak PS to Steam, Xbox Game Bar, or the game before the partner button arrives.
// Also suppresses consumed chord / closing buttons through full physical release.
sealed class PsChordGuard
{
    public const int ReserveWindowMs = 90;
    const int ReplayPulseMs = 20;

    long psHeldSince = -1;
    bool psReserved;
    long replayUntil = -1;
    int suppressedMask;

    public void Reset()
    {
        psHeldSince = -1;
        psReserved = false;
        replayUntil = -1;
        suppressedMask = 0;
    }

    // Call immediately when a chord fires or when closing the wheel so any still-held buttons
    // are not leaked to the game upon release.
    public void SuppressUntilRelease(int bits)
    {
        psReserved = false;
        psHeldSince = -1;
        replayUntil = -1;
        if ((bits & (1 << 17)) != 0)
            bits |= (1 << 23) | (1 << 24);
        suppressedMask |= bits;
    }

    public Frame Filter(Frame f, RadialTrigger trigger, long nowMs, out bool psSuppressed, out bool touchSuppressed)
    {
        int bits = f.Bits;
        suppressedMask &= bits;
        if ((suppressedMask & (1 << 17)) != 0)
            suppressedMask |= (bits & ((1 << 23) | (1 << 24)));

        int blocked = suppressedMask;
        bool usesPs = RadialTriggers.UsesPs(trigger);

        if (!usesPs)
        {
            psReserved = false;
            psHeldSince = -1;
            replayUntil = -1;
        }
        else
        {
            bool psDown = (bits & (1 << 16)) != 0 && (blocked & (1 << 16)) == 0;
            if (psDown)
            {
                replayUntil = -1;
                if (psHeldSince < 0)
                {
                    psHeldSince = nowMs;
                    psReserved = true;
                }
                else if (psReserved && nowMs - psHeldSince >= ReserveWindowMs)
                {
                    psReserved = false;
                }
                if (psReserved) blocked |= 1 << 16;
            }
            else
            {
                if (psReserved)
                {
                    // PS was tapped and released alone inside the 90 ms window: emit one clean tap.
                    psReserved = false;
                    replayUntil = nowMs + ReplayPulseMs;
                }
                psHeldSince = -1;
                if (replayUntil > nowMs)
                {
                    bits |= 1 << 16;
                }
                else
                {
                    replayUntil = -1;
                }
            }
        }

        psSuppressed = (blocked & (1 << 16)) != 0;
        touchSuppressed = (blocked & (1 << 17)) != 0;
        int filteredBits = bits & ~blocked;
        return filteredBits == f.Bits ? f : f with { Bits = filteredBits };
    }
}

enum RadialActionKind
{
    Confirm,
    Cancel,
    TogglePause,
    ToggleMic,
    ToggleHidHide,
    TestHaptics,
    SetIntensity
}

readonly record struct RadialAction(long Epoch, RadialActionKind Kind, OutputMode Mode = OutputMode.Direct, int Intensity = 0);

readonly record struct RadialVisualSnapshot(
    long Epoch,
    OutputMode PreviewMode,
    bool StickArmed,
    int Intensity,
    long LastActivityMs);

// Pure report-rate state reducer for RadialOverlay gamepad navigation.
// Runs at 250-1000 Hz on the engine thread without flooding DispatcherQueue,
// enforces a 60 ms neutral-stick gate so in-game movement never accidentally closes the wheel,
// suppresses opening chord buttons until released, and delivers discrete actions in order.
sealed class RadialReducer
{
    static readonly double[] FourModeAngles = [-90, 0, 90, 180];
    static readonly double[] FiveModeAngles = [-90, -18, 54, 126, 198];
    public const int LeftNeutralGateMs = 60;
    const int RightStickRepeatMs = 50;
    const int MaxQueuedActions = 32;

    readonly object gate = new();
    readonly Queue<RadialAction> actions = new();

    long epoch;
    bool active;
    OutputMode[] modes = [];
    OutputMode previewMode = OutputMode.XInput;
    int intensity = 80;
    bool intensityEditable = true;

    int openingBlocked;
    int prevBits;
    bool primed;

    bool stickArmed;
    long neutralSinceMs = -1;
    bool stickTilted;

    bool rightArmed;
    long lastRightTickMs;
    long lastActivityMs;

    int wakePending;

    public long Epoch { get { lock (gate) return epoch; } }
    public bool Active { get { lock (gate) return active; } }
    public int HeldBits { get { lock (gate) return prevBits | openingBlocked; } }

    public void Begin(
        long nextEpoch,
        OutputMode[] availableModes,
        OutputMode currentMode,
        int initialIntensity,
        bool allowIntensity,
        int openingBits,
        long nowMs)
    {
        lock (gate)
        {
            epoch = nextEpoch;
            active = true;
            modes = availableModes.Length > 0 ? availableModes : [OutputMode.XInput, OutputMode.DS4, OutputMode.Direct, OutputMode.Keyboard];
            previewMode = currentMode;
            intensity = Math.Clamp(initialIntensity, 0, 100);
            intensityEditable = allowIntensity;
            openingBlocked = openingBits;
            prevBits = 0;
            primed = false;
            stickArmed = false;
            neutralSinceMs = -1;
            stickTilted = false;
            rightArmed = false;
            lastRightTickMs = 0;
            lastActivityMs = nowMs;
            actions.Clear();
            Interlocked.Exchange(ref wakePending, 0);
        }
    }

    public void SyncIntensity(int nextIntensity, bool allowIntensity)
    {
        lock (gate)
        {
            intensity = Math.Clamp(nextIntensity, 0, 100);
            intensityEditable = allowIntensity;
        }
    }

    public void Stop(long expectedEpoch = 0)
    {
        lock (gate)
        {
            if (expectedEpoch != 0 && epoch != expectedEpoch) return;
            active = false;
            actions.Clear();
            Interlocked.Exchange(ref wakePending, 0);
        }
    }

    // Returns true if the UI needs a wake notification (coalesced to at most one in-flight wake).
    public bool Feed(Frame frame, long nowMs, out bool shouldWake)
    {
        bool changed = false;
        lock (gate)
        {
            if (!active) { shouldWake = false; return false; }

            if (!primed)
            {
                openingBlocked |= frame.Bits;
                prevBits = 0;
                primed = true;
            }

            openingBlocked &= frame.Bits;
            int effectiveBits = frame.Bits & ~openingBlocked;
            int newlyPressed = effectiveBits & ~prevBits;
            prevBits = effectiveBits;

            // Cancel (○) always beats confirm on the same frame.
            if ((newlyPressed & (1 << 2)) != 0)
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.Cancel));
                lastActivityMs = nowMs;
                active = false;
                shouldWake = Interlocked.Exchange(ref wakePending, 1) == 0;
                return true;
            }

            // Left stick: require 60 ms continuous neutral (<= 0.25) before arming tilt -> release confirm.
            double dx = (frame.LX - 127.5) / 127.5;
            double dy = (frame.LY - 127.5) / 127.5;
            double mag = Math.Sqrt(dx * dx + dy * dy);
            if (!stickArmed)
            {
                if (mag <= 0.25)
                {
                    if (neutralSinceMs < 0 || nowMs < neutralSinceMs) neutralSinceMs = nowMs;
                    else if (nowMs - neutralSinceMs >= LeftNeutralGateMs)
                    {
                        stickArmed = true;
                        changed = true;
                    }
                }
                else
                {
                    neutralSinceMs = -1;
                }
            }
            else
            {
                if (mag >= 0.50)
                {
                    stickTilted = true;
                    double angleDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                    var picked = NearestModeLocked(angleDeg);
                    if (picked != previewMode)
                    {
                        previewMode = picked;
                        changed = true;
                    }
                    lastActivityMs = nowMs;
                }
                else if (stickTilted && mag <= 0.25)
                {
                    stickTilted = false;
                    EnqueueLocked(new RadialAction(epoch, RadialActionKind.Confirm, previewMode));
                    lastActivityMs = nowMs;
                    active = false;
                    shouldWake = Interlocked.Exchange(ref wakePending, 1) == 0;
                    return true;
                }
            }

            // Right stick Y: independent center gate before rate-limited intensity adjustment.
            if (intensityEditable)
            {
                double ry = (frame.RY - 127.5) / 127.5;
                if (!rightArmed)
                {
                    if (Math.Abs(ry) <= 0.25) rightArmed = true;
                }
                else if (Math.Abs(ry) > 0.35)
                {
                    if (nowMs - lastRightTickMs >= RightStickRepeatMs || nowMs < lastRightTickMs)
                    {
                        lastRightTickMs = nowMs;
                        int step = Math.Abs(ry) > 0.78 ? 4 : 2;
                        int next = Math.Clamp(intensity + (ry < 0 ? step : -step), 0, 100);
                        if (next != intensity)
                        {
                            intensity = next;
                            EnqueueLocked(new RadialAction(epoch, RadialActionKind.SetIntensity, Intensity: next));
                            lastActivityMs = nowMs;
                            changed = true;
                        }
                    }
                }
            }

            // Discrete buttons (usable immediately even before left stick neutralizes).
            if ((newlyPressed & (1 << 1)) != 0) // × confirm
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.Confirm, previewMode));
                lastActivityMs = nowMs;
                active = false;
                shouldWake = Interlocked.Exchange(ref wakePending, 1) == 0;
                return true;
            }
            if ((newlyPressed & (1 << 3)) != 0) // △ Mic
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.ToggleMic));
                lastActivityMs = nowMs;
                changed = true;
            }
            if ((newlyPressed & (1 << 0)) != 0) // □ HidHide
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.ToggleHidHide));
                lastActivityMs = nowMs;
                changed = true;
            }
            if ((newlyPressed & (1 << 10)) != 0) // L1 Pause
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.TogglePause));
                lastActivityMs = nowMs;
                changed = true;
            }
            if ((newlyPressed & (1 << 11)) != 0) // R1 Haptics / Rumble test
            {
                EnqueueLocked(new RadialAction(epoch, RadialActionKind.TestHaptics));
                lastActivityMs = nowMs;
                changed = true;
            }

            // D-pad steps around modes
            if ((newlyPressed & ((1 << 7) | (1 << 5))) != 0) // Right or Down
            {
                StepLocked(+1);
                lastActivityMs = nowMs;
                changed = true;
            }
            else if ((newlyPressed & ((1 << 6) | (1 << 4))) != 0) // Left or Up
            {
                StepLocked(-1);
                lastActivityMs = nowMs;
                changed = true;
            }

            shouldWake = changed && Interlocked.Exchange(ref wakePending, 1) == 0;
            return changed;
        }
    }

    public RadialVisualSnapshot Drain(List<RadialAction> dest)
    {
        lock (gate)
        {
            Interlocked.Exchange(ref wakePending, 0);
            while (actions.Count > 0) dest.Add(actions.Dequeue());
            return new RadialVisualSnapshot(epoch, previewMode, stickArmed, intensity, lastActivityMs);
        }
    }

    public RadialVisualSnapshot Snapshot()
    {
        lock (gate) return new RadialVisualSnapshot(epoch, previewMode, stickArmed, intensity, lastActivityMs);
    }

    void EnqueueLocked(RadialAction action)
    {
        if (actions.Count >= MaxQueuedActions)
        {
            // Keep bounded backlog: drop oldest intensity change first, otherwise cancel safely.
            if (action.Kind == RadialActionKind.SetIntensity) return;
            actions.Dequeue();
        }
        actions.Enqueue(action);
    }

    void StepLocked(int delta)
    {
        if (modes.Length == 0) return;
        int idx = Array.IndexOf(modes, previewMode);
        if (idx < 0) idx = 0;
        previewMode = modes[(idx + delta + modes.Length) % modes.Length];
    }

    OutputMode NearestModeLocked(double angleDeg)
    {
        if (modes.Length == 0) return OutputMode.XInput;
        double[] angles = modes.Length == 5 ? FiveModeAngles : FourModeAngles;
        int count = Math.Min(modes.Length, angles.Length);
        int best = 0;
        double bestDiff = double.MaxValue;
        for (int i = 0; i < count; i++)
        {
            double d = Math.Abs(NormalizeAngle(angleDeg - angles[i]));
            if (d < bestDiff) { bestDiff = d; best = i; }
        }
        return modes[best];
    }

    static double NormalizeAngle(double deg)
    {
        double a = (deg + 180.0) % 360.0;
        if (a < 0) a += 360.0;
        return a - 180.0;
    }
}
