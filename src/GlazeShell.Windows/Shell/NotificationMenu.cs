using GlazeShell.Windows.Win32;
using Interop.UIAutomationClient;

namespace GlazeShell.Windows.Shell;

public sealed record TrayEntry(string Caption, string RuntimeId);
public sealed record TrayResult(bool Opened, IReadOnlyList<TrayAction>? Actions = null);
public sealed record TrayAction(string Title, bool Enabled, bool? Check, bool Submenu, Func<Task>? Execute,
    IReadOnlyList<TrayAction>? Children = null, string Id = "");

public static class NotificationMenu
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly string[] Hosts = ["Shell_TrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];

    public static bool Matches(string? caption, string path, string? name)
    {
        if (string.IsNullOrWhiteSpace(caption)) return false;
        var title = caption.Split(['\r', '\n'], 2)[0].Trim();
        var counter = title.LastIndexOf(" (", StringComparison.Ordinal);
        if (counter > 0 && title.EndsWith(')') && counter + 3 < title.Length &&
            !title.AsSpan(counter + 2, title.Length - counter - 3).ContainsAnyExceptInRange('0', '9'))
            title = title[..counter];
        var exe = Path.GetFileNameWithoutExtension(path);
        var alias = exe.ToLowerInvariant() switch
        {
            "onedrive" => "OneDrive",
            "telegram" => "Telegram Desktop",
            "msedge" => "Microsoft Edge",
            "chrome" => "Google Chrome",
            _ => null
        };
        return new[] { exe, name, alias }.Any(value => !string.IsNullOrWhiteSpace(value) &&
            (title.Equals(value, StringComparison.OrdinalIgnoreCase) ||
             title.StartsWith(value + " — ", StringComparison.OrdinalIgnoreCase) ||
             title.StartsWith(value + " - ", StringComparison.OrdinalIgnoreCase) ||
             title.StartsWith(value + ": ", StringComparison.OrdinalIgnoreCase)));
    }

    private static IEnumerable<(TrayEntry Entry, IUIAutomationElement3 Button)> Enumerate(IUIAutomation automation)
    {
        var buttons = automation.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId,
            UIA_ControlTypeIds.UIA_ButtonControlTypeId);
        var icons = automation.CreatePropertyCondition(UIA_PropertyIds.UIA_AutomationIdPropertyId, "NotifyItemIcon");
        foreach (var cls in Hosts)
        {
            var hwnd = User32.FindWindow(cls, null);
            if (hwnd == 0) continue;
            var bridge = User32.FindWindowEx(hwnd, 0, "Windows.UI.Composition.DesktopWindowContentBridge", null);
            var host = bridge != 0 ? bridge : cls == "Shell_TrayWnd"
                ? User32.FindWindowEx(hwnd, 0, "TrayNotifyWnd", null) : hwnd;
            if (host == 0) continue;
            var root = automation.ElementFromHandle(host);
            var items = root.FindAll(TreeScope.TreeScope_Descendants, bridge != 0 ? icons : buttons);
            for (int i = 0, count = items.Length; i < count; i++)
            {
                if (items.GetElement(i) is not IUIAutomationElement3 item) continue;
                var caption = item.CurrentName?.Trim();
                if (string.IsNullOrEmpty(caption)) continue;
                yield return (new(caption, string.Join(".", item.GetRuntimeId())), item);
            }
        }
    }

    public static Task<TrayEntry[]> ListAsync() => Task.Run(() =>
    {
        try { return Enumerate(new CUIAutomation8()).Select(x => x.Entry).ToArray(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Array.Empty<TrayEntry>(); }
    });

    public static Task<TrayResult> OpenAsync(string? path, string? name, TrayEntry? icon = null, bool native = false) =>
        OpenCoreAsync(path, name, icon, null, native);

    private static async Task<TrayResult> OpenCoreAsync(string? path, string? name, TrayEntry? icon, TraySelection? selection, bool native = false)
    {
        if (!await Gate.WaitAsync(350).ConfigureAwait(false)) return new(false);
        try
        {
            return await Task.Run(() =>
            {
                var opened = false;
                try
                {
                    var automation = new CUIAutomation8();
                    var matches = Enumerate(automation).Where(x => icon is not null ? x.Entry == icon :
                        path is not null && Matches(x.Entry.Caption, path, name)).Take(2).ToArray();
                    if (matches.Length != 1) return new TrayResult(false);
                    var (entry, button) = matches[0];
                    var previous = TraySnapshot.VisibleWindows();
                    button.ShowContextMenu();
                    opened = true;
                    if (native || path is null) return new TrayResult(true);
                    var snapshot = TraySnapshot.Read(automation, previous, path);
                    if (snapshot is null) return new TrayResult(true);
                    if (selection is not null)
                    {
                        snapshot.Execute(selection);
                        return new TrayResult(true);
                    }
                    var actions = snapshot.Actions(choice => OpenCoreAsync(path, name, entry, choice));
                    if (!snapshot.Dismiss(button)) return new TrayResult(true);
                    return new TrayResult(true, actions);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { return new TrayResult(opened); }
            }).ConfigureAwait(false);
        }
        finally { Gate.Release(); }
    }
}
