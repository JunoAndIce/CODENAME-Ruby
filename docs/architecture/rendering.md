# Rendering

Read this before changing the toon shader, the outline pass or the material converter, and keep it current when you
do. The design is `docs/superpowers/specs/2026-12-15-toon-shader-design.md`; the plan that built it is
`docs/superpowers/plans/2026-12-15-toon-shader.md`.

The look aims at Zenless Zone Zero and Katana Zero: flat colour bands, a tinted shade instead of a fall to black, ink
lines, and ordinary surfaces lit in strong colour. **The colour comes from the light, never from the walls:** a station
is plaster, tile and steel. The lobby has its lights; the other rooms still have only the shared base light.

## The pieces

| Piece | Where | Assembly |
| --- | --- | --- |
| `Ruby/Toon`, the shader every opaque material uses | `Assets/Shaders/Toon.shader`, `ToonInput.hlsl`, `ToonLighting.hlsl` | none |
| `ToonOutlineFeature`, the ink lines | `Assets/Scripts/Rendering/ToonOutlineFeature.cs`, `Assets/Shaders/ToonOutline.shader` and `.mat` | `Ruby.Rendering` (runtime, references URP and Core) |
| `ToonConversion` and the **Tools/Ruby/Convert Materials To Toon** menu | `Assets/Scripts/Rendering/Editor/` | `Ruby.Rendering.Editor` (editor only, no references) |

Both assemblies know nothing about the game. The level builder (`Ruby.Game.Editor`) references
`Ruby.Rendering.Editor` only for the shader's name.

## Ruby/Toon

Each light's N·L, times its shadow, goes through a narrow smoothstep (the **band**), never used as a gradient:

- **The main light** mixes the **shade colour** and the lit colour by the band. The pair is then lit by the main
  light's colour plus ambient (`SampleSH`), so a surface turned away from the sun is a mid-toned tint of itself, not
  dark. Ambient multiplies the colour; there is no floor under it.
- **SSAO** (the `ScreenSpaceAmbientOcclusion` feature on `PC_Renderer`) is honoured as URP's Lit honours it: fully on
  the ambient, and on the main light only by the feature's Direct Lighting Strength (0.25). Props and bodies get a
  soft contact shadow on the floor without the bands going muddy. The pass compiles `_SCREEN_SPACE_OCCLUSION`;
  without it the feature ran and changed nothing.
- **Additional lights** add only what faces them (their own facing threshold of 0.05, not the main light's). Their
  falloff across their range (1 − d²/r², with a spot's cone kept) is stepped into three, so a room light makes three
  clean rings out to its range. URP's own `distanceAttenuation` is inverse-square: stepped, it made one flat disc,
  and the main light's 0.5 threshold ended the pool at a grazing angle, where point-light shadow acne striped it.
  Shadowed room lights need no custom bias at the pipeline's defaults.
- **A room light's shadow is cut on its own**, where half the light is blocked, and not at the facing threshold: there,
  a soft shadow counted as lit wherever a sliver of light got round it, and legs and arms lost their shadows.
- **Light cookies** shape a light (`_LIGHT_COOKIES`). Without the variant the cookie is dropped with no error.
- **Rim**: a band on 1 − N·V at 1 − Rim Width, added as Rim Color × alpha. It is off when Rim Width is 0, and it is
  off on every material in the game. From above, hair, folds and pleats turn away from the camera almost everywhere,
  so on Ruby and the officers a rim (0.3, white at half strength) painted white streaks that read as gloss and as
  white outlines. The ink lines already part bodies from the floor.
- **Emission** is added last, through the map and the HDR colour.

The camera and the sun both look straight down, so tops are fully lit and sides are in shade. From above, most of the
look comes from the band edge on bodies and props, and from the outlines.

| Property | Default | What it does |
| --- | --- | --- |
| Base Map / Base Color | white | the lit colour |
| Shade Color | (0.6, 0.6, 0.68) | multiplies the base map on the shade side; the converter derives it per material |
| Shade Threshold | 0.5 | where the band sits on N·L |
| Shade Softness | 0.02 | half-width of the band's smoothstep; also used by the rim and room-light bands |
| Mid Band, Mid Threshold | off, 0.75 | a third level halfway between shade and lit |
| Rim Color, Rim Width | (1, 1, 1, 0.5), 0 | the silhouette rim |
| Emission Color / Map | black | glow, HDR |
| Normal Map, Occlusion Map | off | toggled by `_NORMALMAP` / `_OCCLUSIONMAP`; occlusion darkens only the shade side |

There is one `UnityPerMaterial` buffer in `ToonInput.hlsl` (SRP Batcher). The ShadowCaster, DepthOnly and DepthNormals
passes are URP's own. Alpha clip isn't supported, and the shader has no fallback.

## Room looks

A room's look is one prefab in `Assets/Prefabs/Station` (**Lobby Lighting**), built in scene coordinates and placed at
the origin: its lights, its glowing strips and its floor. Everything is tuned there in the Inspector, on the materials in
`Assets/Materials/Station`, and in the grading (`Assets/Settings/StationProfile`: contrast, saturation, split toning,
bloom).

- **The base light is low, even and neutral** (`PrecinctLights`): room lights need something to add to, and Ruby, enemies
  and bullets still have to read in a room with none.
- **Ceiling panels are slanted.** A straight rectangle of light on the floor reads as a rug from above. Each is a spot
  light over the room with a cookie (`PanelLong`, `PanelShort`): a bright middle and one step of spill.
- **The street comes in through the front doors**: two spot lights outside, magenta from the left and cyan from the right,
  cut into wedges by the walls. They are low and far off, so anyone in the doorway throws two long shadows.
- **Keep red off the floor.** Enemies and their bullets are red, and a red or hot pink pool swallows them.
- Every room light casts shadows, or it shines through the walls, and nothing in the prefab has a collider, or it would
  be baked into the grid. `StationLookTests` checks both for every prefab in the folder.
- **Glass has no highlights** (`GlassMaterial` in `PoliceStationBuilder.cs`). It stays on URP Lit, and from above all you
  see of a pane is its flat top edge. With the sun and the camera both looking straight down, that edge mirrored the sun
  into the lens, and bloom spread it into a white glow down every glass wall. Its tint has to carry the line instead:
  clearer than about a third and a wall that stops bullets fades into the floor.
- **Nothing drawn may be scaled to zero along any side.** Its surface faces nowhere, so its pixels come out broken, and bloom
  spreads a single one into a white flash over part of the screen that comes and goes as the camera moves. A flat mesh keeps
  a height of 1. `LevelStandInTests` and `LevelDamageTests` check the stand-ins and broken glass.
- Shadow maps share one 2048 atlas. The two street lights take High and the rest Medium; past that URP halves them all
  and logs a warning, so a new room sets its lights' tier. **The budget is for what one screen can show**, walls or not, not
  for a room: a Low light takes 256 texels square, a Medium 512, a High 1024, and a point light takes six of them. Round the
  lobby that leaves room for eight Low lights. The level editor's work lamp and ceiling light are Low spots, its Wolves' rooms
  have three at most, and its problems list warns when a screen could hold too many.

**Tools/Ruby/Dress Test Precinct** (`PoliceStationBuilder.Look.cs`) puts the look on the open scene and keeps hand edits
to the level; a fresh build runs it too. It changes surfaces still wearing the Wall prefab's material, so one you've
changed yourself is left alone.

## The outlines

`ToonOutlineFeature` is on both `PC_Renderer` and `Mobile_Renderer`. At `AfterRenderingOpaques` it copies the scene
colour, then draws it back through `Hidden/Ruby/ToonOutline`. That pass runs a Roberts cross over the depth and normals
textures (declared with `ConfigureInput`). An edge is a depth jump over **Depth Threshold** (0.1 m), or a turn of more
than **Normal Threshold** (30°). The **ink** is the scene's own colour × (1 − **Ink Strength**) (0.75), never black,
so a crimson crate gets a deep crimson line.

- **Thickness** (1.5) is in pixels at 1080p and scales with the screen height.
- Thresholds ease in over a pixel instead of stepping, so lines don't flicker as the camera glides.
- Glass and anything transparent are drawn later and get no ink. Preview and reflection cameras are skipped.
- The values live on the feature. The material only carries the shader, and the feature writes to it only when a
  value changes.
- A missing material, a shader with errors, or a camera without depth and normals logs one error and draws the scene
  without ink.

It is a custom raster pass rather than `AddBlitPass` because it has to declare its reads of depth and normals.

## The converter

**Tools/Ruby/Convert Materials To Toon** switches URP Lit materials to Ruby/Toon in place, so scenes and prefabs follow
with no scene edits. It is safe to run again.

- **Scope:** `Assets/Materials`, `Assets/Scenes`, and models under `Assets/Models`. Nothing under
  `Assets/Kevin Iglesias` is touched; the officers wear `Assets/Materials/Enemy.mat`.
- **Verdicts** (`ToonConversion.Judge`): Convert, AlreadyToon, Transparent (stays on Lit, such as glass and Ruby's
  `standardSurface1`), NotLit.
- **Conversion** carries the base map, its scale and offset, and the base colour. Shade Color comes from
  `ShadeColorFor` (value × 0.65, saturation × 1.2, clamped). Emission is carried only if Lit had `_EMISSION` on. A
  normal map is kept but turned off. An occlusion map is carried and turned on.
- **Models:** embedded materials are extracted to a `Materials/` folder beside the model and remapped through the
  importer. If a file already sits at the extraction path, the model is remapped to it instead, so a `.meta` that lost
  its remaps gets back the toon materials it had.
- **Prefabs that hold an embedded material directly** (Ruby's `Red.prefab` is an unpacked model) lose it on
  extraction, because `AssetDatabase.ExtractAsset` doesn't carry references across. The converter records those
  slots first and repoints the ones that went missing. A scene can't be repointed that way, so a model whose
  embedded materials any scene references directly (`ToonConversion.HoldsReference`, a text search of the scene's
  YAML) isn't extracted at all: the run logs an error naming the scenes, and the model waits until they're reassigned.
- **Afterwards:** `Bullet.mat` (Ruby's, red) and `EnemyBullet.mat` (the enemies', amber) glow at their base colour × 2,
  so a bullet reads over any floor in any band.

Models with no materials of their own (the props, walls and pistol render with URP's default Lit) have nothing to
extract. The level builder gives those a toon `Prop.mat` as it places them, and makes its floor and outside materials
toon too.

## Not verified

The Mobile renderer carries the feature, but nothing has been checked on a mobile target.

MSAA is off in both RP assets, and the outline pass has only been checked without it. Turning MSAA on means
checking that the ink still lines up with the edges it traces.
