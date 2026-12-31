namespace GlazeShell.Core.Workspaces;

public enum RuleTrigger
{
    Foreground, Running, FullScreen, Presentation, Battery, Saver, ExternalDisplay, Headphones, DisplayConnected
}

[Flags]
public enum RuleAction
{
    None = 0, HideDock = 1, HideBar = 2, Quiet = 4, ReduceEffects = 8, Headphones = 16
}

public sealed record AutomationRule(RuleTrigger Trigger, string Process, RuleAction Actions, string? Space)
{
    public bool IsValid() => Enum.IsDefined(Trigger) && (Actions & ~(RuleAction.HideDock | RuleAction.HideBar |
        RuleAction.Quiet | RuleAction.ReduceEffects | RuleAction.Headphones)) == 0 &&
        (Actions != RuleAction.None || !string.IsNullOrWhiteSpace(Space)) &&
        (Trigger is not (RuleTrigger.Foreground or RuleTrigger.Running or RuleTrigger.DisplayConnected) ||
            !string.IsNullOrWhiteSpace(Process) && Process.Length <= 100 && !Process.Any(char.IsControl));

    public bool Matches(RuleInputs input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return IsValid() && Trigger switch
        {
            RuleTrigger.Foreground => string.Equals(Process, input.Foreground, StringComparison.OrdinalIgnoreCase),
            RuleTrigger.Running => input.Running.Contains(Process, StringComparer.OrdinalIgnoreCase),
            RuleTrigger.FullScreen => input.FullScreen,
            RuleTrigger.Presentation => input.Presentation,
            RuleTrigger.Battery => input.Battery,
            RuleTrigger.Saver => input.Saver,
            RuleTrigger.ExternalDisplay => input.ExternalDisplay,
            RuleTrigger.DisplayConnected => input.Displays?.Contains(Process, StringComparer.OrdinalIgnoreCase) == true,
            RuleTrigger.Headphones => input.Headphones,
            _ => false
        };
    }
}

public sealed record RuleInputs(string Foreground, IReadOnlyList<string> Running, bool FullScreen, bool Presentation,
    bool Battery, bool Saver, bool ExternalDisplay, bool Headphones, IReadOnlyList<string>? Displays = null);

public readonly record struct AutomationPlan(RuleAction Actions, string? Space)
{
    public static AutomationPlan Evaluate(IEnumerable<AutomationRule> rules, RuleInputs input)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(input);
        var actions = RuleAction.None;
        string? selected = null;
        foreach (var rule in rules)
        {
            if (!rule.Matches(input)) continue;
            actions |= rule.Actions;
            selected ??= rule.Space;
        }
        return new(actions, selected);
    }
}
