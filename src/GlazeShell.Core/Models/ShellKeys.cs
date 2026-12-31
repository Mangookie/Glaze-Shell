namespace GlazeShell.Core.Models;

public sealed record ShellKeys(string Menu = "Ctrl+Alt+G", string Desktop = "Ctrl+Alt+D", string Overview = "Ctrl+Alt+O",
    string Explorer = "Off",
    string Settings = "Off",
    string Tasks = "Off",
    string Shelf = "Off",
    string Audio = "Off",
    string Network = "Off",
    string Bluetooth = "Off",
    string Clock = "Off",
    string Calendar = "Off",
    string Quick = "Off",
    string Controls = "Off")
{
    public static bool Valid(string? key) => key == "Off" ||
        (key is { Length: > 1 } && key[..^1] is "Ctrl+Alt+" or "Ctrl+Shift+" or "Alt+Shift+" &&
            (char.IsAsciiLetterUpper(key[^1]) || char.IsAsciiDigit(key[^1])));

    public string[] Bindings() => [Menu, Desktop, Overview, Explorer, Settings, Tasks, Shelf, Audio, Network, Bluetooth, Clock, Calendar, Quick, Controls];

    public bool IsValid()
    {
        var all = Bindings();
        return all.All(Valid) && !all.Where(k => k != "Off").GroupBy(k => k).Any(group => group.Count() > 1);
    }
}
