using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Flow fields on small built floors: the lazy flood, its plain-length bound, the walled-off early exit, the step's
/// look-ahead, and the chase field shared per target and rule.
/// </summary>
public class FlowFieldTests
{
    private const float NoBound = 90f;

    // Walks from `start` along the field's steps a quarter metre at a time until it stands in the goal cell, checking every
    // cell it enters is walkable. Returns how many moves it took, or fails.
    private static int WalkToGoal(TestFloor floor, FlowField field, Vector3 start, PropRule rule)
    {
        Vector3 at = start;
        for (int i = 0; i < 400; i++)
        {
            if (field.IsAtGoal(at, 0f)) return i;
            Assert.IsTrue(field.TryGetStep(at, 0f, out Vector3 steer, out _), $"no step at {at - TestFloor.Origin}");
            Vector3 toward = steer - at;
            toward.y = 0f;
            at += Vector3.ClampMagnitude(toward, 0.25f);
            if (i > 0)
            {
                Assert.IsTrue(floor.Grid.WorldToCell(at, out Vector2Int cell), "walked off the grid");
                Assert.IsTrue(floor.Grid.IsWalkable(cell, rule), $"walked into a blocked cell at {at - TestFloor.Origin}");
            }
        }
        Assert.Fail("never reached the goal");
        return -1;
    }

    [Test]
    public void StepLeadsRoundAWall()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 1f, 8f);
        floor.Bake();
        var field = new FlowField(floor.Grid, PropRule.Careful, null);
        field.Flood(floor.At(4f, 0.125f), NoBound);
        WalkToGoal(floor, field, floor.At(-4f, 0.125f), PropRule.Careful);
    }

    [Test]
    public void LazyReadMatchesAFullFlood()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 1f, 8f);
        floor.Wall(-4f, 3f, 4f, 1f);
        floor.Bake();
        Vector3 goal = floor.At(5f, -5f);
        var lazy = new FlowField(floor.Grid, PropRule.Careful, null);
        var spread = new FlowField(floor.Grid, PropRule.Careful, null);
        lazy.Flood(goal, NoBound);
        spread.Flood(goal, NoBound);
        Assert.IsTrue(spread.TryGetStep(floor.At(-9f, 9f), 0f, out _, out _), "the far corner should be reachable");

        for (int i = 0; i < 20; i++)
        {
            Vector3 from = floor.At(-8f + (i % 5) * 3.3f, -7f + (i / 5) * 3.6f);
            bool a = lazy.TryGetStep(from, 0f, out Vector3 stepA, out bool goalA);
            bool b = spread.TryGetStep(from, 0f, out Vector3 stepB, out bool goalB);
            Assert.AreEqual(b, a, $"reachability differs at {from - TestFloor.Origin}");
            Assert.AreEqual(stepB, stepA, $"the step differs at {from - TestFloor.Origin}");
            Assert.AreEqual(goalB, goalA, $"atGoal differs at {from - TestFloor.Origin}");
        }
    }

    [Test]
    public void CorridorIsWalkedNotAvoided()
    {
        using var floor = new TestFloor();
        // A 4 m deep wall across the floor with a 1.5 m corridor through it at x 2..3.5; the long way round is past x = -7.
        floor.Wall(-2.5f, 0f, 9f, 4f);
        floor.Wall(6.75f, 0f, 6.5f, 4f);
        floor.Bake();
        var field = new FlowField(floor.Grid, PropRule.Careful, null);
        field.Flood(floor.At(2.75f, 5f), NoBound);

        var route = new List<Vector3>();
        field.Trace(floor.At(2.75f, -5f), route);
        Assert.Greater(route.Count, 1, "no route traced");
        bool throughCorridor = route.Exists(p => Mathf.Abs(p.z - TestFloor.Origin.z) < 1.5f && p.x > TestFloor.Origin.x + 2f && p.x < TestFloor.Origin.x + 3.5f);
        Assert.IsTrue(throughCorridor, "the route avoided the corridor");
    }

    [Test]
    public void BoundIsPlainLength()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 1.25f, 14f, 1f);
        floor.Wall(0f, -1.25f, 14f, 1f);
        floor.Bake();
        var field = new FlowField(floor.Grid, PropRule.Careful, null);
        field.Flood(floor.At(-6f, 0.125f), 10f);
        Assert.IsTrue(field.TryGetStep(floor.At(3f, 0.125f), 0f, out _, out _), "9 m down the corridor should be inside a 10 m bound");
        Assert.IsFalse(field.TryGetStep(floor.At(5f, 0.125f), 0f, out _, out _), "11 m down the corridor should be past a 10 m bound");
    }

    [Test]
    public void WalledOffReadFailsFast()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 2.25f, 5f, 0.5f);
        floor.Wall(0f, -2.25f, 5f, 0.5f);
        floor.Wall(-2.25f, 0f, 0.5f, 5f);
        floor.Wall(2.25f, 0f, 0.5f, 5f);
        floor.Bake();
        var field = new FlowField(floor.Grid, PropRule.Careful, null);
        field.Flood(floor.At(6f, 0.125f), NoBound);
        Assert.IsFalse(field.TryGetStep(floor.At(0.125f, 0.125f), 0f, out _, out _), "a step out of a sealed room");
    }

    [Test]
    public void ChaseFieldIsSharedAndFollows()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var target = new GameObject("Chase target").transform;
        try
        {
            target.position = floor.At(4f, 0.125f);
            FlowField field = floor.Grid.FieldToward(target, PropRule.Forceful);
            Assert.AreSame(field, floor.Grid.FieldToward(target, PropRule.Forceful), "each call should share one field");
            Assert.AreNotSame(field, floor.Grid.FieldToward(target, PropRule.Careful), "each rule should have its own field");
            Assert.IsTrue(field.TryGetStep(floor.At(-4f, 0.125f), 0f, out _, out _));
            Assert.IsTrue(field.IsAtGoal(floor.At(4f, 0.125f), 0f));

            target.position = floor.At(4f, 0.625f);
            Assert.IsTrue(field.IsAtGoal(floor.At(4f, 0.625f), 0.3f), "the field didn't follow its target");
        }
        finally
        {
            Object.DestroyImmediate(target.gameObject);
        }
    }

    [Test]
    public void CollectReachedStaysInTheBound()
    {
        using var floor = new TestFloor();
        floor.Wall(1f, 0f, 0.4f, 20f);
        floor.Bake();
        var field = new FlowField(floor.Grid, PropRule.Careful, null);
        Vector3 goal = floor.At(0f, 0.125f);
        field.Flood(goal, 3f);
        var points = new List<Vector3>();
        field.CollectReached(points);
        Assert.Greater(points.Count, 0);
        foreach (Vector3 point in points)
        {
            Assert.LessOrEqual(VelocityUtil.FlatDistance(point, goal), 3.3f, $"{point - TestFloor.Origin} is past the bound");
            Assert.LessOrEqual(point.x - TestFloor.Origin.x, 1f, $"{point - TestFloor.Origin} is through the wall");
        }
    }
}
