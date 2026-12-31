using GlazeShell.Windows.SystemStatus;
using GlazeShell.App.Theming;
using GlazeShell.Windows.WindowManagement;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace GlazeShell.App;

internal sealed partial class AlertBanner : Window
{
    private readonly ThemeApplicator _themes;
    private readonly DispatcherQueueTimer _timer;
    private readonly nint _handle;
    private bool _hovered;

    internal AlertBanner(ThemeApplicator themes)
    {
        _themes = themes;
        InitializeComponent();
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        OverlayWindow.MakeTopMostToolWindow(_handle);
        OverlayWindow.SetNonActivating(_handle, true);
        OverlayWindow.UseRoundedCorners(_handle);
        _timer = DispatcherQueue.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Dismiss();
        Closed += (_, _) => _timer.StopManaged();
    }

    internal void Present(string title)
    {
        _timer.StopManaged();
        Summary.Text = title;
        _themes.ApplyFromSettings(Root);
        var area = DisplayArea.Primary.WorkArea;
        var scale = OverlayWindow.GetScaleFactor(_handle);
        int Pixels(int value) => (int)Math.Round(value * scale);
        var width = Math.Min(Pixels(360), area.Width - Pixels(32));
        AppWindow.MoveAndResize(new RectInt32(area.X + area.Width - width - Pixels(16),
            area.Y + Math.Max(0, area.Height - Pixels(202)), width, Pixels(94)));
        OverlayWindow.ShowWithoutActivation(_handle);
        TopBarPopupMotion.Show(Root, _themes.ReduceMotion, slide: false);
        _timer.Interval = NotificationPreferences.Duration;
        if (!_hovered) _timer.StartManaged();
    }

    internal void Dismiss()
    {
        _timer.StopManaged();
        _hovered = false;
        AppWindow.Hide();
    }

    private void OnEnter(object sender, PointerRoutedEventArgs args)
    {
        _hovered = true;
        _timer.StopManaged();
    }

    private void OnExit(object sender, PointerRoutedEventArgs args)
    {
        _hovered = false;
        _timer.StartManaged();
    }

    private void OnDismiss(object sender, RoutedEventArgs args) => Dismiss();
}
