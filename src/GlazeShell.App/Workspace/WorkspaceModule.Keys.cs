using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App;

internal sealed partial class WorkspaceModule
{
    private static readonly string[] Prefixes = ["Ctrl+Alt+", "Ctrl+Shift+", "Alt+Shift+"];

    internal static GlobalHotkey? Register(string key, Action<Exception>? error = null)
    {
        if (key == "Off" || !ShellKeys.Valid(key)) return null;
        var modifiers = key[..^1] switch
        {
            "Ctrl+Shift+" => GlobalHotkey.Modifier.Control | GlobalHotkey.Modifier.Shift,
            "Alt+Shift+" => GlobalHotkey.Modifier.Alt | GlobalHotkey.Modifier.Shift,
            _ => GlobalHotkey.Modifier.Control | GlobalHotkey.Modifier.Alt
        };
        return GlobalHotkey.TryRegister(modifiers | GlobalHotkey.Modifier.NoRepeat, key[^1], error);
    }

    internal async Task ShowKeysAsync(XamlRoot root)
    {
        var original = _settings.GetSettings().Keys;
        var panel = new StackPanel { Spacing = 12 };
        var options = (from prefix in Prefixes
                       from letter in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"
                       select prefix + letter).Prepend("Выключено").ToArray();
        ComboBox Pick(string label, string value)
        {
            var box = new ComboBox { Header = label, ItemsSource = options,
                SelectedItem = value == "Off" ? options[0] : value, HorizontalAlignment = HorizontalAlignment.Stretch };
            panel.Children.Add(box);
            return box;
        }
        var menu = Pick("Меню", original.Menu);
        var desktop = Pick("Рабочий стол", original.Desktop);
        var overview = Pick("Обзор окон", original.Overview);
        var pickExplorer = Pick("Проводник", original.Explorer);
        var pickSettings = Pick("Настройки", original.Settings);
        var pickTasks = Pick("Диспетчер задач", original.Tasks);
        var pickShelf = Pick("Полка", original.Shelf);
        var pickAudio = Pick("Аудиомикшер", original.Audio);
        var pickNetwork = Pick("Сеть", original.Network);
        var pickBluetooth = Pick("Bluetooth", original.Bluetooth);
        var pickClock = Pick("Часы", original.Clock);
        var pickCalendar = Pick("Календарь", original.Calendar);
        var pickQuick = Pick("Быстрый доступ", original.Quick);
        var pickControls = Pick("Центр управления", original.Controls);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Поиск настраивается в разделе верхней панели, аварийное сочетание — в разделе восстановления." };
        panel.Children.Add(status);
        var dialog = new ContentDialog { XamlRoot = root, Title = "Горячие клавиши", Content = new ScrollViewer { Content = panel, MaxHeight = 430 },
            PrimaryButtonText = "Сохранить", CloseButtonText = "Отмена" };
        static string Read(ComboBox box) => box.SelectedIndex <= 0 ? "Off" : (string)box.SelectedItem;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            var next = new ShellKeys(Read(menu), Read(desktop), Read(overview),
                Read(pickExplorer), Read(pickSettings), Read(pickTasks), Read(pickShelf), Read(pickAudio), Read(pickNetwork), Read(pickBluetooth), Read(pickClock), Read(pickCalendar), Read(pickQuick), Read(pickControls));
            var current = _settings.GetSettings();
            if (!next.IsValid()) { status.Text = "Две команды используют одинаковую комбинацию."; return; }
            foreach (var key in next.Bindings().Except(original.Bindings().Append("Off")))
            {
                using var probe = Register(key);
                if (probe is null || key == current.SearchKey)
                {
                    status.Text = $"Сочетание {key} занято или недоступно. Выберите другое.";
                    return;
                }
            }
            try
            {
                _settings.SetSettings(UserSettingsEditor.With(current, keys: next));
                args.Cancel = false;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text = "Не удалось записать настройки."; }
        };
        await dialog.ShowAsync();
    }
}
