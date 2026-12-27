using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// What a spot is to Ruby. A pocket hides her in a fight too: enemies who are after her keep their eyes on her whichever
/// way they face, so a spot behind someone's back is only unseen.
/// </summary>
internal enum Cover : byte { NoFloor, Seen, Unseen, Pocket }

/// <summary>
/// Which of a floor's cells the enemies at their posts would notice Ruby on, and which she can hide on. Every answer is
/// EnemyVision's own. A whole floor takes hundreds of milliseconds, so it is worked out a slice at a time (Step).
/// </summary>
internal sealed class LevelSightMap
{
    private const int CellsPerLook = 32;   // between looks at the clock

    private readonly (EnemyController body, EnemyVision vision)[] _enemies;
    private readonly Transform _ruby;
    private readonly float _height;
    private readonly Cover[] _cells;
    private int _next;

    /// <summary>Asks the grid's bare bake what is floor, so not inside a PlayGrid: a prop's skin is where she hides.</summary>
    public LevelSightMap(PathGrid grid, IReadOnlyList<EnemyController> enemies, Transform ruby)
    {
        Grid = grid;
        // Awake hasn't run, so their own Vision isn't there yet.
        _enemies = enemies.Select(enemy => (enemy, new EnemyVision(enemy))).ToArray();
        _ruby = ruby;
        _height = ruby.position.y;
        _cells = new Cover[grid.CellCount];
        for (int cell = 0; cell < _cells.Length; cell++)
            if (grid.IsWalkable(grid.CellOf(cell), PropRule.Careful)) _cells[cell] = Cover.Unseen;

        var inside = new List<int>();
        foreach (GridObstacle prop in Object.FindObjectsByType<GridObstacle>())
            foreach (Collider collider in prop.GetComponentsInChildren<Collider>())
                if (!collider.isTrigger) grid.CollectInside(collider, inside);
        foreach (int cell in inside) _cells[cell] = Cover.NoFloor;
    }

    public PathGrid Grid { get; }
    public bool Done => _next == _cells.Length;
    public Cover this[int cell] => _cells[cell];

    /// <summary>Carries on from the last cell for about this long, and always by a few cells.</summary>
    public void Step(double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            for (int i = 0; i < CellsPerLook && !Done; i++, _next++)
                if (_cells[_next] != Cover.NoFloor) _cells[_next] = At(Grid.CellToWorld(Grid.CellOf(_next)));
        }
        while (!Done && clock.Elapsed.TotalMilliseconds < milliseconds);
    }

    private Cover At(Vector3 point)
    {
        point.y = _height;
        bool open = false, behindObject = false;
        foreach ((EnemyController body, EnemyVision vision) in _enemies)
        {
            if (VelocityUtil.FlatDistance(body.transform.position, point) > body.ViewRange) continue;
            bool inView = vision.InView(point);
            // One clear line already means it is no pocket, so only a line that could see her is worth a ray.
            if (open && !inView) continue;
            // Ruby is passed because nobody has a player yet to see past.
            Collider hides = vision.WhatHides(point, _ruby);
            if (hides == null)
            {
                if (inView) return Cover.Seen;
                open = true;
            }
            else if (HidingPocket.IsObject(hides)) behindObject = true;
        }
        return behindObject && !open ? Cover.Pocket : Cover.Unseen;
    }
}
