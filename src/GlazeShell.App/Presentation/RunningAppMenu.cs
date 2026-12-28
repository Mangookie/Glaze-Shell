using System.Diagnostics;
using GlazeShell.Core.Interfaces;
using GlazeShell.Core.Models;
using GlazeShell.Windows.Shell;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App.Presentation;

internal static class RunningAppMenu
{
    internal static async Task<MenuFlyout?> ForRightClickAsync(Button button, RunningAppGroup group, IWindowManager manager, Func<string, Task> launch, TrayEntry? icon = null)
    {
        SuppressTooltip(button);
        var native = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Shift)
            & global::Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        var result = await NotificationMenu.OpenAsync(group.Key, group.App?.Name, icon, native);
        if (!button.IsLoaded) return null;
        if (!result.Opened) return icon is null ? Create(group, manager, launch) : null;
        if (result.Actions is null) return null;
        var menu = new MenuFlyout();
        AddTrayActions(menu, menu.Items, result.Actions);
        return menu;
    }

    private static void AddTrayActions(MenuFlyout menu, IList<MenuFlyoutItemBase> items, IReadOnlyList<TrayAction> actions)
    {
        foreach (var action in actions)
        {
            if (action.Title.Length == 0)
            {
                items.Add(new MenuFlyoutSeparator());
                continue;
            }
            if (action.Children is { Count: > 0 } children)
            {
                var sub = new MenuFlyoutSubItem { Text = action.Title.Split('\t')[0], IsEnabled = action.Enabled };
                if (action.Id == "pauseSubMenu") sub.Icon = Glyph("\uE769");
                if (action.Id == "history") sub.Icon = Glyph("\uE81C");
                AddTrayActions(menu, sub.Items, children);
                items.Add(sub);
                continue;
            }
            MenuFlyoutItem item = action.Check is bool state
                ? new ToggleMenuFlyoutItem { IsChecked = state } : new MenuFlyoutItem();
            var parts = action.Title.Split('\t', 2);
            item.Text = parts[0];
            item.IsEnabled = action.Enabled;
            item.Icon = action.Id switch
            {
                "headerText" => Glyph("\uE753"),
                "statusText" => Glyph("\uE895"),
                "settings" => Glyph("\uE713"),
                "recyclebin" => Glyph("\uE74D"),
                "unlockVault" => Glyph("\uE72E"),
                "sendFeedback" => Glyph("\uE939"),
                "getHelp" => Glyph("\uE897"),
                "quit" => Glyph("\uE8BB"),
                "itemName" => Glyph("\uE8A5"),
                _ => null
            };
            if (action.Submenu) item.KeyboardAcceleratorTextOverride = "❯";
            else if (parts.Length > 1) item.KeyboardAcceleratorTextOverride = parts[1];
            if (action.Execute is { } execute)
                item.Click += (_, _) =>
                {
                    menu.Closed += async (_, _) => await execute();
                    menu.Hide();
                };
            items.Add(item);
        }
    }

    internal static void SuppressTooltip(Button button)
    {
        if (ToolTipService.GetToolTip(button) is not ToolTip tooltip) return;
        tooltip.IsOpen = false;
        ToolTipService.SetToolTip(button, null);
        button.PointerEntered += Restore;

        void Restore(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
        {
            button.PointerEntered -= Restore;
            ToolTipService.SetToolTip(button, tooltip);
        }
    }

    internal static MenuFlyout Create(RunningAppGroup group, IWindowManager manager, Func<string, Task> launch)
    {
        var menu = new MenuFlyout();
        var path = group.Key;
        var items = menu.Items;
        if (group.App is { } app)
            Add(items, "Открыть приложение", "\uE8A7", async () => await launch(app.Id));

        switch (Path.GetFileName(path).ToLowerInvariant())
        {
            case "chrome.exe" or "brave.exe" or "vivaldi.exe" or "browser.exe" when
                !path.EndsWith("\\browser.exe", StringComparison.OrdinalIgnoreCase) || path.Contains("\\YandexBrowser\\", StringComparison.OrdinalIgnoreCase):
                Browser("--new-window", "--incognito", "Окно инкогнито");
                break;
            case "msedge.exe":
                Browser("--new-window", "--inprivate", "Окно InPrivate");
                break;
            case "firefox.exe":
                Browser("-new-window", "-private-window", "Приватное окно");
                break;
            case "code.exe" or "code - insiders.exe" or "cursor.exe":
                Start("Новое окно", "--new-window", "\uE78B");
                break;
            case "onedrive.exe" when Environment.GetEnvironmentVariable("OneDrive") is { } folder && Directory.Exists(folder):
                Add(items, "Открыть папку OneDrive", "\uE8B7", () => Run(folder, "", true));
                break;
        }

        foreach (var window in group.Windows)
        {
            IList<MenuFlyoutItemBase> target = items;
            if (group.Windows.Count > 1)
            {
                var title = window.Title.Length > 64 ? window.Title[..63] + "…" : window.Title;
                var sub = new MenuFlyoutSubItem { Text = string.IsNullOrWhiteSpace(title) ? "Окно" : title };
                items.Add(sub);
                target = sub.Items;
            }
            else if (items.Count > 0) items.Add(new MenuFlyoutSeparator());

            var commands = WindowCommands.Read(window);
            if (commands.Count > 0)
            {
                var native = new MenuFlyoutSubItem { Text = "Команды приложения", Icon = Glyph("\uE8FD") };
                Populate(native.Items, commands, Valid);
                target.Add(native);
            }
            ActionItem("Показать окно", "\uE7C4", manager.FocusWindow);
            if (window.State != WindowState.Minimized)
                ActionItem("Свернуть окно", "\uE921", manager.MinimizeWindow);
            if (window.State is WindowState.Maximized or WindowState.Minimized)
                ActionItem("Восстановить окно", "\uE923", manager.RestoreWindow);
            else if (window.CanResize)
                ActionItem("Развернуть окно", "\uE922", manager.MaximizeWindow);
            ActionItem("Закрыть окно", "\uE8BB", manager.CloseWindow);

            bool Valid() => manager.GetWindow(window.Id) is { } current && current.ProcessId == window.ProcessId &&
                string.Equals(current.ExecutablePath, window.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            void ActionItem(string title, string icon, Func<string, bool> action) =>
                Add(target, title, icon, () => { if (Valid()) action(window.Id); });
        }

        if (items.Count > 0) items.Add(new MenuFlyoutSeparator());
        Add(items, "Расположение файла", "\uE838", () => ShellTargets.ShowInExplorer(path));
        Add(items, "Свойства", "\uE946", () => ShellTargets.ShowProperties(path));
        return menu;

        void Browser(string normal, string privateMode, string label)
        {
            Start("Новое окно", normal + " about:blank", "\uE78B");
            Start(label, privateMode + " about:blank", "\uE72E");
        }

        void Start(string title, string args, string glyph) => Add(items, title, glyph, () => Run(path, args, false));
    }

    private static void Run(string path, string args, bool shell)
    {
        if (!Path.IsPathFullyQualified(path)) return;
        try { Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = shell })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { }
    }

    private static FontIcon Glyph(string glyph) => new() { Glyph = glyph, FontSize = 14 };

    private static void Add(IList<MenuFlyoutItemBase> items, string title, string icon, Action click)
    {
        var item = new MenuFlyoutItem { Text = title, Icon = Glyph(icon) };
        item.Click += (_, _) => click();
        items.Add(item);
    }

    private static void Populate(IList<MenuFlyoutItemBase> items, IReadOnlyList<WindowCommand> commands, Func<bool> valid)
    {
        foreach (var command in commands)
        {
            if (command.Children is { } children)
            {
                var sub = new MenuFlyoutSubItem { Text = command.Title, IsEnabled = command.Enabled };
                Populate(sub.Items, children, valid);
                items.Add(sub);
            }
            else if (command.Invoke is { } invoke)
            {
                MenuFlyoutItem item = command.Checked ? new ToggleMenuFlyoutItem { IsChecked = true } : new MenuFlyoutItem();
                item.Text = command.Title;
                item.IsEnabled = command.Enabled;
                item.Click += (_, _) => { if (valid()) invoke(); };
                items.Add(item);
            }
            else items.Add(new MenuFlyoutSeparator());
        }
    }
}
