using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml;
using Windows.System.Power;

namespace GlazeShell.App;

internal static class ShellActivity
{
    private static long _refresh;
    private static bool _unavailable;
    private static int _minimum;
    internal static bool Presentation { get; private set; }
    internal static bool Saver { get; private set; }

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
        _unavailable = state.Unavailable;
        Presentation = state.Busy;
        try { Saver = PowerManager.EnergySaverStatus == EnergySaverStatus.On; }
        catch (System.Runtime.InteropServices.COMException) { Saver = false; }
        _minimum = state.Idle ? 350 : Presentation ? 200 : Saver ? 140 : 0;
    }

    internal static TimeSpan Delay(TimeSpan normal) =>
        normal.TotalMilliseconds < _minimum ? TimeSpan.FromMilliseconds(_minimum) : normal;
}
