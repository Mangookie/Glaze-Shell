using GlazeShell.Core.Workspaces;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Dispatching;
using Windows.System.Power;

namespace GlazeShell.App;

internal static class ShellActivity
{
    private sealed class Registration(ModuleLifetime module) : IDisposable
    {
        public void Dispose()
        {
            Modules.Remove(module);
            Essential.Remove(module);
            module.Dispose();
            if (Modules.Count == 0) Observer.Stop();
        }
    }

    private static readonly HashSet<ModuleLifetime> Modules = [];
    private static readonly HashSet<ModuleLifetime> Essential = [];
    private static readonly DispatcherTimer Observer = new() { Interval = TimeSpan.FromSeconds(1) };

    static ShellActivity() => Observer.Tick += (_, _) => Refresh();

    internal static IDisposable Track(Action start, Action stop, bool essential = false)
    {
        Refresh();
        var module = new ModuleLifetime(start, stop);
        module.Initialize();
        if (!_unavailable || essential) module.Start();
        if (essential) Essential.Add(module);
        Modules.Add(module);
        if (!Observer.IsEnabled) Observer.Start();
        return new Registration(module);
    }

    private static readonly Dictionary<object, IDisposable> Timers = new(ReferenceEqualityComparer.Instance);

    internal static void StartManaged(this DispatcherQueueTimer timer, bool essential = false)
    {
        if (Timers.ContainsKey(timer))
        {
            if (!_unavailable || essential) timer.Start();
            return;
        }
        Timers.Add(timer, Track(timer.Start, timer.Stop, essential));
        if (!timer.IsRepeating) timer.Tick += CompleteOnce;
    }

    private static void CompleteOnce(DispatcherQueueTimer timer, object args)
    {
        if (!timer.IsRunning) timer.StopManaged();
    }

    internal static void StopManaged(this DispatcherQueueTimer timer)
    {
        if (!timer.IsRepeating) timer.Tick -= CompleteOnce;
        if (Timers.Remove(timer, out var entry)) entry.Dispose();
        else timer.Stop();
    }

    internal static void StartManaged(this DispatcherTimer timer)
    {
        if (Timers.ContainsKey(timer))
        {
            if (!_unavailable) timer.Start();
            return;
        }
        Timers.Add(timer, Track(timer.Start, timer.Stop));
    }

    internal static void StopManaged(this DispatcherTimer timer)
    {
        if (Timers.Remove(timer, out var entry)) entry.Dispose();
        else timer.Stop();
    }

    internal static void Shutdown()
    {
        Observer.Stop();
        foreach (var timer in Timers.Keys.ToArray())
        {
            if (timer is DispatcherQueueTimer queue) queue.StopManaged();
            else ((DispatcherTimer)timer).StopManaged();
        }
        foreach (var module in Modules.ToArray()) module.Dispose();
        Modules.Clear();
        Essential.Clear();
    }

    private static long _refresh;
    private static bool _unavailable;
    private static int _minimum;
    internal static bool Presenting { get; private set; }
    internal static bool OnBattery { get; private set; }
    internal static bool Quiet { get; set; }
    internal static bool ReduceEffects { get; set; }
    internal static bool Presentation { get; private set; }
    internal static bool Saver { get; private set; }

    internal static bool Suspended
    {
        get { Refresh(); return _unavailable; }
    }

    internal static bool Pause(DispatcherTimer timer)
    {
        Refresh();
        if (!_unavailable) return false;
        if (timer.Interval.TotalMilliseconds < 1000) timer.Interval = TimeSpan.FromSeconds(1);
        return true;
    }

    internal static void Refresh()
    {
        if (Environment.TickCount64 < _refresh) return;
        _refresh = Environment.TickCount64 + 750;
        var state = WorkspaceWindows.Activity();
        if (_unavailable != state.Unavailable)
        {
            _unavailable = state.Unavailable;
            foreach (var module in Modules.ToArray())
            {
                if (Essential.Contains(module)) continue;
                if (_unavailable) module.Suspend();
                else if (module.State == ModuleState.Ready) module.Start();
                else module.Resume();
            }
        }
        Presentation = state.Busy;
        Presenting = state.Presenting;
        try
        {
            OnBattery = PowerManager.BatteryStatus == BatteryStatus.Discharging;
            Saver = PowerManager.EnergySaverStatus == EnergySaverStatus.On;
        }
        catch (System.Runtime.InteropServices.COMException) { Saver = false; }
        _minimum = state.Idle ? 350 : Presentation ? 200 : Saver || ReduceEffects ? 140 : 0;
    }

    internal static TimeSpan Delay(TimeSpan normal) =>
        normal.TotalMilliseconds < _minimum ? TimeSpan.FromMilliseconds(_minimum) : normal;
}
