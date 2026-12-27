using GlazeShell.Core.Discovery;
using GlazeShell.Core.Display;
using GlazeShell.Windows.Switching;
using GlazeShell.Windows.WindowManagement;

namespace GlazeShell.App;

public sealed partial class DockWindow
{
    private Task<DockTransitionFrame?>? _minimizedGenieCapture;

    private readonly Dictionary<string, PixelRect> _launchBounds = new(StringComparer.Ordinal);

    private async Task<ApplicationLaunchResult> LaunchWithDockMotionAsync(string key,
        Func<Task<ApplicationLaunchResult>> launch)
    {
        var monitor = _monitorTarget.Target;
        var work = monitor?.WorkingArea ?? monitor?.Bounds;
        if (!CanAnimateDockGenie || _dockMinimizeAnimating || work is null) return await launch();

        var area = new System.Drawing.Rectangle(work.X, work.Y, work.Width, work.Height);
        var bounds = _launchBounds.TryGetValue(key, out var saved)
            ? new System.Drawing.Rectangle(saved.X, saved.Y, saved.Width, saved.Height) : default;
        if (!area.IntersectsWith(bounds) || (long)bounds.Width * bounds.Height > WindowGenieMotion.MaximumPixels)
        {
            var width = Math.Min((int)(960 * _deviceScale), area.Width * 3 / 4);
            var height = Math.Min((int)(640 * _deviceScale), area.Height * 3 / 4);
            bounds = new System.Drawing.Rectangle(area.X + (area.Width - width) / 2,
                area.Y + (area.Height - height) / 2, width, height);
        }

        PlayWindowMotion(0, 0, null, bounds, opening: true);
        var layer = _closeMotionLayer;
        var started = false;
        try
        {
            var result = await launch();
            started = result.Started;
            return result;
        }
        finally
        {
            if (!started && layer is not null && ReferenceEquals(layer, _closeMotionLayer)) StopNativeCloseMotion();
        }
    }

    private DockTransitionFrame CreateColdGenieFrame(PixelRect bounds)
    {
        var ratio = Math.Min(1d, 192d / Math.Max(bounds.Width, bounds.Height));
        var width = Math.Max(1, (int)Math.Round(bounds.Width * ratio));
        var height = Math.Max(1, (int)Math.Round(bounds.Height * ratio));
        var pixels = DockColdLaunchArtwork.Create(width, height, _dockTint.R, _dockTint.G, _dockTint.B);
        return new DockTransitionFrame(bounds, new WindowPreviewFrame(width, height, pixels), null);
    }

    private async Task<DockTransitionFrame?> ReadMinimizedGenieFrameAsync(PreviewWindowIdentity window)
    {
        if (_minimizedGenieCapture is { IsCompleted: false }) return null;
        var capture = _minimizedGenieCapture = Task.Run(() =>
        {
            try
            {
                var frame = WindowPreviewFrame.CaptureMinimizedForDockTransition(window);
                return frame?.Frame.HasTransitionContent() == true ? frame : null;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                return null;
            }
        });
        return await Task.WhenAny(capture, Task.Delay(55)) == capture ? await capture : null;
    }
}
