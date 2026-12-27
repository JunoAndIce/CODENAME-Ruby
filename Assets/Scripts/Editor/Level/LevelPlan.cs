using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Saved plans hold these by number, so a new kind goes on the end.
public enum WallKind { Solid, Glass, Frosted, Bars, Half, Open, Shattered, CavedIn }
public enum OpeningKind { Doorway, DoubleDoor, Locked, BlastHole }
public enum EnemyKind { Officer, Rusher }
public enum MarkerKind { Start, Exit, LevelStart, Restart }
/// <summary>How run down a room is. Picking one lays the damage in it, and Intact takes that away again.</summary>
public enum RoomState { Intact, Worn, Wrecked, RubbleFilled }

/// <summary>The parts of a level that rebuild on their own, so moving a crate doesn't rebuild every wall. Shell is the floor, rooms and walls.</summary>
[Flags]
public enum LevelGroups { None = 0, Shell = 1, Items = 2, Enemies = 4, Markers = 8, All = 15 }

/// <summary>
/// What dressing a room last came to, for its damage or for what the Wolves brought. Each has its own, so changing one
/// leaves the other as it was.
/// </summary>
[Serializable]
public class RoomDressing
{
    [Tooltip("The dice it was laid by, or 0 when it never was.")]
    public int Seed;
    [Tooltip("What found no room, a line for each reason.")]
    public List<string> LeftOut = new();
    [Tooltip("What couldn't be laid because something in the dressing asset is wrong.")]
    public List<string> Faults = new();
}

/// <summary>A room: one or more rectangles in ticks. Several make an L, a T or a U.</summary>
[Serializable]
public class LevelRoom
{
    public int Id;
    public string Name;
    public string Kind = "plain";
    public List<RectInt> Rects = new();
    public bool Outside;
    public RoomState State;
    public bool Wolves;
    public RoomDressing Damage = new();
    public RoomDressing WolvesThings = new();

    public RoomDressing Half(bool wolves) => wolves ? WolvesThings : Damage;
}

/// <summary>A wall that isn't a room's outline, such as a partition, in ticks.</summary>
[Serializable]
public class LevelWall
{
    public int Id;
    public bool AlongX;
    public int At, From, To;
}

/// <summary>The kind of one tick of wall, from (X, Z) one tick along X or Z. A segment with no paint is solid.</summary>
[Serializable]
public struct WallPaint
{
    public int X, Z;
    public bool AlongX;
    public WallKind Kind;
}

[Serializable]
public class LevelOpening
{
    public int Id;
    public bool AlongX;
    public int At, From, To;
    public OpeningKind Kind;
}

/// <summary>A catalog entry placed in the level, in metres.</summary>
[Serializable]
public class LevelItem
{
    public int Id;
    public string CatalogId;
    public Vector2 Position;
    public float Yaw;
    public bool Mirror;
    public Vector3 Scale = Vector3.one;
    [Tooltip("Made by dressing a room with a state, and still that room's: a reroll replaces it, and it goes where the room goes.")]
    public bool FromState;
    [Tooltip("Made because the Wolves use the room, not by how run down it is.")]
    public bool ForWolves;
    public int RoomId = -1;
    [Tooltip("The id of the item it stands on, or -1 on the floor.")]
    public int On = -1;
}

[Serializable]
public class LevelEnemy
{
    public int Id;
    public EnemyKind Kind;
    public Vector2 Position;
    public float Yaw;
    public string Gun = "pistol";
    public List<Vector2> Route = new();
}

[Serializable]
public class LevelMarker
{
    public int Id;
    public MarkerKind Kind;
    public Vector2 Position;
    public float Yaw;
}

/// <summary>
/// One level as its designer drew it: what the level editor edits, and what the scene is rebuilt from. Editor only. The
/// game reads nothing from it, because the built level is plain scene objects.
///
/// Rooms, walls and openings are in ticks of a quarter metre, the grid's cell, as whole numbers: two edges on one line
/// are then exactly equal, and a shared wall is never two walls a hair apart. Items, enemies and markers are in metres.
/// </summary>
public sealed class LevelPlan : ScriptableObject
{
    public const float Tick = 0.25f;

    [Tooltip("The scene this plan builds. Each scene has one plan at most.")]
    [SerializeField] private SceneAsset _scene;
    [Tooltip("The name of the object in the scene that holds everything the plan makes.")]
    public string RootName = "Level";

    [Header("The level (edit it with the Level tool)")]
    public List<LevelRoom> Rooms = new();
    public List<LevelWall> Walls = new();
    public List<WallPaint> Paints = new();
    public List<LevelOpening> Openings = new();
    public List<LevelItem> Items = new();
    public List<LevelEnemy> Enemies = new();
    public List<LevelMarker> Markers = new();

    // Serialized, so Undo takes them back with the edit they belong to.
    [HideInInspector] public int Revision;
    [HideInInspector] public LevelGroups Dirty = LevelGroups.All;
    [HideInInspector] [SerializeField] private int _lastId;

    /// <summary>The path of the scene this plan builds, or empty when none is set.</summary>
    public string ScenePath => _scene != null ? AssetDatabase.GetAssetPath(_scene) : "";
    internal SceneAsset Scene { set => _scene = value; }

    public int NextId() => ++_lastId;

    public LevelMarker Marker(MarkerKind kind) => Markers.Find(m => m.Kind == kind);

    /// <summary>Records that the plan changed and which groups must be rebuilt for the scene to match it.</summary>
    public void MarkChanged(LevelGroups groups)
    {
        Revision++;
        Dirty |= groups;
        EditorUtility.SetDirty(this);
    }
}
