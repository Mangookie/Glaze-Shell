using GlazeShell.Core.Recovery;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GlazeShell.Core.Tests;

[TestClass]
public sealed class LoginTests
{
    [TestMethod]
    public void SecondaryPanelsRespectDisconnectAndPrimaryFallback()
    {
        string[] selected = ["A", "B", "C", "b"];
        CollectionAssert.AreEqual(new List<string> { "A" }, Core.Display.PanelDisplays.Additional(["A", "B"], "A", "B", selected));
        Assert.IsEmpty(Core.Display.PanelDisplays.Additional(["A"], "A", "B", selected));
        CollectionAssert.AreEqual(new List<string> { "B", "C" }, Core.Display.PanelDisplays.Additional(["A", "B", "C"], "A", null, selected));
    }

    [TestMethod]
    public void LoginIsExplicitAndDoesNotMaskRecovery()
    {
        Assert.IsFalse(RecoveryCommandLine.Parse([]).Login);
        var launch = RecoveryCommandLine.Parse(["--login", "--safe-mode"]);
        Assert.IsTrue(launch.Login);
        Assert.IsTrue(launch.SafeMode);
        Assert.IsEmpty(launch.UnknownArguments);
        Assert.IsFalse(RecoveryCommandLine.Parse(["--login=yes"]).Login);
    }
}
