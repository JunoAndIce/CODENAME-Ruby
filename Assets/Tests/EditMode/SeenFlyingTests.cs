using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// What an enemy makes of a thing they saw fly (spec 2026-12-19-seen-flying): they search where it was thrown from. A body
/// thrown at 72 m/s crossed a room between two of their scans and was only ever "found" lying in it.
/// </summary>
public class SeenFlyingTests
{
    private readonly List<Object> _made = new();
    private StimulusRules _rulesBefore;

    [SetUp]
    public void SetUp()
    {
        _rulesBefore = Stimuli.Rules;
        var rules = ScriptableObject.CreateInstance<StimulusRules>();   // Notice Speed 4, Origin Lifetime 5
        _made.Add(rules);
        Stimuli.Configure(rules);
    }

    [TearDown]
    public void TearDown()
    {
        Stimuli.Configure(_rulesBefore);
        foreach (Object made in _made) Object.DestroyImmediate(made);
        _made.Clear();
    }

    private T Make<T>(string name) where T : Component
    {
        var made = new GameObject(name);
        _made.Add(made);
        return made.AddComponent<T>();
    }

    private static FlightPoint At(float x, float speed, float time) => new(new Vector3(x, 0f, 0f), speed, time);

    // ---- the path -----------------------------------------------------------------------

    [Test]
    public void AThrownBodyRemembersThePathItFlew()
    {
        var body = Make<Rigidbody>("Crate");
        body.useGravity = false;
        Disturbance.Stamp(body, Vector3.zero, Disturbance.NewThrow());
        body.linearVelocity = new Vector3(70f, 0f, 0f);
        for (int i = 0; i < 5; i++)
        {
            body.position = new Vector3(i * 1.4f, 0f, 0f);
            body.transform.position = body.position;
            Disturbance.Track(body, 10f + i * 0.02f);
        }

        IReadOnlyList<FlightPoint> flight = Disturbance.FlightOf(body);
        Assert.AreEqual(5, flight.Count);
        Assert.AreEqual(0f, flight[0].Position.x, 1e-3f);
        Assert.AreEqual(5.6f, flight[4].Position.x, 1e-3f);
        Assert.AreEqual(70f, flight[4].Speed, 1e-3f);
    }

    [Test]
    public void ThePathIsOnlyWhereItWentFastAndNotLongAgo()
    {
        var body = Make<Rigidbody>("Crate");
        Disturbance.Stamp(body, Vector3.zero, Disturbance.NewThrow());
        body.linearVelocity = new Vector3(70f, 0f, 0f);
        Disturbance.Track(body, 10f);
        body.linearVelocity = new Vector3(1f, 0f, 0f);
        Disturbance.Track(body, 10.02f);
        Assert.AreEqual(1, Disturbance.FlightOf(body).Count, "at rest or nearly, it isn't flying");
        Disturbance.Track(body, 12f);
        Assert.AreEqual(0, Disturbance.FlightOf(body).Count, "what it did two seconds ago is past seeing");
    }

    [Test]
    public void ABodyNobodyThrewHasNoPath() =>
        Assert.AreEqual(0, Disturbance.FlightOf(Make<Rigidbody>("Crate")).Count);

    [Test]
    public void TheyCatchItAnywhereOnItsPathSinceTheirLastScan()
    {
        // In view only between 4 and 6 m, which it crossed between two scans.
        var flight = new List<FlightPoint> { At(0f, 70f, 1.00f), At(5f, 70f, 1.08f), At(14f, 30f, 1.2f) };
        Assert.IsTrue(EnemySenses.TryFastestSeen(flight, 1f, p => p.x is > 4f and < 6f, out FlightPoint seen));
        Assert.AreEqual(5f, seen.Position.x);
    }

    [Test]
    public void TheyJudgeItByTheFastestTheySawItGo()
    {
        var flight = new List<FlightPoint> { At(0f, 90f, 1f), At(5f, 70f, 1.1f), At(6f, 8f, 1.2f) };
        Assert.IsTrue(EnemySenses.TryFastestSeen(flight, 1f, p => p.x > 4f, out FlightPoint seen));
        Assert.AreEqual(70f, seen.Speed, "90 was out of view, and 8 is only how it ended");
    }

    [Test]
    public void ThePathBeforeTheirLastScanIsNotSeenAgain()
    {
        var flight = new List<FlightPoint> { At(5f, 70f, 1f), At(14f, 70f, 1.2f) };
        Assert.IsFalse(EnemySenses.TryFastestSeen(flight, 1.1f, p => p.x < 6f, out _));
    }

    // ---- what it's worth ----------------------------------------------------------------

    private static Incident Seen(Component thing, int throwId, StimulusKind kind = StimulusKind.MovingObject) =>
        new(Vector3.zero, StimulusResponse.SearchForProblem, 1, kind: kind, source: thing, throwId: throwId);

    [Test]
    public void ACrateSeenFlyingFromAThrowMovesASearch()
    {
        var crate = Make<Rigidbody>("Crate");
        Assert.IsTrue(EnemyReactions.IsSerious(Seen(crate, throwId: 7)));
        Assert.IsFalse(EnemyReactions.IsSerious(Seen(crate, throwId: 0)), "nothing shows where it came from");
    }

    [Test]
    public void TheThudOfAThrowIsOnlyASound()
    {
        var crate = Make<Rigidbody>("Crate");
        Assert.IsFalse(EnemyReactions.IsSerious(Seen(crate, throwId: 7, kind: StimulusKind.Impact)));
    }

    // ---- what follows from the same throw -----------------------------------------------

    [Test]
    public void TheThudsOfAThrowTheyFollowTellThemNothingNew()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowFollowed(7, null, 10f);
        Assert.IsTrue(memory.IsFollowingThrow(7, 11f, 5f));
        Assert.IsFalse(memory.IsFollowingThrow(8, 11f, 5f), "another throw");
        Assert.IsFalse(memory.IsFollowingThrow(7, 16f, 5f), "the same hold, long after: she still has it, and it's news");
    }

    [Test]
    public void NoThrowIsNeverFollowed()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowFollowed(0, null, 10f);
        Assert.IsFalse(memory.IsFollowingThrow(0, 11f, 5f));
    }

    [Test]
    public void TheBodyOfOneTheySawThrownIsNoNewFind()
    {
        var thrown = Make<EnemyController>("Thrown");
        var hit = Make<EnemyController>("Hit by them");
        var memory = new EnemyMemory();
        memory.NoteThrowFollowed(7, thrown, 10f);

        Assert.IsTrue(memory.KnowsBody(thrown, killedByThrow: 7));
        Assert.IsFalse(memory.KnowsBody(hit, killedByThrow: 7), "someone else it killed is a find of its own");
        Assert.IsFalse(memory.KnowsBody(thrown, killedByThrow: 9), "they got up, and something else killed them");
        Assert.IsFalse(memory.KnowsBody(thrown, killedByThrow: 0), "they got up, and something else killed them");
    }

    [Test]
    public void ABodyOnceFoundStaysKnown()
    {
        var body = Make<EnemyController>("Body");
        var memory = new EnemyMemory();
        memory.RememberBody(body);
        Assert.IsTrue(memory.KnowsBody(body, killedByThrow: 0));
    }
}
