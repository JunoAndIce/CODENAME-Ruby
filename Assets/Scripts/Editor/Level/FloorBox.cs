using System;
using UnityEngine;

/// <summary>A box on the floor (m), turned any way: what an item, a wall or a stretch of a route takes up seen from above.</summary>
internal readonly struct FloorBox
{
    public readonly Vector2 Centre, Half;
    private readonly float _cos, _sin;

    public FloorBox(Vector2 centre, Vector2 half, float yaw = 0f)
    {
        Centre = centre;
        Half = half;
        _cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
        _sin = Mathf.Sin(yaw * Mathf.Deg2Rad);
    }

    public static FloorBox Of(LevelItem item, LevelCatalog catalog) =>
        new(item.Position, LevelGeometry.HalfSize(item, catalog), LevelGeometry.YawOf(item, catalog));

    /// <summary>A stretch between two points, `radius` to either side and past its ends.</summary>
    public static FloorBox Along(Vector2 from, Vector2 to, float radius) =>
        new((from + to) * 0.5f, new Vector2(radius, Vector2.Distance(from, to) * 0.5f + radius), Mathf.Atan2(to.x - from.x, to.y - from.y) * Mathf.Rad2Deg);

    // Its own two ways, as LevelGeometry.Turned turns them.
    private Vector2 Right => new(_cos, -_sin);
    private Vector2 Ahead => new(_sin, _cos);

    /// <summary>How far it reaches from its centre along X and Z.</summary>
    public Vector2 Reach => new(Half.x * Mathf.Abs(_cos) + Half.y * Mathf.Abs(_sin), Half.x * Mathf.Abs(_sin) + Half.y * Mathf.Abs(_cos));

    public Vector2[] Corners => new[]
    {
        Centre - Right * Half.x - Ahead * Half.y, Centre - Right * Half.x + Ahead * Half.y,
        Centre + Right * Half.x + Ahead * Half.y, Centre + Right * Half.x - Ahead * Half.y,
    };

    /// <summary>From a point to its nearest side, and 0 inside it.</summary>
    public float DistanceTo(Vector2 point)
    {
        Vector2 off = point - Centre;
        float x = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(off, Right)) - Half.x), z = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(off, Ahead)) - Half.y);
        return Mathf.Sqrt(x * x + z * z);
    }

    /// <summary>Whether two lie over each other by more than `skin`.</summary>
    public bool Overlaps(in FloorBox other, float skin)
    {
        Vector2 between = other.Centre - Centre;
        return !Apart(Right, other, between, skin) && !Apart(Ahead, other, between, skin)
            && !Apart(other.Right, other, between, skin) && !Apart(other.Ahead, other, between, skin);
    }

    private bool Apart(Vector2 along, in FloorBox other, Vector2 between, float skin) =>
        Mathf.Abs(Vector2.Dot(between, along)) >= Span(along) + other.Span(along) - skin;

    private float Span(Vector2 along) => Half.x * Mathf.Abs(Vector2.Dot(Right, along)) + Half.y * Mathf.Abs(Vector2.Dot(Ahead, along));
}
