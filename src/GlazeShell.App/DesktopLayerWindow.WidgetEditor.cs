using GlazeShell.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Application = Microsoft.UI.Xaml.Application;

namespace GlazeShell.App;

public sealed partial class DesktopLayerWindow
{
    private static readonly string[] WidgetNames =
    [
        "Часы", "Фотографии", "Календарь", "Погода", "Заметка", "Задачи",
        "Музыка", "Система", "Батарея", "Таймер", "Быстрый запуск", "Счётчик дней"
    ];

    private DesktopWidget NewWidget(WidgetKind kind)
    {
        var offset = _tiles.Count % 8 * 32;
        return new DesktopWidget
        {
            Kind = kind, X = Math.Max(0, WidgetSurface.ActualWidth - 324 - offset), Y = 64 + offset,
            Height = kind == WidgetKind.Calendar ? 316 : kind == WidgetKind.Photo ? 240 : 190
        };
    }

    private async Task WidgetGalleryAsync()
    {
        var gallery = new Grid { ColumnSpacing = 12, RowSpacing = 14 };
        gallery.ColumnDefinitions.Add(new());
        gallery.ColumnDefinitions.Add(new());
        var dialog = new ContentDialog
        {
            Title = "Добавить виджет", CloseButtonText = "Отмена",
            Content = new ScrollViewer { Content = gallery, MaxHeight = 480 }
        };
        WidgetKind? choice = null;
        var samples = new List<Tile>();
        foreach (var kind in Enum.GetValues<WidgetKind>())
        {
            var index = (int)kind;
            if (index % 2 == 0) gallery.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var sample = new Tile(NewWidget(kind)) { Preview = true };
            samples.Add(sample);
            RenderWidget(sample);
            var stack = new StackPanel { Spacing = 6 };
            stack.Children.Add(new Viewbox { Child = sample.Frame, Height = 96, Width = 172, IsHitTestVisible = false });
            stack.Children.Add(new TextBlock { Text = WidgetNames[index], HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new(14) };
            button.Click += (_, _) => { choice = kind; dialog.Hide(); };
            Grid.SetRow(button, index / 2);
            Grid.SetColumn(button, index % 2);
            gallery.Children.Add(button);
        }
        await ShowDesktopDialogAsync(dialog);
        foreach (var sample in samples) sample.Removed = true;
        if (choice is { } selected && !_closed) await EditWidgetAsync(NewWidget(selected), null);
    }

    private async Task EditWidgetAsync(DesktopWidget initial, Tile? existing)
    {
        var form = new StackPanel { Spacing = 12 };
        var preview = new Viewbox { Height = 164, IsHitTestVisible = false };
        var layout = new Grid { RowSpacing = 10, MaxWidth = 440 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new());
        var dimensions = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center };
        var sampleArea = new StackPanel { Spacing = 4 };
        sampleArea.Children.Add(preview);
        sampleArea.Children.Add(dimensions);
        var backdrop = new Border { Child = sampleArea, Padding = new(10), CornerRadius = new(16),
            Background = (Brush)Application.Current.Resources["GlazeBrandGradientBrush"] };
        layout.Children.Add(backdrop);
        var scroll = new ScrollViewer { Content = form, MaxHeight = 300 };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        var dialog = new ContentDialog
        {
            Title = WidgetNames[(int)initial.Kind] + " · Предпросмотр", Content = layout,
            PrimaryButtonText = existing is null ? "Добавить" : "Сохранить", CloseButtonText = "Отмена"
        };
        var draft = initial;
        Tile? sample = null;
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void Update()
        {
            debounce.Stop();
            if (sample is not null) sample.Removed = true;
            sample = new Tile(draft) { Preview = true };
            RenderWidget(sample);
            dimensions.Text = $"{draft.Width:0} × {draft.Height:0} · {draft.Finish}";
            preview.Child = sample.Frame;
        }
        debounce.Tick += (_, _) => Update();
        void Change(DesktopWidget value)
        {
            draft = value;
            debounce.Stop();
            debounce.Start();
        }
        void Options(string label, string[] items, int selected, Action<int> set)
        {
            var box = new ComboBox { Header = label, ItemsSource = items, SelectedIndex = selected,
                HorizontalAlignment = HorizontalAlignment.Stretch };
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(box.SelectedIndex); };
            form.Children.Add(box);
        }
        void Range(string label, double min, double max, double value, Action<double> set)
        {
            var slider = new Slider { Header = label, Minimum = min, Maximum = max, Value = value };
            slider.ValueChanged += (_, e) => set(e.NewValue);
            form.Children.Add(slider);
        }
        void Toggle(string label, bool value, Action<bool> set)
        {
            var check = new CheckBox { Content = label, IsChecked = value };
            check.Click += (_, _) => set(check.IsChecked == true);
            form.Children.Add(check);
        }
        var label = initial.Kind switch
        {
            WidgetKind.Photo => "Фотографии · по одному пути на строку",
            WidgetKind.Launcher => "Приложения · по одному пути на строку",
            WidgetKind.Note => "Текст заметки",
            WidgetKind.Tasks => "По одной задаче на строку · [x] для выполненных",
            WidgetKind.Weather => "Город · после сохранения отправляется в Open-Meteo",
            WidgetKind.Countdown => "Название события",
            _ => null
        };
        if (label is not null)
        {
            var multi = initial.Kind is WidgetKind.Tasks or WidgetKind.Note or WidgetKind.Photo or WidgetKind.Launcher;
            var input = new TextBox { Header = label, Text = initial.Content, AcceptsReturn = multi,
                TextWrapping = TextWrapping.Wrap, MaxHeight = 140, MaxLength = multi ? 32000 : 100 };
            input.TextChanged += (_, _) => Change(draft with { Content = input.Text });
            form.Children.Add(input);
            if (initial.Kind is WidgetKind.Photo or WidgetKind.Launcher)
            {
                var files = new Button { Content = initial.Kind == WidgetKind.Photo ? "Выбрать фотографии" : "Выбрать приложения" };
                files.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new FileOpenPicker();
                        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                        foreach (var ext in initial.Kind == WidgetKind.Photo
                            ? new[] { ".jpg", ".jpeg", ".png", ".bmp", ".webp" } : new[] { ".exe", ".lnk" })
                            picker.FileTypeFilter.Add(ext);
                        var paths = await picker.PickMultipleFilesAsync();
                        if (paths.Count > 0) input.Text = string.Join(Environment.NewLine, paths.Select(f => f.Path));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        files.Content = "Укажите пути вручную";
                    }
                };
                form.Children.Add(files);
            }
        }
        switch (initial.Kind)
        {
            case WidgetKind.Clock:
                Options("Циферблат", ["Цифровой", "Аналоговый", "Мировое время"], initial.Mode, i => Change(draft with { Mode = i }));
                var zones = TimeZoneInfo.GetSystemTimeZones().ToList();
                Options("Часовой пояс для мирового времени", zones.Select(z => z.DisplayName).ToArray(),
                    zones.FindIndex(z => z.Id == initial.Content), i => Change(draft with { Content = zones[i].Id }));
                break;
            case WidgetKind.Photo:
                Options("Слайд-шоу", ["Один снимок", "Каждые 30 секунд", "Каждые 5 минут"], initial.Mode, i => Change(draft with { Mode = i }));
                break;
            case WidgetKind.Timer:
                Options("Режим", ["Обратный отсчёт", "Секундомер", "Pomodoro · отдых 5 минут"], initial.Mode, i => Change(draft with { Mode = i }));
                Range("Минуты работы", 1, 180, initial.Minutes, n => Change(draft with { Minutes = (int)n }));
                break;
            case WidgetKind.Countdown:
                var date = new CalendarDatePicker { Header = "Дата", Date = initial.Date };
                date.DateChanged += (_, e) => { if (e.NewDate is { } day) Change(draft with { Date = day.Date }); };
                form.Children.Add(date);
                break;
        }
        Options("Оформление", ["Crystal · с рамкой", "Glass · без рамки", "Frameless · без фона", "Solid · сплошной фон"],
            (int)initial.Finish, i => Change(draft with { Finish = (WidgetFinish)i }));
        Options("Цвет фона", ["Графит", "Лаванда", "Океан", "Снег"], initial.Tint, i => Change(draft with { Tint = i }));
        Toggle("Тёмный текст", initial.DarkText, b => Change(draft with { DarkText = b }));
        Range("Непрозрачность стекла", 5, 100, initial.Opacity, n => Change(draft with { Opacity = n }));
        Range("Скругление", 0, 64, initial.Radius, n => Change(draft with { Radius = n }));
        Range("Ширина", 160, 960, initial.Width, n => Change(draft with { Width = n }));
        Range("Высота", 110, 960, initial.Height, n => Change(draft with { Height = n }));
        Toggle("Привязка к сетке", initial.Snap, b => Change(draft with { Snap = b }));
        Toggle("Закрепить положение", initial.Locked, b => Change(draft with { Locked = b }));
        var screens = _monitors.GetMonitors().Where(m => m.IsConnected).ToList();
        if (screens.Count > 1)
            Options("Монитор", screens.Select(m => m.DeviceName).ToArray(),
                screens.FindIndex(m => m.Id == (initial.Monitor.Length == 0 ? _monitorTarget.Target?.Id : initial.Monitor)),
                i => Change(draft with { Monitor = screens[i].Id }));
        Update();
        var result = await ShowDesktopDialogAsync(dialog);
        debounce.Stop();
        if (sample is not null) sample.Removed = true;
        if (_closed || result != ContentDialogResult.Primary) return;
        if (existing is not null) RemoveWidget(existing);
        AddWidget(draft);
        ArrangeWidgets();
        SaveWidgets();
    }
}
