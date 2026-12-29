# Level Editor, Stage 3 (Pieces) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a level from big pieces: stamp a room, an AI pattern or a piece of damage with one click, and save any selection as a piece of your own.

**Architecture:** A piece is a `LevelPiece` asset holding a `LevelClipboard`, the class copy and paste already use, so stamping is a paste. The clipboard becomes serializable and learns to turn and mirror. A ninth tool mode draws the piece under the cursor and pastes it. Shattered glass, caved-in walls and blast holes join the plan's kinds and the builder. The shipped pieces are assets made with the editor's own edits. No code in the repo lays one out.

**Tech Stack:** Unity 6000.5.10f1 editor scripting (EditorTool, IMGUI overlays, Handles), C# 9, NUnit EditMode tests.

**Spec:** [docs/superpowers/specs/2026-12-26-level-editor-design.md](../specs/2026-12-26-level-editor-design.md): *Walls*, *Openings*, *Pieces*, *Stand-in art*, *Tools*.

## Global Constraints

- **"Stamps are copies, not links."** Editing a piece later changes nothing already stamped.
- **"Generic levels"** is an anti-goal: no layout is made by rules. Every shipped piece is laid out by hand from the tables below, and no two rooms share a dressing.
- **No silent fallbacks.** A stamp happens whole or is refused with a reason, before the click where possible. Anything a piece can't bring is named.
- **"A slow editor"** is an anti-goal: a stamp shows in under 0.5 s on a Precinct Floor 1-sized level. The ghost never rebuilds the scene.
- **Stand-ins:** primitives with `Ruby/Toon` materials, prefabs under `Assets/Prefabs/StandIns/`, "one simple collider on its root, or none if it is decor". "Blank plates go where signs, insignias or logos would be."
- **Colours:** no red on the floor; glass has no highlights; flat floor items stay under 1 cm.
- **Enum values are appended,** never inserted: plans store them as numbers.
- **Conventions:** no namespaces; editor code in `Assets/Scripts/Editor/Level/` and the `PoliceStationBuilder` partials; comments say why; enemies are "they", Ruby is "she".
- **The user's own work:** their Editor is open on `CODENAME-Ruby-LevelEditor`, with uncommitted changes to `PrecinctFloor1 Plan.asset`, `PrecinctFloor1Level.unity`, `Scanner Arch.prefab`, `Packages/manifest.json` and `Packages/packages-lock.json`. Never save or reopen their scene, never commit or overwrite those files, and touch none of them in a commit here.
  - Build and test in `CODENAME-Ruby-LevelEditor-Check`. Bring commits over with `git merge --ff-only` once their Editor isn't playing.
  - Before driving the `-Check` Editor, check that it isn't focused and holds no changes: the user has mistaken it for theirs. Close it when each task is done.
- **Checks:**
  - Compile: `python tools/compile_check.py`, exit 0.
  - Tests: `"E:/Unity/6000.5.10f1/Editor/Unity.exe" -runTests -batchmode -projectPath E:/Unity/Projects/CODENAME-Ruby-LevelEditor-Check -testPlatform EditMode -testFilter <class> -testResults <file>`. The whole suite (600 today) runs once at the end of each task. A test must not create scenes.
- **Commits:** imperative subject, prose body, ending `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`, with every new file's `.meta`. No push, merge to another branch or PR.

## Review Focus

1. **A turned or mirrored piece:** its doors, wall kinds, item facings and patrol routes turn with it. Four turns, or two mirrors, give back the original. Test in Task 1.
2. **A stamp over something already there:** a room or a door in the way refuses the whole stamp, and the ghost shows it before the click. Tests in Tasks 1 and 2.
3. **Undo after a stamp:** one step takes away everything, and gives back the wall kinds the stamp painted over. Test in Task 1.
4. **Saving under a name that is taken, or an unusable one:** nothing is replaced without a yes, and the reason is shown. Test in Task 1.
5. **A piece naming a catalog entry that has been removed:** the ghost still draws, the stamp goes in, and the problems list names the entry. Test in Task 2.

---

## How it works for the user

- **Stamp** is the ninth mode (key 9). The Level panel lists pieces under Rooms, AI patterns, Damage and Yours. Each has a small plan drawn from its own data, so it can't go out of date.
- **A ghost follows the cursor** on the half metre. R turns it, F mirrors it, a click places it, and the mode stays on for the next one. The new stamp is left selected, so switching to Select moves it at once.
- **A ghost that won't fit** is drawn in the refused colour, with the reason beside it.
- **Blast hole and caved-in stretch are wall pieces.** Near a wall their ghost snaps onto it and turns along it. They change that wall, and leave its kind alone where the piece doesn't set one.
- **Save as piece** sits beside Delete in the panel: type a name, press it, and it appears under Yours.
- **To change a piece,** shipped or your own, stamp it, edit it, and save it under the same name.
- **A room name that is taken gets a number** ("Lockers 2").

## File Structure

| File | Responsibility |
| --- | --- |
| Create `Level/LevelPiece.cs` | the asset: a category and a clipboard |
| Create `Level/LevelPieces.cs` | finding, saving and checking pieces |
| Create `Level/LevelStamping.cs` | the Stamp mode: chosen piece, turns, snap, ghost, click, thumbnails |
| Create `PoliceStationBuilder.Damage.cs` | shattered glass, caved-in walls, blast-hole edges |
| Create `PoliceStationBuilder.StandIns.cs` | the stand-in recipes and their box-built helper |
| Create `Assets/Prefabs/StandIns/*.prefab` | the stand-ins |
| Create `Assets/Prefabs/Level/Pieces/<category>/*.asset` | the shipped pieces |
| Modify `Level/LevelPlan.cs` | new wall and opening kinds |
| Modify `Level/LevelEdits.cs` | serializable clipboard, turn and mirror, `Fits`, room names |
| Modify `Level/LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs`, `LevelOverlays.cs`, `LevelDrawing.cs` | the mode, its palette and drawing |
| Modify `Level/LevelProblems.cs`, `PoliceStationBuilder.Level.cs`, `PoliceStationBuilder.Catalog.cs` | the new kinds; a menu that leaves made prefabs alone |
| Create `Assets/Tests/EditMode/LevelPieceTests.cs`, `LevelDamageTests.cs`, `LevelStandInTests.cs`, `LevelShippedPieceTests.cs` | tests |

---

### Task 1: The piece, and stamping as data

**Files:** Create `Level/LevelPiece.cs`, `Level/LevelPieces.cs`, `Assets/Tests/EditMode/LevelPieceTests.cs`. Modify `Level/LevelEdits.cs`.

**Interfaces:**
- Consumes: `LevelEdits.Copy`, `LevelEdits.Paste(p, clip, atTicks, out why)`, the private `Shift`.
- Produces:
  - `[Serializable] LevelClipboard`, its lists `[SerializeField] internal` and no longer readonly, `Anchor` and `Size` serialized
  - `LevelPiece : ScriptableObject { string Category; LevelClipboard Content; }`, its name being the asset's
  - `LevelEdits.Turned(LevelClipboard) : LevelClipboard`, `LevelEdits.Mirrored(LevelClipboard) : LevelClipboard`, both new copies with their low corner at the old anchor
  - `LevelEdits.Fits(LevelPlan, LevelClipboard, Vector2Int atTicks, out string why) : bool`
  - `LevelPieces.All() : IReadOnlyList<LevelPiece>`, `LevelPieces.Yours = "Yours"`
  - `LevelPieces.Save(string name, string category, LevelClipboard, bool replace, out string why) : LevelPiece`, null on refusal
  - `LevelPieces.Find(string name) : LevelPiece`
  - `internal static string LevelPieces.Folder = "Assets/Prefabs/Level/Pieces"`, settable by tests

- [ ] **Step 1: Write the failing tests** in `LevelPieceTests`. The sample is an L-shaped room with a glass wall, a doorway, a mirrored item at yaw 90 and an enemy with a two-point route.

| Test | Asserts |
| --- | --- |
| `Turned_FourTimes_IsTheOriginal` | every list equal by value, `Size` equal |
| `Turned_Once_SwapsSizeAndTurnsWhatItHolds` | `Size` (x, y) becomes (y, x); item yaw 90 becomes 180; the doorway's `AlongX` flips; the glass is still on the wall the doorway is in |
| `Mirrored_Twice_IsTheOriginal` | as the first |
| `Turned_LeavesItsSourceAlone` | the source's room rects and route are unchanged |
| `Fits_OverARoom_NamesIt` | false, `why` contains the room's name; the plan's revision is unchanged |
| `Fits_ADoorOverADoor_Refuses` | false, `why` contains "opening there already" |
| `Paste_ThatDoesNotFit_ChangesNothing` | an empty list, and every list count as before |
| `Paste_AWallWhereOneStands_AddsNoSecondWall` | `Walls.Count` unchanged, the paint applied |
| `Paste_ARoomWhoseNameIsTaken_NumbersIt` | "Lockers", then "Lockers 2", then "Lockers 3" |
| `Paste_ThenUndo_GivesBackTheWallKinds` | one `Undo.PerformUndo` returns rooms, items and a glass wall painted over |
| `Save_ThenLoad_KeepsEverything` | after `AssetDatabase.ImportAsset(ForceUpdate)` the content equals the clipboard |
| `Save_ATakenName_NeedsReplace` | null and `why` names it with `replace: false`; the same asset GUID with `replace: true` |
| `Save_AnEmptyNameOrSelection_Refuses` | null and a reason, for `""`, `"  "`, `"a/b"` and an empty clipboard |
| `Save_AChangedStamp_LeavesTheOldStampAlone` | stamp, save over the piece, and the first stamp's plan content is unchanged |

- [ ] **Step 2: Run them.** `-testFilter LevelPieceTests`. Expected: compile errors for the missing names. Add empty signatures and run again. Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.** Turn about the anchor with `Shift.Turned`, then move the low corner back to the anchor. `Paste` calls `Fits` first. `Fits` checks room overlap as `Paste` does now, and openings against the plan's own with `AddOpening`'s message. A pasted wall lying wholly on segments already standing adds only its paint. Markers left out are reported by `Save`'s `why` and not stored.
- [ ] **Step 4: Run** `LevelPieceTests` and `LevelEditsTests`. Expected: all pass. Then the whole suite and `compile_check`.
- [ ] **Step 5: Commit** "Save a selection as a piece and stamp it back".

### Task 2: The Stamp mode

**Files:** Create `Level/LevelStamping.cs`. Modify `LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs`, `LevelOverlays.cs`, `LevelDrawing.cs`. Test: `LevelPieceTests.cs`, `LevelDrawTests.cs`.

**Interfaces:**
- Consumes: Task 1's names; `LevelTool.Edited(why)`, `LevelTool.Select(refs)`, `LevelTool.Catalog`; `LevelGeometry.WallNear`.
- Produces:
  - `LevelMode.Stamp`, appended, on key 9
  - `LevelStamping.Piece { get; set; }`, `Turn()`, `Mirror()`
  - `LevelStamping.Placed(LevelPlan, Vector2 cursor) : (LevelClipboard clip, Vector2Int atTicks)`, the ghost and the click both use it
  - `LevelStamping.IsWallPiece(LevelClipboard) : bool`: no rooms, at least one wall, all its walls on one line
  - `LevelDrawing.Ghost(LevelClipboard, Vector2Int atTicks, LevelCatalog, bool fits)`

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `Placed_PutsTheMiddleUnderTheCursor_OnTheHalfMetre` | a 4 m by 6 m piece at cursor (10.1, 10.2) has its low corner at (8, 7) |
| `Placed_TurnedOnce_UsesTheTurnedSize` | the same piece turned has its low corner at (7, 8) |
| `Placed_AWallPieceNearAWall_LiesOnIt` | cursor 0.8 m off a wall along Z: the piece's wall has that wall's `At`, and `AlongX` false |
| `Placed_AWallPieceFarFromAnyWall_StaysAtTheCursor` | cursor 3 m off: no snap |
| `Placed_AWallPiecePastAWallsEnd_StaysWithinTheWall` | the piece slides along until it is wholly on the run |
| `Stamp_MatchesTheGhost` | what `Paste` makes at `Placed` equals the ghost's clip, for all 8 turns and mirrors |
| `Ghost_WithARemovedCatalogEntry_DrawsAnOutline` | no exception; the item is drawn as the drawing's unknown-item mark |
| `Stamp_WithARemovedCatalogEntry_IsNamedInProblems` | the build's problems hold an error naming the id |

- [ ] **Step 2: Run them** and watch each fail on its assertion.
- [ ] **Step 3: Implement.** Reach for snapping to a wall is 1 m. R on a snapped wall piece swaps its sides. Cache the turned clip by piece, turns and mirror. `Fits` runs when the ghost's tick changes, not on each repaint. With no piece chosen a click says "Pick a piece in the Level panel first."
- [ ] **Step 4: The panel.** Pieces by category, each a button with a 48 px plan drawing (rooms, walls in their kind's colour, openings, item outlines), its name and its size in metres. "Save as piece" with a name field shows while something is selected, and asks "Replace '<name>'? Levels already using it keep what they have." when the name is taken. A right click on a piece offers "Show in Project".
- [ ] **Step 5: Check it by hand in the `-Check` Editor,** in a scratch copy of the level: stamp turned and mirrored, over a room, near a wall; save, restamp, undo. Time a stamp on Precinct Floor 1. Expected: under 0.5 s.
- [ ] **Step 6: Run the whole suite and `compile_check`, then commit** "Stamp pieces with a ghost under the cursor".

### Task 3: Shattered glass, caved-in walls and blast holes

**Files:** Create `PoliceStationBuilder.Damage.cs`, `Assets/Tests/EditMode/LevelDamageTests.cs`. Modify `LevelPlan.cs`, `LevelEdits.cs`, `LevelProblems.cs`, `LevelDrawing.cs`, `PoliceStationBuilder.Level.cs`.

**Interfaces:**
- Consumes: `Pieces(from, to, inset, gaps)`, `Block`, `StreetEdge`, `ToonMaterial`, `GlassMaterial`.
- Produces: `WallKind.Shattered`, `WallKind.CavedIn`, `OpeningKind.BlastHole`, all appended; `LevelGeometry.LetsBodiesThrough(WallKind) : bool`, true for `Open` and `Shattered`.

| Kind | Bodies, bullets, grid | Sight | What is built |
| --- | --- | --- | --- |
| shattered | open | passes | posts and a top rail at the glass wall's height, teeth of glass along the bottom, shards on the floor; no colliders |
| caved in | blocked | blocked | one collider, 1 m thick and wall high, inside a bank of broken blocks with an uneven top |
| blast hole | as a doorway | as a doorway | the gap, ragged chunks on the wall beside it in that wall's material, low rubble on both sides; no colliders |

- [ ] **Step 1: Write the failing tests** on a built plan, asking the game's own grid and `EnemyVision` as `LevelAiTests` does.

| Test | Asserts |
| --- | --- |
| `Shattered_LetsBodiesAndSightThrough` | the cells across it are walkable; an officer on one side detects Ruby on the other |
| `Shattered_OnTheVoid_KeepsTheStreetEdge` | the level's edge still blocks the grid |
| `CavedIn_BlocksBodiesAndSight` | cells across it aren't walkable; the same officer doesn't detect her |
| `CavedIn_ShowsNothingYouCanWalkThrough` | every renderer over 0.15 m tall lies inside the collider's bounds, seen from above |
| `BlastHole_InEveryWallKindThatBlocks_IsAWayThrough` | for solid, glass, frosted, bars, half and caved in: a path runs through a 2 m hole |
| `BlastHole_LeavesTheDoorwayClear` | the problems list has no "standing in it" line |
| `Openings_InShatteredGlass_AreRefused` | `AddOpening` false with a reason |
| `Damage_IsTheSameAfterEveryRebuild` | child names, positions and sizes equal across two builds |
| `NewKinds_KeepTheOldNumbers` | `Solid..Open` are 0–5 and `Doorway..Locked` 0–2 |

- [ ] **Step 2: Run them** and watch each fail on its assertion.
- [ ] **Step 3: Implement.** Broken shapes are seeded by the wall's own place, so a rebuild never changes them. `AddOpening` and `CheckWalls` ask `LetsBodiesThrough` in place of `== Open`. Give both wall kinds a colour in `LevelDrawing.ColourOf` that differs from the six there, with no red. A blast hole is drawn as a jagged gap.
- [ ] **Step 4: Look at it:** build one of each in `-Check` and shoot it from the game's camera height. Shards must read as glass, and a caved-in wall must not be taken for a prop.
- [ ] **Step 5: Run the whole suite and `compile_check`, then commit** "Break walls: shattered glass, caved-in stretches and blast holes".

### Task 4: The stand-ins the pieces use

**Files:** Create `PoliceStationBuilder.StandIns.cs`, `Assets/Tests/EditMode/LevelStandInTests.cs`, `Assets/Prefabs/StandIns/`. Modify `PoliceStationBuilder.Catalog.cs`, `LevelCatalog.asset` (through the menu).

**Interfaces:**
- Consumes: `Recipe`, `MakePrefab`, `MakeGrabbable`, `Heft`.
- Produces: the catalog ids below, for Tasks 5 to 7; `Recipe.Folder`; menu **Make Missing Catalog Prefabs**, and **Remake All Catalog Prefabs**, which asks first.

| Id | Name | Size, m (x, y, z) | Kind |
| --- | --- | --- | --- |
| `stanchion` | Stanchion | 2 × 1 × 0.15, two posts and a belt | loose, Tiny |
| `gatepanel` | Security Gate Panel | 0.2 × 1.1 × 1.4, glass | fixed, low |
| `lockers` | Locker Bank | 1.5 × 2 × 0.5 | fixed, tall |
| `shelving` | Shelving | 2 × 2 × 0.5 | fixed, tall |
| `rack` | Weapon Rack, empty | 2 × 2 × 0.4 | fixed, tall |
| `cabinet` | Filing Cabinet | 0.5 × 1.3 × 0.6 | loose, Medium |
| `officechair` | Office Chair | 0.6 × 1 × 0.6 | loose, Tiny |
| `plasticchair` | Plastic Chair | 0.5 × 0.8 × 0.5 | loose, Tiny |
| `worktable` | Folding Table | 1.8 × 0.75 × 0.75 | loose, Medium |
| `bunk` | Cell Bunk | 2 × 0.5 × 0.8 | fixed, low |
| `toilet` | Toilet | 0.4 × 0.5 × 0.7 | fixed, low |
| `sink` | Sink | 0.6 × 0.9 × 0.5 | fixed, low |
| `kitchenette` | Kitchenette | 2 × 0.9 × 0.6 | fixed, low |
| `fridge` | Mini Fridge | 0.6 × 0.9 × 0.6 | loose, Small |
| `bin` | Bin | 0.4 × 0.6 × 0.4 | loose, Tiny |
| `evidencebox` | Evidence Box | 0.5 × 0.35 × 0.4 | loose, Tiny |
| `board` | Blank Board | 2.4 × 1.2 × 0.1, hung at 1 m | decor |
| `stairs` | Stair Flight | 2.5 × 2 × 3.5, stepped | fixed, tall |
| `liftdoors` | Lift Doors | 2 × 2.2 × 0.15 | decor |
| `rubble_s` | Rubble, Low | 1.5 × 0.8 × 1.2 | fixed, low |
| `rubble_l` | Rubble Heap | 3 × 2.2 × 2 | fixed, tall |
| `debris` | Debris | 1.5 × 0.12 × 1.5 | decor |
| `shards` | Glass Shards | 1.2 × 0.02 × 0.8, each lying flat | decor |
| `crack` | Floor Crack | 2 × 0.005 × 0.6 | decor |
| `stain` | Floor Stain | 1.2 × 0.005 × 1.2 | decor |

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `StandIn_HasOneColliderOnItsRoot_OrNoneIfDecor` | per id, from the table |
| `StandIn_IsTheSizeTheCatalogSays` | per id: the footprint within 5 cm of the table |
| `StandIn_TallOnesHideRuby_LowOnesDoNot` | per fixed id: an officer 6 m off, Ruby 1 m behind it, the game's sight |
| `StandIn_LooseOnesCanBeGrabbed` | per loose id: a node, a Rigidbody and `Weight` of the table's class |
| `StandIn_WearsOnlyToonMaterials` | every material's shader is `Ruby/Toon` |
| `StandIn_FlatDecorIsUnderACentimetre` | `crack` and `stain` |
| `MakeMissing_LeavesMadePrefabsAlone` | the bytes of a made prefab are the same after the menu runs |

- [ ] **Step 2: Run them** and watch each fail on its assertion.
- [ ] **Step 3: Implement** a helper that takes a list of boxes, puts one collider round them on the root and none on the parts. Reuse materials: one steel, one plastic, one fabric, one concrete, one glass, and accents by id.
- [ ] **Step 4: Run Make Missing Catalog Prefabs in `-Check`.** Expected: `git status` shows the new prefabs, materials and `LevelCatalog.asset`, and no other prefab changed.
- [ ] **Step 5: Shoot all 25 on one sheet** from the game's camera and look: each must be told from the others straight down.
- [ ] **Step 6: Run the whole suite and `compile_check`, then commit** "Add the stand-ins the pieces are furnished with".

### Task 5: The room pieces

**Files:** Create `Assets/Prefabs/Level/Pieces/Rooms/*.asset`, `Assets/Tests/EditMode/LevelShippedPieceTests.cs`.

**Interfaces:**
- Consumes: everything above. Pieces are laid out in the `-Check` Editor through `LevelEdits` and saved with `LevelPieces.Save(name, "Rooms", …)`. The layout script is scratch and isn't committed.
- Produces: `LevelShippedPieceTests.Yard(LevelPiece, int turns, bool mirror)`: the piece stamped into an empty plan with a 4 m outside street all round it, a start and an exit in the street, built and baked with the real catalog. Tasks 6 and 7 use it.

Room pieces hold no enemies: who stands where is the user's to decide. Doorways are 2 m unless said.

| Piece | Size, m | What is in it |
| --- | --- | --- |
| Lobby | 20 × 14 | 4 m double doors to the street. Two stanchion lanes lead to a scanner arch and a row of gate panels set in a glass wall that crosses the room, with a second gap at its far end left without a gate. Front counter behind the glass, benches and a kiosk before it. Staff doors on two sides. |
| Interrogation | 5 × 5 and 3 × 5 | Table off centre, two chairs, one knocked away. Glass to the observation room, which has its own door on the other side and two chairs facing the glass. |
| Evidence | 10 × 8 | Bars cut off two thirds of it, with one gate. Three rows of shelving inside, the middle one short, so the aisles join. Boxes stacked by an intake desk outside the bars. One door. |
| Lockers | 9 × 7 | Two back-to-back rows of lockers, offset so neither aisle runs straight through. Benches between. Doors at opposite corners. |
| Muster | 12 × 9 | Plastic chairs in uneven rows facing a blank board, folding table to one side. Double door at the back, single door by the board. |
| Holding cells | 12 × 8 | Three bars-fronted cells of 4 × 4 along a 4 m walkway, each with a bunk and toilet and its own gate; the middle cell's side wall is a half wall. Doors at both ends of the walkway. |
| Armory | 7 × 6 | Issue counter and bars across the front, one gate. Empty racks on three walls, a large crate in the middle. One door. |
| Offices | 14 × 10, L-shaped, with a 5 × 4 office in the notch | Desks in a clump of four and a clump of two, chairs pushed about, cabinets as a low divider. The corner office is glass on both inner sides. Two doors to the outside. |
| Break room | 8 × 6 | Kitchenette and fridge on one wall, vending machine beside the door, table and four chairs off to one side. Two doors on neighbouring walls. |
| Restroom | 6 × 5 | Two stalls behind short walls, sinks opposite, the door screened by a wall end. One door. |
| Corridor | 18 × 3 | Three side rooms of 5 × 4, 6 × 5 and 5 × 4 on one side; the last two join by a door of their own. Water cooler and bench in the corridor. Open at both ends. |
| Stair core | 5 × 7 | Stair flight, lift doors on the side wall, bin. One door. A dead end until an exit marker is put on it. |

- [ ] **Step 1: Write the failing tests,** each run over every asset in the folder.

| Test | Asserts |
| --- | --- |
| `ShippedRooms_AreAllHere` | the 12 names above |
| `Piece_StampsWithNoProblems` | in `Yard`, unturned and turned once with a mirror: no error or warning |
| `Piece_EveryRoomCanBeReached` | a path from the start marker into every room |
| `Piece_NamesOnlyCatalogEntries` | every item's id is in `LevelCatalog.asset` |
| `Piece_HasTheWaysOutItSays` | lobby 3, evidence 1, lockers 2, holding 2, armory 1, break room 2, restroom 1, stair core 1, by `LevelRoomView` |

- [ ] **Step 2: Run them.** Expected: `ShippedRooms_AreAllHere` fails with all 12 missing.
- [ ] **Step 3: Lay out and save the pieces,** then run the tests until they pass. A problem is fixed in the piece, never by loosening the test.
- [ ] **Step 4: Shoot each from above** on one sheet for the user, and look for dressing that repeats or blocks a door.
- [ ] **Step 5: Run the whole suite, then commit** "Ship the twelve room pieces".

### Task 6: The AI patterns

**Files:** Create `Assets/Prefabs/Level/Pieces/AI patterns/*.asset`. Modify `LevelShippedPieceTests.cs`.

**Interfaces:** Consumes `Yard`, `LevelRoomView`, `LevelSightMap`, `LevelEars.Sound`, `LevelEars.Fight`, `EnemyVision`, `PlayGrid`. Each pattern is proved by the overlay code that shows it, so the overlays show the user the same thing.

Patterns bring the enemies they need, because the pattern is about them.

| Pattern | Layout | Test asserts |
| --- | --- | --- |
| Loop | A 14 × 3 corridor and an 8 × 6 room with two doors onto it, 5 m apart. One enemy walks the corridor. | the room has 2 ways out, both to the corridor; with one door blocked the other is still reached |
| Blind corner | An L of corridor, and a door just past the bend into a 6 × 5 room. One enemy stands inside, beside the door. | the enemy doesn't notice Ruby 1 m outside the door, and does 1.5 m inside it |
| Long hall | 24 × 3.5, two shallow alcoves on alternate sides, one enemy at an end facing along it. | the longest view is over View Range, read from the enemy; both alcoves are out of their sight |
| Cover pocket | A 12 × 9 room with three locker banks making a pocket near the middle. One enemy at the far side. | the sight map marks a pocket inside View Range |
| Lure corner | A 10 × 8 room with two enemies by the north door, and a medium crate near the south door, round a wall end from a bare corner. | an impact at noticeable speed in that corner is heard by at least 1 and at most 2; neither sees the corner from their post |
| Glass gallery | A 14 × 3 passage along a 14 × 6 room with glass between, and doors only at the far end. One enemy in the room. | they notice Ruby through the glass; the walk to her is at least 3 times the straight line |

- [ ] **Step 1: Write the failing tests** from the table's last column, plus `Piece_StampsWithNoProblems` and `Piece_EveryRoomCanBeReached` over this folder.
- [ ] **Step 2: Run them.** Expected: fail, no such pieces.
- [ ] **Step 3: Lay out and save the patterns.** Adjust the layout until its test passes.
- [ ] **Step 4: Check each with the overlays on in `-Check`:** Sight, Hiding, Sound and Fight show what the table says.
- [ ] **Step 5: Run the whole suite, then commit** "Ship the six AI patterns, each proved by its overlay".

### Task 7: The damage pieces

**Files:** Create `Assets/Prefabs/Level/Pieces/Damage/*.asset`. Modify `LevelShippedPieceTests.cs`.

| Piece | Layout | Test asserts |
| --- | --- | --- |
| Blast hole | A wall piece: 4 m of wall with a 2 m hole, debris on both sides, a crack leading away. | stamped on a shared wall of solid, glass and bars: the two rooms join, and the rest of the wall keeps its kind |
| Caved-in stretch | A wall piece: 4 m caved in, low rubble at its foot, debris. | stamped on a glass wall: sight through that stretch is blocked, and beside it still passes |
| Rubble heap | A large heap and two low ones, 4 m across, with debris. | stamped across a 4 m corridor: no path runs from end to end |
| Wrecked wing | 18 × 12: three rooms. One wall between them caved in, one shattered, a blast hole to the outside, and heaps that turn the straight way through into a bend. | no problems; every room is reached; the way from the door to the far room is at least 1.5 times the straight line |

- [ ] **Step 1: Write the failing tests** from the table's last column.
- [ ] **Step 2: Run them.** Expected: fail, no such pieces.
- [ ] **Step 3: Lay out and save the pieces** until the tests pass, then shoot them from above.
- [ ] **Step 4: Run the whole suite, then commit** "Ship the damage pieces".

### Task 8: Docs and hand-over

**Files:** Modify `docs/architecture/level-editor.md`, `docs/architecture/project-history.md`, the spec's status line, `CLAUDE.md` (only if a cross-cutting rule changed).

- [ ] **Step 1:** Write up in `level-editor.md`: pieces and stamping, wall pieces, the new kinds, the two catalog menus, how to change a shipped piece. Move stage 3 out of *Not built yet*.
- [ ] **Step 2:** Run `compile_check` and the whole suite. Expected: 0 errors, all pass.
- [ ] **Step 3: Commit** "Document the level editor's pieces".
- [ ] **Step 4:** Whole-branch review by one fresh reviewer, one fix pass, then bring the commits to the user's checkout and confirm that their uncommitted files are byte for byte as they were.

## Left out of this stage

- **Small things on furniture** (cups, kettle, microwave, dark monitors): a table here can be thrown, and a cup placed on it would hang in the air. They come with stage 4, once they can ride on what they stand on.
- **The scatter brush:** it comes with stage 4's dressing, which decides what is scattered where.
- **The rest of the stand-in list** (evidence of the Wolves, cables, work lamp, fallen light): stage 4 dresses with them, and no piece here uses them.
- **Non-box rooms and ceiling heights:** still the spec's follow-ups.

## My calls, open to correction

- Room pieces bring no enemies; AI patterns bring theirs.
- Thumbnails are small plans drawn from the piece, not the 3D renders the spec mentions. They need no files and can't go out of date.
- Shattered glass can be walked through anywhere along it.
- A caved-in wall is 1 m thick, so it takes a little floor from the rooms on both sides.
- Added to the spec's stand-ins because the pieces need them: weapon rack, bunk, toilet, sink, kitchenette, stairs, lift doors and a blank board.
