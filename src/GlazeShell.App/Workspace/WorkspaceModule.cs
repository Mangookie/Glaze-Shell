using System.IO;
using System.Text.Json;
using GlazeShell.Core.Interfaces;
using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App;

internal sealed class WorkspaceModule : IDisposable
{
    private sealed record Space(string Name, SavedPlacement[] Windows, ThemeMode Mode, string? Accent,
        string[] Pins, string[] Folders, int Size, int DockGlass, int BarGlass, bool DockMatte, bool BarMatte);

    private sealed record Config(List<Space> Spaces, bool Presentation, bool Saver, string Process, string? Dock = null, string? Bar = null);
    private readonly string _file;
    private readonly ISettingsManager _settings;
    private readonly Action<bool> _hide;
    private readonly IMonitorManager _monitors;
    private readonly Action<string?, string?> _place;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Config _config = new([], false, false, "");
    private bool _hidden;
    private bool _active;
    private bool _invalid;

    internal WorkspaceModule(string directory, ISettingsManager settings, IMonitorManager monitors,
        Action<string?, string?> place, Action<bool> hide)
    {
        _settings = settings;
        _monitors = monitors;
        _place = place;
        _hide = hide;
        _file = Path.Combine(directory, "spaces.json");
        try
        {
            if (File.Exists(_file))
            {
                using var input = File.OpenRead(_file);
                if (input.Length > 1024 * 1024) throw new InvalidDataException();
                var config = JsonSerializer.Deserialize<Config>(input);
                if (config?.Spaces is not { Count: <= 20 } || config.Process is null ||
                    config.Spaces.Any(s => s?.Windows is null || s.Pins is null || s.Folders is null ||
                        string.IsNullOrWhiteSpace(s.Name) || !Enum.IsDefined(s.Mode))) throw new InvalidDataException();
                _config = config;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _invalid = true;
        }
        _timer.Tick += Tick;
    }

    internal void SetActive(bool active)
    {
        _active = active;
        if (active) _place(_config.Dock, _config.Bar);
        _timer.Stop();
        if (active && (_config.Presentation || _config.Saver || _config.Process.Length > 0)) _timer.Start();
        Tick(null, EventArgs.Empty);
    }

    private void Tick(object? sender, object args)
    {
        ShellActivity.Refresh();
        var hidden = _active && ((_config.Presentation && ShellActivity.Presentation) ||
            (_config.Saver && ShellActivity.Saver) || MatchesProcess());
        if (hidden == _hidden) return;
        _hidden = hidden;
        _hide(hidden);
    }

    private bool MatchesProcess()
    {
        if (_config.Process.Length == 0 || !OverlayWindow.TryGetForegroundWindow(out _, out var pid)) return false;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return process.ProcessName.Equals(_config.Process, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private void Save(Config config)
    {
        if (_invalid) throw new InvalidDataException();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config);
        if (bytes.Length > 1024 * 1024) throw new InvalidDataException();
        var temp = _file + "." + Guid.NewGuid().ToString("N");
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) output.Write(bytes);
        File.Move(temp, _file, true);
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
            var space = new Space(title, WorkspaceWindows.Capture(), s.ThemeMode, s.AccentId,
                s.DockPinnedApps.ToArray(), s.ExplorerFavorites.ToArray(), s.DockSizePercent,
                s.DockTransparency, s.TopBarTransparency, s.DockMatte, s.TopBarMatte);
            Save(_config with { Spaces = [.. _config.Spaces, space] });
            Refresh();
            name.Text = "";
            status.Text = $"Сохранено окон · {space.Windows.Length}";
        });
        panel.Children.Add(select);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(actions);
        Add(actions, "Восстановить", () =>
        {
            if (!_active || select.SelectedIndex < 0) { status.Text = "Выберите окружение вне безопасного режима."; return; }
            var s = _config.Spaces[select.SelectedIndex];
            _settings.SetSettings(UserSettingsEditor.With(_settings.GetSettings(), themeMode: s.Mode,
                accentId: s.Accent, clearAccent: s.Accent is null, dockPinnedApps: s.Pins, explorerFavorites: s.Folders,
                dockSizePercent: s.Size, dockTransparency: s.DockGlass, topBarTransparency: s.BarGlass,
                dockMatte: s.DockMatte, topBarMatte: s.BarMatte));
            status.Text = $"Перемещено окон · {WorkspaceWindows.Restore(s.Windows)} из {s.Windows.Length}";
        });
        Add(actions, "Удалить", () =>
        {
            if (select.SelectedIndex < 0) return;
            Save(_config with { Spaces = _config.Spaces.Where((_, i) => i != select.SelectedIndex).ToList() });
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
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(buttons);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        string? pendingDock = null;
        string? pendingBar = null;
        void Revert()
        {
            if (!timer.IsEnabled) return;
            timer.Stop();
            _place(_config.Dock, _config.Bar);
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
            await new ContentDialog { XamlRoot = root, Title = "Окружения и правила", CloseButtonText = "Готово",
                Content = new ScrollViewer { Content = panel, MaxHeight = 480 } }.ShowAsync();
        }
        finally { Revert(); }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= Tick;
    }
}
