using System.Runtime.InteropServices;
using GlazeShell.Core.Models;
using GlazeShell.Windows.DisplayManagement;
using GlazeShell.Windows.Win32;

namespace GlazeShell.Windows.WindowManagement;

public sealed record SavedPlacement(string Application, string Display, int Left, int Top, int Width, int Height);

public static class WorkspaceWindows
{
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool CloseDesktop(nint desktop);

    public static (bool Idle, bool Busy, bool Unavailable, bool Presenting) Activity()
    {
        var idle = User32.ReadLastInputStamp() is { } stamp && unchecked((uint)Environment.TickCount - stamp) > 30000;
        _ = SHQueryUserNotificationState(out var state);
        var input = OpenInputDesktop(0, false, 1);
        if (input != 0) _ = CloseDesktop(input);
        return (idle, state is 3 or 4 or 7, state == 1 || input == 0, state == 4);
    }

    private static IEnumerable<(WindowInfo Window, nint Handle, MonitorInfo Display, PixelRect Rect)> Candidates()
    {
        foreach (var window in NativeWindowEnumerator.Enumerate())
        {
            if (window.ProcessId == Environment.ProcessId || string.IsNullOrEmpty(window.ExecutablePath) ||
                !NativeWindowEnumerator.TryParseId(window.Id, out var hwnd) || User32.IsIconic(hwnd) || User32.IsZoomed(hwnd) ||
                !OverlayWindow.TryGetWindowBounds(hwnd, out var rect) ||
                NativeMonitorEnumerator.GetMonitorForWindow(window.Id) is not { } display) continue;
            yield return (window, hwnd, display, rect);
        }
    }

    public static SavedPlacement[] Capture() => Candidates().Take(100).Select(item =>
        new SavedPlacement(item.Window.ExecutablePath!, item.Display.DeviceName,
            item.Rect.X - item.Display.Bounds.X, item.Rect.Y - item.Display.Bounds.Y,
            item.Rect.Width, item.Rect.Height)).ToArray();

    public static int Restore(IEnumerable<SavedPlacement> placements)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var available = Candidates().ToList();
        var monitors = NativeMonitorEnumerator.Enumerate();
        var count = 0;
        foreach (var saved in placements.Take(100))
        {
            if (saved is null) continue;
            var index = available.FindIndex(item => string.Equals(item.Window.ExecutablePath, saved.Application, StringComparison.OrdinalIgnoreCase));
            if (index < 0) continue;
            var match = available[index];
            available.RemoveAt(index);
            var target = monitors.FirstOrDefault(m => m.DeviceName == saved.Display) ?? match.Display;
            if (Move(match.Window, target, saved)) count++;
        }
        return count;
    }

    public static bool NextDisplay(WindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var monitors = NativeMonitorEnumerator.Enumerate().ToList();
        var index = monitors.FindIndex(m => m.Id == window.MonitorId);
        if (monitors.Count < 2 || !NativeWindowEnumerator.TryParseId(window.Id, out var hwnd) ||
            !OverlayWindow.TryGetWindowBounds(hwnd, out var rect)) return false;
        return Move(window, monitors[(index + 1) % monitors.Count], new("", "", 40, 40, rect.Width, rect.Height));
    }

    private static bool Move(WindowInfo window, MonitorInfo display, SavedPlacement saved)
    {
        if (!NativeWindowEnumerator.TryParseId(window.Id, out var hwnd) ||
            User32.GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid != window.ProcessId ||
            User32.IsIconic(hwnd) || User32.IsZoomed(hwnd)) return false;
        var area = display.WorkingArea ?? display.Bounds;
        var width = Math.Clamp(saved.Width, 1, area.Width);
        var height = Math.Clamp(saved.Height, 1, area.Height);
        var x = Math.Clamp(display.Bounds.X + saved.Left, area.X, area.X + area.Width - width);
        var y = Math.Clamp(display.Bounds.Y + saved.Top, area.Y, area.Y + area.Height - height);
        return User32.SetWindowPos(hwnd, 0, x, y, width, height, 0x4014);
    }
}
