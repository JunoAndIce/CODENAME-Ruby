# Step 3 (C4) review: PickCadence and HeldSpot

Verdict: APPROVE. Critical 0, Important 0, Minor 5. Nothing blocks a commit.

## (a) Behaviour preservation

AggroState, every old access mapped:
- Enter: old cleared _hasSpot/_atSpot/_pickNow/_lastPick/_avoidUntil. Now `_spot.Clear()` + `_picks.Reset(ask:false)`. Same, plus the known `_next = 0`.
- BackAway drop (AggroState.cs:318-323): old avoid, avoidUntil, Fight?.Release, _hasSpot=false, _pickNow=true. Now `Failed(spot)` (avoid, avoidUntil, asked) then `Release(Enemy)` (Fight?.Release, Clear). Same effects. Clear also sets At=false, which was already false by the `!_spot.At` guard.
- MoveToSpot gate/due (499-503): `Time >= _lastPick+RepickGap` is `Ready`; `_pickNow` is `Asked`; `Time >= _nextPick` is `Scheduled`. Same expression, same short-circuit order.
- Leave/arrive (508-511): old `if (_atSpot && d > SpotLeave) _atSpot=false; if (!_atSpot)` is `!StillAt(pos)`. Same. Reach 0.5 is `HeldSpot.Reach`.
- Walk failure (515-516): old `fight.Release` (local `fight` = Enemy.Fight read at the top of MoveToSpot) is now `who.Fight?.Release`. Nothing in MoveToSpot/PickSpot/FirstNoSpot reassigns Enemy.Fight, and the caller only enters with Enemy.Fight != null, so they are the same object. Old left _atSpot unchanged on failure; it is false there (we are inside `!StillAt`). Same.
- PickSpot: `Begin()` reproduces last/next/asked/avoid in the same order as before (avoid is read after the writes, as before, so the Time.time < avoidUntil test is unaffected). `Take()` fresh logic is identical; the log fires only when fresh, as before. The no-spot path `Clear()` matches (_hasSpot=false, _atSpot=false). TryPick releases the fight claim on every false path (FiringSpots.cs:70, 79, 129), so Clear needs no Release; verified.
- OutsideBand uses `_spot.Spot` (same value). ReleaseSpot is the same (`if !Has return; Fight?.Release; clear`).
- GuessMove = 0.5 equals the old SpotReach, so the 3 guess comparisons (Exit, HuntGuess, the _lookAt comment) are unchanged. No other SpotReach use remains in code (only old plan docs mention it, which is fine as history).

EnemyCover:
- FixedTick pick gate: `(_pickNow || Time >= _nextPick) && Time >= _lastPick+RepickGap` is `(Asked || Scheduled) && Ready`. Same.
- TakeRole x2: `_pickNow = true` is `Ask()`. Same.
- Approach: the only call with exact=false is line 359, `Approach(_firing.Spot, false, ...)`, so place == _firing.Spot whenever the firing branch runs, and `distance` (FlatDistance(enemy, place)) equals what StillAt computes (FlatDistance(position, Spot)). Same. `distance` is still used by the exact branch, so it is not dead.
- Failure: old avoid=(cover.Stand|firing), avoidUntil, DropPlace(), _pickNow=true. Now Failed (avoid, avoidUntil, asked=true) is called before DropPlace instead of the ask after it. DropPlace touches only the cover claim and ReleaseFiring and never `_picks`, so the order is irrelevant. Same.
- Pick(): `Begin()` first, as the old writes were; avoid computed identically. The one cadence still drives both cover and firing (PickFiring is called from Pick with the same `avoid`).
- PickFiring: old logged only inside `fresh` and only when `_firingHold != HoldId`, setting _atFiring=false inside fresh. New `Take(spot) && _firingHold != HoldId`: Take always runs (so Spot/Has/At are updated every time, as before), and the once-per-HoldId log still needs both conditions. Same. Failure path `Clear()` same.
- ReleaseFiring: old `if (!_hasFiring) return; Fight?.Release(_enemy); clear` matches `Release(_enemy)` with who == _enemy.
- ClearPlace: old _pickNow=true, _nextPick=0, _lastPick=-inf, _avoidUntil=0 is `Reset(ask:true)`. Same. Initial field values match old defaults (asked false, next 0, last -inf, avoidUntil 0).

Nothing else differs beyond the known one. The known one (AggroState.Enter now zeroes _next): previously a stale `_nextPick` up to 1.2 s in the future, left over from an earlier Aggro stint, could delay the first scheduled pick on re-entry; now the first in-sight pick is immediate. Benign, arguably a latent bug fix, but it is a behaviour change, so note it in the commit message. (Out of sight in the grace it changes nothing: `Asked` stays false so no pick runs.)

## (b) Duplication / placement
Nothing that should have moved is left. Residual, optional:
- Minor: the "fail, then give up the spot" pair `_picks.Failed(_spot.Spot); _spot.Release(Enemy);` appears twice in AggroState (318-322, 515-516), and the log text "cannot get to their firing spot (...): they drop it and pick another" is near-duplicated in both callers. Fine to leave; a helper would save only two lines.
- Nothing moved that shouldn't have: the walk, facing, logs and the pick-due conditions (band, role) stay with the callers, as the class docs say.

## (c) Comments / docs
- Minor: PickCadence.cs:6 "They kept a copy each, tuning and all": the subject is ambiguous (reads as the enemies). Say "AggroState and EnemyCover kept a copy each". The same line says "an officer"; the project's pronoun rule is about enemies as they/them, and existing code uses "officer" widely, so this is a nit. HeldSpot.cs:6 likewise.
- Minor: PickCadence.cs:49 (`Reset` summary) "a pick may run at once; asked, it runs at once" is confusing: `_next = 0` makes `Scheduled` true at once either way. What `ask` really changes is the `Asked` gate, which matters for AggroState's grace (not in sight), where only an ask picks. Suggest: "Nothing is avoided and the schedule has run out. ask also sets the ask, for a caller that gates on it (AggroState's grace picks only when asked)."
- Minor: HeldSpot.cs:33 `Clear` doc says "A pick that found nothing", but AggroState.Enter also uses it to drop a stale flag without releasing (same as the old code, and correct since Exit already released). Add "or a start that drops what a past stint left".
- Minor: HeldSpot.StillAt mutates `At` though named like a query; its summary says so, so acceptable. EnemyCover.Approach takes `place` yet StillAt reads `_firing.Spot`; correct today (single call site) but implicit. A one-line comment at Approach's else branch ("place is _firing.Spot here") would stop a future second caller breaking it silently.
- enemy-ai.md: the PickCadence/HeldSpot sentence is accurate (0.5 m there, 1 m leave, 3 s avoid, 0.25 s gap all match the constants). "They re-picks" to "They re-pick" and "stand and fights" to "stand and fight" are correct fixes. The cover-section line "(staggered 80 to 120%, never within 0.25 s of the last: `PickCadence`, one for cover and the firing spot both)" is accurate. CLAUDE.md's Ruby.Game row lists the plain classes non-exhaustively (it also omits Fight, SpotFrame, etc.), so no update is needed.
- The "why" comments (Leave wider than Reach "or they'd twitch", RepickGap, AvoidTime "or the pick would choose it again") were carried over.

## (d) No silent fallbacks
Nothing new. Every failure path keeps its log (walk failed, no spot, no cover). `Release` uses `who.Fight?.Release` exactly as the old code did (a null Fight meant no claim to release). The "no spot, keep the band" rule in AggroState keeps its once-per-fight log. No code under `#if RUBY_DEBUG_LOGS` was added; the DebugLog.Info calls (compiled away without the define, so compile_check does not check their message strings) were moved with their text intact.

## Findings list
- Minor: PickCadence.cs:6 and HeldSpot.cs:6, ambiguous "They" and "officer" in the class summaries.
- Minor: PickCadence.cs:49, `Reset` summary misstates what `ask` changes.
- Minor: HeldSpot.cs:33, `Clear` doc omits the AggroState.Enter use.
- Minor: EnemyCover.cs:552 (Approach), note that `place` is `_firing.Spot` in the firing branch.
- Minor: AggroState.cs:318-322 and 515-516, duplicated fail-then-release pair (optional).
- Behaviour note for the commit message: AggroState.Enter now also zeroes the next-pick time.
