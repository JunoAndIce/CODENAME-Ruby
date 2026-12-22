using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class GrappleTests
{
    // Far from the origin, so nothing else in the test runner's scene is in the way.
    private static readonly Vector3 Origin = new Vector3(7000f, 1f, 7000f);

    private readonly List<Object> _made = new();

    [TearDown]
    public void TearDown()
    {
        foreach (Object made in _made)
            if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
    }

    private T Track<T>(T made) where T : Object
    {
        _made.Add(made);
        return made;
    }

    private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 0.001f)
    {
        Assert.That(Vector3.Distance(expected, actual), Is.LessThan(tolerance), $"expected {expected:F4}, got {actual:F4}");
    }

    // ---- the walk limit and shared pieces ------------------------------------------------

    [Test]
    public void WalkLimitCutsOnlyTheOutwardPart()
    {
        var limit = new WalkLimit(Vector3.right, 0f, 0f);
        AssertVector(new Vector3(0f, 0f, 4f), limit.Apply(new Vector3(15f, 0f, 4f)));
    }

    [Test]
    public void WalkLimitLetsSlackThrough()
    {
        var limit = new WalkLimit(Vector3.right, 5f, 0f);
        AssertVector(new Vector3(5f, 0f, 0f), limit.Apply(new Vector3(15f, 0f, 0f)));
        AssertVector(new Vector3(-15f, 0f, 0f), limit.Apply(new Vector3(-15f, 0f, 0f)));
    }

    [Test]
    public void WalkLimitDragsAtTheDragFraction()
    {
        AssertVector(new Vector3(5f, 0f, 0f), new WalkLimit(Vector3.right, 0f, 0.5f).Apply(new Vector3(10f, 0f, 0f)));
        AssertVector(Vector3.zero, new WalkLimit(Vector3.right, -20f, 0.5f).Apply(new Vector3(10f, 0f, 0f)));
    }

    [Test]
    public void ShareIsThePushRule()
    {
        Assert.That(PushLimit.Share(10f, 60f), Is.EqualTo(0.8333f).Within(0.001f));
        Assert.That(PushLimit.Share(60f, 60f), Is.EqualTo(0f).Within(0.0001f));
        Assert.That(PushLimit.Share(90f, 60f), Is.EqualTo(0f).Within(0.0001f));
    }

    [Test]
    public void ReachOfABoxIsItsHalfDiagonalPlusOffset()
    {
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.transform.position = Origin + new Vector3(2f, 0f, 0f);
        var body = box.AddComponent<Rigidbody>();
        var trigger = new GameObject("Trigger");
        trigger.transform.SetParent(box.transform, false);
        var sphere = trigger.AddComponent<SphereCollider>();
        sphere.isTrigger = true;
        sphere.radius = 5f;
        Physics.SyncTransforms();

        var colliders = new List<Collider>();
        Footprint.SolidColliders(body, colliders);
        Assert.That(colliders.Count, Is.EqualTo(1));
        Assert.That(Footprint.Reach(colliders, Origin), Is.EqualTo(2.7071f).Within(0.001f));
    }

    [Test]
    public void ReachOfATippedBoxUsesItsFloorFaces()
    {
        // Tipped onto its side, the box's own y runs along the floor and its z stands up.
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.transform.position = Origin + new Vector3(2f, 0f, 0f);
        box.transform.localScale = new Vector3(2f, 1f, 0.5f);
        box.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        Physics.SyncTransforms();

        var colliders = new List<Collider> { box.GetComponent<Collider>() };
        Assert.That(Footprint.Reach(colliders, box.transform.position), Is.EqualTo(0.5f * Mathf.Sqrt(5f)).Within(0.001f));
    }

    [Test]
    public void TumblingBoxHasNoFootprint()
    {
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.transform.position = Origin;
        box.transform.rotation = Quaternion.Euler(45f, 0f, 30f);
        Assert.IsFalse(Footprint.BoxFootprint(box.GetComponent<BoxCollider>(), out _, out _, out _));

        box.transform.rotation = Quaternion.Euler(270f, 37f, 0f);
        Assert.IsTrue(Footprint.BoxFootprint(box.GetComponent<BoxCollider>(), out _, out _, out _), "on its side it rests on a face");
    }

    // ---- nodes and marking ---------------------------------------------------------------

    private const float NodeHeight = 0.5f;
    private const float Snap = 2f;
    private const float Range = 9f;

    // Ruby's stand-in: a capsule on a body, at the floor's centre, her centre of mass at node height.
    private Rigidbody Ruby(TestFloor floor)
    {
        var ruby = Track(GameObject.CreatePrimitive(PrimitiveType.Capsule));
        ruby.transform.position = floor.At(0f, 0f) + Vector3.up * NodeHeight;
        ruby.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
        var body = ruby.AddComponent<Rigidbody>();
        body.isKinematic = true;
        return body;
    }

    private GrappleNode Node(TestFloor floor, float x, float z)
    {
        var go = Track(new GameObject($"Test node ({x}, {z})"));
        go.transform.position = floor.At(x, z) + Vector3.up * NodeHeight;
        var node = go.AddComponent<GrappleNode>();
        node.Bind();
        return node;
    }

    private static GrappleNode Best(Rigidbody ruby, Vector3 cursor, GrappleNode current, params GrappleNode[] nodes)
    {
        Physics.SyncTransforms();
        return GrappleNode.FindBest(nodes, ruby.position, cursor, Range, Snap, current, ruby);
    }

    [Test]
    public void NearestTheCursorWins()
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        GrappleNode near = Node(floor, 3f, 0f), far = Node(floor, 5f, 0f);
        Assert.AreSame(far, Best(ruby, floor.At(4.6f, 0f), null, near, far));
    }

    [Test]
    public void OutsideSnapRadiusOrRangeIsSkipped()
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 0f);
        Assert.IsNull(Best(ruby, floor.At(3f, 2.5f), null, node));
        GrappleNode distant = Node(floor, 10f, 0f);
        Assert.IsNull(Best(ruby, floor.At(10f, 0f), null, distant));
    }

    [Test]
    public void NodeOnABodySitsOnTopWhicheverWayItLies()
    {
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.transform.position = Origin;
        box.transform.localScale = new Vector3(2f, 1f, 0.5f);
        var node = box.AddComponent<GrappleNode>();
        node.Bind();
        Physics.SyncTransforms();
        Assert.That(Vector3.Distance(node.AnchorPoint, Origin + Vector3.up * 0.5f), Is.LessThan(0.001f), "upright, on its top face");

        // Tipped onto its side, the box's own z stands up: half of 0.5 above the centre.
        box.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        Physics.SyncTransforms();
        Assert.That(Vector3.Distance(node.AnchorPoint, Origin + Vector3.up * 0.25f), Is.LessThan(0.001f), "tipped, on the face that is now on top");
    }

    [Test]
    public void OriginIsTheNewestRecordOnTheHost()
    {
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.transform.position = Origin;
        Rigidbody host = box.AddComponent<Rigidbody>();
        var first = new GameObject("First node").AddComponent<GrappleNode>();
        var second = new GameObject("Second node").AddComponent<GrappleNode>();
        Track(first.gameObject);
        Track(second.gameObject);
        first.transform.SetParent(box.transform, false);
        second.transform.SetParent(box.transform, false);
        first.Bind();
        second.Bind();
        GrappleNode.All.Add(first);
        GrappleNode.All.Add(second);
        try
        {
            Assert.IsFalse(GrappleNode.TryGetOrigin(host, out _, out _), "no node on it has been held");
            first.NoteHeld(Origin + Vector3.right, 1f);
            second.NoteHeld(Origin + Vector3.left, 2f);
            Assert.IsTrue(GrappleNode.TryGetOrigin(host, out Vector3 at, out float time));
            AssertVector(Origin + Vector3.left, at);
            Assert.AreEqual(2f, time, "the newest of the host's records");
            Assert.IsTrue(second.HasHeldFrom);
        }
        finally
        {
            GrappleNode.All.Remove(first);
            GrappleNode.All.Remove(second);
        }
    }

    // What the chain can't go through, the whip can't be thrown through.
    [TestCase(0f, 3f, false)]     // a wall
    [TestCase(40f, 2f, false)]    // a big crate
    [TestCase(20f, 2f, true)]     // something small, however tall
    [TestCase(0f, 0.7f, true)]    // a counter, waist-high on her
    public void OnlyWhatStopsTheChainBlocksSight(float kg, float height, bool seen)
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 4f, 0f);
        if (kg > 0f) floor.Prop(2f, 0f, 1f, 4f, kg, height);
        else floor.Block(2f, 0f, 0.5f, 4f, 0f, height);
        Assert.AreEqual(seen, Best(ruby, floor.At(4f, 0f), null, node) == node);
    }

    // The level builder makes every wall from this prefab, so one node on it makes the whole building grabbable.
    [Test]
    public void WallPrefabCarriesNoNode()
    {
        GameObject wall = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Wall.prefab");
        Assert.IsNotNull(wall, "no Wall prefab");
        Assert.IsEmpty(wall.GetComponentsInChildren<GrappleNode>(true));
    }

    [Test]
    public void MountSurfaceDoesntBlock()
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        floor.Wall(4.25f, 0f, 0.5f, 4f);              // its near face at x = 4
        GrappleNode node = Node(floor, 4.2f, 0f);     // set 0.2 m into it, as a node on a wall is
        Assert.AreSame(node, Best(ruby, floor.At(4.2f, 0f), null, node));
    }

    [Test]
    public void MarkHoldsUntilAnotherIsClearlyNearer()
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        GrappleNode current = Node(floor, 4f, 1f), other = Node(floor, 4f, -0.8f);
        Vector3 cursor = floor.At(4f, 0f);
        Assert.AreSame(current, Best(ruby, cursor, current, current, other));
        other.transform.position = floor.At(4f, -0.6f) + Vector3.up * NodeHeight;
        Assert.AreSame(other, Best(ruby, cursor, current, current, other));
    }

    [Test]
    public void OccupiedNodesAreSkipped()
    {
        using var floor = new TestFloor();
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 0f);
        node.IsOccupied = true;
        Assert.IsNull(Best(ruby, floor.At(3f, 0f), null, node));
    }

    // ---- the whip and the tether ---------------------------------------------------------

    [Test]
    public void WhipLandsWithinAQuarterSecond()
    {
        Vector3 head = Origin, target = Origin + Vector3.right * 9f;
        var whip = new WhipChain(head, target, 9f, null, null);
        int landedAt = 0;
        for (int step = 1; step <= 13 && landedAt == 0; step++)
        {
            whip.Step(head, target, 9f, null, TetherRig.Dt);
            AssertVector(head, whip.Points[0]);
            if (whip.Arrived) landedAt = step;
        }
        Assert.That(landedAt, Is.GreaterThan(1), "landed at once");
        Assert.That(landedAt, Is.InRange(2, 13), "didn't land within a quarter second");
        AssertVector(target, whip.Points[whip.PointCount - 1]);
    }

    [Test]
    public void CrackSecondsScaleWithLength()
    {
        Assert.That(WhipChain.CrackSeconds(4f), Is.EqualTo(0.1f).Within(0.0001f));
        Assert.That(WhipChain.CrackSeconds(16f), Is.EqualTo(0.2f).Within(0.0001f));
        Assert.That(WhipChain.CrackSeconds(30f), Is.EqualTo(0.3f).Within(0.0001f));
    }

    [Test]
    public void LaunchLengthClampsToTheHostsMinLength()
    {
        Assert.That(Tether.MinLengthFor(1f, 0.35f, 0.7071f), Is.EqualTo(1.1571f).Within(0.001f));
        Assert.That(Tether.LaunchLength(0.5f, 1.1571f, 9f), Is.EqualTo(1.1571f).Within(0.001f));
        Assert.That(Tether.LaunchLength(12f, 1f, 9f), Is.EqualTo(9f).Within(0.001f));
        using var rig = new TetherRig(10f, 1.2f, length: 0.5f);
        Assert.That(rig.Tether.Length, Is.EqualTo(1.1571f).Within(0.01f), "a hooked 1 m box should start at its min length");
    }

    [Test]
    public void LooseRopePaysOut()
    {
        using var rig = new TetherRig(10f, 3f);
        Vector3 hostStart = rig.Host.position;
        rig.MoveRuby(Vector3.left * 2f);
        rig.Step(5);
        Assert.That(rig.Tether.Length, Is.EqualTo(5f).Within(0.1f));
        Assert.That(Vector3.Distance(hostStart, rig.Host.position), Is.LessThan(0.1f));
    }

    [Test]
    public void PastMaxLengthPullsTheHostNeverHer()
    {
        using var rig = new TetherRig(10f, 3f);
        rig.MoveRuby(Vector3.left * 9f);   // 12 m from the host, past the 9 m max
        Vector3 rubyAt = rig.Ruby.position;
        int steps = 0;
        while (rig.Distance > 9.1f && steps < 30)
        {
            rig.Step();
            steps++;
        }
        Assert.That(rig.Distance, Is.LessThanOrEqualTo(9.1f), "the host never came within max length");
        AssertVector(rubyAt, rig.Ruby.position);
    }

    [Test]
    public void HeldRopeDragsALightHost()
    {
        using var rig = new TetherRig(10f, 3f);
        rig.Tether.Gripped = true;
        rig.RubyWalk = Vector3.left * 5f;
        for (int i = 0; i < 25; i++)
        {
            rig.Step();
            Assert.That(rig.Distance, Is.EqualTo(rig.Tether.Length).Within(0.15f), $"step {i}");
        }
        Assert.That(rig.Host.position.x, Is.LessThan(8003f - 1f), "the host should have followed her");
    }

    [Test]
    public void FixedAnchorStopsHerAtTheLength()
    {
        // Held, the rope stops her at its length; loose, it pays out until Max Chain Length and stops her there.
        using (var held = new TetherRig(0f, 3f, staticNode: true))
        {
            held.Tether.Gripped = true;
            WalkLimit limit = held.Tether.Solve(TetherRig.Dt);
            Assert.That(limit.Apply(Vector3.left * 15f).magnitude, Is.LessThan(0.5f), "held");
            AssertVector(Vector3.forward * 15f, limit.Apply(Vector3.forward * 15f));
        }
        using (var loose = new TetherRig(0f, 9f, staticNode: true))
        {
            WalkLimit limit = loose.Tether.Solve(TetherRig.Dt);
            Assert.That(limit.Apply(Vector3.left * 15f).magnitude, Is.LessThan(0.5f), "loose at max length");
        }
    }

    [Test]
    public void DestroyedHostEndsTheTether()
    {
        using var rig = new TetherRig(10f, 3f);
        Object.DestroyImmediate(rig.Host.gameObject);
        Assert.DoesNotThrow(() => rig.Tether.Solve(TetherRig.Dt));
        Assert.IsTrue(rig.Tether.HostGone);
    }

    [Test]
    public void DisposeUndoesEverything()
    {
        using var rig = new TetherRig(10f, 3f);
        Assert.IsTrue(rig.Node.IsOccupied, "a hooked node should be occupied");
        Assert.AreEqual(CollisionDetectionMode.ContinuousDynamic, rig.Host.collisionDetectionMode);
        rig.Tether.Dispose();
        Assert.IsFalse(rig.Node.IsOccupied);
        Assert.AreEqual(CollisionDetectionMode.Discrete, rig.Host.collisionDetectionMode);
    }

    // ---- the rope catching on corners ----------------------------------------------------

    // Ruby's centre of mass, x and z metres from the floor's centre, at node height.
    private static Vector3 From(TestFloor floor, float x, float z) => floor.At(x, z) + Vector3.up * NodeHeight;

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

    // An L of walls east of Ruby; the node is north-east, round the top end of the upright wall, whose
    // north-west corner is at (1, 3).
    private (Rigidbody ruby, GrappleNode node, RopeWraps wraps) CornerSetup(TestFloor floor)
    {
        floor.Wall(1.25f, 0f, 0.5f, 6f);
        floor.Wall(3f, -2.75f, 4f, 0.5f);
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 4f);
        Physics.SyncTransforms();
        return (ruby, node, new RopeWraps(ruby, node));
    }

    [Test]
    public void RopeCatchesOnACorner()
    {
        using var floor = new TestFloor();
        var (_, node, wraps) = CornerSetup(floor);
        wraps.Update(From(floor, 0f, 0f), node.AnchorPoint, false);

        Assert.AreEqual(1, wraps.Points.Count);
        Vector3 pivot = wraps.Points[0], corner = floor.At(1f, 3f);
        Assert.That(Flat(pivot, corner), Is.LessThan(0.1f), "the pivot should sit at the corner");
        Assert.IsTrue(pivot.x < corner.x || pivot.z > corner.z, "the pivot should be off the wall, not in it");
    }

    [Test]
    public void RopeUnwrapsWhenClear()
    {
        using var floor = new TestFloor();
        var (_, node, wraps) = CornerSetup(floor);
        wraps.Update(From(floor, 0f, 0f), node.AnchorPoint, false);
        Assert.AreEqual(1, wraps.Points.Count, "setup: the rope should be caught");

        wraps.Update(From(floor, 0f, 4.5f), node.AnchorPoint, false);
        Assert.AreEqual(0, wraps.Points.Count);
    }

    [Test]
    public void MovingBodiesCatchUnlessPassing()
    {
        using var floor = new TestFloor();
        floor.Prop(1.5f, 0f, 1f, 1f, 30f);
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 0f);
        Physics.SyncTransforms();

        var caught = new RopeWraps(ruby, node);
        caught.Update(From(floor, 0f, 0f), node.AnchorPoint, false);
        Assert.That(caught.Points.Count, Is.GreaterThan(0), "a crate across the rope should catch it");

        var passing = new RopeWraps(ruby, node);
        passing.Update(From(floor, 0f, 0f), node.AnchorPoint, true);
        Assert.AreEqual(0, passing.Points.Count, "passing moving bodies, the crate shouldn't catch it");
    }

    [Test]
    public void WrappedLengthRunsAlongTheCorners()
    {
        using var floor = new TestFloor();
        var (_, node, wraps) = CornerSetup(floor);
        Vector3 from = From(floor, 0f, 0f);
        wraps.Update(from, node.AnchorPoint, false);
        Assert.AreEqual(1, wraps.Points.Count, "setup: the rope should be caught");

        float spans = Flat(from, wraps.Points[0]) + Flat(wraps.Points[0], node.AnchorPoint);
        Assert.That(wraps.PathLength(from, node.AnchorPoint), Is.EqualTo(spans).Within(0.001f));
    }

    // A 0.2 m pistol-sized host on a body, lying on the floor at (x, z).
    private GrappleNode SmallHost(TestFloor floor, float x, float z)
    {
        var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        go.name = $"Small host ({x}, {z})";
        go.transform.position = floor.At(x, z) + Vector3.up * 0.1f;
        go.transform.localScale = Vector3.one * 0.2f;
        go.AddComponent<Rigidbody>().useGravity = false;
        var node = go.AddComponent<GrappleNode>();
        node.Bind();
        return node;
    }

    [Test]
    public void RopeDoesntCatchRightBesideWhatItHolds()
    {
        // A wall from x = -5 to its end at x = 0, across z = 5.75 to 6.25. The host lies just past its north face,
        // beside its end; Ruby stands just past the end, south-east, so the short rope clips the end face beside the host.
        using var floor = new TestFloor();
        floor.Wall(-2.5f, 6f, 5f, 0.5f);
        Rigidbody ruby = Ruby(floor);
        ruby.position = floor.At(0.4f, 5.4f) + Vector3.up * NodeHeight;
        GrappleNode beside = SmallHost(floor, -0.3f, 6.45f);
        Physics.SyncTransforms();
        var near = new RopeWraps(ruby, beside);
        near.Update(ruby.position, beside.AnchorPoint, false);
        Assert.AreEqual(0, near.Points.Count, "a host against a wall is pulled straight at her, not round the wall it lies by");

        ruby.position = floor.At(1f, 4f) + Vector3.up * NodeHeight;
        GrappleNode behind = SmallHost(floor, -2.5f, 8.5f);
        Physics.SyncTransforms();
        var far = new RopeWraps(ruby, behind);
        far.Update(ruby.position, behind.AnchorPoint, false);
        Assert.That(far.Points.Count, Is.GreaterThan(0), "a host well round the wall still wraps it");
    }

    [Test]
    public void RopeCatchesOnATippedCratesCorner()
    {
        // The upright wall of CornerSetup, built as a box tipped onto its side: its own y runs north, its z stands up.
        using var floor = new TestFloor();
        var tipped = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        tipped.transform.position = floor.At(1.25f, 0f) + Vector3.up * 1.5f;
        tipped.transform.localScale = new Vector3(0.5f, 6f, 3f);
        tipped.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 4f);
        Physics.SyncTransforms();
        var wraps = new RopeWraps(ruby, node);

        wraps.Update(From(floor, 0f, 0f), node.AnchorPoint, false);
        Assert.AreEqual(1, wraps.Points.Count);
        Vector3 pivot = wraps.Points[0];
        Assert.That(Flat(pivot, floor.At(1f, 3f)), Is.LessThan(0.1f), "the pivot should sit at the floor corner");
        Assert.That(pivot.y - floor.At(0f, 0f).y, Is.EqualTo(NodeHeight).Within(0.1f), "the pivot should be at the rope's height");
    }

    [Test]
    public void RopePassesOverALowTop()
    {
        // The rope runs down from her to the node and dips through a low box's top: it passes over, it doesn't wrap.
        using var floor = new TestFloor();
        floor.Block(1.5f, 0f, 1f, 1f, 0f, 0.8f);
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 3f, 0f);
        Physics.SyncTransforms();
        var wraps = new RopeWraps(ruby, node);

        wraps.Update(floor.At(0f, 0f) + Vector3.up * 1.2f, node.AnchorPoint, false);
        Assert.AreEqual(0, wraps.Points.Count);
    }

    [Test]
    public void FifthCornerWarnsOnce()
    {
        // Circling a square post with the node off to the east wraps one corner a quarter turn. The fifth comes at a
        // turn and a quarter (450 degrees), and the next update meets it again: one warning across the two.
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 1f, 1f);
        Rigidbody ruby = Ruby(floor);
        GrappleNode node = Node(floor, 6f, 0f);
        ruby.transform.position = floor.At(0f, -8f);
        Physics.SyncTransforms();
        var wraps = new RopeWraps(ruby, node);

        // Counted rather than asserted as the only log: with debug logs on, each catch logs a line of its own.
        int warnings = 0;
        void Count(string message, string trace, LogType type) { if (type == LogType.Warning && message.Contains("caught on more than 4 corners")) warnings++; }
        Application.logMessageReceived += Count;
        try
        {
            for (int degrees = 0; degrees <= 460; degrees += 10)
            {
                float a = degrees * Mathf.Deg2Rad;
                wraps.Update(From(floor, 2f * Mathf.Cos(a), 2f * Mathf.Sin(a)), node.AnchorPoint, false);
            }
        }
        finally { Application.logMessageReceived -= Count; }
        Assert.AreEqual(4, wraps.Points.Count, "the rope should keep four corners and pass through the fifth");
        Assert.AreEqual(1, warnings, "the full rope should warn once across the two updates that meet the fifth corner");
    }

    // ---- pull: tap, hold and the grip ----------------------------------------------------

    private static PullReading Reading() => new(0.2f, 0.25f);

    [Test]
    public void QuickReleaseYanksAtOnce()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.1f);
        pull.Update(false, 0.15f, 0.1f);
        Assert.IsTrue(pull.YankNow, "the yank shouldn't wait to see whether a second press comes");
        pull.Update(false, 0.17f, 0.1f);
        Assert.IsFalse(pull.YankNow, "a yank is read once");
        Assert.AreEqual(PullReading.Reading.None, pull.Current);
    }

    [Test]
    public void TapWaitsForItsCrack()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.3f);
        pull.Update(false, 0.1f, 0.3f);
        pull.Update(false, 0.25f, 0.3f);
        Assert.IsFalse(pull.YankNow, "the yank shouldn't land before its crack");
        pull.Update(false, 0.3f, 0.3f);
        Assert.IsTrue(pull.YankNow);
    }

    [Test]
    public void HoldPastTheWindowReels()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.15f);
        pull.Update(true, 0.21f, 0.15f);
        Assert.AreEqual(PullReading.Reading.Reel, pull.Current);
        Assert.IsTrue(pull.Gripped);

        pull.Update(false, 0.5f, 0.15f);
        Assert.IsTrue(pull.StopReelNow);
        Assert.IsFalse(pull.YankNow, "a hold never yanks");
        pull.Update(false, 0.52f, 0.15f);
        Assert.IsFalse(pull.StopReelNow, "the stop is read once");
    }

    [Test]
    public void SecondPressInTheWindowIsADoubleTap()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.15f);
        pull.Update(false, 0.1f, 0.15f);
        pull.Update(true, 0.18f, 0.15f);
        Assert.AreEqual(PullReading.Reading.SpinHere, pull.Current);
        Assert.IsTrue(pull.Gripped);
        Assert.IsTrue(pull.SpinNow, "the second press starts the swing");
        Assert.IsFalse(pull.CrackNow, "the second press doesn't crack again");
        pull.Update(true, 0.19f, 0.15f);
        Assert.IsFalse(pull.SpinNow, "the spin is started once");
        for (float t = 0.2f; t < 1f; t += 0.05f)
        {
            pull.Update(true, t, 0.15f);
            Assert.IsFalse(pull.YankNow, $"no yank at {t}");
        }
    }

    [Test]
    public void LateSecondPressYanksThenDecidesAgain()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.15f);
        pull.Update(false, 0.1f, 0.15f);
        pull.Update(false, 0.15f, 0.15f);
        Assert.IsTrue(pull.YankNow, "the first tap's yank");

        pull.Update(true, 0.36f, 0.15f);
        Assert.AreEqual(PullReading.Reading.Deciding, pull.Current);
        Assert.IsTrue(pull.CrackNow, "a new press cracks the whip");
    }

    // Every gap a double tap comes at, frame by frame. Some used to land on the frame the yank went off and did nothing.
    [Test]
    public void ASecondPressInTheWindowSwingsWhateverTheTiming()
    {
        foreach (float crack in new[] { 0.1f, 0.2f, 0.3f })
        for (int hold = 3; hold <= 12; hold++)
        for (int gap = 1; gap <= 14; gap++)
        {
            var pull = Reading();
            int swings = 0;
            for (int frame = 0; frame < 60; frame++)
            {
                bool held = frame < hold || (frame >= hold + gap && frame < hold + gap + 5);
                pull.Update(held, frame / 60f, crack);
                if (pull.SpinNow) swings++;
            }
            Assert.AreEqual(1, swings, $"first press {hold} frames, {gap} frames apart, crack landing at {crack} s");
        }
    }

    [Test]
    public void AFirstPressHeldALittleLongStillDoubleTaps()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.1f);
        pull.Update(true, 0.21f, 0.1f);
        pull.Update(false, 0.28f, 0.1f);
        pull.Update(true, 0.4f, 0.1f);
        Assert.IsTrue(pull.SpinNow);
    }

    [Test]
    public void AReelPressedAgainReelsOn()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.1f);
        pull.Update(true, 0.21f, 0.1f);
        pull.Update(false, 1f, 0.1f);
        pull.Update(true, 1.1f, 0.1f);
        Assert.IsFalse(pull.SpinNow, "a hold isn't the first half of a double tap");
        Assert.AreEqual(PullReading.Reading.Deciding, pull.Current);
    }

    [Test]
    public void EachQuickPressAfterASwingSwingsAgain()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.1f);
        pull.Update(false, 0.1f, 0.1f);
        for (float t = 0.2f; t < 2f; t += 0.5f)
        {
            pull.Update(true, t, 0.1f);
            Assert.IsTrue(pull.SpinNow, $"pressed at {t}");
            pull.Update(false, t + 0.3f, 0.1f);
        }
    }

    // A slow frame can hold a whole press, or the gap between two.
    [Test]
    public void PressesInsideOneFrameAreNotLost()
    {
        var pull = Reading();
        pull.Update(false, 0f, 0.1f, pressed: true);
        Assert.IsTrue(pull.CrackNow, "pressed and let go inside one frame");
        pull.Update(true, 0.1f, 0.1f);
        Assert.IsTrue(pull.SpinNow);

        pull = Reading();
        pull.Update(true, 0f, 0.1f);
        pull.Update(true, 0.1f, 0.1f, pressed: true);
        Assert.IsTrue(pull.SpinNow, "let go and pressed again inside one frame");
    }

    // Caught on a corner a swing has to wait, so the first tap's haul must not be lost to it.
    [Test]
    public void ASecondPressBeforeTheYankLandsKeepsTheYank()
    {
        var pull = Reading();
        pull.Update(true, 0f, 0.3f);
        pull.Update(false, 0.05f, 0.3f);
        pull.Update(true, 0.12f, 0.3f);
        Assert.IsTrue(pull.SpinNow);
        Assert.IsTrue(pull.YankNow);
    }

    [Test]
    public void PressHeldThroughTheFlightCountsAtLanding()
    {
        var pull = Reading();
        pull.Begin(true, 1f);
        Assert.AreEqual(PullReading.Reading.Deciding, pull.Current);
        Assert.IsTrue(pull.CrackNow);
    }

    // Her speed is zero in the rig, so the host's speed toward her is its flat speed along the rope.
    private static float TowardRuby(TetherRig rig)
    {
        Vector3 toward = rig.Ruby.worldCenterOfMass - rig.Host.position;
        toward.y = 0f;
        Vector3 velocity = rig.Host.linearVelocity;
        velocity.y = 0f;
        return Vector3.Dot(velocity, toward.normalized);
    }

    [Test]
    public void YankHaulsAtImpulseOverMass()
    {
        using (var rig = new TetherRig(30f, 6f))
        {
            rig.Tether.Yank(230f, 40f);
            rig.Step(3);
            Assert.That(TowardRuby(rig), Is.EqualTo(230f / 30f).Within(0.3f));
        }
        using (var light = new TetherRig(5f, 6f))
        {
            light.Tether.Yank(230f, 40f);
            light.Step(3);
            Assert.That(TowardRuby(light), Is.EqualTo(40f).Within(0.5f), "capped at Yank Max Speed");
        }
    }

    [Test]
    public void NothingPullsTheHeavy()
    {
        using var rig = new TetherRig(60f, 6f);
        Assert.IsFalse(rig.Tether.CanPull);
        rig.Tether.Yank(230f, 40f);
        rig.Tether.ReelIn(10f, 0.3f);
        rig.Step(3);
        Assert.That(rig.Tether.Length, Is.EqualTo(6f).Within(0.001f));
        Assert.That(rig.Host.linearVelocity.magnitude, Is.LessThan(0.001f));
    }

    [Test]
    public void ReelShortensAtReelSpeed()
    {
        using var rig = new TetherRig(30f, 6f);
        rig.Tether.ReelIn(10f, 0.3f);
        Assert.That(rig.Tether.Length, Is.EqualTo(3f).Within(0.05f));
    }

    [Test]
    public void PullStartsFromTaut()
    {
        using var rig = new TetherRig(30f, 4f, length: 6f);
        rig.Tether.ReelIn(10f, 0.1f);
        Assert.That(rig.Tether.Length, Is.EqualTo(3f).Within(0.05f));
    }

    [Test]
    public void StopReelTakesOffTheApproach()
    {
        using var rig = new TetherRig(30f, 6f);
        rig.Host.linearVelocity = Vector3.left * 8f;
        rig.Tether.StopReel();
        rig.Step();
        Assert.That(TowardRuby(rig), Is.LessThan(0.1f));
    }

    // ---- the parked spin -----------------------------------------------------------------

    [Test]
    public void SpinSpeedGrowsWithRadius()
    {
        Assert.That(TetherSpin.SpinSpeedAt(1f, 1f, 9f, 32f, 40f), Is.EqualTo(32f).Within(0.001f));
        Assert.That(TetherSpin.SpinSpeedAt(5f, 1f, 9f, 32f, 40f), Is.EqualTo(36f).Within(0.001f));
        Assert.That(TetherSpin.SpinSpeedAt(9f, 1f, 9f, 32f, 40f), Is.EqualTo(40f).Within(0.001f));
    }

    [Test]
    public void RevUpReaches95PercentInSpinUpTime()
    {
        float speed = 0f;
        for (int i = 0; i < 35; i++) speed += (1f - speed) * TetherSpin.RevShare(0.02f, 0.7f);
        Assert.That(speed, Is.EqualTo(0.95f).Within(0.01f));
    }

    [Test]
    public void SpinStartsTowardTheReticle()
    {
        Vector3 ruby = Vector3.zero, host = new(0f, 0f, 2f);
        int left = TetherSpin.ChooseDirection(ruby, host, new Vector3(-3f, 0f, 2f), Vector3.zero);
        int right = TetherSpin.ChooseDirection(ruby, host, new Vector3(3f, 0f, 2f), Vector3.zero);
        Assert.AreEqual(1, left, "aimed left of the line, it goes counter-clockwise");
        Assert.AreEqual(-1, right, "aimed right of the line, it goes clockwise");

        // On the line, the host's own way: at (0, 0, 2) moving +x is clockwise seen from above.
        Assert.AreEqual(-1, TetherSpin.ChooseDirection(ruby, host, new Vector3(0f, 0f, 5f), Vector3.right));
        Assert.AreEqual(1, TetherSpin.ChooseDirection(ruby, host, new Vector3(0f, 0f, 5f), Vector3.left));
    }

    [Test]
    public void BounceNeedsAWallContact()
    {
        Assert.IsTrue(TetherSpin.IsBounce(3f, 10f, true, 30f));
        Assert.IsFalse(TetherSpin.IsBounce(3f, 10f, false, 30f), "lost speed alone isn't a hit");
        Assert.IsFalse(TetherSpin.IsBounce(3f, 10f, true, 1.5f), "too slow to bounce");
    }

    [Test]
    public void ExpectedAfterStepAllowsForTheRod()
    {
        Assert.That(TetherSpin.ExpectedAfterStep(27f, 1.2f, 0.02f), Is.EqualTo(24.62f).Within(0.01f));
    }

    [Test]
    public void ParkedCapCoversTheCircle()
    {
        Assert.That(TetherSpin.ParkedCap(40f, 1f, 0.02f), Is.EqualTo(52f).Within(0.001f));
    }

    // A 10 kg crate 2 m out, the rope reeled all the way in and her hand on it.
    private static TetherRig ReeledIn()
    {
        var rig = new TetherRig(10f, 2f);
        rig.Tether.ReelIn(10f, 1f);
        rig.Tether.Gripped = true;
        return rig;
    }

    [Test]
    public void ReeledInAndHeldParksAfterSpinDelay()
    {
        using (var rig = ReeledIn())
        {
            Assert.That(rig.Tether.Length, Is.EqualTo(rig.Tether.MinLength).Within(0.001f));
            rig.Step(10);
            Assert.IsFalse(rig.Tether.IsParked, "not yet at 0.2 s");
            rig.Step(3);
            Assert.IsTrue(rig.Tether.IsParked, "parked by 0.26 s");
        }
        using (var early = ReeledIn())
        {
            early.Step(10);
            early.Tether.Gripped = false;
            early.Step(10);
            Assert.IsFalse(early.Tether.IsParked, "let go before the delay, it never parks");
        }
    }

    // A spun crate that strikes a low crate, a table or a corner is kicked upward by the hit. Left on, the kick carried
    // it over the walls and past the floor's edge, where it fell for good with the chain pinned to it.
    [Test]
    public void AKickUpwardDoesNotLiftASpinningOrFanningHost()
    {
        using var rig = ReeledIn();
        rig.Step(13);
        Assert.IsTrue(rig.Tether.IsParked);
        float height = rig.Host.position.y;
        rig.Host.linearVelocity += Vector3.up * 12f;
        rig.Step(5);
        Assert.That(rig.Host.position.y, Is.EqualTo(height).Within(0.01f), "spinning");

        rig.Tether.Gripped = false;
        rig.Step();
        Assert.IsTrue(rig.Tether.IsFanningOut);
        rig.Host.linearVelocity += Vector3.up * 12f;
        rig.Step(5);
        Assert.That(rig.Host.position.y, Is.EqualTo(height).Within(0.01f), "fanning out");
    }

    [Test]
    public void AKickUpwardDoesNotLiftADraggedHost()
    {
        using var rig = new TetherRig(10f, 6f);
        float height = rig.Host.position.y;
        rig.Host.linearVelocity += Vector3.up * 12f;
        rig.Step(5);
        Assert.That(rig.Host.position.y, Is.EqualTo(height).Within(0.01f));
    }

    [Test]
    public void AYankStillHaulsAHostBelowHerUpTheRope()
    {
        using var rig = new TetherRig(10f, 6f);
        rig.Host.position += Vector3.down * 2f;
        rig.Host.transform.position = rig.Host.position;
        Physics.SyncTransforms();
        rig.Tether.Yank(230f, 40f);
        rig.Step(3);
        Assert.That(rig.Host.linearVelocity.y, Is.GreaterThan(1f));
    }

    private class Person : MonoBehaviour, IGrabbable
    {
        public void Grabbed() { }
        public void Released(bool thrown) { }
    }

    private const string NoFriction = "Assets/Materials/No Friction.physicMaterial";

    // Yanked at a block standing on the floor between her and what she holds, which she stands 1 m above.
    private static Vector3 YankedAcross(float blockHeight, bool person, float blockKg = 0f)
    {
        using var rig = new TetherRig(40f, 6f, prepareHost: host => { if (person) host.AddComponent<Person>(); });
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            Vector3 start = rig.Host.position;
            block.transform.localScale = new Vector3(1.2f, blockHeight, 8f);
            block.transform.position = rig.Ruby.position + new Vector3(3.5f, blockHeight * 0.5f - 1f, 0f);
            if (blockKg > 0f)
            {
                var body = block.AddComponent<Rigidbody>();
                body.mass = blockKg;
                body.useGravity = false;
            }
            rig.Host.constraints = RigidbodyConstraints.FreezeRotation;
            // As every character's capsule has.
            rig.Host.GetComponent<Collider>().sharedMaterial =
                UnityEditor.AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(NoFriction);
            Physics.SyncTransforms();
            rig.Tether.Yank(400f, 40f);
            float highest = 0f;
            for (int i = 0; i < 30; i++)
            {
                rig.Step();
                highest = Mathf.Max(highest, rig.Host.position.y - start.y);
            }
            return new Vector3(rig.Host.position.x - rig.Ruby.position.x, highest, 0f);
        }
        finally
        {
            Object.DestroyImmediate(block);
        }
    }

    [Test]
    public void SomeoneIsHauledOverWhatTheChainGoesOver()
    {
        Vector3 ended = YankedAcross(1.1f, person: true);
        Assert.That(ended.x, Is.LessThan(2.9f), "still behind it");
        Assert.That(ended.y, Is.InRange(0.55f, 0.9f), "their feet, half a metre up in this rig, clear the top by little");
    }

    [Test]
    public void NobodyIsHauledUpWhatStopsTheChain()
    {
        Vector3 ended = YankedAcross(1.5f, person: true);
        Assert.That(ended.x, Is.GreaterThan(4f));
        Assert.That(ended.y, Is.LessThan(0.05f));
    }

    [Test]
    public void SomeoneShovesSmallThingsAsideInsteadOfClimbingThem() =>
        Assert.That(YankedAcross(1f, person: true, blockKg: 10f).y, Is.LessThan(0.05f));

    [Test]
    public void ACrateJamsAgainstACounter()
    {
        Vector3 ended = YankedAcross(1.1f, person: false);
        Assert.That(ended.x, Is.GreaterThan(4f));
        Assert.That(ended.y, Is.LessThan(0.05f));
    }

    // How many warnings mentioning `containing` are logged while `run` runs.
    private static int WarningsWhile(string containing, System.Action run)
    {
        int count = 0;
        void Count(string message, string stack, LogType type)
        {
            if (type == LogType.Warning && message.Contains(containing)) count++;
        }
        Application.logMessageReceived += Count;
        try { run(); }
        finally { Application.logMessageReceived -= Count; }
        return count;
    }

    [Test]
    public void AHeldPersonWithNothingSolidIsReportedOnce()
    {
        using var rig = new TetherRig(40f, 6f, prepareHost: host => host.AddComponent<Person>());
        rig.Host.constraints = RigidbodyConstraints.FreezeAll;
        rig.Host.GetComponent<Collider>().enabled = false;
        rig.Tether.Yank(400f, 40f);
        Assert.AreEqual(1, WarningsWhile("nothing solid", () => rig.Step(10)));
    }

    [Test]
    public void ACrowdAgainstAHeldPersonIsReportedOnce()
    {
        using var rig = new TetherRig(40f, 6f, prepareHost: host => host.AddComponent<Person>());
        rig.Host.constraints = RigidbodyConstraints.FreezeAll;
        Bounds body = rig.Host.GetComponent<Collider>().bounds;
        var pebbles = new List<GameObject>();
        try
        {
            // More than the haul's check holds, just ahead of them toward her, and low enough to come over.
            for (int up = 0; up < 5; up++)
            for (int across = 0; across < 8; across++)
            {
                var pebble = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pebbles.Add(pebble);
                pebble.transform.localScale = Vector3.one * 0.05f;
                pebble.transform.position = new Vector3(body.min.x - 0.08f, body.min.y + 0.15f + 0.08f * up,
                                                        body.center.z - 0.35f + 0.1f * across);
            }
            Physics.SyncTransforms();
            rig.Tether.Yank(400f, 40f);
            Assert.AreEqual(1, WarningsWhile("lie against", () => rig.Step(10)));
        }
        finally
        {
            foreach (GameObject pebble in pebbles) Object.DestroyImmediate(pebble);
        }
    }

    [Test]
    public void ParkingIgnoresHerColliderUntilItEnds()
    {
        using var rig = ReeledIn();
        Collider her = rig.Ruby.GetComponent<Collider>(), host = rig.Host.GetComponent<Collider>();
        rig.Step(13);
        Assert.IsTrue(rig.Tether.IsParked);
        Assert.IsTrue(Physics.GetIgnoreCollision(her, host));

        rig.Tether.Gripped = false;
        rig.Step();
        Assert.IsFalse(rig.Tether.IsParked);
        Assert.IsFalse(Physics.GetIgnoreCollision(her, host));
    }

    [Test]
    public void FanOutBrakeSlowsByGripOverMass()
    {
        using var rig = ReeledIn();
        rig.Step(13);
        Assert.IsTrue(rig.Tether.IsParked);
        rig.Tether.Gripped = false;
        rig.Step();
        Assert.IsTrue(rig.Tether.IsFanningOut, "letting go of a spin fans out");

        Vector3 outward = rig.Host.position - rig.Ruby.worldCenterOfMass;
        outward.y = 0f;
        outward.Normalize();
        rig.Host.linearVelocity = outward * 20f;
        rig.Step();
        Assert.That(Vector3.Dot(rig.Host.linearVelocity, outward), Is.EqualTo(15f).Within(0.3f), "2500 N on 10 kg for 0.02 s");
        Assert.IsTrue(rig.Tether.IsFanningOut);

        rig.Host.linearVelocity = outward * 0.3f;
        rig.Step();
        Assert.IsFalse(rig.Tether.IsFanningOut, "under 0.5 m/s it's done");
    }

    // ---- the swing -----------------------------------------------------------------------

    // A 30 kg crate `distance` out and the reticle to her left of it (+z), so a swing goes that way.
    private static TetherRig Swinging(float distance)
    {
        var rig = new TetherRig(30f, distance);
        rig.Tether.AimPoint = rig.Ruby.position + Vector3.forward * 5f;
        return rig;
    }

    // Swings for `seconds` of holding and lets it come to rest; how far round it went, in metres, + toward +z.
    private static float SwingFor(TetherRig rig, float seconds)
    {
        Vector3 from = rig.Host.position;
        rig.Tether.Gripped = true;
        rig.Tether.SpinHere();
        rig.Step(Mathf.RoundToInt(seconds / TetherRig.Dt));
        rig.Tether.Gripped = false;
        rig.Step(50);
        return rig.Host.position.z - from.z;
    }

    private static float FlatSpeed(Rigidbody body) => new Vector2(body.linearVelocity.x, body.linearVelocity.z).magnitude;

    [Test]
    public void AQuickDoubleTapSwingsAShortStepAndStops()
    {
        using var rig = Swinging(6f);
        // Pressed and let go between two physics steps: it must still move the host.
        float moved = SwingFor(rig, 0f);
        Assert.That(moved, Is.InRange(0.35f, 0.85f));
        Assert.That(FlatSpeed(rig.Host), Is.LessThan(0.35f), "it stays where it was put");
        Assert.That(rig.Distance, Is.EqualTo(6f).Within(0.15f), "it keeps its distance from her");
    }

    [Test]
    public void ASwingHeldLongerGoesFurtherAndStopsWhereItIsLetGo()
    {
        float last = 0f;
        foreach (float seconds in new[] { 0.1f, 0.2f, 0.3f, 0.38f })
        {
            using var rig = Swinging(6f);
            float moved = SwingFor(rig, seconds);
            Assert.That(moved, Is.GreaterThan(last + 0.3f), $"held {seconds} s");
            Assert.That(moved, Is.LessThan(6.5f * seconds + 0.5f), $"held {seconds} s, it runs on after being let go");
            Assert.That(FlatSpeed(rig.Host), Is.LessThan(0.35f));
            last = moved;
        }
    }

    [Test]
    public void ASwingHeldOnWindsUpIntoASpinThatFansOut()
    {
        using var rig = Swinging(6f);
        rig.Tether.Gripped = true;
        rig.Tether.SpinHere();
        rig.Step(20);
        Assert.That(FlatSpeed(rig.Host), Is.LessThan(8f), "still a swing at 0.4 s");
        rig.Step(35);
        Assert.That(FlatSpeed(rig.Host), Is.GreaterThan(25f), "wound up by 1.1 s");
        rig.Tether.Gripped = false;
        rig.Step();
        Assert.IsTrue(rig.Tether.IsFanningOut);
    }

    [Test]
    public void EachSwingGoesTowardTheReticleAfresh()
    {
        using var rig = Swinging(6f);
        float there = SwingFor(rig, 0.2f);
        rig.Tether.AimPoint = rig.Ruby.position + Vector3.back * 5f;
        float back = SwingFor(rig, 0.2f);
        Assert.That(there, Is.GreaterThan(0.5f));
        Assert.That(back, Is.LessThan(-0.5f));
    }

    [Test]
    public void ASwingLetGoStopsOverTheGroundWhileSheWalks()
    {
        using var rig = Swinging(5f);
        rig.RubyWalk = Vector3.left * 3f;
        rig.Tether.Gripped = true;
        rig.Tether.SpinHere();
        rig.Step(10);
        rig.Tether.Gripped = false;
        rig.Step(40);
        Assert.That(FlatSpeed(rig.Host), Is.LessThan(0.35f), "she walks off, and it stays");
    }

    [Test]
    public void ASwingRestsAgainstAWallInsteadOfBouncing()
    {
        using var rig = Swinging(6f);
        GameObject wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        wall.transform.position = rig.Host.position + Vector3.forward * 1.6f;
        wall.transform.localScale = new Vector3(4f, 3f, 1f);
        Physics.SyncTransforms();

        rig.Tether.Gripped = true;
        rig.Tether.SpinHere();
        float furthest = 0f, start = rig.Host.position.z;
        for (int i = 0; i < 19; i++)
        {
            rig.Step();
            furthest = Mathf.Max(furthest, rig.Host.position.z - start);
        }
        Assert.That(furthest, Is.GreaterThan(0.4f), "it reached the wall");
        Assert.That(rig.Host.position.z - start, Is.GreaterThan(furthest - 0.1f), "and stayed against it");
    }

    [Test]
    public void DisposeRemovesHostContacts()
    {
        using var rig = new TetherRig(10f, 3f);
        Assert.IsTrue(rig.Host.TryGetComponent(out HostContacts _), "the tether adds it for its life");
        rig.Tether.Dispose();
        Assert.IsFalse(rig.Host.TryGetComponent(out HostContacts _));
    }

    [Test]
    public void PassThroughWindowExpires()
    {
        Collider a = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)).GetComponent<Collider>();
        Collider b = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)).GetComponent<Collider>();
        var pass = new PassThrough();
        pass.Ignore(new[] { a }, new[] { b }, 0.15f, 0f);
        pass.Tick(0.1f);
        Assert.IsTrue(Physics.GetIgnoreCollision(a, b));
        pass.Tick(0.16f);
        Assert.IsFalse(Physics.GetIgnoreCollision(a, b));
    }

    [Test]
    public void PassThroughRestoresOnlyWhatItSet()
    {
        Collider a = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)).GetComponent<Collider>();
        Collider b = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)).GetComponent<Collider>();
        Physics.IgnoreCollision(a, b, true);
        var pass = new PassThrough();
        pass.Ignore(new[] { a }, new[] { b }, 0f, 0f);
        pass.Clear();
        Assert.IsTrue(Physics.GetIgnoreCollision(a, b), "someone else's ignore stands");
        Physics.IgnoreCollision(a, b, false);
    }

    // ---- the charged throw and letting go ------------------------------------------------

    [Test]
    public void ThrowFractionRampsFromMinToFull()
    {
        Assert.That(GrappleController.ThrowFraction(0.3f, 0.3f, 0.8f, 0.3f), Is.EqualTo(0.3f).Within(0.001f));
        Assert.That(GrappleController.ThrowFraction(0.55f, 0.3f, 0.8f, 0.3f), Is.EqualTo(0.65f).Within(0.001f));
        Assert.That(GrappleController.ThrowFraction(0.8f, 0.3f, 0.8f, 0.3f), Is.EqualTo(1f).Within(0.001f));
        Assert.That(GrappleController.ThrowFraction(2f, 0.3f, 0.8f, 0.3f), Is.EqualTo(1f).Within(0.001f));
    }

    private static Vector3 FlatVelocity(Rigidbody body) => new(body.linearVelocity.x, 0f, body.linearVelocity.z);

    [Test]
    public void ThrowReplacesTheVelocityAlongTheAim()
    {
        using var rig = new TetherRig(30f, 4f);
        rig.Host.linearVelocity = new Vector3(0f, 0f, -10f);
        rig.Ruby.linearVelocity = new Vector3(1f, 0f, 0f);
        rig.Tether.Throw(new Vector3(0f, 0f, 1f), 120f);
        Assert.That(Vector3.Distance(FlatVelocity(rig.Host), new Vector3(0f, 0f, 80f)), Is.LessThan(0.01f),
            "120 x (1/30) / (1/60 + 1/30), replacing the sideways speed");
        Assert.That(Vector3.Distance(rig.Ruby.linearVelocity, new Vector3(1f, 0f, 0f)), Is.LessThan(0.001f), "hers is untouched");
    }

    [Test]
    public void AimReleaseKeepsTheSpeedOnTheAim()
    {
        using var rig = new TetherRig(10f, 2f);
        rig.Host.linearVelocity = new Vector3(0f, 0f, 25f);
        rig.Tether.AimRelease(new Vector3(1f, 0f, 0f));
        Assert.That(Vector3.Distance(FlatVelocity(rig.Host), new Vector3(25f, 0f, 0f)), Is.LessThan(0.01f));
    }

    [Test]
    public void JiggleMovesPositionNotVelocity()
    {
        using var rig = new TetherRig(10f, 3f);
        Vector3 velocity = new(0.5f, 0f, 0f);
        rig.Host.linearVelocity = velocity;
        rig.Tether.Jiggle(0.1f, 12f, 0f);
        Vector3 before = rig.Host.position;
        rig.Tether.Jiggle(0.1f, 12f, 0.02f);
        Vector3 moved = rig.Host.position - before;

        Assert.That(Mathf.Abs(moved.z), Is.GreaterThan(0.05f), "across the rope, which runs along x");
        Assert.That(Mathf.Abs(moved.x), Is.LessThan(0.001f), "not along it");
        Assert.That(Vector3.Distance(rig.Host.linearVelocity, velocity), Is.LessThan(0.001f), "its velocity is untouched");

        rig.Tether.Jiggle(0f, 12f, 0.04f);
        Assert.That(Vector3.Distance(rig.Host.position, before), Is.LessThan(0.001f), "no amplitude settles it back");
    }

    // ---- the end-of-part review's fixes --------------------------------------------------

    [Test]
    public void DestroyedParkedHostIsGoneAtOnceAndNothingThrows()
    {
        using var rig = ReeledIn();
        rig.Step(13);
        Assert.IsTrue(rig.Tether.IsParked);
        Object.DestroyImmediate(rig.Host.gameObject);
        Assert.IsTrue(rig.Tether.HostGone, "known before the next solve, so a frame with no physics step can't act on it");
        Assert.DoesNotThrow(() =>
        {
            rig.Tether.AimRelease(Vector3.right);
            rig.Tether.Throw(Vector3.right, 120f);
            rig.Tether.Yank(230f, 40f);
            rig.Tether.Jiggle(0.1f, 12f, 0f);
            rig.Tether.Jiggle(0f, 12f, 0.02f);
            rig.Tether.Dispose();
        });
    }

    [Test]
    public void JiggleAtRestLeavesASleepingHostAsleep()
    {
        using var rig = new TetherRig(10f, 3f, length: 5f);
        rig.Host.Sleep();
        rig.Tether.Jiggle(0f, 12f, 0f);
        Assert.IsTrue(rig.Host.IsSleeping(), "no shake to undo, so the body isn't touched");
    }

    [Test]
    public void DisposeTakesBackTheCatchUp()
    {
        using var rig = new TetherRig(10f, 4f, length: 3f);
        rig.Tether.Gripped = true;
        rig.Tether.Solve(TetherRig.Dt);
        Assert.That(-rig.Host.linearVelocity.x, Is.GreaterThan(1f), "the gap is being closed toward her");
        rig.Tether.Dispose();
        Assert.That(FlatVelocity(rig.Host).magnitude, Is.LessThan(0.01f), "let go, it doesn't coast on into her");
    }

    [Test]
    public void ChainLiesOnItsOwnHostsTop()
    {
        using var rig = new TetherRig(10f, 3f);
        Vector3 hand = rig.Ruby.worldCenterOfMass, anchor = rig.Node.AnchorPoint;
        var whip = new WhipChain(hand, anchor, 3f, rig.Ruby, rig.Node);
        for (int i = 0; i < 40; i++) whip.Step(hand, anchor, 3f, null, TetherRig.Dt);
        Assert.IsTrue(whip.Arrived);
        Vector3 nearTail = whip.Points[whip.PointCount - 2] - anchor;
        nearTail.y = 0f;
        Assert.That(nearTail.magnitude, Is.LessThan(0.35f), "not pushed out to the side of the crate it's hooked on");
    }

    [Test]
    public void ChainOnTheFloorStaysOffTheFloorsEdge()
    {
        // A loose gun lies on the floor, two metres from the floor box's nearest edge, with the hand low enough that the
        // chain's last points lie at floor height as they do when it sags in play.
        Vector3 hand = Origin + Vector3.up * 0.5f, target = Origin + new Vector3(6f, 0.04f, 0f);
        var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        floor.transform.localScale = new Vector3(30f, 1f, 40f);
        floor.transform.position = Origin + new Vector3(8f - 15f, -0.5f, 0f);
        Physics.SyncTransforms();

        var whip = new WhipChain(hand, target, 6.2f, null, null);
        for (int i = 0; i < 40; i++) whip.Step(hand, target, 6.2f, null, TetherRig.Dt);
        Assert.IsTrue(whip.Arrived);
        for (int i = 0; i < whip.PointCount; i++)
            Assert.That(whip.Points[i].x, Is.LessThan(target.x + 0.5f), $"point {i} was thrown out to the floor's edge");
    }

    // Thin static walls across a line, more than a raycast buffer holds.
    private void WallsAcross(Vector3 from, Vector3 to, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            wall.transform.position = Vector3.Lerp(from, to, 0.25f + 0.5f * i / count);
            wall.transform.localScale = new Vector3(0.02f, 3f, 3f);
        }
        Physics.SyncTransforms();
    }

    [Test]
    public void SightWarnsWhenItsBufferFills()
    {
        var node = Track(new GameObject("Far node")).AddComponent<GrappleNode>();
        node.transform.position = Origin + Vector3.right * 5f;
        node.Bind();
        WallsAcross(Origin, node.transform.position, 20);
        LogAssert.Expect(LogType.Warning, new Regex("Far node.*colliders"));
        GrappleNode.FindBest(new[] { node }, Origin, node.transform.position, 9f, 2f, null, null);
    }

    [Test]
    public void RopeWarnsWhenItsBufferFills()
    {
        using var rig = new TetherRig(10f, 5f);
        WallsAcross(rig.Ruby.worldCenterOfMass, rig.Node.AnchorPoint, 20);
        LogAssert.Expect(LogType.Warning, new Regex("RopeWraps.*colliders"));
        rig.Tether.Solve(TetherRig.Dt);
    }

    // ---- grabbing ---------------------------------------------------------------------------------------------------

    [Test]
    public void StaticNodeHasNoGrabbable()
    {
        using var rig = new TetherRig(10f, 4f, staticNode: true);
        Assert.IsNull(rig.Node.Grabbable, "a node on no body has nothing to grab");
    }
}
