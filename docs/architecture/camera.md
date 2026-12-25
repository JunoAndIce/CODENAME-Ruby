# Camera

Read this before changing the camera, and keep it current when you do.

[CameraFocus.cs](../../Assets/Scripts/CameraRig/CameraFocus.cs) (assembly `Ruby.CameraRig`, no references) is a
proxy GameObject that positions **both itself and the camera** in `LateUpdate`. One script does both on purpose:
split over two scripts, which one moves first would be undefined. It follows an
[ICameraTarget](../../Assets/Scripts/CameraRig/ICameraTarget.cs): its Target field, or the first one in the scene
when that field is empty. Without a target or a camera it logs an error and disables itself.

The Main Camera is **orthographic**, looking straight down, with Size 8.5: a 17 m tall view. The rig refuses a
perspective camera (an error, and it disables itself). Looking straight down orthographically, height changes nothing
on screen, so zoom is the Size, and the camera just hangs a fixed 15 m above the follow point to clear the level.

## How it follows

- **Lead.** Normal play leans the view toward `AimPoint` by Lead Fraction (0.15) of the aim's distance. The lean is
  smoothed by `SmoothDamp` at Damping (0.15), and that damping is the drag.
- **Peek** (the target's `WantsPeek`) leans by Peek Fraction (0.5) of the aim's distance. It uses its own faster
  Peek Damping (0.08) and zooms out by Peek Zoom (1.27). Because the lean scales with distance, a cursor held near
  the target keeps the peeking view on her, and only a cursor far out leans the view far. The camera before the
  combine threw the view to the frame's edge in the cursor's direction whatever its distance.
- **Teleports snap.** A target that moves more than 5 m in one frame was teleported, so the view jumps there
  instead of gliding across the level.
- **Zoom is the Size.** Peeking multiplies the camera's authored Size by Peek Zoom, smoothed at Zoom Damping (0.1).
  `Bind` reads the authored Size once, so set it with Play mode stopped.
- **The lean's reach is derived, never serialized.** It is a rectangle of half the visible floor's width and
  height, less Player Margin (0.151), read from the current Size every frame. Both
  axes are clamped separately, so no zoom or aspect can push the target off screen. Keep it derived. Screen right
  and up come from the camera's own axes, flattened, so a camera turned about its view axis still frames correctly.

`OnValidate` clears a Target that isn't an `ICameraTarget`, with a warning, and warns when Peek Fraction is below
Lead Fraction (peeking would pull the view in). `OnDrawGizmosSelected` draws the line to the follow point and the
rectangle the lean can't leave.

## The test seam

`Bind(target, camera)` is what `Awake` does with what it found. `Follow(deltaTime)` is all of `LateUpdate`'s
work. Both are `internal`, as are the pure helpers `LeadLimits` and `ClampToFrame`, and the EditMode
tests ([CameraFocusTests.cs](../../Assets/Tests/EditMode/CameraFocusTests.cs)) drive them with a fake target. The
tests cover:

- the lead rectangle and the per-axis clamp;
- the peek zooming the Size out and back;
- a teleport snapping while a short step glides;
- a near or centred cursor barely moving the peeking view;
- peek leaning further than the normal lead;
- the lean staying inside the frame in eight directions, peeking or not.

How the view feels in play is not tested. That is the play check-in's job.

`CameraFocus` owns the camera's position. Don't bring Cinemachine back for the follow camera.
