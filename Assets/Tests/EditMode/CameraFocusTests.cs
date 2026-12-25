using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class CameraFocusTests
{
    private const float Frame = 0.016f;
    private const float Margin = 0.151f;   // CameraFocus's default Player Margin

    private sealed class FakeTarget : ICameraTarget
    {
        public Vector3 Position { get; set; }
        public Vector3 AimPoint { get; set; }
        public bool WantsPeek { get; set; }
    }

    private readonly List<GameObject> _made = new();
    private FakeTarget _target;
    private Camera _camera;
    private CameraFocus _rig;

    [SetUp]
    public void SetUp()
    {
        var cameraObject = new GameObject("Test Camera");
        _made.Add(cameraObject);
        cameraObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // looking straight down: screen right +X, up +Z
        _camera = cameraObject.AddComponent<Camera>();
        _camera.orthographic = true;
        _camera.orthographicSize = 8.5f;
        _camera.aspect = 16f / 9f;

        var rigObject = new GameObject("Test CameraFocus");
        _made.Add(rigObject);
        _rig = rigObject.AddComponent<CameraFocus>();

        _target = new FakeTarget();
        _rig.Bind(_target, _camera);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject go in _made)
            if (go != null) Object.DestroyImmediate(go);
        _made.Clear();
    }

    private void Settle(int frames = 600)
    {
        for (int i = 0; i < frames; i++) _rig.Follow(Frame);
    }

    private Vector3 RigOffset => _rig.transform.position - _target.Position;

    [Test]
    public void LeadLimitsAreHalfTheFrameLessTheMargin()
    {
        Vector2 limits = CameraFocus.LeadLimits(10f, 2f, 0.25f);
        Assert.AreEqual(15f, limits.x, 0.0001f);
        Assert.AreEqual(7.5f, limits.y, 0.0001f);
    }

    [Test]
    public void ClampToFrameClampsEachAxisSeparately()
    {
        var limits = new Vector2(15f, 7.5f);
        Vector3 clamped = CameraFocus.ClampToFrame(new Vector3(20f, 0f, 20f), Vector3.right, Vector3.forward, limits);
        Assert.AreEqual(15f, clamped.x, 0.0001f);
        Assert.AreEqual(7.5f, clamped.z, 0.0001f);

        Vector3 inside = CameraFocus.ClampToFrame(new Vector3(3f, 0f, 2f), Vector3.right, Vector3.forward, limits);
        Assert.AreEqual(3f, inside.x, 0.0001f);
        Assert.AreEqual(2f, inside.z, 0.0001f);
    }

    [Test]
    public void PeekZoomsTheSizeOutAndBack()
    {
        Settle();
        Assert.AreEqual(8.5f, _camera.orthographicSize, 0.001f, "normal play shows the authored Size");

        _target.WantsPeek = true;
        Settle();
        Assert.AreEqual(8.5f * 1.27f, _camera.orthographicSize, 0.001f, "peeking multiplies it by Peek Zoom");

        _target.WantsPeek = false;
        Settle();
        Assert.AreEqual(8.5f, _camera.orthographicSize, 0.001f);
    }

    [Test]
    public void TeleportSnapsTheView()
    {
        _rig.Follow(Frame);
        _target.Position = _target.AimPoint = new Vector3(6f, 0f, 0f);
        _rig.Follow(Frame);
        Assert.AreEqual(0f, RigOffset.magnitude, 0.001f, "a 6 m jump in one frame snaps the view onto the target");

        _target.Position = _target.AimPoint = new Vector3(7f, 0f, 0f);
        _rig.Follow(Frame);
        Assert.Greater(RigOffset.magnitude, 0.5f, "a 1 m step glides: the view is still short of the target");
    }

    [Test]
    public void PeekWithTheAimNearTheTargetBarelyMoves()
    {
        _target.WantsPeek = true;
        _target.AimPoint = new Vector3(0.5f, 0f, 0f);
        Settle();
        Assert.AreEqual(0.25f, RigOffset.magnitude, 0.01f);

        _target.AimPoint = _target.Position;
        Settle();
        Assert.AreEqual(0f, RigOffset.magnitude, 0.01f, "a centred cursor leaves the peeking view on her");
    }

    [Test]
    public void PeekLeansFurtherThanTheNormalLead()
    {
        _target.AimPoint = new Vector3(6f, 0f, 0f);
        Settle();
        Assert.AreEqual(0.9f, RigOffset.x, 0.01f);

        _target.WantsPeek = true;
        Settle();
        Assert.AreEqual(3f, RigOffset.x, 0.01f);
    }

    [Test]
    public void LeadNeverLeavesTheFrame()
    {
        foreach (bool peeking in new[] { false, true })
        {
            _target.WantsPeek = peeking;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                _target.AimPoint = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 100f;
                Settle();
                Vector2 limits = CameraFocus.LeadLimits(_camera.orthographicSize, _camera.aspect, Margin);
                Assert.LessOrEqual(Mathf.Abs(RigOffset.x), limits.x + 0.01f, $"peeking {peeking}, direction {i}");
                Assert.LessOrEqual(Mathf.Abs(RigOffset.z), limits.y + 0.01f, $"peeking {peeking}, direction {i}");
            }
        }
    }
}
