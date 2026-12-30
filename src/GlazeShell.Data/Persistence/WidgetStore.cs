using System.Text.Json;
using GlazeShell.Core.Models;

namespace GlazeShell.Data.Persistence;

public sealed class WidgetStore(string directory)
{
    private readonly string _path = Path.Combine(directory, "widgets.json");

    public DesktopWidget[] Load()
    {
        if (!File.Exists(_path)) return [];
        using var stream = File.OpenRead(_path);
        return (JsonSerializer.Deserialize<DesktopWidget[]>(stream) ?? [])
            .Where(w => w is not null && Enum.IsDefined(w.Kind) && Enum.IsDefined(w.Finish))
            .Select(w => w.Fit(int.MaxValue, int.MaxValue)).ToArray();
    }

    public void Save(IEnumerable<DesktopWidget> widgets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, widgets);
        File.Move(temp, _path, true);
    }
}
