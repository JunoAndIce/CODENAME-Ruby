using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The officer prefab's limp body against walls: thrown into one it stays in one piece, and a limb that was inside one
/// when the body went limp comes back out on the body's own side.
/// </summary>
public class RagdollWallTests
{
    private const float Dt = 0.01f;
    private const float WallFace = 0f, WallThickness = 0.4f;   // the wall runs along x, from z 0 to 0.4
    private static readonly Vector3 Origin = new(9500f, 0f, 9500f);

    private readonly List<Object> _made = new();
    private SimulationMode _simulationMode;
    private Collider _wall;

    [SetUp]
    public void SetUp()
    {
        _simulationMode = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(200f, 1f, 200f));
        _wall = Box("Wall", new Vector3(0f, 1.5f, WallFace + WallThickness * 0.5f), new Vector3(100f, 3f, WallThickness));
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object made in _made)
            if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
        Physics.simulationMode = _simulationMode;
    }

    private Collider Box(string name, Vector3 at, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _made.Add(box);
        box.name = name;
        box.transform.position = Origin + at;
        box.transform.localScale = size;
        return box.GetComponent<Collider>();
    }

    // Edit mode calls none of these by itself.
    private static void Run(Component on, string message) =>
        on.GetType().GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(on, null);

    // In the rig's own pose, arms straight out to the sides.
    private SkeletonRagdollBody Officer(float z, float yaw)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/officer.prefab");
        GameObject officer = Object.Instantiate(prefab, Origin + new Vector3(0f, 1f, z), Quaternion.Euler(0f, yaw, 0f));
        _made.Add(officer);
        Physics.SyncTransforms();
        Run(officer.GetComponent<Weight>(), "Awake");
        var body = officer.GetComponent<SkeletonRagdollBody>();
        Run(body, "Start");
        return body;
    }

    private static void Step(SkeletonRagdollBody body)
    {
        Run(body, "FixedUpdate");
        Physics.Simulate(Dt);
        body.AfterPhysics();
    }

    private static float WidestGap(CharacterJoint[] joints)
    {
        float widest = 0f;
        foreach (CharacterJoint joint in joints)
            widest = Mathf.Max(widest, Vector3.Distance(joint.transform.TransformPoint(joint.anchor),
                                                        joint.connectedBody.transform.TransformPoint(joint.connectedAnchor)));
        return widest;
    }

    // 72 m/s is a full throw of an officer.
    [Test]
    public void ThrownIntoAWallTheyStayInOnePiece([Values(0f, 35f, -60f)] float angle, [Values(40f, 72f)] float speed, [Values(0f, 130f)] float yaw)
    {
        SkeletonRagdollBody body = Officer(-3f, yaw);
        CharacterJoint[] joints = body.GetComponentsInChildren<CharacterJoint>();
        body.Hold();
        for (int i = 0; i < 40; i++) Step(body);
        body.Ragdoll(Quaternion.Euler(0f, angle, 0f) * Vector3.forward * speed);

        int torn = 0;
        for (int i = 0; i < 100; i++)
        {
            Step(body);
            if (WidestGap(joints) > 0.1f) torn++;
        }
        Assert.That(torn, Is.LessThanOrEqualTo(3), "steps with a joint more than 0.1 m apart");
    }

    // Side on to the wall, half a metre off it, the arm on that side goes right through it.
    [Test]
    public void AnArmInsideAWallComesBackOut([Values(90f, -90f)] float yaw, [Values(false, true)] bool grabbed)
    {
        SkeletonRagdollBody body = Officer(-0.4f, yaw);
        float Furthest()
        {
            float z = float.NegativeInfinity;
            foreach (CharacterJoint joint in body.GetComponentsInChildren<CharacterJoint>())
                z = Mathf.Max(z, joint.GetComponent<Rigidbody>().worldCenterOfMass.z - Origin.z);
            return z;
        }
        Assert.That(Furthest(), Is.GreaterThan(WallFace + 0.05f), "the arm isn't in the wall to begin with");

        if (grabbed) body.Hold();
        else body.Ragdoll(Vector3.right * 2f);
        for (int i = 0; i < 200; i++) Step(body);

        Assert.That(Furthest(), Is.LessThan(WallFace + 0.02f), "a limb is still in the wall or beyond it");
        foreach (CharacterJoint joint in body.GetComponentsInChildren<CharacterJoint>())
            Assert.IsFalse(Physics.GetIgnoreCollision(joint.GetComponent<Collider>(), _wall), $"{joint.name} still passes through the wall");
    }
}
