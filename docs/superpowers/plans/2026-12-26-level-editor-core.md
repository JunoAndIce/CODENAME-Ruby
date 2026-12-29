# Level Editor, Stage 1 (Core) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A level editor in Unity's Scene view that edits a per-level plan asset and rebuilds the level from it on every change: rooms, walls, openings, items, enemies and markers, with select, copy and undo, a problems list, Play, and an import of Precinct Floor 1's `plan.json`.

**Architecture:** A `LevelPlan` ScriptableObject holds the level in quarter-metre ticks (rooms, walls, openings) and metres (items, enemies, markers). Pure static classes do the geometry (`LevelGeometry`) and the undoable edits (`LevelEdits`). The rebuild is a new partial of `PoliceStationBuilder`, so it reuses the builder's wall, glass, bars, block, room and officer helpers rather than copying them. It rebuilds only the groups an edit touched, under a `LevelRoot`. A global `EditorTool` with two IMGUI overlays draws the plan over the scene and drives the edits.

**Tech Stack:** Unity 6000.5.10f1 editor scripting (EditorTool, Overlays, Handles, Undo, AssetDatabase, PrefabUtility), C# 9, NUnit EditMode tests.

**Spec:** [docs/superpowers/specs/2026-12-26-level-editor-design.md](../specs/2026-12-26-level-editor-design.md). Stage 1 is its *Core* stage. Overlays, pieces and states are later plans.

## Global Constraints

- **Speed:** "Rebuild feels immediate: under about 0.5 s for a Precinct Floor 1-sized level (78 m square, 23 rooms, about 70 props and 21 enemies)."
- **Snap:** "Edits snap to 0.5 m by default, to 0.25 m (one grid cell) with one modifier key, and not at all with another."
  - Rooms, walls and openings never go free: they live on ticks. Free placement is for items, enemies and markers.
- **No silent fallbacks.** Anything the plan asks for that can't be built is a warning or problem naming it and where it is. A rule the design writes (a rusher built as an officer, a marker not wired yet) is shown as a note.
- **Undo:** every plan edit goes through `Undo.RecordObject(plan, …)`.
- **The editor touches only:**
  - the level root and what's under it
  - Ruby's position
  - the `PathGrid`'s placement and size
  - the plan asset
- **Code conventions:**
  - No namespaces.
  - Editor code goes in `Ruby.Game.Editor` (`Assets/Scripts/Editor/Level/`). The only runtime type is `LevelRoot`, in `Ruby.Game`.
  - Private serialized fields are `[SerializeField] private T _name`.
  - Comments say why, not what.
  - Enemies are "they" in comments, logs and tooltips.
- **Generated content:**
  - Visual children carry no colliders.
  - Glass keeps `GlassMaterial()` (no highlights).
  - No red on the floor.
- **Scene and prefab files:** never hand-edit `.unity` or `.prefab` YAML. Assets are made through `AssetDatabase` and `PrefabUtility`. Live Editor work goes through the Unity CLI, after checking `EditorApplication.isPlaying` is false, because the user play-tests in that Editor.
- **Checks:**
  - Compile: `python tools/compile_check.py`, exit 0.
  - Tests, with the Editor open and not playing: `unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"`.
  - A test must not create scenes.
- **Commits:** imperative subject, prose body, ending `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`. Commit every new asset's `.meta`.
- **Branch `level-editor`, in its own worktree with its own Editor** (`E:/Unity/Projects/CODENAME-Ruby-LevelEditor`), cut
  from `limbs-in-walls`. The main checkout's Editor holds the user's unsaved hand edits to `PrecinctFloor1`: nothing here
  runs in that Editor or saves over that scene.

## Review Focus

1. **Undo after a domain reload:** the level still matches the plan, because a revision mismatch triggers a full rebuild. Test in Task 4.
2. **Deleting a room that holds items or enemies:** they stay, and the problems list says they're outside every room. Nothing is deleted with the room. Test in Task 2.
3. **Saving the scene saves the plan,** so edits aren't lost when Unity closes. Test in Task 4.
4. **A paste or move past the old bounds:** the floor and the `PathGrid` grow to cover it. Test in Task 4.
5. **An active scene with no plan, or two plans naming one scene:** the tool refuses, with a note naming them, and never edits the wrong plan. Test in Task 4.

---

## File Structure

| File | Responsibility |
| --- | --- |
| `Assets/Scripts/LevelRoot.cs` (Ruby.Game) | Runtime marker for the editor's root, and the revision it last built. No behaviour. |
| `Assets/Scripts/Editor/AssemblyInfo.cs` | `InternalsVisibleTo("Ruby.Tests.EditMode")` for Ruby.Game.Editor |
| `Assets/Scripts/Editor/Level/LevelPlan.cs` | The plan asset and its element types |
| `Assets/Scripts/Editor/Level/LevelGeometry.cs` | Pure geometry: ticks, snapping, outline segments, wall runs, room lookup, picking |
| `Assets/Scripts/Editor/Level/LevelEdits.cs` | Undoable plan edits, selection transforms, the clipboard |
| `Assets/Scripts/Editor/Level/LevelCatalog.cs` | The catalog asset and its entries |
| `Assets/Scripts/Editor/PoliceStationBuilder.Catalog.cs` | Menu that turns today's prop kinds into catalog prefabs |
| `Assets/Scripts/Editor/PoliceStationBuilder.Level.cs` | `BuildLevel`: plan to scene objects, through the builder's helpers |
| `Assets/Scripts/Editor/PoliceStationBuilder.Import.cs` | `plan.json` (v2) to `LevelPlan` |
| `Assets/Scripts/Editor/Level/LevelRebuild.cs` | Finds the active plan and root, adopts an old root, locks, times, hooks Undo and save |
| `Assets/Scripts/Editor/Level/LevelHeaderNote.cs` | The Inspector header note on generated objects |
| `Assets/Scripts/Editor/Level/LevelProblems.cs` | The problems list: checks, severities, places |
| `Assets/Scripts/Editor/Level/LevelTool.cs` | The `EditorTool`: view lock, drawing, modes, keys |
| `Assets/Scripts/Editor/Level/LevelOverlays.cs` | The Level and Level Problems overlays |
| `Assets/Scripts/Editor/Level/LevelPlay.cs` | Play, Play from here, New Level |
| `Assets/Scripts/Pathing/AssemblyInfo.cs` | Add `InternalsVisibleTo("Ruby.Game.Editor")`, for the edit-mode bake |
| `Assets/Tests/EditMode/Ruby.Tests.EditMode.asmdef` | Add the `Ruby.Game.Editor` reference |
| `Assets/Tests/EditMode/Level*Tests.cs` | One test file per task |

**Changes to the existing builder:**

- `ToonMaterial` and `GlassMaterial` update an existing `.mat` in place instead of deleting and recreating it. This keeps its GUID, so a saved scene's references survive a rebuild, and it is fast.
- `ToonMaterial` takes an optional folder.
- `BuildFloor` takes a `Rect`.
- `PlaceGrid` splits into placing under the root and `SizeGrid(PathGrid, Rect)`.
- `GlassWall` takes `bool seeThrough = true`.
- `MarkFixtures` adds `Fixture` without Undo. Every caller is a build, where Undo is meaningless and would flood the rebuild's history.
- `DressPrecinct`'s renderer pass becomes `DressSurfaces(Transform root, string title)`.
- `BuildScene`'s template strip becomes `StripTemplateLevel`.
- The JSON classes in `.FromPlan.cs` become `internal`.

Behaviour of the old builders is otherwise unchanged. Their scenes hold work, so they aren't re-run to check: the compile check, the tests and review cover them.

---

### Task 1: The plan and its geometry

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelPlan.cs`, `Assets/Scripts/Editor/Level/LevelGeometry.cs`, `Assets/Scripts/Editor/AssemblyInfo.cs`
- Modify: `Assets/Tests/EditMode/Ruby.Tests.EditMode.asmdef` (add `"Ruby.Game.Editor"` to references)
- Test: `Assets/Tests/EditMode/LevelGeometryTests.cs`

**Interfaces:**
- Produces:
  - `public enum WallKind { Solid, Glass, Frosted, Bars, Half, Open }`
  - `public enum OpeningKind { Doorway, DoubleDoor, Locked }`
  - `public enum EnemyKind { Officer, Rusher }`
  - `public enum MarkerKind { Start, Exit, LevelStart, Restart }`
  - `public enum RoomState { Intact, Worn, Wrecked, RubbleFilled }` (stored now, used in stage 4)
  - `[Flags] public enum LevelGroups { None = 0, Shell = 1, Items = 2, Enemies = 4, Markers = 8, All = 15 }`. Shell is the floor, rooms and walls.
  - `[Serializable] public class LevelRoom { public int Id; public string Name; public string Kind = "plain"; public List<RectInt> Rects; public bool Outside; public RoomState State; public bool Wolves; public int Seed; }`. Rects are in ticks.
  - `[Serializable] public class LevelWall { public int Id; public bool AlongX; public int At, From, To; }`. A free wall, in ticks.
  - `[Serializable] public struct WallPaint { public int X, Z; public bool AlongX; public WallKind Kind; }`. One tick-long segment from (X, Z), one tick along X or Z.
  - `[Serializable] public class LevelOpening { public int Id; public bool AlongX; public int At, From, To; public OpeningKind Kind; }`
  - `[Serializable] public class LevelItem { public int Id; public string CatalogId; public Vector2 Position; public float Yaw; public bool Mirror; public Vector3 Scale = Vector3.one; public bool FromState; public int RoomId = -1; }`
  - `[Serializable] public class LevelEnemy { public int Id; public EnemyKind Kind; public Vector2 Position; public float Yaw; public string Gun = "pistol"; public List<Vector2> Route = new(); }`
  - `[Serializable] public class LevelMarker { public int Id; public MarkerKind Kind; public Vector2 Position; public float Yaw; }`
  - `public sealed class LevelPlan : ScriptableObject`:
    - Public lists: `Rooms`, `Walls`, `Paints`, `Openings`, `Items`, `Enemies`, `Markers`.
    - `[SerializeField] private SceneAsset _scene`, with `public string ScenePath`.
    - `public string RootName`.
    - `public int Revision`, `public LevelGroups Dirty`.
    - `public int NextId()`.
    - `public void MarkChanged(LevelGroups groups)`: increments `Revision`, ORs `Dirty`, calls `EditorUtility.SetDirty(this)`.
    - `public const float Tick = 0.25f`.
  - `public readonly struct WallRun { public readonly bool AlongX; public readonly int At, From, To; public readonly WallKind Kind; public readonly bool OnVoid, FacesOutside; }`
  - `public enum SnapMode { Half, Quarter, Free }`
  - `public static class LevelGeometry` methods:
    - `float Snap(float metres, SnapMode mode)`
    - `int ToTicks(float metres)` (rounds)
    - `float ToMetres(int ticks)`
    - `HashSet<(int x, int z, bool alongX)> Segments(LevelPlan plan)`: every room outline segment and every free-wall segment, each once.
    - `List<WallRun> Runs(LevelPlan plan)`
    - `LevelRoom RoomAt(LevelPlan plan, Vector2 metres)`: null when outside every room.
    - `bool Overlaps(LevelPlan plan, RectInt rect, int ignoreRoomId, out LevelRoom other)`
    - `RectInt Bounds(LevelPlan plan)`: in ticks, covering rooms, free walls, items, enemies and markers.

Rules the runs follow, carried over from `PoliceStationBuilder.WallRuns`:

- A segment's kind is its paint, or Solid when unpainted.
- Consecutive segments on one line merge into a run when their kind, `OnVoid` and `FacesOutside` match.
- `OnVoid`: one side has no room.
- `FacesOutside`: a side has no room, or a room with `Outside = true`.
- Sides are sampled 0.3 m off the segment's middle.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Segments_TwoRoomsSharingAnEdge_ShareOneWall()
{   // A (0,0)-(8,8) and B (8,0)-(16,8) ticks: 32 + 32 outline segments, 8 of them shared.
    LevelPlan plan = Plan(Room(0, 0, 8, 8), Room(8, 0, 8, 8));
    Assert.AreEqual(56, LevelGeometry.Segments(plan).Count);
}
[Test] public void Runs_SplitWherePaintChangesKind()
{   // A room 16 x 8 ticks, its south wall painted glass from tick 4 to 8: solid, glass, solid on that line.
    LevelPlan plan = Plan(Room(0, 0, 16, 8));
    for (int x = 4; x < 8; x++) plan.Paints.Add(new WallPaint { X = x, Z = 0, AlongX = true, Kind = WallKind.Glass });
    var south = LevelGeometry.Runs(plan).Where(r => r.AlongX && r.At == 0).OrderBy(r => r.From).ToList();
    CollectionAssert.AreEqual(new[] { (0, 4, WallKind.Solid), (4, 8, WallKind.Glass), (8, 16, WallKind.Solid) },
        south.Select(r => (r.From, r.To, r.Kind)));
}
[Test] public void Runs_OuterWall_IsOnTheVoid_SharedWallIsNot()
{
    LevelPlan plan = Plan(Room(0, 0, 8, 8), Room(8, 0, 8, 8));
    var runs = LevelGeometry.Runs(plan);
    Assert.IsTrue(runs.Single(r => !r.AlongX && r.At == 0).OnVoid);
    Assert.IsFalse(runs.Single(r => !r.AlongX && r.At == 8).OnVoid);
}
[Test] public void RoomAt_FindsTheLShapedRoomInItsSecondRect()
{
    LevelRoom l = Room(0, 0, 8, 4); l.Rects.Add(new RectInt(0, 4, 4, 4));
    Assert.AreSame(l, LevelGeometry.RoomAt(Plan(l), new Vector2(0.5f, 1.5f)));
    Assert.IsNull(LevelGeometry.RoomAt(Plan(l), new Vector2(1.5f, 1.5f)));   // the notch
}
[Test] public void Overlaps_NamesTheRoomInTheWay_TouchingIsNotOverlapping()
{
    LevelPlan plan = Plan(Room(0, 0, 8, 8));
    Assert.IsTrue(LevelGeometry.Overlaps(plan, new RectInt(4, 4, 8, 8), -1, out LevelRoom other));
    Assert.AreSame(plan.Rooms[0], other);
    Assert.IsFalse(LevelGeometry.Overlaps(plan, new RectInt(8, 0, 8, 8), -1, out _));
}
[TestCase(1.37f, SnapMode.Half, 1.5f)] [TestCase(1.37f, SnapMode.Quarter, 1.25f)] [TestCase(1.37f, SnapMode.Free, 1.37f)]
public void Snap_RoundsToTheMode(float m, SnapMode mode, float expected) => Assert.AreEqual(expected, LevelGeometry.Snap(m, mode), 1e-4f);
```

`Plan(...)` and `Room(x, z, w, h)` are local test helpers. `Plan` uses `ScriptableObject.CreateInstance<LevelPlan>()` and is destroyed in `[TearDown]`.

- [ ] **Step 2: Run the tests and see them fail** (compile errors: the types don't exist).
- [ ] **Step 3: Write `LevelPlan.cs`, `LevelGeometry.cs` and `AssemblyInfo.cs`, and add the asmdef reference.** `Segments` walks each rect's perimeter tick by tick. Shared edges between rects of one room are interior and are skipped, which is how L shapes have no wall across them. `Runs` groups segments by line, sorts them and merges as the rules above say.
- [ ] **Step 4: Run the tests and see them pass.** Run `python tools/compile_check.py` (exit 0).
- [ ] **Step 5: Commit:** "Add the level plan and its wall geometry".

---

### Task 2: Undoable edits

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelEdits.cs`
- Test: `Assets/Tests/EditMode/LevelEditsTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces:
  - `public readonly struct LevelRef { public readonly LevelElement Kind; public readonly int Id; }`, with `public enum LevelElement { Room, Wall, Opening, Item, Enemy, Marker }`
  - `public sealed class LevelClipboard`: deep copies of the elements and the paints on copied rooms' outlines, relative to an anchor in ticks
  - `public static class LevelEdits`. Every method records Undo, calls `MarkChanged` with the groups it touched, and returns `bool` with an `out string why` when it can refuse:
    - `bool AddRoom(LevelPlan p, RectInt rect, string name, out LevelRoom room, out string why)`: refuses an overlap, naming the room.
    - `bool AddRect(LevelPlan p, LevelRoom room, RectInt rect, out string why)`
    - `bool CutRect(LevelPlan p, LevelRoom room, RectInt rect, out string why)`: splits the room's rects round the cut. It refuses to cut a room to nothing, saying to delete it instead.
    - `void PaintWall(LevelPlan p, bool alongX, int at, int from, int to, WallKind kind)`: paints only the segments that exist. Painting Solid removes the paint.
    - `bool AddWall(LevelPlan p, bool alongX, int at, int from, int to, out string why)`
    - `bool AddOpening(LevelPlan p, bool alongX, int at, int from, int to, OpeningKind kind, out LevelOpening opening, out string why)`. It refuses an opening narrower than 6 ticks (1.5 m, the grid's least doorway), one not wholly inside one run, and one on an Open run.
    - `LevelItem AddItem(LevelPlan p, string catalogId, Vector2 at, float yaw)`
    - `LevelEnemy AddEnemy(LevelPlan p, EnemyKind kind, Vector2 at, float yaw)`
    - `void SetMarker(LevelPlan p, MarkerKind kind, Vector2 at, float yaw)`: Start, Exit, LevelStart and Restart each have at most one.
    - `void Move(LevelPlan p, IReadOnlyList<LevelRef> sel, Vector2Int ticks, Vector2 metres)`. Rooms, walls and openings move by ticks. Items, enemies (with their routes) and markers move by metres. A moved room carries the paints and openings on its outline.
    - `void Turn(LevelPlan p, IReadOnlyList<LevelRef> sel)`: 90° clockwise seen from above, about the selection's bounds centre snapped to 2 ticks, so rects stay on ticks.
    - `void Mirror(LevelPlan p, IReadOnlyList<LevelRef> sel)`: across the line X = centre. Yaw becomes `-yaw`.
    - `bool Delete(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why)`. It refuses the Start marker. A deleted room leaves its contents where they are.
    - `LevelClipboard Copy(LevelPlan p, IReadOnlyList<LevelRef> sel)`
    - `List<LevelRef> Paste(LevelPlan p, LevelClipboard clip, Vector2Int atTicks, out string why)`: new ids. Room overlaps are refused whole, naming the room.
    - `List<LevelRef> Duplicate(LevelPlan p, IReadOnlyList<LevelRef> sel, out string why)`: pastes 2 ticks east and 2 ticks north.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void AddRoom_RaisesRevisionAndMarksShell_UndoTakesItBack()
{
    int before = plan.Revision;
    Assert.IsTrue(LevelEdits.AddRoom(plan, new RectInt(0, 0, 8, 8), "Lobby", out _, out _));
    Assert.AreEqual(before + 1, plan.Revision);
    Assert.IsTrue(plan.Dirty.HasFlag(LevelGroups.Shell));
    Undo.PerformUndo();
    Assert.AreEqual(0, plan.Rooms.Count);
}
[Test] public void AddOpening_NarrowerThanOneAndAHalfMetres_IsRefused()
{
    LevelEdits.AddRoom(plan, new RectInt(0, 0, 16, 16), "A", out _, out _);
    Assert.IsFalse(LevelEdits.AddOpening(plan, true, 0, 4, 9, OpeningKind.Doorway, out _, out string why));
    StringAssert.Contains("1.5 m", why);
}
[Test] public void Move_RoomCarriesItsPaintsAndOpenings()
{   // Room (0,0)-(16,16), south wall glass from 4 to 8, a doorway at 10-16; moved 4 ticks east.
    // Expect the paints at x 8..11 and the opening at 14..20.
}
[Test] public void Turn_RoomItemAndRoute_TurnAboutTheSnappedCentre()
{   // Room (0,0) 8 x 4 ticks: the centre is (4, 2), so it turns into (2,-2) 4 x 8. Item yaw 0 -> 90.
    // Enemy route point (1, 0.5) m -> turned about (1, 0.5) m.
}
[Test] public void Mirror_FlipsYawAndXAboutTheCentre() { /* item at x 0.5 in a selection 0..2 m -> x 1.5, yaw 30 -> -30 */ }
[Test] public void Delete_RoomLeavesItsItemsAndEnemies()
{
    // One room, an item and an enemy inside. Delete the room: 0 rooms, 1 item, 1 enemy.
}
[Test] public void Delete_StartMarker_IsRefused() { /* why contains "start" */ }
[Test] public void Duplicate_GivesNewIdsTwoTicksOver_AndRefusesOverlap()
{   // A room duplicated next to nothing: new id, rect shifted (2, 2).
    // But (2, 2) overlaps the original, so expect a refusal naming it.
    // Duplicate an item instead: new id, position +0.5 m on X and Z.
}
```

Fill the bodies with the values in the comments. Each test builds its plan in `[SetUp]` and clears Undo in `[TearDown]` (`Undo.ClearAll()`).

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Write `LevelEdits.cs`.** Each method is one `Undo.RecordObject(p, "<verb> <what>")` then the change, so one Ctrl+Z undoes one edit.
- [ ] **Step 4: Run the tests and see them pass.** The compile check passes.
- [ ] **Step 5: Commit:** "Add undoable level plan edits".

---

### Task 3: The catalog and its prefabs

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelCatalog.cs`, `Assets/Scripts/Editor/PoliceStationBuilder.Catalog.cs`
- Modify: `Assets/Scripts/Editor/PoliceStationBuilder.cs`:
  - `ToonMaterial(string name, Color color, string folder = null)` updates in place.
  - `GlassMaterial` updates in place.
  - `MarkFixtures` adds `Fixture` without Undo.
- Test: `Assets/Tests/EditMode/LevelCatalogTests.cs`

**Interfaces:**
- Produces:
  - `[Serializable] public class CatalogEntry { public string Id, Name, Category; public GameObject Prefab; public float YawOffset; }`
  - `public sealed class LevelCatalog : ScriptableObject { public List<CatalogEntry> Entries; public CatalogEntry Find(string id); }`
  - `public enum ItemHeft { Fixed, Loose, Decor }`
  - `public static (ItemHeft heft, string weight) Describe(GameObject prefab)`:
    - Decor: no collider.
    - Loose: has a Rigidbody, and its `Weight` class name goes in `weight`.
    - Fixed: otherwise.
  - `public static Bounds Footprint(GameObject prefab)`: renderer bounds in prefab space, cached per prefab.
  - Assets:
    - `Assets/Prefabs/Level/LevelCatalog.asset`
    - prefabs in `Assets/Prefabs/Level/`
    - their materials in `Assets/Prefabs/Level/Materials/`
  - Menu: `Tools/Ruby/Level Editor/Make Catalog Prefabs`

The entry ids are `plan.json`'s kinds, so the import maps one to one:

| Id | Name | Category | Prefab | Made by |
| --- | --- | --- | --- | --- |
| crate_t, crate_s, crate, crate_l, crate_h, crate_i | the `Crates` labels | Crates | the existing crate prefabs | none (existing) |
| table | Table | Furniture | `Table.prefab`, `YawOffset` 90 | none (existing) |
| desk | Desk | Furniture | Desk.prefab, `YawOffset` 90 | a Table instance, `SetWeight(Heft.Large)` |
| chair | Chair | Furniture | Chair.prefab | `Model(Stool, …, Long.Any, 0, heft: Heft.Tiny)` |
| bench | Lobby Bench | Furniture | Lobby Bench.prefab | `Model(Bench, …, Long.X, 2.4f, heft: Heft.Medium)`, `LobbyBench` material |
| counter | Front Counter | Fixtures | Front Counter.prefab | `Block` 6 × 0.8 × 1.1, `LobbyCounter` material, `Fixture` |
| turnstile | Turnstile | Fixtures | Turnstile.prefab | `Block` 0.4 × 1.2 × 1, `StationSteel`, `Fixture` |
| vending | Vending Machine | Fixtures | Vending Machine.prefab | `Block` 1 × 0.8 × 2, `StationSteel`, `Fixture` |
| eblocker | E-Blocker Cabinet | Fixtures | E-Blocker Cabinet.prefab | `Block` 1 × 0.4 × 2, `StationSteel`, `Fixture` |
| scanner | Scanner Arch | Fixtures | Scanner Arch.prefab | the `ScannerArch` build at 1.2 × 0.6 m |
| pillar | Pillar | Fixtures | Pillar.prefab | the `Pillar` build, `StationWall` |
| kiosk | Kiosk | Fixtures | Kiosk.prefab | `Model(Terminal, …, solid: true)`, `Fixture` |
| photowall | Photo Wall | Decor | Photo Wall.prefab | `Block` 3 × 0.2 × 1.2 lifted 1.2 m, collider removed |
| planter, cooler, extinguisher | Planter, Water Cooler, Fire Extinguisher | Loose | their own prefabs | `LooseBox` with the sizes, hefts and colours in `PlanProps` |

The kiosk's display name drops "Parabellum": stand-ins carry no names or insignias.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Describe_BoxWithoutCollider_IsDecor()       { /* in-memory GO: MeshRenderer, no Collider -> Decor */ }
[Test] public void Describe_BoxWithRigidbody_IsLoose()         { /* Collider + Rigidbody -> Loose */ }
[Test] public void Describe_BoxWithColliderOnly_IsFixed()      { /* Collider only -> Fixed */ }
[Test] public void Find_UnknownId_ReturnsNull()                { /* catalog with "crate" -> Find("sofa") == null */ }
```

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Write `LevelCatalog.cs`.**
- [ ] **Step 4: Write the menu.** It sets `_layout` (Title "Make Catalog Prefabs", Scale 1, AssetFolder unused) and loads the builder's prefabs. Each row of the table is built into a temporary scene object, saved with `PrefabUtility.SaveAsPrefabAsset` (overwriting keeps the GUID), and destroyed. Then the catalog asset is created or updated.
  - **Missing source:** a missing model or material is an error naming it, and that entry is left out of the catalog.
  - **ToonMaterial in place:** when `{folder}/{name}.mat` exists, load it, then set its shader, `_BaseColor` and `_ShadeColor`. Otherwise create it.
- [ ] **Step 5: Run the tests (pass) and the compile check.**
- [ ] **Step 6: Run the menu in the live Editor** (`isPlaying` false first) through `unity command`. Expect 14 new prefabs and a catalog of 21 entries. Expect the log to name nothing missing.
- [ ] **Step 7: Commit:** "Turn the plan's prop kinds into catalog prefabs", with the prefabs, materials, catalog and `.meta` files.

---

### Task 4: Rebuild

**Files:**
- Create:
  - `Assets/Scripts/LevelRoot.cs`
  - `Assets/Scripts/Editor/PoliceStationBuilder.Level.cs`
  - `Assets/Scripts/Editor/Level/LevelRebuild.cs`
  - `Assets/Scripts/Editor/Level/LevelHeaderNote.cs`
- Modify:
  - `PoliceStationBuilder.cs`: `BuildFloor(Transform, Material, Rect)`, `SizeGrid(PathGrid, Rect)`, `GlassWall(..., bool seeThrough = true)` (in `.TestPrecinct.cs`)
  - `.Look.cs`: `DressSurfaces`
- Test: `Assets/Tests/EditMode/LevelBuildTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 3.
- Produces:
  - `public sealed class LevelRoot : MonoBehaviour { [SerializeField] private int _builtRevision; public int BuiltRevision => _builtRevision; }`. The editor writes the field through `SerializedObject`.
  - `public enum Severity { Error, Warning, Note }`
  - `public readonly struct LevelProblem { public readonly Severity Severity; public readonly string Message; public readonly Vector3 Where; }`
  - `internal static List<LevelProblem> BuildLevel(LevelPlan plan, LevelCatalog catalog, Transform root, LevelGroups groups)`, in `PoliceStationBuilder`. It replaces only the root's children named `Shell`, `Items`, `Enemies` and `Markers` that `groups` covers, and returns what it couldn't build.
  - `public static class LevelRebuild`:
    - `LevelPlan PlanForActiveScene(out string why)`
    - `LevelCatalog Catalog(out string why)`
    - `bool Rebuild(LevelPlan plan, LevelGroups groups, out string why)`: the active scene's plan, root, dialogs and hooks
    - `internal static List<LevelProblem> RebuildInto(LevelPlan plan, LevelCatalog catalog, LevelRoot root, PathGrid grid, LevelGroups groups)`: steps 3 to 6 below, with no dialogs. The tests use it.
    - `internal static bool SyncToPlan(LevelPlan plan, LevelCatalog catalog, LevelRoot root, PathGrid grid)`: rebuilds All when `plan.Revision != root.BuiltRevision`, and returns whether it did
    - `internal static void OnSceneSaving(Scene scene, string path)`
    - `event Action<LevelPlan> Rebuilt`
    - `IReadOnlyList<LevelProblem> LastBuildProblems`

**What `BuildLevel` makes**, all in world metres. It sets `_layout` for the call (Title "Level Editor", Scale 1,
AssetFolder the plan's folder, so `WindowGlass.mat` stays with the level) and loads the builder's prefabs. A missing one
is an Error, and that group isn't built. The builder's cached materials (`_glass`, `_planMaterials`) are cleared when the
folder differs from the last call's, or one level would wear another's.

- **Shell:**
  - `BuildFloor` over `Bounds(plan)` plus the 4 m margin it already adds.
  - The "Floor Plan" `Room` over the bounds, with one `AddRoom` per plan room, passing all of its rects in metres, so an L-shaped room stays one room.
  - **Each run, by kind:**
    - Solid: `Wall`, in "Outer Walls" when `FacesOutside`, else "Walls".
    - Glass: `GlassWall`.
    - Frosted: `GlassWall(..., seeThrough: false)`.
    - Bars: `BarsWall`.
    - Half: `Block`, 0.2 m thick and 1.1 m high, then `Fixture`.
    - Open: `StreetEdge` when `OnVoid`, otherwise nothing.
  - Gaps come from the run's non-locked openings.
  - Pavement goes under `Outside` rooms, as `PlanPaving` does.
  - `DressSurfaces` finishes the Shell.
- **Items:**
  - `PrefabUtility.InstantiatePrefab(entry.Prefab)`, placed by renderer bounds as `Prop` does.
  - Yaw is `item.Yaw + entry.YawOffset`. Scale is `item.Scale`. A mirror is `Scale.x * -1`.
  - Named `{entry.Name} {n}`.
  - An unknown id or a missing prefab is an Error naming the id and the place.
- **Enemies:**
  - Each comes from `Officer(...)` with the route, at the height that puts the officer prefab's `CapsuleCollider` bottom 0.01 m above y 0.
  - Named `{room} Officer {n}`, as `PlanOfficers` names them.
  - A Rusher is a Note ("there are no rushers yet: built as an officer"). A gun other than "pistol" is a Note too.
- **Markers:** the exit plate, as `ExitMarker` makes it. LevelStart and Restart are flat plates labelled "not wired yet", each with a Note.

**What `Rebuild` does, in order:**

1. **Refuse when it must.** It refuses while `EditorApplication.isPlayingOrWillChangePlaymode` or `isCompiling`, with a warning.
2. **Find the root.** It finds the scene's `LevelRoot`.
   - **With none,** it looks for a root object named `plan.RootName` and a scene root named "Enemies" holding `EnemyController`s, which is what the old builder made. If either exists, a dialog names both with their child counts and asks before removing them. The `PathGrid` is moved out of the old root first. Cancel builds nothing.
   - **With nothing at all,** it makes a new root carrying `LevelRoot`.
3. **Build** through `BuildLevel`.
4. **Lock what it made.** Every new GameObject gets `HideFlags.NotEditable`.
5. **Move the scene's pieces.**
   - Ruby's `PlayerController` root goes to the Start marker, keeping her Y. A deliberate teleport sets both the Transform and the Rigidbody.
   - `SizeGrid` sizes the `PathGrid` to the bounds plus 2 m on every side.
6. **Finish up.**
   - Write `_builtRevision`, clear `plan.Dirty`, and mark the scene dirty.
   - Log a warning when a rebuild takes over 500 ms, giving the time and the groups.
7. **Hooks:**
   - `Undo.undoRedoPerformed` and opening the tool both call `SyncToPlan` for the active scene's plan. `BuiltRevision` is
     saved in the scene, so this holds across a domain reload too.
   - `EditorSceneManager.sceneSaving` calls `AssetDatabase.SaveAssetIfDirty(plan)`.

**`PlanForActiveScene`:**

- No plan for the scene: null, with why "no level plan names <scene>".
- Two plans: null, naming both.

**`LevelHeaderNote`:** hooks `Editor.finishedDefaultHeaderGUI`. On any GameObject under a `LevelRoot` it shows the HelpBox "Made by the level plan <name>. Edit it with the Level tool: this object is rebuilt from the plan."

- [ ] **Step 1: Write the failing tests.** Each builds into a root it makes in the runner's scene and destroys after. The catalog is in-memory, holding the real `Crate_Medium.prefab`.

```csharp
[Test] public void Build_RoomsNestUnderTheFloorPlan()          { /* 2 rooms -> Floor Plan Room with 2 child Rooms, rects in metres */ }
[Test] public void Build_LShapedRoom_IsOneRoomWithBothRects()  { /* 1 room of 2 rects -> 1 Room, _rects size 2, no wall on the line between them */ }
[Test] public void Build_GlassIsSeeThrough_FrostedIsNot()       { /* paint one wall Glass, another Frosted; count SeeThrough == glass pieces */ }
[Test] public void Build_DoorwayLeavesAGap()                    { /* doorway 8 ticks on the south wall; Physics.SyncTransforms; OverlapBox at its centre hits no wall */ }
[Test] public void Build_OpenWallOnTheVoid_GetsAnUnseenEdge()   { /* paint an outer wall Open -> one BoxCollider without renderer on that line */ }
[Test] public void Build_ItemsOnly_LeavesTheShellAlone()        { /* instance id of Shell before == after BuildLevel(..., Items) */ }
[Test] public void Build_UnknownCatalogId_IsAnErrorNamingIt()   { /* item "sofa" at (3,4) -> problem Error containing "sofa" and "(3, 4)" */ }
[Test] public void Build_EnemyStandsOnTheFloor()                { /* capsule bounds.min.y within 0.02 of 0.01 */ }
[Test] public void Rebuild_LocksWhatItMade()                    { /* every GO under the root has NotEditable */ }
[Test] public void Rebuild_GrowsTheGridToANewFarItem()          { /* item at (60, 0) m -> grid _size.x >= 60 + 4 */ }
[Test] public void SyncToPlan_AfterUndo_RebuildsToMatch()       { /* add room, RebuildInto, Undo.PerformUndo, SyncToPlan -> true, no Room left */ }
[Test] public void SyncToPlan_SameRevision_DoesNothing()       { /* RebuildInto, SyncToPlan -> false */ }
[Test] public void OnSceneSaving_SavesTheDirtyPlan()            { /* a temp plan asset "Assets/__LevelEditorTest.asset" naming the active scene, deleted in TearDown; SetDirty, OnSceneSaving -> IsDirty false */ }
[Test] public void PlanForActiveScene_TwoPlansNamingIt_NamesBoth() { /* two in-memory plans, same ScenePath -> null, why contains both names */ }
```

The tests call the `internal` seams, passing the plan, root and grid in, so they never touch the real scene's root.

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Make the builder changes listed under File Structure,** then write `BuildLevel`, `LevelRoot`, `LevelRebuild` and `LevelHeaderNote`.
- [ ] **Step 4: Run the tests and see them pass.** The compile check passes.
- [ ] **Step 5: Commit:** "Rebuild a level from its plan, one group at a time".

---

### Task 5: Import Precinct Floor 1

**Files:**
- Create: `Assets/Scripts/Editor/PoliceStationBuilder.Import.cs`
- Modify: `.FromPlan.cs` (JSON classes `internal`; `BuildPrecinctFloor1` refuses when a `LevelPlan` names `PrecinctFloor1.unity`, saying to use the level editor)
- Test: `Assets/Tests/EditMode/LevelImportTests.cs`

**Interfaces:**
- Consumes: Tasks 1, 3 and 4.
- Produces:
  - `internal static LevelPlan ImportPlanJson(string json, LevelCatalog catalog, List<string> warnings)`: in-memory, not saved.
  - Menu: `Tools/Ruby/Level Editor/Import Precinct Floor 1 Plan`. It saves `Assets/Scenes/PrecinctFloor1/PrecinctFloor1 Plan.asset` naming `Assets/Scenes/PrecinctFloor1.unity`, with `RootName` "Precinct Floor 1". It refuses when that asset exists.

**Mapping:** world = (plan − the plan's own origin, as `BuildFromPlan` computes it) × scale.

- **Rooms:** each becomes one rect in ticks, with `Outside` = (`zone == "outside"`).
- **Walls:** the old `WallRuns()` runs, computed with `_plan` set, become paints for every non-solid run, segment by segment.
- **Doors:** each becomes an opening. Width 4 m or more is a DoubleDoor, a locked door is Locked, and the rest are Doorways.
- **Props:**
  - Catalog kinds become items. The fixture kinds (counter, turnstile, vending, eblocker, scanner) get `Scale = (scale, 1, scale)`, as `Block` scaled them.
  - officer and rusher become enemies, with `gun` copied.
  - ruby becomes Start, and exit becomes Exit.
  - rector is warned and left out, with the old builder's message.
  - Unknown kinds are warned and left out.
- **Off-tick coordinates:** a room coordinate that doesn't land on a tick is rounded, with a warning naming it.
- **Reporting:** every warning goes to one `Debug.LogWarning` listing them all.

- [ ] **Step 1: Write the failing tests.** Use a 25-line JSON string with scale 1.5:
  - two rooms with a shared glass side
  - one 2-unit door
  - an officer, a rusher (gun "shotgun"), a rector, a ruby, an exit and a counter

```csharp
[Test] public void Import_RoomsScaleAndShiftToTicks()       { /* plan x 4..10 with origin 4 -> ticks 0..36 (0..9 m) */ }
[Test] public void Import_SharedGlassSide_BecomesGlassPaints() { /* paints on the shared line, all Glass, count = shared length in ticks */ }
[Test] public void Import_DoorBecomesAnOpeningOfTheScaledWidth() { /* 2 plan units -> 3 m -> 12 ticks, Doorway */ }
[Test] public void Import_RusherKeptAsRusher_RectorWarned()  { /* Enemies: Officer + Rusher(gun shotgun); warnings contain "Rector" */ }
[Test] public void Import_CounterScaledLikeTheOldBlock()     { /* item counter Scale == (1.5, 1, 1.5) */ }
[Test] public void Import_OffTickCoordinate_IsRoundedAndWarned() { /* room x2 = 4.1 -> warning naming 4.1 */ }
```

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Write `ImportPlanJson` and the menu,** and add the refusal in `BuildPrecinctFloor1`.
- [ ] **Step 4: Run the tests and see them pass.** The compile check passes.
- [ ] **Step 5: Import and rebuild in the live Editor** (`isPlaying` false first):
  1. Open `PrecinctFloor1.unity`, run the import, then `LevelRebuild.Rebuild(plan, LevelGroups.All, out _)`.
  2. The adoption dialog names "Precinct Floor 1" and "Enemies". Accept it.
  3. Expect:
     - 23 rooms under the Floor Plan
     - 21 enemies, with 4 rusher Notes
     - the rector warning
     - a rebuild time logged under 500 ms
  4. Take a top-down screenshot and compare it by eye with `Logs/PrecinctFloor1-overview.png`.
  5. Then time a move of one item, which rebuilds Items only.
- [ ] **Step 6: Commit:** "Import Precinct Floor 1's plan into the level editor", with the plan asset and the rebuilt scene. That scene is a generated rebuild, not a hand edit.

---

### Task 6: The problems list

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelProblems.cs`
- Modify: `Assets/Scripts/Pathing/AssemblyInfo.cs` (add `[assembly: InternalsVisibleTo("Ruby.Game.Editor")]`)
- Test: `Assets/Tests/EditMode/LevelProblemsTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 4.
- Produces:
  - `public static List<LevelProblem> LevelProblems.Check(LevelPlan plan, Transform root, PathGrid grid)`. It includes `LevelRebuild.LastBuildProblems`.
  - `public static IReadOnlyList<LevelProblem> LevelProblems.Current`
  - `public static event Action Changed`
  - The refresh runs 0.5 s after the last rebuild, through `EditorApplication.update`, because the bake costs more than an edit should.

**Checks.** Each message names the thing and its place in metres.

| Check | Severity |
| --- | --- |
| No Exit marker ("reachability not checked") | Warning |
| Start can't reach Exit: `grid.Bake()` in edit mode, then `grid.Reaches(start, exit, PropRule.Forceful)` | Error |
| An opening not wholly on one non-open run | Error |
| An opening split by a crossing wall (as `CheckDoorways`) | Error |
| Anything with a collider under Items standing in an opening's 1 m deep clear box (as `CheckDoorwaysClear`) | Warning |
| An enemy's capsule overlapping something solid (as `CheckPostsClear`) | Warning |
| An enemy or an item outside every room (an item on a wall's own line counts as inside) | Warning |
| An enemy on unwalkable ground (after the bake, `IsWalkable` at the post, Careful) | Error |
| Paints or openings on no segment | Warning |
| Rooms overlapping (only an import can make this) | Error |
| LevelStart and Restart markers ("not wired yet") | Note |

Loose props aren't on the grid in edit mode, because they register at `Start` in play. The reach check therefore treats them as open, which matches Forceful's shove for light props. Say so in a comment.

- [ ] **Step 1: Write the failing tests** with small built plans (Task 4's `RebuildInto`) on a `PathGrid` the test makes, as `TestFloor` does:

```csharp
[Test] public void Check_ExitBehindAWallWithNoDoor_IsAnError()     { /* two rooms, start in A, exit in B, no opening -> Error */ }
[Test] public void Check_ExitThroughADoorway_IsReachable()         { /* add a doorway -> no reach Error */ }
[Test] public void Check_CrateInADoorway_IsAWarning()              { /* crate centred in the doorway -> Warning naming it */ }
[Test] public void Check_EnemyOutsideEveryRoom_IsAWarning()        { }
[Test] public void Check_NotWiredMarkers_AreNotes()                { }
[Test] public void Check_PaintOnNoWall_IsAWarning()                { }
```

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Write `LevelProblems.cs`,** porting the three old checks onto `WallRun` and `LevelOpening`, and add the `InternalsVisibleTo`.
- [ ] **Step 4: Run the tests and see them pass.** The compile check passes.
- [ ] **Step 5: Commit:** "Check a level for problems as it is edited".

---

### Task 7: The Level tool: view, drawing, selection

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelTool.cs`, `Assets/Scripts/Editor/Level/LevelOverlays.cs`
- Modify: `LevelGeometry.cs` (picking)
- Test: `Assets/Tests/EditMode/LevelPickTests.cs`

**Interfaces:**
- Consumes: Tasks 1, 2, 4 and 6.
- Produces:
  - `[EditorTool("Level Editor")] public sealed class LevelTool : EditorTool`, a global tool
  - `public enum LevelMode { Select, Room, Wall, Opening, Item, Enemy, Marker }`
  - `public static LevelMode Mode`, `public static List<LevelRef> Selection`
  - `LevelGeometry.Pick(LevelPlan p, LevelCatalog c, Vector2 at, float tolerance, out LevelRef hit)`. Priority: markers, enemies, items (footprint), openings, walls, rooms.
  - `LevelGeometry.BoxSelect(LevelPlan p, LevelCatalog c, Rect area)`: elements whose anchor lies inside. A room's anchor is its first rect's centre.
  - The overlays, both `IMGUIOverlay`:
    - **"Level"** (id `ruby-level`): mode buttons, the mode's palette, the selected element's fields with Undo, and Play.
    - **"Level Problems"** (id `ruby-level-problems`): a count by severity and the list. Clicking an entry frames the Scene view on its place and selects the element there.

**On activation:**

- The tool finds `PlanForActiveScene`. With none, it shows its `why` in the overlay and edits nothing.
- It stores the Scene view's camera state and locks the view top-down: `orthographic = true`, rotation `Euler(90, 0, 0)`, `isRotationLocked = true`. Deactivating restores it.
- The tool registers its own `IShortcutContext` with `ShortcutManager.RegisterContext` on activation and unregisters it on
  deactivation, as Unity's terrain tools do. Its `active` is true while this tool is the active one. The key table's keys
  are `[Shortcut]` methods in that context, so R and F act here and don't switch Unity's tools.

**Keys:**

| Key | Does |
| --- | --- |
| 1 to 7 | modes, in `LevelMode` order |
| Click / Shift+click / drag on empty floor | select / add to selection / box select |
| Drag a selected element | move, snapped |
| Ctrl held | 0.25 m snap |
| Ctrl+Shift held | free (items, enemies, markers only) |
| R / F | turn 90° / mirror the selection, or the ghost while placing |
| Ctrl+C, Ctrl+V, Ctrl+D | copy, paste at the cursor, duplicate |
| Delete / Backspace | delete |
| Esc | cancel the drag, then clear the selection |
| P | Play from the cursor (Task 9) |

**Drawing (Handles, in `OnToolGUI`):**

- room outlines and names
- wall runs as thin lines: Glass cyan, Frosted grey-blue, Bars steel, Half tan, Open dashed. Solid isn't drawn, because the wall itself shows.
- openings as green brackets
- item footprints
- enemies as blue discs with a facing tick and their route polyline
- markers: Start a hollow red ring, Exit green, LevelStart white, Restart grey
- the selection in yellow

**When it rebuilds:** after each edit the tool calls `LevelRebuild.Rebuild(plan, plan.Dirty, out why)`. During a drag only
the drawn outline moves. The edit and its rebuild happen once, on mouse up, so a drag is one undo step.

A refused edit's `why` shows as a Scene view notification (`SceneView.ShowNotification`) and is logged.

`HandleUtility.AddDefaultControl` keeps Unity's own picking from stealing clicks while the tool is active.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Pick_EnemyOnARoomFloor_PicksTheEnemy() { }
[Test] public void Pick_NearAWallLine_PicksTheWallNotTheRoom() { /* within tolerance 0.2 m */ }
[Test] public void BoxSelect_TakesRoomsByCentreAndItemsByPosition() { }
```

- [ ] **Step 2: Run the tests and see them fail.**
- [ ] **Step 3: Write the picking, the tool, the select mode and the two overlays.**
- [ ] **Step 4: Run the tests and see them pass.** The compile check passes.
- [ ] **Step 5: Verify by hand in the live Editor,** on the imported Precinct Floor 1:
  - The tool locks the view.
  - Clicking selects, and a box selects several.
  - Moving the reception counter rebuilds only Items.
  - Ctrl+Z puts it back and the scene follows.
  - R turns it and F mirrors it without switching Unity's tool.
  - Copy and paste work.
  - Deleting the start marker shows the refusal.
  - The problems overlay lists the 4 rusher Notes.

  Report what was seen.
- [ ] **Step 6: Commit:** "Add the Level tool's view, drawing and selection".

---

### Task 8: Drawing modes

**Files:**
- Modify: `LevelTool.cs`, `LevelOverlays.cs`

**Interfaces:**
- Consumes: Task 2's edits and Task 3's catalog.

| Mode | Drag or click | Palette |
| --- | --- | --- |
| Room | Drag a rectangle on empty floor: a new room named "Room n". Shift-drag inside a selected room adds a rect; Alt-drag cuts one. | none |
| Wall | Drag along a wall: paint the palette's kind over the segments crossed. Drag on open floor: a free wall. | the six `WallKind`s |
| Opening | Click a wall: an opening of the kind's default width (Doorway 2 m, DoubleDoor 4 m, Locked 2 m), centred on the click. Drag along a wall to size it. | the three `OpeningKind`s |
| Item | A ghost of the entry's footprint follows the cursor (R/F apply). Click to place. | the catalog by category, with a text filter, each with `Describe`'s heft in its tooltip |
| Enemy | Click to place, then drag to face. With an enemy selected, Shift+click adds route points and Backspace removes the last. | the two `EnemyKind`s, and the gun ("pistol", the only gun in the game) |
| Marker | Click to place the palette's kind, replacing that kind's marker (Start is moved, never removed). | the four `MarkerKind`s |

Snapping in every mode follows the key table in Task 7. Rooms, walls and openings use `LevelGeometry.ToTicks` on the snapped metres.

- [ ] **Step 1: Write each mode.** Every change goes through `LevelEdits`, so Undo and the refusals come with it.
- [ ] **Step 2: Run the compile check, and run all EditMode tests (pass).**
- [ ] **Step 3: Verify by hand in the live Editor,** in a scratch copy of the level (Task 9's New Level, or a duplicate of the plan asset naming a scratch scene):
  - Draw an L-shaped room.
  - Paint glass and frosted, and confirm in Play that enemies see through one and not the other.
  - Add a doorway and a 1 m doorway (refused).
  - Place a crate, a counter and a desk.
  - Place an enemy with a 3-point route.
  - Set the exit.
  - Undo each step.

  Report what was seen.
- [ ] **Step 4: Commit:** "Add the Level tool's drawing modes".

---

### Task 9: Play, New Level, docs

**Files:**
- Create: `Assets/Scripts/Editor/Level/LevelPlay.cs`, `docs/architecture/level-editor.md`
- Modify:
  - `PoliceStationBuilder.cs`: extract `StripTemplateLevel(Scene scene, out Transform ruby, out PathGrid grid)` from `BuildScene` unchanged in behaviour.
  - `CLAUDE.md`: the Assemblies rows for Ruby.Game (`LevelRoot`) and Ruby.Game.Editor ("the level editor"), and a topic-table row for `level-editor.md`.
  - `docs/architecture/pathing.md`: the edit-mode bake through `InternalsVisibleTo("Ruby.Game.Editor")`.
  - `docs/architecture/project-history.md`: a level editor stage 1 entry.
  - The spec's status line: "stage 1 built".

**Interfaces:**
- `LevelPlay.Play()`: refuses while compiling, then enters Play.
- `LevelPlay.PlayFrom(Vector3 point)`:
  - It stores the point in `SessionState` and enters Play.
  - On `EnteredPlayMode` it moves Ruby's root there (Transform and Rigidbody) and clears the state.
  - A move over 5 m makes `CameraFocus` snap (its `TeleportDistance`), so the camera doesn't sweep across the level.
- Menu `Tools/Ruby/Level Editor/New Level…`:
  1. `SaveFilePanelInProject` in `Assets/Scenes`.
  2. Copy the template (`StartFromTemplate` with `_layout` set), open it, call `StripTemplateLevel`, then `BaseLight()`.
  3. Create `Assets/Scenes/<Name>/<Name> Plan.asset`: one 10 m room "Room" with the Start at its centre.
  4. Rebuild, save the scene, and call `AddToBuildSettings`.

`level-editor.md` covers:

- the plan and its units
- the groups and why rebuilds are per group
- the lock
- the root adoption
- the problems list and the bake
- the keys
- what stage 1 leaves for stages 2 to 4

- [ ] **Step 1: Write `LevelPlay.cs` and the New Level menu,** and extract `StripTemplateLevel`.
- [ ] **Step 2: Run the compile check, and run all EditMode tests (pass).**
- [ ] **Step 3: Verify in the live Editor:**
  - Play from the lobby with P: Ruby starts there and the camera starts on her.
  - Leaving Play puts her back at the Start.
  - New Level makes a scene that opens with one room and plays.

  Report it.
- [ ] **Step 4: Write the docs and the CLAUDE.md rows.**
- [ ] **Step 5: Commit:** "Play a level from anywhere, start new ones, and document the editor".
