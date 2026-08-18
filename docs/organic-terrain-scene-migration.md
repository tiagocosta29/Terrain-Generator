# Scene migration — organic terrain rewrite

The code rewrite is complete and tested (56 EditMode tests). This is the remaining manual step: rewiring
`Assets/Scenes/TerrainGenerator.unity`, which needs the Unity Editor GUI.

**Do not hand-edit the scene YAML.** `.gitattributes` has no Unity merge driver, so scene conflicts must be
resolved by taking one side whole.

## 1. Open and expect these three things

Open `Assets/Scenes/TerrainGenerator.unity` in Unity 6000.0.74f1.

- **~6 "missing script" placeholders** on the biome GameObjects under `Biomes`. These are the deleted
  `UnityTerrainGenerator` components (guid `6da85306b5af7dc4282fff24795e5d55`). Remove them. Expected, not a defect.
- **Zeroed fields on `Map`.** The scene YAML predates every new field, so `Seed`, `HeightResolution`,
  `AlphamapResolution`, `SeaLevel01` and all island/erosion knobs may show as 0. Unity applies C# field
  initializers for fields absent from serialized data, but verify rather than assume — `HeightResolution = 0`
  would divide by −1 and hand Unity a zero heightmap. Right-click the component → Reset if in doubt.
- **`BiomeList` is likely one short.** The old `Map` had a separate `WaterBiome` field, which is gone. The
  water/sand biome must be added into `BiomeList` or the beach band never gets painted.

## 2. Wire it

1. Add a **`TerrainBuilder`** component (e.g. on `TerrainController`) and assign it to `Map.Builder`.
   If you skip this, `Generate()` logs `Map: Builder is not assigned…` and returns without generating.
2. Confirm `Map.BiomeList` holds **all** biomes including water/sand, `WaterObject` points at `ocean`, and
   `UnityChan` points at the character.
3. Leave `TerrainBuilder.MaterialTemplate` empty to use `Nature/Terrain/Standard`, or assign a material.
4. `Map.Seed` = 0 gives a fresh archipelago per Play; set a value to pin one.

## 3. Author the biome envelopes — this matters most

Every `Biome` now declares *where in climate/height/slope space it applies* and contributes three textures
(low, mid, high band). **The defaults are `Min 0, Max 1, Feather 0.15` on all four envelopes, which means
every biome claims every texel** — up to 12 active layers everywhere, 3 render passes, and a uniform mud
blend. Retuning these is what makes the result look designed rather than smeared.

A starting split, consistent with `AltitudeLapse 0.45` and `SeaLevel01 0.35`. All values 0–1.

| Biome | Temperature | Moisture | Height | Slope |
|---|---|---|---|---|
| Water / sand | 0 – 1 | 0 – 1 | **0.30 – 0.42** | 0 – 1 |
| Plains | 0.35 – 1.0 | 0.35 – 1.0 | 0.40 – 0.62 | 0 – 0.55 |
| Desert | **0.60 – 1.0** | **0 – 0.40** | 0.40 – 0.65 | 0 – 0.55 |
| Snow | **0 – 0.28** | 0 – 1 | 0.55 – 1.0 | 0 – 1 |
| SnowCircle | 0 – 0.35 | 0 – 1 | **0.70 – 1.0** | 0 – 1 |
| Cage (rock) | 0 – 1 | 0 – 1 | 0.40 – 1.0 | **0.55 – 1.0** |

Use `Feather` ≈ 0.06–0.12 for smooth boundaries; `Feather = 0` is a hard gate.

**One requirement, not a preference:** at least one biome's temperature envelope must cover **0**. High ground
saturates temperature to exactly 0, so if nothing claims 0 the mountains go unpainted. The `Snow` row above
does this.

Two authoring notes: `Envelope` returns exactly 1 across `[Min, Max]` no matter how wide `Feather` is, so
overlapping ranges compete on their other three axes. And an inverted range (`Max < Min`) returns 0 almost
everywhere — it is a misconfiguration, not a way to invert a rule.

## 4. Press Play and check against the goal

- No straight-line seams anywhere — this was the whole point.
- Coastlines irregular, not circular.
- Islands varying in size, some merged into bays or peninsulas.
- Valleys and drainage on slopes; sediment gathered at shorelines.
- Cliffs textured as rock via slope, not banded into contour rings by altitude.
- UnityChan standing on land at the highest point, not floating over ocean.
- Ocean plane meeting the shoreline at `SeaLevel01 * TerrainHeightScale` = 43.75 by default.

**Play will freeze for ~10 s** at the production defaults. That is measured, not a hang: 2049² samples of
un-Bursted noise plus 400 000 erosion droplets, all synchronous in `Start()`. To cut it, in order of
effort: lower `ErosionDroplets`; drop `MapSize`/`HeightResolution` to 1024/1025; add the Burst package (the
jobs are already Burst-shaped, no redesign needed); replace `Noise.Gradient2D`'s `Mathf.Cos`/`Mathf.Sin` with
a 256-entry gradient lookup table (removes ~640 M trig calls, no effect on determinism).

## 5. If the terrain looks wrong

| Symptom | Likely cause |
|---|---|
| Islands read as small dots, never merging | `OceanFloor01` too low — it is coupled to `IslandBlend`, see below |
| A faint step ring at island edges | `lerp(OceanFloor01, 1, IslandBlend)` has risen above `SeaLevel01` |
| Rock starting at the waterline | `MountainThreshold` too low for the current `OceanFloor01` |
| Beach texture never visible | its `Height` envelope sits below `SeaLevel01` |
| Whole map reads as 1–2 biomes | raise `ClimateFrequency` (0.0025 ≈ 5 noise periods across 2048) |
| Mountains unpainted | no biome's temperature envelope covers 0 |
| Wall at the map edge | `HeightResolution` not 2ⁿ+1; it snaps and warns, check the console |

**`OceanFloor01` and `IslandBlend` are coupled and must be retuned together.** The island-union fold leaves a
residual step of up to `IslandBlend` where a second island's falloff crosses zero, and it stays submerged only
while `lerp(OceanFloor01, 1, IslandBlend) < SeaLevel01`. Defaults 0.22 / 0.10 / 0.35 give 0.298 < 0.35.
Raising `OceanFloor01` to 0.25 while leaving `IslandBlend` at 0.15 gives 0.3625 > 0.35 and surfaces the step
as a visible ring. `MapGenerationTests.OceanFloorAndIslandBlendKeepTheUnionArtifactSubmerged` guards this.

Raising `OceanFloor01` (within that constraint) is the main lever for more visible land and more island
merging: at 0.22, land reaches sea level at ≈0.5 × island radius, so islands up to 380 radius can merge at the
default 260 spacing.
