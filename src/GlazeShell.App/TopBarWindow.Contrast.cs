using GlazeShell.Core.Theming;
using GlazeShell.Windows.SystemStatus;
using GlazeShell.Windows.WindowManagement;

namespace GlazeShell.App;

public sealed partial class TopBarWindow
{
    private GlassBackdrop? _barUnderlay;
    private long _nextBarSample;

    private void ObserveBarUnderlay()
    {
        if (_closed || _reveal < 0.95 || _movingWindow != 0 || _overviewVisible ||
            !_themes.TransparencyEnabled || _themes.HighContrast || OpenPanel() is not null ||
            _screenWidth <= 0 || _scale <= 0) return;

        var now = Environment.TickCount64;
        if (now < _nextBarSample) return;
        _nextBarSample = now + 390;

        // Sampling too close to the edge caught our own popovers and flipped the
        // strip's palette. Retain the last unobstructed pane while those are open.
        var y = _screenTop + (int)Math.Round((BarHeight + 14) * _scale);
        var height = Math.Max(1, (int)Math.Round(24 * _scale));
        var xInset = (int)Math.Round(15 * _scale);
        var width = _screenWidth - 2 * xInset;
        if (width < 30) return;
        for (var i = 1; i < 6; i++)
        {
            var root = OverlayWindow.WindowAtScreenPoint(_screenLeft + xInset + width * i / 6, y + height / 2);
            if (root == _hwnd || SwitcherExcludedWindow.IsExcluded(root)) return;
        }

        var sampled = ScreenLuminance.Sample(_screenLeft + xInset, y, width, height);
        if (sampled is not { } sample) return;

        if (_barUnderlay is { } prior && prior.SimilarTo(sample)) return;
        _barUnderlay = sample;
        QueueGlassTextRefresh();
    }
}
