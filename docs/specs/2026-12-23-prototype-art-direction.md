# Prototype art direction: Precinct Floor 1

Date: 2026-12-23. Status: proposal, nothing built. The story it follows is in
[docs/story/canon.md](../story/canon.md); what is still open is in section 7.

The goal is a station that reads as a place in Parabellum, made only from what the builder can make today or with small
additions: materials, primitives, the models already in `Assets/Models`, flat floor shapes, text, emissive strips and
lights. No new floor or wall assets.

## 0. What the sources say, and where they disagree

Sources: [docs/story/canon.md](../story/canon.md) (the author's account, which comes first),
[docs/story/Parabellum.pdf](../story/Parabellum.pdf) (the lore bible, remade on 2026-12-25 to match the canon),
[docs/story/World Building.pdf](../story/World%20Building.pdf) (older, largely out of date) and
`docs/manual/design-manual.html` section 11.

### What this floor needs from the story

- **This station is one of the buildings Captain Rector owns**, in the lower slums. His squad, the Omega Slumber Wolves,
  is the corrupt one. Rector isn't on this floor, Taka isn't held here, and Julian's things are in another station.
- **Ruby comes in angry, with no real plan.** She wants Taka back, but mostly she wants to kill as many of them as she
  can. The station doesn't need to explain her; it needs to show why she hates it.
- **The squad frames the gangs**, planting weapons and drugs on them as an excuse to fight and arrest them, and the gangs
  fight back dirty. Ruby was used by both sides.
- **Zahra is already dead**, shot in the back of the head by Rector himself. She led the Elephant Squad with Gensha and
  Omara. It polices the middle class and is morally grey.
- **The kingdom fell to a coup**: Parabellum's militia, the Abraxas, recruited in slums like this one with a promise to
  end injustice, and Kino and Bari killed May the commissioner and the king and queen, Lorena and Vincent. Zachary died
  in the coup. The Abraxas is disbanded, and Parabellum now runs the city from behind, under Vex, who likes it lawless.
- **The city after it**: the rich districts are intact, the middle-class districts are wrecked by war, and the slums are
  as poor as they always were. With no one left to check them, squads like Rector's rule with an iron hand. The Gamma
  Hawks, who kept order for the rich, died in the raid on the castle; only Crow survives.

### From the documents, used as settled

- Our civilisation fell when elementalists appeared. Elementalists now run the rebuilt nations. A truce was called but no
  peace signed, and factions still hold grudges (manual).
- Elements are Water, Fire, Air, Earth, Lightning, Light and Dark, with rare combinations (Ice, Flora, Magma, Metal,
  Astral). People born without one are Nulls, often abandoned and looked down on (PDF).
- Cybernetics are legal for weaponry, medicine and upgrades for the rich (manual). Parabellum makes them and supplies
  the police. It began as a hospital owned by Zachary Bellum's parents; Zachary took it into cybernetics and made it
  the kingdom's official supplier. Vex, his understudy, runs it now and carries on his tests on people.
- E-Blockers are a drug that makes an elementalist's blood dormant for a while (PDF).
- The station is in Central City's lower slums. Police there abuse the people they are meant to protect (PDF and manual).
- Ruby's parents were both officers. Her mother, May, ran the Omega Slumber Wolves as their commissioner, and the force
  used her. Rector leads the Wolves now and runs a small empire in the slums. Lyra (Earth) defected from them.
- "United Front", the manual's name for the nation, is a placeholder (the author, 2026-12-25), so it stays off signs
  for now (my call, from that answer).

### Not settled

- Where Taka is held (question 1).

## 1. Art pillars

1. **An old building, reused.** The station is a pre-collapse public building that somebody bolted a new world onto:
   plain plaster, tile and steel underneath, with cables, strips, scanners and terminals added on top. It tells the
   collapse without any text, and it keeps the big surfaces calm so gameplay reads.
2. **The floor is the poster.** The camera looks straight down, so wall faces barely show. Story goes on floors, table
   and counter tops, wall tops and in light. Anything hung on a wall is wasted work.
3. **Colour comes from light and thin lines, never from big surfaces.** This is already the rule in `rendering.md`, and
   it is what lets Ruby in red, the enemies in blue, the bullets and the weight-coloured crates stay readable.
4. **Who paid for it.** Clean, bright, branded things are Parabellum's or the captain's. Broken, patched, dim things are
   what the public gets. The player sees the corruption by walking from one into the other.
5. **The further in, the less pretence.** Outside and public rooms put on a face. Staff and restricted rooms show what
   the squad really does. This doubles as wayfinding in a bigger floor.

## 2. Palette and lighting

### Base

Keep the existing station materials: wall `#e4e3dc`, floor `#5a5c5c`, steel `#9098a0`, pavement `#5a5d66`, black beyond
the building, and the low neutral sun from `BaseLight`. Floors stay mid-dark and low in saturation everywhere. Wall tops
are bright today and outline the rooms well; keep that.

### Colours already spoken for

| Colour | Means | Art may use it for |
| --- | --- | --- |
| Red | Ruby (her hood, as in the story: fix 93 in the fix list) and her bullets | nothing on floors or lights; tiny text or a single status dot at most |
| Blue | enemies | nothing near an officer's size |
| Amber (glowing) | enemy bullets | nothing small, round or glowing on a floor |
| Purple, cyan, green, yellow, orange, then charcoal | crate weights (Tiny to Huge, then Immovable); orange also tables | thin lines, small marks and soft light only, never a box, block or table-sized patch |
| Black | walls | anything; walls are the one surface with no meaning |

Decided on 2026-12-23: Ruby is red and the enemies are blue, reversing the first split (red enemies, lavender Ruby).
The enemy material is blue now, and the same day settled what that left sharing a colour:

- **Bullets.** Enemy bullets have their own amber material (`EnemyBullet.mat`); Ruby's keep the red `Bullet.mat`. Amber
  reads on a dark floor and against both sides' colours, which matters for dodging.
- **Immovable crates** are charcoal, off Ruby's red. A crate that never moves reads close to a wall, which is right.
- **Small crates** are cyan, off the enemies' blue. Cyan sits between purple and green, so the ramp still runs light to
  heavy. The cyan floor lines and lights below stay thin and soft, as the table allows.
- **Walls** are black again. Their material is named `AnchorPost.mat` but it colours every `Wall.prefab`; it had been made
  dark red to go with the red enemies.

Still open: **Ruby's red.** Her stand-in model is textured, so tinting it would turn her skin red too. She needs a red
hood, or a texture edit, before she reads as red.

### Zones

| Zone | Light | Accent | Feel |
| --- | --- | --- | --- |
| outside (forecourt) | dim, with coloured signage spill | magenta and cyan, as the street lights have now | a loud, poor street |
| public | flat, tired white-cyan panels, one of them dead | faded cyan floor lines | a waiting room nobody maintains |
| check | hard white pools at the desk and scanner | a white and black hazard stripe at the line you may not cross | being looked at |
| staff | warm, comfortable | amber lamps | they look after themselves |
| restricted | cold, low, one light per thing that matters | sickly teal-white, with violet Zweilide glow on E-Blocker stock | clinical and unkind |

E-Blockers are violet here because Zweilide is a dark violet liquid in the PDF. Keep the glow small so it isn't read as
a Tiny crate.

### Factions and powers

The PDF gives no colours for squads, Parabellum or elements. All of these are proposals.

| Group | Colour | Shape | Where it appears |
| --- | --- | --- | --- |
| Omega Slumber Wolves (Rector's, once May's; corrupt) | dark navy with a green-lens glow (from the mood board) | a wolf head reduced to three triangles | floor crest in muster, desk plates, locker strips, and painted over the royal seal in the lobby |
| Elephant Squad (Gensha, Omara and Zahra; the middle class; morally grey) | white with a clear sky blue (the board's three officers in blue may be them, unconfirmed) | an elephant head of a few flat shapes over three strokes, one per leader; Zahra's cut short | the threat board, a sprayed-over notice outside |
| Parabellum (the city's real owner now) | clean white with a thin ice-cyan edge | a ring with a gap | kiosk, registry, scanner, E-Blocker cabinet, weapon cases |
| Abraxas (disbanded) | faded black, scrubbed half away | a stencilled mark | old recruiting stencils in the forecourt, a short line about being tired of injustice: the coup took its fighters from these streets |
| Slum gangs | white and faded paint only, never a crate colour | quick tags | the forecourt, where their tags and the squad's marks cross each other out |
| The fallen crown (Lorena and Vincent) | gold, very sparingly, and always worn, covered or broken | a circle of seven points, one per element | the royal seal in the lobby floor under the squad's crest; the royal portrait face down in the watch office |
| Old world | faded paint, off-white and dull ochre | stencilled letters, half covered | exit signs, parking lines, an older department seal |

Elements are told by shape first, colour second: Water a wave, Fire a spike, Air a spiral, Earth a square, Lightning a
zigzag. Each is a few flat quads.

The mood board's purple accents are left off the floor and lights, because purple is the Tiny crate. If you want them,
they belong on the officers' bodies, small.

## 3. How the story shows on one floor

- **The collapse.** The kingdom's royal seal set in the lobby floor, worn gold, with the Wolves' crest painted
  over half of it: the crown fell and the squad took what was left. Faded pre-collapse stencils (NO PARKING in the
  forecourt, FIRE EXIT in the stairwell). Cracked floor patches filled with steel plate. Modern cable runs laid across
  old tile. War damage patched cheaply and never repaired: the slums were always poor, and since the coup nobody comes
  to fix anything here.
- **Everyone grabbing power.** A scorch mark on the forecourt and a patch of frost or cracked earth elsewhere: people
  fight with elements here. A territory map on the muster table, the city split into blocks held by squads, gangs and
  Parabellum, with one border freshly redrawn, and the Gamma Hawks' blocks crossed out: that squad died at the castle.
- **Parabellum's grip.** A licensing queue in the registry with floor footprints and three lanes: WEAPON, MEDICAL,
  LUXURY. The third lane is carpeted and empty. Parabellum's ring is on everything that works: it runs the city now.
- **E-Blockers.** A locked cabinet in holding, injector trays in booking, a dosing chart on the floor of each cell
  position. The stock is larger than the station could need.
- **Nulls.** A small separate bench in the lobby marked NULL, by the restrooms, further from the desk than the others.
- **The two squads.** The muster room's threat board shows the Elephant Squad's leaders, Gensha, Omara and Zahra, as
  targets, with Zahra's card closed out in Rector's hand. An Elephant Squad notice outside has been sprayed over.
- **Ruby between both sides.** In the forecourt the gangs' tags and the squad's marks cross each other
  out, layer on layer: the infighting Ruby was used to keep going.
- **The frame-ups.** Plant kits in the evidence store: bagged drugs and cheap guns, each tagged with the gang it is
  meant to be found on. A booking board of gang arrests, every one marked with the same "found on suspect".
- **The corruption.** An evidence store marked SEIZED with far too much in it: implants in bags, cash, weapons with
  civilian tags. A fee list taped to the front counter (REPORT 40, RELEASE 900). A report room where the report trays
  overflow and nothing has been filed. An office far better furnished than anything the public sees.
- **May.** Ruby's mother ran this squad. The lobby's strip of fallen officers has May at its centre, lit and clean: the
  one cared-for thing in the public rooms, put up by the squad that used her, and the first thing in the station that is
  about Ruby. Place it where the walk in from the door passes it.
- **Rector's building.** His mark on what he owns: at the door, CCPD half scraped off and the Wolves' crest in its
  place. Julian and Taka have no place on this floor; whether it points Ruby anywhere is question 1.

Text should be short, large and readable at 30 x 17 m on screen: capital letters about 0.4 to 0.6 m tall, no more than
three or four words. Anything longer will not be read.

Graffiti outside: two or three short lines (WHO POLICES THEM, NULLS LIVE HERE, a crossed-out wolf). Wording is a
placeholder for your writing.

## 4. Room by room

Every item is flat on the floor, on top of something the plan already places, or a light. Nothing below adds a collider
except where it says so, so the path grid and the fights don't change.

| Room | Build from | Light and material | Story beat |
| --- | --- | --- | --- |
| Forecourt (tutorial) | pavement; painted road lines; graffiti as floor text, gang tags over squad marks; a half-scrubbed Abraxas stencil; scorch patch; a stencil of the old building's name; station name in emissive letters at the door | existing magenta and cyan spill, low | this is a slum street, and the police own the door |
| Vestibule | entry mat with the department seal; cyan threshold strip; STATE YOUR ELEMENT on the floor | one white panel | you are sorted before you're inside |
| Lobby | existing benches and pillars; the royal seal under the squad's crest; queue lines; NULL bench; photo wall (on the back wall, right of the screening door) turned into a lit strip of fallen officers on a low shelf, May at its centre; one broken planter | tired panels, one dark; faded cyan; one clean light on May | public face, poorly kept, except where the force honours itself |
| Restrooms | stall lines and basins from thin boxes on the floor; a puddle quad; small graffiti | one flickerless dim panel | nobody cleans what the public uses |
| Report room | existing tables or stools where the plan has them; scattered paper quads; full trays on table tops | warm lamp, half off | reports go nowhere |
| Implant registry | Parabellum kiosk (exists); three floor lanes; footprint marks; the ring emblem; a round sign model | clean ice-white spot, brightest public room | Parabellum's counter is the only new thing |
| Front desk | counter (exists); monitor and laptop models on top; fee list plate on the counter; hazard stripe in front | hard white pool | pay here |
| Security screening | scanner arch (exists); glowing strips on its posts; element glyphs on the floor in the lane; turnstiles with a status dot | white, with a cyan scan line | elements are checked like weapons |
| Staff corridor | painted directional lines per destination; cable runs; bins; old FIRE EXIT stencil | amber, spaced pools with gaps | backstage, and the way to read the floor |
| Watch commander's office | desk, laptop, monitor, round sign; a gold-edged rug quad; a case of weapons; the royal portrait face down on the desk, its gold frame the only gold in the room | warmest, richest light on the floor | where the money ends up, and where loyalty to the crown ended |
| Muster room | tables and stools; territory map as flat shapes on a table top; squad crest on the floor; threat board with Gensha, Omara and Zahra | warm, plus the map's own glow | who they are and whom they fear |
| Lockers | locker models; a strip of squad colour on each; gang trophies inside the open doors (a cut-off colours patch, a confiscated chain); one locker stripped, its name plate torn off: Lyra's, who defected | dim amber | the squad at home, and proud of it |
| Booking | counter or table; height lines and foot marks on the floor; injector trays; an implant removal tray; a board of gang arrests, all "found on suspect" | cold, one hard spot on the foot marks | people are processed, hardware is taken |
| E-Blocker holding | E-Blocker cabinet (exists); violet strip; bars walls (the builder has them); a cell number and dose chart per cell | cold and low, violet at the cabinet | power is switched off by force |
| Armory | locker and cabinet models; racks of thin boxes and the pistol model; Parabellum crates drawn flat, not as cubes | one hard white spot, steel floor plate | police weapons are Parabellum product |
| Stairwell | step stripes; faded floor number; a dead exit sign | one weak light | the old building shows through |
| Freight lift | steel floor plate; hazard stripe; unmarked cargo outlines; an arrow up | amber beacon, steady | what comes in here isn't on any list |

The bigger floor plan (2026-12-23 draft) adds these rooms. Its two corridors take the Staff corridor row.

| Room | Build from | Light and material | Story beat |
| --- | --- | --- | --- |
| Interview | table and chairs (exist); a lamp on the table top; a scuffed ring on the floor round one chair | one hard lamp, the rest dark | questions get answered one way |
| Records | crates (exist); filing lanes on the floor; a paper drift by a shredder box | dim, one desk lamp | files are made to disappear |
| Evidence store | SEIZED on the floor; crates (exist) as labelled shelf bays drawn on the floor; tagged bags (small flat shapes), a cyber arm from two thin boxes, cash stacks; plant kits, drugs and cheap guns tagged by gang; an empty bay where something was taken | one cold spot on the goods | seizure as income, and what is seized gets used again |
| Break room | table and vending (exist); takeaway boxes on the table top; a screen's glow | warm, the cosiest light on the floor | the squad at ease, paid for by the slums |
| Janitor | a mop bucket and sink box; a bedroll on the floor | one bare bulb | a Null keeps the place running and sleeps here |

## 5. Readability rules

1. Ruby, enemies, bullets, grabbable props and grapple nodes read first. If a dressing item competes, it goes.
2. No red, hot pink or saturated orange on floors or in any light that pools on a floor. Magenta stays a street wash
   outside, as now.
3. No decoration shaped or coloured like a crate or a table. A solid-looking box in a saturated colour is a promise
   that it can be grabbed.
4. Floors stay mid-dark and even where fights happen. Put busy marks at room edges, under counters and by walls.
5. Nothing on a floor is small, round and bright: that is a bullet.
6. No flicker, strobing or sweeping light in a fight room. A dead or dim panel says "broken" well enough.
7. Glass keeps its tint and no highlights. Solid, glass, bars and doorways must stay distinct; floor lines must not
   look like walls, and a threshold strip marks a door, never a wall.
8. Visual dressing has no collider and no `Rigidbody`. A collider is baked into the grid and stops bullets and the chain.
9. Flat items sit under 1 cm high, so the ink outline ignores them and they read as paint.
10. No emissive brighter than a bullet, and none that blooms across a doorway.
11. Every room light casts shadows (`StationLookTests`). Shadow maps share one 2048 atlas, so aim for one to three
    lights a room and use emissive strips for the rest.
12. Forecourt dressing must not look like something the tutorial asks the player to use.

## 6. Build order

Each step ends with you looking at it in play before the next. All of it goes in the builder, so a rebuild from a new
plan keeps it. Today `PlanRoom` reads only `name` and `zone`; the plan also has `type`, and step 1 starts reading it.

| Step | What you see | Builder needs |
| --- | --- | --- |
| 1. Zone light and floors | every room has its own light and a slightly different floor value, so the level stops being one grey slab | read `type`; a table of room type to lights and floor material; a floor plane per room (visual only); lights generated from the room rectangle |
| 2. Floor paint | lane lines, thresholds, hazard stripes, crests and emblems | one helper for flat quads and strips built on `Visual`; a few toon materials (faded paint, cyan, white, gold, navy) |
| 3. Words | room signs, NULL, SEIZED, WEAPON / MEDICAL / LUXURY, graffiti | TextMesh Pro's essential resources imported once (they aren't in the project), then a flat-text helper. The legacy `TextMesh` draws through walls with its default material, so don't use it here |
| 4. Story rooms, one at a time | registry, evidence store, holding, watch office, muster, in that order | a dressing function per type, placing primitives and existing models relative to the room and its doors, away from doorways and posts |
| 5. The rest of the rooms | the remaining rows of section 4 | the same pattern |
| 6. Forecourt | graffiti, scorch, door lettering | after the tutorial's contents are decided |
| 7. Lighting polish | neon strips, street spill, grading | what you keep from the lobby pass; a Precinct Floor 1 pass rather than the test precinct's prefab, which is built in that scene's coordinates |
| 8. Squad accents on officers | green lens glow on helmets or heads | not a builder job: needs a small model or material change to the officer prefab; do it after you're happy with the blue bodies |

Step 1 gives the largest change for the least work. Steps 2 and 3 carry most of the story.

Constraints on the builder: new room types from the enlarged plan must either have an entry in the table or log a
warning naming the room, never get a default look silently. Positions come from room rectangles and door lists, never
typed coordinates.

Flat quads are proposed instead of URP decals: neither renderer has the decal feature, and quads need no renderer
change.

## 7. Open questions

Answered on 2026-12-23 (see [docs/story/canon.md](../story/canon.md)): which squad is corrupt (Rector's; the Elephant
Squad is morally grey), who Rector is to Julian, which world facts hold (both documents, before and after the fall),
whose emblem belongs in the station (the fallen crown's, Lorena and Vincent's), that Zahra is already dead, that
neither Taka nor Julian's things are in this station, the squads (the Omega Slumber Wolves; the Elephant Squad, which
polices the middle class; the Gamma Hawks, wiped out), that the department is the CCPD, that Parabellum, under Vex, runs
the city, and that May is Ruby's mother and ran the Wolves.

1. Should this floor point Ruby somewhere, such as a transfer sheet in booking naming where Taka was taken, or should she
   find nothing about him here?
2. From the lobby lighting pass, what do you want to keep and what should change? For each: the magenta and cyan street
   light through the doors, the slanted ceiling panels, the neon strips, the blue benches, the grading, the overall
   brightness.
3. Is "United Front" a name to put on signs? Answered 2026-12-25: it's a placeholder name, so it stays off signs for
   now.
4. Should elements have fixed colours across the franchise? If you or your artists already have some, they replace the
   shapes-first scheme's colours.
5. What are the green/white/red medic image and the three officers in blue on the mood board? Are the three in blue the
   Elephant Squad's leaders, Gensha, Omara and Zahra?
6. Can TextMesh Pro's essential resources be imported for in-world text? And is English signage right?
