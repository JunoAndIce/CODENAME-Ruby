using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a sound carries on the floor, and who hears it.</summary>
internal sealed class Earshot
{
    /// <summary>Anything but Reached means the sound carries nowhere from there, and the rest is empty.</summary>
    public FloorReach.Status Status;
    public PathGrid Grid;
    public float Loudness;
    public List<EnemyController> Hearers = new();
    /// <summary>The floor it covers, with how far it has come by there (m) at the same index in Metres.</summary>
    public List<Vector3> Ground = new();
    public List<float> Metres = new();
    /// <summary>Enemies who stand on no floor, so nothing can be said of them.</summary>
    public List<EnemyController> OffFloor = new();
}

/// <summary>Who a fight pulls in, by whose shout or shots bring them.</summary>
internal sealed class FightSpread
{
    /// <summary>Anything but Reached means there is no floor there to fight on, and the rest is empty.</summary>
    public FloorReach.Status Status;
    /// <summary>Started by the enemy asked about, rather than by whoever sees Ruby at a point.</summary>
    public bool ByEnemy;
    public List<EnemyController> Starters = new();
    /// <summary>Told by a starter, or saw them fire, so in the fight from its start.</summary>
    public List<(EnemyController From, EnemyController To)> AtOnce = new();
    /// <summary>Brought by someone who joined. Those shout and shoot only once they see her themselves, so these may never come.</summary>
    public List<(EnemyController From, EnemyController To)> Later = new();
    /// <summary>In none of the above, but near enough to hear the first shots.</summary>
    public List<EnemyController> HearShots = new();
    /// <summary>Enemies who stand on no floor: nobody hears them and they hear nobody.</summary>
    public List<EnemyController> OffFloor = new();
    public int Total => Starters.Count + AtOnce.Count + Later.Count;
}

/// <summary>
/// Who would hear a sound or a shout on the level as it stands. The reach is the game's own flood along the floor, with the
/// numbers Intel and its Stimulus Rules carry.
/// </summary>
internal static class LevelEars
{
    private static readonly FloorReach Reach = new();

    public static Earshot Sound(AiScene scene, Vector3 at, float loudness)
    {
        using var _ = new PlayGrid(scene.Grid);
        var heard = new Earshot { Grid = scene.Grid, Loudness = loudness };
        heard.Status = Hear(scene, at, loudness, heard.Hearers, heard.OffFloor, heard);
        return heard;
    }

    /// <summary>A fight at a point: with the enemy whose post it is, or with whoever would see Ruby there.</summary>
    public static FightSpread Fight(AiScene scene, Vector3 at)
    {
        EnemyController there = null;
        float nearest = LevelGeometry.PostRadius;
        foreach (EnemyController enemy in scene.Enemies)
        {
            float metres = VelocityUtil.FlatDistance(enemy.transform.position, at);
            if (metres > nearest) continue;
            nearest = metres;
            there = enemy;
        }
        return there != null ? FightFrom(scene, there) : FightAt(scene, at);
    }

    public static FightSpread FightFrom(AiScene scene, EnemyController who)
    {
        using var _ = new PlayGrid(scene.Grid);
        var fight = new FightSpread { ByEnemy = true };
        fight.Starters.Add(who);
        fight.Status = Shots(scene, who, fight.HearShots, fight.OffFloor);
        if (fight.Status == FloorReach.Status.Reached) Spread(scene, fight);
        return fight;
    }

    public static FightSpread FightAt(AiScene scene, Vector3 ruby)
    {
        using var _ = new PlayGrid(scene.Grid);
        var fight = new FightSpread();
        // Her own shots, which are as loud as theirs.
        fight.Status = Hear(scene, ruby, scene.Intel.Rules.GunshotLoudness, fight.HearShots, fight.OffFloor);
        if (fight.Status != FloorReach.Status.Reached) return fight;

        Vector3 body = new(ruby.x, scene.Ruby.position.y, ruby.z);
        foreach (EnemyController enemy in scene.Enemies)
        {
            // Awake hasn't run, so their own Vision isn't there yet.
            var vision = new EnemyVision(enemy);
            if (vision.InView(body) && vision.HasClearSight(body, scene.Ruby)) fight.Starters.Add(enemy);
        }
        // Nobody to shoot or be shot at.
        if (fight.Starters.Count == 0) fight.HearShots.Clear();
        foreach (EnemyController starter in fight.Starters)
            Shots(scene, starter, fight.HearShots, fight.OffFloor);
        Spread(scene, fight);
        return fight;
    }

    // Breadth first, so everyone is told by whoever is fewest shouts from the start, and only once.
    private static void Spread(AiScene scene, FightSpread fight)
    {
        var told = new HashSet<EnemyController>(fight.Starters);
        var callers = new Queue<EnemyController>(fight.Starters);
        int starters = fight.Starters.Count;
        List<EnemyController> hearers = new(), watchers = new(), shots = new();
        for (int called = 0; callers.Count > 0; called++)
        {
            EnemyController caller = callers.Dequeue();
            hearers.Clear();
            // Someone can see her from where no floor is; their shout then carries nowhere, which the panel has to say.
            if (Hear(scene, caller.transform.position, scene.Intel.SpeechRange, hearers, fight.OffFloor) != FloorReach.Status.Reached
                && !fight.OffFloor.Contains(caller)) fight.OffFloor.Add(caller);
            foreach (EnemyController hearer in hearers) Join(hearer);

            // Whoever sees a mate fire joins them, and shots carry further than a shout. Looked for first, because a shot is
            // the longest flood there is and most callers have nobody left to see them.
            watchers.Clear();
            foreach (EnemyController enemy in scene.Enemies)
                if (!told.Contains(enemy) && new EnemyVision(enemy).SeesMate(caller)) watchers.Add(enemy);
            if (watchers.Count == 0) continue;
            shots.Clear();
            Shots(scene, caller, shots, fight.OffFloor);
            foreach (EnemyController watcher in watchers) if (shots.Contains(watcher)) Join(watcher);

            void Join(EnemyController joiner)
            {
                if (!told.Add(joiner)) return;
                (called < starters ? fight.AtOnce : fight.Later).Add((caller, joiner));
                callers.Enqueue(joiner);
            }
        }
        fight.HearShots.RemoveAll(told.Contains);
    }

    // Who hears this enemy shoot: nobody when they carry no gun. The gun is looked for as GunHolder does, whose Awake hasn't
    // run. The status is the floor's under them either way.
    private static FloorReach.Status Shots(AiScene scene, EnemyController shooter, List<EnemyController> hearers, List<EnemyController> offFloor)
    {
        bool armed = shooter.GetComponentInChildren<Gun>() != null;
        return Hear(scene, shooter.transform.position, scene.Intel.Rules.GunshotLoudness, armed ? hearers : new List<EnemyController>(), offFloor);
    }

    // One flood, read and ended before the next can begin: a grid has only one to lend. Adds to the lists whoever isn't
    // in them yet.
    private static FloorReach.Status Hear(AiScene scene, Vector3 at, float metres, List<EnemyController> hearers, List<EnemyController> offFloor, Earshot ground = null)
    {
        FloorReach.Status status = Reach.Begin(at, metres);
        if (status != FloorReach.Status.Reached) return status;
        foreach (EnemyController enemy in scene.Enemies)
        {
            FloorReach.Standing standing = Reach.Measure(enemy, metres, out _);
            List<EnemyController> list = standing switch { FloorReach.Standing.InRange => hearers, FloorReach.Standing.OffGrid => offFloor, _ => null };
            if (list != null && !list.Contains(enemy)) list.Add(enemy);
        }
        if (ground != null) Reach.Field.CollectReached(ground.Ground, ground.Metres);
        Reach.End("an overlay's sound", scene.Grid);
        return status;
    }
}
