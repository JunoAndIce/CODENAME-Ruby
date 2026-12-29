# Precinct Floor 1: floor plan and art plan

Date: 2026-12-27. Status: waiting for the user's approval; nothing is built.

![The floor plan](../../design/precinct-floor-1/column-station.png)

The drawing is to scale and is the floor plan. This page says what it means, and what the drawing can't show. Points
marked *(call)* are Claude's, not the user's, and are open to change.

## Why

The first real level of the prototype. It has to show off the enemies' AI, and look like a real police station that
belongs in this city and no other. The user's words:

- "I want something that resembles an actual police building."
- "Not fully circular, but like a mix. It's also built into the architecture of the entire city... There's a reason why
  it's still structurally intact, but there's a lot of damage."
- "Offer a lot of ways for Ruby to drop aggro."
- "When one enemy gets aggroed, every enemy on the map can see them... makes the level just really hard."

## Goals

- **A station you can read:** public rooms by the street, staff rooms round them, custody in the middle.
- **Easier by the street, harder toward the middle.** Near the door Ruby can slip away. Deeper in she has to fight.
- **A fight stays local.** Starting one never wakes the floor.
- **The city shows in the building.** You can tell what the city built from what the police built.
- **The Wolves live here.** It is run down, but someone has the power on.
- **Kill every enemy, then reach the lift.** This is the manual's planned goal for a floor.

## Not goals

- The cutscene, the level's start trigger, the restart point and what the lift does. They stay markers.
- What glass does in a fight, and doors that open and close. Both are still parked.
- Final models. Everything is a stand-in, with no insignias.
- Rector, Taka and Julian's things. None of them is on this floor, and nothing here points to Taka *(call)*.
- The current sketch in `PrecinctFloor1Level.unity`. It isn't the basis for this floor, and it isn't changed.

## What would make it a failure

- It feels like a generated layout, or like a copy of another game's station.
- The rooms are dressed alike, so the player can't tell where they are.
- It is too dark to read bullets, enemies or a grapple node.

## The idea

**The round middle is one of the columns that hold up the city above,** and the freight lift between slum levels runs
through it *(call)*. The police built round the column and against the city's wall. The bombs broke what the police
built. What the city built held, which is why the station still stands.

| | City structure | Police station | City pipes |
| --- | --- | --- | --- |
| Where | back wall, column, four buttresses, columns on the street | every other wall | both sides, and through the bombed wing |
| Shape | thick, curved | thin, straight | fat and round |
| Damage | grime and scorching, never a hole | cracks, blast holes, smashed glass, collapse | one has burst |

**The rule that follows: no blast hole ever goes through city structure.** Ways into the column are gates.

## The floor

About 77 m wide and 68 m deep, plus the street. North is the city's wall.

| Room | State | Wolves | Enemies | What it is for |
| --- | --- | --- | --- | --- |
| Street | worn | | 2 officers | the tutorial, as today; the front of a station on a slum street |
| Entry, lobby | worn | | 1 rusher walking a loop, 1 officer | glass front, so she is seen coming and can see in; exits on both sides |
| Front desk | worn | | 1 officer | behind glass; one smashed pane is a way through |
| Security check | worn | | 1 shotgun officer | scanner and turnstile, the only guarded way in |
| Report room | worn | | none | a quiet side room to lose them in |
| Interrogation 1 and 2 | worn | | 1 officer | glass between them, now smashed |
| Offices | worn | | 1 officer | desks to break sight |
| Briefing | worn | yes | 2 officers | planning table; glass wall to the offices |
| Squad room | worn | yes | 4, one with a carbine | the big fight; one buttress and the tables for cover |
| Armory | intact | yes | 1 officer | guns for anyone disarmed, theirs or hers |
| Lockers | worn | yes | 1 officer | beds and lockers |
| Generator | worn | yes | 1 officer | where the power comes from, tapped off the city |
| Burst pipe | wrecked | | 1 officer | the way back into the ring past the rubble |
| Fallen offices | rubble-filled | | none | tight and broken, no long views |
| Ruined waiting room | wrecked | | none | the quiet way round, straight off the lobby |
| Ring corridor | worn | | 2 officers on patrol | joins everything |
| Booking | intact | yes | 2, one with a shotgun | first room inside the column |
| Cells | worn | | 1 officer | bars: seen through, not walked through |
| Evidence | intact | yes | 1 officer | shelves of seized goods |
| Loading | intact | yes | 2, one with a carbine | last fight, in front of the lift |

That is 26 enemies; the current level has 20 *(call: a starting number, to be tuned by playing)*.

### Slipping away

- **The curve hides her.** An officer sees 15 m. Hugging the inside of the ring, Ruby is out of sight of one standing in
  the middle of it from about 11 m. At each buttress the ring narrows to 2 m, which cuts the view again.
- **Route 1:** lobby, report room, interrogation 1, ring, front desk, and back to the lobby.
- **Route 2:** lobby, ruined waiting room, fallen offices, burst pipe, ring, loading.
- **Route 3:** cells, ring, briefing, offices, interrogation 2, interrogation 1, where it meets route 1.
- **Rubble shuts the ring on the east,** so going all the way round means going through the bombed wing. A ring patrol
  walks that whole circle, so nobody turns and walks back over the same ground.

### Keeping fights local

The column's 1.5 m walls, the ring and the solid walls between rooms separate the fights. These are the limits the
Fight view in the level editor must show *(call)*:

| A fight that starts in | Pulls in at most |
| --- | --- |
| the lobby | 4 |
| any side room | 3 |
| the squad room | 7 |
| a room in the column | 5 |

A room that goes over gets a solid wall in place of glass, or a post moved, before anyone is removed.

### What it shows of the AI

| Behaviour | Where |
| --- | --- |
| Seeing through glass, not through walls | street, lobby, security check |
| Going to look at a noise | report room, ruined waiting room |
| Covering the ways out when they lose her | the ring and its gates |
| Searching a room properly | offices, fallen offices |
| Working round her cover | squad room |
| Going for a gun when disarmed | lockers and armory |
| Patrolling | lobby, ring |

## The art plan

This builds on the [2026-12-23 art direction](../../specs/2026-12-23-prototype-art-direction.md). Its palette, readability
rules and story beats stand. Where the two differ, this page wins: the building, the daylight and the street changed.

### Light

- **There is no sun.** It is the bottom of the city. The overhead light every level has now drops to a faint, cold fill,
  just enough to read bodies and bullets by. Lamps and signs do the rest.
- **The station is the brightest thing on the street,** because the Wolves have power.
- **Light says who is there.** Rooms the Wolves use are lit and warm. Rooms they left are dim, with one light at most.
- **Shadows of pipes fall across the street and lobby** from pipes above the camera. The pipes themselves are never
  drawn, because they would hide Ruby.
- At most three shadowed lights a room, and the editor's warning for too many on one screen stays clear.

| Area | Light |
| --- | --- |
| Street | dim; magenta and cyan sign spill; the station's glass front glows onto the sidewalk |
| Public rooms | flat, tired white, some panels dead |
| Staff rooms | warm amber lamps, cables run to them across the floor |
| Bombed wing | nearly none: spill from next door, one work lamp by the burst pipe |
| Ring | spaced cool pools with dark between, one at each buttress |
| Custody | cold, low white; a small violet glow on the E-Blocker cabinet |
| Lift | the one steady bright light in the column, so the way out reads from the gate |

### Surfaces

- **City structure:** one dark, heavy grey with wide panel seams and rivets on its top edge. Used for nothing else.
- **Station:** the pale walls and mid-grey floor there are now, with cracks and patches.
- **Pipes:** dull brown metal with collars. Never orange, which is a crate.
- **Street:** wet asphalt, a sidewalk, grates, and sheds and beat-up houses pressed against both sides.

The colour rules are unchanged: no red on floors or in light, nothing small, round and bright on a floor, no flicker in
a room with a fight.

### What each room says

| Room | The thing you remember |
| --- | --- |
| Street | a police front squeezed between sheds, gang tags and squad marks crossing each other out |
| Lobby | the lit wall of fallen officers with May in the middle, the one cared-for thing in there |
| Report room | trays overflowing, nothing filed |
| Interrogation | one chair under one lamp, a scuffed ring on the floor round it |
| Briefing | the table with the city's territories, one border freshly redrawn |
| Squad room | beds, a kitchen corner and planning tables between old police desks |
| Generator | thick cables running out of it, across the floor, into every lit room |
| Bombed wing | the pipe that came through the wall, and the waiting room seats still in rows under the dust |
| Booking | the board of gang arrests, every one "found on suspect" |
| Cells | an old service way cut through the column at the back of one cell |
| Evidence | far too much of it: cash, implants, guns tagged by gang |
| Loading | cargo with no markings, waiting for the lift |

## How it gets built

### Approaches

1. **Curved walls in the level editor** *(picked, call)*. The user draws and changes the column, its gates and its glass
   like any other wall. It is the most work, and every later level in this round city gets it too.
2. **The column as one finished prefab** to stamp. Quicker, but each moved gate would need Claude, and the user
   wants to shape the level by hand.
3. **Curves faked with small straight steps.** No new work, but the edges look like stairs and bodies snag on them.

### What the editor needs

- **Curved walls:** a centre, a radius, a start and an end, and a thickness. Every wall kind, doorway and blast hole
  works on them. Undo, copy, pieces and the problems list treat them like straight walls.
- **Angled walls,** for the buttresses and for the walls between cells.
- **A "city structure" wall look,** and a problem listed when a blast hole is put in one.
- **Rooms with a curved edge.** The game keeps a room as rectangles, and searches and the overlays read those. A curved
  room is filled with thin rectangles worked out from its walls. The player never sees them.
- **No change to pathing.** The grid tests real wall shapes already.

### Order

Each step ends with the user looking at it.

1. Curved and angled walls in the editor, with tests.
2. The empty floor in a new scene: walls, gates, glass and holes. Walk it.
3. Enemies and cover. Check the Sight, Hiding, Sound and Fight views, then play it.
4. Room states, the Wolves' things and furniture.
5. Light and surfaces.
6. The street.

## Constraints

- A new scene and a new plan. The user's `PrecinctFloor1Level.unity` and its plan stay as they are.
- `CLAUDE.md` applies throughout: no silent fallbacks, no hand-edited scene files, enemies are they/them.
- Every doorway is at least 2 m wide, apart from the 1.5 m cell doors. Every room has two ways out, apart from the lift
  and the single cells.
- Fights stay readable: enemy bullets must be easy to see in the dimmest room that has a fight.

## Left to the builder

Exact furniture positions, posts and patrol points, lamp positions, the thickness of the thin rectangles, and how the
curved walls are drawn and joined, as long as the drawing's rooms, routes and gates hold.
