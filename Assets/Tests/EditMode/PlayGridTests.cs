using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>PlayGrid: the edit-mode grid answering as it does in play, for as long as someone asks and no longer.</summary>
public class PlayGridTests
{
    private AiFloor _ai;
    private TestFloor _floor;

    [SetUp]
    public void SetUp()
    {
        _ai = new AiFloor(20f);
        _floor = _ai.Floor;
    }

    [TearDown]
    public void TearDown() => _ai.Dispose();

    private bool Reaches(Vector3 from, Vector3 to) => _floor.Grid.FloodFrom(from, 20f).TryGetDistance(to, out _);

    [Test]
    public void At_FindsTheGridOnlyInsideTheScope()
    {
        PathGrid.All.Remove(_floor.Grid);   // as edit mode leaves it
        _floor.Bake();
        using (new PlayGrid(_floor.Grid)) Assert.AreEqual(_floor.Grid, PathGrid.At(_floor.At(0f, 0f)));
        Assert.IsNull(PathGrid.At(_floor.At(0f, 0f)));
    }

    [Test]
    public void AGridAlreadyListed_StaysListedOnce()
    {
        _floor.Bake();
        using (new PlayGrid(_floor.Grid)) Assert.AreEqual(1, PathGrid.All.FindAll(grid => grid == _floor.Grid).Count);
        Assert.IsTrue(PathGrid.All.Contains(_floor.Grid));
    }

    [Test]
    public void Flood_StopsAtACrateInTheDoorway()
    {
        _floor.RoomWithCorridor();   // the 1.5 m doorway is at (0, -3)
        _floor.Prop(0f, -3f, 1.4f, 1f, 500f);
        Assert.IsTrue(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)), "without the scope the bake leaves props out");
        using (new PlayGrid(_floor.Grid)) Assert.IsFalse(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)));
        Assert.IsTrue(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)), "the scope left its marks behind");
    }

    [Test]
    public void Scope_MarksAPropThatLostItsBodyInAReload()
    {
        _floor.Bake();
        GridObstacle prop = _floor.Prop(0f, 0f, 1f, 1f, 500f);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(GridObstacle).GetField("_body", hidden).SetValue(prop, null);
        // A script reload disables and enables every component that runs in edit mode, and never wakes it again.
        prop.enabled = false;
        prop.enabled = true;
        using (new PlayGrid(_floor.Grid)) Assert.IsTrue(prop.IsMarked);
        Assert.IsFalse(prop.IsMarked);
    }

    [Test]
    public void Scope_LeavesADisabledPropOut()
    {
        _floor.Bake();
        GridObstacle prop = _floor.Prop(0f, 0f, 1f, 1f, 500f);
        prop.enabled = false;
        using (new PlayGrid(_floor.Grid)) Assert.IsFalse(prop.IsMarked);
    }

    [Test]
    public void Scope_OnAnUnbakedGrid_Throws() => Assert.Throws<InvalidOperationException>(() => new PlayGrid(_floor.Grid));

    [Test]
    public void WhatHides_NamesTheThingNearestHer()
    {
        EnemyController officer = _ai.Officer(0f, 0f, 0f);
        Transform ruby = _ai.Ruby(0f, 8f);
        _floor.Wall(0f, 2f, 4f, 0.3f);
        GridObstacle crate = _floor.Prop(0f, 6f, 2f, 1f, 500f, 3f);
        Physics.SyncTransforms();
        var vision = new EnemyVision(officer);
        Assert.AreEqual(crate.gameObject, vision.WhatHides(ruby.position, ruby).gameObject);
        Assert.IsNull(vision.WhatHides(ruby.position + Vector3.right * 9f, ruby), "nothing stands on the line to the open floor");
    }
}
