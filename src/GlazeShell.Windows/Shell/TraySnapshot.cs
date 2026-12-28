using System.Runtime.InteropServices;
using GlazeShell.Windows.Win32;
using GlazeShell.Windows.WindowManagement;
using Interop.UIAutomationClient;

namespace GlazeShell.Windows.Shell;

internal sealed record TrayRow(string Text, bool Enabled, bool? Check, bool Submenu, string Id = "");
internal sealed record TraySelection(uint Process, TrayRow[] Rows, int Index, TraySelection? Parent = null);

internal sealed class TraySnapshot(IUIAutomation automation, nint hwnd, uint process, TrayRow[] rows,
    IUIAutomationElement[] elements, bool oneDrive, int offset)
{
    internal static HashSet<nint> VisibleWindows()
    {
        var visible = new HashSet<nint>();
        User32.EnumWindows((window, _) =>
        {
            if (User32.IsWindowVisible(window)) visible.Add(window);
            return true;
        }, 0);
        return visible;
    }

    private static IUIAutomationElement? ById(IUIAutomation u, IUIAutomationElement root, string id) =>
        root.FindFirst(TreeScope.TreeScope_Descendants,
            u.CreatePropertyCondition(UIA_PropertyIds.UIA_AutomationIdPropertyId, id));

    internal static TraySnapshot? Read(IUIAutomation automation, HashSet<nint> previous, string path)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Thread.Sleep(45);
            foreach (var window in VisibleWindows())
            {
                if (previous.Contains(window)) continue;
                var panel = Path.GetFileName(path).Equals("OneDrive.exe", StringComparison.OrdinalIgnoreCase) &&
                    User32.GetWindowClassName(window) == "OneDriveReactNativeWin32WindowClass";
                if (!panel && (User32.GetWindowLongPtr(window, User32.GwlStyle).ToInt64() & 0x80000000L) == 0) continue;
                if (NativeWindowEnumerator.Read(window, true) is not { } info ||
                    !path.Equals(info.ExecutablePath, StringComparison.OrdinalIgnoreCase)) continue;
                var root = automation.ElementFromHandle(window);
                if (panel && (ById(automation, root, "statusText") is null || ById(automation, root, "settings") is null)) continue;
                if (Capture(automation, window, (uint)info.ProcessId, panel, 0) is { } snapshot) return snapshot;
            }
        }
        return null;
    }

    private static TraySnapshot? Capture(IUIAutomation u, nint window, uint pid, bool panel, int start)
    {
        var condition = u.CreateOrCondition(
            u.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_MenuItemControlTypeId),
            u.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_SeparatorControlTypeId));
        var root = u.ElementFromHandle(window);
        var menu = root.FindAll(TreeScope.TreeScope_Descendants, condition);
        var count = menu.Length - start;
        if (count is < 1 or > 120) return null;
        var nodes = new IUIAutomationElement[count];
        var entries = new TrayRow[count];
        for (var i = 0; i < count; i++)
        {
            var item = nodes[i] = menu.GetElement(i + start);
            if (item.CurrentControlType == UIA_ControlTypeIds.UIA_SeparatorControlTypeId)
            {
                entries[i] = new("", false, null, false);
                continue;
            }
            var text = item.CurrentName;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var id = item.CurrentAutomationId ?? "";
            var enabled = item.CurrentIsEnabled != 0;
            var expand = panel ? id == "pauseSubMenu" :
                item.GetCurrentPropertyValue(UIA_PropertyIds.UIA_IsExpandCollapsePatternAvailablePropertyId) is true;
            if (panel && (id.Length == 0 || item.CurrentIsOffscreen != 0)) return null;
            if (!panel && enabled && !expand && item.GetCurrentPropertyValue(UIA_PropertyIds.UIA_IsInvokePatternAvailablePropertyId) is not true)
                return null;
            bool? check = item.GetCurrentPropertyValue(UIA_PropertyIds.UIA_IsTogglePatternAvailablePropertyId) is true
                ? ((IUIAutomationTogglePattern)item.GetCurrentPattern(UIA_PatternIds.UIA_TogglePatternId)).CurrentToggleState == ToggleState.ToggleState_On
                : null;
            entries[i] = new(text, enabled, check, expand, id);
        }
        if (!entries.Any(r => r.Enabled)) return null;
        return new(u, window, pid, entries, nodes, panel, start);
    }

    internal bool Dismiss(IUIAutomationElement3 button)
    {
        if (!Current()) return false;
        if (oneDrive) button.ShowContextMenu();
        else if (User32.GetWindowClassName(hwnd) == "#32768")
        {
            var thread = User32.GetWindowThreadProcessId(hwnd, out _);
            var gui = new User32.GuiThreadInfo { Size = (uint)Marshal.SizeOf<User32.GuiThreadInfo>() };
            if (thread == 0 || !User32.GetGUIThreadInfo(thread, ref gui) || gui.MenuOwner == 0 ||
                User32.GetWindowThreadProcessId(gui.MenuOwner, out _) != thread ||
                !User32.PostMessage(gui.MenuOwner, 0x001F, 0, 0)) return false;
        }
        else Escape(hwnd);
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(20);
            if (!Current()) return true;
        }
        return false;
    }

    private static void Escape(nint window)
    {
        User32.PostMessage(window, 0x100, 27, 0x10001);
        User32.PostMessage(window, 0x101, 27, unchecked((nint)0xC0010001L));
    }

    private bool Current() => User32.IsWindowVisible(hwnd) &&
        User32.GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == process;

    private bool ActivatePanelItem(IUIAutomationElement item, TrayRow row)
    {
        item.SetFocus();
        Thread.Sleep(100);
        var focus = automation.GetFocusedElement();
        if (!Current() || focus.CurrentProcessId != process || focus.CurrentAutomationId != row.Id ||
            focus.CurrentName != row.Text || focus.CurrentIsEnabled == 0) return false;
        var gui = new User32.GuiThreadInfo { Size = (uint)Marshal.SizeOf<User32.GuiThreadInfo>() };
        var thread = User32.GetWindowThreadProcessId(hwnd, out _);
        if (!User32.GetGUIThreadInfo(thread, ref gui) || gui.Focus == 0 ||
            User32.GetAncestor(gui.Focus, 2) != hwnd || User32.GetForegroundWindow() != hwnd) return false;
        return User32.PostMessage(gui.Focus, 0x100, 13, 0x1C0001) &&
               User32.PostMessage(gui.Focus, 0x101, 13, unchecked((nint)0xC01C0001L));
    }

    private TraySnapshot? Expand(int index)
    {
        if (!Current() || !rows[index].Submenu || !rows[index].Enabled) return null;
        var item = elements[index];
        if (item.CurrentName != rows[index].Text || item.CurrentIsEnabled == 0) return null;
        var before = VisibleWindows();
        if (oneDrive)
        {
            if (!ActivatePanelItem(item, rows[index])) return null;
        }
        else ((IUIAutomationExpandCollapsePattern)item.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId)).Expand();
        for (var i = 0; i < 6; i++)
        {
            Thread.Sleep(65);
            if (!Current()) return null;
            foreach (var window in VisibleWindows())
            {
                if (before.Contains(window) || User32.GetWindowThreadProcessId(window, out var pid) == 0 || pid != process ||
                    (User32.GetWindowLongPtr(window, User32.GwlStyle).ToInt64() & 0x80000000L) == 0) continue;
                if (Capture(automation, window, process, false, 0) is { } nested) return nested;
            }
            if (Capture(automation, hwnd, process, oneDrive, offset + rows.Length) is { } appended) return appended;
        }
        return null;
    }

    internal TrayAction[] Actions(Func<TraySelection, Task> choose, TraySelection? parent = null, int depth = 0, long deadline = 0)
    {
        if (depth == 0) deadline = Environment.TickCount64 + 1500;
        var result = new List<TrayAction>();
        if (oneDrive && depth == 0)
        {
            var root = automation.ElementFromHandle(hwnd);
            foreach (var id in PanelLabels)
            {
                if (ById(automation, root, id)?.CurrentName is { Length: > 0 } label)
                    result.Add(new(label, false, null, false, null, Id: id));
            }
            var history = Activity(root);
            if (history.Length > 0) result.Add(new("Последние действия", true, null, true, null, history, "history"));
            if (result.Count > 0) result.Add(new("", false, null, false, null));
        }
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var selection = new TraySelection(process, rows, i, parent);
            TrayAction[]? children = null;
            if (row.Enabled && row.Submenu && depth < 4 && Environment.TickCount64 < deadline)
            {
                var child = Expand(i);
                if (child is not null)
                    children = child.Actions(choose, selection, depth + 1, deadline);
                if (!oneDrive)
                {
                    var pattern = (IUIAutomationExpandCollapsePattern)elements[i].GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId);
                    if (pattern.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded)
                        pattern.Collapse();
                    Thread.Sleep(50);
                }
            }
            result.Add(new(row.Text, row.Enabled, row.Check, row.Submenu, row.Enabled ? () => choose(selection) : null, children, oneDrive ? row.Id : ""));
        }
        return result.ToArray();
    }

    private static readonly string[] PanelLabels = ["headerText", "statusText"];

    private TrayAction[] Activity(IUIAutomationElement root)
    {
        var text = root.FindAll(TreeScope.TreeScope_Descendants, automation.CreatePropertyCondition(
            UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_TextControlTypeId));
        var history = new List<TrayAction>();
        for (int i = 0, count = text.Length; i < count; i++)
        {
            var item = text.GetElement(i);
            if (item.CurrentIsOffscreen != 0 || string.IsNullOrWhiteSpace(item.CurrentName)) continue;
            if (item.CurrentAutomationId == "itemName")
            {
                if (history.Count > 0) history.Add(new("", false, null, false, null));
                history.Add(new(item.CurrentName, false, null, false, null, Id: "itemName"));
            }
            else if (history.Count > 0 && item.CurrentAutomationId is "itemAction" or "itemTime")
                history.Add(new(item.CurrentName, false, null, false, null));
        }
        return history.ToArray();
    }

    internal static bool Valid(TraySelection choice, uint pid, TrayRow[] current) =>
        choice.Process == pid && (uint)choice.Index < current.Length && current[choice.Index].Enabled &&
        choice.Rows.SequenceEqual(current) && current.Count(row => row.Text == current[choice.Index].Text) == 1;

    internal void Execute(TraySelection selection)
    {
        var chain = new Stack<TraySelection>();
        for (var cursor = selection; cursor is not null; cursor = cursor.Parent) chain.Push(cursor);
        var current = this;
        while (chain.TryPop(out var step))
        {
            if (current is null || !current.Accepts(step)) return;
            if (chain.Count == 0) current.Invoke(step.Index);
            else current = current.Expand(step.Index);
        }
    }

    private bool Accepts(TraySelection step) => Current() && Valid(step, process, rows);

    private void Invoke(int index)
    {
        var item = elements[index];
        if (item.CurrentIsEnabled == 0 || item.CurrentName != rows[index].Text) return;
        if (oneDrive) ActivatePanelItem(item, rows[index]);
        else if (rows[index].Submenu)
            ((IUIAutomationExpandCollapsePattern)item.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId)).Expand();
        else
            ((IUIAutomationInvokePattern)item.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId)).Invoke();
    }
}
