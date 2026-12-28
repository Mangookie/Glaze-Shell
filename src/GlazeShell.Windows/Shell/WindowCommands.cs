using System.Runtime.InteropServices;
using GlazeShell.Core.Models;
using GlazeShell.Windows.Win32;
using GlazeShell.Windows.WindowManagement;

namespace GlazeShell.Windows.Shell;

public sealed record WindowCommand(string Title, bool Enabled, bool Checked,
    IReadOnlyList<WindowCommand>? Children, Func<bool>? Invoke);

public static class WindowCommands
{
    private const uint ByPosition = 0x400, Separator = 0x800, Disabled = 3, Checked = 8;
    private const uint Command = 0x111, SystemCommand = 0x112;

    public static IReadOnlyList<WindowCommand> Read(WindowInfo window)
    {
        if (!NativeWindowEnumerator.TryParseId(window.Id, out var hwnd) || !Owned()) return [];
        var remaining = 180;
        var commands = Walk(GetSystemMenu(hwnd, false), SystemCommand, 0);
        commands.AddRange(Walk(GetMenu(hwnd), Command, 0));
        return commands;

        bool Owned() => User32.GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == window.ProcessId;

        List<WindowCommand> Walk(nint menu, uint message, int depth)
        {
            var result = new List<WindowCommand>();
            if (menu == 0 || depth >= 5) return result;
            var count = GetMenuItemCount(menu);
            var separate = false;
            for (int i = 0; i < count && remaining-- > 0; i++)
            {
                var position = i;
                var state = GetMenuState(menu, (uint)i, ByPosition);
                if (state == uint.MaxValue) continue;
                if ((state & Separator) != 0) { separate = result.Count > 0; continue; }
                var title = Label(menu, i);
                if (title.Length == 0) continue;
                var enabled = (state & Disabled) == 0;
                WindowCommand entry;
                if (GetSubMenu(menu, i) is var child && child != 0)
                {
                    var children = Walk(child, message, depth + 1);
                    if (children.Count == 0) continue;
                    entry = new(title, enabled, false, children, null);
                }
                else
                {
                    var id = GetMenuItemID(menu, i);
                    if (id == 0 || id > ushort.MaxValue || (message == SystemCommand && id >= 0xF000)) continue;
                    entry = new(title, enabled, (state & Checked) != 0, null, () =>
                        Owned() && GetMenuItemID(menu, position) == id &&
                        (GetMenuState(menu, (uint)position, ByPosition) & Disabled) == 0 &&
                        Label(menu, position) == title && User32.PostMessage(hwnd, message, (nint)id, 0));
                }
                if (separate) result.Add(new("", false, false, null, null));
                separate = false;
                result.Add(entry);
            }
            return result;
        }
    }

    internal static string Clean(string text) => text.Split('\t')[0].Replace("&&", "\0").Replace("&", "").Replace('\0', '&').Trim();

    private static string Label(nint menu, int position)
    {
        var buffer = new char[256];
        var length = GetMenuStringW(menu, (uint)position, buffer, buffer.Length, ByPosition);
        return length > 0 ? Clean(new string(buffer, 0, length)) : "";
    }

    [DllImport("user32.dll")] private static extern nint GetMenu(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetSystemMenu(nint hwnd, bool revert);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern nint GetSubMenu(nint menu, int position);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(nint menu, int position);
    [DllImport("user32.dll")] private static extern uint GetMenuState(nint menu, uint position, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetMenuStringW(nint menu, uint position, [Out] char[] buffer, int capacity, uint flags);
}
