using System.Diagnostics;
using System.Globalization;
using GlazeShell.Core.Display;
using GlazeShell.Core.Models;
using GlazeShell.Windows.Shell;
using GlazeShell.Windows.Switching;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectF = System.Drawing.RectangleF;

namespace GlazeShell.App;

public sealed partial class DockWindow
{
    private LayeredDockArtwork? _dockGenieLayer;
    private DockMinimizeRenderer? _isolatedMinimizeRenderer;
    private CancellationTokenSource? _isolatedMinimizeCancellation;
    private Task? _isolatedMinimizeTask;
    private UiFrameLoop? _dockGenieFrames;
    private TaskCompletionSource? _dockGenieCompletion;
    private PreviewWindowIdentity _dockGenieIdentity;
    private Border? _dockGenieTile;
    private Border? _restoringTile;
    private Task<DockTransitionFrame?>? _visibleGenieCapture;
    private sealed record WarmGenieCapture(PreviewWindowIdentity Identity, PixelRect Bounds, long At,
        Task<DockTransitionFrame?> Frame);

    private WarmGenieCapture? _nativeGenieCapture;
    private WarmGenieCapture? _previousNativeGenieCapture;
    private Task<DockTransitionFrame?>? _nativeGenieCaptureTask;
    private bool _dockMinimizeAnimating;
    private readonly Dictionary<PreviewWindowIdentity, DockTransitionFrame> _genieSavedFrames = [];

    private bool CanAnimateWindowMotion => !_closed && !_themes.ReduceMotion && !_taskViewHidden &&
        !_overviewVisible && !FileDragActive;

    private bool CanAnimateDockGenie => CanAnimateWindowMotion && !_windowSwitch.Pending;

    private async Task AnimateDockMinimizeAsync(Border tile, WindowInfo window, Func<bool, bool> minimize)
    {
        if (!CanAnimateDockGenie || _dockMinimizeAnimating ||
            !TryGetDockGenieTarget(tile, out var target) || !TryReadGenieIdentity(window, out var identity) ||
            !OverlayWindow.IsActiveWindow(identity.Handle) ||
            !OverlayWindow.TryGetWindowBounds(identity.Handle, out var bounds)) return;

        _dockMinimizeAnimating = true;
        try
        {
            var frame = ReadWarmGenieFrame(identity, bounds);
            if (frame is null && identity.AllowsSnapshot &&
                (long)bounds.Width * bounds.Height < WindowGenieMotion.LargeFramePixels)
            {
                // The prewarm timer throttles background work, not a user's click.
                // An immediate second click should still be able to capture its
                // exact window instead of throwing away the next restore frame.
                Task<DockTransitionFrame?>? capture = null;
                if (FindWarmGenieCapture(identity.Handle) is { } warming && warming.Identity == identity &&
                    SameGeniePlacement(warming.Bounds, bounds) && !warming.Frame.IsCompleted)
                    capture = warming.Frame;
                else if (_visibleGenieCapture is not { IsCompleted: false })
                    capture = _visibleGenieCapture = Task.Run(() => CaptureVisibleGenieFrame(identity));

                if (capture is not null && await Task.WhenAny(capture, Task.Delay(20)) == capture)
                    frame = await capture;
            }
            if (!CanAnimateDockGenie || !identity.Exists ||
                !OverlayWindow.IsActiveWindow(identity.Handle) ||
                !OverlayWindow.TryGetWindowBounds(identity.Handle, out var currentBounds)) return;

            var hasCurrentFrame = frame is not null && identity.AllowsSnapshot && SameGeniePlacement(frame.Bounds, currentBounds);
            if (hasCurrentFrame)
                RememberGenieFrame(identity, frame!);
            else
            {
                frame = CreateColdGenieFrame(currentBounds);
                _genieSavedFrames.Remove(identity);
            }
            if (_isolatedMinimizeRenderer is { } renderer && TryFitGenieTarget(frame!.Bounds, ref target))
            {
                if (_closeMotionLayer is not null) StopNativeCloseMotion();
                var cancellation = _isolatedMinimizeCancellation = new CancellationTokenSource();
                _dockGenieIdentity = identity;
                _dockGenieTile = tile;
                _dockGenieCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                IgnoreDockInitiatedMinimize(window);
                var queued = false;
                try
                {
                    var fallback = hasCurrentFrame ? CreateColdGenieFrame(currentBounds) : frame!;
                    var motion = renderer.PlayAsync(identity, frame!, fallback, target, hasCurrentFrame,
                        () => minimize(true), cancellation.Token);
                    _isolatedMinimizeTask = motion;
                    var result = await motion;
                    queued = result.Requested;
                    if (result.FirstMovingFrameMs > 80 || result.MaximumMovingGapMs > 40)
                        Trace.WriteLine($"GlazeShell.Dock: minimize request {result.RequestMs:F1} ms, ready {result.ReadyMs:F1} ms, first moving frame {result.FirstMovingFrameMs:F1} ms, max moving gap {result.MaximumMovingGapMs:F1} ms, frames {result.Frames}.");
                }
                finally
                {
                    if (!queued) _nativeMinimizeGate.CancelDockRequest(window.Id, window.ProcessId);
                    _isolatedMinimizeTask = null;
                    _isolatedMinimizeCancellation = null;
                    cancellation.Dispose();
                    DisposeDockMinimizeMotion();
                }
                return;
            }

            await PlayDockGenieAsync(identity, frame!, target, restoring: false, () =>
            {
                if (!CanAnimateDockGenie || !identity.Exists || !OverlayWindow.IsActiveWindow(identity.Handle))
                    return false;
                IgnoreDockInitiatedMinimize(window);
                if (minimize(true)) return true;
                _nativeMinimizeGate.CancelDockRequest(window.Id, window.ProcessId);
                return false;
            }, prepaintMinimize: hasCurrentFrame, isolatedMinimize: true, usesSnapshot: hasCurrentFrame, inputTile: tile);
        }
        finally
        {
            _dockMinimizeAnimating = false;
        }
    }

    private async Task<bool> TryAnimateDockRestoreAsync(Border tile, WindowInfo window)
    {
        if (!TryReadGenieIdentity(window, out var identity)) return false;
        return await TryAnimateDockRestoreAsync(tile, identity);
    }

    private async Task<bool> TryAnimateDockRestoreAsync(Border tile, PreviewWindowIdentity identity)
    {
        if (!CanAnimateDockGenie || _dockMinimizeAnimating ||
            !DesktopThumbnail.IsMinimizedSource(identity.Handle))
            return false;
        if (!TryGetDockGenieTarget(tile, out var target)) return false;
        _restoringTile = tile;
        try
        {
            if (NativeWindowMotion.RequiresSystemRestore(identity))
                return await RestoreDockWindowWithSystemMotionAsync(identity);
            return await RevealMinimizedWindowAsync(tile, identity, target);
        }
        finally { _restoringTile = null; }
    }

    private async Task<bool> RevealMinimizedWindowAsync(Border tile, PreviewWindowIdentity identity, DrawingPointF target)
    {
        DockTransitionFrame? frame = null;
        if (identity.AllowsSnapshot && !_genieSavedFrames.TryGetValue(identity, out frame))
        {
            frame = ReadWarmGenieFrame(identity);
            if (frame is null && _dockPreviewCache.Read(identity) is { } preview &&
                OverlayWindow.TryGetRestoreBounds(identity.Handle, out var bounds))
                frame = new DockTransitionFrame(bounds, preview, null);
        }
        _ = OverlayWindow.TryGetForegroundWindow(out var foreground, out var foregroundPid);
        bool OriginUnchanged()
        {
            _ = OverlayWindow.TryGetForegroundWindow(out var current, out var currentPid);
            return current == foreground && currentPid == foregroundPid;
        }

        _dockMinimizeAnimating = true;
        try
        {
            if (identity.AllowsSnapshot)
                frame ??= await ReadMinimizedGenieFrameAsync(identity);
            if (NativeWindowMotion.IsDockRestoreComplete(identity)) return true;
            if (!identity.Exists || !DesktopThumbnail.IsMinimizedSource(identity.Handle) ||
                !CanAnimateDockGenie || !OriginUnchanged()) return false;

            var hasCurrentFrame = frame is not null && identity.AllowsSnapshot;
            if (OverlayWindow.TryGetRestoreBounds(identity.Handle, out var restoreBounds))
            {
                hasCurrentFrame &= frame is not null && SameGeniePlacement(frame.Bounds, restoreBounds);
                if (!hasCurrentFrame) frame = CreateColdGenieFrame(restoreBounds);
            }
            else if (!hasCurrentFrame) return false;

            if (hasCurrentFrame) RememberGenieFrame(identity, frame!);
            return await PlayDockGenieAsync(identity, frame!, target, restoring: true,
                originUnchanged: OriginUnchanged, usesSnapshot: hasCurrentFrame, inputTile: tile);
        }
        finally
        {
            _dockMinimizeAnimating = false;
        }
    }

    private async Task<bool> RestoreDockWindowWithSystemMotionAsync(PreviewWindowIdentity identity)
    {
        _ = OverlayWindow.TryGetForegroundWindow(out var foreground, out var processId);
        var input = NativeWindowMotion.ReadInputTime();
        bool StillOurClick()
        {
            _ = OverlayWindow.TryGetForegroundWindow(out var current, out var currentProcess);
            return current == foreground && currentProcess == processId &&
                NativeWindowMotion.ReadInputTime() == input;
        }

        if (!NativeWindowMotion.TryQueueSystemRestore(identity)) return false;
        _dockMinimizeAnimating = true;
        try
        {
            var started = Stopwatch.GetTimestamp();
            while (identity.Exists && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 600)
            {
                if (NativeWindowMotion.IsDockRestoreComplete(identity)) return true;
                if (_closed || !StillOurClick()) return true;
                if (DesktopThumbnail.CanUseLiveSource(identity.Handle) &&
                    NativeWindowMotion.FocusRestoredWindow(identity, StillOurClick)) return true;
                await Task.Delay(20);
            }
            return true;
        }
        finally { _dockMinimizeAnimating = false; }
    }

    private async Task<bool> TryAnimateDockOpenAsync(Border tile, WindowInfo window)
    {
        if (window.State == WindowState.Minimized)
            return await TryAnimateDockRestoreAsync(tile, window);
        if (!CanAnimateDockGenie || _dockMinimizeAnimating || !TryReadGenieIdentity(window, out var identity) ||
            _visibleGenieCapture is { IsCompleted: false } || _nativeGenieCaptureTask is { IsCompleted: false } ||
            !TryGetDockGenieTarget(tile, out var target) ||
            !OverlayWindow.TryGetForegroundWindow(out var foreground, out var foregroundPid) ||
            OverlayWindow.IsActiveWindow(identity.Handle) || !TryGetCoveredBounds(out _)) return false;

        _dockMinimizeAnimating = true;
        try
        {
            var capture = _visibleGenieCapture = Task.Run(() => CaptureVisibleGenieFrame(identity));
            var frame = await Task.WhenAny(capture, Task.Delay(65)) == capture ? await capture : null;
            if (!OriginUnchanged()) return NativeWindowMotion.IsDockRestoreComplete(identity);
            if (frame is null || !CanAnimateDockGenie || !TryGetCoveredBounds(out var bounds) ||
                !SameGeniePlacement(frame.Bounds, bounds)) return false;

            return await PlayDockGenieAsync(identity, frame, target, restoring: true,
                nativeAction: () => TryGetCoveredBounds(out var finalBounds) &&
                    SameGeniePlacement(frame.Bounds, finalBounds) &&
                    NativeWindowMotion.FocusRestoredWindow(identity, OriginUnchanged),
                originUnchanged: OriginUnchanged,
                restoreSourceReady: () => DesktopThumbnail.CanUseLiveSource(identity.Handle), inputTile: tile);
        }
        finally { _dockMinimizeAnimating = false; }

        bool OriginUnchanged() => OverlayWindow.TryGetForegroundWindow(out var current, out var pid) &&
            current == foreground && pid == foregroundPid;

        bool TryGetCoveredBounds(out PixelRect covered)
        {
            covered = default;
            return identity.AllowsSnapshot && PanelOcclusion.TryGetOccludingWindowBounds(identity.Handle, out covered) &&
                PanelOcclusion.TryGetOccludingWindowBounds(foreground, out var cover) &&
                new DrawingRectF(cover.X, cover.Y, cover.Width, cover.Height)
                    .Contains(new DrawingRectF(covered.X, covered.Y, covered.Width, covered.Height));
        }
    }

    private async Task PlayNativeDockGenieAsync(PreviewWindowIdentity identity, DrawingPointF target,
        uint nativeEventTime, DockTransitionFrame? frame, PixelRect? visibleBounds)
    {
        if (!CanAnimateDockGenie || _dockMinimizeAnimating) return;
        var usesSnapshot = frame is not null && identity.AllowsSnapshot;
        if (!usesSnapshot)
        {
            if (visibleBounds is null && OverlayWindow.TryGetRestoreBounds(identity.Handle, out var bounds))
                visibleBounds = bounds;
            if (visibleBounds is not { } source) return;
            frame = CreateColdGenieFrame(source);
            _genieSavedFrames.Remove(identity);
        }
        else RememberGenieFrame(identity, frame!);
        _dockMinimizeAnimating = true;
        try
        {
            _ = await PlayDockGenieAsync(identity, frame!, target, restoring: false, nativeEventTime: nativeEventTime,
                usesSnapshot: usesSnapshot);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.WriteLine($"GlazeShell.Dock: native minimize animation skipped. {exception.GetType().Name}");
        }
        finally
        {
            _dockMinimizeAnimating = false;
        }
    }

    private bool TryGetNativeGenieTarget(WindowInfo window, out DrawingPointF target)
    {
        if (FindGenieTile(window) is { } tile && TryGetDockGenieTarget(tile, out target)) return true;
        var glass = DockGlassRect;
        target = new DrawingPointF(_dockLeft + glass.X + glass.Width / 2f, _dockTop + glass.Y + glass.Height / 2f);
        return glass.Width > 0 && glass.Height > 0;
    }

    private Border? FindGenieTile(WindowInfo window)
    {
        var index = ViewModel.FindWindowTileIndex(window);
        return index >= 0 && TileAt(index) is { IsLoaded: true } tile ? tile : null;
    }

    private void WarmNativeDockGenie(WindowInfo window)
    {
        if (!CanAnimateDockGenie || _dockMinimizeAnimating ||
            !TryReadGenieIdentity(window, out var identity) || !identity.AllowsSnapshot || !OverlayWindow.IsActiveWindow(identity.Handle) ||
            window.OwnerId is not null || !OverlayWindow.TryGetWindowBounds(identity.Handle, out var bounds) ||
            ShellForeground.IsDesktopOrShellUi(identity.Handle, identity.ProcessId)) return;
        var now = Environment.TickCount64;
        if (_nativeGenieCapture is { } old && old.Identity == identity && old.Bounds == bounds &&
            now - old.At < 1150) return;
        if (_nativeGenieCaptureTask is { IsCompleted: false } || _visibleGenieCapture is { IsCompleted: false }) return;
        var index = ViewModel.FindWindowTileIndex(window);
        if (index >= 0)
        {
            if (_launchBounds.Count >= 128) _launchBounds.Clear();
            _launchBounds[ViewModel.Items[index].Key] = bounds;
        }
        if (_nativeGenieCapture is { } previous && previous.Frame.IsCompletedSuccessfully && previous.Frame.Result is not null)
            Volatile.Write(ref _previousNativeGenieCapture, previous);
        var task = _nativeGenieCaptureTask = Task.Run(() => CaptureVisibleGenieFrame(identity));
        Volatile.Write(ref _nativeGenieCapture, new WarmGenieCapture(identity, bounds, now, task));
    }

    private WarmGenieCapture? FindWarmGenieCapture(nint handle) =>
        Volatile.Read(ref _nativeGenieCapture) is { } current && current.Identity.Handle == handle ? current :
        Volatile.Read(ref _previousNativeGenieCapture) is { } previous && previous.Identity.Handle == handle ? previous : null;

    private DockTransitionFrame? ReadWarmGenieFrame(PreviewWindowIdentity identity, PixelRect? bounds = null)
    {
        if (!identity.AllowsSnapshot) return null;
        return Read(Volatile.Read(ref _nativeGenieCapture)) ?? Read(Volatile.Read(ref _previousNativeGenieCapture));

        DockTransitionFrame? Read(WarmGenieCapture? capture) =>
            capture is not null && capture.Identity == identity &&
            (bounds is null || SameGeniePlacement(capture.Bounds, bounds.Value)) &&
            Environment.TickCount64 - capture.At < 4500 && capture.Frame.IsCompletedSuccessfully
                ? capture.Frame.Result : null;
    }

    private static bool SameGeniePlacement(PixelRect source, PixelRect actual) =>
        DockGenieHandoff.IsSamePlacement(source.X, source.Y, source.Width, source.Height,
            actual.X, actual.Y, actual.Width, actual.Height);

    private void RememberGenieFrame(PreviewWindowIdentity identity, DockTransitionFrame frame)
    {
        if (frame.Preview is { } preview) _dockPreviewCache.Remember(identity, preview);
        if (_genieSavedFrames.Count >= 3 && !_genieSavedFrames.ContainsKey(identity))
            _genieSavedFrames.Remove(_genieSavedFrames.Keys.First());
        _genieSavedFrames[identity] = frame;
    }

    private static bool TryReadGenieIdentity(WindowInfo window, out PreviewWindowIdentity identity)
    {
        identity = default;
        if (!long.TryParse(window.Id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rawHandle))
            return false;
        identity = PreviewWindowIdentity.Read((nint)rawHandle);
        return identity.ProcessId == window.ProcessId && identity.Exists;
    }

    private bool TryGetDockGenieTarget(Border tile, out DrawingPointF target)
    {
        target = default;
        if (!tile.IsLoaded || tile.ActualWidth <= 0 || tile.ActualHeight <= 0) return false;
        var point = tile.TransformToVisual(Root)
            .TransformPoint(new Point(tile.ActualWidth / 2, tile.ActualHeight / 2));
        target = new DrawingPointF((float)(_dockLeft + point.X * _deviceScale),
            (float)(_dockTop + point.Y * _deviceScale));
        return true;
    }

    private void PrepareIsolatedMinimizeRenderer()
    {
        try { _isolatedMinimizeRenderer ??= new DockMinimizeRenderer(); }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.WriteLine($"GlazeShell.Dock: dedicated minimize renderer unavailable. {exception.GetType().Name}");
        }
    }

    private void ShutdownIsolatedMinimizeRenderer()
    {
        _isolatedMinimizeCancellation?.Cancel();
        if (_isolatedMinimizeRenderer is { } renderer)
        {
            _isolatedMinimizeRenderer = null;
            _ = renderer.ShutdownAsync(_isolatedMinimizeTask);
        }
    }

    private static bool TryFitGenieTarget(PixelRect source, ref DrawingPointF target)
    {
        if (source.Width <= 0 || source.Height <= 0 ||
            (long)source.Width * source.Height > WindowGenieMotion.MaximumPixels) return false;
        var width = Math.Max(source.X + source.Width, target.X + 1) - Math.Min(source.X, target.X);
        var height = Math.Max(source.Y + source.Height, target.Y + 1) - Math.Min(source.Y, target.Y);
        if ((double)width * height > WindowGenieMotion.MaximumPixels)
        {
            target = new DrawingPointF(Math.Clamp(target.X, source.X, source.X + source.Width - 1),
                source.Y + source.Height - 1);
        }
        return true;
    }

    private async Task<bool> PlayDockGenieAsync(PreviewWindowIdentity identity, DockTransitionFrame frame,
        DrawingPointF target, bool restoring, Func<bool>? nativeAction = null, Func<bool>? originUnchanged = null,
        bool isolatedMinimize = false, bool prepaintMinimize = false, uint? nativeEventTime = null,
        Func<bool>? restoreSourceReady = null, bool usesSnapshot = true, Border? inputTile = null)
    {
        var source = frame.Bounds;
        if (!TryFitGenieTarget(source, ref target)) return false;
        var origin = new DrawingRectF(source.X, source.Y, source.Width, source.Height);
        if (_closeMotionLayer is not null) StopNativeCloseMotion();
        var layer = _dockGenieLayer = new LayeredDockArtwork(0, clickThrough: true);
        _dockGenieIdentity = identity;
        var end = _dockGenieCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nativeAnimation = !restoring && !isolatedMinimize && NativeWindowMotion.MinimizeAndRestoreEnabled();
        var requestedAt = 0L;
        var startedAt = 0L;
        var lastMotionFrameAt = 0L;
        var visibleElapsed = 0d;
        var firstFramePresented = false;
        var landingAt = 0L;
        var restored = false;
        var firstRealFrameAt = 0L;
        var sawTargetForeground = false;
        var requestedFocus = false;
        uint? landingInput = null;
        bool StillOurRestore() => restoring && originUnchanged?.Invoke() != false && identity.Exists &&
            (restoreSourceReady?.Invoke() ?? DesktopThumbnail.IsMinimizedSource(identity.Handle));

        _dockGenieTile = inputTile;
        try
        {
            if (prepaintMinimize)
            {
                if (!layer.PresentGenie(origin, target, frame.Frame, 0)) return false;
                firstFramePresented = true;
            }
            else if (!layer.PrepareGenie(source)) return false;

            if (!restoring && nativeAction is not null && !nativeAction()) return false;
            requestedAt = Stopwatch.GetTimestamp();
            if (restoring) startedAt = requestedAt;

            var frames = _dockGenieFrames = new UiFrameLoop(DispatcherQueue, Render, fallbackIntervalMs: 16, minimumFrameIntervalMs: 14);
            Render();
            if (ReferenceEquals(_dockGenieFrames, frames)) frames.Start();
            await Task.WhenAny(end.Task, Task.Delay(1100));
            return !restoring || restored || NativeWindowMotion.IsDockRestoreComplete(identity);
        }
        finally
        {
            if (ReferenceEquals(_dockGenieLayer, layer)) DisposeDockMinimizeMotion();
        }

        void Render()
        {
            if (!ReferenceEquals(_dockGenieLayer, layer)) return;
            try
            {
                if (!CanAnimateDockGenie || !identity.Exists)
                {
                    DisposeDockMinimizeMotion();
                    return;
                }
                if (usesSnapshot && !identity.AllowsSnapshot)
                {
                    layer.Hide();
                    _genieSavedFrames.Remove(identity);
                    if (landingAt != 0)
                    {
                        DisposeDockMinimizeMotion();
                        return;
                    }
                    frame = CreateColdGenieFrame(source);
                    usesSnapshot = false;
                    if (startedAt == 0) firstFramePresented = false;
                }
                if (landingAt != 0)
                {
                    var elapsedAfterRequest = Stopwatch.GetElapsedTime(landingAt).TotalMilliseconds;
                    var active = NativeWindowMotion.IsDockRestoreComplete(identity);
                    var stillOurClick = originUnchanged?.Invoke() == true;
                    var hasForeground = OverlayWindow.TryGetForegroundWindow(out _, out _);
                    if ((!active && !stillOurClick && hasForeground) ||
                        (sawTargetForeground && DesktopThumbnail.IsMinimizedSource(identity.Handle)))
                    {
                        DisposeDockMinimizeMotion();
                        return;
                    }

                    if (PanelOcclusion.TryGetOccludingWindowBounds(identity.Handle, out var actual))
                    {
                        if (!active && DockGenieHandoff.ShouldRetryLandingFocus(elapsedAfterRequest, targetReady: true,
                                stillOurClick,
                                landingInput is { } time && NativeWindowMotion.ReadInputTime() == time, requestedFocus))
                        {
                            requestedFocus = true;
                            _ = NativeWindowMotion.FocusRestoredWindow(identity, () => originUnchanged?.Invoke() == true &&
                                landingInput is { } input && NativeWindowMotion.ReadInputTime() == input);
                            active = NativeWindowMotion.IsDockRestoreComplete(identity);
                        }

                        if (!active)
                        {
                            // Stop covering unrelated foreground promptly. A quick
                            // return to our own source is handled by the single retry.
                            var newInput = landingInput is { } initial && NativeWindowMotion.ReadInputTime() != initial;
                            if (sawTargetForeground && (requestedFocus || newInput))
                            {
                                DisposeDockMinimizeMotion();
                                return;
                            }
                            firstRealFrameAt = 0;
                        }
                        else
                        {
                            if (!sawTargetForeground) layer.RaiseAboveWindows();
                            sawTargetForeground = true;
                            if (OverlayWindow.IsLeftButtonDown())
                            {
                                DisposeDockMinimizeMotion();
                                return;
                            }
                            if (!SameGeniePlacement(source, actual))
                            {
                                firstRealFrameAt = 0;
                                if (elapsedAfterRequest >= DockGenieHandoff.PlacementSettleMs)
                                    DisposeDockMinimizeMotion();
                                return;
                            }
                            if (firstRealFrameAt == 0)
                                firstRealFrameAt = Stopwatch.GetTimestamp();
                        }
                    }
                    double? readyFor = firstRealFrameAt == 0 ? null : Stopwatch.GetElapsedTime(firstRealFrameAt).TotalMilliseconds;
                    if (DockGenieHandoff.ShouldReleaseRestoreFrame(elapsedAfterRequest, readyFor, nativeAnimation))
                        DisposeDockMinimizeMotion();
                    return;
                }
                if (restoring && !StillOurRestore())
                {
                    DisposeDockMinimizeMotion();
                    return;
                }
                if (startedAt == 0)
                {
                    var now = Stopwatch.GetTimestamp();
                    var age = nativeEventTime is { } eventTime ? unchecked((uint)Environment.TickCount - eventTime) : 0;
                    var ready = NativeWindowMotion.IsMinimizeVisualReady(identity, isolatedMinimize);
                    if (DockGenieHandoff.ShouldAbortMinimizeStart(isolatedMinimize, ready, age,
                        Stopwatch.GetElapsedTime(requestedAt, now).TotalMilliseconds))
                    {
                        DisposeDockMinimizeMotion();
                        return;
                    }
                    if (!ready) return;
                    startedAt = nativeAnimation ? now - (long)(age * (Stopwatch.Frequency / 1000d)) : now;
                    if (firstFramePresented) return;
                }
                if (!restoring && !NativeWindowMotion.IsMinimizeVisualReady(identity, isolatedMinimize))
                {
                    DisposeDockMinimizeMotion();
                    return;
                }
                var frameAt = Stopwatch.GetTimestamp();
                visibleElapsed = DockGenieHandoff.AdvanceVisibleTime(visibleElapsed,
                    Stopwatch.GetElapsedTime(lastMotionFrameAt == 0 ? startedAt : lastMotionFrameAt, frameAt).TotalMilliseconds);
                lastMotionFrameAt = frameAt;
                var elapsed = nativeAnimation && !restoring
                    ? Stopwatch.GetElapsedTime(startedAt, frameAt).TotalMilliseconds
                    : visibleElapsed;
                var progress = Math.Clamp(elapsed / WindowGenieMotion.DurationMs, 0, 1);
                var alpha = 1d;
                if (!restoring && !DockGenieHandoff.TryMinimizeFrame(elapsed, nativeAnimation, out progress, out alpha))
                {
                    if (progress >= 1) DisposeDockMinimizeMotion();
                    return;
                }
                var t = restoring ? DockGenieHandoff.RestorePhase(progress) : progress;
                if (!layer.PresentGenie(origin, target, frame.Frame, t, (byte)Math.Round(alpha * 255)))
                {
                    DisposeDockMinimizeMotion();
                    return;
                }
                if (!restoring && !nativeAnimation && !firstFramePresented)
                {
                    firstFramePresented = true;
                    startedAt = lastMotionFrameAt = Stopwatch.GetTimestamp();
                    visibleElapsed = 0;
                }

                if (restoring && progress >= 1)
                {
                    layer.RaiseAboveWindows();
                    landingInput = NativeWindowMotion.ReadInputTime();
                    restored = nativeAction is not null
                        ? nativeAction()
                        : NativeWindowMotion.TryQueueDockRestore(identity, out nativeAnimation);
                    if (restored)
                        landingAt = Stopwatch.GetTimestamp();
                    else DisposeDockMinimizeMotion();
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                Trace.WriteLine($"GlazeShell.Dock: window genie could not render. {exception.GetType().Name}");
                DisposeDockMinimizeMotion();
            }
        }
    }

    private static DockTransitionFrame? CaptureVisibleGenieFrame(PreviewWindowIdentity identity)
    {
        try
        {
            var frame = WindowPreviewFrame.CaptureForDockTransition(identity);
            return frame?.Frame.HasTransitionContent() == true ? frame : null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) { return null; }
    }

    private void DisposeDockMinimizeMotion()
    {
        if (_isolatedMinimizeCancellation is { } cancellation)
        {
            cancellation.Cancel();
            return;
        }

        _dockGenieFrames?.Stop();
        _dockGenieFrames = null;
        _dockGenieLayer?.Dispose();
        _dockGenieLayer = null;
        _dockGenieIdentity = default;
        _dockGenieTile = null;
        _dockGenieCompletion?.TrySetResult();
        _dockGenieCompletion = null;
        CompleteDockWindowMotion();
    }
}
