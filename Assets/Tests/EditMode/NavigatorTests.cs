using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// GridNavigator's chase on small built floors, with a stand-in agent that records what it was told, and Steering's
/// turning maths.
/// </summary>
public class NavigatorTests
{
    // A body with no collider, made after the bake so the grid never sees it, that records its last order.
    private sealed class TestAgent : IPathAgent
    {
        public TestAgent(Vector3 at, PropRule rule)
        {
            var go = new GameObject("Test agent");
            go.transform.position = at;
            Body = go.AddComponent<Rigidbody>();
            PropRule = rule;
        }

        public Rigidbody Body { get; }
        public PropRule PropRule { get; set; }
        public float StuckTime { get; set; } = 0.5f;
        public Vector3 Target;
        public float Speed;
        public bool Frozen;
        // Someone standing here: the agent can't get within the radius of it.
        public Vector3? Taken;
        public float TakenRadius;
        public bool MustReach;
        public float StopIn;
        public int Stops;
        public int Moves;

        public void MoveToward(Vector3 target, float speed, bool mustReach, float stopIn)
        {
            Target = target;
            Speed = speed;
            MustReach = mustReach;
            StopIn = stopIn;
            Moves++;
        }

        public void Stop()
        {
            Stops++;
            Speed = 0f;
        }

        /// <summary>Carries out the last order for `dt`: straight at the target, no physics.</summary>
        public void Advance(float dt)
        {
            if (Frozen || Speed <= 0f) return;
            Vector3 at = Body.position;
            Vector3 toward = Target - at;
            toward.y = 0f;
            Vector3 next = at + Vector3.ClampMagnitude(toward, Speed * dt);
            if (Taken.HasValue && VelocityUtil.FlatDistance(next, Taken.Value) < TakenRadius) return;
            Body.position = next;
            Body.transform.position = next;
        }

        public void Destroy() => Object.DestroyImmediate(Body.gameObject);
    }

    private static Transform MakeTarget(Vector3 at)
    {
        var target = new GameObject("Chase target").transform;
        target.position = at;
        return target;
    }

    [Test]
    public void ClearLineSteersStraightAtTheTarget()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(-3f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(floor.At(3f, 0.125f));
        try
        {
            var navigator = new GridNavigator(agent);
            Assert.AreEqual(NavResult.Moving, navigator.ChaseTo(target, 10f, 0f));
            Assert.AreEqual(target.position, agent.Target, "should steer straight at the target");
            Assert.IsTrue(agent.MustReach, "a clear line's end is a point to reach");
            Assert.AreEqual(6f, agent.StopIn, 0.01f, "stopIn should be the flat distance");
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    [Test]
    public void BlockedLineFollowsTheField()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 1f, 6f);
        floor.Bake();
        var agent = new TestAgent(floor.At(-3f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(floor.At(3f, 0.125f));
        try
        {
            var navigator = new GridNavigator(agent);
            Assert.AreEqual(NavResult.Moving, navigator.ChaseTo(target, 10f, 0f));
            Assert.Less(agent.Target.x, TestFloor.Origin.x, "the first step should stay on the agent's side of the wall");
            Assert.IsFalse(agent.MustReach, "a field step short of the goal rolls ahead");
            Assert.IsTrue(float.IsPositiveInfinity(agent.StopIn), "a field step short of the goal can't say where the walk ends");
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    [Test]
    public void ArrivesAndStops()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(0f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(floor.At(0.3f, 0.125f));
        try
        {
            Assert.AreEqual(NavResult.Arrived, new GridNavigator(agent).ChaseTo(target, 10f, 0f));
            Assert.AreEqual(1, agent.Stops, "arriving should stop the agent");
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    [Test]
    public void UnreachableTargetStopsAndWarnsOnce()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 2.25f, 5f, 0.5f);
        floor.Wall(0f, -2.25f, 5f, 0.5f);
        floor.Wall(-2.25f, 0f, 0.5f, 5f);
        floor.Wall(2.25f, 1.625f, 0.5f, 1.75f);
        floor.Wall(2.25f, -1.625f, 0.5f, 1.75f);
#if RUBY_DEBUG_LOGS
        LogAssert.Expect(LogType.Log, new Regex("baked"));   // the bake's own line, with debug logs on
#endif
        floor.Bake();
        GridObstacle door = floor.Prop(2.25f, 0f, 0.5f, 1.5f, 30f);
        door.MarkNow(0f);
        var agent = new TestAgent(floor.At(6f, 0.125f), PropRule.Careful);
        Transform target = MakeTarget(floor.At(0.125f, 0.125f));
        try
        {
            var navigator = new GridNavigator(agent);
            LogAssert.Expect(LogType.Warning, new Regex("Test agent: no path"));
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(NavResult.Unreachable, navigator.ChaseTo(target, 10f, 0f), "a sealed room should be unreachable");
            Assert.AreEqual(3, agent.Stops, "each failed call should stop the agent");
            LogAssert.NoUnexpectedReceived();

            door.gameObject.SetActive(false);
            Assert.AreEqual(NavResult.Moving, navigator.ChaseTo(target, 10f, 1f), "with the door gone the chase should go on");
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    [Test]
    public void OffTheGridWarnsOnceWhileShoved()
    {
        using var floor = new TestFloor();
#if RUBY_DEBUG_LOGS
        LogAssert.Expect(LogType.Log, new Regex("baked"));   // the bake's own line, with debug logs on
#endif
        floor.Bake();
        var agent = new TestAgent(floor.At(30f, 0.125f), PropRule.Forceful);   // past the 20 m floor's edge
        Transform target = MakeTarget(floor.At(0f, 0.125f));
        try
        {
            var navigator = new GridNavigator(agent);
            LogAssert.Expect(LogType.Warning, new Regex("Test agent: is not on any PathGrid"));
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(NavResult.Unreachable, navigator.ChaseTo(target, 10f, 0f));
                agent.Body.position += Vector3.right * 0.1f;   // shoved a little each step
            }
            LogAssert.NoUnexpectedReceived();
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    // A closed room: walls on all four sides of a 4 m square round the floor's centre.
    private static void SealedRoom(TestFloor floor)
    {
        floor.Wall(0f, 2.5f, 6f, 1f);
        floor.Wall(0f, -2.5f, 6f, 1f);
        floor.Wall(2.5f, 0f, 1f, 6f);
        floor.Wall(-2.5f, 0f, 1f, 6f);
    }

    [Test]
    public void GetCloseApproachesATargetWithNoPath()
    {
        using var floor = new TestFloor();
        SealedRoom(floor);
#if RUBY_DEBUG_LOGS
        LogAssert.Expect(LogType.Log, new Regex("baked"));   // the bake's own line, with debug logs on
#endif
        floor.Bake();
        var agent = new TestAgent(floor.At(-7f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(floor.At(0f, 0.125f));
        try
        {
            var navigator = new GridNavigator(agent);
            LogAssert.Expect(LogType.Warning, new Regex("goes as near as it can get"));
            Assert.AreEqual(NavResult.Moving, navigator.ChaseTo(target, 10f, 0f, getClose: true));
            Assert.Greater(agent.Speed, 0f, "it should walk, not stand still");
            Vector3 aim = agent.Target - TestFloor.Origin;
            Assert.Greater(Mathf.Max(Mathf.Abs(aim.x), Mathf.Abs(aim.z)), 3f, "it should walk to ground outside the room's walls");
            Assert.AreEqual(NavResult.Moving, navigator.ChaseTo(target, 10f, Dt, getClose: true));
            LogAssert.NoUnexpectedReceived();   // warned once, not every step
        }
        finally { agent.Destroy(); Object.DestroyImmediate(target.gameObject); }
    }

    [Test]
    public void FindGroundNearGivesThePointThenAPreferredSpotThenTheNearest()
    {
        using var floor = new TestFloor();
        SealedRoom(floor);
        floor.Bake();
        var agent = new TestAgent(floor.At(-7f, 0.125f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 outside = floor.At(6f, 6f);
            Assert.AreEqual(GroundFound.Point, navigator.FindGroundNear(outside, null, out Vector3 spot));
            Assert.AreEqual(outside, spot);

            Vector3 inside = floor.At(0f, 0f);
            var preferred = new[] { floor.At(0.5f, 0.5f), floor.At(0f, 4f) };   // one walled in with the point, one outside
            Assert.AreEqual(GroundFound.Preferred, navigator.FindGroundNear(inside, preferred, out spot));
            Assert.AreEqual(preferred[1], spot);

            Assert.AreEqual(GroundFound.Nearest, navigator.FindGroundNear(inside, null, out spot));
            Assert.IsTrue(floor.Grid.Reaches(agent.Body.position, spot, PropRule.Careful));
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void SpotAwayGivesGroundAwayFromTheThreat()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(0f, 0.125f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Assert.IsTrue(navigator.TryFindSpotAway(floor.At(3f, 0.125f), 1.5f, out Vector3 spot));
            Assert.Less(spot.x, agent.Body.position.x, "away from a threat to the east is west");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void TargetOnAnotherFloorFails()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var upstairs = new GameObject("Upstairs").AddComponent<PathGrid>();
        upstairs.transform.position = TestFloor.Origin + Vector3.up * 10f;
        PathGrid.All.Add(upstairs);
        var agent = new TestAgent(floor.At(0f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(TestFloor.Origin + new Vector3(2f, 10f, 0.125f));
        try
        {
            upstairs.Bake();
            LogAssert.Expect(LogType.Warning, new Regex("Chase target is on another floor.*Upstairs"));
            Assert.AreEqual(NavResult.Unreachable, new GridNavigator(agent).ChaseTo(target, 10f, 0f));
        }
        finally
        {
            PathGrid.All.Remove(upstairs);
            Object.DestroyImmediate(upstairs.gameObject);
            agent.Destroy();
            Object.DestroyImmediate(target.gameObject);
        }
    }

    [Test]
    public void TurnTowardCapsTheTurn()
    {
        Vector3 turned = Steering.TurnToward(Vector3.right, Vector3.forward, 30f);
        Assert.AreEqual(30f, Vector3.Angle(Vector3.right, turned), 0.01f, "the turn should be capped at 30 degrees");
        Assert.AreEqual(Vector3.right, Steering.TurnToward(Vector3.right, Vector3.zero, 30f), "no direction should mean no turn");
        Assert.AreEqual(1f, Steering.SpeedToFit(10f, 360f, 0.1f, 90f), 0.001f, "the fitted speed shouldn't drop below a tenth");
        Assert.AreEqual(10f, Steering.SpeedToFit(10f, 360f, 0.1f, 20f), 0.001f, "a point nearly ahead shouldn't slow them");
    }

    // ---- point and area walks ----------------------------------------------------------------------------------------

    // The project's physics step, so "resumed after a gap" reads the steps as a game would.
    private static float Dt => Time.fixedDeltaTime;

    // Walks the agent with `walk` until it reports anything but Moving, up to `steps`. Returns the last result and how many
    // steps it took.
    private static (NavResult result, int steps) Walk(TestAgent agent, System.Func<float, NavResult> walk, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            NavResult result = walk(i * Dt);
            if (result != NavResult.Moving) return (result, i);
            agent.Advance(Dt);
        }
        return (NavResult.Moving, steps);
    }

    [Test]
    public void WalkToGoesRoundAWallAndArrives()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 1f, 6f);
        floor.Bake();
        var agent = new TestAgent(floor.At(-4f, 0.125f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 point = floor.At(4f, 0.125f);
            (NavResult result, _) = Walk(agent, now => navigator.WalkTo(point, 5f, now), 800);
            Assert.AreEqual(NavResult.Arrived, result);
            Assert.Less(VelocityUtil.FlatDistance(agent.Body.position, point), 0.5f);
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void WalkToFollowsANewPoint()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(-4f, 0.125f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 first = floor.At(4f, 0.125f), second = floor.At(0f, 6f);
            for (int i = 0; i < 40; i++)
            {
                navigator.WalkTo(first, 5f, i * Dt);
                agent.Advance(Dt);
            }
            (NavResult result, _) = Walk(agent, now => navigator.WalkTo(second, 5f, 40 * Dt + now), 800);
            Assert.AreEqual(NavResult.Arrived, result);
            Assert.Less(VelocityUtil.FlatDistance(agent.Body.position, second), 0.5f, "it should arrive at the new point");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void WalkToNoticesASealedDoorway()
    {
        using var floor = new TestFloor();
        // A wall across the floor with one 1.5 m doorway at x = 0.
        floor.Wall(-5.375f, 0f, 9.25f, 0.4f);
        floor.Wall(5.375f, 0f, 9.25f, 0.4f);
        floor.Bake();
        var agent = new TestAgent(floor.At(0f, -6f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 point = floor.At(0f, 6f);
            Assert.AreEqual(NavResult.Moving, navigator.WalkTo(point, 5f, 0f));
            floor.Prop(0f, 0f, 1.6f, 0.4f, 200f).MarkNow(0f);
            LogAssert.Expect(LogType.Warning, new Regex("no path"));
            (NavResult result, int steps) = Walk(agent, now => navigator.WalkTo(point, 5f, Dt + now), 20);
            Assert.AreEqual(NavResult.Unreachable, result, $"still walking after {steps} steps");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void BlockedAfterStuckTime()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(-4f, 0.125f), PropRule.Careful) { Frozen = true };
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 point = floor.At(4f, 0.125f);
            (NavResult result, int steps) = Walk(agent, now => navigator.WalkTo(point, 5f, now), 200);
            int stuckSteps = Mathf.RoundToInt(agent.StuckTime / Dt);
            Assert.AreEqual(NavResult.Blocked, result);
            Assert.GreaterOrEqual(steps, stuckSteps - 1, "blocked before Stuck Time");
            Assert.LessOrEqual(steps, stuckSteps + 1, "not blocked once Stuck Time passed");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void AreaWalkArrivesInsideWhenTheCentreIsTaken()
    {
        using var floor = new TestFloor();
        floor.Bake();
        Vector3 centre = floor.At(4f, 0.125f);
        var agent = new TestAgent(floor.At(-4f, 0.125f), PropRule.Careful) { Taken = centre, TakenRadius = 0.8f };
        try
        {
            var navigator = new GridNavigator(agent);
            GridArea area = GridArea.Circle(centre, 1.5f);
            (NavResult result, _) = Walk(agent, now => navigator.WalkToArea(area, 5f, now), 800);
            Assert.AreEqual(NavResult.Arrived, result);
            Assert.IsTrue(area.Contains(agent.Body.position), "it should end inside the area");
            Assert.Greater(VelocityUtil.FlatDistance(agent.Body.position, centre), 0.3f, "it can't have reached the taken centre");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void WalkFieldIsKeptPerRule()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(-4f, 0.125f), PropRule.Careful);
        try
        {
            var navigator = new GridNavigator(agent);
            Vector3 point = floor.At(4f, 0.125f);
            navigator.WalkTo(point, 5f, 0f);
            agent.PropRule = PropRule.Forceful;
            navigator.WalkTo(point, 5f, Dt);
            agent.PropRule = PropRule.Careful;
            navigator.WalkTo(point, 5f, 2f * Dt);
            agent.PropRule = PropRule.Forceful;
            // The heap's size, not the per-thread count, which Unity's Mono doesn't keep.
            long before = System.GC.GetTotalMemory(false);
            navigator.WalkTo(point, 5f, 3f * Dt);
            long allocated = System.GC.GetTotalMemory(false) - before;
            Assert.Less(allocated, 50000, $"switching back to a rule walked before allocated {allocated} bytes: a whole new field");
        }
        finally { agent.Destroy(); }
    }

    [Test]
    public void OffFloorTargetsWarnOncePerEpisode()
    {
        using var floor = new TestFloor();
        floor.Bake();
        var agent = new TestAgent(floor.At(0f, 0.125f), PropRule.Forceful);
        Transform target = MakeTarget(TestFloor.Origin + new Vector3(60f, 1f, 60f));
        int warnings = 0;
        void Count(string message, string trace, LogType type) { if (type == LogType.Warning) warnings++; }
        Application.logMessageReceived += Count;
        try
        {
            var navigator = new GridNavigator(agent);
            // A chase and the grace's walk taking turns, as sight flickers at an off-floor Ruby, the point creeping.
            for (int i = 0; i < 20; i++)
            {
                navigator.ChaseTo(target, 10f, i * Dt);
                navigator.WalkTo(target.position + Vector3.right * (0.1f * i), 10f, i * Dt);
            }
        }
        finally
        {
            Application.logMessageReceived -= Count;
            agent.Destroy();
            Object.DestroyImmediate(target.gameObject);
        }
        Assert.LessOrEqual(warnings, 2, "each reason should warn once while nothing has changed, not every flicker");
    }
}
