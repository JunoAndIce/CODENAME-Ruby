# Level editor

Read this before changing the level editor or the builders it calls, and keep it current when you do. The design is
`docs/superpowers/specs/2026-12-26-level-editor-design.md`; the plans that built it
are `docs/superpowers/plans/2026-12-26-level-editor-core.md` (stage 1) and
`docs/superpowers/plans/2026-12-27-level-editor-overlays.md` (stage 2).

A level is drawn by hand in the Scene view, from straight above, and the scene is built from the drawing. **The drawing
(the plan) is the original; what stands in the scene is made from it and made again.** The game reads nothing from the
plan: a built level is plain scene objects, and the only trace of the editor in it is `LevelRoot`.

## Using it

- **A new level:** Tools > Ruby > Level Editor > New Level…. It copies the template scene's machinery, makes a plan with
  one room and Ruby's start in it, adds the scene to the build list and turns the tool on.
- **An existing one:** open the scene and pick **Level Editor** in the Scene view's tool bar. A scene that no plan names
  says so in the Level panel.
- **Precinct Floor 1** was imported from the web planner's `plan.json` into `PrecinctFloor1Level.unity`. The import
  refuses to run while its plan exists, because it would replace what was drawn since.

Things land on the half metre. **Ctrl** makes it a quarter, and **Ctrl+Shift** lets go of the grid.

| Key | Does |
| --- | --- |
| 1 to 8 | Select, Room, Wall, Opening, Item, Enemy, Marker, Ask |
| R, F | turn a quarter, mirror: the selection, or in Item mode the item about to be placed |
| Backspace | delete, as the panel's Delete button does; in Enemy mode, take back the last route point |
| P | play with Ruby starting under the cursor, this once |
| Escape | drop the drag, then the selection, then the mode, then the tool |
| Copy, paste, duplicate, delete | Unity's own, whatever keys they are on |

| Mode | Mouse |
| --- | --- |
| Select | click, Shift+click to add, drag a box, drag a selected thing to move it |
| Room | drag a room; with one selected, Shift+drag adds to it and Alt+drag cuts it |
| Wall | drag along a wall to paint its kind, or over open floor to build one; past a wall's end it only paints, and says what it left out |
| Opening | click a wall for the usual width, or drag along it for another; click one already there to select it, and Backspace removes it |
| Item | click to place what the palette has chosen |
| Enemy | click to place, drag to face; Shift+click adds a point to the selected enemy's route |
| Marker | click to place, drag to face; each kind is there once, and placing it again moves it |
| Ask | click the floor to ask Sound and Fight about that point, or an enemy for a fight they start; it changes nothing in the level |

All of them except Escape are Unity shortcuts under *Ruby Level Editor*, and can be rebound.

## The pieces

All in `Assets/Scripts/Editor/Level/` (assembly `Ruby.Game.Editor`), except `LevelRoot`, which has to be in the scene
and so is in `Ruby.Game`.

| File | Holds |
| --- | --- |
| `LevelPlan` | the plan asset: rooms, walls, paint, openings, items, enemies, markers |
| `LevelEdits` | every change to a plan, each one Undo step; refuses and says why |
| `LevelGeometry` | what follows from a plan: its walls, what is under a point, snapping |
| `LevelCatalog` | the items that can be placed |
| `LevelRebuild` | finds a scene's plan, builds it under the root, keeps the two in step |
| `LevelProblems`, `LevelBuildProblems` | what is wrong with the level |
| `LevelTool`, `LevelPlacing`, `LevelDrawing` | the tool: selecting and keys, the drawing modes, what it draws |
| `LevelOverlays`, `LevelPalette`, `LevelHeaderNote` | the panels, and the note on a built object's Inspector |
| `LevelPlay` | Play and Play from here |
| `LevelAi`, `LevelAiOverlay` | which AI overlays are on and when each is worked out; the Level AI panel and the drawing |
| `PlayGrid` | the scope in which the edit-mode grid answers as in play |
| `LevelSightMap`, `LevelEars`, `LevelRoomView` | the answers: sight and hiding, sound and fights, ways out and long views |

The building itself is `PoliceStationBuilder`, shared with the older menu builders: `.Level` (a plan's groups),
`.Import`, `.NewLevel` and `.Catalog`.

**An edit goes one way:** the tool calls `LevelEdits`, which changes the plan and marks the groups it touched, and
`LevelRebuild` builds those groups. Nothing changes the scene directly, or the next rebuild would throw it away.

## The plan and its units

**Rooms, walls and openings are whole numbers of ticks, a quarter metre each,** which is the `PathGrid`'s cell. Two edges
on one line are then exactly equal. With metres, a wall shared by two rooms could be two walls a hair apart, with a crack
that sight goes through. Items, enemies and markers are in metres, so they can stand anywhere.

- **A room is one or more rectangles.** An L is two. Rooms can't overlap, and an edit that would make them is refused.
- **Walls aren't stored.** They follow from the rooms' outlines, so where two rooms touch there is one wall. Only
  partitions are kept (`LevelWall`).
- **A wall's kind is paint,** kept by tick. No paint means solid. Paint and openings whose wall is deleted go with it, in
  the same Undo step, or they would come back in the next wall drawn there.
- **Room kind, state and the Wolves flag are kept but change nothing yet.** They are for stage 4.

**A scene has one plan at most.** The plan names its scene. With two plans naming one scene, nothing is built and the
warning lists them, because picking one would be a guess.

## Rebuilding

**The groups are Shell (floor, rooms and walls), Items, Enemies and Markers, and each is built on its own.** An edit has
to show at once, and moving a crate has no need to build every wall again. Measured on Precinct Floor 1: Shell about
14 ms, Items 5, Enemies 30, Markers up to 170. Past half a second a rebuild warns. The floor is the Shell's and reaches as
far as whatever stands furthest out, so an edit that changes the plan's bounds builds the Shell too.

**Ruby and the grid are moved, not made.** Ruby stands on the start marker and the `PathGrid` is sized to the plan. The
camera, lights, `Intel` and everything else outside the root are left alone.

**The scene can fall behind its plan,** after an undo or a reload. Undo takes back the plan and not the scene, and it
takes back the plan's own list of changed groups too. So the root keeps the revision it was built from, and any
difference builds everything again. Saving the scene saves the plan with it.

**When nothing could be built** (a prefab every level needs is missing), the scene keeps its old revision and the plan its
changed groups, so the next build makes up for it.

**Built objects are locked** (`HideFlags.NotEditable`), so nobody makes a hand edit that the next rebuild loses. A scene
file drops that flag from prefab instances, so the lock is put back whenever a scene opens, scripts reload or Play ends.

**A light or a look prefab placed by hand goes outside the four groups:** beside them under the root, or anywhere else in
the scene. No rebuild touches it there. `LevelRoot` keeps a record of what was built, so something dropped into a group is
told apart from it, and the next rebuild moves it out to the top of the scene and warns with its name. A level saved
without that record is rebuilt whole, with a warning, because nothing in it can be told apart.

**Taking over an old scene:** the first build in a scene that already has a level lists what it would remove and asks.
What no builder made, such as `Lobby Lighting`, is moved out to the top of the scene and kept.

## Problems

One list, worst first. A click frames the place. It has two sources:

- **What the build couldn't make,** such as an unknown item, or a rusher, which
  the game doesn't have yet and is built as an officer. Only a build can say, so
  it is kept by group in `LevelBuildProblems`, which outlives a script reload.
- **What it made that won't work in play:** the exit out of reach, something standing in a doorway, an opening that
  isn't wholly on one wall, rooms over each other, an item or an enemy outside every room, an item inside another, an
  enemy on ground they can't walk.

**Items inside each other are a warning only when one of them can move.** Physics throws the two apart as Play starts: a
Medium Crate left in a Huge one sent it 6 m up, and enemies tried to walk to it there. The colliders themselves are
compared, so crates side by side or turned past each other are fine.

**The second kind bakes the grid,** through `PathGrid.Bake`, which is internal to `Ruby.Pathing` and open to this
assembly (see [pathing.md](pathing.md)). A bake takes 100 to 140 ms, too long for every edit, so the list refreshes half
a second after the last one. A script reload empties it, and the panel says "Not checked yet" until the tool has checked
again. The check must not lean on anything a build leaves behind in `PoliceStationBuilder`, which the reload empties too.
Props aren't on the grid in edit mode: they join it at Start. So **a way blocked only by
crates counts as open.**

## Overlays

The **Level AI** panel switches on five views of what the enemies make of the level. They write nothing: not the plan, the
scene or an asset. What is on and the asked point live in `SessionState`.

| Overlay | On the floor | In the panel |
| --- | --- | --- |
| Sight | blue where an enemy at their post would notice Ruby | how many enemies, and how many walk a route |
| Hiding | bright green: a pocket. Pale green: out of view for now | the two greens |
| Sound | amber out to where it carries, fading; hearers ringed | how far it carries and how many hear it |
| Fight | a line from each enemy to whoever they bring in, solid at once and dotted later; dim rings for who hears only the shots | how many it pulls in, how many of them at once, how many more hear the shooting |
| Rooms | a mark at each way out, orange when it is the only one; the longest view | on the room: its ways out, and its view when longer than View Range |

**They ask the game's own code, never a copy of its rules:** `EnemyVision` for sight and what hides her,
`HidingPocket.IsBehindObject` for pockets, `FloorReach` with `StimulusRules` and `Intel.SpeechRange` for what carries. An overlay
with a rule of its own would drift from the game and mislead. Where a rule couldn't be called, the game got a small seam it
goes through itself (`EnemyVision.WhatHides`, split out of `WhatHidPlayer`; `EnemyVision.SeesMate`, out of `EnemySenses.JoinSeenMate`). The numbers come from the enemies and the
`Intel` in the scene.

Three meanings that aren't obvious:

- **A pocket** is within `Intel`'s Pocket Reach of the object that hides it and out of every line within View Range,
  whichever way they face, so it holds in a fight. Pale green is behind a back, behind a wall, far away, or in a crate's long
  shadow, where the game doesn't say she ducked behind it, and one step by an enemy may undo it.
- **At once and as it spreads.** An enemy joins when a mate tells them of Ruby, or when they see a mate fire: in view, with a
  clear line, and near enough along the floor to hear the shot, which carries further than a shout. They join at once, but
  call out and shoot themselves only when *they* see her (`EnemyAwareness.UpdateKnowledge`). So the first ring is certain,
  and every later one depends on her being seen.
- **A fight at a point** means Ruby standing there. It starts with whoever would notice her, and with nobody to notice her
  there is no fight. **Hear the shooting** is who hears a shot and sees nobody fire: they come looking and don't join.

**What they leave out:**

- **Patrols.** Everyone is asked where they stand in the drawing. The panel says how many walk a route.
- **Rooms' behaviour maps,** which can tell enemies to ignore a sound they hear. The panel says so when a room has one.
- **Who only hears the shots of someone who joins later.** Hear the shooting counts from the starters' posts and Ruby's
  point.
- **Enemies brought by seeing a mate grabbed, thrown or killed,** and anything that comes of enemies moving.
- **A room other rooms sit under** (Floor Plan, laid over the whole level) isn't a room to get out of or into. The hierarchy
  says so, not `RoomIndex.Holds`, which misses it in a level with one room of the same size.

**A way out** is a stretch of floor that leads to another room. Floor no room covers counts when another room can be reached
over it, so a door onto an unnamed corridor is a way out and one into a walled-off pocket isn't. Crates in the doorway don't
count against it: the problems list reports those.

**When they are worked out.** The grid has to be baked first, so an edit clears the way for the problems list's bake, and
`LevelProblems.Changed` starts the passes. The rooms go first, then the map, in slices of 8 ms per editor update. The answer
for the asked point has an update of its own, because it puts the props on the grid (`PlayGrid`, see
[pathing.md](pathing.md)) and they can't stay there between updates: the problems list judges the bare bake. On Precinct
Floor 1 everything takes about 0.4 s in all, with one update near 40 ms for the answer and one near 25 ms as the passes
start. Anything newer drops a pass that is half done, and each pass keeps the scene it began with.

The map keeps the size and place its grid had (`CellLayout`), so the last one still shows right while a bigger floor's is
worked out.

**What doesn't start them again:** an object moved by hand in the scene, or a number changed in the Inspector (`Intel`,
`StimulusRules`, an enemy). They catch up at the next edit.

**No overlay may be red,** which is Ruby's colour. Enemies' sight is the enemies' blue.

## Play

**Play from here never touches the scene.** The point is kept in `SessionState`, which outlives the script reload on the
way into Play, and is forgotten as it is read. It is refused off the level or where something solid stands.

**When Ruby dies, the restart loads the saved scene:** she starts at the level's own start, not at the cursor, and unsaved
edits are missing. Playing with unsaved changes warns of that. The restart also needs the scene in the build list, which is
why New Level and the import add it.

## Unity's habits that shaped the code

- **A script reload keeps the chosen tool but doesn't call `OnActivated`.** Keys, handlers and the plan are gone, so the
  tool turns itself back on from its first `OnToolGUI`.
- **`EditorApplication.delayCall` waits while the Editor is in the background.** A tool that seems not to have noticed a
  scene change may only be waiting for its window.
- **Escape can't be a shortcut,** so it is a key event.
- **The `PathGrid` and `Room` gizmos draw over the whole plan,** so the tool switches them off and puts them back when it
  is left.

## What's tested

EditMode tests cover the plan's geometry, every edit and its undo, the catalog, the build, the import, the problems and
where Play may start (`Level*Tests.cs` in `Assets/Tests/EditMode/`), and the overlays' answers and passes on small built
floors (`LevelSightTests`, `LevelEarsTests`, `LevelRoomViewTests`, `LevelAiTests`, `PlayGridTests`). Whether an overlay's
answer matches what enemies then do is a play-test. The mouse, the keys and the panels aren't covered:
check those by hand.

## Not built yet

- **Stage 3, pieces:** stamps of saved rooms and patterns, damage (blast holes, shattered glass, caved-in walls), and
  stand-in art. `LevelClipboard` already carries a selection relative to a corner, which is what a stamp needs.
- **Stage 4, states:** dressing a room as worn, wrecked or filled with rubble, and the Wolves' things.

The Exit, Level Start and Restart markers are placed and shown, but reaching or using them does nothing in the game yet.
