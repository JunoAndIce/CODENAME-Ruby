# Double-tap swing — design

**Status:** approved by the user 2026-12-19 ("build."). The timing (the tap that yanks at once, the 0.25 s window) is
superseded by [2026-12-23-pull-window-design.md](2026-12-23-pull-window-design.md); the swing stands.

## Why

The double tap is how the player moves things round a room, and it did neither half of that well:

- **It went missing.** The second press counted only within 0.12 s of the first one's release. Pressed just after that,
  it landed on the frame the first tap's yank went off and was dropped; later, it was a second, separate pull.
- **It couldn't be measured out.** Any double tap started the full spin. In a physics test a 0.2 s hold on a crate 6 m
  out let go at 21 m/s, and it drifted about 12 m.

The user: "double tapping needs to always begin … it needs to be incremental … if you keep holding the double tap, it
goes into the full swing and starts spinning."

## What it does

- **A second press always swings.** Within 0.25 s of letting go of a tap, or while the tap's yank is still to land. A
  first press held a little long still counts, as long as the second starts within a tap and a window of it (0.45 s). A
  press and release inside one frame counts too.
- **The first tap yanks at once.** It used to wait out the double-tap window. A second press takes the host over
  wherever the yank has it.
- **The swing is slow and the same speed throughout**, toward the reticle's side, for Swing Time (0.4 s). A quick tap
  always moves the host about half a metre. Let go, the host stops there.
- **Held past Swing Time it winds up into the full spin** and lets go as a spin does, flying out.
- **After a swing, each further quick tap is another swing,** its way chosen afresh toward the reticle.
- A swing that meets a wall rests against it; only a spin bounces.

## Approaches

1. **How long it's held decides how far (picked).** What the user described, and it runs into the full spin with no
   pause.
2. The host follows the reticle round and stops under it. More exact placing, but a spin would first have to reach the
   reticle.
3. Each double tap moves it one fixed step. Simple, but a fixed step rarely lands where it's wanted.

## Costs

- Taps less than 0.25 s apart read as swings, so quick repeat yanks need a slightly slower rhythm.
- A slow double tap yanks the host in a little before the swing takes it: measured at 0.5 to 1 m for a 30 kg crate with
  0.10 to 0.14 s between presses, 0.3 to 0.6 m for a 50 kg one.
