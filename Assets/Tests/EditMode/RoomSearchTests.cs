using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The live room-search record and its registry (spec 2026-12-16-searches-without-jobs, "Clearing and sharing"): searchers
/// whose spot lies in a live area share its coverage, the record goes with its last user, and each searcher's end waits on
/// their own clock, so a late arrival still looks about before standing down.
/// </summary>
public class RoomSearchTests
{
    private TestFloor floor;
    private Room room;
    private Func<Vector3, Room> leafRoomAt;
    private RoomSearches searches;
    private EnemyController a;
    private EnemyController b;

    [SetUp]
    public void SetUp()
    {
        floor = new TestFloor(size: 30f);
        room = floor.RoomWithCorridor();
        leafRoomAt = p => room.Contains(p) && PathGrid.At(p) == floor.Grid ? room : null;
        searches = new RoomSearches(leafRoomAt, null);
        a = new GameObject("Searcher A").AddComponent<EnemyController>();
        b = new GameObject("Searcher B").AddComponent<EnemyController>();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(a.gameObject);
        Object.DestroyImmediate(b.gameObject);
        floor.Dispose();
    }

    [Test]
    public void ASpotInsideALiveAreaJoinsItsRecord()
    {
        RoomSearch first = searches.Join(a, floor.At(2f, 2f), 6f);
        RoomSearch second = searches.Join(b, floor.At(-2f, -1f), 6f);   // same room, same frame
        Assert.That(second, Is.SameAs(first));
        Assert.That(first.UserCount, Is.EqualTo(2));
        Assert.That(searches.Live.Count, Is.EqualTo(1));
    }

    [Test]
    public void ASpotOutsideEveryLiveAreaMakesANewRecord()
    {
        RoomSearch inRoom = searches.Join(a, floor.At(2f, 2f), 6f);
        RoomSearch corridor = searches.Join(b, floor.At(0f, -7f), 6f);
        Assert.That(corridor, Is.Not.SameAs(inRoom));
        Assert.That(searches.Live.Count, Is.EqualTo(2));
    }

    [Test]
    public void TheRecordIsDroppedWithItsLastUser()
    {
        RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
        searches.Join(b, floor.At(1f, 1f), 6f);
        searches.Leave(a);
        Assert.That(searches.Live, Does.Contain(record));
        searches.Leave(b);
        Assert.That(searches.Live, Is.Empty);
    }

    [Test]
    public void JoiningElsewhereLeavesTheOldRecord()
    {
        searches.Join(a, floor.At(2f, 2f), 6f);
        RoomSearch corridor = searches.Join(a, floor.At(0f, -7f), 6f);
        Assert.That(searches.Live, Is.EqualTo(new[] { corridor }));
    }

    [Test]
    public void ALateArrivalWaitsOutTheirOwnMinimum()
    {
        RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
        searches.Join(b, floor.At(2f, 2f), 6f);
        record.StartClock(a, 0f);
        foreach (Vector3 p in record.Coverage.Unseen.ToList()) record.Coverage.Drop(p, "test", null);   // all seen
        record.StartClock(b, 5f);
        Assert.That(record.IsDoneFor(a, 7f, 6f), Is.True);
        Assert.That(record.IsDoneFor(b, 7f, 6f), Is.False);
        Assert.That(record.IsDoneFor(b, 11f, 6f), Is.True);
    }

    [Test]
    public void NobodyIsDoneBeforeTheirClockStarts()
    {
        RoomSearch record = searches.Join(a, new Vector3(-9000f, 0f, -9000f), 6f);   // no ground
        Assert.That(record.IsDoneFor(a, 100f, 6f), Is.False);
        record.StartClock(a, 100f);
        Assert.That(record.IsDoneFor(a, 106f, 6f), Is.True);
    }

    [Test]
    public void AGunshotBurstLooksAgainOncePerGap()
    {
        RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
        int all = record.Coverage.Unseen.Count;
        record.Coverage.Drop(record.Coverage.Unseen[0], "test", null);
        Assert.That(record.TryLookAgain(10f, 1.5f), Is.True);
        Assert.That(record.Coverage.Unseen.Count, Is.EqualTo(all));
        Assert.That(record.TryLookAgain(11f, 1.5f), Is.False);
        Assert.That(record.TryLookAgain(11.6f, 1.5f), Is.True);
    }

    [Test]
    public void RestartClockNeedsARunningClock()
    {
        RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
        Assert.That(record.RestartClock(a, 3f), Is.False);
        record.StartClock(a, 1f);
        Assert.That(record.RestartClock(a, 3f), Is.True);
        Assert.That(record.TryGetStartedAt(a, out float at) && at == 3f, Is.True);
    }
}
