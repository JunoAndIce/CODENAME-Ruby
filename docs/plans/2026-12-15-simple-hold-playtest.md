# Simple hold: play-test list

Spec `docs/superpowers/specs/2026-12-15-simple-hold-design.md`, plan `docs/superpowers/plans/2026-12-15-simple-hold.md`.
Play each case and say what you saw. The hold isn't done until you sign it off.

For the log lines below, add `RUBY_DEBUG_LOGS` under Project Settings > Player > Scripting Define Symbols and read
`Logs/Editor.log`. Warnings and errors are always on. Select `Intel` in Play to see the overlay: a line from each stopped
holder to where they stand, the lead labelled "lead: walking in", "lead: looking" or "lead: can't get there" with a
line to its check spot, and the `!` over a holder green, blue over the lead.

Log lines to look for (names are the enemy's, `{...}` is a value):

- Holding begins, per enemy: `holds where Ruby went down, {pos}, after {s} s: they close in on it, slowly, gun up and holding their fire.`
- Stopped: `is within their gun's Min Distance ({m} m) of where Ruby went down: they stand there, gun on it` (once per enemy per hold).
- Spacing: `has a mate's spot within 1.2 m ahead: they stand where they are, {m} m from where Ruby went down.`
- Walk can't go on: `'s walk in on where Ruby went down can't go on ({result}: {reason}): they stand where they are`.
- Lead picked: `{fight}: everyone holding the pocket at {pos} has closed in on it and stood 1 s (Close In Beat), and ground there is still hidden: {name},` (or, at the cap, `nobody has had a sign of Ruby for 5 s (Hold Time) since she went down at {pos}, and ground there is still hidden: {name},`) the holder with the shortest walk to it, goes in now to look, and the hold waits on them.`
- Lead walking: `leads the check: they walk, slowly, to where Ruby went down, {spot}, gun up.` then `stands where Ruby went down, {spot}, and looks.`
- Lead out: `{fight}: {name} can't go on with the check of the pocket at {pos} (their walk there failed | they are out of the hold: down, grabbed, dead or out of Aggro): the next nearest takes over.` then `the holder with the next shortest walk, takes over the check`.
- Nobody left to lead (a warning): `nobody can check the pocket at {pos} (...): nobody looked, so it counts as empty and they search, each after their own pause.`
- Nothing found: `{name} looked where she went down, {pos}: nothing. The pocket counts as empty, and its holders search, each after their own pause.`
- Check waits on pauses: `the check waits for the first to take it up (said once per hold).`
- Noise: `hears Ruby at {pos}, near where she went down, {pos} (...)` starts the check (the `goes in now to look` line, with this one as its reason); `hears Ruby at {pos}, beyond 3 m from where she went down, ... she has left it, and {fight} stops holding it.` ends the hold; with a check already running: `with a check already under way: nothing changes (said once per hold).`
- Seen: `sees Ruby at {pos}: the hold at {pos} is over and {fight} is back in Aggro.`
- Lead's check spot failed (warning): `leads the check of where Ruby went down, {pos}, but can't walk there: {reason}. The next nearest leads.` and `can't get to where Ruby went down, {spot}, to check it (...)`.

## The cases

1. **Three on a crate in an open room.** Hide behind a crate in a room, out of sight of all three. They should slow to
   Patrol Speed times Cover Move Factor (the Inspector field on the enemy, 0.6) and close in with guns up and no shots, stopping at their gun's Min Distance, spread by a metre or two,
   not stacked. About a second after the last of them stops (Close In Beat), the one nearest walks in, slowly, to where you went down; nobody should stand still for long first. Nothing there: all three go
   to search. Look for the lead and "looked ... nothing" lines.

2. **Three in a corridor.** Same, down a corridor. They should string out in a line, each stopping behind the one
   ahead (the spacing line), not walk into each other. The lead gets past the others or is replaced (the "next nearest takes over"
   line) when they can't. Note if the lead is stuck behind a mate and nothing replaces them.

3. **Grab or kill the lead mid-walk.** While the lead walks in, grab, throw or shoot them. The next nearest takes over at
   once (logged). Do it to each in turn: when nobody is left, expect the warning "nobody can check the pocket ... nobody looked", and the rest search.

4. **Ruby goes down hard against a crate.** Duck right against a crate so the point you vanished from is inside or
   against it. The lead walks to the nearest reachable ground beside it. It should never be a "no path" for the crate
   itself. A warning "no reachable ground within Pocket Reach" means there really was none; say where you were.

5. **Hold Time runs out while everyone is still in their reaction pause.** Duck out of sight at the moment they lose you
   and wait for the 5 s mark with the fight just formed (or duck, show yourself, duck again close to the 5 s mark). The check should wait ("the
   check waits for the first to take it up"), then start once one has taken up the hold. Nobody should give up.

6. **Fire from behind cover in a room, more than 3 m from where you went down.** Go down behind a crate, then move to other
   cover in the same room, farther than 3 m, and shoot. The lead should go in at once (the "near where she went down ... (in the same room ...)" line), and
   Hold Time does not restart, so shooting never holds them off. Everyone else keeps holding: nobody who heard the shot
   should run at you at Chase Speed or log "lets go of the pocket", and the lead should not be replaced as "out of the hold".

7. **Make noise in another room.** Duck behind a crate, then fire or whip from a different room. The hold ends ("she has left it")
   and they go to the sound, not into the first room.

8. **Peek out and get seen.** Step out in view of any one of them and step back. The hold ends at once ("sees Ruby ... back
   in Aggro") and they fire and take firing spots. Duck out of sight again: a new hold should begin, from closer in (they close in from where they are).
   Watch the ones who **didn't** see you: any sighting ends the hold, so they may break from the slow close-in into a sprint
   at Chase Speed towards you for under a second, then drop back to the slow walk once you duck and the new hold is taken up.
   Tell us whether that looks janky.

9. **A member who stopped and is shoved (known, parked).** Shove or knock a holder who has stopped. Do they walk back to
   where they were? The old rule would; this hold only claims the stop. Tell us if it looks janky.

Also worth a glance: enemies never fire at the pocket while you are hidden; fire only starts when one sees you. Report any
"stopping dead", on-the-spot turning, or group acting on one frame.
