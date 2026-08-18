# Organic Terrain Generation — Design

Date: 2026-08-18
Status: approved, pending implementation plan
Project: Terrain-Generator (Unity 6000.0.74f1, built-in render pipeline)

## Goal

Replace the current grid-of-independent-Perlin-blobs generator with a single continuous,
eroded, world-space terrain field so the archipelago reads as natural landform rather than
a checkerboard of centered blobs.

## Why the current output looks artificial

Established by reading `Assets/Scripts/{Map,Biome,UnityTerrainGenerator}.cs` and the live
inspector values in `Assets/Scenes/TerrainGenerator.unity` (`MapSize 2048`, recursive mode,
`DivisionCells 4`, `WaterChance 70`, `TerrainHeightScale 125`):

1. `Biome.PerlinNoise()` samples `Mathf.PerlinNoise` once per cell — single octave, no fBm.
   The `*= sin(n); *= cos(n)` remap smooths further. Result: rounded blobs, no ridges, no
   fine coastline detail.
2. `Biome.Init()` randomizes `xOrg`/`yOrg` **per cell**, so the noise field is discontinuous
   at every cell border. Axis-aligned seams. Worst on `Snow` (`TerrainMinRadius 60`,
   `TerrainMaxRadius 85`), where the mask never reaches 0 at the cell edge, producing hard
   vertical walls.
3. `Biome.ApplyMask()` centers the falloff at `terrainSize * 0.5` — every island is dead
   center in its cell, one per cell.
4. Mask shapes are geometric primitives (`Enums.MaskType`: Circle/Square/Diamond/Oval/
   Rectangule) with a smooth `delta²` falloff — regular, unnatural shorelines.
5. `UnityTerrainGenerator.SetSplatMap()` assigns weight 1 or 0 across three hard height bands
   (`<0.1`, `<0.5`, else) with no blending and no slope term — texturing reads as contour rings.
6. `Map.DrawMapRandomRecursive()` constructs `new System.Random()` on every recursive call.
   It is time-seeded, so rapidly-executed nested calls can share a seed and correlate
   subdivision decisions. This is a bug, not just a style issue.

## Decisions

Locked with the user during brainstorming:

| Axis | Decision |
|---|---|
| Grid | Eliminated. One global noise field sampled in world space. |
| Erosion | Included — droplet hydraulic erosion. |
| Compute | Unity C# Job System + `NativeArray` (both core in Unity 6, no new packages). |
| Biome role | Texturing and climate only. Biomes no longer own geometry. |
| Island layout | Poisson-disc seeded island centers with noise-warped radial falloffs, smooth-unioned. |
| Chunking | **None.** A single `Terrain` at `heightmapResolution 2049` (Unity's cap is 4097). |
| Erosion determinism | Ship parallel (non-reproducible); expose a `DeterministicErosion` toggle that runs single-threaded. |
| Alphamap resolution | 1024, not 2048 — halves memory at texturing detail invisible at this scale. |

Dropping chunking makes seams structurally impossible, removes any need for
`Terrain.SetNeighbors` stitching, and lets erosion cross island boundaries with no halo
handling.

## Constraint: noise must be reimplemented

`Mathf.PerlinNoise` is a native engine call. It cannot be invoked from inside a job. The
noise core is therefore written as pure C# gradient noise over an integer lattice with a
hash-based permutation derived from the seed. This is a requirement, not a preference —
and it also buys determinism and Burst-compatibility later.

## Pipeline

All stages consume world-space coordinates and derive every random value from one
`uint Seed` on `Map`.

```
Map.Generate(seed)
  1 IslandLayout     Poisson-disc centers + radii              main thread, cheap
  2 HeightFieldJob   fBm + domain warp + ridged spines,
                     smooth-union of warped island falloffs    IJobParallelFor over 2049² 
  3 ErosionJob       droplet hydraulic erosion                 IJobParallelFor over droplets
  4 ClimateJob       temperature + moisture fields             IJobParallelFor
  5 SplatJob         layer weights from climate/height/slope   IJobParallelFor over alphamap
  6 Apply            SetHeights / SetAlphamaps / terrainLayers main thread
```

### 1. Island layout

Poisson-disc sampling over the map rect with minimum spacing `IslandMinSpacing`, capped at
`IslandCount` accepted samples. Each island gets `radius = hashRange(seed, i,
IslandRadiusMin, IslandRadiusMax)`. Output is a small `NativeArray<Island>` of
`{ float2 center; float radius; uint hash; }` consumed by stage 2.

### 2. Height field

Per sample position `p` in world units:

```
warp      p' = p + WarpAmplitude * (fbm(p + o1), fbm(p + o2))
base      b  = fbm(p', BaseOctaves, lacunarity 2.0, gain 0.5)        -> 0..1
ridge     r  = ridged(p', RidgeOctaves)   where ridged uses 1-|n|, squared
island_i  d  = length(p - center_i) / radius_i
             d *= 1 + CoastWarpAmplitude * fbm(p * CoastWarpFrequency)
          f_i = smoothstep(0,1, saturate(1 - d)) ^ FalloffExponent
continent c  = smoothMax over all f_i with smoothing constant k = IslandBlend
mountain  m  = saturate((c - MountainThreshold) / (1 - MountainThreshold))
land      l  = c * lerp(b, r, m)
height    h  = lerp(OceanFloor01, 1.0, l)                            -> 0..1 for SetHeights
```

`smoothMax` is the polynomial smooth-maximum, so overlapping islands merge into bays and
peninsulas instead of intersecting with a crease. Coast warp is what breaks the circular
silhouette.

### 3. Erosion

Droplet hydraulic erosion. Per droplet: hashed start position, direction updated with
`Inertia`, height gradient by bilinear interpolation, sediment capacity
`max(-dh * speed * water * CapacityFactor, MinCapacity)`, erode or deposit against capacity
using a radius brush, then evaporate.

Parallelism: `IJobParallelFor` over droplet index with `[NativeDisableParallelForRestriction]`
on the height array — concurrent droplets may write overlapping brush footprints. Races
change results run to run but not validity; this is the accepted default. Setting
`DeterministicErosion` runs the identical logic on one thread for byte-reproducible output.

### 4. Climate

```
temperature = fbm_low(p + oT) - AltitudeLapse * h01
moisture    = fbm_low(p + oM)
```

Deliberately excluded as YAGNI: latitude gradients, orographic rain shadow, coastal
distance fields. Low-frequency noise already means one island usually reads as one biome,
which preserves the Desert-island / Snow-island character the project has today.

### 5. Splatmap

Each `Biome` declares envelopes over temperature, moisture, height and slope. Weight per
biome is the product of its four envelope evaluations (smoothstep edges, not hard cuts),
plus small noise jitter to break up boundaries, then all weights are normalized to sum to 1.
Within a biome, its existing three textures split by height and slope as low/mid/high bands.

**Layer budget.** Six biomes × three textures is 18 layers, and Unity's built-in terrain
shader renders four layers per pass. Identical `Texture2D` references are deduped globally
into one `TerrainLayer` each (`Water` and beach bands are expected to share sand), and the
total is capped at `MaxTerrainLayers = 12` with a logged warning if authoring exceeds it.

### 6. Apply

`TerrainBuilder` creates one `Terrain` + `TerrainCollider`, sets
`terrainData.heightmapResolution = 2049`, `alphamapResolution = 1024`,
`size = (MapSize, TerrainHeightScale, MapSize)`, assigns `terrainLayers` (not the obsolete
`splatPrototypes`), and sets `materialTemplate` explicitly — `Terrain.materialType` is a
no-op in Unity 6 and its use is removed.

## File changes

| File | Change |
|---|---|
| `Assets/Scripts/Generation/Noise.cs` | new — gradient noise, fBm, ridged, domain warp, integer hash. No `UnityEngine.Random`, no `Mathf.PerlinNoise`. |
| `Assets/Scripts/Generation/IslandLayout.cs` | new — Poisson-disc sampling |
| `Assets/Scripts/Generation/HeightFieldJob.cs` | new |
| `Assets/Scripts/Generation/ErosionJob.cs` | new |
| `Assets/Scripts/Generation/ClimateJob.cs` | new |
| `Assets/Scripts/Generation/SplatJob.cs` | new |
| `Assets/Scripts/Generation/TerrainBuilder.cs` | new — replaces `UnityTerrainGenerator` |
| `Assets/Scripts/Map.cs` | orchestrator. Gains `Seed`, island knobs, `SeaLevel01`, erosion params. Removes `EvenDivision`, `DivisionCells`, `DivisionChance`, `WaterChance`, `DrawMapEven`, `DrawMapRandom` (dead), `DrawMapRandomRecursive`, `RandomBiome`. |
| `Assets/Scripts/Biome.cs` | loses all geometry: `MinXOrg`…`MaxScale`, `TerrainMinRadius`, `TerrainMaxRadius`, `DiamondRadius`, `TerrainMask`, `biomeMatrix`, `BuildTerrain`, `PerlinNoise`, `ApplyMask`. Gains temperature/moisture/height/slope envelopes. Keeps `BiomeName`, `TerrainTextures`. |
| `Assets/Scripts/Enums.cs` | `MaskType` deleted — masks no longer exist |
| `Assets/Scripts/UnityTerrainGenerator.cs` | deleted |

`JukeBox.cs` and everything under `Assets/PostProcessing`, `Assets/UnityChan`,
`Assets/LowPolyWater_Pack`, `Assets/Fantasy Skybox FREE` are untouched.

## Parameters and defaults

| Parameter | Default | Notes |
|---|---|---|
| `Seed` | 0 = randomize once at start, then reused | all randomness derives from it |
| `MapSize` | 2048 | unchanged |
| `TerrainHeightScale` | 125 | unchanged |
| `SeaLevel01` | 0.35 | replaces `WaterChance 70` |
| `OceanFloor01` | 0.10 | height where `land = 0` |
| `IslandCount` | 12 | Poisson accept cap |
| `IslandRadiusMin` / `Max` | 120 / 380 | world units |
| `IslandMinSpacing` | 260 | world units |
| `IslandBlend` | 0.15 | smooth-max constant |
| `FalloffExponent` | 1.6 | higher = steeper shores |
| `BaseOctaves` | 6 | fBm detail |
| `RidgeOctaves` | 4 | mountain spines |
| `WarpAmplitude` | 90 | world units of domain warp |
| `CoastWarpAmplitude` | 0.35 | fraction of island radius |
| `CoastWarpFrequency` | 0.004 | 1/world units |
| `MountainThreshold` | 0.55 | continent value where ridges take over |
| `AltitudeLapse` | 0.8 | temperature loss with height |
| `ErosionDroplets` | 400000 | |
| `ErosionMaxSteps` | 32 | per droplet |
| `Inertia` | 0.05 | |
| `CapacityFactor` | 4.0 | |
| `MinCapacity` | 0.01 | |
| `ErodeRate` / `DepositRate` | 0.3 / 0.3 | |
| `EvaporateRate` | 0.02 | |
| `ErosionBrushRadius` | 3 | heightmap samples |
| `DeterministicErosion` | false | true = single-threaded, reproducible |
| `AlphamapResolution` | 1024 | |
| `MaxTerrainLayers` | 12 | dedupe cap |

## Determinism

One `uint Seed` feeds an integer hash; every stage derives its own offsets from it. With
`DeterministicErosion = true`, two runs at one seed must produce byte-identical heightmaps.
With it false, layout, base field, climate and splat remain reproducible — only erosion
diverges.

## Performance budget

Target under 5s at 2048 on a desktop CPU, measured not assumed:

- Height field: 2049² samples × ~10 octave evaluations ≈ 21M noise lookups.
- Erosion: 400k droplets × up to 32 steps ≈ 13M steps.
- Memory: heights 2049² × 4B ≈ 16.8MB; alphamap 1024² × 12 layers × 4B ≈ 50MB worst case,
  ~12MB at the expected 3-4 deduped layers.

If measurement misses the budget, the first lever is `ErosionDroplets`, the second is adding
the Burst package (no redesign required — the jobs are already Burst-shaped).

## Behavior changes visible in play

- `WaterChance` disappears; ocean coverage is now a consequence of `SeaLevel01`,
  `IslandCount` and radii.
- Islands merge into bays and peninsulas where falloffs overlap.
- Erosion carves valleys and drainage lines and deposits sediment into beaches.
- Cliffs texture as rock via the slope term instead of banding by height.
- UnityChan's spawn moves. `Map.Start()` currently hardcodes
  `new Vector3(MapSize/2, 4, MapSize/2)`, which will be open ocean. New behavior: spawn at
  the highest sample within the largest island's radius, offset above the surface.
- The ocean plane is positioned at `SeaLevel01 * TerrainHeightScale` rather than the current
  hardcoded `y = 3`. The existing `MapSize * 1.37f / 1024f` scale factor for `WaterObject`
  is retained.

## Testing

`com.unity.test-framework 1.6.0` arrived with the Unity 6 upgrade, so the pure functions are
unit-testable. EditMode NUnit tests under `Assets/Tests/` with its own asmdef, written
before the implementation they cover:

- noise output stays within `0..1` across a large sampled domain, and is identical for a
  fixed seed
- fBm with more octaves adds detail without leaving range
- Poisson-disc output: no pair closer than `IslandMinSpacing`, all centers inside the map rect
- `smoothMax(a,b,k) >= max(a,b) - k` and is monotonic in both arguments
- splat weights sum to 1 within tolerance at every sampled texel, and no weight is negative
- erosion produces no `NaN`/`Inf` and conserves total height within a tolerance
- `DeterministicErosion = true` gives byte-identical heightmaps across two runs at one seed

Run with `Unity.exe -runTests -testPlatform EditMode -projectPath <repo>`, which requires the
Editor closed. Visual confirmation in Play mode is a separate manual step.

## Scene migration

`TerrainGenerator.unity` needs rewiring, and `.gitattributes` has no Unity YAML merge driver,
so scene conflicts must be resolved side-whole rather than hand-merged.

Steps, to be done once implementation compiles:

1. Remove the six `UnityTerrainGenerator` components from the biome GameObjects.
2. Add one `TerrainBuilder` to `TerrainController` and reference it from `Map`.
3. Re-tune each `Biome`'s new temperature/moisture/height/slope envelopes. Existing
   `TerrainTextures` assignments survive untouched — `TerrainLayer`s are built from them at
   runtime specifically to avoid re-authoring texture references.
4. Set `Map.SeaLevel01` and the island knobs; the removed grid fields vanish from the inspector.

## Risks

- **Layer budget.** More than four active `TerrainLayer`s costs extra render passes in the
  built-in terrain shader. Mitigated by dedupe and the cap; measure frame time after.
- **Texture repetition.** A single 2048 terrain with few layers tiles visibly. Splat noise
  jitter mitigates the boundaries; macro-variation is out of scope here.
- **Erosion tuning is empirical.** The defaults above are starting points; expect a tuning
  pass with visual review.
- **Single terrain LOD.** One 2048 terrain loses per-chunk culling. Acceptable at this scale;
  revisit only if frame time regresses.
