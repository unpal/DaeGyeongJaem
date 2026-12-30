using NUnit.Framework;
using Action = RoundRules.Action;

public class RoundRulesTests
{
    [Test]
    public void SeekerBonusesLeaveEvadersUnchanged()
    {
        Assert.That(RoundRules.StaminaCost(15f, true), Is.EqualTo(10f).Within(0.001f));
        Assert.That(RoundRules.StaminaCost(15f, false), Is.EqualTo(15f));
        Assert.That(RoundRules.SprintMultiplier(true), Is.EqualTo(1.3f));
        Assert.That(RoundRules.SprintMultiplier(false), Is.EqualTo(1f));
    }

    [Test]
    public void OnlyFourDistinctButtonsCanUnlockThePortal()
    {
        int mask = 0;
        foreach (int number in new[] { 4, 1, 1, 3, 4, 0, 5 })
            mask = RoundRules.Press(mask, number);
        Assert.That(RoundRules.AllPressed(mask), Is.False);
        mask = RoundRules.Press(mask, 2);
        Assert.That(RoundRules.AllPressed(mask), Is.True);
        Assert.That(RoundRules.Press(mask, 2), Is.EqualTo(mask));
    }

    [TestCase(3, 0, false, false, false, Action.Continue)]
    [TestCase(2, 1, true, false, false, Action.OpenPortal)]
    [TestCase(1, 0, false, false, false, Action.OpenPortal)]
    [TestCase(1, 2, false, false, false, Action.OpenPortal)]
    [TestCase(0, 2, false, false, false, Action.Continue)]
    [TestCase(0, 1, true, true, false, Action.Continue)]
    [TestCase(0, 0, false, false, false, Action.Finish)]
    [TestCase(0, 0, true, true, false, Action.Finish)]
    [TestCase(1, 0, true, true, false, Action.Continue)]
    [TestCase(2, 0, false, true, false, Action.Continue)]
    [TestCase(2, 1, true, true, true, Action.Timeout)]
    [TestCase(0, 1, false, true, true, Action.Timeout)]
    public void RoundTransitions(int active, int downed, bool complete, bool open, bool expired, Action expected)
    {
        Assert.That(RoundRules.Evaluate(active, downed, complete, open, expired), Is.EqualTo(expected));
    }
}
