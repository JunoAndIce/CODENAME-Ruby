# One pull window: design

**Status:** approved by the user 2026-12-23 ("yes, build it starting at 0.4")

## Why

A double tap showed a slight pull before the swing, because the first tap yanked the moment it was let go. The user wants
no pull at all on a double tap, for better control of what they hold, and a window that is less strict.

## What it does

One Pull Window, 0.4 s from the first press, replaces Pull Tap Window and Double Tap Window.

- **On the press** the chain cracks at once, and nothing moves. The hand doesn't grip yet, or the rope would drag the host
  after her as she walks.
- **Pressed again inside the window** the host swings from exactly where it is, and spins if held on.
- **Window over, button up:** it yanks, as the crack's wave reaches it.
- **Window over, button down:** it reels.
- **Caught on a corner** it can't swing, so a double tap hauls it toward the corner first.
- A host running out from a spin is still caught on the press.

## Approaches

1. **Wait for the window before yanking (picked).** The only one with no pull at all.
2. Yank at once and cancel it on the second press. Single taps stay instant, but a double tap still shows a short tug.

## Costs

- A single tap's yank lands 0.4 s after the press. It was 0.1 to 0.3 s on a quick tap.
- Taps less than 0.4 s apart read as swings, so repeated yanks need a slower rhythm.
