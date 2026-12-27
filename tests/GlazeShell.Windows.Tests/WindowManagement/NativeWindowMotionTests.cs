using System.Runtime.InteropServices;
using GlazeShell.Windows.Switching;
using GlazeShell.Windows.Win32;
using GlazeShell.Windows.WindowManagement;

namespace GlazeShell.Windows.Tests.WindowManagement;

[TestClass]
[DoNotParallelize]
public sealed class NativeWindowMotionTests
{
    [TestMethod]
    public void FirstWindowFallbackRevealsTheSameIconicWindowAndIgnoresInvalidProcess()
    {
        Assert.AreEqual(default, NativeWindowMotion.FindNewLaunchWindow(0));
        using var sample = new Win32TestWindow("Glaze first launch test");
        var identity = PreviewWindowIdentity.Read(sample.Handle);
        Assert.IsTrue(User32.ShowWindowAsync(sample.Handle, User32.SwMinimize));
        Assert.IsTrue(SpinWait.SpinUntil(() => DesktopThumbnail.IsMinimizedSource(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsFalse(NativeWindowMotion.ShowLaunchWindow(identity with { ThreadId = identity.ThreadId + 1 }, false));
        Assert.IsTrue(NativeWindowMotion.ShowLaunchWindow(identity, false));
        Assert.IsTrue(SpinWait.SpinUntil(() => !User32.IsIconic(sample.Handle) &&
            User32.IsWindowVisible(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsTrue(identity.Exists);
        Assert.IsFalse(NativeWindowMotion.ShowLaunchWindow(identity, true));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void DockHandoffKeepsTheSameWindowAndRestoresItsBounds(bool maximized, bool borderlessFullscreen)
    {
        using var sample = new Win32TestWindow("Glaze Genie test");
        Assert.IsTrue(OverlayWindow.TryGetWindowBounds(sample.Handle, out var initial));
        if (maximized)
        {
            var normal = initial;
            Assert.IsTrue(User32.ShowWindowAsync(sample.Handle, User32.SwMaximize));
            // Windows can flip IsZoomed before applying the new rectangle.
            Assert.IsTrue(SpinWait.SpinUntil(() => User32.IsZoomed(sample.Handle) &&
                OverlayWindow.TryGetWindowBounds(sample.Handle, out initial) && initial != normal, TimeSpan.FromSeconds(2)));
        }
        if (borderlessFullscreen)
        {
            var monitor = User32.MonitorFromWindow(sample.Handle, User32.MonitorDefaultToNearest);
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            Assert.IsTrue(User32.GetMonitorInfoW(monitor, ref info));
            const int visiblePopup = unchecked((int)0x9000_0000);
            _ = User32.SetWindowLongPtr(sample.Handle, User32.GwlStyle, visiblePopup);
            var area = info.Monitor;
            initial = new PixelRect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
            Assert.IsTrue(User32.SetWindowPos(sample.Handle, 0, initial.X, initial.Y, initial.Width, initial.Height,
                User32.SwpNoActivate | User32.SwpNoZOrder | User32.SwpFrameChanged));
        }
        var identity = PreviewWindowIdentity.Read(sample.Handle);
        Assert.IsTrue(NativeWindowMotion.TryQueueDockMinimize(identity));
        Assert.IsTrue(SpinWait.SpinUntil(() => User32.IsIconic(sample.Handle) &&
            User32.IsWindowVisible(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsFalse(NativeWindowMotion.TryQueueDockMinimize(identity));
        Assert.IsFalse(NativeWindowMotion.RequiresSystemRestore(identity));
        Assert.IsTrue(NativeWindowMotion.RequiresSystemRestore(identity with { ThreadId = identity.ThreadId + 1 }));

        // An iconic window must not be treated as activated, even if a restore is about to be queued.
        Assert.IsFalse(NativeWindowMotion.IsDockRestoreComplete(identity));
        Assert.IsFalse(NativeWindowMotion.TryQueueDockRestore(identity with { ThreadId = identity.ThreadId + 1 }, out _));
        Assert.IsTrue(NativeWindowMotion.TryQueueDockRestore(identity, out var nativeAnimationMayPlay));
        if (!maximized) Assert.IsFalse(nativeAnimationMayPlay, "Ordinary restores do not hide the target.");
        var finalBounds = default(PixelRect);
        if (!SpinWait.SpinUntil(() => OverlayWindow.TryGetWindowBounds(sample.Handle, out finalBounds) &&
            finalBounds == initial && User32.IsWindowVisible(sample.Handle), TimeSpan.FromSeconds(2)))
        {
            Assert.Fail($"Placement did not settle. Initial {initial}; final {finalBounds}; maximized {User32.IsZoomed(sample.Handle)}; iconic {User32.IsIconic(sample.Handle)}.");
        }
        Assert.IsFalse(NativeWindowMotion.TryQueueDockRestore(identity, out _));
        Assert.AreEqual(maximized, User32.IsZoomed(sample.Handle));
        Assert.IsTrue(identity.Exists);
    }

    [TestMethod]
    public void IsolatedMinimizeCanStartWhenTheRealWindowIsHiddenBeforeItBecomesIconic()
    {
        using var sample = new Win32TestWindow("Glaze Genie hidden handoff");
        var identity = PreviewWindowIdentity.Read(sample.Handle);
        Assert.IsFalse(NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: true));
        Assert.IsTrue(User32.ShowWindowAsync(sample.Handle, User32.SwHide));
        Assert.IsTrue(SpinWait.SpinUntil(() => !User32.IsWindowVisible(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsTrue(NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: true));
        Assert.IsFalse(NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: false));
        Assert.IsFalse(NativeWindowMotion.IsMinimizeVisualReady(identity with { ThreadId = identity.ThreadId + 1 },
            isolated: true));
        Assert.IsTrue(User32.ShowWindowAsync(sample.Handle, 7));
        Assert.IsTrue(SpinWait.SpinUntil(() => User32.IsIconic(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsTrue(NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: true));
        Assert.IsTrue(NativeWindowMotion.IsMinimizeVisualReady(identity, isolated: false));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SystemRestoreUsesOneNativeRequestAndPreservesMaximizedState(bool maximized)
    {
        using var sample = new Win32TestWindow("Glaze system restore test");
        var identity = PreviewWindowIdentity.Read(sample.Handle);
        if (maximized)
        {
            Assert.IsTrue(User32.ShowWindowAsync(sample.Handle, User32.SwMaximize));
            Assert.IsTrue(SpinWait.SpinUntil(() => User32.IsZoomed(sample.Handle), TimeSpan.FromSeconds(2)));
        }
        Assert.IsTrue(NativeWindowMotion.TryQueueDockMinimize(identity));
        Assert.IsTrue(SpinWait.SpinUntil(() => User32.IsIconic(sample.Handle), TimeSpan.FromSeconds(2)));
        Assert.IsFalse(NativeWindowMotion.TryQueueSystemRestore(identity with { ThreadId = identity.ThreadId + 1 }));
        Assert.IsTrue(NativeWindowMotion.TryQueueSystemRestore(identity));
        Assert.IsTrue(SpinWait.SpinUntil(() => !User32.IsIconic(sample.Handle) && User32.IsWindowVisible(sample.Handle),
            TimeSpan.FromSeconds(2)));
        Assert.AreEqual(maximized, User32.IsZoomed(sample.Handle));
        Assert.IsFalse(NativeWindowMotion.TryQueueSystemRestore(identity));
    }

    [TestMethod]
    public void FocusHandoffRejectsObsoleteInputAndWrongWindowIdentity()
    {
        using var sample = new Win32TestWindow("Glaze Genie foreground guard");
        var identity = PreviewWindowIdentity.Read(sample.Handle);
        var consulted = false;
        Assert.IsFalse(NativeWindowMotion.FocusRestoredWindow(identity with { ThreadId = identity.ThreadId + 1 },
            () => { consulted = true; return true; }));
        Assert.IsFalse(consulted);
        Assert.IsFalse(NativeWindowMotion.FocusRestoredWindow(identity, () => false));
        Assert.IsTrue(identity.Exists);
        Assert.IsFalse(User32.IsIconic(sample.Handle));
    }
}
