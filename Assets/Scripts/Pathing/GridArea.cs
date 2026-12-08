using UnityEngine;

public enum AreaShape { Circle, Rectangle }

/// <summary>
/// A patch of floor: a circle, or a rectangle lined up with X and Z, so one can fill a room or run along a corridor.
/// Only X and Z count: an area is ground, whatever height its centre was placed at.
/// </summary>
public readonly struct GridArea
{
    public readonly Vector3 Centre;
    public readonly AreaShape Shape;
    /// <summary>Half the size on X and Z; a circle's radius on both.</summary>
    public readonly Vector2 HalfSize;

    private GridArea(Vector3 centre, AreaShape shape, Vector2 halfSize)
    {
        Centre = centre;
        Shape = shape;
        HalfSize = halfSize;
    }

    public static GridArea Circle(Vector3 centre, float radius) => new(centre, AreaShape.Circle, new Vector2(radius, radius));

    public static GridArea Rectangle(Vector3 centre, Vector2 size) => new(centre, AreaShape.Rectangle, size * 0.5f);

    /// <summary>How far across it is at its widest: a circle's diameter, a rectangle's longer side.</summary>
    public float Span => 2f * Mathf.Max(HalfSize.x, HalfSize.y);

    public bool Contains(Vector3 point)
    {
        float dx = point.x - Centre.x, dz = point.z - Centre.z;
        if (Shape == AreaShape.Circle) return dx * dx + dz * dz <= HalfSize.x * HalfSize.x;
        return Mathf.Abs(dx) <= HalfSize.x && Mathf.Abs(dz) <= HalfSize.y;
    }
}
