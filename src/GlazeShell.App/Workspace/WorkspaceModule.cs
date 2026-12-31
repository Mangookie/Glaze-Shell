using System.IO;
using GlazeShell.Core.Workspaces;
using GlazeShell.Data.Persistence;
using System.Text.Json;
using GlazeShell.Core.Interfaces;
using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App;

internal sealed partial class WorkspaceModule : IDisposable
{
    private sealed record Space(string Name, SavedPlacement[] Windows, ThemeMode Mode, string? Accent,
        string[] Pins, string[] Folders, int Size, int DockGlass, int BarGlass, bool DockMatte, bool BarMatte,
        string? BaseColor = null, bool? Wallpaper = null, QuickAccessLayout? Slots = null, bool Quiet = false,
        string? Dock = null, string? Bar = null, int Magnification = 100, int PopupSpeed = 100, DockFinish? Finish = null, bool? Transparency = null);

    private sealed record Config(List<Space> Spaces, bool Presentation, bool Saver, string Process, string? Dock = null, string? Bar = null,
        AutomationRule[]? Rules = null, bool Quiet = false, bool PauseRules = false, string[]? ExtraDocks = null, string[]? ExtraBars = null);
    internal IReadOnlyList<string> ExtraDocks => _config.ExtraDocks ?? [];
    internal IReadOnlyList<string> ExtraBars => _config.ExtraBars ?? [];
    private readonly WorkspaceStore _store;
    private readonly QuickAccessStore _slots;
    private readonly IApplicationManager _catalog;
    private readonly IApplicationLauncher _launcher;
    private readonly Action _reloadSlots;
    private readonly ISettingsManager _settings;
    private readonly Action<bool, bool> _hide;
    private readonly IMonitorManager _monitors;
    private readonly Action<string?, string?> _place;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Config _config = new([], false, false, "");
    private IDisposable? _activity;
    private bool _active;
    private bool _invalid;

    internal WorkspaceModule(string directory, ISettingsManager settings, IMonitorManager monitors,
        IApplicationManager catalog, IApplicationLauncher launcher, Action reloadSlots,
        Action<string?, string?> place, Action<bool, bool> hide)
    {
        _settings = settings;
        _monitors = monitors;
        _place = place;
        _hide = hide;
        _catalog = catalog;
        _launcher = launcher;
        _reloadSlots = reloadSlots;
        _slots = new(directory);
        _store = new(directory);
        try
        {
            if (_store.Read() is { } input)
            {
                var config = JsonSerializer.Deserialize<Config>(input);
                if (config?.Spaces is not { Count: <= 20 } || config.Process is null ||
                    config.Rules is { Length: > 32 } || config.Rules?.Any(r => r is null || !r.IsValid()) == true ||
                    config.Spaces.Any(s => s?.Windows is null || s.Pins is null || s.Folders is null ||
                        s.Windows.Length > 100 || s.Windows.Any(w => w is null || string.IsNullOrWhiteSpace(w.Application)) ||
                        s.Slots?.IsValid() == false ||
                        string.IsNullOrWhiteSpace(s.Name) || !Enum.IsDefined(s.Mode))) throw new InvalidDataException();
                _config = config;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or PersistenceException)
        {
            _invalid = true;
        }
        _timer.Tick += Tick;
    }

    private void PlaceCurrent()
    {
        var selected = _config.Spaces.FirstOrDefault(s => s.Name == _plan.Space);
        if (selected is null) _place(_config.Dock, _config.Bar);
        else _place(selected.Dock, selected.Bar);
    }

    internal void SetActive(bool active)
    {
        _active = active;
        _revision++;
        _activity?.Dispose();
        _activity = null;
        if (active)
        {
            _hide(_plan.Actions.HasFlag(RuleAction.HideDock), _plan.Actions.HasFlag(RuleAction.HideBar));
            PlaceCurrent();
        }
        if (active && !_config.PauseRules && (_config.Presentation || _config.Saver || _config.Process.Length > 0 || _config.Rules?.Length > 0))
            _activity = ShellActivity.Track(_timer.Start, _timer.Stop);
        if (_activity is null) ApplyPlan(default, null);
        else Tick(null, EventArgs.Empty);
    }

    private void Save(Config config)
    {
        if (_invalid) throw new InvalidDataException();
        _store.Save(JsonSerializer.Serialize(config));
        _config = config;
        SetActive(_active);
    }

    internal async Task ShowAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 10, MinWidth = 350 };
        var name = new TextBox { PlaceholderText = "Название окружения", MaxLength = 44 };
        var select = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Выберите окружение" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = _invalid ?
            "Проверьте spaces.json. Запись отключена." : "Сохраняются открытые обычные окна, тема, Dock и избранное." };
        void Refresh()
        {
            select.ItemsSource = _config.Spaces.Select(s => s.Name).ToArray();
            select.SelectedIndex = _config.Spaces.Count - 1;
        }
        Refresh();
        panel.Children.Add(status);
        panel.Children.Add(name);
        void Add(Panel parent, string title, Action run)
        {
            var button = new Button { Content = title, CornerRadius = new CornerRadius(12) };
            button.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text = "Операция недоступна. Проверьте данные и права доступа."; }
            };
            parent.Children.Add(button);
        }
        var quiet = new CheckBox { Content = "Без всплывающих уведомлений Glaze", IsChecked = _config.Quiet };
        var includeSlots = new CheckBox { Content = "Сохранить также слоты быстрого доступа" };
        panel.Children.Add(quiet);
        Add(panel, "Применить режим уведомлений", () =>
        {
            Save(_config with { Quiet = quiet.IsChecked == true });
            status.Text = "Режим уведомлений Glaze сохранён.";
        });
        panel.Children.Add(includeSlots);
        Add(panel, "Сохранить текущее окружение", () =>
        {
            var title = name.Text.Trim();
            if (title.Length == 0 || _config.Spaces.Count >= 20 ||
                _config.Spaces.Any(s => s.Name.Equals(title, StringComparison.OrdinalIgnoreCase)))
            {
                status.Text = "Нужно уникальное имя. Можно хранить до 20 окружений.";
                return;
            }
            var s = _settings.GetSettings();
            QuickAccessLayout? slots = null;
            if (includeSlots.IsChecked == true)
            {
                var saved = _slots.Load();
                if (saved.ReadOnly) throw new InvalidDataException();
                slots = saved.Layout;
            }
            var space = new Space(title, WorkspaceWindows.Capture(), s.ThemeMode, s.AccentId,
                s.DockPinnedApps.ToArray(), s.ExplorerFavorites.ToArray(), s.DockSizePercent,
                s.DockTransparency, s.TopBarTransparency, s.DockMatte, s.TopBarMatte, s.BaseColorId,
                s.GlazeWallpaperEnabled, slots, quiet.IsChecked == true, _config.Dock, _config.Bar,
                s.Magnification, s.PopupSpeed, s.Finish, s.TransparencyEnabled);
            Save(_config with { Spaces = [.. _config.Spaces, space] });
            Refresh();
            name.Text = "";
            status.Text = $"Сохранено окон · {space.Windows.Length}";
        });
        panel.Children.Add(select);
        Add(panel, "Применить только оформление", () =>
        {
            if (select.SelectedIndex < 0) return;
            var current = _settings.GetSettings();
            var style = _config.Spaces[select.SelectedIndex] with
            {
                Pins = current.DockPinnedApps.ToArray(), Folders = current.ExplorerFavorites.ToArray()
            };
            _settings.SetSettings(ApplyStyle(current, style));
            status.Text = "Оформление применено.";
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(actions);
        var reopen = new CheckBox { Content = "Запустить отсутствующие программы из каталога" };
        var replaceSlots = new CheckBox { Content = "Заменить текущие слоты сохранёнными" };
        panel.Children.Add(reopen);
        panel.Children.Add(replaceSlots);
        var apply = new Button { Content = "Восстановить" };
        actions.Children.Add(apply);
        apply.Click += async (_, _) =>
        {
            if (!_active || select.SelectedIndex < 0 || _restoring)
            {
                status.Text = "Выберите окружение вне безопасного режима.";
                return;
            }
            var s = _config.Spaces[select.SelectedIndex];
            _restoring = true;
            apply.IsEnabled = false;
            try
            {
                if (replaceSlots.IsChecked == true && s.Slots is not null)
                {
                    if (_slots.Load().ReadOnly) throw new InvalidDataException();
                    _slots.Save(s.Slots);
                    _reloadSlots();
                }
                Save(_config with { Quiet = s.Quiet, Dock = s.Dock, Bar = s.Bar });
                _settings.SetSettings(ApplyStyle(_settings.GetSettings(), s));
                var started = reopen.IsChecked == true ? await LaunchMissingAsync(s) : 0;
                if (!_active) return;
                var count = WorkspaceWindows.Restore(s.Windows);
                status.Text = $"Перемещено окон · {count} из {s.Windows.Length}. Запущено приложений · {started}";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text = "Не удалось восстановить все элементы."; }
            finally { _restoring = false; apply.IsEnabled = true; }
        };
        Add(actions, "Удалить", () =>
        {
            if (select.SelectedIndex < 0) return;
            var deleted = _config.Spaces[select.SelectedIndex].Name;
            Save(_config with { Spaces = _config.Spaces.Where((_, i) => i != select.SelectedIndex).ToList(),
                Rules = _config.Rules?.Where(r => r.Space != deleted).ToArray() });
            Refresh();
            status.Text = "Окружение удалено";
        });
        panel.Children.Add(new TextBlock { Text = "Автоскрытие панелей", FontSize = 18, Margin = new Thickness(0, 10, 0, 0) });
        var games = new CheckBox { Content = "Во время игры или презентации", IsChecked = _config.Presentation };
        var saver = new CheckBox { Content = "В режиме экономии энергии", IsChecked = _config.Saver };
        var process = new TextBox { Header = "Когда активно приложение", PlaceholderText = "Имя процесса, например Code", Text = _config.Process, MaxLength = 100 };
        panel.Children.Add(games);
        panel.Children.Add(saver);
        panel.Children.Add(process);
        Add(panel, "Применить правила", () =>
        {
            var exe = process.Text.Trim();
            Save(_config with { Presentation = games.IsChecked == true, Saver = saver.IsChecked == true,
                Process = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe });
            status.Text = "Правила сохранены";
        });
        string[] screens;
        try { screens = _monitors.GetMonitors().Where(m => m.IsConnected).Select(m => m.DeviceName).ToArray(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { screens = []; }
        ComboBox Pick(string label, string? device)
        {
            var box = new ComboBox { Header = label, HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = screens.Prepend("Основной монитор").ToArray(),
                SelectedIndex = Array.IndexOf(screens, device) + 1 };
            panel.Children.Add(box);
            return box;
        }
        var dock = Pick("Экран Dock", _config.Dock);
        var bar = Pick("Экран верхней панели", _config.Bar);
        var extras = new List<(string Device, CheckBox Dock, CheckBox Bar)>();
        foreach (var screen in screens)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var extraDock = new CheckBox { Content = "Dock", IsChecked = ExtraDocks.Contains(screen) };
            var extraBar = new CheckBox { Content = "Верхняя панель", IsChecked = ExtraBars.Contains(screen) };
            panel.Children.Add(new TextBlock { Text = $"Дополнительные панели · {screen}" });
            row.Children.Add(extraDock);
            row.Children.Add(extraBar);
            panel.Children.Add(row);
            extras.Add((screen, extraDock, extraBar));
        }
        Add(panel, "Применить дополнительные панели", () =>
        {
            if (!_active || extras.Count == 0) return;
            Save(_config with
            {
                ExtraDocks = [.. ExtraDocks.Except(screens), .. extras.Where(e => e.Dock.IsChecked == true).Select(e => e.Device)],
                ExtraBars = [.. ExtraBars.Except(screens), .. extras.Where(e => e.Bar.IsChecked == true).Select(e => e.Device)]
            });
            status.Text = "На целевом экране вторая копия панели не создаётся.";
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(buttons);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        string? pendingDock = null;
        string? pendingBar = null;
        void Revert()
        {
            if (!timer.IsEnabled) return;
            timer.Stop();
            PlaceCurrent();
        }
        timer.Tick += (_, _) => Revert();
        Add(buttons, "Проба на 15 секунд", () =>
        {
            if (!_active) return;
            timer.Stop();
            pendingDock = dock.SelectedIndex > 0 ? screens[dock.SelectedIndex - 1] : null;
            pendingBar = bar.SelectedIndex > 0 ? screens[bar.SelectedIndex - 1] : null;
            timer.Start();
            _place(pendingDock, pendingBar);
        });
        Add(buttons, "Оставить", () =>
        {
            if (!timer.IsEnabled || !_active) return;
            Save(_config with { Dock = pendingDock, Bar = pendingBar });
            timer.Stop();
            status.Text = "Расположение сохранено";
        });
        try
        {
            await new ContentDialog { XamlRoot = root, Title = "Окружения и экраны", CloseButtonText = "Готово",
                Content = new ScrollViewer { Content = panel, MaxHeight = 480 } }.ShowAsync();
        }
        finally { Revert(); }
    }

    public void Dispose()
    {
        _activity?.Dispose();
        _activity = null;
        _timer.Tick -= Tick;
        _revision++;
        _active = false;
        ApplyPlan(default, null);
    }
}
