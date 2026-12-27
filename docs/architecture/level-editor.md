# Level editor

Read this before changing the level editor or the builders it calls, and keep it current when you do. The design is
`docs/superpowers/specs/2026-12-26-level-editor-design.md`; the plan that built stage 1 is
`docs/superpowers/plans/2026-12-26-level-editor-core.md`.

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
| 1 to 7 | Select, Room, Wall, Opening, Item, Enemy, Marker |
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
where Play may start (`Level*Tests.cs` in `Assets/Tests/EditMode/`). The mouse, the keys and the panels aren't covered:
check those by hand.

## Not built yet

- **Stage 2, overlays:** enemies' sight, how far a sound carries, who a fight pulls in, where Ruby can hide. They must
  call the game's own code, or they will drift from it.
- **Stage 3, pieces:** stamps of saved rooms and patterns, damage (blast holes, shattered glass, caved-in walls), and
  stand-in art. `LevelClipboard` already carries a selection relative to a corner, which is what a stamp needs.
- **Stage 4, states:** dressing a room as worn, wrecked or filled with rubble, and the Wolves' things.

The Exit, Level Start and Restart markers are placed and shown, but reaching or using them does nothing in the game yet.
