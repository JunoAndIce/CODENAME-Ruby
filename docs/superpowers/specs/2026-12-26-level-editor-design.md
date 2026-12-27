# Level editor: design

**Status:** approved by the user 2026-12-26, with the recommended stage order (core, overlays, pieces, states). Stages 1
(core), 2 (overlays) and 3 (pieces) built 2026-12-27; how they work is in `docs/architecture/level-editor.md`

## Why

The user designs levels by hand and is proud of it. Their Pokémon fan game was built in RPG Maker XP, and its levels
are what they're proud of. Two things fail them now:

- **Hand editing is too slow.** They tried laying out Precinct Floor 1 in the web planner. Doing that for every level of
  the game would take too long.
- **Handing layouts to the AI makes generic levels,** and they won't take that.

They have never made a top-down shooter level. They have ideas and need to find out quickly whether each one works.

In their words: "I want to be able to build the map with like bigger pieces", and the builder "needs to be really good at
just like letting me fulfill my vision on it."

The first use is Precinct Floor 1, redesigned to show off the enemy AI, with many ways for Ruby to drop aggro. The
forecourt stays the tutorial.

**Success:**

- The user lays out a floor of Precinct Floor 1's size in an evening, from big pieces.
- They rearrange it freely.
- The overlays show them where a fight will spread and where Ruby can hide.
- They play it in one click.
- The result looks like their level, not a generator's.

## What it is

A level editor inside the Unity Editor. It works in the Scene view, looking straight down as the game's camera does. Each
level is a plan asset. The editor draws and edits the plan, and every change rebuilds the level in the open scene from it.
Overlays run the game's own sight, sound and pathing code, so what they show is what the enemies will do.

## Goals

- **Big pieces first:** rooms, stamped room pieces, AI patterns and damage. Fine placement comes after.
- **Hand placement of anything, at any time,** including inside a stamped piece or a dressed room.
- **Room states:** click a state, then adjust.
- **See the AI before playing,** through overlays that use the game's own rules.
- **Play at once,** from the start or from any point.
- **No work is ever lost quietly.**

## Non-goals

- Generating layouts, in whole or in part. The editor dresses a room only when the user picks a state for it.
- The cutscene, the level-start trigger and the restart point. Each is placed as a marker only, flagged "not wired yet".
- What glass does in a fight. That question is parked: bulletproof, or breakable too. The editor records each glass kind,
  and the game treats them all as it treats glass today.
- Dark rooms cutting enemy sight. That is later enemy work. Dim rooms only look dim for now.
- Doors that open and close. Doorways stay gaps, as in the game today.
- More than one floor per scene.
- Changes to the web planner or to TestPrecinct's code builder. Both stay as they are.
- Final art. Everything new is a stand-in.

## Anti-goals

- **Generic levels:** layouts made by rules, or rooms dressed the same way room after room.
- **Silent loss of work:** a hand edit overwritten without warning, or anything in a plan or an import dropped without a
  warning that names it.
- **Overlays that disagree with the game.** An overlay that copies a rule will drift from it, so overlays call the
  game's code.
- **A slow editor:** any change that takes seconds to show.
- **Insignias, logos or real branding** on stand-in art. The artists own those.

## Constraints

- **CLAUDE.md applies throughout.**
  - No namespaces.
  - Assemblies depend one way only: the editor goes in `Ruby.Game.Editor`.
  - No silent fallbacks.
  - Visual children carry no colliders. Masses come from `Weight`.
  - Inspector work goes to the user or through the Unity CLI. Scene YAML is never edited by hand.
- **Generated levels are plain scene objects.** The game and builds read nothing from the plan at run time, so the plan
  and the catalog are editor-only.
- **The game's numbers are fixed by the game, never by the editor.**
  - Sight: a 135° cone, 15 m View Range, a 2.5 m Close Radius, cut by anything solid except characters and `SeeThrough`.
  - Speech: `Intel.SpeechRange`, 9 m along the floor.
  - Sounds: loudness from `Assets/StimulusRules.asset`, currently gunshot 20, impact up to 20, whip 5.
  - The grid: `PathGrid` at 0.25 m cells.
- **The grid bakes only in play mode** (`PathGrid.Start` → `Bake`, internal, visible only to the EditMode tests). The
  overlays need a bake in edit mode, so `Ruby.Game.Editor` needs a way in.
- **The colour rules hold.**
  - Ruby is red, enemies blue, enemy bullets amber, walls black.
  - Imm crates are charcoal, Small crates cyan.
  - No red on the floor.
  - Glass has no highlights.
  - No flicker in fight rooms.
  - Flat floor items stay under 1 cm.
- **Never recompile or toggle Play while the user is playing** in that Editor.

## Approaches

1. **Make the web planner more robust.** It sketches fast in a browser, but every look at the real result is an export
   and a rebuild. Its overlays would be copies of the game's rules, which drift.
2. **A level editor inside Unity (picked by the user).** It edits the real scene, its overlays run the game's code, and
   Play is one click. The cost is more editor code to write and keep, and the work moves into Unity.
3. **Both: sketch on the web, finish in Unity.** That means two tools and two formats to keep in step.

## What the user decided

- **Bigger pieces.** The map is built from large stamped parts, not only single items.
- **"Click a state, then adjust, but also let me place by hand too."**
- **The editor lives inside Unity.**
- **Stand-in art may be made, if it's simple** (chairs, cups) and carries no insignias. Real artists replace it.
- **For Precinct Floor 1:**
  - Near the front door, rooms let Ruby slip away. Deeper in, they make her fight.
  - Damage comes both as a wrecked wing and as damage that shapes routes.
  - The rooms resemble a precinct that was used in the war, bombed in places, run down and dark. The Wolves have taken
    it as their base: a set-up table, some appliances and lights working, power restored.

## The design

### The plan

- **One `LevelPlan` asset per level,** in a folder named after its scene. For Precinct Floor 1 that is
  `Assets/Scenes/PrecinctFloor1/`, where `plan.json` sits now.
- **Plan coordinates are world metres on XZ.** Edits snap to 0.5 m by default, to 0.25 m (one grid cell) with one
  modifier key, and not at all with another.
- **The plan holds:** rooms, walls, openings, items, enemies and markers.
- **Every edit is undoable** through Unity's Undo.
- **Importing:** `plan.json` (version 2) is imported once, so the current Precinct Floor 1 isn't lost.
  - The import converts the old plan's units with its scale, as the current builder does.
  - Anything with no counterpart is named in one warning, never dropped quietly: rector posts, unknown kinds, a
    second floor.

### Rooms

- **Shape:** draw a rectangle to make a room. Add rectangles to it for L, T and U shapes, or remove one to cut a notch.
  Rooms can't overlap. One drawn over another is refused, with a note saying where.
- **Each room has:**
  - a name
  - a kind: one of the room pieces below, or plain
  - a state
  - the "in use by the Wolves" flag
  - a dressing seed
- **Each room becomes a `Room` component** with its rectangles, as the builder makes them now. Searches, the squad's map
  and the overlays read rooms from those components.
- **A corridor is a room of kind corridor,** so room searches stop at its doorways as they do today.

### Walls

Walls follow the room outlines. Where two rooms touch, they share one wall. A wall can also be drawn on its own, for
partitions inside a room. Every 0.5 m segment has a kind, solid by default, and painting along a wall sets the kind of
the segments it crosses.

| Kind | Bodies, bullets, the grid | Sight | Built as |
| --- | --- | --- | --- |
| solid | blocked | blocked | the Wall prefab |
| glass | blocked | passes | the builder's glass wall (`SeeThrough`) |
| frosted or cracked glass | blocked | blocked | glass to look at, no `SeeThrough` |
| shattered glass | open | passes | an empty frame, with shards on the floor as decor |
| bars | blocked | passes | the builder's bars (`SeeThrough`) |
| half wall | as a counter is now | passes (below the eye line) | a low wall, like the front desk counter |
| caved in | blocked | blocked | a rubble bank with a broken top |

Stage 1 builds solid, glass, frosted glass, bars, half wall and open. Shattered glass and caved in come with the damage
pieces in stage 3, because they need its stand-in rubble and shards.

### Openings

Openings sit on a wall and are sized in 0.5 m steps.

- **Doorway** and **double door:** gaps.
- **Blast hole:** a gap with a ragged edge and rubble on both sides. It can be cut into any wall kind. It comes with the
  damage pieces in stage 3.
- **Locked door:** built as wall, with the warning the builder already gives ("there are no locked doors yet").

Each opening must pass the builder's existing "doorway is clear" check.

### Items

- **Each item has:**
  - a catalog entry
  - a position
  - a rotation: 90° steps by default, free with a modifier
  - a mirror flag
  - whether a state made it, and which room's state
- **The `LevelCatalog` asset lists every item.** Each entry gives:
  - its name and category
  - its prefab and footprint
  - its weight class, from `WeightTable`
  - a collider, meaning it blocks bodies and the grid, or decor, meaning no collider at all
  - tall (above the eye line, so it hides Ruby) or low
  - grabbable or not
  - which room kinds and states may use it when dressing
- **Adding an item is a catalog edit, never code.**
- **The first entries are what exists today:**
  - the `Table`, `Crate*` and `Wall` prefabs and the `Station` folder
  - every kind the current builder handles: counter, turnstile, vending, eblocker, scanner, pillar, kiosk, photowall,
    desk, chair, bench, planter, cooler, extinguisher, and the crates

### Enemies and markers

- **Enemies:**
  - Each has a kind (officer or rusher), a post, a facing, a gun from the guns that exist, and an optional patrol
    route.
  - The route is drawn as points and written to `PatrolRoute`, as the game reads it now.
  - The builder's checks still apply: an enemy must stand inside exactly one room, and on walkable ground.
- **Markers:**
  - **Ruby's start:** exactly one per level.
  - **Exit:** where the level ends, as the `exit` kind does in `plan.json`. The reachability check runs from the start
    to it.
  - **Level start and restart point:** markers only, each flagged "not wired yet" in the Inspector and in the problems
    list.

### Pieces

A piece is a saved selection of rooms, walls, openings, items and enemies, kept relative to an anchor.

- **Stamping:** pick a piece from the palette and a ghost follows the cursor, snapped. R turns it 90° and F mirrors it.
  A click places it.
- **Stamps are copies, not links.** Once placed, a stamp is ordinary plan content, and editing a piece later changes
  nothing already stamped. Linked pieces were left out: changing each copy is the point.
- **The user's own pieces:** select anything, choose "Save as piece" and name it.
- **The shipped pieces are made in the editor as data,** like the user's own, and are edited the same way.

The first set comes from what Precinct Floor 1 needs.

**Room pieces:**

- a lobby with stanchion lanes and glass security gates
- interrogation with an observation room behind glass (sight passes both ways for now)
- evidence: a bars cage with shelving
- lockers
- a muster or briefing room
- holding cells
- an armory cage
- an office cluster
- a break room
- a restroom
- a corridor with side rooms
- a stair or lift core: a dead end, or the exit

**AI patterns,** for showing off the AI and dropping aggro:

- **a loop:** two doors onto one corridor, so Ruby can circle round
- **a blind-corner door**
- **a long hall,** longer than the 15 m View Range
- **a tall-cover pocket:** lockers or cabinets to duck behind, inside View Range
- **a lure corner:** a crate placed where throwing it pulls one or two enemies off a door
- **a glass gallery:** a run where they see her but must path round to reach her

**Damage:**

- a blast hole
- a caved-in stretch
- a rubble heap that cuts a route
- a wrecked-wing block: rooms with collapsed walls and rubble

### Room states

- **The states are intact, worn, wrecked and rubble-filled.** "In use by the Wolves" is a separate flag.
- **Picking a state dresses the room,** using rules for its kind and state and the room's seed.
- **Dressing adds real items to the plan,** each marked "from state".
  - Wear and damage add cracks, stains, debris and fallen ceiling panels.
  - Wrecked adds a few rubble heaps with colliders, so the damage shapes routes.
  - Rubble-filled leaves winding ways through the rubble between the room's doorways, which the user then adjusts.
  - The Wolves flag adds the life of a base: a work table, working lamps, an appliance or two, cables and bedrolls. It
    turns the room's lights on.
- **Re-picking or rerolling replaces only the room's "from state" items.** Choosing another state, or Reroll (a new
  seed), leaves hand-placed items alone.
- **Touching an item claims it.** A "from state" item the user moves or edits becomes hand-placed, so a reroll keeps it.
  A deleted one can come back on a reroll, because the reroll generates the room afresh.
- **Dressing never blocks a doorway or the route from start to exit.** An item that would is left out, and the room's
  Inspector says how many and why ("2 items left out: they would block the east doorway").
- **Dressing varies.** Each kind and state has several arrangements, so two rooms of the same kind and state don't come
  out alike.

### Stand-in art

Simple meshes built from primitives, with `Ruby/Toon` materials, saved as prefabs under `Assets/Prefabs/StandIns/`.

- **Blank plates go where signs, insignias or logos would be,** so artists can put a real model into the same prefab and
  every level picks it up.
- **Each prefab has one simple collider on its root,** or none if it is decor.

The first set:

- **furniture:** office and plastic chairs, a folding work table, desks, filing cabinets, lockers, shelving
- **life:** cups, mugs, a kettle, a hot plate, a microwave, a mini fridge, a bin, evidence boxes
- **security:** stanchion posts and belts, security gate frames
- **power:** monitors with dark screens, cables, a work lamp
- **the Wolves:** a bedroll, a barricade
- **damage:** rubble heaps, debris, a fallen light fixture, floor cracks and stains as decals

### Rebuild

- **The editor owns one level root** in the scene and rebuilds everything under it from the plan. It also moves Ruby to
  the start marker, and places and sizes the `PathGrid` to cover the plan. It touches nothing else: the camera, lights, volume, `Intel`, `Pooler`, `CameraFocus`, `PathGrid`,
  and look prefabs placed by hand such as `Lobby Lighting`.
- **A new level starts from the builder's template,** as the builder's `StartFromTemplate` makes one now.
- **Rebuild feels immediate:** under about 0.5 s for a Precinct Floor 1-sized level (78 m square, 23 rooms, about 70
  props and 21 enemies).
- **Hand edits to generated objects never vanish quietly.**
  - Generated objects are locked (not editable in the Inspector or the Scene view), and their Inspector header says the
    plan made them and to edit them in the level editor. A lock means no hand edit is made only to be replaced, which is
    stronger than warning about one after the fact.
  - Deleting a generated object by hand only lasts until the next rebuild, which brings it back.
  - The first rebuild of an existing scene lists what under its root the plan doesn't make, and asks before removing it.
- **Anything the plan can't build is a warning,** naming the thing and where it is, and it is shown in the problems list.
  A missing prefab or an unknown catalog entry are examples.

### Tools

All tools work in the Scene view, as Unity 6 editor tools and overlays. Turning the level tool on locks the view to the
game's: orthographic and straight down, with pan and zoom.

- **Select:** click or drag a box, and Shift to add. Move by dragging, snapped. Copy, paste, duplicate and delete.
  R turns and F mirrors.
- **Room:** draw rectangles; add or cut rectangles.
- **Wall:** paint a wall kind along walls, or draw a wall on its own.
- **Opening:** click a wall, drag to size, pick the kind.
- **Stamp:** a palette of pieces with thumbnails (the builder's preview code already renders some).
- **Item:** a palette from the catalog. Click to place, plus a scatter brush, with a density, for small decor such as
  cups and debris.
- **Enemy:** place a post, drag a facing, pick a gun, click a patrol route's points.
- **State:** click a room, pick a state; Reroll.
- **Markers.**
- **Play:** "Play" from Ruby's start, and "Play from here", which starts Ruby at the cursor for that play only and
  leaves her start marker where it is. Both refuse while the Editor is compiling.

### Overlays

Each overlay can be switched on and off, and each runs the game's own code in edit mode.

- **Sight:** every enemy's cone, cut where the game's sight test cuts it.
- **Sound:** click a point and pick a sound: gunshot, impact or whip. The flood spreads on the `PathGrid` to the sound's
  loudness from `StimulusRules`, and the enemies who would hear it light up.
- **Fight spread:** pick an enemy or a point to see who a fight there pulls in. Speech is chained from enemy to enemy
  along the floor at `Intel.SpeechRange`, and the overlay reads "a fight here pulls in N".
- **Hiding ground:** where Ruby is out of every enemy's sight, with the tall-cover pockets inside View Range marked.
- **Rooms:**
  - each room's number of ways out
  - its dead ends
  - sight lines longer than View Range
- **Problems:** one list of what's wrong.
  - From the builder's checks: exactly one start; start to exit reachable; every doorway clear; every enemy on walkable
    ground and inside one room; everything that was left out.
  - New in the editor: dressing left out, and hand edits about to be overwritten.

## Stages

The user picks the order. My recommendation:

1. **Core.** The plan, rooms, walls, openings, items, enemies, markers, selecting and copying, undo, rebuild, play,
   the problems list and the `plan.json` import. With this alone the user can lay out Precinct Floor 1 by hand with
   today's props.
2. **Overlays.** They are the reason to design inside Unity, and the payoff for a level built to show off the AI.
3. **Pieces.** Stamping, saving your own, the first set, and the stand-ins those pieces use.
4. **States.** Dressing, damage, the Wolves flag and the rest of the stand-in art.

### Ideas from the user to come back to

Raised on 2026-12-26, while stage 1 was being built. Neither is part of the four stages yet.

- **Rooms that aren't boxes.** Stage 1 builds L, T, U and stepped rooms out of rectangles. Angled and curved walls need a
  room outline that isn't made of rectangles, in the plan and in the game's `Room` component, which holds unrotated
  rectangles only. Pathfinding bakes from the built walls, so it takes any shape.
- **High ceilings.** The team's early idea: enemies thrown up toward the camera, and Ruby able to grab things out of the
  air if the player clicks before they are out of range. It is a game mechanic first. The editor's part would be a ceiling
  height per room.

## Left to the builder

These are the builder's calls, within the rules above:

- class names and file layout inside `Ruby.Game.Editor`
- how walls and segments are stored
- how pieces and the catalog are stored
- how generated objects are marked and locked
- how much each rebuild redoes, within the 0.5 s target
- how `Ruby.Game.Editor` reaches `PathGrid.Bake`. One way is the `InternalsVisibleTo` the tests use. Another is an
  editor-facing bake.
- how "Play from here" places Ruby for one play
- key bindings that don't fight Unity's own W, E and R
- the palette and overlay UI

When it is built, the editor gets its own topic doc, `docs/architecture/level-editor.md`, and a row in CLAUDE.md's topic
table. `pathing.md` notes the new way in to the bake.

## My calls

These are mine, not the user's, and are open to correction:

- The plan asset sits in a folder named after its scene, as `plan.json` does now.
- Snap is 0.5 m, 0.25 m or free.
- Rooms can't overlap. One drawn over another is refused.
- Every new wall kind is built from what the game already does. Frosted glass is glass without `SeeThrough`. Shattered
  glass is a gap. A half wall works like a counter.
- Doorways stay gaps, and locked doors keep today's warning.
- Stamps are copies, not links.
- Touching a "from state" item claims it, and a reroll may bring back a deleted one.
- Dressing that would block a doorway or the route is left out, and the room's Inspector says so.
- The plan and the catalog are editor-only.
- Hand-placed look prefabs such as `Lobby Lighting` stay outside the level root.
- The first rebuild of an existing scene asks before removing anything the plan doesn't make.
- `plan.json` is imported, not retired. The web planner stays as it is.
