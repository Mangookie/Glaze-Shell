using GlazeShell.App.Presentation;
using GlazeShell.Core.Models;
using GlazeShell.Windows.SystemStatus;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Application = Microsoft.UI.Xaml.Application;
using Path = System.IO.Path;

namespace GlazeShell.App;

public sealed partial class DesktopLayerWindow
{
    private static SolidColorBrush Ink(DesktopWidget w) => new(w.DarkText ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);

    private static TextBlock Caption(DesktopWidget w, string text, double size = 16) => new()
    {
        Text = text, Foreground = Ink(w), FontSize = size, TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static Button ControlButton(DesktopWidget w, string label, Action click)
    {
        var button = new Button { Content = label, Foreground = Ink(w), CornerRadius = new(12),
            Background = new SolidColorBrush(Color.FromArgb(32, 150, 150, 175)) };
        button.Click += (_, _) => click();
        return button;
    }

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Center };

    private static string[] Lines(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void RenderWidget(Tile tile)
    {
        var w = tile.Settings;
        var frame = tile.Frame;
        frame.Width = w.Width;
        frame.Height = w.Height;
        frame.CornerRadius = new(w.Radius);
        var alpha = w.Finish switch
        {
            WidgetFinish.Solid => (byte)255, WidgetFinish.Frameless => (byte)0,
            _ => (byte)Math.Round(w.Opacity * 2.55)
        };
        var tint = w.Tint switch
        {
            1 => Color.FromArgb(alpha, 96, 74, 164), 2 => Color.FromArgb(alpha, 20, 85, 111),
            3 => Color.FromArgb(alpha, 243, 244, 255), _ => Color.FromArgb(alpha, 25, 27, 39)
        };
        if (w.Finish is WidgetFinish.Crystal or WidgetFinish.Glass)
        {
            var glass = new LinearGradientBrush { EndPoint = new(0.35, 1) };
            glass.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha,
                (byte)Math.Min(255, tint.R + 22), (byte)Math.Min(255, tint.G + 20), (byte)Math.Min(255, tint.B + 28)) });
            glass.GradientStops.Add(new GradientStop { Color = tint, Offset = .7 });
            frame.Background = glass;
        }
        else frame.Background = new SolidColorBrush(tint);
        frame.BorderBrush = new SolidColorBrush(Color.FromArgb(148, 198, 185, 255));
        frame.BorderThickness = new(w.Finish == WidgetFinish.Crystal ? 1 : 0);
        var stack = new StackPanel { Spacing = 8, Width = 264, VerticalAlignment = VerticalAlignment.Center };
        var headline = Caption(w, "", 26);
        var detail = Caption(w, "", 15);
        stack.Children.Add(headline);
        stack.Children.Add(detail);
        frame.Children.Add(new Viewbox { Child = stack, Margin = new(12) });
        void Repeat(int seconds, Action refresh)
        {
            tile.Interval = seconds;
            tile.Refresh = refresh;
            tile.Next = DateTime.UtcNow.AddSeconds(seconds);
            refresh();
        }
        switch (w.Kind)
        {
            case WidgetKind.Clock:
                if (w.Mode == 1) AnalogClock(tile, stack);
                else
                {
                    var zone = w.Mode == 2 && TimeZoneInfo.TryFindSystemTimeZoneById(w.Content, out var selected) ? selected : TimeZoneInfo.Local;
                    headline.FontSize = 58;
                    Repeat(1, () =>
                    {
                        var time = TimeZoneInfo.ConvertTime(DateTimeOffset.Now, zone);
                        headline.Text = time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                        detail.Text = time.ToString("dddd, d MMMM", System.Globalization.CultureInfo.CurrentCulture)
                            + (w.Mode == 2 ? "\n" + zone.StandardName : "");
                    });
                }
                break;
            case WidgetKind.Calendar:
                var drawn = DateTime.MinValue;
                Repeat(60, () =>
                {
                    if (drawn == DateTime.Today) return;
                    if (drawn != DateTime.MinValue && tile.Month == drawn) tile.Month = DateTime.Today;
                    drawn = DateTime.Today;
                    DrawMonth(tile, stack);
                });
                break;
            case WidgetKind.Countdown:
                Repeat(60, () =>
                {
                    headline.Text = $"Дней до события · {(w.Date.Date - DateTime.Today).Days}";
                    detail.Text = $"{w.Content}\n{w.Date:d MMMM yyyy}";
                });
                break;
            case WidgetKind.Timer:
                TimerView(tile, stack, headline, detail);
                break;
            case WidgetKind.Battery:
                Repeat(30, () =>
                {
                    var power = SystemStatusProvider.GetPowerStatus();
                    headline.Text = power.HasBattery ? $"{power.BatteryPercent} %" : "Без батареи";
                    detail.Text = power.IsCharging ? "Зарядка" : power.IsOnAcPower ? "Питание от сети" : "От батареи";
                });
                break;
            case WidgetKind.SystemStats:
                if (tile.Preview) { headline.Text = "CPU 18 % · RAM 42 %"; detail.Text = "Диск 57 % · В сети"; }
                else Repeat(5, () => UpdateStats(tile, headline, detail));
                break;
            case WidgetKind.Weather:
                headline.Text = string.IsNullOrWhiteSpace(w.Content) ? "Укажите город" : w.Content;
                detail.Text = tile.Preview ? "Пример · +18 °C\nЗавтра +21 °C" : "Open-Meteo";
                if (!tile.Preview && !string.IsNullOrWhiteSpace(w.Content))
                    Repeat(1800, () => UpdateWeather(tile, detail));
                break;
            case WidgetKind.Music:
                if (tile.Preview) { headline.Text = "♫  Музыка"; detail.Text = "⏮     ▶     ⏭"; }
                else MusicView(tile, stack, headline, detail);
                break;
            case WidgetKind.Photo:
                var paths = Lines(w.Content);
                headline.Text = "▧  Фотографии";
                detail.Text = "Выберите снимок или альбом";
                if (paths.Length == 0) break;
                var photo = new Image { Stretch = Stretch.UniformToFill };
                if (w.Finish is WidgetFinish.Crystal or WidgetFinish.Solid)
                    frame.Padding = new Thickness(6);
                frame.Children.Add(photo);
                void Advance() => LoadPhoto(tile, photo, paths[tile.Slide++ % paths.Length], headline, detail);
                if (w.Mode == 0 || paths.Length == 1) Advance();
                else Repeat(w.Mode == 1 ? 30 : 300, Advance);
                break;
            default:
                frame.Children.Clear();
                stack.Children.Clear();
                stack.Width = double.NaN;
                stack.VerticalAlignment = VerticalAlignment.Top;
                frame.Children.Add(new ScrollViewer { Content = stack, Margin = new(14) });
                var lines = Lines(w.Content);
                if (w.Kind == WidgetKind.Note || lines.Length == 0)
                {
                    var note = Caption(w, lines.Length == 0 ? WidgetNames[(int)w.Kind] + "\nНастроить через ПКМ" : w.Content, 18);
                    note.TextAlignment = TextAlignment.Left;
                    stack.Children.Add(note);
                }
                else if (w.Kind == WidgetKind.Tasks)
                {
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var index = i;
                        var done = lines[i].StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
                        var text = done ? lines[i][3..].Trim() : lines[i];
                        var check = new CheckBox { Content = Caption(w, text), IsChecked = done, Foreground = Ink(w) };
                        check.Click += (_, _) =>
                        {
                            lines[index] = (check.IsChecked == true ? "[x] " : "") + text;
                            tile.Settings = tile.Settings with { Content = string.Join(Environment.NewLine, lines) };
                            SaveWidgets();
                        };
                        stack.Children.Add(check);
                    }
                }
                else
                {
                    foreach (var path in lines)
                    {
                        var ext = Path.GetExtension(path);
                        if (!Path.IsPathFullyQualified(path) || !(ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                            || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))) continue;
                        stack.Children.Add(ControlButton(w, Path.GetFileNameWithoutExtension(path), () => ShellTargets.Open(path)));
                    }
                }
                break;
        }
    }

    private static void DrawMonth(Tile tile, StackPanel stack)
    {
        var w = tile.Settings;
        var month = new DateTime(tile.Month.Year, tile.Month.Month, 1);
        stack.Children.Clear();
        var nav = Row();
        void Move(int delta)
        {
            if (month.Year is 1 or 9999) return;
            tile.Month = month.AddMonths(delta);
            DrawMonth(tile, stack);
        }
        nav.Children.Add(ControlButton(w, "‹", () => Move(-1)));
        nav.Children.Add(ControlButton(w, $"{month:MMMM yyyy}", () => { tile.Month = DateTime.Today; DrawMonth(tile, stack); }));
        nav.Children.Add(ControlButton(w, "›", () => Move(1)));
        stack.Children.Add(nav);
        var grid = new Grid { RowSpacing = 4 };
        for (var i = 0; i < 7; i++) { grid.ColumnDefinitions.Add(new()); grid.RowDefinitions.Add(new() { Height = GridLength.Auto }); }
        var offset = ((int)month.DayOfWeek + 6) % 7;
        var days = new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
        for (var i = 0; i < 7 + offset + DateTime.DaysInMonth(month.Year, month.Month); i++)
        {
            var day = i - 6 - offset;
            if (i >= 7 && day < 1) continue;
            var cell = new Border { Child = Caption(w, i < 7 ? days[i] : $"{day}", 15), CornerRadius = new(10), Padding = new(2) };
            if (i < 7) cell.Opacity = .7;
            else if (month.AddDays(day - 1) == DateTime.Today) cell.Background = (Brush)Application.Current.Resources["GlazeAccentBrush"];
            Grid.SetRow(cell, i / 7);
            Grid.SetColumn(cell, i % 7);
            grid.Children.Add(cell);
        }
        stack.Children.Add(grid);
    }

    private static void AnalogClock(Tile tile, StackPanel stack)
    {
        stack.Children.Clear();
        var face = new Canvas { Width = 200, Height = 200, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(face);
        RotateTransform Hand(double length, double thickness, double angle, double start = 0)
        {
            var rotation = new RotateTransform { CenterX = 100, CenterY = 100, Angle = angle };
            face.Children.Add(new Line { X1 = 100, X2 = 100, Y1 = 100 - start, Y2 = 100 - length,
                Stroke = Ink(tile.Settings), StrokeThickness = thickness, RenderTransform = rotation });
            return rotation;
        }
        for (var i = 0; i < 12; i++) Hand(98, 3, i * 30, 89);
        var hour = Hand(54, 7, 0);
        var minute = Hand(78, 4, 0);
        var second = Hand(85, 1, 0);
        tile.Interval = 1;
        tile.Refresh = () =>
        {
            var now = DateTime.Now;
            hour.Angle = now.Hour * 30 + now.Minute * .5;
            minute.Angle = now.Minute * 6 + now.Second * .1;
            second.Angle = now.Second * 6;
        };
        tile.Refresh();
    }

    private void TimerView(Tile tile, StackPanel stack, TextBlock headline, TextBlock detail)
    {
        var w = tile.Settings;
        var buttons = Row();
        var start = ControlButton(w, "Старт", () =>
        {
            if (tile.Started is { } time) { tile.Elapsed += DateTime.UtcNow - time; tile.Started = null; tile.Refresh?.Invoke(); }
            else tile.Started = DateTime.UtcNow;
            tile.Next = DateTime.MinValue;
            ScheduleWidgets();
        });
        buttons.Children.Add(start);
        buttons.Children.Add(ControlButton(w, "Сброс", () =>
        {
            tile.Started = null;
            tile.Elapsed = TimeSpan.Zero;
            tile.Break = false;
            tile.Refresh?.Invoke();
        }));
        stack.Children.Add(buttons);
        tile.Interval = 1;
        tile.Refresh = () =>
        {
            var elapsed = tile.Elapsed + (tile.Started is { } time ? DateTime.UtcNow - time : TimeSpan.Zero);
            var remaining = w.Mode == 1 ? elapsed : TimeSpan.FromMinutes(tile.Break ? 5 : w.Minutes) - elapsed;
            detail.Text = w.Mode switch { 1 => "Секундомер", 2 => tile.Break ? "Отдых" : "Фокус", _ => "Таймер" };
            if (remaining <= TimeSpan.Zero && w.Mode != 1)
            {
                if (w.Mode == 2)
                {
                    tile.Break = !tile.Break;
                    tile.Elapsed = TimeSpan.Zero;
                    tile.Started = DateTime.UtcNow;
                    tile.Next = DateTime.MinValue;
                }
                else { tile.Started = null; tile.Elapsed = TimeSpan.Zero; detail.Text = "Готово"; }
                remaining = TimeSpan.Zero;
            }
            start.Content = tile.Started is null ? "Старт" : "Пауза";
            headline.Text = $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        };
        tile.Refresh();
    }
}
