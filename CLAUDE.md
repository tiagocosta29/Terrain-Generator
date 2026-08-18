# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Procedural archipelago generator in Unity3D (README: "Biome based configuration, Highly customizable"). Unity **2018.2.7f1** (`ProjectSettings/ProjectVersion.txt`), legacy built-in render pipeline.

## Commands

No test suite, no lint config, no CI, no build scripts. Work happens in the Unity Editor.

- **Run the generator:** open the project in Unity 2018.2.7f1, open `Assets/Scenes/TerrainGenerator.unity`, press Play. Generation runs entirely from `Map.Start()` — there is no editor-time generation button, so nothing renders until Play mode.
  - `ProjectSettings/EditorBuildSettings.asset` lists only `SampleScene.unity`, which does **not** contain the `Map` component. `TerrainGenerator.unity` is the real scene.
- **Headless compile check** (fastest way to verify C# changes without the GUI):
  ```
  Unity.exe -batchmode -quit -projectPath "<repo>" -logFile -
  ```
- **Player build:**
  ```
  Unity.exe -batchmode -quit -projectPath "<repo>" -buildWindows64Player Build/TerrainGenerator.exe -logFile -
  ```

Generated files (`Assembly-CSharp*.csproj`, both `.sln`, `.vs/`) are committed but Unity rewrites them; avoid committing that churn. `.gitignore` only covers `Temp/`, `Library/`, `obj/`.

`.gitattributes` sets only `* text=auto` — there is no Unity YAML merge driver and no `*.unity -merge` / binary marking. `.unity` scene and `.asset` files will be line-merged by git and can silently corrupt. Resolve any scene/asset conflict by taking one side whole, never by hand-merging hunks.

## Architecture

Project code is only `Assets/Scripts/` (~530 lines, 5 files). Everything else under `Assets/` is vendored third-party — do not edit: `PostProcessing/` (Unity Post Processing Stack v1), `UnityChan/` (player character + its own camera/animation scripts), `LowPolyWater_Pack/`, `Fantasy Skybox FREE/`.

Generation pipeline, one pass at Play:

```
Map.Start()
  └─ DrawMapEven()  or  DrawMapRandomRecursive()      // pick cells, pick a Biome per cell
       └─ Biome.BuildTerrain(size, x, y, heightScale, deepnessLevel)
            ├─ Init()          randomize perlin origin/scale + island radius
            ├─ PerlinNoise()   size×size float matrix, then ApplyMask()
            └─ UnityTerrainGenerator.SetData(...)  →  SetTextures(...)  →  SetSplatMap()
```

**`Map.cs`** — scene entry point and all tuning. Two mutually exclusive subdivision modes selected by the `EvenDivision` bool, and `DivisionCells` **means different things in each**:
- `EvenDivision = true` → `DrawMapEven()`: uniform grid, `DivisionCells` is the grid dimension (4 → 16 cells).
- `EvenDivision = false` → `DrawMapRandomRecursive()`: quadtree, `DivisionCells` is the max recursion depth.

`DivisionChance` is inverted from its name: `subdivided = rand.NextDouble() > DivisionChance`, so **higher** `DivisionChance` = **fewer** subdivisions. `DrawMapRandom()` is dead legacy code (its own comment says so) kept alongside the recursive version.

`RandomBiome()` rolls land vs. water against `tempWaterChance`; each water pick drops `tempWaterChance` by 10 and each land pick resets it to `WaterChance`, so water clusters are self-limiting.

**`Biome.cs`** — one MonoBehaviour per biome type, living as a plain GameObject in the scene (no prefabs involved), referenced from `Map.BiomeList` / `Map.WaterBiome`. Critical consequence: **the same Biome instance is reused for every cell of that type**, and `BuildTerrain` mutates its own fields (`terrainSize`, `terrainRadius`, `scale`, `biomeMatrix`). State does not persist per-terrain — anything you need after generation must be copied out during `BuildTerrain`. Generation is therefore strictly sequential; do not parallelize or coroutine it without giving each cell its own Biome instance.

Per-biome inspector config: perlin min/max origin and scale, min/max island radius, `Enums.MaskType`, and `TerrainTextures`.

**Scene wiring (`TerrainGenerator.unity`)** — all authoring is here, none in code. Under a `Biomes` parent sit 6 biome GameObjects, each with one `Biome` **and** its own `UnityTerrainGenerator` (paired 1:1): `Desert` (Circle), `Plains` (Square), `Snow` (Rectangule), `SnowCircle` (Circle), `Water` (Flat), `Cage` (Oval). The `BiomeName` string field is debug-only and stale — `Snow`, `SnowCircle`, and `Cage` all carry `BiomeName: Plains`. Trust the GameObject name and `TerrainMask`, not `BiomeName`. Tuning a biome means editing the scene, not the C#.

`ApplyMask()` multiplies the noise by a radial falloff whose shape comes from `Enums.MaskType` (`Flat` short-circuits the cell to height 0). `deepnessLevel` divides the perlin scale so deeper quadtree cells get proportionally larger features.

**`UnityTerrainGenerator.cs`** — one component, many terrains. `Init()` is called from `SetData()` and **creates a new `GameObject("Terrain")`** with `Terrain` + `TerrainCollider` each time, so a single generator component spawns one GameObject per map cell, positioned at `(xpos, 0, ypos)`. The component's `terrain`/`terrainData` fields always point at the most recent one.

`SetSplatMap()` hardcodes three splat layers (indices 0/1/2) chosen by normalized height (`<0.1`, `<0.5`, else). **`Biome.TerrainTextures` must contain exactly 3 textures** or this throws — the field's comment says the same.

**Legacy Terrain API:** `SplatPrototype`, `terrainData.splatPrototypes`, and `Terrain.MaterialType.BuiltInLegacyDiffuse` were removed/deprecated after 2018.3. Upgrading the Unity version requires rewriting `UnityTerrainGenerator` against `TerrainLayer`.

**`JukeBox.cs`** — unrelated to generation: shuffles `Assets/Resources/Sound` clips on an `AudioSource`, polling `isPlaying` in `Update()`.
