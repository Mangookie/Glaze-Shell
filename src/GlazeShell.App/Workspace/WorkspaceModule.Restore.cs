using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Windows.WindowManagement;

namespace GlazeShell.App;

internal sealed partial class WorkspaceModule
{
    private bool _restoring;

    private static UserSettings ApplyStyle(UserSettings current, Space space) =>
        UserSettingsEditor.With(current, themeMode: space.Mode,
            accentId: space.Accent, clearAccent: space.Accent is null, dockPinnedApps: space.Pins,
            explorerFavorites: space.Folders, dockSizePercent: space.Size, dockTransparency: space.DockGlass,
            topBarTransparency: space.BarGlass, dockMatte: space.DockMatte, topBarMatte: space.BarMatte,
            baseColorId: space.BaseColor, clearBaseColor: space.Wallpaper.HasValue && space.BaseColor is null,
            finish: space.Finish, transparencyEnabled: space.Transparency,
            glazeWallpaperEnabled: space.Wallpaper, magnification: space.Magnification, popupSpeed: space.PopupSpeed);

    private async Task<int> LaunchMissingAsync(Space space)
    {
        var catalog = await _catalog.DiscoverAsync();
        var started = 0;
        var launched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var placement in space.Windows)
        {
            if (!_active || started >= 20) break;
            if (!launched.Add(placement.Application)) continue;
            var app = catalog.FirstOrDefault(candidate => candidate.IsLaunchable &&
                string.IsNullOrWhiteSpace(candidate.Arguments) &&
                string.Equals(candidate.ExecutablePath, placement.Application, StringComparison.OrdinalIgnoreCase));
            if (app is null || await _launcher.IsRunningAsync(app.Id) || !_active) continue;
            if ((await _launcher.LaunchAsync(app.Id)).Started) started++;
        }
        if (started == 0) return 0;
        for (var attempt = 0; attempt < 12 && _active; attempt++)
        {
            await Task.Delay(350);
            var open = await Task.Run(WorkspaceWindows.Capture);
            if (launched.All(path => open.Any(w => string.Equals(w.Application, path, StringComparison.OrdinalIgnoreCase)))) break;
        }
        return started;
    }
}
