using System.Runtime.InteropServices;

namespace GlazeShell.Windows.SystemStatus;

public static class NotificationPreferences
{
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool ReadTimeout(uint action, uint parameter, out uint value, uint flags);

    public static bool CanShow() => SHQueryUserNotificationState(out var state) == 0 && state == 5;

    public static TimeSpan Duration =>
        TimeSpan.FromSeconds(ReadTimeout(0x2016, 0, out var seconds, 0) ? Math.Clamp(seconds, 5u, 86400u) : 5);
}
