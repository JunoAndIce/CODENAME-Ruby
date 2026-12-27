using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Playing a level from a point, and the plan a new level begins with.</summary>
public class LevelPlayTests
{
    [Test]
    public void TakeStart_GivesThePointOnce()
    {
        Vector3 point = new(12.5f, 0f, -3f);
        LevelPlay.KeepStart(point);
        Assert.IsTrue(LevelPlay.TakeStart(out Vector3 taken));
        Assert.AreEqual(point, taken);
        Assert.IsFalse(LevelPlay.TakeStart(out _), "the next play would start there too");
    }

    [Test]
    public void MoveTo_TakesTheWholePrefabAndItsBody_AndKeepsTheHeight()
    {
        GameObject root = new("Ruby Root");
        try
        {
            root.transform.position = new Vector3(5000f, 1.1f, 5000f);
            Rigidbody body = new GameObject("Ruby Body").AddComponent<Rigidbody>();
            body.transform.SetParent(root.transform, false);
            LevelPlay.MoveTo(body, new Vector3(5020f, 0f, 5010f));
            Assert.AreEqual(new Vector3(5020f, 1.1f, 5010f), root.transform.position);
            Assert.AreEqual(root.transform.position, body.position);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void WhyNotFrom_RefusesAWallAndTheGroundPastTheGrid()
    {
        using TestFloor floor = new();
        floor.Wall(5f, 0f, 1f, 6f);
        floor.Bake();
        Assert.AreEqual("", LevelPlay.WhyNotFrom(floor.Grid, floor.At(0f, 0f)));
        StringAssert.Contains("solid", LevelPlay.WhyNotFrom(floor.Grid, floor.At(5f, 0f)));
        StringAssert.Contains("off the level", LevelPlay.WhyNotFrom(floor.Grid, floor.At(200f, 0f)));
    }

    [Test]
    public void FirstRoom_IsTenMetresWithTheStartInTheMiddle()
    {
        LevelPlan plan = ScriptableObject.CreateInstance<LevelPlan>();
        try
        {
            PoliceStationBuilder.FirstRoom(plan);
            Assert.AreEqual(1, plan.Rooms.Count);
            Assert.AreEqual(new RectInt(0, 0, 40, 40), plan.Rooms[0].Rects[0]);
            Assert.AreEqual("Room", plan.Rooms[0].Name);
            Assert.AreEqual(new Vector2(5f, 5f), plan.Marker(MarkerKind.Start).Position);
        }
        finally
        {
            Undo.ClearUndo(plan);
            Object.DestroyImmediate(plan);
        }
    }
}
