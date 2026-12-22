using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The officer prefab itself on the chain, limp body and all: stood where they are when grabbed, and brought over a
/// waist-high counter with the drawn chain following.
/// </summary>
public class GrabbedBodyTests
{
    private const float Dt = 0.02f, MaxChain = 9f;
    private const float CounterNear = 6.9f, CounterFar = 8.1f, OfficerAt = 9.9f;
    private static readonly Vector3 Origin = new(9000f, 0f, 9000f);

    // Stands in for the enemy's own brain, which edit mode never starts.
    private class Held : MonoBehaviour, IGrabbable
    {
        public SkeletonRagdollBody Body;
        public void Grabbed() => Body.Hold();
        public void Released(bool thrown) { }
    }

    private readonly List<Object> _made = new();
    private SimulationMode _simulationMode;

    [SetUp]
    public void SetUp()
    {
        _simulationMode = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 80f));
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object made in _made)
            if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
        Physics.simulationMode = _simulationMode;
    }

    private void Box(string name, Vector3 at, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(box);
        box.name = name;
        box.transform.position = Origin + at;
        box.transform.localScale = size;
    }

    // Edit mode calls none of these by itself. Without its Weight awake the officer weighed nothing, and flew apart.
    private static void Run(Component on, string message) =>
        on.GetType().GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(on, null);

    private SkeletonRagdollBody Officer(float z)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/officer.prefab");
        GameObject officer = Object.Instantiate(prefab, Origin + new Vector3(0f, 1f, z), Quaternion.identity);
        _made.Add(officer);
        Physics.SyncTransforms();
        Run(officer.GetComponent<Weight>(), "Awake");
        var body = officer.GetComponent<SkeletonRagdollBody>();
        Run(body, "Start");
        return body;
    }

    private Rigidbody Ruby(float z)
    {
        GameObject ruby = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        _made.Add(ruby);
        ruby.transform.position = Origin + new Vector3(0f, 1.01f, z);
        ruby.transform.localScale = new Vector3(0.7f, 1f, 0.7f);
        var body = ruby.AddComponent<Rigidbody>();
        body.mass = 60f;
        body.constraints = RigidbodyConstraints.FreezeRotation;
        return body;
    }

    [Test]
    public void AGrabLeavesThemStandingWhereTheyAre()
    {
        SkeletonRagdollBody body = Officer(0f);
        body.Hold();
        Assert.That(body.transform.position.y, Is.EqualTo(1f).Within(0.05f));
    }

    public enum Pull { Tap, Reel, WalkAway }

    [Test]
    public void TheyComeOverACounterAndTheChainComesWithThem([Values] Pull pull)
    {
        Box("Counter", new Vector3(0f, 0.55f, (CounterNear + CounterFar) * 0.5f), new Vector3(21f, 1.1f, CounterFar - CounterNear));
        const float herZ = 4.2f;
        Rigidbody ruby = Ruby(herZ);
        SkeletonRagdollBody body = Officer(OfficerAt);
        var held = body.gameObject.AddComponent<Held>();
        held.Body = body;
        GrappleNode node = Array.Find(body.GetComponentsInChildren<GrappleNode>(), n => n.transform.parent == body.transform);
        node.Bind();
        typeof(GrappleNode).GetProperty(nameof(GrappleNode.Grabbable)).SetValue(node, held);
        Physics.SyncTransforms();

        Vector3 Hand() => ruby.position + new Vector3(0.3f, 0.2f, 0.2f);
        float length = OfficerAt - herZ;
        var whip = new WhipChain(Hand(), node.AnchorPoint, length, ruby, node);
        while (!whip.Arrived) whip.Step(Hand(), node.AnchorPoint, length, null, Dt);
        using var tether = new Tether(ruby, node, length, 1f, MaxChain, TetherRig.Spin);
        Assert.That(tether.Host.mass, Is.EqualTo(40f).Within(0.1f));

        float highest = 0f;
        for (int i = 0; i < 150; i++)
        {
            if (pull == Pull.Tap && i == 5) tether.Yank(400f, 40f);
            tether.Gripped = pull != Pull.Tap && i < 130;
            if (pull == Pull.Reel && i < 130) tether.ReelIn(10f, Dt);
            WalkLimit limit = tether.Solve(Dt);
            ruby.linearVelocity = limit.Apply(pull == Pull.WalkAway ? Vector3.back * 9f : Vector3.zero);
            Run(body, "FixedUpdate");
            whip.Step(Hand(), node.AnchorPoint, tether.Length, tether.Wraps, Dt);
            Physics.Simulate(Dt);
            highest = Mathf.Max(highest, tether.Host.position.y);
        }

        Vector3 at = tether.Host.position - Origin;
        Assert.That(at.z, Is.LessThan(CounterNear), "they never came over the counter");
        Assert.That(at.y, Is.EqualTo(1f).Within(0.1f), "they never came down off it");
        Assert.That(highest, Is.LessThan(2.6f), "thrown into the air rather than hauled over");
        float path = Vector3.Distance(Hand(), node.AnchorPoint), drawn = 0f;
        for (int i = 1; i < whip.PointCount; i++) drawn += Vector3.Distance(whip.Points[i - 1], whip.Points[i]);
        Assert.That(drawn, Is.LessThan(path + 1f), "the drawn chain is left behind");
        foreach (Vector3 point in whip.Points)
            Assert.That(point.z - Origin.z, Is.LessThan(CounterNear + 0.3f), "the drawn chain is still on the counter");
    }
}
