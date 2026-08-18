# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Procedural archipelago generator in Unity3D (README: "Biome based configuration, Highly customizable"). Unity **6000.0.74f1**, built-in render pipeline.

Generation is one continuous world-space field: a Poisson-style island scatter feeds a domain-warped fBm + ridged height field, droplet hydraulic erosion carves it, then a climate-driven slope-aware splatmap paints it onto a single `Terrain`. There are no cells and no per-cell noise origins — that is what keeps the terrain seamless.

Design and implementation history live in `docs/superpowers/specs/2026-08-18-organic-terrain-design.md` and `docs/superpowers/plans/2026-08-18-organic-terrain.md`.

## Commands

56 EditMode tests via Unity Test Framework 1.6.0. **They require the Unity Editor to be CLOSED** — a running Editor holds the project lock and `-runTests` fails.

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.0.74f1\Editor\Unity.exe" -runTests -batchmode `
  -projectPath "E:\Unity\IslandGenerator\Terrain-Generator" -testPlatform EditMode `
  -testResults "$env:TEMP\tr.xml" -logFile -
Select-String -Path "$env:TEMP\tr.xml" -Pattern 'test-case.*result="Failed"'
```

Single test: append `-testFilter "NoiseTests.Gradient2D_StaysInRange"`.

Three traps that cost real time, all verified:

- **Never pass `-quit` together with `-runTests`.** Unity exits before the NUnit runner fires: zero tests run, no results XML written, and it looks like success. `-quit` is correct only for the compile-check command below.
- **`$LASTEXITCODE` is unreliable** for `-runTests` here — Unity detaches. Judge pass/fail by parsing the results XML.
- A newly created `.cs` `.meta` in batchmode contains only `fileFormatVersion` and `guid`, with no `MonoImporter:` stanza. That is normal; the stanza is added later when the Editor GUI imports. Never hand-write meta content.

Headless compile check (`-quit` is correct here):

```
Unity.exe -batchmode -quit -projectPath "<repo>" -logFile -
```

Run the generator: open `Assets/Scenes/TerrainGenerator.unity` and press Play. Generation runs from `Map.Start()`; there is no editor-time generation button. `ProjectSettings/EditorBuildSettings.asset` lists only `SampleScene.unity`, which does **not** contain the `Map` component — `TerrainGenerator.unity` is the real scene.

**Production generation takes ~10 s** at the defaults (2048 map, 2049 heightmap, 400000 droplets), measured. `Generate()` is synchronous, so Play hard-freezes for that long with no feedback. Levers in order: `ErosionDroplets`, then the Burst package (jobs are already Burst-shaped), then a gradient LUT to replace `Noise.Gradient2D`'s `Mathf.Cos`/`Mathf.Sin`.

Generated files (`Assembly-CSharp*.csproj`, both `.sln`, `IslandGen*.csproj`, `.vs/`) are rewritten by Unity — never commit that churn. `Assets/MobileDependencyResolver/` is Google EDM, auto-extracted by `com.unity.ads`; leave it untracked.

`.gitattributes` sets only `* text=auto` — there is no Unity YAML merge driver. `.unity` and `.asset` files will be line-merged by git and can silently corrupt. Resolve any scene/asset conflict by taking one side whole, never by hand-merging hunks.

## Architecture

Project code is `Assets/Scripts/` plus `Assets/Scripts/Generation/`, all in assembly `IslandGen` (asmdef with an EMPTY `rootNamespace` — the scene references components by script GUID, and adding namespaces to `Map`/`Biome`/`JukeBox` would break those references). Tests live in `Assets/Tests/EditMode/` in assembly `IslandGen.Tests`. Everything else under `Assets/` is vendored — do not edit: `PostProcessing/`, `UnityChan/`, `LowPolyWater_Pack/`, `Fantasy Skybox FREE/`.

Pipeline, one pass at Play, everything derived from one `uint Seed`:

```
Map.Generate()
  1 IslandLayout.Generate     Poisson-style scatter, min spacing     main thread
  2 HeightFieldJob            warped fBm + ridged spines, islands
                              smooth-unioned                         IJobParallelFor
  3 ErosionJob                droplet hydraulic erosion, in place    Run or Schedule
  4 SplatJob                  climate + height + slope → weights     IJobParallelFor
                              (calls Climate statics inline)
  5 TerrainBuilder.Build      one Terrain, TerrainLayer API          main thread
```

### Contracts that span files — break these and the failure is silent

- **`Heights` is row-major `y * Resolution + x`**, values in [0,1]. Held by `HeightFieldJob`, `ErosionJob`, `SplatJob`, `TerrainBuilder`, `Map.FindSpawnPoint`.
- **`Weights` is `(y * AlphaResolution + x) * LayerCount + layer`**, each texel summing to 1.
- **World-space mapping always uses the `N - 1` denominator**: sample `x` → world `x * MapSize / (Resolution - 1)`. Using `N` instead offsets texturing against terrain by up to a cell.
- **`SetHeights` takes `[y, x]` and `SetAlphamaps` takes `[y, x, layer]`.** A transpose in `TerrainBuilder`'s conversion loops rotates terrain against its own texturing and still passes centre-sampling tests.
- **Erosion mutates `Heights` in place before `SplatJob` reads it**, and `_heights` is snapshotted post-erosion, so spawn, slope texturing and the applied heightmap all agree. Don't reorder those stages.

### Job-safety rules

`Mathf.PerlinNoise` is a native engine call and is **illegal inside a job** — that is why `Noise.cs` is a hand-written pure-C# gradient noise. `Unity.Mathematics` is **not installed** (it ships with Burst/Collections), so use `Vector2`/`Mathf`/`float`, never `float2` or `math.*`. No `UnityEngine.Random` or `System.Random` in generation — all randomness flows from `Seed` through `Noise.Hash` and `Rng` (xorshift32), which is what makes output reproducible.

### Sharp edges worth knowing

- **`FieldMath.SmoothMax` is commutative but NOT associative.** `HeightFieldJob` folds it over the island array, so terrain depends on island *order* — iterate in plain ascending index order. `IslandLayout` returns a deterministically ordered list, which is what keeps a seed reproducible.
- `SmoothMax(0, 0, k) = k/4`, not 0. The fold therefore **skips falloffs of 0** (`if (f <= 0f) continue;`); without that, open ocean is lifted by up to `IslandBlend` and the `continent <= 0` early-out becomes dead code.
- **`OceanFloor01` and `IslandBlend` are coupled.** The union fold leaves a residual step of up to `IslandBlend` where a second island's falloff crosses zero, and it stays invisible only while `lerp(OceanFloor01, 1, IslandBlend) < SeaLevel01`. Defaults 0.22 / 0.10 / 0.35 give 0.298 < 0.35. `MapGenerationTests.OceanFloorAndIslandBlendKeepTheUnionArtifactSubmerged` pins this — if it fails, you retuned one value without the other.
- **`Climate.Temperature` saturates to exactly 0 over high ground** when `AltitudeLapse` is high (it was 0.8, now 0.45). At least one biome's temperature envelope must cover 0, or mountains go unpainted.
- `Envelope.Evaluate` returns exactly 1 across `[Min, Max]` regardless of feather width; a `Feather` of 0 is a hard gate. With `Max < Min` it returns 0 everywhere unless `2 * Feather > (Min - Max)`, which reopens a partial bump — inverted ranges are a misconfiguration, not a feature.
- `FieldMath.Smoothstep` treats reversed edges (`edge1 <= edge0`) as a hard step at `edge0`, not a descending ramp. Relevant because `RockSlopeMin`/`RockSlopeMax` are user-editable.
- `DeterministicErosion` chooses `job.Run(n)` (sequential, byte-reproducible) over `job.Schedule(n, 64)` (parallel, racy by design). One implementation, two call styles — don't add a second erosion path.
- `Terrain.materialType` is a no-op in Unity 6; `TerrainBuilder` sets `materialTemplate` explicitly. `SplatPrototype` is gone from the project.

### Files

`Map.cs` orchestrates and holds every tuning field. `Biome.cs` declares where a biome applies (temperature/moisture/height/slope `Envelope`s) plus its three textures — low, mid, high band — and owns **no geometry**. `TerrainLayerLibrary` dedupes textures into `TerrainLayer`s, capped at `MaxTerrainLayers` (12); more than 4 active layers costs extra render passes in the built-in terrain shader. `JukeBox.cs` is unrelated to generation.

Scene authoring lives in `TerrainGenerator.unity`: biome GameObjects under a `Biomes` parent, and `Map` needs its `Builder` field pointed at a `TerrainBuilder`. The `BiomeName` string is debug-only and was already stale before this rewrite — trust the GameObject name.
