# Level Editor, Stage 4 (States) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Click a room, pick how run down it is and whether the Wolves use it, and it is dressed with real items you can then move, delete or add to by hand.

**Architecture:** Dressing is a pure function: a room, the plan around it, and a seed give a list of items. What it places are small clusters laid out by hand and saved as `LevelPiece`s under a new heading, *Sets*. A `LevelDressing` asset says which sets an arrangement uses, where they go (corner, wall, doorway, middle) and how many. The function only finds places that keep every doorway and way through the room open. A tenth mode, State, shows it in the room panel.

**Tech Stack:** Unity 6000.5.10f1 editor scripting (EditorTool, IMGUI overlays, Handles), C# 9, NUnit EditMode tests.

**Spec:** [docs/superpowers/specs/2026-12-26-level-editor-design.md](../specs/2026-12-26-level-editor-design.md): *Rooms*, *Items*, *Room states*, *Stand-in art*, *Tools*.

## Global Constraints

- **"Click a state, then adjust, but also let me place by hand too."** The editor dresses a room only when a state is picked for it.
- **"Re-picking or rerolling replaces only the room's 'from state' items."** Hand-placed items are never moved, removed or covered.
- **"Touching an item claims it."** Moved or edited by itself, it becomes hand-placed.
- **"Dressing never blocks a doorway or the route from start to exit."** What would is left out, and the panel says how many and why: "2 items left out: they would block the east doorway".
- **"Generic levels"** is an anti-goal: "rooms dressed the same way room after room". No uniform scatter; every cluster is laid out by hand.
- **No silent fallbacks.** A missing set, entry or kind is named in the problems list. Nothing stands in for it.
- **"A slow editor"** is an anti-goal: a pick or reroll shows in under 0.5 s on Precinct Floor 1.
- **Stand-ins:** primitives with `Ruby/Toon` materials, prefabs under `Assets/Prefabs/StandIns/`, "one simple collider on its root, or none if it is decor". "Blank plates go where signs, insignias or logos would be."
- **Colours and light:** no red on the floor; glass has no highlights; flat floor items stay under 1 cm; every light casts shadows, sets its shadow tier, and never flickers.
- **Saved data:** enum values are appended, never inserted. New fields default to what old plans mean, so the user's level loads unchanged.
- **Conventions:** no namespaces; editor code in `Assets/Scripts/Editor/Level/` and the `PoliceStationBuilder` partials; comments say why; enemies are "they", Ruby is "she".
- **The user's own work:** their Editor may be open on `CODENAME-Ruby-LevelEditor`, with uncommitted changes to their plan, scene, several prefabs, `Packages/` and `ProjectSettings/`, and a piece of their own in `Pieces/Yours/`. Never save or reopen their scene, and never commit or overwrite those files.
  - Build and test in `CODENAME-Ruby-LevelEditor-Check`. Bring commits over with `git merge --ff-only` once their Editor isn't playing, with checksums of their files before and after.
- **Checks:**
  - Compile: `python tools/compile_check.py`, exit 0.
  - Tests: `"E:/Unity/6000.5.10f1/Editor/Unity.exe" -runTests -batchmode -projectPath E:/Unity/Projects/CODENAME-Ruby-LevelEditor-Check -testPlatform EditMode -testFilter <class> -testResults <file>`. The whole suite (923 today) runs once at the end of each task. A test must not create scenes.
- **Commits:** imperative subject, prose body, ending `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`, with every new file's `.meta`. No push, merge to another branch or PR.

## Review Focus

1. **A room already full of furniture:** dressing goes round it, and what finds no place is counted with the reason. Test in Task 4.
2. **A doorway added after the room was dressed:** the problems list says what stands in it, and a reroll clears it. Test in Task 6.
3. **A dressed room that is moved, turned, copied, cut smaller or deleted:** its dressing goes with it, and none is left on ground that is no longer the room's. Tests in Task 2.
4. **Something standing on a table when the table is moved, thrown, copied or deleted:** it goes along, and nothing is left hanging in the air. Tests in Task 1.
5. **Undo after a state picked for several rooms at once:** one step gives back every room's items, state and seed. Test in Task 6.

---

## How it works for the user

- **State** is the tenth mode (key 0). A click picks the room under the cursor, whatever stands in it; Shift adds more rooms. Every room shows its kind and state on the floor plan.
- **The room panel** has four buttons (Intact, Worn, Wrecked, Rubble-filled), **In use by the Wolves**, and **Reroll**. The same block shows when a room is picked in Select.
- **Kind** is a popup beside the name: lobby, offices, holding cells and so on. It decides what lies about: chairs shoved aside in offices, spilled boxes in evidence. Changing it changes nothing until a state is picked or rerolled.
- **States add damage, not furniture.** Furnish a room with a piece or by hand. A state then breaks it.
- **Intact** takes the damage away again. The Wolves' things stay until their box is unticked.
- **Anything you move becomes yours,** and stays through rerolls. The panel says "from the room's state" on an item that is still the room's.
- **Two rooms with the same kind and state** get different arrangements for as long as there are unused ones.
- **Small things stand on furniture.** Place a mug over a table and it stands on the table. Move, throw or delete the table and the mug goes too.
- **Scatter** is a tick box in Item mode, with a density and a width. Drag to scatter the picked thing; Shift-drag takes it away again.
- **The sets are pieces,** listed under Sets in Stamp mode, so any of them can also be placed by hand, changed and saved again.

## File Structure

| File | Responsibility |
| --- | --- |
| Create `Level/LevelDressing.cs` | the asset: room kinds, arrangements and their parts |
| Create `Level/LevelDresser.cs` | the pure function: finds places for sets, says what it left out |
| Create `Level/LevelRoomFloor.cs` | a room as quarter-metre cells: floor, what stands on it, ways in, whether they still join |
| Create `Level/LevelRubble.cs` | the winding ways through a rubble-filled room, and its heaps |
| Create `Level/LevelScatter.cs` | the scatter brush: one stroke's items |
| Create `PoliceStationBuilder.Life.cs` | the new stand-in recipes |
| Create `Assets/Prefabs/Level/LevelDressing.asset`, `Assets/Prefabs/Level/Pieces/Sets/*.asset`, `Assets/Prefabs/StandIns/*.prefab` | the content |
| Modify `Level/LevelPlan.cs`, `LevelCatalog.cs`, `LevelEdits.cs` | what an item stands on, claiming, rooms carrying their dressing, `SetState` |
| Modify `Level/LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs`, `LevelOverlays.cs`, `LevelDrawing.cs`, `LevelPieces.cs` | the mode, the room panel, the brush, the Sets heading |
| Modify `Level/LevelProblems.cs`, `PoliceStationBuilder.Level.cs`, `PoliceStationBuilder.Catalog.cs` | things on things, left-out notes, the light budget |
| Create `Assets/Tests/EditMode/LevelOnTopTests.cs`, `LevelClaimTests.cs`, `LevelDresserTests.cs`, `LevelStateTests.cs`, `LevelScatterTests.cs`, `LevelShippedDressingTests.cs` | tests |

---

### Task 1: Small things stand on furniture

**Files:** Modify `LevelPlan.cs`, `LevelCatalog.cs`, `LevelEdits.cs`, `LevelPlacing.cs`, `LevelProblems.cs`, `PoliceStationBuilder.Level.cs`, `PoliceStationBuilder.Catalog.cs`. Test: `LevelOnTopTests.cs`.

**Interfaces — produces:**
- `LevelItem.On : int = -1`, the id of the item it stands on
- `CatalogEntry.TopHeight : float` (0 means nothing can stand on it) and `CatalogEntry.Small : bool` (it may stand on things)
- `LevelEdits.TopUnder(LevelPlan, LevelCatalog, Vector2 at, int ignoreId) : LevelItem`, the item with a top under that point, or null
- `LevelEdits.AddItem(..., int on = -1)`

Tops: table and desk, work table, counter, kitchenette, cabinet, mini fridge, the crates up to 1.3 m. Heights are measured from the prefabs.

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `AddItem_OverATable_StandsOnIt` | `On` is the table's id; built, its lowest point is at the table's `TopHeight` within 1 cm |
| `AddItem_SmallOnBareFloor_StandsOnTheFloor` | `On` is -1; built at height 0 |
| `AddItem_NotSmall_OverATable_StandsOnTheFloor` | a chair's `On` is -1 |
| `Build_PutsItUnderWhatItStandsOn` | its parent is the table, so a thrown table takes it along; it adds no collider and no `Rigidbody` |
| `MoveTurnMirror_TheTable_CarriesIt` | the offset from the table turns and mirrors with it |
| `Move_TheSmallThing_FindsItsNewFooting` | from one table to another, `On` is the second; off both, -1 |
| `Delete_TheTable_TakesItToo` | one Undo step gives both back |
| `Paste_KeepsItOnItsOwnCopy` | the copy's `On` is the copied table; copied without its table it is -1 |
| `Problems_OnNothing_Warns` | an `On` whose item is gone, or has no top, is named, and it is built on the floor |
| `Problems_StillNameEveryItem` | with a mug on a table, an item outside every room is still called by its built name |
| `Remake_KeepsTicksSetByHand` | `FillCatalog(remake: true)` keeps an entry's `TopHeight` and `Small` when set |

- [ ] **Step 2: Run them.** Expected: compile errors, then with empty members every test fails on its assertion.
- [ ] **Step 3: Implement.** `LevelItems` builds in plan order, then parents what stands on something, keeping world position. `CheckItems` finds built items through a list from the build, not by child index. The Item ghost lights up the top it would land on.
- [ ] **Step 4: Run** `LevelOnTopTests`, `LevelEditsTests`, `LevelProblemsTests`, `LevelBuildTests`. Expected: all pass. Then the whole suite and `compile_check`.
- [ ] **Step 5: Commit** "Let small things stand on furniture and go where it goes".

### Task 2: Claiming, and rooms that carry their dressing

**Files:** Modify `LevelPlan.cs`, `LevelEdits.cs`, `LevelOverlays.cs`. Test: `LevelClaimTests.cs`.

**Interfaces — produces:**
- `LevelItem.ForWolves : bool`: which half of the dressing made it
- `LevelEdits.Claim(LevelItem)`: `FromState` and `ForWolves` false, `RoomId` -1
- `LevelEdits.DressingOf(LevelPlan, LevelRoom) : List<LevelItem>`

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `Move_Turn_Mirror_AnItemAlone_ClaimsIt` | each of the three |
| `Edit_AnItemsField_ClaimsIt` | position, yaw, scale, mirror and entry through the panel's setter |
| `Claim_WhatStandsOnIt_StaysTheRooms` | moving a dressed table claims the table and carries its mug, still from the state |
| `Move_Turn_Mirror_TheRoom_CarriesItsDressing` | same place in the room, still from the state; a hand-placed item that isn't selected stays put, as today |
| `Move_TheRoomAndItsItemsTogether_ClaimsNothing` | a box drawn round a room and dragged |
| `Duplicate_TheRoom_CopiesItsDressing` | the copies carry the new room's id |
| `Delete_TheRoom_TakesItsDressing` | hand-placed items stay |
| `CutRect_DropsDressingOffTheFloor` | what stands outside the new outline goes, in the same Undo step |

- [ ] **Step 2: Run them.** Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.** `Gather` adds a chosen room's dressing to what is held; `Carry` claims held items whose room isn't held.
- [ ] **Step 4: Run** `LevelClaimTests`, `LevelEditsTests`, `LevelPieceTests`. Expected: all pass. Then the whole suite.
- [ ] **Step 5: Commit** "Claim what is touched by hand, and carry a room's dressing with it".

### Task 3: The rest of the stand-ins

**Files:** Create `PoliceStationBuilder.Life.cs` and the prefabs. Modify `LevelCatalog.asset` (menu run). Test: `LevelStandInTests.cs`.

| Id | Name | What it is |
| --- | --- | --- |
| `mug`, `mugs` | Mug, Mugs | small decor; three standing together |
| `kettle`, `hotplate`, `microwave` | | small decor, blank fronts |
| `monitor` | Dark Monitor | small decor, a dark matt screen with no glow |
| `cables` | Cables | flat decor under 1 cm, 2 m of loose runs |
| `bedroll` | Bedroll | decor, 1.9 × 0.7 m, half unrolled |
| `barricade` | Barricade | fixed, 2 × 0.5 × 1.1 m of planks and plate: cover she can be seen over |
| `ceilingpanel` | Fallen Ceiling Panel | decor, a tilted 1.2 × 0.6 m board, broken at one end |
| `falllight` | Fallen Light | decor, a bent ceiling fixture with its cable, unlit |
| `worklamp` | Work Lamp | loose, Tiny; a stand with one spot light, 6 m range |
| `ceilinglight` | Ceiling Light | decor hanging at 3 m: a glowing strip and one slanted spot with the `PanelShort` cookie |

Both lights are a cool white, cast shadows and use the **Low** shadow tier. The lobby's lights leave room for ten more of those in the shadow atlas.

- [ ] **Step 1: Write the failing tests** by adding the ids to the existing stand-in cases (size, one root collider or none, `Ruby/Toon`, no red), plus: `Light_CastsShadowsAtTheLowTier` for both; `Flat_IsUnderACentimetre` gains `cables`; `CeilingLight_HangsWhereItsPrefabDoes`, built at 3 m and not on the floor.
- [ ] **Step 2: Run them.** Expected: fail, no such entries.
- [ ] **Step 3: Write the recipes,** and run Make Missing Catalog Prefabs in `-Check`.
- [ ] **Step 4: Run** `LevelStandInTests` and `LevelCatalogTests`. Expected: all pass. Look at each from the game's camera beside Ruby, and fix what doesn't read.
- [ ] **Step 5: Run the whole suite, then commit** "Add the stand-ins for a base and for a broken ceiling".

### Task 4: The dresser

**Files:** Create `LevelDressing.cs`, `LevelRoomFloor.cs`, `LevelDresser.cs`. Modify `LevelPieces.cs` (heading `Sets`). Test: `LevelDresserTests.cs`, on its own small catalog and sets.

**Interfaces — produces:**
- `LevelDressing : ScriptableObject { List<RoomKind> Kinds; List<Arrangement> Arrangements; }`, at `Assets/Prefabs/Level/LevelDressing.asset`
- `RoomKind { string Name; List<LevelPiece> LiesAbout; }`
- `Arrangement { string Name; RoomState State; bool Wolves; List<string> Kinds; List<DressingPart> Parts; }`, an empty `Kinds` meaning any
- `DressingPart { List<LevelPiece> AnyOf; bool TheKindsOwn; Spot Where; int AtLeast, AtMost; float PerTenSquareMetres; }`
- `enum Spot { Wall, Corner, Doorway, Middle }`; a set is saved with its back to the south, and turned to put that against the wall
- `LevelRoomFloor(LevelPlan, LevelRoom, LevelCatalog)`: `bool Take(IEnumerable<LevelItem>, out string why)`, `IReadOnlyList<Way> Ways`
- `LevelDresser.Dress(LevelPlan, LevelRoom, LevelCatalog, LevelDressing, bool wolves) : Dressed { List<LevelItem> Items; List<string> LeftOut; List<string> Faults }`. It changes nothing in the plan.
- `LevelDresser.NextSeed(LevelPlan, LevelRoom, LevelDressing) : int`

**How a place is judged.** The room is quarter-metre cells. A set is tried at up to 40 places of its kind, in seeded order, turned and mirrored by the seed. A place is refused when:
- any of it is off the room's floor or in a wall;
- a solid part overlaps a solid item, an enemy's post or route, or a marker;
- a solid part is in the 1 m deep box in front of an opening, the same box the problems list checks;
- it parts two ways that were joined before. Ways are the openings, walls that let bodies through, posts and markers; a gap under 1 m counts as shut.

Dressing stays inside its room, so a room whose ways all still join can't cut the route from start to exit.

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `Dress_SameSeed_SameItems` | equal by value |
| `Dress_ChangesNothingInThePlan` | revision and lists as before |
| `Dress_AWallSet_HasItsBackToTheWall` | for all four walls of a room, and in an L-shaped one |
| `Dress_ACornerSet_IsInACorner` | within 0.5 m of two walls |
| `Dress_NeverCoversWhatIsPlacedByHand` | 50 seeds in a furnished room: no solid overlap |
| `Dress_KeepsEveryDoorwayClear` | 50 seeds, four doorways |
| `Dress_KeepsEveryWayJoined` | 50 seeds with heaps in a 4 m wide room; the baked `PathGrid.Reaches` agrees for every pair |
| `Dress_AFullRoom_CountsWhatItLeftOut` | `LeftOut` holds "2 items left out: there is no room for them" |
| `Dress_ByTheEastDoorway_SaysSo` | "2 items left out: they would block the east doorway" |
| `Dress_AMissingSet_IsAFault` | `Faults` names the arrangement and the part; the other parts go in |
| `Dress_AnUnknownKind_IsAFault` | names the room and its kind |
| `Dress_ScalesWithTheRoom` | a 200 m² room gets more than a 20 m² one, within `AtLeast` and `AtMost` |
| `NextSeed_PicksAnArrangementNoOtherRoomHas` | three rooms and three arrangements give three different ones |
| `NextSeed_OnAReroll_ChangesTheArrangement` | whenever there is more than one |
| `Dress_IsQuick` | a 24 × 9 m room in under 50 ms |

- [ ] **Step 2: Run them.** Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.** One `System.Random` per half, seeded from the room's seed, so ticking the Wolves box never changes the damage.
- [ ] **Step 4: Run** `LevelDresserTests`. Expected: all pass. Then the whole suite and `compile_check`.
- [ ] **Step 5: Commit** "Dress a room from hand-made sets without closing a way through it".

### Task 5: Rubble-filled rooms

**Files:** Create `LevelRubble.cs`. Modify `LevelDressing.cs`, `LevelDresser.cs`. Test: `LevelDresserTests.cs`.

**Interfaces — produces:** `Arrangement.Bends : int`, `Arrangement.WayWidth : float = 1.5f`; `LevelRubble.Fill(LevelRoomFloor, Arrangement, System.Random, LevelCatalog) : List<LevelItem>`.

Each way in gets a path to a shared meeting point, through `Bends` points set alternately to either side of the straight line. Everything within half of `WayWidth` of a path stays clear. Large heaps fill the rest from the walls inward, then low ones, with debris along the edges of the paths. A room with one door gets a way to its far end.

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `Fill_LeavesAWayBetweenAllDoorways` | 50 seeds, 1 to 4 doorways, box and L-shaped: the baked grid reaches each from each |
| `Fill_TheWayBends` | in a 10 × 10 m room the walk between opposite doors is at least 1.25 times the straight line |
| `Fill_CoversMostOfTheRest` | under 45% of the floor is left open |
| `Fill_GoesRoundWhatIsThere` | a counter placed by hand is neither covered nor walled in on every side |
| `Fill_ARoomTooSmall_SaysSo` | a 2 × 2 m room gets no heaps, and `LeftOut` says why |

- [ ] **Step 2: Run them.** Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `LevelDresserTests`. Expected: all pass. Then the whole suite.
- [ ] **Step 5: Commit** "Fill a room with rubble and leave winding ways through".

### Task 6: The State mode

**Files:** Modify `LevelPlan.cs`, `LevelEdits.cs`, `LevelTool.cs`, `LevelPlacing.cs`, `LevelPalette.cs`, `LevelOverlays.cs`, `LevelDrawing.cs`, `LevelProblems.cs`. Test: `LevelStateTests.cs`, `LevelProblemsTests.cs`.

**Interfaces — produces:**
- `LevelMode.State`, appended, on key 0
- `LevelRoom.LeftOut : List<string>` and `LevelRoom.Faults : List<string>`, from the last dressing, kept with the plan so they survive a restart and Undo
- `LevelEdits.SetState(LevelPlan, IReadOnlyList<LevelRoom>, RoomState, LevelCatalog, LevelDressing)`, `SetWolves(..., bool, ...)`, `Reroll(...)`, `SetKind(LevelPlan, IReadOnlyList<LevelRoom>, string)`: one Undo step each

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `SetState_DressesTheRoom` | items are from the state, with the room's id; the seed is set |
| `SetState_Again_KeepsWhatIsYours` | a claimed item and a hand-placed one are untouched; the rest is replaced |
| `SetState_Intact_TakesTheDamageAway` | the Wolves' things stay |
| `SetWolves_LeavesTheDamageAlone` | the damage items keep their ids; unticking removes only the Wolves' things |
| `Reroll_ReplacesBothHalves` | a new seed, another arrangement |
| `SetState_OnThreeRooms_IsOneUndoStep` | items, states and seeds all come back |
| `SetKind_ChangesNoItems` | the room's kind changes, its items don't |
| `Problems_ShowWhatWasLeftOut` | an info line naming the room |
| `Problems_ShowAMissingSet` | an error naming the arrangement |
| `Problems_ADoorwayAddedLater_NamesTheHeap` | the warning names the heap that stands in it |
| `Reroll_ClearsANewDoorway` | no such warning afterwards |
| `PickRoom_IgnoresWhatStandsOnIt` | a click on a crate picks its room |
| `SetState_OnTheWholeLevel_IsQuick` | a plan of 22 rooms like Precinct Floor 1, all wrecked: re-dressing one room and rebuilding takes under 0.5 s |

- [ ] **Step 2: Run them.** Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.** Rooms wear a grey tint that darkens with damage, with a blue edge where the Wolves are. With several rooms picked, a button shows as pressed only when all of them have that state.
- [ ] **Step 4: Run** `LevelStateTests`, `LevelProblemsTests`, `LevelDrawTests`. Expected: all pass. Then the whole suite, and try the mode in the `-Check` window with real clicks.
- [ ] **Step 5: Commit** "Pick a room's state with a click".

### Task 7: The scatter brush

**Files:** Create `LevelScatter.cs`. Modify `LevelPlacing.cs`, `LevelPalette.cs`, `LevelEdits.cs`. Test: `LevelScatterTests.cs`.

**Interfaces — produces:** `LevelScatter.Density` (0.2 to 4 for each square metre, 1 to start), `LevelScatter.Width` (0.5 to 6 m, 2 to start); `Along(LevelPlan, LevelCatalog, string id, IReadOnlyList<Vector2> stroke, float density, float width, int seed) : List<LevelItem>`; `Under(LevelPlan, string id, IReadOnlyList<Vector2> stroke, float width) : List<LevelItem>`.

- [ ] **Step 1: Write the failing tests.**

| Test | Asserts |
| --- | --- |
| `Along_MatchesTheDensity` | a 10 m stroke, 2 m wide, at 1: 20 items, give or take 20% |
| `Along_KeepsThemApart` | none closer than its own footprint, counting those already there |
| `Along_StaysOnFloorsAndOutOfSolids` | none in a wall, outside a room or inside a crate |
| `Along_SmallThings_LandOnTables` | mugs over a table stand on it |
| `Along_OnlyDecor` | a crate is refused: "Only things nobody can bump into can be scattered." |
| `Under_TakesOnlyThePickedThing` | the debris goes, the shards stay |
| `AStroke_IsOneUndoStep` | for scattering and for taking away |

- [ ] **Step 2: Run them.** Expected: every test fails on its assertion.
- [ ] **Step 3: Implement.** Outlines follow the drag, and the scene rebuilds once, on release. What the brush places is hand-placed.
- [ ] **Step 4: Run** `LevelScatterTests`. Expected: all pass. Then the whole suite.
- [ ] **Step 5: Commit** "Scatter small things with a brush".

### Task 8: The damage content

**Files:** Create `LevelDressing.asset` and `Pieces/Sets/*.asset`. Modify the 12 room pieces (their `Kind`). Test: `LevelShippedDressingTests.cs`, `LevelShippedPieceTests.cs`.

**Sets for any room**

| Set | Where | What |
| --- | --- | --- |
| Crack run | wall | a crack leading out from the wall, two debris |
| Leak | wall | two stains, a fallen panel |
| Slump | wall | a large heap and a low one against the wall, debris: narrows the room |
| Damp corner | corner | a stain, debris |
| Broken corner | corner | a large heap, a crack, three debris |
| Fallen panel | middle | a panel, two debris |
| Dropped light | middle | a fallen light, shards |
| Collapse | middle | a large heap, two low ones, two panels: walked round |
| Blown in | doorway | debris and shards beside the opening, none of it solid |

**What lies about, by kind**

| Kind | Two sets each |
| --- | --- |
| lobby | stanchions pushed askew; dark monitors in shards |
| offices | chairs shoved from the desks; a cabinet emptied into boxes |
| muster | plastic chairs strewn; mugs and a box |
| holding cells | a dragged bedroll; a bin and a stain |
| interrogation | a chair in the corner; a monitor on its cables |
| evidence | three boxes spilled; a box and shards |
| armory | small crates opened out; a rack pulled from the wall |
| lockers | a bench across the floor; a bin and mugs |
| break room | broken mugs; a chair and a stain |
| restroom | a burst pipe's stains; shards and debris |
| corridor | dropped boxes; a bin knocked aside |
| stair core | swept debris; a box and a chair |

**Arrangements**

| State | Arrangements |
| --- | --- |
| Worn | *Leaking roof* (leaks, panels); *Cracked* (crack runs, damp corners); *Left in a hurry* (the kind's own, a dropped light); *Let go* (damp corners, a panel, the kind's own) |
| Wrecked | *Ceiling down* (a collapse, panels, lights); *One side gone* (slumps along one wall, a broken corner); *Blown in* (blown in at doorways, crack runs, a slump); *Fought over* (the kind's own twice, a broken corner, a collapse) |
| Rubble-filled | *Two bends*; *Round the heap* (one bend, 2 m wide); *Tight turns* (three bends, 1.25 m wide) |

- [ ] **Step 1: Write the failing tests:** `Kind_IsOnEveryRoomPiece`; `Arrangements_AreSeveralForEveryState` (three or more); `Kinds_HaveSetsOfTheirOwn` (two each); `Sets_HoldOnlyItems`; and over every room piece × damaged state × 5 seeds: no error or warning in the problems list, every doorway reached from every other, no faults. Worn adds nothing solid except the kind's own things. Wrecked adds at least one heap wherever the room is over 30 m².
- [ ] **Step 2: Run them.** Expected: fail, no such asset.
- [ ] **Step 3: Lay out the sets** with the editor's own edits in `-Check` and fill in the asset.
- [ ] **Step 4: Shoot every room piece in every state from above, two seeds each, and look.** Two shots of the same kind and state must differ at a glance. Move on when they do.
- [ ] **Step 5: Run the whole suite, then commit** "Ship the sets and arrangements that run a room down".

### Task 9: The Wolves

**Files:** Modify `LevelDressing.asset`, `LevelProblems.cs`; create the sets. Test: `LevelShippedDressingTests.cs`, `LevelProblemsTests.cs`.

| Set | Where | What |
| --- | --- | --- |
| Planning table | middle | a work table with a monitor and mugs on it, two plastic chairs, cables |
| Hot corner | corner | a work table with a kettle, hot plate and mugs; a mini fridge |
| Microwave shelf | wall | a cabinet with a microwave on it, a bin |
| Two bedrolls, One bedroll | wall, corner | bedrolls, a mug, a small crate |
| Lamp and cables | wall | a work lamp turned to the room, cables to the wall |
| Watch post | doorway | a barricade to one side of the doorway and a chair behind it |
| Ceiling light | middle | one working ceiling light |

**Arrangements:** *Planning room*, *Sleeping room*, *Kitchen*. Each has a work table, a lamp, an appliance, cables and a bedroll, in different sets and amounts, and one or two ceiling lights by the room's size.

- [ ] **Step 1: Write the failing tests:** each arrangement places all five kinds of thing in every room piece over 30 m²; over every room piece × state × Wolves the checks of Task 8 hold; `Problems_TooManyLights_Warns`: when the lights within one screen of each other need more than the 2048 shadow atlas, a warning names the room and says shadows will turn coarse.
- [ ] **Step 2: Run them.** Expected: fail.
- [ ] **Step 3: Lay out the sets and add the check.** It reads each light's own shadow tier, and counts the scene's look prefabs with the level's lights.
- [ ] **Step 4: Shoot the 12 rooms from the game's camera,** wrecked with and without the Wolves. The lit ones must stand out as somebody's home at a glance, and enemies must still read against the light.
- [ ] **Step 5: Run the whole suite, then commit** "Move the Wolves in".

### Task 10: Docs and hand-over

**Files:** Modify `docs/architecture/level-editor.md`, `docs/architecture/project-history.md`, `docs/architecture/rendering.md` (the light budget), the spec's status line.

- [ ] **Step 1:** Write up states, dressing, claiming, things on things, the brush, and how to add a set, a kind or an arrangement. Empty *Not built yet* of stage 4.
- [ ] **Step 2:** Run `compile_check` and the whole suite. Expected: 0 errors, all pass.
- [ ] **Step 3: Commit** "Document room states".
- [ ] **Step 4:** Whole-branch review by one fresh reviewer, one fix pass, then bring the commits to the user's checkout and confirm that their uncommitted files are byte for byte as they were.

## Left out of this stage

- **Dressing your level for you.** Your 22 rooms stay as they are, and their kind is "plain" until you set it.
- **Flickering lights,** and dark rooms that hide Ruby from enemies: a wrecked room only looks dim.
- **Damage to walls.** A state never breaks a wall or opens one. The damage pieces do that where you choose.
- **Enemies.** The Wolves box adds their things, not officers.
- **Non-box rooms and ceiling heights:** still the spec's follow-ups.

## My calls, open to correction

- States add damage and never furniture.
- Which kinds and states use a thing is said by the arrangements, not on each catalog entry as the spec has it. One place then says what a wrecked office looks like.
- A copy of a dressed room looks like the original until you reroll it.
- Cutting a room smaller drops the dressing left outside it.
- Deleting a table deletes what stands on it.
- Changing a room's kind waits for the next pick or reroll.
