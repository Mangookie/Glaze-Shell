using GlazeShell.Core.Workspaces;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GlazeShell.Core.Tests;

[TestClass]
public sealed class AutomationTests
{
    private static RuleInputs Idle => new("", [], false, false, false, false, false, false);

    [TestMethod]
    public void PopupDismissalRespectsFocusAndDrag()
    {
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanDismiss(800, false, false));
        Assert.IsTrue(GlazeShell.Core.Display.PopupPolicy.CanDismiss(801, false, false));
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanDismiss(5000, true, false));
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanDismiss(5000, false, true));
        Assert.IsTrue(GlazeShell.Core.Display.PopupPolicy.CanReturnFocus(true, false, true));
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanReturnFocus(false, false, true));
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanReturnFocus(true, true, true));
        Assert.IsFalse(GlazeShell.Core.Display.PopupPolicy.CanReturnFocus(true, false, false));
    }

    [TestMethod]
    public void DisposalWhileSuspendedPreventsRestart()
    {
        var running = 0;
        var module = new ModuleLifetime(() => running++, () => running--);
        module.Initialize();
        Assert.AreEqual(ModuleState.Ready, module.State);
        module.Start();
        module.Suspend();
        module.Dispose();
        module.Resume();
        Assert.AreEqual(0, running);
        Assert.AreEqual(ModuleState.Disposed, module.State);
    }

    [TestMethod]
    public void ModuleDoesNotRestartAfterStopOrDisposal()
    {
        var starts = 0;
        var stops = 0;
        var module = new ModuleLifetime(() => starts++, () => stops++);
        module.Start();
        module.Start();
        module.Suspend();
        module.Suspend();
        module.Resume();
        module.Stop();
        module.Resume();
        module.Dispose();
        module.Dispose();
        Assert.AreEqual(2, starts);
        Assert.AreEqual(2, stops);
        Assert.Throws<ObjectDisposedException>(module.Start);
    }

    [TestMethod]
    public void DisplayRuleRequiresTheNamedScreen()
    {
        var rule = new AutomationRule(RuleTrigger.DisplayConnected, "DISPLAY2", RuleAction.None, "Office");
        Assert.IsFalse(rule.Matches(Idle with { ExternalDisplay = true, Displays = ["DISPLAY1", "DISPLAY3"] }));
        Assert.IsTrue(rule.Matches(Idle with { Displays = ["display2"] }));
        Assert.IsFalse(rule.Matches(Idle));
    }

    [TestMethod]
    public void OverlapCombinesActionsAndRespectsPriority()
    {
        AutomationRule[] rules = [new(RuleTrigger.Running, "Game", RuleAction.Quiet, "Games"),
            new(RuleTrigger.Battery, "", RuleAction.ReduceEffects, "Travel")];
        var input = Idle with { Running = ["game"], Battery = true };
        Assert.AreEqual(new AutomationPlan(RuleAction.Quiet | RuleAction.ReduceEffects, "Games"),
            AutomationPlan.Evaluate(rules, input));
        Assert.AreEqual(new AutomationPlan(RuleAction.ReduceEffects, "Travel"),
            AutomationPlan.Evaluate(rules, input with { Running = [] }));
        Assert.AreEqual(default, AutomationPlan.Evaluate(rules, Idle));
    }

    [TestMethod]
    public void ForegroundRequiresExactNameAndRejectsEmptyOrInvalidRules()
    {
        var input = Idle with { Foreground = "Code" };
        var rule = new AutomationRule(RuleTrigger.Foreground, "code", RuleAction.HideDock, null);
        Assert.IsTrue(rule.Matches(input));
        Assert.IsFalse(rule.Matches(input with { Foreground = "CodeHelper" }));
        Assert.IsFalse((rule with { Process = "" }).IsValid());
        Assert.IsFalse((rule with { Actions = (RuleAction)128 }).IsValid());
    }
}
