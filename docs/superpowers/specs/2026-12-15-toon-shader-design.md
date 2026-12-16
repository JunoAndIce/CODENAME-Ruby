# Toon shader and outlines — design

**Date:** 2026-12-15 · **Status:** approved 2026-12-15 · **Branch:** combine

## Intent

TestPrecinct is lit as a blockout: one sun pointing straight down, a flat grey ambient, URP Lit on everything. Every
room is the same light grey and the walls are near-black slabs. The game should have **mood and atmosphere, rooms that
feel different from each other, and a colourful look**. The reference is **Zenless Zone Zero**: saturated colour on
clean surfaces, emissive signage and screens with bloom, a palette for each place, clean graphic shadows rather than
deep darkness, and above all **cel shading with ink outlines**.

That makes three pieces of work, taken in this order because each later piece looks different under the earlier one:

1. **Toon shader and outlines** (this document).
2. Room palettes and emissive dressing: per-room colours, signs, neon (its own design later).
3. Accent lights and colour grading (its own design later).

This piece succeeds when the precinct, Ruby and the officers render with flat light bands, coloured (not grey) shadow
tones and ink outlines, from the game camera, and every room still reads as clearly as it does now.

## Goals

- A hand-written URP toon shader that replaces URP Lit on the level, props, characters, guns, crates and bullets.
- Screen-space ink outlines drawn over the whole frame, characters and props alike, in one pass.
- A way to convert the existing materials (project `.mat` files and the FBX-embedded ones) without hand-editing YAML.
- The level builder produces toon materials, so a rebuilt TestPrecinct comes out toon-shaded.

## Non-goals

- Room palettes, per-room colours and emissive dressing: piece 2. The blockout colours stay as they are for now.
- New room lights, accent lights and colour grading: piece 3. The shader must *support* additional lights with
  shadows so piece 3 can add them, but this piece adds none.
- Toon-shading the old `PoliceStation` and `SampleScene` levels beyond what shared materials and prefabs give them for
  free.
- The window glass: it stays on its transparent URP Lit material (transparent surfaces write no depth or normals, so
  they get no outline either, which is right for clear glass).

## Anti-goals (a failure even if it works)

- **Bullets, officers or Ruby harder to read.** The fights lean toward bullet hell: a bullet must stand out from
  any floor, in any band. If the shading costs readability, readability wins.
- **Muddy darkness.** ZZZ's shadows are a tinted mid tone, never black. A room going dark is a regression.
- **Outlines that crawl or shimmer** as the camera follows and leads (`CameraFocus` moves smoothly every frame), or
  that double up, or that ink the inside of a flat floor.
- **Silent fallbacks.** A material the converter can't convert, a renderer feature missing its material, a shader
  that fails to compile into a pink object: each is reported with a warning or error that says which and why.

## Constraints

- Unity 6000.5.10f1, URP 17.5, **Forward+** rendering (`PC_Renderer`), HDR on, depth and opaque textures on, MSAA
  off. The renderer currently has no renderer features.
- Unity 6 URP renderer features **must use the Render Graph API** (the compatibility path is gone).
- The camera is orthographic and looks straight down; the sun points straight down too
  (`PrecinctLights`, [PoliceStationBuilder.TestPrecinct.cs](../../../Assets/Scripts/Editor/PoliceStationBuilder.TestPrecinct.cs)).
  Most of what the camera sees is the *top* of things, and the main light hits those tops head-on.
- The volume's bloom threshold is 1; the floor is lit to about 0.85 to stay under it. The toon shader must keep lit
  albedo under 1 so only emission blooms.
- `tools/compile_check.py` compiles C# only; it does not compile shaders. Shaders are verified in the editor.
- Scene and prefab wiring is not hand-edited. Material swaps on prefabs and scenes go through an editor script or the
  Unity CLI against the live editor (check it is not in Play mode first).
- Assemblies point one way: rendering code knows nothing about the game.

## Approaches

- **A. Our own toon shader in hand-written URP shader code, plus a screen-space outline renderer feature.** Most
  control and the cleanest fit for a straight-down orthographic view; the most code, and tuning means editing
  shader code (mostly exposed as material properties, so it rarely does). **Chosen.**
- B. The same in Shader Graph with the lighting in a custom-function node. Easier to tweak visually, but clumsy for
  multi-light toon ramps, and it adds the Shader Graph package.
- C. An off-the-shelf open-source URP toon shader. Fastest start, but an outside dependency we'd bend to fit, and not
  our look.

Picked **A** because the top-down camera reduces the toon look to a few precise choices (band edges, shadow tint,
outline weight seen from above), and owning the code keeps those exact.

## The design

### Where it lives

A new reusable assembly, **`Ruby.Rendering`** in `Assets/Scripts/Rendering/`, referencing URP's runtime and the Core RP
library, nothing from the game. It holds the outline renderer feature. Shaders go in `Assets/Shaders/` (`Ruby/Toon`,
the outline's full-screen shader, and a shared `ToonLighting.hlsl`). The material converter is an editor tool in an
editor assembly (builder's call whether `Ruby.Rendering.Editor` or `Ruby.Game.Editor`; it needs no game types, so the
former fits the one-way rule better). CLAUDE.md's assembly table gains the new rows.

### The toon shader, `Ruby/Toon`

Opaque, lit, SRP-Batcher compatible (all properties in `UnityPerMaterial`). Passes: `UniversalForward`,
`ShadowCaster`, `DepthOnly`, `DepthNormals` (the outline reads the normals). Built for Forward+: main light with
shadows, additional lights through the Forward+ light loop with their shadows, so piece 3's room lights don't shine
through walls.

Properties, each with a tooltip:

| Property | What it does |
| --- | --- |
| `_BaseMap`, `_BaseColor` | albedo, as URP Lit names them so conversion copies them straight across |
| `_ShadeColor` | the colour a surface turns in shade: a tinted darker version of the base, not grey. Default derived from the base on conversion |
| `_ShadeThreshold`, `_ShadeSoftness` | where the lit/shade band falls on N·L, and how sharp the edge is (a small soft width anti-aliases it) |
| `_MidBand` (on/off) + its threshold | an optional third band between lit and shade |
| `_RimColor`, `_RimWidth` | a thin rim of light round silhouettes, for reading bodies; off by default on walls and floors |
| `_EmissionColor` (HDR), `_EmissionMap` | for signs and screens; only emission goes over 1 and blooms |
| `_NormalMap`, `_OcclusionMap` | optional, see *Characters* below |

Lighting per light: N·L through the band ramp, times the light's shadow attenuation, which is itself stepped through
the same ramp so shadow edges are crisp. Additional lights' distance falloff is stepped into a few bands too, so a
light makes a clean-edged pool, not a smooth gradient (ZZZ). Lit and shade colours mix by the band, not by
multiplying the base towards black. Ambient comes from the scene's ambient (flat ambient today) applied as a flat
term, so shade never drops below it.

Because the sun points straight down, every top surface sits fully in the lit band and every vertical side in shade.
Seen from above that is most of the picture, so the shade colour of walls' sides barely shows. That's fine: the toon
read comes from the flat bands on bodies and props, and from the outlines.

### The outlines

A `ScriptableRendererFeature` (`ToonOutlineFeature`) on `PC_Renderer` (and `Mobile_Renderer`, so a mobile build
doesn't lose it silently), recording a Render Graph pass **after opaques and before post-processing**, so bloom and
the vignette apply over the lines. It requests the depth and normals textures.

The pass draws a full-screen quad with the outline shader, which samples depth and normals with a small cross
(Roberts or Sobel) at a pixel radius and marks an edge where either:

- depth jumps (orthographic depth is linear, so one world-space threshold works across the screen), or
- the normal turns by more than an angle threshold.

The line colour is a dark ink, tinted towards the surface underneath it (the scene colour times a dark factor)
rather than flat black, so it reads as ink on colour. Settings on the feature: thickness in pixels (scaled with
screen height so 1080p and 4K look the same), depth and normal thresholds, ink colour and strength. A missing
material or shader on the feature logs an error and skips the pass. It doesn't pass the frame through unmarked.

Stability: the camera follows smoothly and is orthographic, so edges come from geometry, not from texture detail, and
don't crawl. If lines shimmer at sub-pixel camera moves, the fix is in the edge filter (a soft edge over about a
pixel), not in snapping the camera.

### Converting materials

An editor menu, **Tools/Ruby/Convert Materials To Toon**, which:

- converts each URP Lit `.mat` it is pointed at (the project's `Assets/Materials`, the level folders' materials) in
  place to `Ruby/Toon`, carrying base map, base colour and emission across and deriving the shade colour;
- for FBX models with embedded materials (`Assets/Models/**`), extracts each to a `.mat` beside the model (a
  `Materials/` folder) through the model importer's remap, then converts it, so every placed instance picks it up
  without touching scenes;
- leaves transparent materials (the window glass) alone and says so in its report;
- ends with a report in the console: converted, skipped and why, failed and why.

The Kevin Iglesias demo content is left alone.

The level builder's own materials (`FloorMaterial`, `OutsideMaterial` in
[PoliceStationBuilder.cs](../../../Assets/Scripts/Editor/PoliceStationBuilder.cs)) switch to `Ruby/Toon`, and a missing
shader there is an error, not a quiet fall back to Lit. Then TestPrecinct is rebuilt and previews saved.

### Readability guard

Bullets get a toon material with emission high enough to sit above everything around them (they may bloom slightly,
which helps). Ruby and officers keep the rim light on. After the switch, the level previews and a play session check
that a bullet reads over the floor in lit and shade, and an officer reads over every floor.

### Verification

- C#: `python tools/compile_check.py`.
- Shaders: compile in the live editor; no pink objects; the console has no shader errors.
- Look: **Tools/Ruby/Save Level Preview** on the rebuilt TestPrecinct, overview and Ruby's start, compared with
  today's previews.
- Play: walk the floor, fight, throw an officer; outlines stable while the camera leads and peeks; ragdolls and
  corpses shade and outline like the living.
- EditMode tests: the converter's property mapping (Lit properties in, Toon properties out, shade colour derived) is
  pure logic and gets a test.

### Docs

A new `docs/architecture/rendering.md` covering the shader, its bands and properties, the outline feature and the
converter, and why each choice. CLAUDE.md gets the `Ruby.Rendering` assembly row and the doc's row in the topic table.

## Settled after review

A builder read this document before approval. Their questions, and how each was settled (from the project, or as the
designer's call):

- **Characters.** Officers are the Kevin Iglesias male mesh wearing the project's `Enemy.mat`, so they convert with
  `Assets/Materials` and the Kevin Iglesias FBX is untouched. Ruby is `Assets/Models/School Girl/source/All.fbx` with
  embedded materials and PBR textures (base colour, normal, metallic, roughness, AO). *Designer's call:* the toon
  shader takes the base colour, an optional normal map (off by default on conversion, because normal detail breaks
  flat bands into noise; turn it on per material if a face or fold needs it) and an optional occlusion map that only
  darkens the shade band. Metallic and roughness are dropped: toon has no specular. The shader works on skinned
  meshes and ragdoll bones with no extra pass (URP skins before the shader).
- **Which FBXs get extracted.** Every model under `Assets/Models/**` imports embedded materials (material import mode
  2, no remaps yet): the props, wall pieces, the pistol and Ruby. The converter extracts and remaps those, which
  edits their `.meta` files (plain text, not LFS) and adds `.mat` files beside them. PoliceStation and SampleScene
  pick up the same materials, which is accepted. Nothing under `Assets/Kevin Iglesias/` is touched.
- **Where the ink goes.** The pass runs after opaques and before transparents (`AfterRenderingOpaques`), copying the
  colour target to read it (a full-screen copy each frame, accepted). The window glass, the grapple's chain and the
  reticle (both `LineRenderer`s on `Sprites/Default`) draw over the ink, unoutlined, and stay unlit as they are.
- **Opting out of outlines: dropped from this piece.** Nothing here needs it: a flat floor has no depth or normal
  edges to ink, and glass, chain and reticle are transparent. It comes back if piece 2's decals or signage need it.
- **Additional-light shadows.** Required, and verified with a throwaway shadowed point light near a wall, placed
  through the Unity CLI and removed afterwards, checking it doesn't light the far side.
- **Mobile renderer.** The *Mobile* quality level uses `Mobile_RPAsset`, so the feature goes on `Mobile_Renderer`
  too, with depth and normals requested by the feature itself. Verified on PC only, which the rendering doc records.
- **Brightness.** The lit floor stays at about 0.85 so before and after previews compare like for like. Brighter
  colours are piece 2's job.

## Left to the builder

- Exact band thresholds, softness, rim width, outline thickness and thresholds, starting from the description above,
  tuned against the previews.
- Roberts vs Sobel for the edge filter.
- Whether the converter's editor code sits in `Ruby.Rendering.Editor` or `Ruby.Game.Editor`.
