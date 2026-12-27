using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace GlazeShell.App;

internal static class AuroraWindowPlacement
{
    internal static void Center(Window window, int widthDips, int heightDips)
    {
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(window.AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var scale = GlazeShell.Windows.WindowManagement.OverlayWindow.GetScaleFactor(WinRT.Interop.WindowNative.GetWindowHandle(window));
        var width = Math.Min((int)Math.Round(widthDips * scale), work.Width);
        var height = Math.Min((int)Math.Round(heightDips * scale), work.Height);
        window.AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
    }
}
