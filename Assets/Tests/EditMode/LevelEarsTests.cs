using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>LevelEars: who hears a sound, and who a fight pulls in.</summary>
public class LevelEarsTests
{
    private const float Speech = 9f;

    private AiFloor _ai;
    private AiScene _scene;

    [SetUp]
    public void SetUp()
    {
        _ai = new AiFloor(70f);
        _scene = new AiScene { Grid = _ai.Floor.Grid, Ruby = _ai.Ruby(-34f, -34f), Intel = _ai.Intel(Speech) };
    }

    [TearDown]
    public void TearDown() => _ai.Dispose();

    private EnemyController Officer(float x, float z, float yaw = 0f)
    {
        EnemyController officer = _ai.Officer(x, z, yaw);
        _scene.Enemies.Add(officer);
        return officer;
    }

    private Earshot Sound(float x, float z, float loudness)
    {
        _ai.Floor.Bake();
        return LevelEars.Sound(_scene, _ai.Floor.At(x, z), loudness);
    }

    private FightSpread FightFrom(EnemyController who)
    {
        _ai.Floor.Bake();
        return LevelEars.FightFrom(_scene, who);
    }

    private FightSpread FightAt(float x, float z)
    {
        _ai.Floor.Bake();
        return LevelEars.FightAt(_scene, _ai.Floor.At(x, z));
    }

    [Test]
    public void Sound_ReachesAsFarAsItsLoudness()
    {
        EnemyController near = Officer(4f, 0f);
        Officer(6f, 0f);
        Earshot heard = Sound(0f, 0f, 5f);
        Assert.AreEqual(FloorReach.Status.Reached, heard.Status);
        CollectionAssert.AreEqual(new[] { near }, heard.Hearers);
        Assert.AreEqual(heard.Ground.Count, heard.Metres.Count);
        Assert.AreEqual(5f, heard.Metres.Max(), 0.3f);
    }

    [Test]
    public void Sound_GoesRoundAWall()
    {
        _ai.Floor.Wall(0f, 0f, 12f, 0.3f);
        Officer(0f, 1.5f);
        Assert.IsEmpty(Sound(0f, -1.5f, 10f).Hearers, "3 m through the wall is 12 m round it");
        Assert.AreEqual(1, Sound(0f, -1.5f, 20f).Hearers.Count, "far enough to come round");
    }

    [Test]
    public void Sound_InsideAWall_SaysNoReach()
    {
        _ai.Floor.Wall(0f, 0f, 4f, 4f);
        Officer(4f, 0f);
        Earshot heard = Sound(0f, 0f, 20f);
        Assert.AreEqual(FloorReach.Status.NoReach, heard.Status);
        Assert.IsEmpty(heard.Hearers);
    }

    [Test]
    public void Sound_OffTheFloor_SaysNoGrid()
    {
        Officer(4f, 0f);
        Assert.AreEqual(FloorReach.Status.NoGrid, Sound(100f, 0f, 20f).Status);
    }

    [Test]
    public void Sound_NamesWhoStandsOnNoFloor()
    {
        EnemyController astray = Officer(50f, 0f);
        Earshot heard = Sound(0f, 0f, 20f);
        Assert.IsEmpty(heard.Hearers);
        CollectionAssert.AreEqual(new[] { astray }, heard.OffFloor);
    }

    [Test]
    public void Fight_ChainsAlongTheFloor()
    {
        EnemyController a = Officer(-12f, 0f), b = Officer(-4f, 0f), c = Officer(4f, 0f);
        Officer(28f, 0f);
        FightSpread fight = FightFrom(a);
        CollectionAssert.AreEqual(new[] { a }, fight.Starters);
        CollectionAssert.AreEqual(new[] { (a, b) }, fight.AtOnce);
        CollectionAssert.AreEqual(new[] { (b, c) }, fight.Later);
        Assert.AreEqual(3, fight.Total);
        // C is 16 m from the shots, but they are in the fight already.
        Assert.IsEmpty(fight.HearShots);
    }

    [Test]
    public void Fight_CountsWhoOnlyHearsTheShots()
    {
        EnemyController a = Officer(-12f, 0f), e = Officer(-31f, 0f);
        Officer(-4f, 0f);
        FightSpread fight = FightFrom(a);
        CollectionAssert.AreEqual(new[] { e }, fight.HearShots);
        Assert.AreEqual(2, fight.Total);
    }

    [Test]
    public void Fight_PullsInWhoSeesThemFire()
    {
        EnemyController a = Officer(0f, 0f), b = Officer(0f, 12f, 180f);   // past a shout, inside View Range
        FightSpread fight = FightFrom(a);
        CollectionAssert.AreEqual(new[] { (a, b) }, fight.AtOnce);
        Assert.IsEmpty(fight.HearShots);
    }

    [Test]
    public void Fight_WhoFacesAwayFromTheShooter_OnlyHearsTheShots()
    {
        EnemyController a = Officer(0f, 0f), b = Officer(0f, 12f);
        FightSpread fight = FightFrom(a);
        Assert.AreEqual(1, fight.Total);
        CollectionAssert.AreEqual(new[] { b }, fight.HearShots);
    }

    [Test]
    public void Fight_WhoCantSeeTheShooterForAWall_OnlyHearsTheShots()
    {
        _ai.Floor.Wall(0f, 6f, 4f, 0.3f);
        EnemyController a = Officer(0f, 0f), b = Officer(0f, 12f, 180f);
        FightSpread fight = FightFrom(a);
        Assert.AreEqual(1, fight.Total);
        CollectionAssert.AreEqual(new[] { b }, fight.HearShots);
    }

    [Test]
    public void Fight_WhoSeesTheShooterButCantHearThem_StaysOut()
    {
        _ai.Floor.Block(0f, 6f, 60f, 0.5f, 0f, 1f);   // they see over it, and the way round is far past a gunshot
        EnemyController a = Officer(0f, 0f);
        Officer(0f, 12f, 180f);
        FightSpread fight = FightFrom(a);
        Assert.AreEqual(1, fight.Total);
        Assert.IsEmpty(fight.HearShots);
    }

    [Test]
    public void Fight_WhoSeesALaterOneFire_JoinsLater()
    {
        EnemyController a = Officer(0f, 0f), b = Officer(0f, 12f, 180f), c = Officer(0f, 25f, 180f);
        FightSpread fight = FightFrom(a);
        CollectionAssert.AreEqual(new[] { (a, b) }, fight.AtOnce);
        CollectionAssert.AreEqual(new[] { (b, c) }, fight.Later);
    }

    [Test]
    public void Fight_StartedByOneWithoutAGun_IsHeardByNobody()
    {
        EnemyController a = Officer(0f, 0f);
        Officer(0f, 12f, 180f);
        PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(a), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        Object.DestroyImmediate(a.GetComponentInChildren<Gun>().gameObject);
        FightSpread fight = FightFrom(a);
        Assert.AreEqual(1, fight.Total);
        Assert.IsEmpty(fight.HearShots, "nobody is shooting");
    }

    [Test]
    public void Fight_AtAPointNobodySees_HasNoStarters()
    {
        Officer(0f, 0f);
        FightSpread fight = FightAt(0f, -8f);
        Assert.AreEqual(FloorReach.Status.Reached, fight.Status);
        Assert.IsEmpty(fight.Starters);
        Assert.AreEqual(0, fight.Total);
        Assert.IsEmpty(fight.HearShots, "nobody is shooting");
    }

    [Test]
    public void Fight_AtAPoint_StartsWithWhoSeesHer()
    {
        EnemyController sees = Officer(0f, 0f), turnedAway = Officer(5f, 6f, 90f);
        FightSpread fight = FightAt(0f, 6f);
        CollectionAssert.AreEqual(new[] { sees }, fight.Starters);
        CollectionAssert.AreEqual(new[] { (sees, turnedAway) }, fight.AtOnce);
        Assert.IsFalse(fight.ByEnemy);
    }

    [Test]
    public void Fight_InsideAWall_SaysNoReach()
    {
        _ai.Floor.Wall(0f, 6f, 4f, 4f);
        Officer(0f, 0f);
        Assert.AreEqual(FloorReach.Status.NoReach, FightAt(0f, 6f).Status);
    }

    [Test]
    public void Fight_NamesAStarterNobodyCanHear()
    {
        _ai.Floor.Block(0f, 0f, 4f, 4f, 0f, 0.6f);   // they stand in it with their eyes above it
        EnemyController stuck = Officer(0f, 0f);
        Officer(4f, 0f);
        FightSpread fight = FightAt(0f, 6f);
        CollectionAssert.Contains(fight.Starters, stuck);
        CollectionAssert.AreEqual(new[] { stuck }, fight.OffFloor);
    }

    [Test]
    public void Fight_StopsAtACrateInTheOnlyDoorway()
    {
        _ai.Floor.RoomWithCorridor();   // the 1.5 m doorway is at (0, -3)
        EnemyController inside = Officer(0f, 0f), outside = Officer(0f, -5f);
        CollectionAssert.AreEqual(new[] { (inside, outside) }, FightFrom(inside).AtOnce);
        _ai.Floor.Prop(0f, -3f, 1.4f, 1f, 500f);
        FightSpread shut = FightFrom(inside);
        Assert.AreEqual(1, shut.Total);
        Assert.IsEmpty(shut.HearShots);
    }

    [Test]
    public void Fight_AskedOnAnEnemysPost_StartsWithThem()
    {
        EnemyController a = Officer(0f, 0f);
        _ai.Floor.Bake();
        FightSpread fight = LevelEars.Fight(_scene, _ai.Floor.At(LevelGeometry.PostRadius - 0.1f, 0f));
        Assert.IsTrue(fight.ByEnemy);
        CollectionAssert.AreEqual(new[] { a }, fight.Starters);
        Assert.IsFalse(LevelEars.Fight(_scene, _ai.Floor.At(0f, -8f)).ByEnemy);
    }
}
