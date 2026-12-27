# Pathing

Read this before changing pathing, and keep it current when you do. The grid, the navigator and steering come from
the rebuild branch; the scratch floods, area resolution and ground searches below serve this game's enemies (hearing,
searches, flanks, takedowns), which stayed. There is no A\*: a bounded flood answers every walk an enemy makes.

`Assets/Scripts/Pathing/` (assembly `Ruby.Pathing`, references Core) replaces Unity's NavMesh. Shared goals (the chase)
flood one field for the whole floor; a walk to a point or an area floods a field of the walker's own.

## Bake order

`PathGrid` bakes in `Start` at execution order -40, so the enemies' room index (built in `Intel.Start`) and every
query made in a later `Start` find it baked. A query before the bake throws, rather than answering from an empty grid.

**In edit mode nothing bakes it by itself.** `Bake` is internal, and `AssemblyInfo.cs` opens it to the EditMode tests and to
`Ruby.Game.Editor`, where the level editor bakes to check a level as it is drawn (see [level-editor.md](level-editor.md)).
Props join the grid in their own `Start`, so an edit-mode bake has walls and fixtures but no props.

**`PlayGrid`** (in the level editor) is a scope in which that bake answers as in play, for the editor's overlays. It lists
the grid in `PathGrid.All`, which edit mode doesn't, and marks the props at rest (`GridObstacle.MarkAtRest`), so a shout
stops at a crate in a doorway. Leaving the scope undoes both. Nothing else in edit mode should see props on the grid.

## The grid

**[PathGrid.cs](../../Assets/Scripts/Pathing/PathGrid.cs)**, one per floor. Floors are independent; each grid owns a
Height band (3 m) above its position, and `PathGrid.At(point)` finds the baked grid whose area and band hold a point.
Place it at floor height; it is axis-aligned round its position.

It is **baked at Start**, after `Physics.SyncTransforms()`, so every collider is in place and no one sees an unbaked
grid. A cell is **blocked** when an agent-sized capsule (Agent Radius 0.35 m, from Floor Clearance 0.1 m up to Agent
Height 2 m) standing at its centre overlaps anything static. That keeps routes off walls and never counts the floor.
The capsule's band is never under two radii tall, as no capsule can be, and **every static test spans that one band**:
the old box test used Agent Height alone, so with a low agent it missed a shelf just above it and opened the cell under
it as tight.
**Static means no Rigidbody, or a kinematic one**: dynamic bodies are skipped, and props that should block carry a
`GridObstacle` (below). `IsOpenSpot(position)` is that one test. **Agent Radius must match the enemies' capsule
radius**, and doorways need about 1.5 m or more.

**The layout is read once, at bake:** where the grid stands, Size, Height, Cell Size, Agent Radius, Agent Height, Floor
Clearance and Corner Margin. Every index, footprint and query (`Covers`, `IsOpenSpot`, `CellToWorld`, a prop's marks)
uses the baked copy, so an Inspector edit in Play can't re-lay the cells under marks props already made, and a prop is
unmarked under the layout it was marked under. Editing any of them while playing logs one warning naming what changed
(`OnValidate`). `Covers` and `IsOpenSpot` work only after the bake and throw before it, rather than answer from a
layout that doesn't exist yet.

**The bake skips empty floor.** Most of a floor is open, and testing every cell cost one capsule query each. The bake
first tests 8 × 8 blocks of cells with one box that holds every capsule any of their test points would stand. An empty
box proves all 64 cells open and their test points clear, so only blocks near geometry are tested cell by cell. On the
TestFloor scene (160,000 cells at 0.25 m) that took the bake from 51 ms to 14 ms with identical cells. A query that fills
its 32-hit buffer never counts as empty, because a static collider could be among the hits it dropped. With
`RUBY_DEBUG_LOGS` defined, the bake logs (through Core's `DebugLog`, so Pathing references Core) its time, how many blocks were empty, and its blocked and tight cell counts.

Every walkability and cost query names a **`PropRule`** (below). There are no overloads that default to one, so a
caller can't forget which rule it means.

### Tight cells

A body fits through any gap over twice Agent Radius (0.7 m), but the centre test only opens a gap that holds a cell
centre at least Agent Radius from both sides: anything from 0.7 m to 0.95 m at 0.25 m cells, depending on where the gap
falls against the lattice. In the old game a corridor Ruby walked down, hugging the wall past a row of crates, read as
sealed, and hunters gave up the fight each time. Halving the cells fixed it and lagged the game badly.

Instead each cell is tested at `PropLayer.SampleSide` squared points (5 × 5, 5 cm apart at 0.25 m cells, a lattice that
runs on evenly into the next cell). A cell whose centre is blocked but which has a point where a body touches nothing
is **tight**: walkable, clearance 1, and it keeps its **fit point**, the open point with the most open neighbours,
nearest the centre on a tie, so a body stands in a lane's middle. Any straight gap from about 0.75 m opens. Routes will
steer at `StandPoint(cell, rule)`: a tight cell's fit point, otherwise its centre. A gap under 0.7 m stays shut: Ruby
doesn't fit it either.

Static points are measured once per cell (`StaticMask`), with one box and one capsule query for most cells: nothing
near, or a wall within Agent Radius minus the points' reach. Only the cells between pay a query per point. That happens
at bake for cells whose centre a wall blocks, and lazily when a prop first covers an open cell. Cells in an empty block
are known clear without a query.

### Corner Margin and clearance

A second field, baked after the cells and redone around a prop when it comes or goes, holds each cell's
**clearance**: its distance in cells (diagonals count 1) to the nearest cell whose centre is blocked, or the grid's
edge, capped at `MarginCells + 1`. Corner Margin is 0.5 m, rounded up to whole cells (2 at 0.25 m). Clearance counts
from tight cells' blocked centres too, so a tight cell opening doesn't pull the margin closer to walls where there is
room. A third field, **`Best`**, holds the highest clearance within `MarginCells` of each cell: the room a route there
could have had. It is baked as a separable max (a row pass, then a column pass).

Routes will pay **`WallPenalty`, (Best − clearance) × Wall Cost** (20, against 10 for a straight step):

- In an open room `Best` is the cap, so routes keep half a metre off corners and run down the middle of doorways
  instead of hugging a jamb.
- In a corridor the middle line has the best clearance there is and pays nothing, so **a corridor costs its length**.
  The old game's first charge, (MarginCells − clearance + 1) × Wall Cost, made a one-cell corridor cost 3× its length at
  0.5 m cells and 5× at 0.25 m, which is why smaller cells made enemies avoid corridors.
- It is a cost, not a block: a gap too narrow for the margin is still walked, down its middle.

`MarginCells` is read once at bake with the rest of the layout, so a Corner Margin change takes effect on the next
Play.

## Props

**[GridObstacle.cs](../../Assets/Scripts/Pathing/GridObstacle.cs)** goes on a physics prop (crate, barrel, table). It
marks per-cell **counts**, not flags, because props overlap and one leaving mustn't unblock a cell another still
covers. A resting prop marks its **core** (the agent radius round each collider, as walls get), a **skin** ring Prop
Skin (0.15 m) further out, and the **test points** it covers, so a lane between it and a wall still opens as tight
cells. Its marks go in a **`PropMarks`** it hands back unchanged to unmark, whatever its weight or motion has become
since. Each mark re-fits the cells it touched, redoes clearance and `Best` around them, and bumps the changed rule's
version.

- It finds its body in **`OnEnable`, not `Awake`**. It runs in edit mode, where a script reload enables it again without
  waking it, and what `Awake` found would be gone.
- It marks once it **rests**: under Rest Speed (0.2 m/s, spin included as the speed its corners sweep at) for Settle
  Time (0.01 s, one step at 100 Hz). A resting prop asleep costs nothing per step; one that creeps re-marks once its
  footprint shifts half a cell.
- **Light** is the Rigidbody mass under the grid's **Shove Limit** (20 kg), weighed at each mark. A light prop on the
  move keeps marking its core as Forceful shove cost, re-marking each half cell, so a hunter shoving it keeps weighing
  pushing on against going round. A heavy prop on the move (thrown, knocked) marks nothing.
- It unmarks when disabled. It runs in edit mode (`[ExecuteAlways]`) only so that disabling it there unmarks it as in
  play: the EditMode tests drive it by hand through `MarkNow`, and edit mode never steps `FixedUpdate`.
- **A prop on no grid warns once** (outside every grid's area or Height band), and again only after it has been back on
  a grid and left it. The old game once returned silently, so a crate placed off the grid never blocked and nothing
  said why.
- **A prop lying flat still blocks**, however thin: the footprint tests against the floor, not Floor Clearance. A table
  flipped onto its 6 cm top used to count as floor.

### Prop rules

Calm walks must leave a room's props where they are, and hunters may shove light ones aside, so the grid keeps a
**`PropLayer`** per rule, with its own counts, fits, clearance and `Best`:

- **Careful** (calm walks): every resting prop's core blocks, whatever it weighs, and its skin is marked.
- **Forceful** (hunts): a heavy prop is the same; a light one's core is marked as shove cost and blocks nothing, so a
  hunter goes through a crate only when going round costs more.
- **The skin is a cost, not a wall.** A route with any other way keeps its gap; a lane only skin leaves open stays open.
- **Versions are per rule** (`VersionFor(rule)`). A light prop on the move bumps only Forceful: in the old game one
  shared counter made every calm walker on the floor re-plan while a crate slid.
- The **limit is per floor**, because every hunter on a floor shares its routes.

## The gizmo

The grid draws **Gizmo Rule**'s layer as one texture on one quad, a texel per cell, plus one mesh of teal markers at
tight cells' fit points ([GridOverlay.cs](../../Assets/Scripts/Pathing/GridOverlay.cs), editor-only). It refills only
when the layer's version or the draw settings change, at most five times a second. A cube per cell issued tens of
thousands of draws on every repaint and lagged the Editor whenever the grid was selected.

| Colour | Cell |
| --- | --- |
| Red | static geometry |
| Orange | a prop that blocks under the rule |
| Teal square | a tight cell's fit point |
| Pale orange | a prop's skin |
| Blue | a light prop a hunter would shove (Forceful) |
| Yellow | open, and pays the wall penalty |
| Green | open, with Show Open Cells |

Yellow marks the cells that pay `WallPenalty`. The old game painted every cell within Corner Margin of a wall, so a
corridor's free middle line showed yellow although routes pay nothing there.

## Routes

### Solid cells and the snap

A cell is **solid** when its centre is inside static geometry (baked with a 0.01 m probe up the agents' band) or inside
a resting prop (`PropMarks.Solid`, counted). Anything hugging a wall stands in a cell the margin blocks, so starts and
goals **snap** to walkable ground within a couple of rings (`NearestWalkable`, `SnapRadius` 2). The snap is a
breadth-first search that never enters a solid cell nor squeezes diagonally between two, so a point pressed against a
wall snaps to its own side. In the old game, taking the nearest walkable cell whatever lay between once snapped a
guess through a wall, 107 m away by path.

**A sound gets down off what it sits on** (`GroundRound`, for a flood that keeps off no walls). A sound on top of a
crate, or placed inside the crate or cabinet it struck, starts in solid cells, and the snap never leaves them, so it
reached no one. When the snap finds nothing, the bodies at the point (on a Rigidbody, moving or kinematic, within half
a cell or straight below it) are taken as what the sound is on. A Dijkstra by plain path length crosses only their
cells (each cell's centre tested inside them at their mid-height), then up to `SnapRadius` open but unwalkable cells past
their edge, never another solid cell nor diagonally between two. Every walkable cell it meets is a start, with the way
down already behind it, so the sound is heard all round the crate and the way down comes off its range. An Immovable
crate is baked as a wall, but it has a body, so it counts. A route's goal never does this: it has one cell to stop
at.

### Step costs, cached

For each cell, each rule's layer keeps:
- `Moves`: a bit per move `CanStep` allows. A diagonal needs both side cells walkable.
- `StepCost`: what stepping onto the cell costs. That is the wall penalty, plus **Prop Skin Cost** (60) on a prop's
  skin, plus **Shove Cost** (30) on a light prop under Forceful.

Floods and descents read these two arrays instead of deciding three cells' walkability for each of eight neighbours.
They are filled at bake. Around every prop's marks they are redone over the clearance box, grown by `MarginCells` plus
one cell; a moving light prop redoes only its core's costs. **Anything new that changes walkability or a step cost
must refresh them there**, or floods read stale moves while `CanStep` answers the new ones.

### Connected areas

Each layer labels its walkable cells' connected areas along `Moves` (`SameArea`). A read between two areas fails at
once, where a search would explore everything one side reaches. Labels are rebuilt whole at the first ask after
walkability changed (`WalkVersion`), never patched: a prop leaving can join two areas.

### Flow fields

**[FlowField](../../Assets/Scripts/Pathing/FlowField.cs)** is Dijkstra from one goal, read by any number of walkers.
Routes pay the step costs, but the flood is bounded by **plain path length** (Max Flow Distance, 90 m), never the
penalised cost, so wall costs can't shorten how far a chase reaches.

**Floods are lazy.** `Flood` plants the goal, and each read settles cells in cost order until the one it asks about is
final, keeping the frontier for the next read:
- While the grid is unchanged since the flood, answers are exactly a full flood's.
- A prop marked between is read by the cells settled after it.
- A read in another connected area fails at once, but only while the grid's version still matches the flood's, so a
  crate landing on the goal can't turn away a reader the flood still reaches.

**The step:**
- It descends steepest, then looks up to 8 cells along the descent and aims at the furthest in line of sight, so
  walkers go straight rather than in an eight-way staircase.
- That line keeps the lowest clearance the descent walked (capped at `MarginCells + 1`), so it keeps the margin where
  there was room, and only a gap's middle through a gap.
- The aimed point is checked against real shapes and steps back while refused. The first step is always taken.
- `atGoal` marks the step into the goal cell, where the descent stops rolling ahead and a walker must treat it as a
  point to reach.

**The chase field is shared** per floor, target and rule (`PathGrid.FieldToward`), so a chase costs one flood however
many follow it. It re-floods when the target changes cell or the rule's version changes, at most every 0.2 s. A re-bake
drops every field.

### Lines and real shapes

`HasLineOfSight(from, to, minClearance, rule)` walks the exact cells a segment crosses. It skips the first, where the
walker stands, which is often clearance-blocked. Through a corner, both side cells must pass.

`HasClearLine` asks each cell for its `Best`, the room the wall penalty doesn't charge for. Near the goal it ramps down
to the goal cell's clearance plus the cell's Chebyshev distance from it, so a goal by a wall can be walked straight to
while the rest of the line keeps its margin. `Clearance` reads a skin or shove cell as at most 1, so a line asking for
room never cuts through either: the route's costs decide that.

Cells only approximate shapes, so `HasClearShape` sweeps one capsule across the agents' band at Agent Radius + Prop
Skin:
- A prop that blocks routes under the rule refuses the line, unless the capsule starts inside it.
- A static hit refuses it only if a plain-radius cast hits static too, since walls get no skin.
- Characters, moving bodies and props a hunter would shove are ignored.
- A full hit buffer warns once per grid.

### Jams

A light prop a hunter shoves into a wall would be pushed forever. The walker's push rule reports each press
(`GridObstacle.NotePressed`). Pressed for **Jam Window** (0.5 s) while moving less than **Jam Distance** (0.1 m), the
prop jams and counts as heavy for **Jam Time** (3 s). It is re-marked heavy, so Forceful routes go round and shape
checks refuse a line through it. `MarkNow(now)` ends the jam and re-marks it light.

### Areas, routes and spots

**[GridArea](../../Assets/Scripts/Pathing/GridArea.cs)** is a patch of floor: a circle, or a rectangle lined up with X
and Z, so it can fill a room or run along a corridor. Only X and Z count. `Span` is a circle's diameter or a rectangle's
longer side.

**[PatrolRoute](../../Assets/Scripts/Pathing/PatrolRoute.cs)** is a serialized list of `PatrolPoint`s (each an area and an
optional pause, below 0 meaning the walker's own) with a `PatrolMode`:
- **Loop** goes round in order.
- **Random** picks uniformly any point but the one they stand on and the one they came from. With two points that
  leaves only going back.
- **Ping Pong** walks to the end and back (`Next(index, cameFrom, ref direction)` keeps the direction). The modes keep
  their saved numbers (Loop 0, Ping Pong 1, Random 2), so routes already in scenes keep their mode.
- `Wanders` is true for a route of exactly one point at least `WanderSpan` (4 m) across.
- `NearestIndex` is the nearest centre, flat.

`PathGrid.RandomSpotInArea(area, from, minDistance, rule, out spot)` floods from the area's centre (snapped) without
leaving the area or crossing a blocked cell, so an area drawn across a wall is wandered on its centre's side. It picks
uniformly among stand points at least `minDistance` from `from`, by reservoir sampling in one pass.

`PathGrid.NearestReachable(from, point, maxDistance, rule, out spot)` is the walkable cell nearest `point`, within
`maxDistance`, in the same connected area as `from`: for a goal tucked where no path goes.

For the enemies' searches and hearing:
- `FloodFrom(source, maxDistance)` floods a scratch Careful field from a source, with no wall penalty, so hearing and
  calls measure true path length through doors rather than straight lines through walls. A source on a body starts
  from the floor round it (above); `FlowField.Carrier` names the body. Read it with
  `FlowField.TryGetDistance(point, out metres)`, which never floods again, and `CollectReached(points, metres)`.
  `Generation` counts floods, so a reader can tell its field was reused for another source.
- `ResolveArea(area, approachFrom, rule, out cell, out point)` is where a walker should stand to have reached an area:
  a walkable centre itself, else the walkable cell nearest an occupied centre, on the walker's side among near ties.
  False when nothing in the area is walkable.
- `CollectGround(from, spacing, inside, rule, into)` lists reachable stand points about `spacing` apart for which
  `inside` holds: a room's search points.
- `Reaches(from, point, rule)` is true when both ends snap to ground in one connected area.

### The navigator

**[GridNavigator](../../Assets/Scripts/Pathing/GridNavigator.cs)** walks any
[IPathAgent](../../Assets/Scripts/Pathing/IPathAgent.cs): it plans, the agent steers. `ChaseTo(target, speed, now)`:
- Within 0.5 m of the target, or in its goal cell, it stops: Arrived.
- A straight line clear in cells (`HasClearLine`) and in shape is steered along, as a point to reach, braking for its
  length. The shape answer is cached for 0.2 s while neither end moves 0.25 m, and dropped when the agent's rule
  changes.
- Otherwise it takes the field's step.
- **No silent fallbacks:** on no grid, with the target on another floor, or with no step (walled off, past the bound),
  it stops the agent and warns why, once per distinct reason in an episode of failing, so a chase and a walk taking
  turns as sight flickers warn once each. Any step taken ends the episode. The texts name no positions, which creep
  and would make every failure new.

`WalkTo(point, speed, now)` walks to a fixed point on a flow field of the navigator's own, one kept per rule (calm walks
and hunts take turns, and a new field is four grid-sized arrays): the same bounded lazy flood, with the same line-then-field steering as the chase, shared through one follow method.
- **Flooded again** when the point moves to another cell, the floor or rule changes, or the walk resumes after a gap
  of more than 1.5 physics steps. After a gap, the agent is no longer where the walk left off.
- **A targetless field floods its goal again when its grid changes,** at most every 0.2 s, so a crate shutting the
  doorway turns the walk away.
- **Blocked:** when the route left to walk (path length from the field, `FlowField.TryGetDistance`) hasn't shrunk by
  0.1 m within the agent's `StuckTime`, it returns Blocked and leaves the decision to the caller. Path length rather
  than straight-line distance, so a detour round a wall's end never reads as stuck.

`ChaseTo(target, speed, now, getClose)` with `getClose` set is the hunt's chase toward a spot no path reaches (Ruby
on a crate, behind a fence): when the field has no step it **approaches** instead, walking to the nearest reachable
ground within 1.5 m of the spot, and warns once that it is approaching rather than reaching. Without `getClose` it
fails as above.

`WalkToArea(area, speed, now)` walks to the area's centre, but Blocked anywhere inside the area counts as arrived (and
stops), so a centre someone else stands on can't stall a patrol. `TryNearestReachable(point, out spot)` is
`NearestReachable` from the agent within 5 m. For the enemies' jobs:
- `FindGroundNear(point, preferred, out spot)` returns a `GroundFound`: the point itself; else the reachable one of
  `preferred` (ground the caller trusts, such as a flood's cells) nearest the point; else the nearest reachable ground
  as the crow flies, which can lie past a wall, so the caller checks it; or None.
- `PickSpotInArea(area, minDistance, out spot)` is `RandomSpotInArea` from the agent, Careful.
- `TryFindSpotAway(awayFrom, step, out spot)`, for giving ground: of the spots `step` metres off in eight directions
  with a clear line, the farthest from `awayFrom`. False when none gains distance: cornered.
- `FailureReason` says why the last walk failed, for the state that reads it.

`FlowField.CollectReached(points, metres)` spreads a whole bounded flood and lists every reached cell's stand point, for the
hunt's guess; it walks every cell, so callers ask once per flood.

`Corners` gives the route for the debug line.

### Steering

**[Steering](../../Assets/Scripts/Pathing/Steering.cs)** is the turning maths:
- `TurnToward` turns a flat heading at most so many degrees about Y. A zero direction means no turn, so a body on its
  point keeps its facing.
- `SpeedToFit` caps speed so a full-rate turn still reaches a point instead of orbiting it, never below a tenth of the
  speed.

How enemies use them is in [enemies.md](enemies.md).

## What's tested

[PathGridTests.cs](../../Assets/Tests/EditMode/PathGridTests.cs) bakes small floors built by
[TestFloor.cs](../../Assets/Tests/EditMode/TestFloor.cs), far from the origin, and checks:

- **The bake:** open floor, walls and their radius, a 0.8 m gap opening as tight with its stand point on the middle line,
  a 0.65 m gap staying shut, a corridor's free middle, the open room's margin, the height band, and dynamic against
  kinematic bodies.
- **Culling changes nothing:** `CulledBakeMatchesIsOpenSpot` compares every cell's centre with `IsOpenSpot` on a floor
  with walls in some blocks, one across a block's edge, and both kinds of body. With the cull's box shrunk it fails.
- **Props:** a resting prop blocking under both rules, a light one as Forceful shove cost, skin as a cost, overlapping
  props keeping shared cells, a disabled prop unmarking, the off-grid and no-solid-collider warnings, a flat prop, and
  a moving light prop bumping only Forceful's version.
- **The layout holds from the bake** (`LayoutHoldsFromTheBake`), and **a shelf just above a low agent still blocks**
  (`ShelfJustAboveALowAgentStillBlocks`).
- **Route data:** the snap not crossing a wall (with the solid rule off, it does), step costs for skin and shove, the
  caches matching fresh answers with a prop marked and the bake's after it leaves, walled-off areas joining when a
  doorway clears, skin reading clearance 1.
- **Lines, shapes and jams:** the skipped start cell, no squeeze through a corner, the clear line's margin and its ramp
  to a goal by a wall, a brushed table refusing a calm line but not a hunter's past a light prop, and a pressed crate
  jamming and freeing.

[FlowFieldTests.cs](../../Assets/Tests/EditMode/FlowFieldTests.cs) checks:
- a route round a wall, and lazy reads matching a spread flood;
- a corridor walked rather than avoided, and the plain-length bound;
- the walled-off read, and the shared chase field following its target.

[NavigatorTests.cs](../../Assets/Tests/EditMode/NavigatorTests.cs) checks:
- the clear line, the field step, and arriving;
- a sealed target warning once, and the chase going on once it opens;
- a target on another floor, and `Steering`.

[PatrolRouteTests.cs](../../Assets/Tests/EditMode/PatrolRouteTests.cs) checks areas, the loop's order, Random never
repeating or going back (and going back with two points), which routes wander, and the nearest point. Its routes are
filled through `JsonUtility`, the way a scene fills them. `PathGridTests` adds spots staying inside on the centre's
side, failing when none is far enough, and the nearest reachable ground. `NavigatorTests` adds a walk round a wall, a
moved point, a doorway shut mid-walk, Blocked after Stuck Time, and an area walk arriving beside a taken centre;
`FlowFieldTests` adds `CollectReached` staying in the bound.
[PathingTests.cs](../../Assets/Tests/EditMode/PathingTests.cs) checks the scratch flood (and a sound on a crate, on an
Immovable one, on one against a wall, and inside a wall), `ResolveArea`, `CollectGround` and `Reaches`; `NavigatorTests` also checks the approach toward a target with no path, ground near a
point, and a spot away from a threat.

How routes look on a real layout is the grid check-in's job, with the gizmo.
