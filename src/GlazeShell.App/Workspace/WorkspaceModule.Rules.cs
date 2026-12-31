using System.Diagnostics;
using GlazeShell.Core.Workspaces;
using GlazeShell.Windows.Audio;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App;

internal sealed partial class WorkspaceModule
{
    private static readonly string[] Triggers = ["Активное приложение", "Запущен процесс", "Игра или полный экран",
        "Презентация Windows", "Питание от батареи", "Экономия энергии", "Несколько мониторов", "Доступны наушники", "Подключён выбранный экран"];
    private int _revision;
    private bool _reading;
    private AutomationPlan _plan;
    private SavedPlacement[]? _priorLayout;
    private AudioEndpoint? _priorOutput;
    private string? _selectedOutput;

    private async void Tick(object? sender, object args)
    {
        if (_reading || !_active || _restoring) return;
        _reading = true;
        var revision = _revision;
        try
        {
            if (ShellActivity.Suspended) return;
            var rules = _config.Rules ?? [];
            var processes = rules.Where(r => r.Trigger == RuleTrigger.Running).Select(r => r.Process)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var needAudio = _priorOutput != null || rules.Any(r => r.Trigger == RuleTrigger.Headphones ||
                r.Actions.HasFlag(RuleAction.Headphones));
            var needDisplay = rules.Any(r => r.Trigger is RuleTrigger.ExternalDisplay or RuleTrigger.DisplayConnected);
            var foreground = "";
            if ((_config.Process.Length > 0 || rules.Any(r => r.Trigger == RuleTrigger.Foreground)) &&
                OverlayWindow.TryGetForegroundWindow(out _, out var pid))
            {
                try
                {
                    using var process = Process.GetProcessById((int)pid);
                    foreground = process.ProcessName;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { foreground = ""; }
            }
            var sample = await Task.Run(() =>
            {
                List<string> active = [];
                if (processes.Length > 0)
                {
                    foreach (var process in Process.GetProcesses())
                    {
                        using (process)
                        {
                            try
                            {
                                if (processes.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase))
                                    active.Add(process.ProcessName);
                            }
                            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; }
                        }
                    }
                }
                var audio = needAudio ? AudioEndpointMixer.List(false) : null;
                string[] displays = needDisplay ? _monitors.GetMonitors().Where(m => m.IsConnected)
                    .Select(m => m.DeviceName).ToArray() : [];
                return (active, audio, displays);
            });
            if (revision != _revision || !_active || _restoring) return;
            var input = new RuleInputs(foreground, sample.active, ShellActivity.Presentation, ShellActivity.Presenting,
                ShellActivity.OnBattery, ShellActivity.Saver, sample.displays.Length > 1, sample.audio?.Devices.Any(IsHeadset) == true, sample.displays);
            var plan = AutomationPlan.Evaluate(rules, input);
            if ((_config.Presentation && input.FullScreen) || (_config.Saver && input.Saver) ||
                (_config.Process.Length > 0 && _config.Process.Equals(foreground, StringComparison.OrdinalIgnoreCase)))
                plan = plan with { Actions = plan.Actions | RuleAction.HideBar | RuleAction.HideDock };
            ApplyPlan(plan, sample.audio);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Trace.WriteLine(ex.GetType().Name); }
        finally { _reading = false; }
    }

    private static bool IsHeadset(AudioEndpoint endpoint) =>
        endpoint.Kind is AudioEndpointKind.Headphones or AudioEndpointKind.Headset;

    private void ApplyPlan(AutomationPlan plan, AudioDeviceList? audio)
    {
        var old = _plan;
        _plan = plan;
        var selected = _config.Spaces.FirstOrDefault(s => s.Name == plan.Space);
        ShellActivity.ReduceEffects = plan.Actions.HasFlag(RuleAction.ReduceEffects);
        ShellActivity.Quiet = _active && (_config.Quiet || selected?.Quiet == true || plan.Actions.HasFlag(RuleAction.Quiet));
        const RuleAction visibility = RuleAction.HideDock | RuleAction.HideBar;
        if ((old.Actions & visibility) != (plan.Actions & visibility))
            _hide(plan.Actions.HasFlag(RuleAction.HideDock), plan.Actions.HasFlag(RuleAction.HideBar));
        if (old.Space != plan.Space)
        {
            if (selected is not null)
            {
                _priorLayout ??= WorkspaceWindows.Capture();
                WorkspaceWindows.Restore(selected.Windows);
                _place(selected.Dock, selected.Bar);
            }
            else if (_priorLayout is not null)
            {
                WorkspaceWindows.Restore(_priorLayout);
                _priorLayout = null;
                if (_active) _place(_config.Dock, _config.Bar);
            }
        }
        if (plan.Actions.HasFlag(RuleAction.Headphones) && audio is not null)
        {
            if (_priorOutput is null && audio.Devices.FirstOrDefault(IsHeadset) is { } headphones &&
                audio.Devices.FirstOrDefault(d => d.Id == audio.DefaultId) is { } prior &&
                prior.Id != headphones.Id && AudioEndpointMixer.TrySetDefault(headphones, false))
            {
                _priorOutput = prior;
                _selectedOutput = headphones.Id;
            }
        }
        else if (_priorOutput is not null)
        {
            if ((audio ?? AudioEndpointMixer.List(false)).DefaultId == _selectedOutput)
                AudioEndpointMixer.TrySetDefault(_priorOutput, false);
            _priorOutput = null;
            _selectedOutput = null;
        }
    }

    internal async Task ShowRulesAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        var pause = new CheckBox { Content = "Приостановить все правила", IsChecked = _config.PauseRules, IsEnabled = !_invalid };
        panel.Children.Add(pause);
        var trigger = new ComboBox { Header = "Когда", ItemsSource = Triggers, SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var process = new TextBox { PlaceholderText = "Имя процесса, например Code.exe", MaxLength = 100 };
        var display = new ComboBox { Header = "Экран", Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Stretch };
        try
        {
            display.ItemsSource = _monitors.GetMonitors().Where(m => m.IsConnected).Select(m => m.DeviceName).ToArray();
            if (display.Items.Count > 0) display.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { display.IsEnabled = false; }
        trigger.SelectionChanged += (_, _) =>
        {
            process.Visibility = trigger.SelectedIndex < 2 ? Visibility.Visible : Visibility.Collapsed;
            display.Visibility = (RuleTrigger)trigger.SelectedIndex == RuleTrigger.DisplayConnected ? Visibility.Visible : Visibility.Collapsed;
        };
        panel.Children.Add(trigger);
        panel.Children.Add(process);
        panel.Children.Add(display);
        var options = new Dictionary<RuleAction, CheckBox>();
        void Option(RuleAction action, string label)
        {
            var box = new CheckBox { Content = label };
            options.Add(action, box);
            panel.Children.Add(box);
        }
        Option(RuleAction.HideDock, "Скрыть Dock");
        Option(RuleAction.HideBar, "Скрыть верхнюю панель");
        Option(RuleAction.ReduceEffects, "Ограничить эффекты и фоновые проверки");
        Option(RuleAction.Quiet, "Приглушить уведомления Glaze");
        Option(RuleAction.Headphones, "Переключить вывод Windows на наушники");
        var spaces = new ComboBox { Header = "Раскладка окон", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _config.Spaces.Select(s => s.Name).Prepend("Оставить текущую").ToArray(), SelectedIndex = 0 };
        panel.Children.Add(spaces);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Действия суммируются. При совпадении условий применяется первая подходящая раскладка. После выхода настройки возвращаются." };
        panel.Children.Add(status);
        pause.Click += (_, _) =>
        {
            try
            {
                Save(_config with { PauseRules = pause.IsChecked == true });
                status.Text = _config.PauseRules ? "Правила приостановлены." : "Правила включены.";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                pause.IsChecked = _config.PauseRules;
                status.Text = "Не удалось записать настройки.";
            }
        };
        var save = new Button { Content = "Добавить правило", IsEnabled = !_invalid };
        panel.Children.Add(save);
        var saved = new StackPanel { Spacing = 6 };
        panel.Children.Add(saved);
        void Commit(AutomationRule[] next)
        {
            try
            {
                Save(_config with { Rules = next });
                Render();
                status.Text = $"Сохранено правил · {next.Length} из 32";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text = "Не удалось записать правила."; }
        }
        void Render()
        {
            saved.Children.Clear();
            foreach (var rule in _config.Rules ?? [])
            {
                var labels = options.Where(pair => rule.Actions.HasFlag(pair.Key)).Select(pair => pair.Value.Content.ToString());
                var label = $"{Triggers[(int)rule.Trigger]} {rule.Process}\n{string.Join(", ", labels)} {rule.Space}";
                var line = new StackPanel { Spacing = 4, Padding = new Thickness(8) };
                line.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
                var remove = new Button { Content = "Удалить" };
                remove.Click += (_, _) => Commit((_config.Rules ?? []).Where(r => r != rule).ToArray());
                line.Children.Add(remove);
                saved.Children.Add(line);
            }
        }
        Render();
        save.Click += (_, _) =>
        {
            var executable = trigger.SelectedIndex < 2 ? process.Text.Trim() : "";
            if (executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) executable = executable[..^4];
            if ((RuleTrigger)trigger.SelectedIndex == RuleTrigger.DisplayConnected) executable = display.SelectedItem as string ?? "";
            var effects = options.Where(pair => pair.Value.IsChecked == true).Aggregate(RuleAction.None, (all, pair) => all | pair.Key);
            var rule = new AutomationRule((RuleTrigger)trigger.SelectedIndex, executable, effects,
                spaces.SelectedIndex > 0 ? spaces.SelectedItem as string : null);
            var existing = _config.Rules ?? [];
            if (!rule.IsValid() || existing.Contains(rule) || existing.Length >= 32)
            {
                status.Text = "Проверьте условие и действия. Повторы и более 32 правил недоступны.";
                return;
            }
            Commit([.. existing, rule]);
        };
        await new ContentDialog { XamlRoot = root, Title = "Автоматизация", CloseButtonText = "Готово",
            Content = new ScrollViewer { Content = panel, MaxHeight = 480 } }.ShowAsync();
    }
}
