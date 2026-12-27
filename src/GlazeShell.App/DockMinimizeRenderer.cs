using System.Diagnostics;
using System.Drawing;
using GlazeShell.Core.Display;
using GlazeShell.Windows.Switching;
using GlazeShell.Windows.WindowManagement;
using Windows.System;

namespace GlazeShell.App;

internal sealed class DockMinimizeRenderer
{
    private readonly DispatcherQueueController _controller = DispatcherQueueController.CreateOnDedicatedThread();

    internal readonly record struct Result(bool Requested, int Frames, double RequestMs, double ReadyMs,
        double FirstMovingFrameMs, double MaximumMovingGapMs);

    internal Task<Result> PlayAsync(PreviewWindowIdentity identity, DockTransitionFrame frame,
        DockTransitionFrame fallback, PointF target, bool usesSnapshot, Func<bool> requestMinimize,
        CancellationToken cancellation)
    {
        var completion = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var submittedAt = Stopwatch.GetTimestamp();
        if (!_controller.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, Start))
            completion.TrySetResult(default);
        return completion.Task;

        void Start()
        {
            if (cancellation.IsCancellationRequested)
            {
                completion.TrySetResult(default);
                return;
            }

            var layer = new LayeredDockArtwork(0, clickThrough: true);
            DispatcherQueueTimer? timer = null;
            global::Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object>? tick = null;
            var bounds = frame.Bounds;
            var origin = new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var requested = false;
            var finished = false;
            var requestedAt = 0L;
            var previousFrameAt = 0L;
            var readyAt = 0L;
            var firstMovingFrameAt = 0L;
            var previousPresentAt = 0L;
            var movingFrames = 0;
            var visibleElapsed = 0d;
            var maximumMovingGap = 0d;

            void Finish()
            {
                if (finished) return;
                finished = true;
                try
                {
                    if (timer is not null)
                    {
                        timer.Stop();
                        if (tick is not null) timer.Tick -= tick;
                    }
                    layer.Dispose();
                }
                finally
                {
                    completion.TrySetResult(new Result(requested, movingFrames,
                        requestedAt == 0 ? 0 : Stopwatch.GetElapsedTime(submittedAt, requestedAt).TotalMilliseconds,
                        readyAt == 0 ? 0 : Stopwatch.GetElapsedTime(requestedAt, readyAt).TotalMilliseconds,
                        firstMovingFrameAt == 0 ? 0 : Stopwatch.GetElapsedTime(submittedAt, firstMovingFrameAt).TotalMilliseconds,
                        maximumMovingGap));
                }
            }

            void Render()
            {
                if (finished) return;
                var frameStarted = Stopwatch.GetTimestamp();
                try
                {
                    if (!identity.Exists)
                    {
                        Finish();
                        return;
                    }
                    if (cancellation.IsCancellationRequested)
                    {
                        layer.Hide();
                        if (!requested || NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: false) ||
                            Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds >= 500)
                            Finish();
                        return;
                    }

                    if (usesSnapshot && !identity.AllowsSnapshot)
                    {
                        layer.Hide();
                        frame = fallback;
                        usesSnapshot = false;
                    }

                    var now = Stopwatch.GetTimestamp();
                    var ready = NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: true);
                    if (readyAt == 0)
                    {
                        if (DockGenieHandoff.ShouldAbortMinimizeStart(true, ready, 0,
                            Stopwatch.GetElapsedTime(requestedAt, now).TotalMilliseconds))
                        {
                            Finish();
                            return;
                        }
                        if (!ready) return;
                        readyAt = now;
                        previousFrameAt = now;
                        visibleElapsed = 14;

                    }
                    else
                    {
                        if (!ready)
                        {
                            Finish();
                            return;
                        }
                        visibleElapsed = DockGenieHandoff.AdvanceVisibleTime(visibleElapsed,
                            Stopwatch.GetElapsedTime(previousFrameAt, now).TotalMilliseconds);
                        previousFrameAt = now;
                    }

                    if (Stopwatch.GetElapsedTime(requestedAt, now).TotalMilliseconds > 1100 ||
                        !DockGenieHandoff.TryMinimizeFrame(visibleElapsed, nativeAnimation: false, out var progress, out var opacity))
                    {
                        Finish();
                        return;
                    }

                    if (!layer.PresentGenie(origin, target, frame.Frame, progress, (byte)Math.Round(opacity * 255)))
                    {
                        Finish();
                        return;
                    }

                    var presentedAt = Stopwatch.GetTimestamp();
                    if (firstMovingFrameAt == 0) firstMovingFrameAt = presentedAt;
                    else maximumMovingGap = Math.Max(maximumMovingGap,
                        Stopwatch.GetElapsedTime(previousPresentAt, presentedAt).TotalMilliseconds);
                    previousPresentAt = presentedAt;
                    movingFrames++;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
                {
                    Trace.WriteLine($"GlazeShell.Dock: isolated minimize frame failed. {exception.GetType().Name}");
                    Finish();
                }
                finally
                {
                    if (!finished && timer is not null)
                    {
                        var interval = readyAt == 0 ? 8 : 14;
                        var remaining = interval - Stopwatch.GetElapsedTime(frameStarted).TotalMilliseconds;
                        if (remaining <= 0)
                        {
                            if (!_controller.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, Render))
                                Finish();
                        }
                        else
                        {
                            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, remaining));
                            timer.Start();
                        }
                    }
                }
            }

            try
            {
                if (usesSnapshot && identity.AllowsSnapshot)
                {
                    if (!layer.PresentGenie(origin, target, frame.Frame, 0))
                    {
                        Finish();
                        return;
                    }
                }
                else
                {
                    frame = fallback;
                    usesSnapshot = false;
                    if (!layer.PrepareGenie(bounds))
                    {
                        Finish();
                        return;
                    }
                }

                if (cancellation.IsCancellationRequested || !identity.Exists || !requestMinimize())
                {
                    Finish();
                    return;
                }
                requested = true;
                requestedAt = Stopwatch.GetTimestamp();

                timer = _controller.DispatcherQueue.CreateTimer();
                timer.IsRepeating = false;
                tick = (_, _) => Render();
                timer.Tick += tick;
                Render();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                Trace.WriteLine($"GlazeShell.Dock: isolated minimize failed. {exception.GetType().Name}");
                Finish();
            }
        }
    }

    internal async Task ShutdownAsync(Task? motion)
    {
        try
        {
            if (motion is not null) await motion.ConfigureAwait(false);
            await _controller.ShutdownQueueAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.WriteLine($"GlazeShell.Dock: minimize renderer shutdown failed. {exception.GetType().Name}");
        }
    }
}