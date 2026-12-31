using GlazeShell.Windows.Shell;

namespace GlazeShell.Windows.FileSystem;

public sealed class ExplorerJournal
{
    private sealed record Step(string? From, string To, DateTime Created, DateTime Modified, long Size)
    {
        public Dictionary<string, Step>? Contents { get; init; }
    }
    private readonly List<Step> _steps = [];

    public string? UndoName => _steps.Count == 0 ? null : Path.GetFileName(_steps[^1].To);

    public static string Child(string directory, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Path.IsPathFullyQualified(directory) || name is "." or ".." || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Введите имя без пути и специальных символов.", nameof(name));
        return Path.Combine(directory, name);
    }

    private static Step Inspect(string? from, string path)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Операции со ссылками недоступны.");
        return new(from, path, File.GetCreationTimeUtc(path), File.GetLastWriteTimeUtc(path),
            attributes.HasFlag(FileAttributes.Directory) ? -1 : new FileInfo(path).Length);
    }

    public void Transfer(string source, string destination, bool copy)
    {
        if (!Path.IsPathFullyQualified(source) || !Path.IsPathFullyQualified(destination))
            throw new ArgumentException("Укажите полный путь.");
        var before = Inspect(null, source);
        if (copy && before.Size < 0)
        {
            CopyDirectory(Path.GetFullPath(source), Path.GetFullPath(destination));
            return;
        }
        if (copy) File.Copy(source, destination, false);
        else if (before.Size < 0) Directory.Move(source, destination);
        else File.Move(source, destination, false);
        Remember(Inspect(copy ? null : source, destination));
    }

    private static Dictionary<string, Step> Snapshot(string root)
    {
        Dictionary<string, Step> contents = new(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                if (contents.Count >= 50000) throw new IOException("Слишком много объектов для журнала операций.");
                var item = Inspect(null, path);
                var relative = Path.GetRelativePath(root, path);
                contents.Add(relative, item with { To = relative });
                if (item.Size < 0) pending.Push(path);
            }
        }
        return contents;
    }

    private void CopyDirectory(string source, string destination)
    {
        var relative = Path.GetRelativePath(source, destination);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal))
            throw new IOException("Нельзя копировать папку внутрь себя.");
        if (Path.Exists(destination)) throw new IOException("Имя уже занято.");
        var items = Snapshot(source);
        var parent = Path.GetDirectoryName(destination) ?? throw new IOException("Недоступен путь назначения.");
        var staging = Child(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var (name, entry) in items)
            {
                var from = Path.Combine(source, name);
                var to = Path.Combine(staging, name);
                if (Inspect(null, from) with { To = name } != entry) throw new IOException("Исходные данные изменились.");
                if (entry.Size < 0) Directory.CreateDirectory(to);
                else File.Copy(from, to, false);
            }
            var snapshot = Snapshot(staging);
            Directory.Move(staging, destination);
            Remember(Inspect(null, destination) with { Contents = snapshot });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, false); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    throw new IOException($"Копирование прервано. Проверьте неполную копию в {staging}", ex);
                }
            }
            throw;
        }
    }

    public void CreateFolder(string directory, string name)
    {
        var path = Child(directory, name);
        if (Path.Exists(path)) throw new IOException("Имя уже занято.");
        var temp = Child(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try { Directory.Move(temp, path); }
        catch (IOException)
        {
            Directory.Delete(temp, false);
            throw;
        }
        Remember(Inspect(null, path));
    }

    private void Remember(Step step)
    {
        if (_steps.Count >= 30) _steps.RemoveAt(0);
        _steps.Add(step);
    }

    public void Undo(nint owner)
    {
        if (_steps.Count == 0) return;
        var step = _steps[^1];
        if (Inspect(step.From, step.To) != (step with { Contents = null }))
            throw new IOException("Объект изменился. Отмена остановлена.");
        if (step.From is not null)
        {
            if (step.Size < 0) Directory.Move(step.To, step.From);
            else File.Move(step.To, step.From, false);
        }
        else if (step.Contents is { } expected)
        {
            var current = Snapshot(step.To);
            if (expected.Count != current.Count || expected.Any(pair => !current.TryGetValue(pair.Key, out var item) || item != pair.Value))
                throw new IOException("Содержимое папки изменилось. Отмена остановлена.");
            if (!ShellRecycleBin.TryMove(owner, [step.To])) return;
        }
        else if (step.Size < 0) Directory.Delete(step.To, false);
        else if (!ShellRecycleBin.TryMove(owner, [step.To])) return;
        _steps.RemoveAt(_steps.Count - 1);
    }
}
