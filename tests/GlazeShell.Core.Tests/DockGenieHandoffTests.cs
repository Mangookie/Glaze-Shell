using GlazeShell.Core.Display;

namespace GlazeShell.Core.Tests;

[TestClass]
public sealed class DockGenieHandoffTests
{
    [TestMethod]
    public void RestoreTravelsOnceFromTileToWindowWithSofterEndpoints()
    {
        var previous = DockGenieHandoff.RestorePhase(-1);
        Assert.AreEqual(1d, previous);
        for (var i = 1; i <= 100; i++)
        {
            var phase = DockGenieHandoff.RestorePhase(i / 100d);
            Assert.IsLessThan(previous, phase);
            previous = phase;
        }
        Assert.AreEqual(0d, previous);
        Assert.AreEqual(0d, DockGenieHandoff.RestorePhase(2));
        Assert.IsGreaterThan(.95, DockGenieHandoff.RestorePhase(.05));
        Assert.IsLessThan(.05, DockGenieHandoff.RestorePhase(.95));
    }

    [TestMethod]
    public void NativeMinimizeBlendsFromTheFirstFrameAndDoesNotWaitThenReplay()
    {
        Assert.IsTrue(DockGenieHandoff.TryMinimizeFrame(0, true, out var first, out var firstOpacity));
        Assert.AreEqual(0, first);
        Assert.IsGreaterThan(0, firstOpacity);
        Assert.IsTrue(DockGenieHandoff.TryMinimizeFrame(32, true, out var next, out var nextOpacity));
        Assert.IsGreaterThan(first, next);
        Assert.IsGreaterThan(firstOpacity, nextOpacity);
        Assert.IsLessThan(1, nextOpacity);
        Assert.IsTrue(DockGenieHandoff.TryMinimizeFrame(64, true, out _, out var fullOpacity));
        Assert.AreEqual(1, fullOpacity);
        Assert.IsFalse(DockGenieHandoff.TryMinimizeFrame(WindowGenieMotion.DurationMs, true, out _, out _));
    }

    [TestMethod]
    public void DelayedFramesCannotSkipMostOfTheVisibleMotion()
    {
        Assert.AreEqual(16d, DockGenieHandoff.AdvanceVisibleTime(0, 16));
        Assert.AreEqual(58d, DockGenieHandoff.AdvanceVisibleTime(16, 198));
        Assert.AreEqual(58d, DockGenieHandoff.AdvanceVisibleTime(58, -1));
    }

    [TestMethod]
    public void DockOwnedMinimizeStartsEvenIfTheFirstReadyFrameWasDelayed()
    {
        Assert.IsFalse(DockGenieHandoff.ShouldAbortMinimizeStart(true, true, 0, 280));
        Assert.IsFalse(DockGenieHandoff.ShouldAbortMinimizeStart(true, true, 0, 600));
        Assert.IsFalse(DockGenieHandoff.ShouldAbortMinimizeStart(true, false, 0, 280));
        Assert.IsTrue(DockGenieHandoff.ShouldAbortMinimizeStart(true, false, 0, 500));
        Assert.IsTrue(DockGenieHandoff.ShouldAbortMinimizeStart(false, true, 120, 20));
    }

    [TestMethod]
    public void FullEffectRemainsWhenNativeMotionIsOff()
    {
        Assert.IsTrue(DockGenieHandoff.TryMinimizeFrame(0, false, out var progress, out var opacity));
        Assert.AreEqual(0, progress);
        Assert.AreEqual(1, opacity);
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(30, 25, false));
        Assert.IsTrue(DockGenieHandoff.ShouldReleaseRestoreFrame(85, 65, false));
    }

    [TestMethod]
    public void TheOpaqueRestoreFrameIsRemovedOnceAfterNativeSettling()
    {
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(190, 130, true));
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(250, 10, true));
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(280, 100, true));
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(340, 24, true));
        Assert.IsTrue(DockGenieHandoff.ShouldReleaseRestoreFrame(340, 80, true));
        Assert.IsFalse(DockGenieHandoff.ShouldReleaseRestoreFrame(400, null, true));
        Assert.IsTrue(DockGenieHandoff.ShouldReleaseRestoreFrame(420, null, true));
    }

    [TestMethod]
    public void RestorePositionAllowsInvisibleResizeBordersButNotADifferentWindowSizeOrScreen()
    {
        Assert.IsTrue(DockGenieHandoff.IsSamePlacement(-1920, 0, 1920, 1080, -1912, 8, 1904, 1064));
        Assert.IsFalse(DockGenieHandoff.IsSamePlacement(-1920, 0, 1920, 1080, 0, 0, 1920, 1080));
        Assert.IsFalse(DockGenieHandoff.IsSamePlacement(0, 0, 1920, 1080, 0, 0, 1536, 864));
    }

    [TestMethod]
    public void LandingAcquiresFocusOnceAndNeverReclaimsItAfterUserIntervention()
    {
        Assert.IsTrue(DockGenieHandoff.ShouldRetryLandingFocus(40, true, true, true, false));
        Assert.IsTrue(DockGenieHandoff.ShouldRetryLandingFocus(90, true, true, true, false));
        Assert.IsFalse(DockGenieHandoff.ShouldRetryLandingFocus(90, true, true, false, false));
        Assert.IsFalse(DockGenieHandoff.ShouldRetryLandingFocus(90, true, false, true, false));
        Assert.IsFalse(DockGenieHandoff.ShouldRetryLandingFocus(90, true, true, true, true));
        Assert.IsFalse(DockGenieHandoff.ShouldRetryLandingFocus(90, false, true, true, false));
        Assert.IsFalse(DockGenieHandoff.ShouldRetryLandingFocus(250, true, true, true, false));
    }
}
