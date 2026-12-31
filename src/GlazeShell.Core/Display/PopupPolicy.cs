namespace GlazeShell.Core.Display;

public static class PopupPolicy
{
    public static bool CanDismiss(long elapsed, bool dragging, bool blocked) =>
        elapsed > 800 && !dragging && !blocked;

    public static bool CanReturnFocus(bool requested, bool immediate, bool active) =>
        requested && !immediate && active;
}
