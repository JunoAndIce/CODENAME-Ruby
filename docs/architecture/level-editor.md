# Level editor

Read this before changing the level editor or the builders it calls, and keep it current when you do. The design is
`docs/superpowers/specs/2026-12-26-level-editor-design.md`; the plans that built it
are `docs/superpowers/plans/2026-12-26-level-editor-core.md` (stage 1),
`docs/superpowers/plans/2026-12-27-level-editor-overlays.md` (stage 2),
`docs/superpowers/plans/2026-12-27-level-editor-pieces.md` (stage 3) and
`docs/superpowers/plans/2026-12-27-level-editor-states.md` (stage 4).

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
| 1 to 9, 0 | Select, Room, Wall, Opening, Item, Enemy, Marker, Ask, Stamp, State |
| R, F | turn a quarter, mirror: the selection, or in Item and Stamp mode what is about to be placed |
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
| Item | click to place what the palette has chosen, on a table when there is one under it. With **Scatter** on, drag to strew it and Shift+drag to take it up |
| Enemy | click to place, drag to face; Shift+click adds a point to the selected enemy's route |
| Marker | click to place, drag to face; each kind is there once, and placing it again moves it |
| Ask | click the floor to ask Sound and Fight about that point, or an enemy for a fight they start; it changes nothing in the level |
| Stamp | click to put down the piece chosen in the panel |
| State | click a room, Shift+click for more, then pick their state in the panel |

All of them except Escape are Unity shortcuts under *Ruby Level Editor*, and can be rebound.

## The code

All in `Assets/Scripts/Editor/Level/` (assembly `Ruby.Game.Editor`), except `LevelRoot`, which has to be in the scene
and so is in `Ruby.Game`.

| File | Holds |
| --- | --- |
| `LevelPlan` | the plan asset: rooms, walls, paint, openings, items, enemies, markers |
| `LevelEdits` | every change to a plan, each one Undo step; refuses and says why. `.Items` has items and what stands on what, `.States` the dressing of rooms |
| `LevelGeometry` | what follows from a plan: its walls, what is under a point, snapping |
| `LevelCatalog` | the items that can be placed |
| `LevelPiece`, `LevelPieces`, `LevelStamping` | a saved piece; finding and saving them; the chosen one, how it is turned and where a click puts it |
| `LevelDressing` | the asset the states are made of: kinds of room and arrangements |
| `LevelDresser` | what a room's state puts in it, by its seed; it answers, and `LevelEdits` puts it in |
| `LevelRoomFloor`, `FloorBox` | a room's floor as things can still be stood on it: walls, what is there, the ways to keep open |
| `LevelRubble` | the rubble-filled room: its ways first, then the heaps |
| `LevelScatter` | the brush |
| `LevelRebuild` | finds a scene's plan, builds it under the root, keeps the two in step |
| `LevelProblems`, `LevelBuildProblems`, `LevelLights` | what is wrong with the level; which lights share a screen |
| `LevelTool`, `LevelPlacing`, `LevelDrawing` | the tool: selecting and keys, the drawing modes, what it draws |
| `LevelOverlays`, `LevelPalette`, `LevelStatePanel`, `LevelHeaderNote` | the panels, and the note on a built object's Inspector |
| `LevelPlay` | Play and Play from here |
| `LevelAi`, `LevelAiOverlay` | which AI overlays are on and when each is worked out; the Level AI panel and the drawing |
| `PlayGrid` | the scope in which the edit-mode grid answers as in play |
| `LevelSightMap`, `LevelEars`, `LevelRoomView` | the answers: sight and hiding, sound and fights, ways out and long views |

The building itself is `PoliceStationBuilder`, shared with the older menu builders: `.Level` (a plan's groups),
`.Import`, `.NewLevel`, `.Catalog`, `.StandIns` (the simple props), `.Life` (what the Wolves live
with, and litter) and `.Damage` (broken walls).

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
- **An item says what it stands on and whose it is:** the item under it, and the room whose state laid it, if one did.

**A scene has one plan at most.** The plan names its scene. With two plans naming one scene, nothing is built and the
warning lists them, because picking one would be a guess.

## Pieces

**A piece is a part of a level saved by name, to stamp into any level:** rooms with their walls, doors and items, a few
crates, or a change to a wall. It is an asset holding a copied selection (`LevelClipboard`), under
`Assets/Prefabs/Level/Pieces/`. **A stamp is a copy.** What it put down belongs to the level from then on, and changing
the piece later changes no level.

- **Stamping:** Stamp mode (9), pick a piece, click. Its ghost follows the cursor in the colours of a plan, and turns
  red with the reason beside it where a click would be refused. All of it goes in as one Undo step and is selected
  afterwards. The ghost stays away from the spot it was just stamped on, or it would call its own work in the way.
- **A stamp goes in whole or not at all.** It is refused over another room, over part of an opening that is there, and
  where it would leave an opening, its own or one already there, that the builder can't cut: across two kinds of wall, or
  with a wall or the end of a room behind it partway along. **A door stamped exactly on one of the same kind joins it,**
  which is how two rooms stamped side by side come to share one. On one of another kind it is refused.
- **It lands with its rooms on the half metre,** or its walls when it has no room, whatever hangs outside them.
- **Your own:** select what you want, type a name in the panel and press **Save as piece**. It goes under *Yours*.
  Markers are left out, with a message, because a level has one of each.
- **Changing one, shipped or your own:** stamp it on free ground, change it there, select all of it and save it under the
  same name. The panel asks before it replaces, and the piece keeps its file and its heading. A wall piece stamped on a
  wall that was there leaves only what it added selected, so saving that over it is refused: it would lose its wall. So is
  an opening selected without the wall it is in.

**A wall piece is a change to a wall,** such as a blast hole: walls on one line and no room of its own. Within a metre of
a wall it lies down on it, turned to suit, and slides along until it is wholly on it. There, R swaps its two sides, since a
quarter turn would only take it off the wall. One longer than the wall is refused with both lengths. Away from any wall it
builds its own.

**What ships:**

| Heading | Pieces |
| --- | --- |
| Rooms | Lobby, Offices, Muster, Holding cells, Interrogation, Evidence, Armory, Lockers, Break room, Restroom, Corridor, Stair core. They bring no enemies |
| AI patterns | Loop, Blind corner, Long hall, Cover pocket, Lure corner, Glass gallery. Each brings its enemies |
| Damage | Blast hole, Caved-in stretch, Rubble heap, Wrecked wing |

**A pattern is proved, not only drawn.** `LevelShippedPieceTests` stamps each one and asks the overlays' own code whether it
does what it is for: the cover pocket hides her near its middle, the long hall sees her all the way but in its alcoves, both
doors of the loop let her out. A pattern changed so that it no longer works fails its test. The same file holds every piece
to standing without problems, turned and straight, with nothing in a wall and every room reachable.

**A piece of items only is measured by their middles,** having no walls to go by. That is why the rubble heap's four
heaps are laid out evenly: an uneven one would land to one side of the cursor and leave a gap in the corridor.

## Room states

In State mode, click a room and pick **Intact, Worn, Wrecked** or **Rubble-filled**, and tick **In use by the Wolves** for
what they brought. The two are separate halves: changing one leaves the other as it lies.

- **Dressing is ordinary items in the plan,** put there in one Undo step. Nothing is made up while building, so what is
  drawn is what is played.
- **A state adds damage. It never takes furniture away,** moves it or breaks a wall. Damaged walls are pieces.
- **Each room keeps the seed it was laid by.** Picking the state again, or **Reroll**, takes a new one: another arrangement than
  the room has, and one that few other rooms have.
- **Kind** says what the room is for, and so what lies about in it. It shows the next time the room is laid out.
- **A room made smaller loses the dressing on the floor it gave up,** and what the new wall would go through. A copied room keeps its dressing as it lies.

**Anything you touch is yours.** Moving, turning or editing a dressed item claims it, and no reroll replaces it or takes it
away. What stands on it stays the room's and goes at the next reroll, unless
the table went to another room: then it is yours too, or a change to one room would clear a table in another. Something placed by hand on a state's
table claims the table, or a reroll would pull it out from under.

**No state may shut a way.** Before anything is laid, `LevelRoomFloor` works out which doorways, open sides, posts, route
points and markers can be walked between. A set that would part two of them, stand in a doorway or cover something is tried
elsewhere, and left out when nothing works. What was left out is a note in the problems list, with the reason. An arrangement
that can't be laid at all, because a set or a catalog entry is missing, is an error, and the panel says so at once.
It works from the plan alone, so nothing has to be built first. `LevelProblems` still judges the built level.

**A rubble-filled room is ways with rubble round them.** The ways are laid first, from every way in to one shared place and to
all that was there, bent where the room allows. Then heaps fill what is left, from the walls inward. Low heaps line the ways, or
the gaps between large ones would let a body cut every corner. Reroll lays the Wolves' things before the rubble, which
would otherwise leave them no floor.

**What you and the Wolves have on the floor is looked after:** nothing is laid over it, collider or not. That goes for debris
you scattered as well, so a room you strewed thickly takes little rubble. Cables, cracks and stains are flat and may be covered, and
ceiling lights hang over things.

### Changing what the states look like

**A new look is a new arrangement or set, never code.** They are in `Assets/Prefabs/Level/LevelDressing.asset`, edited in the
Inspector.

- **A set** is a piece of items only, in `Assets/Prefabs/Level/Pieces/Sets/`, saved **with its back to the south**. Draw it on free
  ground, save it as a piece, and move its file there with *Category* set to `Sets`. Sets are listed in Stamp mode as well.
- **An arrangement** is one way for a room to be in a state: the state, or *Wolves*, the kinds it suits (none means any),
  and its parts in the order they are laid. **What needs the most room goes first.** A part has sets to choose from, where they go (Wall,
  Corner, Doorway or Middle) and how many, by the size of the room. *Or Else* is for where none of the others fit. A rubble-filled
  one also has how often its ways bend and how wide they are.
- **A kind of room** is a name and the sets that only make sense there. A part with *The Kinds Own* draws from those.

`LevelShippedDressingTests` lays every arrangement in every shipped room and fails when one leaves a problem, so run it after a
change.

| State | Arrangements |
| --- | --- |
| Worn | Leaking roof, Cracked, Left in a hurry, Let go |
| Wrecked | Ceiling down, One side gone, Blown in, Fought over |
| Rubble-filled | Two bends, Round the heap, Tight turns |
| The Wolves | Planning room, Sleeping room, Kitchen |

## Things on things, and the brush

**A small thing placed over a table stands on it,** at the height of the prefab's top. The catalog says which entries can
stand on things. What stands on something moves, turns, copies and is deleted with it. When a
reroll takes a table away, what you put there yourself has claimed that table, so both stay.

**Scatter** is a tick box in Item mode, with how many for each square metre and how wide a strip. One drag is one Undo step, and
what it lays is placed by hand like any other item. It takes only what nobody can bump into: anything solid strewn about would shut
ways nobody meant to shut. Shift+drag takes up only the chosen kind.

## Broken walls

Two kinds of wall and one kind of opening. They are painted and placed like the others, and the damage pieces are made of them.

| Kind | Bodies | Sight and bullets | Drawn as |
| --- | --- | --- | --- |
| Shattered (wall) | pass, anywhere along it | pass | teeth along the bottom, shards, stubs of the frame |
| Caved in (wall) | stopped | stopped | stumps in a bank of rubble, 1 m thick, so it takes floor from both rooms |
| Blast hole (opening) | pass | pass | broken edges, with what came out strewn on both sides |

**What blocks is one plain collider or none; the broken shapes are only drawn.** Nobody snags on a chunk, and the grid reads
a damaged wall as simply as a whole one. The shapes are seeded by the wall's own place, so a rebuild never moves a stone.

**An opening does nothing in shattered glass or open wall,** which is open already. The problems list warns of one.

## The catalog and the stand-ins

The catalog (`Assets/Prefabs/Level/LevelCatalog.asset`) lists what Item mode offers. Many entries are **stand-ins:** plain
shapes in `Assets/Prefabs/StandIns/` for things nobody has modelled yet, made to be told apart from straight above. They
carry no insignia. **To use a real model, change the prefab in place:** its GUID stays, so every level that uses it shows
the new one.

- **Make Missing Catalog Prefabs** makes only what the catalog lacks. A prefab that is already there is taken as it is.
- **Remake All Catalog Prefabs** builds every one again **over whatever was changed by hand**, real models included, so it
  asks first.

Both are under Tools > Ruby > Level Editor.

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

**Too many shadowed lights on one screen is a warning.** They share one shadow texture, and when it is full Unity
halves every shadow at once. The check takes the worst screen the game's camera can show, counting the scene's own look prefabs
with the level's lights. See the budget in [rendering.md](rendering.md).

**What a room's state left out is a note,** and what it couldn't lay for a fault in the dressing an error. Both are kept with
the room in the plan, so they outlast a reload.

**Items inside each other are a warning only when one of them can move.** Physics throws the two apart as Play starts: a
Medium Crate left in a Huge one sent it 6 m up, and enemies tried to walk to it there. The colliders themselves are
compared, so crates side by side or turned past each other are fine. A caved-in
wall counts too, because it is wider than the wall it was and can take in what stood against that.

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
where Play may start (`Level*Tests.cs` in `Assets/Tests/EditMode/`), saving and stamping pieces (`LevelPieceTests`), every
shipped piece (`LevelShippedPieceTests`), things on things and claiming (`LevelOnTopTests`, `LevelClaimTests`), the states and
their floor (`LevelStateTests`, `LevelDresserTests`), every shipped arrangement in every shipped room
(`LevelShippedDressingTests`), the brush (`LevelScatterTests`), and the overlays' answers and passes on small built
floors (`LevelSightTests`, `LevelEarsTests`, `LevelRoomViewTests`, `LevelAiTests`, `PlayGridTests`). Whether an overlay's
answer matches what enemies then do is a play-test. The mouse, the keys and the panels aren't covered:
check those by hand.

## Not built yet

All four stages of the design are built. Left for later: rooms that aren't made of boxes, ceiling heights, flickering lights,
and dark rooms that hide Ruby.

**The shadowed-lights warning knows only the straight-down camera** (`LevelLights.Screen`, its Size and peek written in). A tilted
view shows more floor, so in a map that uses one the warning can miss a screen with too many. It has to take the screen from
the map's own view once there is one.

The Exit, Level Start and Restart markers are placed and shown, but reaching or using them does nothing in the game yet.
