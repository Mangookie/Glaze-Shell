using GlazeShell.Core.Models;
using GlazeShell.Data.Persistence;

namespace GlazeShell.Data.Tests;

[TestClass]
public sealed class WidgetStoreTests
{
    [TestMethod]
    public void FitKeepsOriginalLayoutForMonitorReconnect()
    {
        var original = new DesktopWidget { X = 1020, Y = -3, Width = 480, Height = 200 };
        var fitted = original.Fit(400, 160);
        Assert.AreEqual(0d, fitted.X);
        Assert.AreEqual(0d, fitted.Y);
        Assert.AreEqual(400d, fitted.Width);
        Assert.AreEqual(160d, fitted.Height);
        Assert.AreEqual(1020d, original.X);
    }

    [TestMethod]
    public void SnappingIsOptionalAndClampedAfterRounding()
    {
        var w = new DesktopWidget { X = 26, Y = 26 };
        Assert.AreEqual(32d, w.Fit(800, 600, true).X);
        Assert.AreEqual(30d, w.Fit(330, 600, true).X);
        Assert.AreEqual(26d, (w with { Snap = false }).Fit(800, 600, true).Y);
    }

    [TestMethod]
    public void MultipleInstancesSurviveReplacement()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new WidgetStore(directory.FullName);
            Assert.IsEmpty(store.Load());
            var first = new DesktopWidget { Kind = WidgetKind.Note, Content = "План", Locked = true };
            var second = first with { Content = "Работа", Finish = WidgetFinish.Frameless, Monitor = "2" };
            store.Save([first]);
            store.Save([first, second]);
            CollectionAssert.AreEqual(new[] { first, second }, store.Load());
        }
        finally { directory.Delete(true); }
    }
}
