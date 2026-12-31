using GlazeShell.Core.Display;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GlazeShell.App;

internal static class PopupInteraction
{
    internal static bool Escape(KeyRoutedEventArgs args, bool blocked = false)
    {
        if (args.Handled || args.Key != VirtualKey.Escape || blocked) return false;
        args.Handled = true;
        return true;
    }

    internal static nint ReturnTarget(nint panel, nint previous, bool requested, bool immediate) =>
        PopupPolicy.CanReturnFocus(requested, immediate, OverlayWindow.IsActiveWindow(panel)) ? previous : 0;

    internal static bool LostFocus(nint panel, long shown, bool blocked = false)
    {
        if (!PopupPolicy.CanDismiss(Environment.TickCount64 - shown,
            OverlayWindow.IsLeftButtonDown() || OverlayWindow.IsRightButtonDown() || DesktopFileDrag.IsActive,
            blocked || ShellActivity.Suspended)) return false;
        return OverlayWindow.TryGetForegroundWindow(out var window, out var process) &&
            window != panel && process != (uint)Environment.ProcessId;
    }
}
