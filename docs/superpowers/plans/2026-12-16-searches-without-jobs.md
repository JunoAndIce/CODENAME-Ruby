# Searches without group jobs: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Delete group jobs. Every enemy who senses something searches it on their own: either a short look or a room
search. Two searchers in one room share a record of what has been seen. After a hold, one of them visibly walks to
where Ruby went down.

**Architecture:** Strip in place, as the spec picks. Two new plain classes join `Ruby.Game`: `RoomSearch` (one live
room search: area, coverage, users, each user's clock) and `RoomSearches` (the registry `Intel` owns). `SearchArea`
gains a one-spot constructor. `SearchingState` loses its job branches and keeps its solo path, which now does both
sizes of search. `EnemyReactions.Investigate` sends everyone to `BeginSearch`. Then the job code is deleted, and
`SearchArea`/`SearchCoverage` are trimmed to what is left.

**Tech Stack:** Unity 6000.5.10f1, C# 9 on .NET Standard 2.1. NUnit EditMode tests (`Ruby.Tests.EditMode`) on
`TestFloor`. The `unity` CLI drives the live Editor.

**Spec:** [docs/superpowers/specs/2026-12-16-searches-without-jobs-design.md](../specs/2026-12-16-searches-without-jobs-design.md).
Read it first: this plan argues from it, and its section names are quoted below.

## Global Constraints

- The project's `CLAUDE.md` rules all apply. These are the ones this work is most likely to break:
  - States never name each other.
  - Every `SetState` and every table row carries a logged `why`.
  - `EnemyReactions.BecomeWary` is the only writer of `Wary`.
  - No serialized field moves out of `EnemyController` or `Intel` into a plain class.
  - One scratch flood at a time.
  - No namespaces.
  - Enemies are "they/them" in comments, logs and docs. Ruby is "she".
  - Comments explain why, not what, and carry no tuning values or history.
- **No silent fallbacks.** Every case the design can't handle logs a `Debug.LogWarning` that says why. Every
  decision the design does make is logged through `DebugLog.Info`. A rule the spec writes, such as the vanish point
  standing in for the guess, is not a fallback, but it still gets a log line.
- **Before editing any `.cs` file, check that the Editor isn't in Play mode.** The check is its own tool call, read
  before anything else runs:
  `unity command editor status --caller plugin --skill unity-cli --project-path "E:/Unity/Projects/CODENAME-Ruby" --format json`.
  - Anything but stopped: stop and tell the user. Editing a script mid-Play reloads the domain.
  - Never chain another command after this check.
- **Compile check:** `python tools/compile_check.py` from the repo root (`python`, not `python3`). Exit 0 means it
  passed.
- **EditMode tests:** only after the Play check above, as a separate call:
  `unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"`.
- **Never hand-edit `.unity`, `.prefab` or `.asset` YAML.** Change serialized values through the `unity` CLI.
- **Commit only when the user says so.** Each task ends with a proposed commit; ask first. Commit messages follow
  the repo's style: an imperative subject and prose paragraphs explaining why. End each with
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. A new `.cs` file is committed with the `.meta` file
  Unity generates for it. A deleted one goes with its `.meta` too.
- **New tuning:** `EnemyController` Confused Time, default `1` s.
- **Kept values:** in TestPrecinct, Search Start Radius stays `5` and Search Minimum Time stays `6.92`.
- **Search Area Radius:** it now sizes only the stretch of a search outside any room. The default stays `6` m.
- **Play-tests are the user's.** Hand over the spec's play-test list at the two checkpoints (after Task 5, after
  Task 7). Ask them to turn on `RUBY_DEBUG_LOGS` and `RUBY_STIMULUS_LOGS`.

## Review Focus

These five failure modes are what the spec implies but no test below can reach. Each needs a reviewer's eye, or a
play-test, more than anything else:

1. **A searcher dropped from the record without a Leave.** Exit covers everything that ends a search in Searching:
   Aggro, a grab, a ragdoll, death, or the search ending. A `Retarget` doesn't exit, so `Begin` must leave the old
   record before joining the new one. If not, the old record is never dropped, and its ground blocks matching
   forever. Task 2's move test pins the registry's half. The reviewer checks that every `Begin` and every `Exit` goes
   through it.
2. **The empty pocket's lead lost before the holders leave Aggro.** `RunCheck`'s FoundEmpty case calls `EndCheck`
   in the same advance that marks the pocket empty. So the lead must be read from `Fight.EmptyPocketLead`, never
   from `Fight.Checker`. If not, nobody walks to the spot, and issue 1 is back unseen. Task 5's test pins the
   fight's half. Play-test 6 pins the rest.
3. **Two enemies hearing one gunshot on the same frame build two records for one room.** `Join` runs inside each
   enemy's `Investigate`, one after the other. The second must find the first one's area through `Contains`. Task
   2 pins this with a test on one frame.
4. **A gunshot burst making a room look again on every shot.** The record's look-again runs at most once per
   Distraction Gap, but each hearer's own clock restarts. Task 2 pins the throttle. The reviewer checks that
   `Investigate` restarts the hearer's clock only through `RoomSearch.RestartClock`, never by rejoining.
5. **A lost fight's guess off the grid, on another floor, or inside a wall.** Each case must log which spot the
   area was built at, and the off-grid and other-floor cases must warn. No unit test can build an `AggroState`
   exit. The reviewer reads Task 4's `AreaSpotAfterLostFight` against the spec's *After a lost fight*, and
   play-test 5 exercises it.

---

### Task 1: The one-spot search area

**Files:**
- Modify: `Assets/Scripts/Enemies/SearchArea.cs` (new constructor overload and the members it needs; the old
  constructor stays until Task 7)
- Modify: `Assets/Tests/EditMode/TestFloor.cs` (add `RoomWithCorridor`)
- Create: `Assets/Tests/EditMode/SearchAreaTests.cs`

**Interfaces:**
- Produces, for the tests: `public Room RoomWithCorridor()` on `TestFloor`.
  - It builds a room and walls on this floor, then bakes.
  - It registers the room's GameObject in `_made`, so `Dispose` destroys it.
  - It returns the room. The geometry is in Step 2.
- Produces: `public SearchArea(Vector3 spot, float radius, Func<Vector3, Room> leafRoomAt)`.
  - **In a leaf room** (`leafRoomAt(spot)` is not null): the area is that room, whole. It is flooded with
    `PathGrid.CollectGround` bounded by `room.Contains`, from the open cell nearest the spot. Find that cell with
    `ResolveArea` on `GridArea.Circle(spot, radius)`, as `FloodPatch` does.
  - **Otherwise:** the area is the ground within `radius` of the spot, flooded with the bound
    `p => circle.Contains(p) && leafRoomAt(p) == null`, so the flood stops at the doorway of every leaf room.
  - Points are kept on the 1 m lattice (`Keep`).
  - The small-room stand-in point stays: a room whose open ground misses the lattice keeps its first cell.
  - A room split by a wall is covered in the part the spot is in. That is my call, and it is in the class comment.
- Produces, for an area built this way:
  - `Rooms` is `[room]` or empty. `Place` is the spot. `Radius` is the radius.
  - `Ground` and `SourceGround` are the same list.
  - `Floor` is `PathGrid.At(spot)`.
  - `bool Contains(Vector3 p)`:
    - false off the area's floor;
    - in a room area, `room.Contains(p)`;
    - otherwise, within `radius` (flat) and `leafRoomAt(p) == null`.
  - `RoomOf(p)` returns the room when `Contains(p)` holds in a room area, else null. `InRoom(p)` is `RoomOf(p) != null`.
  - A room area never reads `Room.Floor`: `RoomIndex.LeafAt` is already floor-aware.
- Untouched: the old `SearchArea(Vector3, float, Intel)` and everything on its patches.

- [ ] **Step 1: Check the Editor isn't in Play mode** (Global Constraints).

- [ ] **Step 2: Write `RoomWithCorridor` and the failing tests.**
  - **The fixture:** `[TestFixture]`, with `SetUp`/`TearDown` making and disposing a `TestFloor(size: 30f)`, and
    `room = floor.RoomWithCorridor()`.
  - **`RoomWithCorridor` builds:**
    - a `Room` (`new GameObject("Test Room").AddComponent<Room>()`) at `At(0, 0)`;
    - its single rect, 6 × 6 m, set through `SerializedObject` on `_rects` (`Offset` zero, `Size (6, 6)`);
    - 0.3 m walls along its four edges, with a 1.5 m doorway in the south wall at x = 0.
    - The open floor south of the doorway stands in for the corridor.
  - **The lookup:** `leafRoomAt = p => room.Contains(p) && PathGrid.At(p) == floor.Grid ? room : null`.

```csharp
[Test] public void SpotInARoomMarksThatRoomWhole()
{
    var area = new SearchArea(floor.At(2f, 2f), 6f, leafRoomAt);
    Assert.That(area.Rooms, Is.EqualTo(new[] { room }));
    Assert.That(area.HasGround, Is.True);
    Assert.That(area.Ground.All(p => room.Contains(p)), Is.True);                 // nothing outside the room
    Assert.That(area.Ground.Any(p => VelocityUtil.FlatDistance(p, floor.At(-2.5f, -2.5f)) < 1.5f), Is.True);  // its far corner
    Assert.That(area.Contains(floor.At(-2.5f, 2.5f)), Is.True);
    Assert.That(area.Contains(floor.At(0f, -6f)), Is.False);                     // the corridor
}

[Test] public void SpotInACorridorStopsAtTheRoomsDoorway()
{
    var area = new SearchArea(floor.At(0f, -5f), 6f, leafRoomAt);
    Assert.That(area.Rooms, Is.Empty);
    Assert.That(area.HasGround, Is.True);
    Assert.That(area.Ground.Any(p => room.Contains(p)), Is.False);               // the flood didn't go through the door
    Assert.That(area.Contains(floor.At(0f, -1f)), Is.False);                     // inside the room, though within the circle
    Assert.That(area.Contains(floor.At(0f, -8f)), Is.True);
}

[Test] public void SpotOffEveryGridHasNoGroundAndContainsNothing()
{
    var area = new SearchArea(new Vector3(-9000f, 0f, -9000f), 6f, leafRoomAt);
    Assert.That(area.HasGround, Is.False);
    Assert.That(area.Contains(new Vector3(-9000f, 0f, -9000f)), Is.False);
}
```

- [ ] **Step 3: Run the tests to make sure they fail.** First do the Play check, then run the EditMode tests.
  Expected: the build fails, because no `SearchArea` constructor takes a `Func<Vector3, Room>`.

- [ ] **Step 4: Implement the constructor and its members** in `SearchArea.cs`.
  - Store `_leafRoomAt` and `_room`. The members listed under Interfaces branch on `_leafRoomAt != null`. Task 7
    removes the branch.
  - Reuse `Keep`, the scratch lists and `CollectGround`. Don't write a second flood loop.

- [ ] **Step 5: Run the compile check, then the EditMode tests.** Expected: the compile check exits 0, the three
  new tests pass, and every old test passes.

- [ ] **Step 6: Propose the commit:** `Add a one-spot search area: one room whole, or a corridor stretch that stops at doorways`.

---

### Task 2: The live room-search record

**Files:**
- Modify: `Assets/Scripts/Enemies/SearchCoverage.cs` (add `LookAgain`)
- Create: `Assets/Scripts/Enemies/RoomSearch.cs`
- Create: `Assets/Scripts/Enemies/RoomSearches.cs`
- Create: `Assets/Tests/EditMode/RoomSearchTests.cs`

**Interfaces:**
- Consumes the Task 1 constructor.
- Produces `SearchCoverage.LookAgain()`:
  - every point of `Area.Ground` is unseen again;
  - blocks and last-blocked points are forgotten, and the scan restarts from the first point;
  - claims stand, so nobody's walk changes.
- Produces `public class RoomSearch` (a plain class):
  - `RoomSearch(SearchArea area, Object context)` builds `Coverage = new SearchCoverage(area, context)`.
  - `SearchArea Area`, `SearchCoverage Coverage`, `int UserCount`, `bool Has(EnemyController who)`.
  - `internal void Add(EnemyController who)`.
  - `internal void Remove(EnemyController who)`: also `Coverage.Release(who)` and forgets their clock.
  - `void StartClock(EnemyController who, float now)`: they arrived, or started where they stand.
  - `bool RestartClock(EnemyController who, float now)`: only if their clock is running. False if not.
  - `bool TryGetStartedAt(EnemyController who, out float at)`.
  - `bool IsDoneFor(EnemyController who, float now, float minimum)`: true when all of these hold:
    - their clock runs;
    - `now - started >= minimum`;
    - `Coverage.AllSeen || !Coverage.HasGround`.
  - `bool TryLookAgain(float now, float gap)`:
    - false within `gap` of the last look-again;
    - otherwise calls `Coverage.LookAgain()`, notes `now` and returns true.
  - `bool TryGetSearchStart(EnemyController who, Vector3 place, out Vector3 start, out bool forTeam, out string why)`:
    - moved from `JobBoard.TryGetSearchStart` (`JobBoard.Incidents.cs:208`) with its comment and logs;
    - reads `Area.Ground` where it read `SourceGround`;
    - keeps a team start per place (stored with the place it was found for, reused only for an equal place),
      where the job kept one start.
- Produces `public class RoomSearches` (a plain class; `Intel` owns one from Task 4):
  - `RoomSearches(Func<Vector3, Room> leafRoomAt, Object context)`.
  - `RoomSearch Join(EnemyController who, Vector3 spot, float radius)`:
    - leaves their current record first;
    - uses the first live record whose `Area.Contains(spot)` holds;
    - otherwise builds `new RoomSearch(new SearchArea(spot, radius, leafRoomAt), context)` and adds it;
    - adds them, logs which it was (`DebugLog.Info`) and returns the record.
  - `void Leave(EnemyController who)`: removes them. Drops the record, with a log, when they were its last user.
  - `bool TryGetSearchOf(EnemyController who, out RoomSearch search)`.
  - `IReadOnlyList<RoomSearch> Live`.

- [ ] **Step 1: Check the Editor isn't in Play mode.**

- [ ] **Step 2: Write the failing tests** in `RoomSearchTests.cs`.
  - The fixture is Task 1's: `TestFloor(size: 30f)` and `floor.RoomWithCorridor()`.
  - The registry: `searches = new RoomSearches(leafRoomAt, null)`.
  - Searchers `a` and `b`: `new GameObject(name).AddComponent<EnemyController>()`, destroyed in `TearDown`. In edit mode
    their `Awake` doesn't run, which is fine: the record uses them only as keys.

```csharp
[Test] public void ASpotInsideALiveAreaJoinsItsRecord()
{
    RoomSearch first = searches.Join(a, floor.At(2f, 2f), 6f);
    RoomSearch second = searches.Join(b, floor.At(-2f, -1f), 6f);   // same room, same frame
    Assert.That(second, Is.SameAs(first));
    Assert.That(first.UserCount, Is.EqualTo(2));
    Assert.That(searches.Live.Count, Is.EqualTo(1));
}

[Test] public void ASpotOutsideEveryLiveAreaMakesANewRecord()
{
    RoomSearch room = searches.Join(a, floor.At(2f, 2f), 6f);
    RoomSearch corridor = searches.Join(b, floor.At(0f, -7f), 6f);
    Assert.That(corridor, Is.Not.SameAs(room));
    Assert.That(searches.Live.Count, Is.EqualTo(2));
}

[Test] public void TheRecordIsDroppedWithItsLastUser()
{
    RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
    searches.Join(b, floor.At(1f, 1f), 6f);
    searches.Leave(a);
    Assert.That(searches.Live, Does.Contain(record));
    searches.Leave(b);
    Assert.That(searches.Live, Is.Empty);
}

[Test] public void JoiningElsewhereLeavesTheOldRecord()
{
    searches.Join(a, floor.At(2f, 2f), 6f);
    RoomSearch corridor = searches.Join(a, floor.At(0f, -7f), 6f);
    Assert.That(searches.Live, Is.EqualTo(new[] { corridor }));
}

[Test] public void ALateArrivalWaitsOutTheirOwnMinimum()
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

[Test] public void NobodyIsDoneBeforeTheirClockStarts()
{
    RoomSearch record = searches.Join(a, new Vector3(-9000f, 0f, -9000f), 6f);   // no ground
    Assert.That(record.IsDoneFor(a, 100f, 6f), Is.False);
    record.StartClock(a, 100f);
    Assert.That(record.IsDoneFor(a, 106f, 6f), Is.True);
}

[Test] public void AGunshotBurstLooksAgainOncePerGap()
{
    RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
    int all = record.Coverage.Unseen.Count;
    record.Coverage.Drop(record.Coverage.Unseen[0], "test", null);
    Assert.That(record.TryLookAgain(10f, 1.5f), Is.True);
    Assert.That(record.Coverage.Unseen.Count, Is.EqualTo(all));
    Assert.That(record.TryLookAgain(11f, 1.5f), Is.False);
    Assert.That(record.TryLookAgain(11.6f, 1.5f), Is.True);
}

[Test] public void RestartClockNeedsARunningClock()
{
    RoomSearch record = searches.Join(a, floor.At(2f, 2f), 6f);
    Assert.That(record.RestartClock(a, 3f), Is.False);
    record.StartClock(a, 1f);
    Assert.That(record.RestartClock(a, 3f), Is.True);
    Assert.That(record.TryGetStartedAt(a, out float at) && at == 3f, Is.True);
}
```

  `Drop` warns once for each point. That is expected here: Unity's test runner fails only on errors. Keep the room
  6 × 6 so the warnings stay few.

- [ ] **Step 3: Run the tests to make sure they fail.** Do the Play check, then run the tests. Expected: the build
  fails, because `RoomSearch` and `RoomSearches` don't exist yet.

- [ ] **Step 4: Implement `SearchCoverage.LookAgain`, `RoomSearch` and `RoomSearches`.**
  - Store each user's clock in a `Dictionary<EnemyController, float>`. A user with no entry hasn't started.
  - In the class comment, say why the record never moves anyone and nobody joins anyone else's search through it.
    The spec explains why under *Clearing and sharing*.

- [ ] **Step 5: Run the compile check, then the EditMode tests.** Expected: everything passes.

- [ ] **Step 6: Propose the commit:** `Add the live room-search record and its registry`.

---

### Task 3: The Confused beat

**Files:**
- Modify: `Assets/Scripts/Animation/AnimBeat.cs` (add `Confused = 5`)
- Modify: `Assets/Scripts/Animation/CharacterAnimationSet.cs`:
  - a `[SerializeField] private AnimationClip _confused;` slot beside `_standDown` (line 76);
  - a `public AnimationClip Confused => _confused;` property (line 131);
  - `AnimBeat.Confused => _confused` in the switch (line 140).
- Modify: `Assets/Scripts/Animation/CharacterAnimator.cs:48`: `AnimBeat.Confused => "Confused"`.
- Modify: `Assets/Scripts/Animation/Editor/BeatSlots.cs:11`: add `AnimBeat.Confused` to `All`.
- Modify: `Assets/Scripts/Animation/Editor/CharacterControllerBuilder.cs:171`: add `AnimBeat.Confused` to `full`. It
  is a full-body beat, like Notice and Stand Down.
- Modify: `Assets/Scripts/EnemyController.cs`:
  - `[SerializeField, Min(0f)] private float _confusedTime = 1f;` beside `_noticeTime`, with a tooltip saying what
    it is (they stand puzzled where they arrived);
  - `public float ConfusedTime => _confusedTime;`.
- Asset: `Assets/Animations/Enemy Animation Set.asset`: the new slot, set through the CLI.

**Interfaces:**
- Produces: `AnimBeat.Confused` and `EnemyController.ConfusedTime`. Task 4 starts the beat with
  `Enemy.Beat.Start(AnimBeat.Confused, spot, Enemy.ConfusedTime)`.

- [ ] **Step 1: Check the Editor isn't in Play mode.**
- [ ] **Step 2: Make the six code edits** listed above.
- [ ] **Step 3: Run the compile check.** Expected: exit 0.
- [ ] **Step 4: Check the Editor isn't in Play mode, then let it recompile.** Expected: the console shows no
  compile errors.
- [ ] **Step 5: Set the stand-in clip.**
  - With `unity command script eval`, set the enemy set's `_confused` to the clip in its idle slot. That is
    `HumanM@Idle01-Idle02` if that is what the slot holds.
  - Use `SerializedObject`, then `ApplyModifiedPropertiesWithoutUndo` and `AssetDatabase.SaveAssets`.
  - Leave `Ruby Character Set.asset` alone. She never plays this beat, and Build Controller skips an empty slot the
    way it does for her other enemy beats. Check that it does.
- [ ] **Step 6: Run Build Controller** through `script eval` with `CharacterControllerBuilder.Build(set)`, on the
  enemy set. Expected: the controller has a "Confused" state.
  - If the CLI can't run it, stop and ask the user to press the set's Build Controller button.
- [ ] **Step 7: Run the EditMode tests.** Expected: everything passes.
- [ ] **Step 8: Propose the commit:** `Add a Confused beat for searchers who arrive and find nothing`. Commit the
  `.asset` and controller changes with it.

---

### Task 4: One search per enemy, two sizes

The biggest task, and the heart of the spec. It has two parts that a reviewer can judge apart. 4a is the state;
4b is who reaches it and what happens mid-search. When 4b is done, nothing calls the job board any more.

**Files:**
- Modify: `Assets/Scripts/States/SearchingState.cs` (4a)
- Modify: `Assets/Scripts/Enemies/Intel.cs` (4a: owns `RoomSearches`; gizmos for live records)
- Modify: `Assets/Scripts/EnemyController.cs:380` (4a: `Intel.LeaveRoomSearch(this)` replaces `Intel.Leave(this)`)
- Modify: `Assets/Scripts/Enemies/EnemyReactions.cs` (4b)
- Modify: `Assets/Scripts/Enemies/EnemySenses.cs` (4b)

**Interfaces:**
- Consumes Tasks 1 to 3.
- Produces on `Intel`:
  - `public RoomSearch JoinRoomSearch(EnemyController who, Vector3 spot)`, which is `_roomSearches.Join(who, spot, _searchAreaRadius)`;
  - `public void LeaveRoomSearch(EnemyController who)`.
  - `_roomSearches` is built in `Start` after `_roomIndex`, with `LeafRoomAt`.
- Produces on `SearchingState`:
  - `bool Finished`, `StimulusResponse Reason`, `int Priority`, `Retarget(SearchRequest)`, `Distract(Vector3, bool)`:
    the same signatures, with the job halves gone.
  - `public bool InOwnArea(Vector3 point)`: a room search's record area contains the point.
  - `public void LookAgainForGunshot(Vector3 point)`: `TryLookAgain(Time.time, Enemy.DistractionGap)` on the record,
    logged either way, then `RestartClock` for them.

#### 4a: SearchingState

The new step list is `enum SearchStep { Walk, Look, Clear, StandDown, Done }`. The size is a bool, `_roomSearch`,
true when any of these holds:
- `Incident.MakesSearch`;
- the reason is `SearchForAttack`;
- the request's `ChecksSpot` is set (Task 5 adds it; until then it reads `false`).

The rules each step follows are the spec's. In order:

- **Begin.**
  - Leave any record (`Intel.LeaveRoomSearch`).
  - A short look: `_step = Walk`, or with `WalkThere` false, face the spot and look.
  - A room search:
    - pick the area's spot: the incident's point, or after a lost fight `AreaSpotAfterLostFight(request)`;
    - `_search = Intel.JoinRoomSearch(Enemy, spot)`;
    - `_step = Walk`;
    - with no `Intel`, warn that there is no squad to keep a room search and treat it as having no ground (the next
      bullet).
  - A record with no ground: the coverage has already warned. They look about for Search Minimum Time and stand
    down.
- **Short look's walk:** `WalkTo(_target, SearchReach, SearchSpeed)`, then `Arrive`.
- **Room search's walk:** `WalkToSource`, which is today's version (lines 815-901) with the job taken out:
  - **Start where they stand:** `_startHere` is set for a lost fight's request without `ChecksSpot`. If they are
    inside the area (`_search.Area.Contains(here)`), they start clearing at once:
    - `StartClock`;
    - their first pick onward (`_firstPickOnward`);
    - no beat, and no turn toward the spot.
  - **Otherwise the source:**
    - `_search.TryGetSearchStart(Enemy, _target, ...)`; the own-start fields keep a start that isn't for the team;
    - they arrive within Search Start Radius as today;
    - a `ChecksSpot` lead walks to `_target` within Search Reach instead.
  - **Floors:** the walk-in checks first that they are on the area's floor (`IsOnFloor`).
- **Arrive(why):**
  - face the spot;
  - `Enemy.Beat.Start(AnimBeat.Confused, _target, Enemy.ConfusedTime)`;
  - log;
  - a short look goes to `Look` (Look Time);
  - a room search goes to `Clear` and calls `_search.StartClock(Enemy, Time.time)`.
- **Walk-in failure:** `WalkInFailed(why)` covers four ways in:
  - Unreachable, which warns;
  - Search Travel Limit run out, timed in `Tick` as today, which logs;
  - the floor check failing, which warns;
  - `TryGetSearchStart` failing, which warns.

  It plays the Confused beat where they stand, facing `_target`. Then:
  - short look: `Look`;
  - room search inside the area: `Clear` with `StartClock`;
  - room search outside the area: `Look` for Search Minimum Time, then stand down. They claim nothing.

  A `Blocked` walk outside the radius still isn't a failure: it is logged once, and they keep trying.
- **Clear:**
  - `Roam(SearchCoverage coverage)`, today's `Roam` with `GroupJob` swapped for the record's coverage, and
    `RecheckWalk` and `BeginRoamLook` likewise;
  - the `job.Step == Done` tests become `_roamFinished` checks set by the end test;
  - the end test runs each `Tick`: once `_search.IsDoneFor(Enemy, Time.time, Intel.SearchMinimumTime)` holds, they
    stop, log, and go to `StandDown`.

  Making a room search end with the Stand Down beat is my call: a job's Search ended with the team's gesture
  (`JobStep.StandDown`).
- **Look:**
  - `LookAround` for `_lookLength`: Look Time, or Search Minimum Time after an outside failure or with no ground;
  - then `BeginStandDown`.
- **StandDown and Done:** as today.
- **Exit:**
  - `ClearDistractions`;
  - `Intel.LeaveRoomSearch(Enemy)`;
  - clear `_search`.
- **Entry beat:** `StartEntryBeat` is unchanged, but it reads `_target` and never `Job`.
- **`AreaSpotAfterLostFight(SearchRequest r)`:** the spec's *After a lost fight*, in this order, every outcome logged:
  - no `Guess`: the vanish point, "no guess";
  - the guess on no grid, or on another floor from the vanish point: warn, then the vanish point;
  - `Navigator.TryNearestReachable(guess)` gives a spot: use it, and log when it moved;
  - otherwise: the vanish point, "no open ground round the guess".
- **Deleted from the state now:**
  - `TickJob`, `FixedTickJob`, `CheckForJob`, `FollowChecker`, `WalkToSpot`, `SyncJob`, `Dismiss`;
  - the `Job` property;
  - `_throughCall`, `_saidThroughCall`, `_arrivedInCall`, `_onJob`, `_scouting` and its fields, `_ownStartJob`;
  - `LookDuration`'s Search Duration branch;
  - the `JoinFromAggro` call in `Enter`.

  After 4a, `SearchingState` reads nothing from `GroupJob` or `Enemy.Job`.

- [ ] **Step 1: Check the Editor isn't in Play mode.**
- [ ] **Step 2: Add `RoomSearches` to `Intel`**, with `JoinRoomSearch`, `LeaveRoomSearch` and gizmos in
  `OnDrawGizmosSelected`: each live record's area outlined (its room's rects, or its circle) and each unseen point
  as a dot, in the job gizmos' style. Also swap the `EnemyController` destroy hook.
- [ ] **Step 3: Rewrite `SearchingState`** as above.
- [ ] **Step 4: Run the compile check.** Expected: exit 0. Deleting `Dismiss` and `JoinFromAggro`'s caller breaks
  the board's calls to `Dismiss`: delete those call lines in `JobBoard*.cs`, since the board goes in Task 6. Any
  other board line that fails names a `SearchingState` member this step deleted. Delete that line too, and say so
  in the commit message.

#### 4b: Who goes, and what happens mid-search

- **`Investigate(Incident incident)`:** the `walkThere` parameter goes (only `Glance` passed false). In order:
  1. **Ignore:** as today.
  2. **The attack test**, now on their own knowledge:
     - `Memory.HasSeenRed` ("they have seen Ruby");
     - or the newest fact from `Memory.TryGetNewestRed(IntelSnapshot.Empty, out fact)` within Attack Near Time
       and Attack Near Radius, on the same floor.

     The pool isn't read any more. Fights keep reading it through `Awareness`.
  3. **An attack:** `BecomeWary()`. `BecomeWaryAt` goes.
  4. **Overridden, Rearm or Aggro:** ignored, as today.
  5. **Searching:** `WhileSearching(incident)`.
  6. **Anything else:** `_enemy.BeginSearch(new SearchRequest(incident), $"checks {incident.Reason} at {incident.Point}")`,
     logged. No `Intel.Handle`.
- **`WhileSearching`:**
  - `CountDistraction` first, and return when it says they've had enough.
  - **A serious thing (`IsSerious`):**
    - inside their own area (`Searching.InOwnArea`): a gunshot (`Kind == StimulusKind.Gunshot`) calls
      `LookAgainForGunshot`, and anything serious only turns them (`Searching.Distract`);
    - otherwise, within Distraction Gap of their last serious retarget (`_lastSeriousRetargetAt` on
      `EnemyReactions`, starting at −∞): only turns them;
    - otherwise: retarget, and note the time.
  - **A strictly higher priority:** retarget.
  - **Anything else:** turn them.

  Every branch logs its reason and the tally.
- **`IsSerious(Incident)`:** private on `EnemyReactions`. It is `JobBoard.Serious` (`JobBoard.Serious.cs:18-29`)
  without the pool, so a Body is serious when its enemy is dead. Under the new rules a body only reaches
  `Investigate` when it is new to them: `ScanCorpses` remembers it first.
- **`Distract(Incident, bool)`:** loses its job half (`Intel.Noticed`, `othersHaveIt`). Fold what is left into
  `WhileSearching`'s last branch. `CountDistraction` loses its job lines (`EnemyReactions.cs:220-225`).
- **`EnemySenses`:**
  - `ScanCorpses` and `ScanLooseGuns` always call `Notice`. The `squadKnows` test, `Glance` and the
    `ReportBody`/`ReportGun` calls go.
  - Their own `RememberBody`/`RememberGun` stays, before `Notice`.

- [ ] **Step 5: Rewrite `Investigate`** and add `WhileSearching` and `IsSerious` as above.
- [ ] **Step 6: Edit `EnemySenses`** as above.
- [ ] **Step 7: Run the compile check.** Expected: exit 0. A leftover call to `Intel.Handle`, `Mobilise`,
  `Noticed`, `RaiseJobAt`, `AnotherJobHas`, `Covers`, `HandleAtOwnJob`, `JoinFromAggro`, `Leave`, `CoverageOf`,
  `TryGetSearchStart`, `DropFromSearch`, `NoteArrived`, `CheckerOf` or `CheckDone` outside `Intel.cs` and
  `JobBoard*.cs` is a miss. Find them with:
  `grep -rnE "Intel\??\.(Handle|Mobilise|Noticed|RaiseJobAt|AnotherJobHas|Covers|HandleAtOwnJob|JoinFromAggro|Leave|CoverageOf|TryGetSearchStart|DropFromSearch|NoteArrived|CheckerOf|CheckDone)\b|\.Job\b" Assets/Scripts --include=*.cs | grep -v "Enemies/JobBoard\|Enemies/GroupJob\|Enemies/Intel.cs"`.
  Expected: no output.
- [ ] **Step 8: Check the Editor isn't in Play mode, then run the EditMode tests.** Expected: everything passes.
- [ ] **Step 9: Propose the commit**, 4a and 4b together: `Search on their own: a short look or a room search, shared by place`.

---

### Task 5: The hold's hand-over

**Files:**
- Modify: `Assets/Scripts/Enemies/Fight.cs`:
  - `EmptyPocketLead`;
  - `MarkPocketEmpty(EnemyController lead)` replaces `MarkPocketEmpty()` (line 234);
  - `SetPocket` and `ClearPocket` clear it. `EndCheck` does not.
- Modify: `Assets/Scripts/Enemies/FightBoard.cs`: the three marks, at lines 200, 247 and 286.
- Modify: `Assets/Scripts/Enemies/Incident.cs`: `SearchRequest` gains `bool ChecksSpot` (`checksSpot = false`).
- Modify: `Assets/Scripts/States/AggroState.cs` `Exit` (lines 272-313).
- Modify: `Assets/Scripts/States/SearchingState.cs`: the `ChecksSpot` walk.
- Modify: `Assets/Tests/EditMode/HoldRulesTests.cs`, or a new `FightTests.cs` beside it.

**Interfaces:**
- Produces `public EnemyController EmptyPocketLead { get; private set; }` on `Fight`. It survives `EndCheck`: in the
  same advance, `RunCheck`'s FoundEmpty case clears `Checker`, before any holder leaves Aggro.
- Produces `SearchRequest.ChecksSpot`: a lost fight's request, except that its owner walks to the spot within Search
  Reach and plays Confused there, and never starts where they stand.

- [ ] **Step 1: Check the Editor isn't in Play mode.**
- [ ] **Step 2: Write the failing test.**

```csharp
[Test] public void TheEmptyPocketsLeadLastsUntilThePocketGoes()
{
    var fight = new Fight(1, null);
    var lead = new GameObject("Lead").AddComponent<EnemyController>();
    fight.MarkPocketEmpty(lead);
    Assert.That(fight.PocketFoundEmpty, Is.True);
    Assert.That(fight.EmptyPocketLead, Is.SameAs(lead));
    fight.ClearPocket();
    Assert.That(fight.EmptyPocketLead, Is.Null);
    Object.DestroyImmediate(lead.gameObject);
}
```

- [ ] **Step 3: Run the test to make sure it fails.** Do the Play check, then run it. Expected: the build fails,
  because no `MarkPocketEmpty` takes a lead.
- [ ] **Step 4: Implement it.**
  - **`Fight`:** as under Files.
  - **`FightBoard`:**
    - add `private EnemyController LeadForEmptyPocket(Fight fight, HidingPocket pocket)`. It returns the current
      `Checker` if they still hold the pocket and their walk hasn't failed (`RunCheck`'s own `holds && !failed`
      test). Otherwise it returns the pick of `TryPickChecker`. Otherwise it warns, saying nobody can walk to
      where she went down so they all search from where they stand, and returns null.
    - **Line 200 (eyes):** `MarkPocketEmpty(LeadForEmptyPocket(...))`.
    - **Line 247 (Looked):** `MarkPocketEmpty(lead)`. They are standing there.
    - **Line 286:** `MarkPocketEmpty(null)`. That case already warns that nobody looked.
  - **`AggroState.Exit`:** before `Hold.Reset()`, read:
    - `bool leadsCheck = foundEmpty && Enemy.Fight != null && Enemy.Fight.EmptyPocketLead == Enemy`;
    - the check spot: `Hold.TryGetCheckSpot(out s) ? s : heldPocket.Fact.Position`.

    Then, when `foundEmpty`:
    - the spot is the pocket's (`heldPocket.Fact.Position`, through `TryNearestReachable` as today);
    - `guess` is null, because everyone searches the pocket's room;
    - the lead's request is `new SearchRequest(new Incident(checkSpot, SearchForAttack, FromAggroPriority), afterLostFight: true, checksSpot: true)`;
    - the others' requests are unchanged.

    Log which is which.
  - **`SearchingState`:** `ChecksSpot` skips `_startHere`, walks to `_target` within Search Reach at Search Speed,
    and plays Confused on arrival. A failure goes through `WalkInFailed`, and nobody takes over.
- [ ] **Step 5: Run the compile check, then the EditMode tests.** Expected: everything passes.
- [ ] **Step 6: Propose the commit:** `Send one holder to where Ruby went down when a pocket is found empty`.
- [ ] **Step 7: Play-test checkpoint (spec step 1).** Give the user the spec's play-test list, items 1 to 8, for
  TestPrecinct, with both log symbols on. Wait for their report before Task 6.

---

### Task 6: Delete the job code

**Files:**
- Delete, each with its `.meta`: `Assets/Scripts/Enemies/GroupJob.cs` (`JobKind` and `JobStep` live in it),
  `JobBoard.cs`, `JobBoard.Calling.cs`, `JobBoard.Checker.cs`, `JobBoard.Incidents.cs`, `JobBoard.Merging.cs`,
  `JobBoard.Noticed.cs` and `JobBoard.Serious.cs`.
- Modify: `Intel.cs`:
  - `_board`, its `Advance` call, every job forwarder, and the job gizmos (lines 534 and 714 and what they draw);
  - the fields `_jobCap`, `_jobMatchRadius`, `_gatherTime`, `_reactTime` and `_callTime`, with their properties and
    any `OnValidate` lines;
  - Intel Interval stays: `_pool.Tick` reads it.
- Modify: `EnemyController.cs`:
  - `Job`, `FollowJob`;
  - `_sentToLookThreshold`, `_followDistance` and `_searchDuration`, with their properties and their `OnValidate`
    lines.
- Modify: `EnemyReactions.cs`: `CanJoinJob`.
- Modify: `EnemyMemory.cs`:
  - `TimesSentToLook`, `NoteSentToLook`, `NoteRaisedAt`, `WasToldOfRed` and `BeToldOfRed`;
  - `KnowsRed` goes, and its readers read `HasSeenRed`: `EnemyController.IsAggressive` (line 201),
    `EnemyAwareness.cs:77` and anything else the compile finds.
- Modify: `KnowledgePool.cs` and `IntelSnapshot` (`EnemyMemory.cs:38`):
  - the body and gun books, `ReportBody`/`ReportGun`, `KnowsBody`/`KnowsGun` on the snapshot;
  - the snapshot constructor's body and gun arrays, and `IntelSnapshot.Empty` to match;
  - `Intel.ReportBody`/`ReportGun`.
- Modify: `Incident.cs`: any field that has lost its last reader. Find each with grep, and list what went in the
  commit message.

**Interfaces:**
- Produces nothing new. Afterwards `grep -rnE "GroupJob|JobBoard|JobKind|JobStep|\.Job\b" Assets/Scripts` prints
  only comments, and those comments are rewritten or deleted in this task.

- [ ] **Step 1: Check the Editor isn't in Play mode.**
- [ ] **Step 2: Delete the files with `git rm`**, `.meta` included.
- [ ] **Step 3: Make the edits** listed above. Rewrite every comment that names jobs, the board, a team, members,
  telling or the squad's books for searches, so it describes the new rule. Leave comments about fights alone.
- [ ] **Step 4: Run the compile check.** Expected: exit 0. Then run the grep under Interfaces. Expected: no output.
- [ ] **Step 5: Check the Editor isn't in Play mode, then run the EditMode tests.** Expected: everything passes.
- [ ] **Step 6: Check the removed fields' scene values.** With `unity command`, open TestPrecinct and PoliceStation
  and check that the Console shows no missing-script or serialization warnings. Unity drops the values of deleted
  fields on its own, so nothing needs editing.
- [ ] **Step 7: Propose the commit:** `Delete group jobs`, with a body listing what went and why (the spec's *Intent*).

---

### Task 7: Trim `SearchArea` and `SearchCoverage`

**Files:**
- Modify: `Assets/Scripts/Enemies/SearchArea.cs`:
  - delete the `Intel` constructor, `FloodPatch`, both `Absorb`s, `Growth`, `MoveSourceTo`, `TryGetPatchAt`,
    `SharedRoom`, `InOwnRoom`, `SeedKept`, `Places`, `RadiusOf`, the per-patch lists and `_source`;
  - `SourceGround` goes, and its readers use `Ground`;
  - keep the Task 1 constructor and make its members the only versions (drop the `_leafRoomAt != null` branches);
  - `Rooms` may become `Room Room` (null outside rooms). Update its readers, `SearchCoverage`'s `_clearing`
    included.
  - Rewrite the class comment for one patch.
- Modify: `Assets/Scripts/Enemies/SearchCoverage.cs`:
  - delete `AddGround`, `RestartMinimum` and `StartedAt`;
  - rewrite the class comment: the record holds it, and a point seen by any user is seen for all.

**Interfaces:**
- Produces the final `SearchArea`: the Task 1 constructor, `Place`, `Radius`, `Floor`, `IsOnFloor`, `Room` (or
  `Rooms`), `Ground`, `HasGround`, `Contains`, `InRoom` and `RoomOf`. Tasks 1 and 2's tests must still pass
  untouched, unless `Rooms` became `Room`, in which case only that assertion changes.

- [ ] **Step 1: Check the Editor isn't in Play mode.**
- [ ] **Step 2: Make the deletions and rewrites.**
- [ ] **Step 3: Run the compile check, then the EditMode tests.** Expected: everything passes.
- [ ] **Step 4: Propose the commit:** `Trim the search area to one spot's patch`.
- [ ] **Step 5: Play-test checkpoint (spec step 3).** Hand the same list to the user again, and wait for their
  report.

---

### Task 8: Docs and manual

**Files:**
- Rename and rewrite: `docs/architecture/enemy-searching-and-jobs.md` becomes `docs/architecture/enemy-searching.md`
  (`git mv`, then rewrite). It covers:
  - who goes;
  - the two sizes;
  - the walk and the Confused beat;
  - walk-in failure;
  - the area;
  - sharing by place;
  - the per-searcher end;
  - mid-search rules;
  - after a lost fight;
  - the hold's hand-over;
  - bodies, guns and own knowledge;
  - distraction and the provoked enemy (kept from the old doc);
  - invariants.

  Each rule comes with the failure it avoids, in the house style.
- Modify: `CLAUDE.md`:
  - the topic table row, with the new name and what it covers;
  - the `Ruby.Game` assembly row, if it names jobs;
  - the rule "A job never moves anyone; each member's state does": it becomes "A room-search record never moves
    anyone".
- Modify: `docs/architecture/enemy-ai.md`: the links to the old doc, and any job wording (the update order,
  `Intel`'s jobs, the books).
- Modify: `docs/architecture/project-history.md`: add this spec and plan, and say what comes next (glass, then
  corridors and crowding, then the bound pose).
- Modify: `docs/manual/design-manual.html`:
  - "Working together" (line 875): rewrite it as searching by place;
  - the States list (line 962): "Most searches are group jobs" goes;
  - the tuning table's "Group jobs" rows (lines 276-282):
    - the five removed rows go;
    - Search Area Radius gets its new meaning, with TestPrecinct's value in the table's convention;
    - Search Minimum Time is now per searcher;
    - a Confused Time row is added under the enemy timings;
  - and Sent To Look Threshold, Follow Distance and Search Duration, if the manual lists them.
- Reprint `docs/CODENAME-Ruby-Design-Manual.pdf` with headless Chrome, using the command in
  `docs/plans/2026-10-11-enemy-weapons.md` (lines 1262-1267). Check that the file wrote and its date changed.
- Modify: `docs/superpowers/specs/2026-12-11-paired-group-jobs-design.md`: its status line becomes "Superseded by
  2026-12-16-searches-without-jobs-design.md (never built)".
- Leave old dated specs and plans that link the old doc name alone. They are records of their time.

- [ ] **Step 1: Make the doc edits** above. Then run
  `grep -rn "enemy-searching-and-jobs" CLAUDE.md docs/architecture docs/manual`. Expected: no output.
- [ ] **Step 2: Reprint the PDF.** Expected: the PDF's modified time is now, and its size isn't zero.
- [ ] **Step 3: Propose the commit:** `Document searching without jobs`.
- [ ] **Step 4: End-of-plan review.** Dispatch the reviewer in the background, on the model `measure.py route`
  picks for it.
  - The brief: the spec, this plan, and the Review Focus above.
  - Ask it to look for code duplicated rather than reused, and for silent fallbacks.
  - Relay its findings to the user.
