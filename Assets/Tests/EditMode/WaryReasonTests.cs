using NUnit.Framework;

/// <summary>An enemy turns wary once, and the log that says so must give what did it, not whatever came last.</summary>
public class WaryReasonTests
{
    [Test]
    public void WaryKeepsTheReasonThatTurnedThem()
    {
        var memory = new EnemyMemory();

        memory.BecomeWary("they heard a gunshot");
        memory.BecomeWary("they lost her in a fight");

        Assert.IsTrue(memory.Wary);
        Assert.AreEqual("they heard a gunshot", memory.WaryWhy);
    }
}
