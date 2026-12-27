using GlazeShell.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlazeShell.App;

public sealed partial class DesktopSample : UserControl
{
    public DesktopSample() => InitializeComponent();

    internal event Action<string>? Navigate;

    internal void Update(UserSettings settings)
    {
        Bar.Opacity = settings.TopBarEnabled ? 1 - (settings.TransparencyEnabled ? settings.TopBarTransparency / 180d : 0) : 0.32;
        Dock.Opacity = settings.DockEnabled ? 1 - (settings.TransparencyEnabled ? settings.DockTransparency / 180d : 0) : 0.32;
        Dock.Height = settings.DockSizePercent / 5d;
    }

    private void OnNavigate(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string page }) Navigate?.Invoke(page);
    }
}
