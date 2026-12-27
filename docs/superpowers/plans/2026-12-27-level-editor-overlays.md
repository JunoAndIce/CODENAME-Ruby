# Level Editor, Stage 2 (Overlays) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Five overlays on the level being edited, each with its own switch: what enemies see, where Ruby can hide, how far a sound carries, who a fight pulls in, and how each room opens and looks out.

**Architecture:** The overlays ask the game's own classes (`EnemyVision`, `FloorReach`, `HidingPocket.IsObject`, `StimulusRules`, `Intel.SpeechRange`) about the enemies built in the scene. `PlayGrid`, a short-lived scope, makes the edit-mode `PathGrid` answer as it does in play: registered, with resting props marked. `LevelAi` holds what is switched on, recomputes after `LevelProblems` has baked the grid, and spreads the slow work over editor updates. The tool draws the results.

**Tech Stack:** Unity 6000.5.10f1 editor scripting (EditorTool, IMGUI overlays, Handles), C# 9, NUnit EditMode tests.

**Spec:** [docs/superpowers/specs/2026-12-26-level-editor-design.md](../specs/2026-12-26-level-editor-design.md), its *Overlays* section. The Problems overlay in that list was built in stage 1.

## Global Constraints

- **"Overlays that disagree with the game"** is an anti-goal: "overlays call the game's code." No range, angle, loudness or sight rule is written in editor code. Where a rule can't be called, open a small seam that the game itself also goes through.
- **"A slow editor"** is an anti-goal. Work after an edit runs at most 8 ms per editor update. A full sight pass over Precinct Floor 1 measured 336 ms in one go (107,584 cells, 58,409 rays, 21 enemies).
- **Read values from the scene, never from the spec.** The spec's numbers are out of date: speech is 9 m in every scene (spec: 15) and View Range is 15 m on the officer prefab (spec: 12.5). Loudness matches (gunshot 20, impact up to 20, whip 5). Task 6 corrects the spec.
- **No silent fallbacks.** An overlay that can't be worked out says why in the panel, by name (no `Intel`, no Ruby, no enemies, no `PathGrid`, a point on no floor).
- **The overlays write nothing:** not the plan, the scene, a prefab or an asset. Switches and the clicked point live in `SessionState`.
- **Colours:** Ruby is red, so no overlay uses red. Enemy sight is enemy blue.
- **Conventions:** no namespaces; editor code in `Assets/Scripts/Editor/Level/`; comments say why; enemies are "they", Ruby is "she".
- **The user has unsaved level work open** in the Editor on `CODENAME-Ruby-LevelEditor`. Never save or reopen that scene, never `git checkout -- Assets/Scenes`, never commit those two files.
  - Build and test in a temporary checkout: `git worktree add --detach E:/Unity/Projects/CODENAME-Ruby-LevelEditor-Check level-editor`, with `Library` copied by robocopy.
  - Bring finished commits over with `git merge --ff-only`, after checking the Editor isn't playing.
- **Checks:**
  - Compile: `python tools/compile_check.py`, exit 0.
  - Tests, from the temporary checkout: `"E:/Unity/6000.5.10f1/Editor/Unity.exe" -runTests -batchmode -projectPath E:/Unity/Projects/CODENAME-Ruby-LevelEditor-Check -testPlatform EditMode -testFilter <class> -testResults <file>`. The whole suite runs without `-testFilter`, once at the end of each task.
  - A test must not create scenes.
- **Commits:** imperative subject, prose body, ending `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`, with every new file's `.meta`. No push, merge to another branch or PR.

## Review Focus

1. **A crate standing in a doorway:** sound and shouts stop at it, as in play, though the edit-mode bake leaves props out. Test in Task 1.
2. **After a script reload:** the overlays come back without errors. Unity doesn't call `Awake` again, so `GridObstacle` loses its body. Test in Task 1.
3. **An edit, undo or Play while a pass is half done:** the pass is dropped, and nothing asks a destroyed enemy. Test in Task 3.
4. **A level with no Intel, no Ruby or no enemies:** the panel names what is missing and nothing throws. Test in Task 3.
5. **A click inside a wall or off the floor:** the panel says no sound or fight can be worked out there. Test in Task 4.

---

## What each overlay shows

| Overlay | On the floor | In the panel |
| --- | --- | --- |
| Sight | blue where an enemy at their post would notice Ruby | how many enemies, and how many walk a route (shown from their post only) |
| Hiding | bright green: a **pocket**, behind an object and out of every line within View Range, so it holds in a fight. Pale green: only out of view for now (behind a back, a wall or distance) | the two colours named |
| Sound | amber out to where it carries, fading; hearers ringed | "Gunshot, 20 m: 6 hear it" |
| Fight | lines from caller to hearer: solid for who joins at once, dotted for who joins later; dim rings for who hears only the shots | "A fight here pulls in 7: 3 at once, 4 as it spreads. 5 more hear the shooting." |
| Rooms | a mark at each way out; the longest view when it is over View Range | on the room: "1 way out", "view 24 m" |

Three meanings the spec leaves open, decided here:

- **"As it spreads."** In the game someone told of Ruby joins the fight at once, but calls out themselves only once *they* see her (`EnemyAwareness.UpdateKnowledge`). So the first ring is certain and every later one depends on her being seen. The overlay keeps the two apart.
- **A fight at a point** means Ruby standing there. It starts with whoever would notice her, and when nobody would, it says so. A fight at an enemy starts with that enemy.
- **"Hear the shooting"** is an addition. Enemy gunfire carries 20 m and shouts 9 m, so counting shouts alone would make fights look smaller than they are.

## File Structure

| File | Responsibility |
| --- | --- |
| `Assets/Scripts/Pathing/GridObstacle.cs` (modify) | Takes its body in `OnEnable`; `Unmark` becomes internal |
| `Assets/Scripts/Enemies/EnemyVision.cs` (modify) | `WhatHides`, split out of `WhatHidPlayer` |
| `Assets/Scripts/EnemyController.cs` (modify) | `EyePosition` becomes public |
| `Assets/Scripts/Enemies/Intel.cs` (modify) | `public StimulusRules Rules => _stimulusRules;` |
| `Assets/Scripts/Editor/Level/PlayGrid.cs` | The scope that makes the grid answer as in play |
| `Assets/Scripts/Editor/Level/LevelSightMap.cs` | Seen, unseen or pocket for every cell, in slices |
| `Assets/Scripts/Editor/Level/LevelEars.cs` | Who hears a sound, who a fight pulls in |
| `Assets/Scripts/Editor/Level/LevelRoomView.cs` | A room's ways out and longest view |
| `Assets/Scripts/Editor/Level/LevelAi.cs` | What is on, the clicked point, when to recompute, what is missing |
| `Assets/Scripts/Editor/Level/LevelAiOverlay.cs` | The "Level AI" panel and the drawing |
| `Assets/Scripts/Editor/Level/LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs` (modify) | The Ask mode (key 8), and the call to draw |
| `Assets/Tests/EditMode/AiFloor.cs` | Test helper: a `TestFloor` with officers, Ruby and an Intel |
| `Assets/Tests/EditMode/PlayGridTests.cs`, `LevelSightTests.cs`, `LevelAiTests.cs`, `LevelEarsTests.cs`, `LevelRoomViewTests.cs` | One per unit |

---

### Task 1: The grid as play has it

**Files:** modify `GridObstacle.cs`, `EnemyVision.cs`, `EnemyController.cs`, `Intel.cs`; create `PlayGrid.cs`, `AiFloor.cs`, `PlayGridTests.cs`.

**Interfaces:**
- Consumes: `PathGrid.Bake()`, `PathGrid.All`, `GridObstacle.MarkNow(float)` (all visible to `Ruby.Game.Editor`), `TestFloor`.
- Produces:
  - `internal sealed class PlayGrid : IDisposable { PlayGrid(PathGrid grid); }`. The grid must be baked; throws `InvalidOperationException` if it isn't.
  - `public Collider EnemyVision.WhatHides(Vector3 point, Transform target)`: of everything blocking the line from their eyes, the one nearest the point; null when clear.
  - `public Vector3 EnemyController.EyePosition`, `public StimulusRules Intel.Rules`.
  - Test helper `AiFloor : IDisposable { TestFloor Floor; EnemyController Officer(float x, float z, float yaw); Transform Ruby(float x, float z); Intel Intel(float speechRange); }`. Officers come from `Assets/Prefabs/officer.prefab`; Ruby is a capsule with a Rigidbody, her root 1 m up; Intel gets `Assets/StimulusRules.asset`. Private fields are set through `SerializedObject`.

- [ ] **Step 1: Write the failing tests** in `PlayGridTests`

```csharp
[Test] public void At_FindsTheGridOnlyInsideTheScope()
{
    PathGrid.All.Remove(_floor.Grid);   // as edit mode leaves it
    _floor.Bake();
    using (new PlayGrid(_floor.Grid)) Assert.AreEqual(_floor.Grid, PathGrid.At(_floor.At(0f, 0f)));
    Assert.IsNull(PathGrid.At(_floor.At(0f, 0f)));
}

[Test] public void Flood_StopsAtACrateInTheDoorway()
{
    _floor.RoomWithCorridor();   // the 1.5 m doorway is at (0, -3)
    _floor.Prop(0f, -3f, 1.4f, 1f, 500f);
    Assert.IsTrue(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)), "without the scope the bake leaves props out");
    using (new PlayGrid(_floor.Grid)) Assert.IsFalse(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)));
    Assert.IsTrue(Reaches(_floor.At(0f, 0f), _floor.At(0f, -5f)), "the scope left its marks behind");
}

[Test] public void Scope_MarksAPropThatLostItsBodyInAReload()
{
    // Reflection clears GridObstacle._body, then OnEnable is invoked, as Unity does after a script reload.
    // Assert: inside the scope IsMarked is true; after it, false.
}

[Test] public void Scope_OnAnUnbakedGrid_Throws() => Assert.Throws<InvalidOperationException>(() => new PlayGrid(_floor.Grid));
```

`Reaches` floods with `_floor.Grid.FloodFrom(from, 20f)` and returns `TryGetDistance(to, out _)`.

- [ ] **Step 2: Run `PlayGridTests`.** Expected: doesn't compile, `PlayGrid` not found.
- [ ] **Step 3: Implement.**
  - `GridObstacle`: replace `Awake` with `OnEnable` setting `_body`, with a comment on the reload; make `Unmark` internal.
  - `PlayGrid`: add the grid to `PathGrid.All` if it isn't there, then `MarkNow(0f)` on every enabled `GridObstacle` that isn't marked. `Dispose` unmarks those it marked and removes the grid if it added it.
  - `WhatHides` takes the body of `WhatHidPlayer`, which then calls it with Ruby's position and transform.
- [ ] **Step 4: Run `PlayGridTests`, then the whole suite.** Expected: all pass, the existing grid and hold tests included.
- [ ] **Step 5: Commit** "Let the level editor use the grid as play has it".

### Task 2: What enemies see, and where Ruby can hide

**Files:** create `LevelSightMap.cs`, `LevelSightTests.cs`.

**Interfaces:**
- Consumes: `EnemyVision.InView`, `HasClearSight(point, target)`, `WhatHides`, `EnemyController.ViewRange`, `HidingPocket.IsObject`, `VelocityUtil.FlatDistance`, `PathGrid.CollectInside`.
- Produces:

```csharp
internal enum Cover : byte { NoFloor, Seen, Unseen, Pocket }

internal sealed class LevelSightMap
{
    public LevelSightMap(PathGrid grid, IReadOnlyList<EnemyController> enemies, Transform ruby);
    public PathGrid Grid { get; }
    public bool Done { get; }
    public void Step(double milliseconds);   // carries on from the last cell; always does at least one
    public Cover this[int cell] { get; }
}
```

The rule for each cell, asked at the height of Ruby's root:

1. `NoFloor` when the bare bake can't be walked there, or the cell is inside a loose prop (`CollectInside`). Prop skins count as floor: right beside a crate is where she hides.
2. `Seen` when any enemy has it `InView` with `HasClearSight(point, ruby)`.
3. Otherwise ask `WhatHides` of every enemy within their View Range, whichever way they face, because a fight's sight is all round. `Pocket` when every one of those lines is blocked and at least one by an object. `Unseen` in every other case.

Each enemy gets `new EnemyVision(enemy)`: `Awake` hasn't run, so `enemy.Vision` is null. Ruby is passed as the target because the vision has no player to see past.

- [ ] **Step 1: Write the failing tests.** Officer at (0, 0) facing +z. `At(x, z)` steps a map to the end and returns the cover there.

```csharp
[Test] public void InFrontOfThem_IsSeen()                      // (0, 5) → Seen
[Test] public void BehindTheirBack_IsUnseenButNoPocket()       // (0, -5) → Unseen
[Test] public void RightBehindThem_IsSeen()                    // (0, -1.5) → Seen: the close circle
[Test] public void PastViewRange_IsUnseen()                    // (0, ViewRange + 1) → Unseen, on a 40 m floor
[Test] public void BehindATallCrate_IsAPocket()                // Prop(0, 4, 2, 1, 500, height 3): (0, 5.5) → Pocket
[Test] public void BehindALowCrate_IsSeen()                    // the same at height 0.4 → Seen
[Test] public void BehindAWall_IsUnseen()                      // Wall(0, 4, 4, 0.3): (0, 5.5) → Unseen
[Test] public void BehindACrateButInAnothersSight_IsSeen()     // a second officer at (0, 9) facing -z → Seen
[Test] public void BehindACrateWithAnothersBackTurned_IsNoPocket()   // the second officer facing +z, 5 m off → Unseen
[Test] public void InsideACrate_IsNoFloor()
[Test] public void RubysOwnBody_HidesNothing()                 // Ruby at (0, 3): (0, 5) → Seen
[Test] public void Step_InSlices_GivesTheSameMap()             // Step(0) until Done equals one long Step
```

- [ ] **Step 2: Run `LevelSightTests`.** Expected: doesn't compile, `LevelSightMap` not found.
- [ ] **Step 3: Implement `LevelSightMap`.** Walkable cells are read in the constructor; `Step` checks a `Stopwatch` every 32 cells.
- [ ] **Step 4: Run `LevelSightTests`, then the whole suite.** Expected: all pass.
- [ ] **Step 5: Commit** "Work out what enemies see and where Ruby can hide".

### Task 3: The panel, and sight and hiding on the floor

**Files:** create `LevelAi.cs`, `LevelAiOverlay.cs`, `LevelAiTests.cs`; modify `LevelTool.cs` (the Repaint case).

**Interfaces:**
- Consumes: `LevelSightMap`, `PlayGrid`, `LevelProblems.Changed`, `LevelRebuild.Rebuilt`, `LevelRebuild.ActiveLevel`, `GridOverlay` (Pathing internal).
- Produces:

```csharp
[Flags] internal enum AiView { None = 0, Sight = 1, Hiding = 2, Sound = 4, Fight = 8, Rooms = 16 }

internal sealed class AiScene   // what the overlays ask about, found fresh for each pass
{
    public PathGrid Grid; public List<EnemyController> Enemies; public Transform Ruby; public Intel Intel;
    public static AiScene Find();
    public string Missing(AiView view);   // "" when it can be worked out, else what the scene lacks
}

internal static class LevelAi
{
    public static AiView On { get; set; }          // SessionState; a change restarts the work
    public static LevelSightMap Sight { get; }     // the last finished map, null before the first
    public static bool Working { get; }
    public static void Restart();                  // drops what is half done
    internal static void Tick(double milliseconds);
}
```

- **When it works:** `LevelProblems.Changed` calls `Restart`, because that is when the grid is freshly baked. `Rebuilt`, an undo and leaving edit mode drop the half-done pass and the enemies it holds. `EditorApplication.update` calls `Tick(8)` while something is on, the level tool is active and the Editor isn't playing.
- **While a new map is worked out** the last one stays up and the panel says "Working it out…".
- **What `Missing` says:** Sight and Hiding need Ruby, enemies and a grid; Sound and Fight need Intel with rules as well; Rooms needs a grid and at least one enemy, whose View Range it measures against. The text is like "This scene has no Intel, so nobody hears anything."
- **Drawing:** one `GridOverlay` for sight and hiding, one texel per cell, refilled only when a finished map changes, disposed when the tool turns off and before a reload. Drawn before `LevelDrawing.Draw`, so the plan's lines stay on top.
- **Panel:** `[Overlay(typeof(SceneView), "ruby-level-ai", "Level AI")]`, transient like the other two. A toggle per overlay with its colour beside it, and its line of text from the table above.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Missing_NoIntel_IsNamedForSoundButNotForSight()
[Test] public void Missing_NoRuby_IsNamedForSight()
[Test] public void Missing_NoEnemies_IsNamedForEveryView()
[Test] public void Missing_WithEverything_IsEmpty()
[Test] public void Tick_AfterAnEnemyIsDestroyedMidPass_DropsThePass()   // no exception, Working false, Sight unchanged
[Test] public void On_SurvivesAReload()                                 // read back through SessionState
```

- [ ] **Step 2: Run `LevelAiTests`.** Expected: doesn't compile.
- [ ] **Step 3: Implement** `LevelAi`, the panel and the drawing.
- [ ] **Step 4: Run `LevelAiTests`, then the whole suite and the compile check.** Expected: all pass, exit 0.
- [ ] **Step 5: Look at it.** Open a windowed Editor on the temporary checkout with a copy of the user's level, turn on Sight, then Hiding, and capture the Scene view.
  - Expected: blue wedges that stop at walls and pass through glass; green behind tall crates; the plan's lines on top.
  - Drag a crate and time it: no editor update over 20 ms from the overlay.
- [ ] **Step 6: Commit** "Show what enemies see and where Ruby can hide". Bring it to the user's Editor and let them try it before Task 4.

### Task 4: How far a sound carries, and who a fight pulls in

**Files:** create `LevelEars.cs`, `LevelEarsTests.cs`; modify `LevelAi.cs`, `LevelAiOverlay.cs`, `LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs`.

**Interfaces:**
- Consumes: `FloorReach` (`Begin`, `Measure`, `End`, `Field.CollectReached(points, metres)`), `Intel.SpeechRange`, `Intel.Rules`, `PlayGrid`.
- Produces:

```csharp
internal sealed class Earshot
{
    public FloorReach.Status Status; public float Loudness;
    public List<EnemyController> Hearers; public List<Vector3> Ground; public List<float> Metres;
}

internal sealed class FightSpread
{
    public List<EnemyController> Starters;                              // who sees her, or the enemy asked about
    public List<(EnemyController From, EnemyController To)> AtOnce;     // told by a starter
    public List<(EnemyController From, EnemyController To)> Later;      // told by someone told, once that one sees her
    public List<EnemyController> HearShots;                             // in none of the above
    public int Total => Starters.Count + AtOnce.Count + Later.Count;
}

internal static class LevelEars
{
    public static Earshot Sound(AiScene scene, Vector3 at, float loudness);
    public static FightSpread FightFrom(AiScene scene, EnemyController who);
    public static FightSpread FightAt(AiScene scene, Vector3 ruby);
}
```

Each opens one `PlayGrid`. Every flood goes `Begin`, collect, `End`, before the next begins: the grid has one scratch field. The spread is breadth first, so each enemy is told by the nearest link in the chain and appears once.

- **Ask mode:** add `Ask` to the end of `LevelMode`, key 8. A click sets `LevelAi.Point` (`Vector2?`, in `SessionState`), which stays through edits, so moving a wall updates the count. A click within `LevelGeometry.PostRadius` of an enemy asks about that enemy. Clicking in Ask mode with neither Sound nor Fight on turns Fight on.
- **Sound picker:** Gunshot (`GunshotLoudness`), Whip (`WhipLoudness`), Impact (`ImpactLoudness(speed)`) with a speed slider from the rules' `NoticeSpeed` to `AlarmSpeed`, starting at `AlarmSpeed`.
- **Room maps:** when a room in the scene has its own `BehaviourMap`, the panel adds "N rooms have a map of their own, which may ignore this sound." No level built from a plan has one today.

- [ ] **Step 1: Write the failing tests.** Officers in a row on an open 60 m floor, speech range 9.

```csharp
[Test] public void Sound_ReachesAsFarAsItsLoudness()           // officers 4 and 6 m off, loudness 5 → only the first
[Test] public void Sound_GoesRoundAWall()                      // 3 m through the wall, 12 m round it, loudness 10 → nobody
[Test] public void Sound_InsideAWall_SaysNoReach()             // in the middle of a 4 m thick wall → Status NoReach
[Test] public void Sound_OffTheFloor_SaysNoGrid()
[Test] public void Fight_ChainsAlongTheFloor()                 // A, B +8 m, C +16 m, D +40 m; from A → AtOnce {A,B}, Later {B,C}, Total 3
[Test] public void Fight_CountsWhoOnlyHearsTheShots()          // from A, E 19 m off the other way → HearShots {E}, not in Total
[Test] public void Fight_AtAPointNobodySees_HasNoStarters()
[Test] public void Fight_AtAPoint_StartsWithWhoSeesHer()       // two officers, one facing away → Starters is the other
[Test] public void Fight_StopsAtACrateInTheOnlyDoorway()
```

- [ ] **Step 2: Run `LevelEarsTests`.** Expected: doesn't compile.
- [ ] **Step 3: Implement** `LevelEars`, then Ask mode, the picker and the drawing. The sound uses its own `GridOverlay`.
- [ ] **Step 4: Run `LevelEarsTests`, then the whole suite and the compile check.** Expected: all pass, exit 0.
- [ ] **Step 5: Check it against the game.** With the user's yes to entering Play: in TestPrecinct with sound ranges shown (`Intel._showSoundRange`), compare one gunshot's drawn reach and hearers with the overlay's at the same point. Expected: the same hearers. Not run: say so.
- [ ] **Step 6: Commit** "Show how far a sound carries and who a fight pulls in", and bring it over.

### Task 5: Ways out and long views

**Files:** create `LevelRoomView.cs`, `LevelRoomViewTests.cs`; modify `LevelAi.cs`, `LevelAiOverlay.cs`.

**Interfaces:**
- Consumes: `Room.Contains`, `Room.AreaOf`, `Room.RectCount`, `PathGrid.CanStep`, `EnemyVision.HasClearSightFrom(eye, point, target)`, `EnemyController.EyePosition`.
- Produces:

```csharp
internal sealed class LevelRoomView
{
    public Room Room;
    public List<Vector3> WaysOut;                                 // the middle of each
    public (Vector3 From, Vector3 To, float Metres)? LongView;    // only when longer than View Range
    public static LevelRoomView Of(Room room, IReadOnlyList<Room> all, AiScene scene);
}
```

- **A way out** is one connected run of the room's walkable cells that can step into another room. It is read off the bare bake, so a crate in a doorway doesn't hide it: the problems list already reports that. Open floor outside every room isn't a way out.
- **A dead end** is a room with one way out, labelled in orange. "No way out" is labelled the same way.
- **The long view** runs from an enemy's eye height to Ruby's root height, between walkable points a metre apart along the inside of the room's edge. Pairs are tried longest first, and the first clear one wins. Rooms too small to hold a line of View Range are skipped.
- `LevelAi.Tick` works out one room per step, within the same 8 ms.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void OneDoorway_IsOneWayOut()
[Test] public void TwoDoorwaysInOneWall_AreTwo()
[Test] public void AnOpenSide_IsOneWayOut()
[Test] public void ADoorwayToNoRoom_IsNoWayOut()
[Test] public void ACrateInTheDoorway_StillCounts()
[Test] public void LongRoom_ShowsItsLongestView()      // 24 x 4 m, View Range 15 → over 22 m
[Test] public void LongRoom_WithAWallAcross_ShowsNone()   // the wall at the middle, a doorway at one end → every line under 15
[Test] public void SmallRoom_ShowsNone()               // 6 x 6
```

- [ ] **Step 2: Run `LevelRoomViewTests`.** Expected: doesn't compile.
- [ ] **Step 3: Implement** `LevelRoomView`, its step in `Tick`, and the labels.
- [ ] **Step 4: Run `LevelRoomViewTests`, then the whole suite and the compile check.** Expected: all pass, exit 0.
- [ ] **Step 5: Commit** "Show each room's ways out and long views", and bring it over.

### Task 6: Docs, and the whole thing on the real floor

**Files:** modify `docs/architecture/level-editor.md`, `docs/architecture/pathing.md`, `docs/architecture/enemy-ai.md`, `docs/architecture/project-history.md`, the spec.

- [ ] **Step 1: Time all five on a copy of the user's level,** at once, after an edit. Expected: no editor update over 20 ms from the overlays, and everything drawn within 2 s.
- [ ] **Step 2: Write the docs.**
  - `level-editor.md`: an Overlays section with the table and the three meanings above, what each overlay leaves out (patrol routes, rooms' own maps), and stage 2 removed from *Not built yet*.
  - `pathing.md`: `PlayGrid`, and why `GridObstacle` takes its body in `OnEnable`.
  - `enemy-ai.md`: a change to sight, speech or hearing shows in the overlays by itself only if it stays inside `EnemyVision` and `FloorReach`.
  - The spec: status line, and the two wrong numbers (speech 9 m, View Range 15 m).
- [ ] **Step 3: Run the whole suite and the compile check.** Expected: all pass, exit 0.
- [ ] **Step 4: Commit** "Document the level editor's overlays".
- [ ] **Step 5: Final review** of the branch from b7785dc in the background, one fix pass, then bring it over and remove the temporary checkout.
