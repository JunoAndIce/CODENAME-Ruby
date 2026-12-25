using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// What Ruby went out of sight behind: an object (always held) or a wall (held only when she hid there), and how that
/// joins a sighting its hearers already have. The time is the sighting's, so a plain "newer wins" would drop it.
/// </summary>
public class BehindObjectTests
{
    private readonly List<GameObject> _made = new();

    [TearDown]
    public void CleanUp()
    {
        foreach (GameObject go in _made) Object.DestroyImmediate(go);
        _made.Clear();
    }

    private Collider Box(string name, GameObject parent = null)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.transform.position = new Vector3(5000f, 0f, 5000f);
        if (parent != null) go.transform.SetParent(parent.transform);
        go.name = name;
        _made.Add(go);
        return go.GetComponent<Collider>();
    }

    private static RubyFact Seen(float time, Collider behind = null, Knowledge source = Knowledge.Seen) =>
        new(new Vector3(1f, 0f, 2f), time, source, Vector3.forward, behind);

    [Test] public void APlainColliderIsAWall() => Assert.IsFalse(HidingPocket.IsObject(Box("wall")));

    [Test]
    public void AMarkedFixtureIsAnObject()
    {
        Collider pillar = Box("pillar");
        pillar.gameObject.AddComponent<Fixture>();
        Assert.IsTrue(HidingPocket.IsObject(pillar));
    }

    [Test]
    public void APartOfAMarkedFixtureIsAnObject()
    {
        GameObject arch = new("arch");
        _made.Add(arch);
        arch.AddComponent<Fixture>();
        Assert.IsTrue(HidingPocket.IsObject(Box("post", arch)));
    }

    [Test]
    public void ALoosePropIsAnObject()
    {
        Collider crate = Box("crate");
        crate.gameObject.AddComponent<Rigidbody>().isKinematic = true;
        crate.gameObject.AddComponent<GridObstacle>().enabled = false;
        Assert.IsTrue(HidingPocket.IsObject(crate));
    }

    [Test]
    public void WhatHidHerTravelsWithTheSighting()
    {
        Collider crate = Box("crate");
        Assert.AreSame(crate, Seen(3f, crate).WithSource(Knowledge.Told).Behind);
    }

    [Test]
    public void WhatHidHerJoinsTheSightingTheyHave()
    {
        Collider crate = Box("crate");
        var memory = new EnemyMemory();
        memory.Learn(Seen(3f));
        memory.Learn(Seen(3f, crate, Knowledge.Told));
        Assert.IsTrue(memory.TryGetNewestRed(IntelSnapshot.Empty, out RubyFact fact));
        Assert.AreSame(crate, fact.Behind);
        Assert.AreEqual(Knowledge.Seen, fact.Source, "they saw it themselves, whoever told them what hid her");
    }

    [Test]
    public void AnObjectReplacesAWallButNotTheOtherWayRound()
    {
        Collider wall = Box("wall"), pillar = Box("pillar");
        pillar.gameObject.AddComponent<Fixture>();
        Assert.IsTrue(Seen(3f, pillar).AddsBehindTo(Seen(3f, wall)));
        Assert.IsFalse(Seen(3f, wall).AddsBehindTo(Seen(3f, pillar)));
    }

    [Test]
    public void WhatHidHerThenDoesNotJoinANewerSighting()
    {
        var memory = new EnemyMemory();
        memory.Learn(Seen(4f));
        memory.Learn(Seen(3f, Box("crate")));
        memory.TryGetNewestRed(IntelSnapshot.Empty, out RubyFact fact);
        Assert.AreEqual(4f, fact.Time);
        Assert.IsTrue(fact.Behind == null);
    }

    [Test]
    public void ANewSightingForgetsWhatHidHerBefore()
    {
        var memory = new EnemyMemory();
        memory.Learn(Seen(3f, Box("crate")));
        memory.Learn(Seen(4f));
        memory.TryGetNewestRed(IntelSnapshot.Empty, out RubyFact fact);
        Assert.IsTrue(fact.Behind == null);
    }
}
