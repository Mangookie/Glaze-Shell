namespace GlazeShell.Core.Display;

public sealed class DockNativeMinimizeGate
{
    private const int DockRequestLifetimeMs = 400;
    private const int DuplicateLifetimeMs = 180;
    private readonly Dictionary<(string Id, int ProcessId), uint> _recent = [];
    private (string Id, int ProcessId, uint At)? _dockRequest;

    public void MarkDockRequest(string id, int processId, uint now) =>
        _dockRequest = (id, processId, now);

    public void CancelDockRequest(string id, int processId)
    {
        if (_dockRequest is { } own && own.Id == id && own.ProcessId == processId)
            _dockRequest = null;
    }

    public void MarkRestored(string id, int processId)
    {
        _recent.Remove((id, processId));
        CancelDockRequest(id, processId);
    }

    public bool WasMinimizedNear(string id, int processId, uint eventTime) =>
        (_dockRequest is { } own && own.Id == id && own.ProcessId == processId &&
         Near(eventTime, own.At, DockRequestLifetimeMs)) ||
        (_recent.TryGetValue((id, processId), out var at) && Near(eventTime, at, DuplicateLifetimeMs));

    private static bool Near(uint first, uint second, int interval) =>
        unchecked(first - second) <= interval || unchecked(second - first) <= interval;

    public bool TryAccept(string id, int processId, uint eventTime, uint now)
    {
        if (MillisecondsRemaining(eventTime, now) <= 0) return false;
        foreach (var old in _recent.Where(entry => unchecked(now - entry.Value) > DuplicateLifetimeMs).ToArray())
            _recent.Remove(old.Key);
        var key = (id, processId);
        if (_recent.TryGetValue(key, out var previous) && Near(eventTime, previous, DuplicateLifetimeMs))
            return false;
        _recent[key] = eventTime;

        if (_dockRequest is { } own && own.Id == id && own.ProcessId == processId &&
            unchecked(eventTime - own.At) <= DockRequestLifetimeMs)
        {
            _dockRequest = null;
            return false;
        }
        return true;
    }

    public static int MillisecondsRemaining(uint eventTime, uint now)
    {
        var age = unchecked(now - eventTime);
        return age >= DockGenieHandoff.MaximumNativeMinimizeStartAgeMs
            ? 0
            : DockGenieHandoff.MaximumNativeMinimizeStartAgeMs - (int)age;
    }
}
