using NUnit.Framework;

// EnemyMovement.SteadiedSpeed: a shot slows them to Shot Slow Factor of the speed they asked for until Shot Slow Time
// has passed, so Ruby gains ground each time they fire on the run.
public class SteadyForShotTests
{
    [Test]
    public void WithinTheSteadyTheSpeedIsSlowed() =>
        Assert.AreEqual(7f, EnemyMovement.SteadiedSpeed(10f, now: 1.1f, steadyUntil: 1.25f, factor: 0.7f), 1e-4f);

    [Test]
    public void OnceTheSteadyEndsTheSpeedIsFull() =>
        Assert.AreEqual(10f, EnemyMovement.SteadiedSpeed(10f, now: 1.25f, steadyUntil: 1.25f, factor: 0.7f), 1e-4f);

    [Test]
    public void WithNoShotTheSpeedIsFull() =>
        Assert.AreEqual(10f, EnemyMovement.SteadiedSpeed(10f, now: 0f, steadyUntil: float.NegativeInfinity, factor: 0.7f), 1e-4f);

    [Test]
    public void AFactorOfOneNeverSlows() =>
        Assert.AreEqual(10f, EnemyMovement.SteadiedSpeed(10f, now: 1.1f, steadyUntil: 1.25f, factor: 1f), 1e-4f);
}
