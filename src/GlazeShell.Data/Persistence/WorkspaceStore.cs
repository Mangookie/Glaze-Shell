namespace GlazeShell.Data.Persistence;

public sealed class WorkspaceStore(string directory)
{
    private const int MaxBytes = 1024 * 1024;
    private const string Name = "spaces.json";
    private readonly UserDataDirectory _directory = new(directory);

    public string? Read()
    {
        var document = _directory.ReadDocument(Name, MaxBytes);
        if (document.Status == DocumentReadStatus.Missing) return null;
        return document.Content ?? throw new InvalidDataException();
    }

    public void Save(string json) => _directory.WriteDocument(Name, json, MaxBytes);
}
