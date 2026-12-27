using System.Collections.Generic;
using System.Linq;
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
    private Vector2? _wasAsked;
    private AiScene _scene;

    [SetUp]
    public void SetUp()
    {
        // Whoever runs these in their own Editor has overlays of their own switched on.
        _wasOn = LevelAi.On;
        _wasAsked = LevelAi.Point;
        LevelAi.Point = null;
        LevelAi.Forget();
        _ai = new AiFloor();
        _scene = new AiScene { Enemies = new List<EnemyController> { _ai.Officer(0f, 0f, 0f) }, Ruby = _ai.Ruby(-15f, -15f), Intel = _ai.Intel(9f) };
        _ai.Floor.Bake();
        _scene.Grid = _ai.Floor.Grid;
        _scene.Rooms.Add(_ai.Floor.AddRoom(0f, 0f, 10f, 10f));
        LevelAi.On = AiView.Sight;
    }

    [TearDown]
    public void TearDown()
    {
        LevelAi.On = _wasOn;
        LevelAi.Point = _wasAsked;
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
    public void Missing_NoIntel_IsNamedForHiding()
    {
        _scene.Intel = null;
        StringAssert.Contains("no Intel", _scene.Missing(AiView.Hiding));
        LevelAi.Begin(_scene);
        LevelAi.Tick(double.PositiveInfinity);
        Assert.IsNotNull(LevelAi.Sight, "Sight doesn't need it, and both are one map");
    }

    [Test]
    public void Missing_NoRuby_IsNamedForSight()
    {
        _scene.Ruby = null;
        StringAssert.Contains("no Ruby", _scene.Missing(AiView.Sight));
        StringAssert.Contains("no Ruby", _scene.Missing(AiView.Hiding));
        Assert.IsEmpty(_scene.Missing(AiView.Rooms), "ways out don't need her");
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

    // ---------------------------------------------------------------- the clicked point

    private static Vector2 Flat(Vector3 at) => new(at.x, at.z);

    [Test]
    public void Answer_WithNothingAsked_IsNothing()
    {
        LevelAi.On = AiView.Sound | AiView.Fight;
        LevelAi.Answer(_scene);
        Assert.IsNull(LevelAi.Heard);
        Assert.IsNull(LevelAi.Fight);
        Assert.IsFalse(LevelAi.Working);
    }

    [Test]
    public void Answer_WorksOutOnlyWhatIsOn()
    {
        LevelAi.On = AiView.Fight;
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        Assert.IsTrue(LevelAi.Working);
        LevelAi.Answer(_scene);
        Assert.IsNull(LevelAi.Heard);
        Assert.AreEqual(1, LevelAi.Fight.Total);
        Assert.IsFalse(LevelAi.Working);
    }

    [Test]
    public void Point_IsKeptThroughAnEdit_AndAskedAgain()
    {
        LevelAi.On = AiView.Fight;
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        LevelAi.Answer(_scene);
        LevelAi.Restart();
        Assert.AreEqual(Flat(_ai.Floor.At(0f, 5f)), LevelAi.Point);
        Assert.IsTrue(LevelAi.Working);
        Assert.IsNotNull(LevelAi.Fight, "the last answer stays up meanwhile");
    }

    [Test]
    public void Answer_WithSomethingMissing_TakesTheOldOneDown()
    {
        LevelAi.On = AiView.Fight;
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        LevelAi.Answer(_scene);
        _scene.Intel = null;
        LevelAi.Answer(_scene);
        Assert.IsNull(LevelAi.Fight);
        StringAssert.Contains("no Intel", LevelAi.Missing(AiView.Fight));
    }

    [Test]
    public void Ask_WithNeitherOn_TurnsFightOn()
    {
        LevelAi.On = AiView.Sight;
        LevelAi.Ask(Vector2.one);
        Assert.AreEqual(AiView.Sight | AiView.Fight, LevelAi.On);
        Assert.AreEqual(Vector2.one, LevelAi.Point);

        LevelAi.On = AiView.Sound;
        LevelAi.Ask(Vector2.zero);
        Assert.AreEqual(AiView.Sound, LevelAi.On, "one of them was on already");
        Assert.AreEqual(Vector2.zero, LevelAi.Point, "the origin is a point like any other");
    }

    [Test]
    public void Loudness_IsTheRulesOwn()
    {
        StimulusRules rules = _scene.Intel.Rules;
        Assert.AreEqual(rules.GunshotLoudness, LevelAi.LoudnessOf(LevelSound.Gunshot, rules, 0f));
        Assert.AreEqual(rules.WhipLoudness, LevelAi.LoudnessOf(LevelSound.Whip, rules, 0f));
        Assert.AreEqual(rules.ImpactLoudness(12f), LevelAi.LoudnessOf(LevelSound.Impact, rules, 12f));
    }

    [Test]
    public void Said_CountsAFight()
    {
        EnemyController a = _scene.Enemies[0];
        var fight = new FightSpread { ByEnemy = true };
        fight.Starters.Add(a);
        Assert.AreEqual("A fight they start pulls in nobody else.", LevelAiOverlay.Said(fight));
        fight.AtOnce.Add((a, a));
        fight.Later.Add((a, a));
        fight.HearShots.Add(a);
        Assert.AreEqual("A fight they start pulls in 3: 2 at once, 1 as it spreads. 1 more hears the shooting.", LevelAiOverlay.Said(fight));
        fight.ByEnemy = false;
        fight.HearShots.Add(a);
        Assert.AreEqual("A fight here pulls in 3: 2 at once, 1 as it spreads. 2 more hear the shooting.", LevelAiOverlay.Said(fight));
        Assert.AreEqual("Nobody at their post would notice Ruby here, so no fight starts.", LevelAiOverlay.Said(new FightSpread()));
        StringAssert.Contains("no floor", LevelAiOverlay.Said(new FightSpread { Status = FloorReach.Status.NoGrid }));
    }

    // ---------------------------------------------------------------- rooms

    [Test]
    public void Missing_NoRooms_IsNamedForRoomsOnly()
    {
        _scene.Rooms.Clear();
        StringAssert.Contains("no rooms", _scene.Missing(AiView.Rooms));
        Assert.IsEmpty(_scene.Missing(AiView.Sight));
    }

    [Test]
    public void Tick_WithRoomsOn_ShowsEveryRoom()
    {
        _scene.Rooms.Add(_ai.Floor.AddRoom(10f, 0f, 10f, 10f));
        LevelAi.On = AiView.Rooms;
        LevelAi.BeginRooms(_scene);
        Assert.IsTrue(LevelAi.Working);
        for (int i = 0; i < 1000 && LevelAi.Working; i++) LevelAi.Tick(0.0);
        Assert.IsFalse(LevelAi.Working);
        CollectionAssert.AreEqual(_scene.Rooms, LevelAi.Rooms.Select(view => view.Room));
    }

    [Test]
    public void Tick_WithAnEnemyOfTheMapDeletedAfterAnAnswer_StartsAgain()
    {
        EnemyController gone = _ai.Officer(5f, 5f, 0f);
        _scene.Enemies.Add(gone);
        LevelAi.On = AiView.Fight | AiView.Sight;
        LevelAi.Begin(_scene);
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        Object.DestroyImmediate(gone.gameObject);
        LevelAi.Answer(new AiScene { Grid = _scene.Grid, Enemies = { _scene.Enemies[0] }, Ruby = _scene.Ruby, Intel = _scene.Intel });
        for (int i = 0; i < 1000 && LevelAi.Working; i++) LevelAi.Tick(8.0);
        Assert.IsNull(LevelAi.Sight, "a map with someone deleted on it");
    }

    [Test]
    public void Tick_AnswersInAnUpdateOfItsOwn()
    {
        LevelAi.On = AiView.Fight | AiView.Rooms;
        LevelAi.BeginRooms(_scene);
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        LevelAi.Tick(1000.0);
        Assert.IsEmpty(LevelAi.Rooms, "the answer is slow enough alone");
        LevelAi.Tick(1000.0);
        Assert.AreEqual(1, LevelAi.Rooms.Count);
    }

    [Test]
    public void Answer_HalfwayThroughTheRooms_LeavesThemBe()
    {
        _scene.Rooms.Add(_ai.Floor.AddRoom(10f, 0f, 10f, 10f));
        LevelAi.On = AiView.Fight | AiView.Rooms;
        LevelAi.BeginRooms(_scene);
        LevelAi.Tick(0.0);
        LevelAi.Point = Flat(_ai.Floor.At(0f, 5f));
        // Found anew, so its rooms can come in another order.
        LevelAi.Answer(new AiScene { Grid = _scene.Grid, Enemies = _scene.Enemies, Ruby = _scene.Ruby, Intel = _scene.Intel, Rooms = { _scene.Rooms[1], _scene.Rooms[0] } });
        for (int i = 0; i < 10 && LevelAi.Working; i++) LevelAi.Tick(0.0);
        CollectionAssert.AreEqual(_scene.Rooms, LevelAi.Rooms.Select(view => view.Room));
    }

    [Test]
    public void Tick_WithARoomDeleted_StartsAgain()
    {
        LevelAi.On = AiView.Rooms;
        LevelAi.BeginRooms(_scene);
        Object.DestroyImmediate(_scene.Rooms[0].gameObject);
        LevelAi.Tick(0.0);
        Assert.IsEmpty(LevelAi.Rooms);
        Assert.IsTrue(LevelAi.Working);
    }

    [Test]
    public void Said_NamesARoomsWaysOutAndItsView()
    {
        var view = new LevelRoomView { WaysOut = new List<Vector3> { Vector3.zero } };
        Assert.AreEqual("1 way out", LevelAiOverlay.Said(view));
        Assert.IsTrue(view.IsDeadEnd);
        view.WaysOut.Clear();
        Assert.AreEqual("No way out", LevelAiOverlay.Said(view));
        Assert.IsTrue(view.IsDeadEnd);
        view.WaysOut.AddRange(new[] { Vector3.zero, Vector3.one });
        view.LongView = (Vector3.zero, Vector3.one, 23.6f);
        Assert.AreEqual("2 ways out\nview 24 m", LevelAiOverlay.Said(view));
        Assert.IsFalse(view.IsDeadEnd);
    }
}
