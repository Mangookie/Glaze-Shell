using System.IO;
using GlazeShell.Core.Models;
using GlazeShell.Windows.Switching;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Control;

namespace GlazeShell.App;

internal sealed partial class PinnedPreview : Window
{
    private static readonly Dictionary<PreviewWindowIdentity, PinnedPreview> Opened = [];
    private readonly PreviewWindowIdentity _source;
    private readonly TextBlock _fallback = new() { Text = "Миниатюра недоступна", HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private DesktopThumbnail? _thumbnail;
    private bool _closed;

    internal static void Open(WindowInfo window, PreviewWindowIdentity source)
    {
        if (!Opened.TryGetValue(source, out var preview))
        {
            preview = new PinnedPreview(window, source);
            Opened.Add(source, preview);
        }
        preview.Activate();
        preview.Refresh();
    }

    internal static void CloseAll()
    {
        foreach (var preview in Opened.Values.ToArray()) preview.Close();
    }

    private PinnedPreview(WindowInfo window, PreviewWindowIdentity source)
    {
        _source = source;
        Title = window.Title;
        var root = new Grid { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black) };
        _fallback.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
        root.Children.Add(_fallback);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
        void Add(string label, RoutedEventHandler click)
        {
            var button = new Button { Content = label, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 4),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DimGray),
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) };
            button.Click += click;
            actions.Children.Add(button);
        }
        Add("Открыть", (_, _) => { if (source.Exists) OverlayWindow.ActivateForInput(source.Handle); });
        Add("Экран", (_, _) => { if (source.Exists) WorkspaceWindows.NextDisplay(window); });
        root.Children.Add(actions);
        Content = root;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        AuroraWindowPlacement.Center(this, 480, 330);
        SizeChanged += (_, _) => Refresh();
        var activity = ShellActivity.Track(_watch.Start, _watch.Stop);
        Closed += (_, _) =>
        {
            _closed = true;
            activity.Dispose();
            _thumbnail?.Dispose();
            _thumbnail = null;
            Opened.Remove(source);
        };
        _watch.Tick += (_, _) => { if (!ShellActivity.Suspended) Refresh(); };
        _ = SetupMediaAsync();

        async Task SetupMediaAsync()
        {
            try
            {
                var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var process = Path.GetFileNameWithoutExtension(window.ExecutablePath ?? window.ProcessName);
                if (_closed || string.IsNullOrEmpty(process)) return;
                var session = manager.GetSessions().FirstOrDefault(s =>
                    string.Equals(s.SourceAppUserModelId, process, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(s.SourceAppUserModelId, process + ".exe", StringComparison.OrdinalIgnoreCase) ||
                    s.SourceAppUserModelId.StartsWith(process + ".", StringComparison.OrdinalIgnoreCase));
                if (session is null) return;
                async Task SendAsync(int action)
                {
                    try
                    {
                        if (!source.Exists) return;
                        if (action == 0) await session.TryTogglePlayPauseAsync();
                        else if (action < 0) await session.TrySkipPreviousAsync();
                        else await session.TrySkipNextAsync();
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { actions.Opacity = .7; }
                }
                var controls = session.GetPlaybackInfo().Controls;
                if (controls.IsPreviousEnabled) Add("⏮", async (_, _) => await SendAsync(-1));
                if (controls.IsPlayPauseToggleEnabled) Add("⏯", async (_, _) => await SendAsync(0));
                if (controls.IsNextEnabled) Add("⏭", async (_, _) => await SendAsync(1));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return; }
        }
    }

    private void Refresh()
    {
        if (_closed) return;
        if (!_source.Exists || _source.IsCaptureExcluded) { Close(); return; }
        var host = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (!OverlayWindow.TryGetClientSize(host, out var width, out var height)) return;
        height -= (int)Math.Ceiling(48 * OverlayWindow.GetScaleFactor(host));
        if (width <= 0 || height <= 0 || !DesktopThumbnail.CanUseLiveSource(_source.Handle))
        {
            _thumbnail?.Dispose();
            _thumbnail = null;
        }
        else
        {
            _thumbnail ??= DesktopThumbnail.TryCreate(host, _source.Handle, 0, 0, width, height);
            _thumbnail?.UpdateBounds(0, 0, width, height);
        }
        _fallback.Visibility = _thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
