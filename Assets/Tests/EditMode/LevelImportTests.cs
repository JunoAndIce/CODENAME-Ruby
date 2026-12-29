using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>What the old planner's JSON becomes as a level plan.</summary>
public class LevelImportTests
{
    // West and East share the glass line x 10. The origin is (4, 0), so ticks count from there: 6 to a planner metre.
    private const string West = @"{'name':'West','zone':'public','x1':4,'z1':0,'x2':10,'z2':8,
        'sides':{'n':'solid','e':'glass','s':'solid','w':'solid'},'doors':[{'side':'s','at':3,'w':2,'locked':false}]}";
    private const string East = @"{'name':'East','zone':'outside','x1':10,'z1':0,'x2':16,'z2':8,
        'sides':{'n':'solid','e':'solid','s':'open','w':'solid'},'doors':[]}";
    private const string Ruby = "{'k':'ruby','x':5,'z':1,'rot':90}";
    private const string Everything = Ruby + @",{'k':'exit','x':15,'z':7,'rot':0},{'k':'counter','x':7,'z':4,'rot':90},
        {'k':'officer','x':6,'z':6,'rot':180,'gun':'pistol'},{'k':'rusher','x':12,'z':4,'rot':0,'gun':'shotgun'},
        {'k':'rector','x':13,'z':5,'rot':0},{'k':'sofa','x':14,'z':2,'rot':0}";

    private readonly List<string> _warnings = new();
    private LevelCatalog _catalog;
    private LevelPlan _plan;

    [SetUp]
    public void SetUp()
    {
        _warnings.Clear();
        _catalog = ScriptableObject.CreateInstance<LevelCatalog>();
        _catalog.Entries.Add(new CatalogEntry { Id = "counter", Name = "Front Counter", Prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Level/Front Counter.prefab") });
    }

    [TearDown]
    public void TearDown()
    {
        if (_plan != null) Object.DestroyImmediate(_plan);
        Object.DestroyImmediate(_catalog);
    }

    private void Import(string rooms, string props) => _plan = PoliceStationBuilder.ImportPlanJson(
        $"{{'v':2,'scale':1.5,'floors':[{{'name':'F','rooms':[{rooms}],'props':[{props}]}}]}}".Replace('\'', '"'), _catalog, _warnings);

    private LevelRoom Room(string name) => _plan.Rooms.Single(r => r.Name == name);
    private bool Warned(string text) => _warnings.Any(w => w.Contains(text));

    [Test]
    public void Import_RoomsScaleAndShiftToTicks()
    {
        Import(West + "," + East, Ruby);
        CollectionAssert.AreEqual(new[] { new RectInt(0, 0, 36, 48) }, Room("West").Rects);
        CollectionAssert.AreEqual(new[] { new RectInt(36, 0, 36, 48) }, Room("East").Rects);
        Assert.IsFalse(Room("West").Outside);
        Assert.IsTrue(Room("East").Outside);
        CollectionAssert.AllItemsAreUnique(_plan.Rooms.Select(r => r.Id));
        CollectionAssert.IsEmpty(_warnings);
    }

    [Test]
    public void Import_SharedGlassSide_BecomesGlassPaints()
    {
        Import(West + "," + East, Ruby);
        List<WallPaint> shared = _plan.Paints.Where(p => !p.AlongX && p.X == 36).ToList();
        Assert.AreEqual(48, shared.Count);
        Assert.IsTrue(shared.All(p => p.Kind == WallKind.Glass));
        Assert.AreEqual(36, _plan.Paints.Count(p => p.AlongX && p.Z == 0 && p.Kind == WallKind.Open), "East's open south side");
        Assert.AreEqual(84, _plan.Paints.Count, "solid walls need no paint");
    }

    [Test]
    public void Import_DoorBecomesAnOpeningOfTheScaledWidth()
    {
        Import(West + "," + East, Ruby);
        LevelOpening door = _plan.Openings.Single();
        Assert.AreEqual((true, 0, 12, 24, OpeningKind.Doorway), (door.AlongX, door.At, door.From, door.To, door.Kind));
    }

    [Test]
    public void Import_WideDoorIsDouble_LockedDoorIsLocked()
    {
        Import(West.Replace("'w':2", "'w':3") + "," + East.Replace("'doors':[]", "'doors':[{'side':'n','at':3,'w':3,'locked':true}]"), Ruby);
        CollectionAssert.AreEqual(new[] { OpeningKind.DoubleDoor, OpeningKind.Locked }, _plan.Openings.Select(o => o.Kind));
    }

    [Test]
    public void Import_DoorOffTheTicks_KeepsItsWidthAndIsWarned()
    {
        // 1.5 m wide at 1.5 is 2.25 m, 9 ticks, about a middle on a tick: half a tick off at both ends.
        Import(West.Replace("'w':2", "'w':1.5") + "," + East, Ruby);
        LevelOpening door = _plan.Openings.Single();
        Assert.AreEqual(9, door.To - door.From);
        Assert.IsTrue(Warned("West's S door"), string.Join("\n", _warnings));
    }

    [Test]
    public void Import_RusherKeptAsRusher_RectorWarned()
    {
        Import(West + "," + East, Everything);
        CollectionAssert.AreEqual(new[] { (EnemyKind.Officer, "pistol"), (EnemyKind.Rusher, "shotgun") }, _plan.Enemies.Select(e => (e.Kind, e.Gun)));
        Assert.AreEqual(new Vector2(3f, 9f), _plan.Enemies[0].Position);
        Assert.AreEqual(180f, _plan.Enemies[0].Yaw);
        Assert.IsTrue(Warned("Rector"));
    }

    [Test]
    public void Import_RubyAndExitBecomeMarkers()
    {
        Import(West + "," + East, Everything);
        Assert.AreEqual((new Vector2(1.5f, 1.5f), 90f), (_plan.Marker(MarkerKind.Start).Position, _plan.Marker(MarkerKind.Start).Yaw));
        Assert.AreEqual(new Vector2(16.5f, 10.5f), _plan.Marker(MarkerKind.Exit).Position);
    }

    [Test]
    public void Import_CounterScaledLikeTheOldBlock()
    {
        Import(West + "," + East, Everything);
        LevelItem counter = _plan.Items.Single();
        Assert.AreEqual(("counter", new Vector2(4.5f, 6f), 90f, new Vector3(1.5f, 1f, 1.5f)), (counter.CatalogId, counter.Position, counter.Yaw, counter.Scale));
    }

    [Test]
    public void Import_UnknownKind_IsLeftOutAndWarned()
    {
        Import(West + "," + East, Everything);
        Assert.IsTrue(Warned("sofa"));
    }

    [Test]
    public void Import_OffTickCoordinate_IsRoundedAndWarned()
    {
        Import(West + "," + East.Replace("'x2':16", "'x2':14.1"), Ruby);
        Assert.AreEqual(61, Room("East").Rects[0].xMax);   // (14.1 - 4) * 6 = 60.6
        Assert.IsTrue(Warned("14.1"), string.Join("\n", _warnings));
    }

    [Test]
    public void Import_RoomInsideAnother_IsCutOutOfIt()
    {
        string inner = @"{'name':'Booth','zone':'public','x1':6,'z1':0,'x2':8,'z2':2,'sides':{'n':'glass','e':'glass','s':'glass','w':'glass'},'doors':[]}";
        Import(West + "," + East + "," + inner, Ruby);
        Assert.IsFalse(LevelGeometry.Overlaps(_plan, Room("Booth").Rects[0], Room("Booth").Id, out _));
        Assert.AreEqual(36 * 48 - 12 * 12, Room("West").Rects.Sum(r => r.width * r.height));
        Assert.IsTrue(Warned("Booth"));
        // The more open side wins on the line they share, as the planner has it.
        Assert.IsTrue(LevelGeometry.Runs(_plan).Any(r => r.AlongX && r.At == 0 && r.From == 12 && r.To == 24 && r.Kind == WallKind.Glass));
    }

    [Test]
    public void Import_PlanItCannotRead_IsRefusedWithTheReason()
    {
        Import(West + "," + East, "{'k':'exit','x':15,'z':7,'rot':0}");
        Assert.IsNull(_plan);
        Assert.IsTrue(Warned("Ruby start"));
    }
}
