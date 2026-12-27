using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>LevelSightMap: where on a floor an enemy at their post notices Ruby, and where she can hide.</summary>
public class LevelSightTests
{
    private AiFloor _ai;
    private TestFloor _floor;
    private readonly List<EnemyController> _enemies = new();
    private Transform _ruby;

    // One officer in the middle, facing +z, with Ruby well out of the way.
    [SetUp]
    public void SetUp()
    {
        _ai = new AiFloor();
        _floor = _ai.Floor;
        _enemies.Clear();
        _enemies.Add(_ai.Officer(0f, 0f, 0f));
        _ruby = _ai.Ruby(-15f, -15f);
    }

    [TearDown]
    public void TearDown() => _ai.Dispose();

    private LevelSightMap Map()
    {
        _floor.Bake();
        return new LevelSightMap(_floor.Grid, _enemies, _ruby);
    }

    private Cover At(float x, float z)
    {
        LevelSightMap map = Map();
        map.Step(double.PositiveInfinity);
        Assert.IsTrue(map.Done);
        return map[_floor.Grid.Index(_floor.CellAt(x, z))];
    }

    private void TallCrate() => _floor.Prop(0f, 4f, 2f, 1f, 500f, 3f);

    [Test] public void InFrontOfThem_IsSeen() => Assert.AreEqual(Cover.Seen, At(0f, 5f));

    [Test] public void BehindTheirBack_IsUnseenButNoPocket() => Assert.AreEqual(Cover.Unseen, At(0f, -5f));

    [Test] public void RightBehindThem_IsSeen() => Assert.AreEqual(Cover.Seen, At(0f, -1.5f), "the close circle");

    [Test] public void PastViewRange_IsUnseen() => Assert.AreEqual(Cover.Unseen, At(0f, _enemies[0].ViewRange + 1f));

    [Test]
    public void BehindATallCrate_IsAPocket()
    {
        TallCrate();
        Assert.AreEqual(Cover.Pocket, At(0f, 5.5f));
    }

    [Test]
    public void BehindALowCrate_IsSeen()
    {
        _floor.Prop(0f, 4f, 2f, 1f, 500f, 0.4f);
        Assert.AreEqual(Cover.Seen, At(0f, 5.5f));
    }

    [Test]
    public void BehindAWall_IsUnseen()
    {
        _floor.Wall(0f, 4f, 4f, 0.3f);
        Assert.AreEqual(Cover.Unseen, At(0f, 5.5f));
    }

    [Test]
    public void BehindACrateButInAnothersSight_IsSeen()
    {
        TallCrate();
        _enemies.Add(_ai.Officer(0f, 9f, 180f));
        Assert.AreEqual(Cover.Seen, At(0f, 5.5f));
    }

    [Test]
    public void BehindACrateWithAnothersBackTurned_IsNoPocket()
    {
        TallCrate();
        _enemies.Add(_ai.Officer(0f, 10.5f, 0f));
        Assert.AreEqual(Cover.Unseen, At(0f, 5.5f), "in a fight they would turn and have her");
    }

    [Test]
    public void InsideACrate_IsNoFloor()
    {
        TallCrate();
        Assert.AreEqual(Cover.NoFloor, At(0f, 4f));
    }

    [Test]
    public void InsideAWall_IsNoFloor()
    {
        _floor.Wall(0f, 4f, 4f, 1f);
        Assert.AreEqual(Cover.NoFloor, At(0f, 4f));
    }

    [Test]
    public void RubysOwnBody_HidesNothing()
    {
        _ruby.position += _floor.At(0f, 3f) - _floor.At(-15f, -15f);
        Physics.SyncTransforms();
        Assert.AreEqual(Cover.Seen, At(0f, 5f));
    }

    [Test]
    public void Step_InSlices_GivesTheSameMap()
    {
        TallCrate();
        LevelSightMap whole = Map(), sliced = Map();
        whole.Step(double.PositiveInfinity);
        sliced.Step(0.0);
        Assert.IsFalse(sliced.Done, "one slice did the whole floor");
        for (int i = 0; i < _floor.Grid.CellCount && !sliced.Done; i++) sliced.Step(0.0);
        Assert.IsTrue(sliced.Done);
        for (int cell = 0; cell < _floor.Grid.CellCount; cell++) Assert.AreEqual(whole[cell], sliced[cell], $"cell {cell}");
    }
}
