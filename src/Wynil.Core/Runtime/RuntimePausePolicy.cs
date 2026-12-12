namespace Wynil.Core.Runtime;

public enum PauseReason { None, Locked, Battery, Fullscreen, AwaitingResume }

public readonly record struct PauseConditions(bool SessionLocked, bool OnBattery);

public readonly record struct PauseRules(bool PauseWhenLocked, bool PauseOnBattery, bool ResumeAutomatically);

/// <summary>
/// Decides whether the whole wallpaper is paused. Fullscreen is evaluated per monitor by the host,
/// because a game on one screen should not freeze the others.
/// </summary>
public sealed class RuntimePausePolicy
{
    private bool _awaitingResume;

    public PauseReason Evaluate(PauseConditions conditions, PauseRules rules)
    {
        var reason = conditions.SessionLocked && rules.PauseWhenLocked ? PauseReason.Locked
            : conditions.OnBattery && rules.PauseOnBattery ? PauseReason.Battery
            : PauseReason.None;
        if (reason != PauseReason.None)
        {
            _awaitingResume = !rules.ResumeAutomatically;
            return reason;
        }
        if (rules.ResumeAutomatically) _awaitingResume = false;
        return _awaitingResume ? PauseReason.AwaitingResume : PauseReason.None;
    }

    public void Resume() => _awaitingResume = false;
}
