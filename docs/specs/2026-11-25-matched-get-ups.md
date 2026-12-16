# Matched get-ups

**Date:** 2026-11-25. **Status:** design, awaiting approval. **Size:** a small change (short design).

## Intent

An officer knocked flat should rise from wherever and however their body landed, the way NPCs do in GTA V or
Hitman. Today the body is stood up facing wherever the root drifted during the tumble, the ragdoll pose snaps to the
clip's first frame in one frame, and the clip is a random pick, so a face-down body can rise with a from-the-back clip.
The user, 2026-11-25: "officers getting up from a myriad of different positions in a way that looks natural." Only the
body's position counts; there are no hurt or calm variants.

- **Goals:** the clip that fits the landed pose; the officer facing so the clip starts where the body lies; no pop
  out of the ragdoll; variety wherever several clips fit.
- **Non-goals:** active ragdoll (Euphoria-style physics get-ups); hurt or mood variants; Ruby, who has no Get Ups.
- **Anti-goals:** a body that slides or spins as it starts to rise; a get-up that turns its back on how it lay; any
  change to Get Up Time or the gameplay timing of a knockdown.

## Approaches

- **A. Match against each clip's own starting pose** (the user's pick). Build Controller reads each Get Ups clip's
  first-frame body orientation; at recovery the landed body's orientation is compared with each, mirrors included.
  The closest clip wins, near-ties at random. Handles in-between poses, and a new clip needs no tagging.
- B. Tag each clip by hand (on back, on front, sitting) and bucket the landed pose. Simpler, but every clip needs a
  tag and a body between buckets gets the wrong one more often.
- C. Active ragdoll. The most natural, but a separate large project touching the whole ragdoll.

## Design

1. **Each clip's start, baked by Build Controller.** For each Get Ups clip, the humanoid body rotation and position at
   frame 0 (the clip's `RootQ`, `RootT` curves) are written into the set beside the clip. The set's Inspector, and
   a warning at runtime, flag a clip whose bake is missing or stale (the list changed without a rebuild). That
   get-up is then picked at random, as today, with the warning saying so.
2. **Mirrors.** Build Controller adds a mirrored state for each clip (`Get Up 1 Mirrored`), with the start's
   rotation mirrored to match. This doubles the choice and covers bodies lying turned left or right. A set-level
   **Mirror Get Ups** toggle, default on, leaves them out for a clip pack that doesn't mirror well.
3. **Reading the landed pose.** Before the body is stood up, `CharacterAnimator` reads the ragdoll's humanoid body
   rotation and position (`HumanPoseHandler` over the model's own bones, the same space as `RootQ`).
4. **The match.** For each candidate (clip or mirror), the root's yaw that best lines the clip's start up with the
   landed body is the twist about world up of `landed * inverse(start)`. The cost is the angle left over between the
   yawed start and the landed body. That angle is what tells on-back, on-front and sitting apart. The best candidate
   wins; any within **Match Slack** (15°, my call) of it are picked between at random.
5. **Placing the officer.** The root turns to that yaw, and stands where the clip's start puts the body on the landed
   body. That's the landed body's centre less the yawed start offset; the clips' offsets are 0.15 m or under. The
   ground probe works as today. `IRagdollBody.Recover` gains a placement (position and facing) for this; a plain
   `Recover()` keeps today's placement for the callers that don't match (a grab mid-tumble).
6. **Blending out of the ragdoll.** At the moment of matching, every humanoid bone's world pose is captured. After
   the Animator runs each frame, the bones ease from that captured pose to the animated one over **Get Up Blend**
   (0.3 s, eased, on the set, my call), parents first. The body doesn't move in the world as the root turns under
   it, so the capture stays valid. The clip is scrubbed from 0 as today, so the blend runs over its first stretch.
7. **The game's side.** `RagdollState`, when the body settles, asks the officer's `CharacterAnimator` for the
   placement, then recovers with it. Ruby.Core and Ruby.Animation still don't know each other; Ruby.Game joins them.
   `CharacterAnimator` uses its matched pick on the GettingUp edge instead of a random one.
8. **Debug.** With `RUBY_DEBUG_LOGS`, each get-up logs the pick, its cost and the runner-up. A selected officer's
   gizmo draws the landed body's spine and facing.

## Left to the builder

The yaw-twist maths and the mirrored rotation's formula (mirror across the character's left-right plane), where
the bake is stored in the set (a hidden list beside `_getUps`), and the blend's easing curve.

## Clips

The officers' set keeps `Knockdown01 - StandUp`, `Prone01-End` and `SitGround01 - Stop`, and gains
`SleepGround01 - Up` as a second from-the-back rise (the user, 2026-11-26: "add the second back clip"). The pack has no from-the-side
get-up: a body on its side matches back or front, whichever is nearer, and the blend covers the rest.
