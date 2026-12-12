using Wynil.Core.Runtime;

namespace Wynil.Tests;

[TestClass]
public sealed class RuntimePausePolicyTests
{
    private static readonly PauseRules Everything = new(PauseWhenLocked: true, PauseOnBattery: true, ResumeAutomatically: true);

    [TestMethod]
    public void EachConditionPausesOnlyWhenItsRuleIsEnabled()
    {
        var policy = new RuntimePausePolicy();
        Assert.AreEqual(PauseReason.Locked, policy.Evaluate(new(true, true), Everything));
        Assert.AreEqual(PauseReason.Battery, policy.Evaluate(new(false, true), Everything));
        Assert.AreEqual(PauseReason.None, policy.Evaluate(new(true, true), new(false, false, true)));
    }

    [TestMethod]
    public void WithoutAutomaticResumeItWaitsForTheUser()
    {
        var policy = new RuntimePausePolicy();
        var manual = Everything with { ResumeAutomatically = false };
        Assert.AreEqual(PauseReason.None, policy.Evaluate(new(false, false), manual));
        _ = policy.Evaluate(new(true, false), manual);
        Assert.AreEqual(PauseReason.AwaitingResume, policy.Evaluate(new(false, false), manual));
        policy.Resume();
        Assert.AreEqual(PauseReason.None, policy.Evaluate(new(false, false), manual));
    }

    [TestMethod]
    public void TurningAutomaticResumeBackOnEndsTheWait()
    {
        var policy = new RuntimePausePolicy();
        _ = policy.Evaluate(new(true, false), Everything with { ResumeAutomatically = false });
        Assert.AreEqual(PauseReason.None, policy.Evaluate(new(false, false), Everything));
    }
}
