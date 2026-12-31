namespace GlazeShell.Core.Display;

public static class PanelDisplays
{
    public static string[] Additional(IReadOnlyList<string> connected, string? primary, string? target, IReadOnlyList<string> selected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        ArgumentNullException.ThrowIfNull(selected);
        var comparer = StringComparer.OrdinalIgnoreCase;
        var main = target is not null && connected.Contains(target, comparer) ? target : primary;
        return connected.Intersect(selected, comparer).Where(device => !comparer.Equals(device, main)).ToArray();
    }
}
