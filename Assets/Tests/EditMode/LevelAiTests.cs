using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>LevelAi: what the overlays say they lack, and a map worked out while the level can change under it.</summary>
public class LevelAiTests
{
    private static readonly AiView[] Views = { AiView.Sight, AiView.Hiding, AiView.Sound, AiView.Fight, AiView.Rooms };

    private AiFloor _ai;
    private AiView _wasOn;
    private AiScene _scene;

    [SetUp]
    public void SetUp()
    {
        // Whoever runs these in their own Editor has overlays of their own switched on.
        _wasOn = LevelAi.On;
        LevelAi.Forget();
        _ai = new AiFloor();
        _scene = new AiScene { Enemies = new List<EnemyController> { _ai.Officer(0f, 0f, 0f) }, Ruby = _ai.Ruby(-15f, -15f), Intel = _ai.Intel(9f) };
        _ai.Floor.Bake();
        _scene.Grid = _ai.Floor.Grid;
        LevelAi.On = AiView.Sight;
    }

    [TearDown]
    public void TearDown()
    {
        LevelAi.On = _wasOn;
        LevelAi.Forget();
        _ai.Dispose();
    }

    [Test]
    public void Missing_NoIntel_IsNamedForSoundButNotForSight()
    {
        _scene.Intel = null;
        StringAssert.Contains("no Intel", _scene.Missing(AiView.Sound));
        StringAssert.Contains("no Intel", _scene.Missing(AiView.Fight));
        Assert.IsEmpty(_scene.Missing(AiView.Sight));
    }

    [Test]
    public void Missing_NoRuby_IsNamedForSight()
    {
        _scene.Ruby = null;
        StringAssert.Contains("no Ruby", _scene.Missing(AiView.Sight));
        StringAssert.Contains("no Ruby", _scene.Missing(AiView.Hiding));
        Assert.IsEmpty(_scene.Missing(AiView.Rooms), "a room's view is measured from its doorways");
    }

    [Test]
    public void Missing_NoEnemies_IsNamedForEveryView()
    {
        _scene.Enemies.Clear();
        foreach (AiView view in Views) StringAssert.Contains("no enemies", _scene.Missing(view), view.ToString());
    }

    [Test]
    public void Missing_WithEverything_IsEmpty()
    {
        foreach (AiView view in Views) Assert.IsEmpty(_scene.Missing(view), view.ToString());
    }

    [Test]
    public void Tick_ToTheEnd_ShowsTheMap()
    {
        LevelAi.Begin(_scene);
        Assert.IsNull(LevelAi.Sight, "half a map was shown");
        LevelAi.Tick(double.PositiveInfinity);
        Assert.IsTrue(LevelAi.Sight.Done);
        Assert.IsFalse(LevelAi.Working);
    }

    [Test]
    public void Tick_AfterAnEnemyIsDestroyedMidPass_DropsThePass()
    {
        LevelAi.Begin(_scene);
        LevelAi.Tick(double.PositiveInfinity);
        LevelSightMap finished = LevelAi.Sight;

        LevelAi.Begin(_scene);
        LevelAi.Tick(0);
        Object.DestroyImmediate(_scene.Enemies[0].transform.root.gameObject);
        LevelAi.Tick(double.PositiveInfinity);
        Assert.AreSame(finished, LevelAi.Sight, "the last whole map stays up");
        Assert.IsTrue(LevelAi.Working, "and a new one is still owed");
    }

    [Test]
    public void Begin_WithSomethingMissing_TakesTheOldMapDown()
    {
        LevelAi.Begin(_scene);
        LevelAi.Tick(double.PositiveInfinity);
        _scene.Ruby = null;
        LevelAi.Begin(_scene);
        Assert.IsNull(LevelAi.Sight);
        Assert.IsFalse(LevelAi.Working);
        StringAssert.Contains("no Ruby", LevelAi.Missing(AiView.Sight));
    }

    [Test]
    public void Begin_OnAGridNotBakedYet_WaitsForTheBake()
    {
        // As a scene opened again leaves it.
        using var fresh = new TestFloor(10f);
        _scene.Grid = fresh.Grid;
        LevelAi.Begin(_scene);
        Assert.IsTrue(LevelAi.Working);
        Assert.IsEmpty(LevelAi.Missing(AiView.Sight), "there is a grid, it only needs baking");
    }

    [Test]
    public void WalkingCount_CountsWhoStartsOnARoute()
    {
        // Nobody has been awake yet, so what they know of Ruby can't be asked.
        var enemy = new SerializedObject(_scene.Enemies[0]);
        enemy.FindProperty("_safeRoute._points").arraySize = 1;
        _scene.Enemies.Add(_ai.Officer(5f, 0f, 0f));
        LevelAi.Begin(_scene);
        Assert.AreEqual(0, LevelAi.WalkingCount);
        enemy.ApplyModifiedPropertiesWithoutUndo();
        Assert.AreEqual(1, LevelAi.WalkingCount);
        Assert.AreEqual(2, LevelAi.EnemyCount);
    }

    [Test]
    public void On_IsKeptByTheSession()
    {
        LevelAi.On = AiView.Hiding | AiView.Rooms;
        Assert.AreEqual((int)(AiView.Hiding | AiView.Rooms), SessionState.GetInt(LevelAi.OnKey, 0), "a script reload keeps only SessionState");
        Assert.AreEqual(AiView.Hiding | AiView.Rooms, LevelAi.On);
    }
}
