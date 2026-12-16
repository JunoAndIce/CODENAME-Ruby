using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;

/// <summary>Areas and patrol routes on their own: pure data, no floor.</summary>
public class PatrolRouteTests
{
    private int _direction;   // Next's Ping Pong heading, which only Ping Pong turns

    [SetUp]
    public void SetUp() => _direction = 1;   // NUnit keeps one fixture for every test

    /// <summary>
    /// A route of circles, filled the way Unity fills it from a scene, through its serialized fields, so the tests need no
    /// constructor the game itself wouldn't use.
    /// </summary>
    internal static PatrolRoute Route(PatrolMode mode, params (Vector3 centre, float radius)[] circles)
    {
        var json = new StringBuilder();
        json.Append("{\"_mode\":").Append((int)mode).Append(",\"_points\":[");
        for (int i = 0; i < circles.Length; i++)
        {
            if (i > 0) json.Append(',');
            Vector3 c = circles[i].centre;
            json.Append(string.Format(CultureInfo.InvariantCulture,
                "{{\"_position\":{{\"x\":{0},\"y\":{1},\"z\":{2}}},\"_shape\":0,\"_radius\":{3},\"_pauseTime\":-1}}",
                c.x, c.y, c.z, circles[i].radius));
        }
        json.Append("]}");
        return JsonUtility.FromJson<PatrolRoute>(json.ToString());
    }

    private static PatrolRoute Points(PatrolMode mode, int count)
    {
        var circles = new (Vector3, float)[count];
        for (int i = 0; i < count; i++) circles[i] = (new Vector3(i * 5f, 0f, 0f), 0.5f);
        return Route(mode, circles);
    }

    [Test]
    public void AreaContainsCircleAndRectangle()
    {
        GridArea circle = GridArea.Circle(Vector3.zero, 2f);
        Assert.IsTrue(circle.Contains(new Vector3(1.9f, 5f, 0f)), "height should not count");
        Assert.IsFalse(circle.Contains(new Vector3(2.1f, 0f, 0f)));
        GridArea rectangle = GridArea.Rectangle(Vector3.zero, new Vector2(4f, 2f));
        Assert.IsTrue(rectangle.Contains(new Vector3(1.9f, 0f, 0.9f)));
        Assert.IsFalse(rectangle.Contains(new Vector3(0f, 0f, 1.1f)));
        Assert.AreEqual(4f, circle.Span, 1e-5f);
        Assert.AreEqual(4f, rectangle.Span, 1e-5f);
    }

    [Test]
    public void LoopGoesRoundInOrder()
    {
        PatrolRoute route = Points(PatrolMode.Loop, 3);
        Assert.AreEqual(1, route.Next(0, -1, ref _direction));
        Assert.AreEqual(2, route.Next(1, 0, ref _direction));
        Assert.AreEqual(0, route.Next(2, 1, ref _direction));
    }

    [Test]
    public void PingPongTurnsAtEitherEnd()
    {
        PatrolRoute route = Points(PatrolMode.PingPong, 3);
        int index = 0;
        var walked = new List<int>();
        for (int i = 0; i < 6; i++) walked.Add(index = route.Next(index, -1, ref _direction));
        CollectionAssert.AreEqual(new[] { 1, 2, 1, 0, 1, 2 }, walked);
    }

    [Test]
    public void ModeNumbersMatchWhatScenesSaved()
    {
        // Unity saves the number: a renumbered mode would turn every saved route into another.
        Assert.AreEqual(0, (int)PatrolMode.Loop);
        Assert.AreEqual(1, (int)PatrolMode.PingPong);
        Assert.AreEqual(2, (int)PatrolMode.Random);
    }

    [Test]
    public void RandomNeverRepeatsOrGoesBack()
    {
        PatrolRoute three = Points(PatrolMode.Random, 3);
        for (int i = 0; i < 200; i++) Assert.AreEqual(2, three.Next(1, 0, ref _direction), "with three points the only choice is the third");

        PatrolRoute four = Points(PatrolMode.Random, 4);
        var seen = new HashSet<int>();
        for (int i = 0; i < 200; i++)
        {
            int next = four.Next(1, 0, ref _direction);
            Assert.AreNotEqual(1, next, "it picked the point it stands on");
            Assert.AreNotEqual(0, next, "it went back where it came from");
            seen.Add(next);
        }
        Assert.IsTrue(seen.Contains(2) && seen.Contains(3), "every allowed point should come up");
    }

    [Test]
    public void RandomWithTwoPointsGoesBack() => Assert.AreEqual(1, Points(PatrolMode.Random, 2).Next(0, 1, ref _direction));

    [Test]
    public void OneWidePointWanders()
    {
        Assert.IsTrue(Route(PatrolMode.Loop, (Vector3.zero, 2f)).Wanders);
        Assert.IsFalse(Route(PatrolMode.Loop, (Vector3.zero, 1.9f)).Wanders);
        Assert.IsFalse(Route(PatrolMode.Loop, (Vector3.zero, 2f), (Vector3.right * 10f, 2f)).Wanders);
    }

    [Test]
    public void NearestIndexPicksTheClosestCentre()
        => Assert.AreEqual(2, Points(PatrolMode.Loop, 4).NearestIndex(new Vector3(9f, 3f, 1f)));
}
