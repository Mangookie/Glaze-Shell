using System.Collections.ObjectModel;

namespace GlazeShell.App;

internal static class ClockAlerts
{
    internal static ObservableCollection<string> History { get; } = [];
    internal static event Action? Changed;
    internal static bool Quiet { get; set; }
    internal static int NewCount { get; private set; }

    internal static void Add(string title)
    {
        if (History.Count >= 30) History.RemoveAt(History.Count - 1);
        History.Insert(0, $"{DateTime.Now:HH:mm}   {title}");
        NewCount = Math.Min(NewCount + 1, History.Count);
        Changed?.Invoke();
    }

    internal static void Read()
    {
        NewCount = 0;
        Changed?.Invoke();
    }
}
