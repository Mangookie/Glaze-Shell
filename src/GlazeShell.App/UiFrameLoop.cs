using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace GlazeShell.App;

internal sealed class UiFrameLoop
{
    private readonly Action _update;
    private readonly DispatcherQueueTimer _fallback;
    private readonly int _minimumFrameIntervalMs;
    private long _lastFrame;
    private IDisposable? _activity;

    internal UiFrameLoop(DispatcherQueue dispatcher, Action update, int fallbackIntervalMs = 32, int minimumFrameIntervalMs = 3)
    {
        _update = update;
        _minimumFrameIntervalMs = minimumFrameIntervalMs;
        _fallback = dispatcher.CreateTimer();
        _fallback.Interval = TimeSpan.FromMilliseconds(fallbackIntervalMs);
        _fallback.Tick += (_, _) =>
        {
            if (IsRunning && Stopwatch.GetElapsedTime(_lastFrame).TotalMilliseconds >= fallbackIntervalMs * .875) Update();
        };
    }

    internal bool IsRunning { get; private set; }

    internal void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        _activity = ShellActivity.Track(Resume, Suspend);
    }

    private void Resume()
    {
        _lastFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
        _fallback.Start();
    }

    internal void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _activity?.Dispose();
        _activity = null;
    }

    private void Suspend()
    {
        _fallback.Stop();
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object args)
    {
        if (IsRunning && Stopwatch.GetElapsedTime(_lastFrame).TotalMilliseconds >= _minimumFrameIntervalMs) Update();
    }

    private void Update()
    {
        _lastFrame = Stopwatch.GetTimestamp();
        _update();
    }

    internal static double Progress(long start, double duration) =>
        Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / duration, 0, 1);

    internal static double Ease(double progress) =>
        progress * progress * progress * (progress * (6 * progress - 15) + 10);
}
