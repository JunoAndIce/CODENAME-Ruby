# Grapple

Read this before changing the grapple, and keep it current when you do. The grapple comes from the rebuild branch
(its [plan](../plans/2026-12-08-combine.md) put it into this game): the whip, the rope and its corners, pull, the
parked spin, the charged throw and letting go, against crates, world anchors and this game's enemies (see "Grabbing
enemies"). **The clothesline and the old aim orb were dropped in the combine, to be built again later**; the
clothesline's old text is kept at the end as the spec for that.
Defaults are the Red prefab's values.

## The pieces

All of it is in `Ruby.Grapple` (`Assets/Scripts/Grapple/`, referencing Core and the Input System), and it reaches the
game only through `IGrappleUser`, which `PlayerController` implements: the aim point, and `LimitMove(WalkLimit)`, the
rope's limit on her walk for the coming step.

| Piece | Owns |
| --- | --- |
| `GrappleController` | the phases (Ready, Flying, Attached, Trailing), input, every tuning value, the charge and throw |
| `GrappleNode` | a hookable point and its host; `FindBest` marks the node to hook; the record of where Ruby last held it from |
| `WhipChain` | the chain as drawn: a Verlet rope, the strike, the crack, the trail. Only the look, drawn along the rope |
| `Tether` | the rope's physics once hooked: length, servo, walk limit, yank, reel, throw, jiggle |
| `RopeWraps` | where the rope is caught on the level |
| `ChainStops` | what the chain can't pass: the one rule sight, catching and drawing all ask |
| `TetherSpin` | the swing and the parked spin: speed, rev-up, direction, bounce (`SpinTuning` carries its values) |
| `PullReading` | the pull button read as a tap, a hold or a double tap |
| `HostContacts` | the host's wall contacts while tethered, for the spin's bounce |
| `PassThrough` | timed collision ignores between her colliders and a host's, restoring only what it set |
| `GrappleVisuals` | the marking orb and the chain line, built in code with no collider |

The controller looks up `Grab`, `Pull` and `Fire` from `PlayerInput` by the names in its constants, with
`throwIfNotFound`. Without a Rigidbody, an `IGrappleUser`, a `PlayerInput` or a Chain Hand it logs an error and
disables itself.

## Marking and the whip

Ready, `GrappleNode.FindBest` marks the free node **nearest the cursor**, within Snap Radius (2 m) of it and Max Chain
Length (9 m) of her, flat. The node must be **in her sight** (`GrappleNode.InSight`), blocked only by what stops the
chain (`ChainStops`, under Corners below): a wall, a big crate or a cabinet does, a counter, a small box or a person
doesn't. Sight blocked by less, the whip went through a cabinet and landed already caught on it. Ruby, the node's own
host and hits within 0.35 m of the anchor (the surface it's mounted on) never block. The
marked node keeps the mark until another is 0.3 m nearer the cursor, so it doesn't flicker, and sight is tested
nearest first, so usually one raycast runs. A Grab press hooks the marked node. Max Chain Length also sizes the pad's
aim circle, which `PlayerController` reads from the grapple.

When the whip arrives it makes a **whip landing** sound at the anchor, heard Whip Loudness (6 m) of path along the floor,
made by Ruby's body, so an enemy who hears it learns where she stood and goes to check the anchor (see Hearing and Search
in [enemies.md](enemies.md)).

**A node sits on top of what it's mounted on.** A node on an object with a collider sits on that collider's bounds,
over its centre, read live, so a tipped crate keeps its node in view from the camera overhead and never buries the orb
inside the box. A node with no collider of its own, or with it switched off, sits where it's placed. Its host is the
nearest Rigidbody above it; a kinematic host or none makes it static world. A hooked node is occupied, so no second
whip takes it.

**Walls carry no node, so the whip never hooks one.** The Wall prefab must stay without one: the level builder makes
every wall from it, so a node there makes the whole building grabbable. `WallPrefabCarriesNoNode` checks it. A static
thing meant as an anchor gets a node of its own, as the bullpen's pillars do (`PoliceStationBuilder.Pillar`).

The whip (`WhipChain`) is coiled at the Chain Hand at launch, a serialized Transform. The tail strikes at the node,
read live so a moving host turns it, and the rope unfurls behind it. Once the tail lands it is pinned there and a
`Tether` takes over (Attached). A Grab press while Flying does nothing; the whip lands within a quarter second. Only
the drawing starts at the hand: the rope's length, corners, pull, spin and walk limit all work from her centre of mass,
so the hand's sway never reaches the physics. The chain's segments resist stretch only, so slack drapes.

**Landed, the chain is drawn where the rope is and nowhere else.** It has no collisions of its own: with them, it stayed
hooked behind a counter that the rope and the enemy on it had already crossed. Its points are pinned at the rope's
pivots, and each free point is held near its own place on the straight run between the two pins it hangs from: no
more than 1 m off it (so a crack or a jerk still shows), up on top of what the chain lies over, and short of anything
that stops the chain between the run and the point. A run that goes on through something it already lies across
(below) doesn't hold its points back. Slack past a 0.5 m sag counts as gathered in her hand, so a short rope never
drapes a long loop behind a desk. It never touches the body it's hooked on, so the tail lies on a crate's node.

## The tether

`Tether` is a **velocity constraint, not a joint**: each physics step it keeps the rope's length by writing velocity
onto the host. **It never moves Ruby.** Where the host can't follow, the rope limits her walk instead. Distances are
flat: a node on a tall post doesn't shorten the rope.

**The rope stops the walk.** Each step (except while parked) the tether hands her a `WalkLimit`: away from the far end,
or from the first corner when caught, she may walk at most

```text
max(0, (limit − path length) / dt  +  dragFraction × her outward walking speed)
```

where the limit is the length when held and Max Chain Length when loose, and `dragFraction = PushLimit.Share(host kg,
her kg)`, the walking push rule (0 for static world). The host is weighed whole (`Weight.MassOf`), not by its
Rigidbody: a downed or dead enemy's capsule carries 2% of their weight until the grab hangs them on it, and weighed by
it the chain dragged them as if they weighed under a kilo. With slack she walks freely; at the limit she drags the host at
her drag fraction and the servo pulls it after her. A host that can't follow (fixed, wedged, as heavy as her) leaves
the rope stretched, the negative slack eats the drag, and she stops within centimetres, with no separate "stuck" test.
The sideways part of her walk is untouched, so she circles at full speed.

**The host is corrected toward her at no more than a servo cap**, 20 m/s times the square root of the drag fraction:
a gentler curve than walking drag, so heavier comes slower but a 50 kg body still arrives at a run. The correction has
two parts. Keeping pace with her stays on the host, as momentum should. Closing the gap is taken back off at the next
step: left on, it carried a dragged crate past the length and into her. Her walk limit counts the gap the host closes
this step, so the two don't both close it. While hooked, a host's collision detection is Continuous Dynamic, so a host
hauled at the cap doesn't tunnel through a thin wall; letting go restores its own mode.

**Nothing on the chain rises by itself** (`Tether.KeepDown`, each step before the rest). Spinning, fanning out, reeled
or dragged, a host keeps no upward speed: at spin speed a hit on a low crate, a table or a corner kicked it up over the
3 m walls and past the floor's edge, where it fell for good with the chain pinned to it (found on the office floor,
which is full of such ramps). Falling is left alone. The one lift allowed is a yank's own along the rope, during its
bite, so a host below her still comes up the rope: zeroed each step, the yank's top-up along the rope put back only a
sliver of it. A host already thrown off the chain flies by physics as before.

**A person is hauled over what the chain goes over** (`Tether.HaulOver`). Pulled toward the rope's last pivot (or her)
by a yank or a taut rope, a held enemy, alive, downed or dead, is checked for a box just ahead of their standing body:
if everything there that stops them is low enough for the chain to lie across (a counter, a desk), they get the
lift to clear its top, at no more than 8 m/s up, and `KeepDown` takes it back at the next step so they come down on the
far side. Before, the chain crossed the front desk and the enemy on it jammed at the desk's face. Anything there that
stops the chain (a crate, a cabinet, a wall) means no lift: they stay against it. Small things in the way are shoved
aside, not climbed, and Ruby is never counted. Only people are hauled: a crate jams against a counter, as a crate
would. While they are lifted, the yank's bite isn't used up.

**Loose and held.** The pull button is the hand on the chain (`Tether.Gripped`). Held, the rope keeps its length,
yielding slowly only under a pull the host can't follow. Loose, it pays out as the ends separate, up to Max Chain
Length, and never takes slack back in by itself. **The rope's shortest** is Min Chain Length (1 m) or the length that
keeps the host's colliders clear of hers, whichever is longer.

**What the chain can't pass** (`ChainStops`, the one rule that sight, catching and the drawn chain all ask, so they
never disagree). It goes **through people**, alive or dead (anything the chain grabs carries an `IGrabbable`; caught on an
enemy, the rope wrapped and unwrapped every step), and **through small things**: a free body under 25 kg (`Weight.MassOf`),
a bin or a monitor, shoved aside. It goes **over anything low**: a top no more than 0.25 m above her centre of mass, so a
counter, a desk or the floor. **Everything else stops it**: walls, fixed things, crates and cabinets.

**Corners** (`RopeWraps`). Each physics step, linecasts along every span of the rope, from her centre of mass through
the pivots to the anchor, keep its pivots. A span that something stopping the chain comes between bends round it,
through the **shortest way past**, at one corner or two; a box's corners are those of its footprint (a tipped crate's,
of the face it rests on), and a round or other shape is gone round by the square that holds it. A corner walled in by
its neighbour, between two touching cabinets or where one wall runs into another, is no way past: the rope can't lie in
that crack. The rope catches **only on sides** (hit normals within 45 degrees of flat): striking a top or an underside
it passes over or under. A pivot sits just off the corner at the rope's height and **rides the thing it's on**, so a
pushed cabinet carries its pivot instead of leaving it in the air to be caught and dropped every step. It **comes off**
once its own corner no longer sits inside the rope's bend there (whatever else stands between its neighbours, or the
rope stayed hooked on a wall it had left), when what it's on stops stopping the chain or is gone, or when what the
chain holds is right by it. Wrapped, her walk limit runs along the first span and the host is pulled toward the last
pivot, so a crate dragged round a corner comes round it. The rope holds four corners; a fifth logs one warning per hook
and the rope passes through that newest corner.

**The rope only catches on what it is swept onto.** A way round that takes more than about 1.6 m of extra rope (twice
Host Clearance plus the surface offsets) is not one a step's movement could have swept it onto: it is already lying
across that thing, say just after a spin carried it through a crate, or with a cabinet pushed into it. Then it goes on
**through** until it has come clear of it once, instead of jumping round a wall nobody moved it past. Things touching
what it lies across count as the same thing: a rope sliding along a row of cabinets latched round the next one's end.
Only what stops the chain counts, so a counter against a crate it lies across doesn't make the wall beside the counter
one more thing to go through, and only the rope itself marks what it lies across, never a way round it didn't take.
**Nor does it catch within 0.75 m (flat) of what it holds** (the user, 2026-12-03): a gun reeled in against a wall
kinked the rope at the wall's corner with the gun in plain view; now it is pulled straight at her and slides along the
wall itself. It catches there once what she holds is clear of it.
Behind `RUBY_DEBUG_LOGS`, each catch logs what it struck, where, the corners it took and both ends of the rope; each
pivot that comes off logs why, and a rope that goes through something it lies across says so.

A node or host destroyed or switched off ends the tether, with a debug line saying so. `Tether.HostGone` is read live
and checked in `Update` as well as at the physics step, so a frame with no step since the host went never yanks or
throws a body that's gone. Letting go takes back the last step's catch-up speed, so a host dropped mid-drag doesn't
coast on into her.

## Pull

`PullReading` reads the pull button. **The press cracks the whip at once** (a hump swept down the chain, a random side
and strength each time), so it answers, but **nothing moves until the press is read**, inside one Pull Window (0.4 s)
counted from it. The crack is slowed to last the window, so its wave reaches the host as the yank goes. The hand doesn't
grip before then either: gripped, the rope drags the host after her as she walks, a small pull on every double tap. The
one host held while a press is read is one running out from a spin, which would otherwise run on. Pull held through the whip's flight counts as a
press the moment it lands. **Pull does nothing on what she can't move** (`Tether.CanPull`, drag fraction above 0): no tap, reel or grip on
static world or anything as heavy as her, so the rope never zips her anywhere.

- **A tap yanks** (`Tether.Yank`): for a 0.2 s bite the host is hauled toward her, or toward the corner the rope bends
  round, at Yank Impulse (230 N s) / its mass, no faster than Yank Max Speed (40 m/s). The haul runs along the rope's
  own line and is held for the bite, so a table whose feet catch the floor is hauled on through its middle. The bite
  ends early once the host is in at the shortest length. A tap yanks when the window ends, not when it's let go.
- **A hold reels** (`Tether.ReelIn`) at Reel Speed (10 m/s), never faster than the servo can pull this host, once
  the window ends with the button still down. **Letting go of a reel stops the host where it is**
  (`Tether.StopReel`): the next step takes off its flat speed toward her, measured against the ground (against her, walking toward the host would read as its approach
  and shove it away). The stop isn't applied after a spin, which fans out.
- **A double tap swings the host where it is** (`Tether.SpinHere`, see "The swing"): a second press inside the window,
  answered at once and **never with a pull first**. From 2026-12-19 to 2026-12-23 a tap yanked as it was let go, and a
  30 kg crate came in 0.5 to 1 m before the second press could swing it. The price of waiting is a yank that lands 0.4 s
  after the press. A reel let go and taken up again reels on. A press within a window of letting go of a swing is another
  swing. **No press is ever dropped:** one on the very frame the window ends still swings, a press and release inside one
  frame counts (`WasPressedThisFrame`), and one inside one physics step still swings. **The one double tap that pulls is
  on a rope caught on a corner:** a swing can only wait there, so it hauls the host toward the corner first, with a debug
  line.

**A pull starts from the taut length** (`Tether.Taut`, the shorter of the rope's length and how far it actually runs):
a tap or a reel hauls in any slack first, so a coasting host doesn't spend the next tap on slack.

## The swing

**A double tap is how she puts things where she wants them**, so how long the press is held is how far the host goes
(`TetherSpin.IsSwing`). It goes round her at its distance, toward the reticle's side, at Swing Speed (6.5 m/s) whatever
the distance, so the same hold always covers the same ground.

- **However quick the press, it swings for 0.1 s** (`ShortestSwing`), about half a metre.
- **Let go, the host stops there** (`Tether.Settle`): its speed over the ground eases off in about 0.1 s, under half a
  metre. Over the ground, not against her, or it would follow her as she walks off. Before, a 0.2 s hold left a crate
  6 m out with 21 m/s, and it drifted about 12 m.
- **Held past Swing Time (0.4 s) it winds up into the parked spin** and from then on lets go as a spin does, fanning out.
- **Each press is a fresh swing**, its way chosen toward the reticle again.
- **What it meets stops it, and it leans there.** Only a spin bounces.
- A rope caught on a corner can't swing. The host is hauled toward the corner, and the swing waits, held, with a debug line.
- Swing Speed stays under the enemies' Notice Speed (7 m/s), so shifting a crate doesn't read as one flying.

## The parked spin

**Reeled all the way in and held for Spin Delay (0.75 s), a host lighter than her parks**: she is the pivot, she walks
freely carrying it, and it spins round her. The beat is what makes tap, hold-to-pull and hold-to-spin three moves on
one button: without it, holding a reel a little long spun the host by accident. A double tap parks at once, at the
radius it's at, and swings before it spins. Only the hand arms it, never a tap's bite, and once armed it stays armed until the hand lets go, so a
bounce that stretches the rope for a step re-parks at once. A rope caught on a corner doesn't park; a double tap
waits, held, and goes round once the rope is clear.

- **Speed.** Reeled in and held, the host spins at Spin Speed Held (40 m/s). A double tap's spin grows with the radius
  (`TetherSpin.SpinSpeedAt`): Spin Speed (32 m/s) at the shortest length, rising in a straight line to Spin Speed Far
  (40 m/s) at Max Chain Length, so a wide spin doesn't turn lazily. The speeds are the same for every weight.
- **Rev-up.** The spin's own speed closes a share of the gap to full each step, reaching 95% after Spin Up Time
  (1.5 s), and the host's sideways speed is set to it every step. It isn't read back off the host, which loses some
  sideways speed every step to the rod and would stall the rev-up far below full.
- **The rod.** Parked, the rope holds the radius both ways, and the cap grows by speed² / radius, the inward pull a
  circle needs, sized for the faster spin speed at the shortest length, which covers every radius. Without that a spin
  above about 35 m/s couldn't be held and would unpark.
- **Direction** (`TetherSpin.ChooseDirection`). A spin starts the short way round toward the reticle: aim left of the
  line from her to the host and it goes one way, right the other, so the player picks which way it sweeps. The choice
  is made once per hold. Within 5 degrees of the line the reticle picks no side and the host keeps its own way round,
  a stated rule that logs as such.
- **Bounce.** If a step leaves the host with less than half the sideways speed an unobstructed step keeps, **and** it
  touched something wall-like that step (a sideways contact recorded by `HostContacts`, which the tether adds to the
  host for its life), the spin reverses at Spin Bounce (0.7) of its speed and revs back up. Lost speed alone isn't
  enough, because a tumbling box snags its corners on the floor. Each bounce logs `SPIN BOUNCE off <name>` (debug
  logs).
- **Passing through.** While parked the host can't collide with her (`PassThrough`, given back the moment it stops
  being parked), and the rope passes through anything that moves, so only walls and fixed things catch it: walking
  moves a spin's circle faster than it turns, and crates ended up inside it.
- **The fan-out.** Let go of a spin and the rope runs out; her grip brakes it (`Tether.IsFanningOut`) along the rope
  with Release Grip (2500 N), so the host slows by grip over its mass, only while rope runs out and only up to the
  host's own outward speed over the ground, so it never hauls the host back. It ends below 0.5 m/s over the ground, at
  Max Chain Length, on a new grip, or when the rope catches a corner. The fan-out passes through moving bodies too.

## The charged throw and letting go

**Holding Grab on a host charges a throw**, full at Full Charge Time (0.8 s from the press). **Fire throws** at
`Throw Impulse (120) × lerp(Min Throw Fraction (0.3), 1, charge)`, the charge running from Tap Threshold (0.3 s) to
Full Charge Time. Letting Grab go first cancels the charge and keeps hold, unless it was a tap shorter than Tap
Threshold, which drops the host. **The charge buffers:** Grab still held from the launch when the whip lands on a host
starts charging at once, so a throw can follow the grab immediately, and letting a buffered charge go early only
cancels, since as a tap it would drop what was just grabbed. On static world a Grab press lets go. The gun doesn't
exist yet: when it comes, left click must throw rather than fire while a charge is held.

**The charge shakes the host** across the rope (`Tether.Jiggle`), from Jiggle Min Amplitude (0.03 m) past the tap
threshold to Jiggle Max Amplitude (0.1 m), at Jiggle Frequency (12 a second), quickening to Jiggle Full Frequency (22)
at full charge, so full can be felt without a meter. It moves the body's position by the change in offset, never its
velocity, because the parked spin rewrites sideways speed every step, and its phase runs on the time between calls,
so the quickening doesn't jump. An amplitude of 0 settles the host back, and with no shake to undo it leaves the body
alone: a position write resets its interpolation, and done every step of holding, the crate stuttered on camera.

**The throw replaces the host's flat velocity** with one along her aim (`GrappleController.AimDirection`, flat from
her centre through the aim point; aimed at her own centre, the way she faces, with a debug line), at
`impulse × (1/host kg) / (1/her kg + 1/host kg)`: light things fly faster. The aim, not the line from the host to the
cursor, so the same cursor sends it the same way wherever the host is in its swing. Her own velocity is untouched.
**Let go of a spin without throwing**, the host keeps its flat speed but turns onto the aim (`Tether.AimRelease`).

Either way the host may start behind her, so for Throw Pass Through (0.15 s) it can't collide with her, on every
collider it collides through at the detach. That window is set after the tether is disposed, because the dispose
hands back the parked spin's own ignores, and set before, its pairs would read as already ignored and be undone.

**The throw lands on the click and the chain detaches at once**, so the next hook can follow. For 0.4 s the whip
rides the thrown host's node and plays its crack (Trailing) as a visual only; the grapple is Ready during the trail,
and a new launch cuts it short. The tail **lets go** of the node (`WhipChain.LetTailGo`) once the body is past Max Chain
Length or out of her sight, and trails from her hand at the length it was drawn: fixed to a body thrown hard, it was
drawn the length of the building and through its walls.

## Tests

[GrappleTests.cs](../../Assets/Tests/EditMode/GrappleTests.cs) covers marking and sight, nodes on top of tipped
bodies, the whip's landing, the walk limit and keep-pace, corners on boxes and tipped crates, the fifth corner, pull's
reading, yank, reel and stop, the swing, the spin's speed, rev-up, direction, bounce, rod, parking, pass-through and fan-out, and
the throw, aimed release and jiggle, what blocks sight, and who is hauled over a counter (a person over waist-high,
not over a crate, not up a small box, and never a crate). `TetherRig` builds Ruby and a box far from the origin and steps
physics by script.
[ChainTests.cs](../../Assets/Tests/EditMode/ChainTests.cs) covers `ChainStops`, `RopeWraps` and the drawn chain on
built props: small things and people let the rope through and a counter lets it over, a row of cabinets bends it only
at its end, a corner moves with its prop and comes off once the rope runs clear, the far end catches too, a wall or crate
it already lies across (a row of them included) is passed through until it comes clear, and the drawn chain takes up its
slack, comes over a counter, goes round a wall and straight through people, and keeps its length when let go.
[GrabbedBodyTests.cs](../../Assets/Tests/EditMode/GrabbedBodyTests.cs) hooks the real officer prefab: a grab leaves them
standing where they are, and pulled at a counter by a tap, a reel or her walking away, they come over it with the
chain drawn over it too.
They check the numbers; how it feels is the play-test's.

## Grabbing enemies

The chain moves an enemy as it moves any host. [IGrabbable](../../Assets/Scripts/Grapple/IGrabbable.cs) only tells
the host's owner when that starts and ends:
- A node resolves its host's own `IGrabbable` when it binds (none for static world, or for a crate).
- The `Tether` calls `Grabbed()` when it takes the host, before it measures the host's colliders, so a resting corpse
  (trigger colliders) or a ragdolled enemy (bones) is hung on their capsule first and measured as held, and `Released()` last in `Dispose`, after any throw or aimed
  release has set the velocity. So one report covers a throw, a spin's release and a drop.
- `Released(thrown)` says how it ended: `thrown` is true after a throw or a spin's aimed release, false for a plain
  drop, so the enemy flies on or crumples, and anyone watching counts only the first as a throw.
- It reports whenever the grabbable still exists, including when only the node went away (or the enemy would stay held
  for good), and never to a destroyed one.

**Where a thing was thrown from.** While the chain holds a dynamic host, `GrappleController` writes onto the hooked
node where Ruby stands (`GrappleNode.NoteHeld`), every physics step after the tether's solve and once more in `LetGo`
before the tether is disposed, and stamps the host with the same point (`Disturbance.Stamp`), which is what enemies
read: the stamp passes on to whatever the body knocks into and makes its impact sounds. The swap to this grapple lost
the stamp for a while (2026-12-08 to 12-09), and an enemy seen flying was searched for where it was seen mid-flight. `GrappleNode.TryGetOrigin(host)` reads the newest record among a host's nodes. The
grapple only records; enemies decide how fresh counts (their Origin Lifetime), so a thrown crate or gun leads them back
to where she threw it from (see [enemies.md](enemies.md), **What they see**). The record is time-stamped on the physics
clock (`Time.fixedTime`), the same clock enemies read, even when a throw lets go in `Update`.

What the enemy does with the reports is in [enemy-ai.md](enemy-ai.md): grabbed, they drop their gun and hang limp
from their capsule, which the chain moves ([impact-and-ragdolls.md](impact-and-ragdolls.md)); released, they ragdoll at the speed the chain gave them.

**When Ruby goes down,** `PlayerController` calls `GrappleController.StandDown()`: it lets go, hides the orb and the
chain, and switches the grapple off. Getting up switches it back on.

## Still to come: the old game's text, kept as the spec

These describe the old grapple. They return against the pieces above (the rope already passes
through moving bodies while a host spins or fans out, which the clothesline needs).

**The fast part of the rope is a clothesline** (`Clothesline`, owned by the `GrappleController` beside
`RopeWraps` and stepped after each solve). A taut rope (`Tether.IsTaut`: its path at its length, within 5 cm,
so a held spin or the fan-out through her braking hand, never slack) swept across a body carrying an
`IKnockdown` at Impact Rules' Knockdown Speed or faster floors it and carries on; slower rope passes through as
above, so the spin never stops for a body. Only the rope's last span sweeps, from the last wrap (or her centre of
mass) to the anchor. Each step it tests the **strip** swept between last step's span and this one, not the line:
at spin speed a short rope turns a long way in a step, and a line test steps clean over whoever it passed. The
speed is the rope's own, sideways, where it crossed them: it rises in a straight line from nothing at the pivot
to the host's speed, so in a 40 m/s spin on 8 m only the rope beyond about 5 m floors anyone, and nobody close to
Ruby. Because the speed is linear along the span, a step where neither end reached Knockdown Speed skips the scan
(most of a held rope's life). The floored body goes over along the sweep at **Clothesline Fling** (0.5) of that
speed, through `IKnockdown.KnockDown(launchVelocity)`: half keeps a 25 m/s sweep's launch under Knockdown Speed, so
a floored enemy doesn't floor the next by bumping; 1 gives chain reactions. **No damage:** the impact formula
weighs the hitter, and a chain weighs next to nothing; the spun host kills. Ruby and the host are never hit, one
test per `IKnockdown` per step (a ragdoll's bones all lead to one), and an enemy already down stays down (their
`KnockDown` guards; one getting up is floored again). A step whose pivot changed (the rope caught on a corner or
came off one) tests nothing: the strip between the two spans would be meaningless. The first step of a new rope
records only. **Impact Rules** must be assigned on the `GrappleController`, or it logs an error at start and the
chain floors no one. Each hit logs `CLOTHESLINE <name> at <speed> m/s` (debug logs); with Ruby selected the last
strip is drawn, gold if it floored anyone.
