using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The chain reading as a real chain: it goes through people and small things and over waist-high ones, bends only
/// round corners it could really lie on, comes off them when it would, and is drawn where the rope is.
/// </summary>
public class ChainTests
{
    // Her centre of mass, her hand and a standing enemy's node, as they stand in play.
    private const float HerHeight = 1.01f, HandHeight = 1.3f, AnchorHeight = 1.5f;

    private class Person : MonoBehaviour, IGrabbable
    {
        public void Grabbed() { }
        public void Released(bool thrown) { }
    }

    private readonly List<Object> _made = new();
    private TestFloor _floor;
    private Rigidbody _ruby;
    private GrappleNode _node;

    [SetUp]
    public void SetUp()
    {
        _floor = new TestFloor();
        _ruby = Track(new GameObject("Ruby")).AddComponent<Rigidbody>();
        _ruby.isKinematic = true;
        _ruby.position = _ruby.transform.position = Her(0f, 0f);
        _node = Track(new GameObject("Node")).AddComponent<GrappleNode>();
        _node.Bind();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object made in _made)
            if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
        _floor.Dispose();
    }

    private T Track<T>(T made) where T : Object
    {
        _made.Add(made);
        return made;
    }

    private Vector3 Her(float x, float z) => _floor.At(x, z) + Vector3.up * HerHeight;
    private Vector3 Hand(float x, float z) => _floor.At(x, z) + Vector3.up * HandHeight;
    private Vector3 Anchor(float x, float z) => _floor.At(x, z) + Vector3.up * AnchorHeight;

    // A box standing on the floor; 0 kg is static.
    private GameObject Box(float x, float z, float sizeX, float sizeZ, float height, float kg = 0f)
    {
        var box = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        box.name = $"Box ({x}, {z})";
        box.transform.position = _floor.At(x, z) + Vector3.up * (height * 0.5f);
        box.transform.localScale = new Vector3(sizeX, height, sizeZ);
        if (kg > 0f) box.AddComponent<Rigidbody>().mass = kg;
        Physics.SyncTransforms();
        return box;
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

    private string Where(RopeWraps wraps)
    {
        var text = new List<string>();
        foreach (Vector3 p in wraps.Points) text.Add((p - _floor.At(0f, 0f)).ToString("F2"));
        return $"pivots: {string.Join(" ", text)}";
    }

    // ---- what stops it --------------------------------------------------------------------------------------------

    [TestCase(20f, false)]
    [TestCase(30f, true)]
    public void SmallThingsLetTheRopeThroughAndCratesCatchIt(float kg, bool catches)
    {
        Box(2f, 0.4f, 1.5f, 1.5f, 1.5f, kg);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Anchor(4f, 0f), false);
        Assert.AreEqual(catches, wraps.Points.Count > 0, Where(wraps));
    }

    [Test]
    public void PeopleLetTheRopeThrough()
    {
        Box(2f, 0.4f, 1.5f, 1.5f, 2f, 40f).AddComponent<Person>();
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Anchor(4f, 0f), false);
        Assert.AreEqual(0, wraps.Points.Count, Where(wraps));
    }

    [Test]
    public void TheRopeGoesOverACounter()
    {
        // She stands against it, so the rope's line meets its side below the top.
        Box(0f, 2f, 10f, 1.2f, 1.1f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 1f), Anchor(0f, 5f), false);
        Assert.AreEqual(0, wraps.Points.Count, Where(wraps));
    }

    // ---- where it bends -------------------------------------------------------------------------------------------

    [Test]
    public void ARowOfCabinetsBendsTheRopeOnlyAtItsEnd()
    {
        // Five cabinets side by side, the row's end at x = 0, and whatever the rope holds comes round that end.
        for (int i = 0; i < 5; i++) Box(-0.4f - 0.8f * i, 0.6f, 0.8f, 1.2f, 2.6f, 50f);
        var wraps = new RopeWraps(_ruby, _node);
        Vector3 her = Her(-4f, -0.7f);
        Vector3 end = _floor.At(0f, 0f);

        Vector2 at = new(1f, -0.5f);
        foreach (Vector2 to in new[] { new Vector2(1f, 1.8f), new Vector2(-2f, 1.8f) })
            while (at != to)
            {
                at = Vector2.MoveTowards(at, to, 0.15f);
                wraps.Update(her, Anchor(at.x, at.y), false);
                foreach (Vector3 pivot in wraps.Points)
                    Assert.That(pivot.x - end.x, Is.EqualTo(0f).Within(0.1f), $"anchor at {at}: bent between two cabinets; {Where(wraps)}");
            }
        Assert.AreEqual(2, wraps.Points.Count, $"round the end of the row; {Where(wraps)}");
    }

    [Test]
    public void ACornerOnAPropMovesWithIt()
    {
        GameObject cabinet = Box(0f, 0f, 0.8f, 1.2f, 2.6f, 50f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(-2f, -0.9f), Anchor(2f, -0.3f), false);
        Assert.AreEqual(1, wraps.Points.Count, $"setup; {Where(wraps)}");
        Vector3 before = wraps.Points[0];

        var moved = new Vector3(0.1f, 0f, -0.2f);
        cabinet.transform.position += moved;
        Physics.SyncTransforms();
        wraps.Update(Her(-2f, -0.9f), Anchor(2f, -0.3f), false);
        Assert.AreEqual(1, wraps.Points.Count, Where(wraps));
        Assert.That(Vector3.Distance(before + moved, wraps.Points[0]), Is.LessThan(0.02f), Where(wraps));
    }

    [Test]
    public void TheRopeComesOffACornerItNoLongerBendsRound()
    {
        // Off the wall's corner, though a post now stands between the two ends.
        Box(1.25f, 0f, 0.5f, 6f, 3f);
        Box(-1.5f, 2.35f, 0.5f, 0.5f, 3f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Anchor(3f, 4f), false);
        Assert.AreEqual(1, wraps.Points.Count, $"setup; {Where(wraps)}");

        wraps.Update(Her(0f, 0f), Anchor(-3f, 4.5f), false);
        foreach (Vector3 pivot in wraps.Points)
            Assert.That(Flat(pivot, _floor.At(1f, 3f)), Is.GreaterThan(1f), $"still on the wall it has left; {Where(wraps)}");
    }

    [Test]
    public void TheFarEndCatchesToo()
    {
        // Round a wall's end, then down past a post beyond it: the span at what she holds bends round the post.
        Box(1.25f, 0f, 0.5f, 6f, 3f);
        Box(3f, 2f, 0.5f, 0.5f, 3f);
        var wraps = new RopeWraps(_ruby, _node);
        for (float z = 4f; z > 0.6f; z -= 0.1f) wraps.Update(Her(0f, 0f), Anchor(4.5f, z), false);

        bool onPost = false;
        foreach (Vector3 pivot in wraps.Points) onPost |= Flat(pivot, _floor.At(3f, 2f)) < 0.5f;
        Assert.IsTrue(onPost, $"the chain goes through the post; {Where(wraps)}");
    }

    [Test]
    public void AWallItIsAlreadyAcrossNeverGrabsIt()
    {
        // Seven metres to either end, so the rope can't have been swept round one.
        Box(0f, 2f, 14f, 0.3f, 3f);
        var wraps = new RopeWraps(_ruby, _node);
        for (int i = 0; i < 5; i++)
        {
            wraps.Update(Her(0f, 0f), Anchor(0.1f * i, 4f), false);
            Assert.AreEqual(0, wraps.Points.Count, Where(wraps));
        }
    }

    [Test]
    public void ACrateItWasSpunThroughGrabsItOnlyOnceItHasComeClear()
    {
        Box(2f, 0f, 2f, 2f, 2f, 40f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Anchor(4f, 0f), true);
        wraps.Update(Her(0f, 0f), Anchor(4f, -0.1f), false);
        Assert.AreEqual(0, wraps.Points.Count, $"the spin has ended with the chain across the crate; {Where(wraps)}");

        for (float z = -0.1f; z > -6f; z -= 0.15f) wraps.Update(Her(0f, 0f), Anchor(4f, z), false);
        Assert.AreEqual(0, wraps.Points.Count, $"clear of it; {Where(wraps)}");
        for (float z = -6f; z < -2f; z += 0.15f) wraps.Update(Her(0f, 0f), Anchor(4f, z), false);
        Assert.AreEqual(1, wraps.Points.Count, $"swept onto it, it catches; {Where(wraps)}");
    }

    [Test]
    public void ARowItWasSpunThroughNeverGrabsItAsItSlidesAlong()
    {
        // Out over the row's end, from cabinet to cabinet: each is new to the rope, but the row is one thing to it.
        for (int i = 0; i < 5; i++) Box(-0.4f - 0.8f * i, 0.6f, 0.8f, 1.2f, 2.6f, 50f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(-2f, -2f), Anchor(-2f, 3.5f), true);
        for (float x = -2f; x < 1f; x += 0.1f)
        {
            wraps.Update(Her(x, -2f), Anchor(x, 3.5f), false);
            Assert.AreEqual(0, wraps.Points.Count, $"at x {x:F1}; {Where(wraps)}");
        }
    }

    [Test]
    public void ACounterAgainstWhatItLiesAcrossLeavesTheWallBeyondSolid()
    {
        // A crate it was spun through, against the front of a counter, and a wall running off the counter's far side.
        Box(2f, 0f, 2f, 2f, 2f, 40f);
        Box(4.5f, 0f, 3f, 2f, 1.2f);
        Box(4.15f, 2.5f, 0.3f, 3f, 3f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Her(5.5f, 0f), true);
        Assert.AreEqual(0, wraps.Points.Count, $"setup: through the crate and over the counter; {Where(wraps)}");

        for (float z = 0f; z < 3f; z += 0.1f) wraps.Update(Her(0f, 0f), Her(5.5f, z), false);
        bool onWall = false;
        foreach (Vector3 pivot in wraps.Points) onWall |= Flat(pivot, _floor.At(4.15f, 1f)) < 0.5f;
        Assert.IsTrue(onWall, $"swept onto the wall's end, it catches there; {Where(wraps)}");
    }

    [Test]
    public void ACrateOnlyAWayItDidNotGoCrossedStillCatchesIt()
    {
        // A thick wall it is spun onto and goes round by its nearer end; a crate stands on the way round the farther one.
        Box(3f, -0.025f, 3f, 1.05f, 3f);
        GameObject crate = Box(0.7f, -0.32f, 0.2f, 0.2f, 2f, 40f);
        var wraps = new RopeWraps(_ruby, _node);
        wraps.Update(Her(0f, 0f), Her(6f, 0f), true);
        Assert.AreEqual(2, wraps.Points.Count, $"setup: round the wall; {Where(wraps)}");
        foreach (Vector3 pivot in wraps.Points)
            Assert.That(pivot.z - _floor.At(0f, 0f).z, Is.GreaterThan(0f), $"setup: round its nearer end; {Where(wraps)}");

        wraps.Update(Her(0f, -1.2f), Her(6f, 0f), false);
        bool onCrate = false;
        foreach (Vector3 pivot in wraps.Points) onCrate |= Flat(pivot, crate.transform.position) < 0.4f;
        Assert.IsTrue(onCrate, $"swept onto the crate, it catches; {Where(wraps)}");
    }

    // ---- as drawn -------------------------------------------------------------------------------------------------

    private WhipChain Landed(Vector3 hand, Vector3 target, float length)
    {
        var whip = new WhipChain(hand, target, length, _ruby, _node);
        for (int i = 0; i < 60; i++) whip.Step(hand, target, length, null, TetherRig.Dt);
        Assert.IsTrue(whip.Arrived, "setup: the whip should have landed");
        return whip;
    }

    private static float OffLine(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 line = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(point - a, line) / line.sqrMagnitude);
        return Vector3.Distance(point, a + line * t);
    }

    private static float Drawn(WhipChain whip)
    {
        float length = 0f;
        for (int i = 1; i < whip.PointCount; i++) length += Vector3.Distance(whip.Points[i - 1], whip.Points[i]);
        return length;
    }

    [Test]
    public void SlackIsTakenUpInsteadOfDrapingAcrossTheRoom()
    {
        Vector3 hand = Hand(0f, 0f);
        WhipChain whip = Landed(hand, Anchor(5.7f, 0f), 5.7f);
        Vector3 target = default;
        for (float x = 5.7f; x > 1.5f; x -= 0.2f) whip.Step(hand, target = Anchor(x, 0f), 5.7f, null, TetherRig.Dt);
        for (int i = 0; i < 20; i++) whip.Step(hand, target, 5.7f, null, TetherRig.Dt);

        for (int i = 0; i < whip.PointCount; i++)
            Assert.That(OffLine(whip.Points[i], hand, target), Is.LessThan(0.75f), $"point {i}");
        Assert.That(Drawn(whip), Is.LessThan(2.5f), "the ends are 1.6 m apart");
    }

    [Test]
    public void TheChainComesOverACounterWithWhatItHolds()
    {
        Box(0f, 2.6f, 18f, 1.2f, 1.1f);   // its far side at z = 3.2
        Vector3 hand = Hand(0f, 0f);
        WhipChain whip = Landed(hand, Anchor(0f, 4.5f), 4.5f);
        for (float z = 4.5f; z > 1.2f; z -= 0.2f) whip.Step(hand, Anchor(0f, z), 4.5f, null, TetherRig.Dt);
        for (int i = 0; i < 10; i++) whip.Step(hand, Anchor(0f, 1.2f), 4.5f, null, TetherRig.Dt);

        for (int i = 0; i < whip.PointCount; i++)
            Assert.That(whip.Points[i].z - _floor.At(0f, 0f).z, Is.LessThan(2f), $"point {i} was left on the counter");
    }

    [Test]
    public void TheChainIsDrawnRoundAWallNeverThroughIt()
    {
        Box(1.15f, 0f, 0.3f, 6f, 3f);
        Vector3 hand = Hand(0f, 0f), target = Anchor(3f, 2f);
        Vector3 near = _floor.At(0.95f, 3.05f) + Vector3.up * 1.2f, far = _floor.At(1.35f, 3.05f) + Vector3.up * 1.2f;
        var wraps = new[] { near, far };
        float length = Vector3.Distance(hand, near) + Vector3.Distance(near, far) + Vector3.Distance(far, target) + 1.5f;
        // Landed beyond the wall's end and brought round behind it.
        WhipChain whip = Landed(hand, Anchor(3f, 4f), length);

        for (int step = 0; step < 80; step++)
        {
            if (step == 30) whip.BeginCrack(0.2f);
            whip.Step(hand, target, length, wraps, TetherRig.Dt);
            if (step < 5) continue;   // round the end in a few steps
            for (int i = 1; i < whip.PointCount; i++)
                Assert.IsFalse(Physics.Linecast(whip.Points[i - 1], whip.Points[i], out RaycastHit hit) && hit.distance > 0.02f
                               && hit.distance < Vector3.Distance(whip.Points[i - 1], whip.Points[i]) - 0.02f,
                    $"step {step}: drawn through the wall between points {i - 1} and {i}");
        }
    }

    // How far a crack over `seconds` throws the chain off its line, at most.
    private float CrackSize(float seconds)
    {
        Vector3 hand = Hand(0f, 0f), target = Anchor(6f, 0f);
        WhipChain whip = Landed(hand, target, 6f);
        Random.State before = Random.state;
        Random.InitState(7);   // the same side and strength each time
        whip.BeginCrack(seconds);
        Random.state = before;
        float size = 0f;
        for (int step = 0; step < 40; step++)
        {
            whip.Step(hand, target, 6f, null, TetherRig.Dt);
            foreach (Vector3 point in whip.Points) size = Mathf.Max(size, OffLine(point, hand, target));
        }
        return size;
    }

    [Test]
    public void ASlowerCrackIsNoBigger()
    {
        float natural = CrackSize(WhipChain.CrackSeconds(6f)), slow = CrackSize(0.4f);
        Assert.That(slow, Is.GreaterThan(0.1f), "it should still be seen");
        Assert.That(slow, Is.LessThan(natural * 1.2f));
    }

    [Test]
    public void LetGoOfAtTheTailItStaysAsLongAsItWas()
    {
        Vector3 hand = Hand(0f, 0f);
        WhipChain whip = Landed(hand, Anchor(4f, 0f), 4f);
        whip.LetTailGo();
        for (int i = 1; i <= 20; i++)
        {
            whip.Step(hand, Anchor(4f + 1.4f * i, 0f), 4f, null, TetherRig.Dt);
            Assert.That(Drawn(whip), Is.LessThan(4.5f), "drawn out after what it was thrown with");
        }
        Assert.That(Vector3.Distance(whip.Points[0], hand), Is.LessThan(0.01f), "still in her hand");
    }

    [Test]
    public void TheChainIsDrawnStraightThroughPeople()
    {
        var person = Track(GameObject.CreatePrimitive(PrimitiveType.Capsule));
        person.transform.position = _floor.At(2f, 0.05f) + Vector3.up;
        person.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
        person.AddComponent<Rigidbody>().mass = 40f;
        person.AddComponent<Person>();
        Physics.SyncTransforms();

        Vector3 hand = Hand(0f, 0f), target = Anchor(4f, 0f);
        WhipChain whip = Landed(hand, target, 4.005f);
        for (int i = 0; i < whip.PointCount; i++)
            Assert.That(OffLine(whip.Points[i], hand, target), Is.LessThan(0.2f), $"point {i} was pushed aside");
    }
}
