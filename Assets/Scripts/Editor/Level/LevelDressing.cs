using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Where in a room a set goes. A set is saved with its back to the south, and turned to put that against the wall.</summary>
public enum Spot { Wall, Corner, Doorway, Middle }

/// <summary>What a room is used for, and what lies about in one that has been let go.</summary>
[Serializable]
public class RoomKind
{
    [Tooltip("What a room's Kind must say to be one of these.")]
    public string Name;
    [Tooltip("Sets that only make sense in this kind of room. An arrangement asks for them as The Kinds Own.")]
    public List<LevelPiece> LiesAbout = new();
}

/// <summary>One of an arrangement's parts: some sets to choose from, where they go and how many.</summary>
[Serializable]
public class DressingPart
{
    [Tooltip("One of these is chosen each time.")]
    public List<LevelPiece> AnyOf = new();
    [Tooltip("One of these is laid instead where there is no room for any of the others.")]
    public List<LevelPiece> OrElse = new();
    [Tooltip("Choose from what lies about in this kind of room instead.")]
    public bool TheKindsOwn;
    public Spot Where;
    [Tooltip("Wall only: all of them go along the same wall.")]
    public bool AlongOneWall;
    [Min(0)] public int AtLeast = 1;
    [Min(0)] public int AtMost = 1;
    [Tooltip("How many for every ten square metres of the room, kept between At Least and At Most.")]
    [Min(0f)] public float PerTenSquareMetres;
}

/// <summary>One way for a room to be in a state. Two rooms in the same state get different ones while there are enough.</summary>
[Serializable]
public class Arrangement
{
    public string Name;
    public RoomState State;
    [Tooltip("What the Wolves bring, whatever state the room is in.")]
    public bool Wolves;
    [Tooltip("The kinds of room it suits. None means any.")]
    public List<string> Kinds = new();
    [Tooltip("Laid in this order, so what needs the most room goes first.")]
    public List<DressingPart> Parts = new();
    [Tooltip("Rubble-filled only: how often each way through the rubble bends on its way to the middle, where there is room to.")]
    [Min(0)] public int Bends = 1;
    [Tooltip("Rubble-filled only: how wide the ways through the rubble are, in metres.")]
    [Min(1.25f)] public float WayWidth = 1.5f;
}

/// <summary>What the room states are made of. A new look is a new arrangement or set here, never code.</summary>
public sealed class LevelDressing : ScriptableObject
{
    public List<RoomKind> Kinds = new();
    public List<Arrangement> Arrangements = new();
}
