using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>Loop goes round the points in order, Ping Pong there and back, and Random picks any point but the one they're
/// on and the one they came from.</summary>
// Values are explicit because Unity saves the number: a new mode takes a new number.
public enum PatrolMode { Loop = 0, PingPong = 1, Random = 2 }

/// <summary>One stop on a patrol route: an area to reach, so a centre someone else stands on can't stall the walk.</summary>
[Serializable]
public class PatrolPoint
{
    [SerializeField] private Vector3 _position;
    [SerializeField] private AreaShape _shape;
    [Tooltip("The circle's radius (m).")]
    [SerializeField, Min(0.1f)] private float _radius = 1f;
    [Tooltip("The rectangle's size on X and Z (m), lined up with the world's axes.")]
    [SerializeField] private Vector2 _size = new(2f, 2f);
    [Tooltip("Seconds to pause here. Below 0, the enemy's own pause applies.")]
    [SerializeField] private float _pauseTime = -1f;

    public Vector3 Position => _position;
    public GridArea Area => _shape == AreaShape.Rectangle ? GridArea.Rectangle(_position, _size) : GridArea.Circle(_position, _radius);
    public bool HasPauseOverride => _pauseTime >= 0f;
    public float PauseTime => _pauseTime;
}

/// <summary>
/// The points an enemy walks, and which one comes next. A route of one point at least WanderSpan across is wandered
/// instead: random spots inside it, one after another.
/// </summary>
[Serializable]
public class PatrolRoute
{
    /// <summary>A lone point this wide or wider is wandered rather than walked to.</summary>
    public const float WanderSpan = 4f;

    [SerializeField] private PatrolMode _mode;
    [SerializeField] private List<PatrolPoint> _points = new();

    public PatrolMode Mode => _mode;
    public int Count => _points.Count;
    public PatrolPoint this[int index] => _points[index];

    public bool Wanders => _points.Count == 1 && _points[0].Area.Span >= WanderSpan;

    /// <summary>
    /// The point after `index`, having come from `cameFrom` (−1 for none). Ping Pong turns at either end, flipping
    /// `direction` (+1 or −1). Random never repeats the point they stand on and avoids going back; when that leaves nothing
    /// (two points) going back is the only walk.
    /// </summary>
    public int Next(int index, int cameFrom, ref int direction)
    {
        int count = _points.Count;
        if (count <= 1) return 0;
        if (_mode == PatrolMode.Loop) return (index + 1) % count;
        if (_mode == PatrolMode.PingPong)
        {
            int next = index + direction;
            if (next >= 0 && next < count) return next;
            direction = -direction;
            return index + direction;
        }

        bool avoidBack = cameFrom >= 0 && cameFrom < count && cameFrom != index && count > 2;
        int choices = count - 1 - (avoidBack ? 1 : 0);
        int pick = Random.Range(0, choices);
        for (int i = 0; i < count; i++)
        {
            if (i == index || (avoidBack && i == cameFrom)) continue;
            if (pick-- == 0) return i;
        }
        return (index + 1) % count;
    }

    /// <summary>The point whose centre is nearest, flat; 0 for an empty route.</summary>
    public int NearestIndex(Vector3 position)
    {
        int best = 0;
        float bestSqr = float.PositiveInfinity;
        for (int i = 0; i < _points.Count; i++)
        {
            Vector3 offset = _points[i].Position - position;
            float sqr = offset.x * offset.x + offset.z * offset.z;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = i;
            }
        }
        return best;
    }
}
