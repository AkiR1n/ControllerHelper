using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ControllerHelper;

internal enum CompanionRoute
{
    None = 0,
    Profiles,
    Mapping,
    Axes,
    Feel,
    KeyboardMapping,
    SettingsGeneral,
    SettingsDrivers,
    SettingsAbout,
    Log
}

// Single UI-thread coordinator owning both the Primary Tray Popover (392x552)
// and the reusable Companion Acrylic Popout Window (448x552).
// Prevents premature dismissal across internal focus transfers, nested Flyouts,
// and modal ContentDialogs, while closing both cleanly on a genuine outside click.
internal sealed class TrayCoordinator : IDisposable
{
    internal const int PrimaryWidthDip = 392;
    internal const int PrimaryBaseHeightDip = 552;
    internal const int PrimaryMaxHeightDip = 604;
    internal const int CompanionWidthDip = 448;
    internal const int CompanionHeightDip = 552;
    const int PairGapDip = 8;
    const int EdgeMarginDip = 12;

    const int GwlpHwndParent = -8;
    const uint GaRoot = 2;
    const uint GwOwner = 4;

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern nint GetWindow(nint hwnd, uint cmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint hwnd);

    readonly Window primary;
    readonly Window companion;
    readonly nint primaryHwnd;
    readonly nint companionHwnd;
    readonly DispatcherQueue dispatcher;
    readonly DispatcherQueueTimer recheckTimer;

    int transferDepth;
    int dismissGen;
    bool recheckQueued;
    bool pinned;
    bool companionOwned;
    bool disposed;
    long lastDismissedTick = -1000;
    int primaryHeightDip = PrimaryBaseHeightDip;
    CompanionRoute currentRoute = CompanionRoute.None;

    internal bool IsPinned => pinned;
    internal bool IsPrimaryVisible => primary.AppWindow.IsVisible;
    internal bool IsCompanionVisible => companion.AppWindow.IsVisible;
    internal bool IsAnyVisible => IsPrimaryVisible || IsCompanionVisible;
    internal CompanionRoute CurrentRoute => currentRoute;
    internal long LastDismissedTick => lastDismissedTick;

    internal Func<bool>? IsModalBusy;
    internal Action? GroupDismissing;
    internal Action<CompanionRoute>? RouteChanged;

    internal TrayCoordinator(Window primaryWindow, Window companionWindow)
    {
        primary = primaryWindow;
        companion = companionWindow;
        primaryHwnd = WinRT.Interop.WindowNative.GetWindowHandle(primary);
        companionHwnd = WinRT.Interop.WindowNative.GetWindowHandle(companion);
        dispatcher = primary.DispatcherQueue;

        recheckTimer = dispatcher.CreateTimer();
        recheckTimer.Interval = TimeSpan.FromMilliseconds(50);
        recheckTimer.IsRepeating = false;
        recheckTimer.Tick += (_, _) => EvaluateDismiss(dismissGen, allowRetry: false);

        primary.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) ScheduleDismissCheck();
            else CancelDismissCheck();
        };
        companion.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) ScheduleDismissCheck();
            else CancelDismissCheck();
        };
    }

    internal void EnsureOwnerLink()
    {
        if (companionOwned || primaryHwnd == 0 || companionHwnd == 0) return;
        try
        {
            SetWindowLongPtrW(companionHwnd, GwlpHwndParent, primaryHwnd);
            companionOwned = true;
        }
        catch { }
    }

    internal IDisposable BeginTransfer()
    {
        transferDepth++;
        CancelDismissCheck();
        return new TransferLease(this);
    }

    sealed class TransferLease(TrayCoordinator owner) : IDisposable
    {
        bool released;
        public void Dispose()
        {
            if (released) return;
            released = true;
            owner.transferDepth = Math.Max(0, owner.transferDepth - 1);
        }
    }

    internal void SetPinned(bool value)
    {
        pinned = value;
        if (primary.AppWindow.Presenter is OverlappedPresenter p1) p1.IsAlwaysOnTop = value;
        if (companion.AppWindow.Presenter is OverlappedPresenter p2) p2.IsAlwaysOnTop = value;
        if (!value && IsAnyVisible) ScheduleDismissCheck();
    }

    internal void SetPrimaryHeight(int heightDip)
    {
        int clamped = Math.Clamp(heightDip, PrimaryBaseHeightDip, PrimaryMaxHeightDip);
        if (clamped == primaryHeightDip) return;
        primaryHeightDip = clamped;
        if (IsPrimaryVisible)
        {
            PlacePrimary(preservePosition: true);
            if (IsCompanionVisible) PlaceCompanion();
        }
    }

    internal void ShowPrimary(bool activate = true)
    {
        using var _ = BeginTransfer();
        if (!IsPrimaryVisible) PlacePrimary(preservePosition: false);
        primary.AppWindow.Show(!App.Testing && activate);
        if (!App.Testing && activate)
        {
            primary.Activate();
            Shell.SetForegroundWindow(primaryHwnd);
        }
        if (IsCompanionVisible) PlaceCompanion();
    }

    internal void OpenRoute(CompanionRoute route, bool toggleIfSame = true)
    {
        if (route == CompanionRoute.None)
        {
            CloseCompanion();
            return;
        }
        if (toggleIfSame && IsCompanionVisible && currentRoute == route)
        {
            CloseCompanion();
            return;
        }

        using var _ = BeginTransfer();
        if (!IsPrimaryVisible) PlacePrimary(preservePosition: false);
        if (!IsPrimaryVisible)
            primary.AppWindow.Show(!App.Testing);

        EnsureOwnerLink();
        currentRoute = route;
        RouteChanged?.Invoke(route);

        PlaceCompanion();
        companion.AppWindow.Show(!App.Testing);
        if (!App.Testing)
        {
            companion.Activate();
            Shell.SetForegroundWindow(companionHwnd);
        }
    }

    internal void CloseCompanion(bool restorePrimaryFocus = true)
    {
        if (!IsCompanionVisible && currentRoute == CompanionRoute.None) return;
        using var _ = BeginTransfer();
        currentRoute = CompanionRoute.None;
        try { companion.AppWindow.Hide(); } catch { }
        RouteChanged?.Invoke(CompanionRoute.None);

        if (restorePrimaryFocus && IsPrimaryVisible && !App.Testing)
        {
            primary.Activate();
            Shell.SetForegroundWindow(primaryHwnd);
        }
    }

    internal void HideAll(bool recordDismissTime = true)
    {
        using var _ = BeginTransfer();
        CancelDismissCheck();
        if (recordDismissTime) lastDismissedTick = Environment.TickCount64;
        GroupDismissing?.Invoke();
        currentRoute = CompanionRoute.None;
        try { companion.AppWindow.Hide(); } catch { }
        try { primary.AppWindow.Hide(); } catch { }
        RouteChanged?.Invoke(CompanionRoute.None);
    }

    internal void SyncCompanionPosition()
    {
        if (IsPrimaryVisible && IsCompanionVisible) PlaceCompanion();
    }

    void PlacePrimary(bool preservePosition)
    {
        if (App.Testing)
        {
            primary.AppWindow.MoveAndResize(new RectInt32(-22000, -22000, PrimaryWidthDip, primaryHeightDip));
            return;
        }

        RectInt32 work;
        if (preservePosition && IsPrimaryVisible)
        {
            var curPos = primary.AppWindow.Position;
            work = DisplayArea.GetFromPoint(new PointInt32(curPos.X + 20, curPos.Y + 20), DisplayAreaFallback.Primary).WorkArea;
            double sc = Math.Max(1.0, GetDpiForWindow(primaryHwnd) / 96.0);
            int w = Math.Min(work.Width - 16, (int)Math.Ceiling(PrimaryWidthDip * sc));
            int h = Math.Min(work.Height - 24, (int)Math.Ceiling(primaryHeightDip * sc));
            // Keep bottom edge anchored when growing upward for bind banner or warnings.
            int bottom = curPos.Y + primary.AppWindow.Size.Height;
            int y = Math.Clamp(bottom - h, work.Y + 12, work.Y + work.Height - h - 12);
            int x = Math.Clamp(curPos.X, work.X + 12, work.X + work.Width - w - 12);
            primary.AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            return;
        }

        GetCursorPos(out var cursor);
        work = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Primary).WorkArea;
        if (!IsPrimaryVisible) primary.AppWindow.Move(new PointInt32(work.X + 8, work.Y + 8));

        double scale = Math.Max(1.0, GetDpiForWindow(primaryHwnd) / 96.0);
        int margin = (int)Math.Round(EdgeMarginDip * scale);
        int pw = Math.Min(work.Width - margin * 2, (int)Math.Ceiling(PrimaryWidthDip * scale));
        int ph = Math.Min(work.Height - margin * 2, (int)Math.Ceiling(primaryHeightDip * scale));
        int px = work.X + work.Width - pw - margin;
        int py = work.Y + work.Height - ph - margin;
        primary.AppWindow.MoveAndResize(new RectInt32(px, py, pw, ph));
    }

    void PlaceCompanion()
    {
        if (App.Testing)
        {
            companion.AppWindow.MoveAndResize(new RectInt32(-22500, -22000, CompanionWidthDip, CompanionHeightDip));
            return;
        }

        var pPos = primary.AppWindow.Position;
        var pSize = primary.AppWindow.Size;
        var work = DisplayArea.GetFromPoint(new PointInt32(pPos.X + pSize.Width / 2, pPos.Y + pSize.Height / 2), DisplayAreaFallback.Primary).WorkArea;

        if (!IsCompanionVisible) companion.AppWindow.Move(new PointInt32(work.X + 8, work.Y + 8));
        double scale = Math.Max(1.0, GetDpiForWindow(companionHwnd) / 96.0);
        int margin = (int)Math.Round(EdgeMarginDip * scale);
        int gap = (int)Math.Round(PairGapDip * scale);
        int cw = Math.Min(work.Width - margin * 2, (int)Math.Ceiling(CompanionWidthDip * scale));
        int ch = Math.Min(work.Height - margin * 2, (int)Math.Ceiling(CompanionHeightDip * scale));

        // Prefer the side toward the monitor interior (left when primary is near right edge, else right).
        int leftX = pPos.X - gap - cw;
        int rightX = pPos.X + pSize.Width + gap;
        bool fitsLeft = leftX >= work.X + margin;
        bool fitsRight = rightX + cw <= work.X + work.Width - margin;

        int cx;
        int pCenterX = pPos.X + pSize.Width / 2;
        int workCenterX = work.X + work.Width / 2;
        if (pCenterX >= workCenterX)
            cx = fitsLeft ? leftX : fitsRight ? rightX : Math.Clamp(work.X + margin, work.X + margin, work.X + work.Width - cw - margin);
        else
            cx = fitsRight ? rightX : fitsLeft ? leftX : Math.Clamp(work.X + work.Width - cw - margin, work.X + margin, work.X + work.Width - cw - margin);

        // Bottom-align with primary, clamped neatly inside work area.
        int cy = Math.Clamp(pPos.Y + pSize.Height - ch, work.Y + margin, work.Y + work.Height - ch - margin);
        companion.AppWindow.MoveAndResize(new RectInt32(cx, cy, cw, ch));
    }

    void CancelDismissCheck()
    {
        dismissGen++;
        recheckTimer.Stop();
    }

    void ScheduleDismissCheck()
    {
        if (App.Testing || disposed || pinned || transferDepth > 0 || !IsAnyVisible) return;
        int gen = ++dismissGen;
        if (recheckQueued) return;
        recheckQueued = true;
        dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            recheckQueued = false;
            if (gen == dismissGen) EvaluateDismiss(gen, allowRetry: true);
        });
    }

    void EvaluateDismiss(int gen, bool allowRetry)
    {
        if (App.Testing || disposed || gen != dismissGen || pinned || transferDepth > 0 || !IsAnyVisible)
            return;
        if (IsModalBusy?.Invoke() == true)
            return;

        // Keep open while any non-tooltip Flyout / ComboBox / ContentDialog popup is open in either XamlRoot.
        if (HasOpenPopup(primary.Content?.XamlRoot) || HasOpenPopup(companion.Content?.XamlRoot))
            return;

        nint fg = GetForegroundWindow();
        if (fg == 0)
        {
            // Transitional null foreground: give Windows one 50 ms grace check, never hide immediately.
            if (allowRetry)
            {
                recheckTimer.Stop();
                recheckTimer.Start();
            }
            return;
        }

        if (BelongsToGroup(fg))
            return;

        HideAll(recordDismissTime: true);
    }

    bool BelongsToGroup(nint hwnd)
    {
        nint root = GetAncestor(hwnd, GaRoot);
        if (root == 0) root = hwnd;
        for (int depth = 0; depth < 8 && root != 0; depth++)
        {
            if (root == primaryHwnd || root == companionHwnd) return true;
            root = GetWindow(root, GwOwner);
        }
        return false;
    }

    static bool HasOpenPopup(XamlRoot? root)
    {
        if (root == null) return false;
        try
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
            {
                if (!popup.IsOpen) continue;
                if (popup.Child is ToolTip) continue;
                return true;
            }
        }
        catch { }
        return false;
    }

    public void Dispose()
    {
        disposed = true;
        recheckTimer.Stop();
    }
}
