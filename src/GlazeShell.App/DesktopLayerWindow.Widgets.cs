using GlazeShell.Core.Models;
using GlazeShell.Data.Persistence;
using GlazeShell.Infrastructure.Logging;
using GlazeShell.Windows.Shell;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace GlazeShell.App;

public sealed partial class DesktopLayerWindow
{
    private sealed class Tile(DesktopWidget settings)
    {
        internal DesktopWidget Settings = settings;
        internal readonly Grid Frame = new();
        internal Window? Satellite;
        internal Action? Refresh;
        internal DateTime Next;
        internal int Interval;
        internal bool Busy;
        internal bool Removed;
        internal bool Preview;
        internal int Slide;
        internal DateTime Month = DateTime.Today;
        internal DateTime? Started;
        internal TimeSpan Elapsed;
        internal bool Break;
    }

    private readonly List<Tile> _tiles = [];
    private readonly DispatcherTimer _widgetTimer = new();
    private WidgetStore _widgetStore = null!;

    private void InitializeWidgets(string directory)
    {
        _widgetStore = new(directory);
        _widgetTimer.Tick += (_, _) => ScheduleWidgets();
        WidgetSurface.SizeChanged += (_, _) => ArrangeWidgets();
        VisibilityChanged += (_, _) => ScheduleWidgets();
        try
        {
            foreach (var w in _widgetStore.Load()) AddWidget(w);
            ArrangeWidgets();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.Write(GlazeLogLevel.Warning, "Widgets", "Не удалось загрузить виджеты.", ex);
        }
    }

    private void ScheduleWidgets()
    {
        _widgetTimer.StopManaged();
        if (_closed || _tiles.Count == 0) return;
        if (ShellActivity.Suspended)
        {
            _widgetTimer.Interval = TimeSpan.FromSeconds(2);
            _widgetTimer.StartManaged();
            return;
        }
        var now = DateTime.UtcNow;
        var delay = TimeSpan.MaxValue;
        PixelRect? cover = OverlayWindow.TryGetForegroundWindow(out var hwnd, out var pid) &&
            pid != Environment.ProcessId && OverlayWindow.TryGetWindowBounds(hwnd, out var bounds) &&
            !ShellForeground.IsDesktop(hwnd, pid) ? bounds : null;
        foreach (var tile in _tiles)
        {
            if (tile.Refresh is null || !(tile.Satellite ?? this).Visible) continue;
            if (tile.Settings.Kind == WidgetKind.Timer && tile.Started is null) continue;
            if (cover is { } rect && Covered(tile, rect))
            {
                if (delay.TotalSeconds > 5) delay = TimeSpan.FromSeconds(5);
                continue;
            }
            if (tile.Next <= now)
            {
                tile.Next = now.AddSeconds(tile.Interval);
                tile.Refresh();
            }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks, (tile.Next - now).Ticks));
        }
        if (delay == TimeSpan.MaxValue) return;
        _widgetTimer.Interval = delay < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : delay;
        _widgetTimer.StartManaged();
    }

    private bool Covered(Tile tile, PixelRect rect)
    {
        var host = tile.Satellite is null ? _hwnd : WinRT.Interop.WindowNative.GetWindowHandle(tile.Satellite);
        if (!OverlayWindow.TryGetWindowBounds(host, out var area)) return false;
        var scale = tile.Frame.XamlRoot?.RasterizationScale ?? 1;
        var x = area.X + (tile.Satellite is null ? Canvas.GetLeft(tile.Frame) * scale : 0);
        var y = area.Y + (tile.Satellite is null ? Canvas.GetTop(tile.Frame) * scale : 0);
        return rect.X <= x && rect.Y <= y && rect.X + rect.Width >= x + tile.Frame.Width * scale &&
            rect.Y + rect.Height >= y + tile.Frame.Height * scale;
    }

    private void StopWidgets()
    {
        _widgetTimer.StopManaged();
        foreach (var tile in _tiles)
        {
            tile.Removed = true;
            tile.Satellite?.Close();
        }
        _tiles.Clear();
    }

    private void SaveWidgets()
    {
        try { _widgetStore.Save(_tiles.Select(t => t.Settings)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Write(GlazeLogLevel.Warning, "Widgets", "Не удалось сохранить виджеты.", ex);
            if (!_closed && _desktopDialog is null)
                _ = ShowDesktopDialogAsync(new ContentDialog { Title = "Не удалось сохранить виджеты", CloseButtonText = "Закрыть" });
        }
    }

    private static bool IsWidgetSource(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { Tag: Tile }) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void AddWidget(DesktopWidget settings)
    {
        var tile = new Tile(settings);
        _tiles.Add(tile);
        var frame = tile.Frame;
        frame.Tag = tile;
        frame.Tapped += (_, e) => e.Handled = true;
        frame.RightTapped += (_, e) =>
        {
            e.Handled = true;
            var menu = CreateDesktopMenu();
            AddCommand(menu.Items, "Настроить виджет", "\uE713", () => EditWidgetAsync(tile.Settings, tile));
            AddToggle(menu.Items, "Закрепить", tile.Settings.Locked, () =>
            {
                tile.Settings = tile.Settings with { Locked = !tile.Settings.Locked };
                SaveWidgets();
            });
            AddMenuItem(menu, "Удалить виджет", "\uE74D", () =>
            {
                RemoveWidget(tile);
                SaveWidgets();
            });
            if (tile.Satellite is null) ShowDesktopMenu(menu, frame, e);
            else menu.ShowAt(frame, e.GetPosition(frame));
        };
        frame.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        frame.ManipulationDelta += (_, e) =>
        {
            if (tile.Settings.Locked) return;
            var d = e.Delta.Translation;
            var w = tile.Settings;
            tile.Settings = w with { X = w.X + d.X, Y = w.Y + d.Y };
            ArrangeTile(tile, true);
            e.Handled = true;
        };
        frame.ManipulationCompleted += (_, _) =>
        {
            if (tile.Settings.Locked) return;
            ArrangeTile(tile, true, true);
            SaveWidgets();
        };
        RenderWidget(tile);
    }

    private void RemoveWidget(Tile tile)
    {
        tile.Removed = true;
        _tiles.Remove(tile);
        if (tile.Satellite is null) WidgetSurface.Children.Remove(tile.Frame);
        else tile.Satellite.Close();
        ScheduleWidgets();
    }

    private void ArrangeWidgets()
    {
        if (_closed) return;
        foreach (var tile in _tiles) ArrangeTile(tile);
        ScheduleWidgets();
    }

    private MonitorInfo? Secondary(DesktopWidget w) => w.Monitor.Length == 0 || w.Monitor == _monitorTarget.Target?.Id
        ? null : _monitors.GetMonitors().FirstOrDefault(m => m.Id == w.Monitor && m.IsConnected);

    private void ArrangeTile(Tile tile, bool commit = false, bool align = false)
    {
        var monitor = Secondary(tile.Settings);
        var scale = monitor?.ScaleFactor ?? 1;
        var width = monitor?.Bounds.Width / scale ?? WidgetSurface.ActualWidth;
        var height = monitor?.Bounds.Height / scale ?? WidgetSurface.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var w = tile.Settings.Fit(width, height, align);
        if (commit) tile.Settings = w;
        var frame = tile.Frame;
        frame.Width = w.Width;
        frame.Height = w.Height;
        if (monitor is null)
        {
            if (tile.Satellite is { } old)
            {
                old.Content = null;
                old.Close();
                tile.Satellite = null;
            }
            if (frame.Parent is null) WidgetSurface.Children.Add(frame);
            Canvas.SetLeft(frame, w.X);
            Canvas.SetTop(frame, w.Y);
            return;
        }
        if (tile.Satellite is null)
        {
            WidgetSurface.Children.Remove(frame);
            var window = new Window { Content = frame, Title = "Glaze Widget" };
            tile.Satellite = window;
            window.AppWindow.IsShownInSwitchers = false;
            if (window.AppWindow.Presenter is OverlappedPresenter p)
            {
                p.SetBorderAndTitleBar(false, false);
                p.IsResizable = false;
            }
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            OverlayWindow.MakeDesktopLevelToolWindow(handle);
            OverlayWindow.SetTransparentClient(handle, true);
            OverlayWindow.ShowWithoutActivation(handle);
        }
        tile.Satellite.AppWindow.MoveAndResize(new RectInt32(monitor.Bounds.X + (int)(w.X * scale),
            monitor.Bounds.Y + (int)(w.Y * scale), (int)(w.Width * scale), (int)(w.Height * scale)));
        WindowsUiRestorer.PositionDesktopLayer(WinRT.Interop.WindowNative.GetWindowHandle(tile.Satellite));
    }

    private void StackWidgets()
    {
        foreach (var group in _tiles.Where(t => !t.Settings.Locked).GroupBy(t => Secondary(t.Settings)))
        {
            var width = group.Key is { } m ? m.Bounds.Width / m.ScaleFactor : WidgetSurface.ActualWidth;
            var height = group.Key is { } n ? n.Bounds.Height / n.ScaleFactor : WidgetSurface.ActualHeight;
            var x = width - 316;
            var y = 64d;
            foreach (var tile in group)
            {
                if (y > 64 && y + tile.Settings.Height > height - 64) { x -= 316; y = 64; }
                tile.Settings = tile.Settings with { X = x, Y = y, Width = 300 };
                ArrangeTile(tile, true);
                y += tile.Settings.Height + 16;
            }
        }
        SaveWidgets();
    }
}
