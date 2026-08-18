# Organic Terrain Generation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the grid of independent Perlin blobs with one continuous, eroded, world-space terrain field so the archipelago reads as natural landform.

**Architecture:** A single Unity `Terrain` (2049 heightmap) is filled by a staged pipeline — Poisson-disc island layout, a domain-warped fBm + ridged height field with smooth-unioned island falloffs, droplet hydraulic erosion, then climate-driven blended splatmapping. All heavy stages are `IJobParallelFor` over `NativeArray<float>`. Biomes stop owning geometry and become climate envelopes plus texture sets.

**Tech Stack:** Unity 6000.0.74f1, built-in render pipeline, C# Job System + `NativeArray` (core, no new packages), Unity Test Framework 1.6.0 (EditMode NUnit).

**Spec:** `docs/superpowers/specs/2026-08-18-organic-terrain-design.md`

## Global Constraints

- Unity **6000.0.74f1**, built-in render pipeline. No new packages may be added.
- **Never call `Mathf.PerlinNoise`** — it is a native engine call and is illegal inside jobs. All noise is the pure C# gradient noise from Task 2.
- **`Unity.Mathematics` is unavailable** (ships with Burst/Collections, neither installed). Use `UnityEngine.Vector2`, `Mathf`, and `float`. No `float2`, no `math.*`. *(Deviation from spec, which wrote `float2`.)*
- **No `UnityEngine.Random` and no `System.Random`** anywhere in generation code — all randomness derives from the `uint Seed` via the hash in Task 2. This is what fixes the existing time-seeded `System.Random` bug in `DrawMapRandomRecursive`.
- Single `Terrain`, `heightmapResolution = 2049`, `alphamapResolution = 1024`, `MaxTerrainLayers = 12`.
- `Terrain.materialType` is a no-op in Unity 6 — set `materialTemplate` explicitly instead. Use `TerrainLayer`, never `SplatPrototype`.
- `terrainData.SetHeights` takes `float[y, x]`; `SetAlphamaps` takes `float[y, x, layer]`. Index in that order.
- **Tests require the Unity Editor to be CLOSED** — a running Editor holds the project lock and `-runTests` will fail. Close it before every test step.
- Work on branch `organic-terrain`. Commit after every task.

### Running tests

All tests:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.0.74f1\Editor\Unity.exe" -runTests -batchmode `
  -projectPath "E:\Unity\IslandGenerator\Terrain-Generator" -testPlatform EditMode `
  -testResults "$env:TEMP\tr.xml" -logFile -
if ($LASTEXITCODE -eq 0) { "ALL PASSED" } else { "FAILURES (exit $LASTEXITCODE)" }
Select-String -Path "$env:TEMP\tr.xml" -Pattern 'test-case.*result="Failed"' | ForEach-Object { $_.Line.Trim() }
```

A single test — append `-testFilter "NoiseTests.Gradient2D_StaysInRange"`. Exit code 0 means all passed; 2 means test failures.

---

## File Structure

| File | Responsibility |
|---|---|
| `Assets/Scripts/IslandGen.asmdef` | makes `Assets/Scripts` a named assembly so tests can reference it |
| `Assets/Tests/EditMode/IslandGen.Tests.asmdef` | EditMode test assembly |
| `Assets/Scripts/Generation/Rng.cs` | deterministic xorshift RNG struct |
| `Assets/Scripts/Generation/Noise.cs` | hash, gradient noise, fBm, ridged, domain warp |
| `Assets/Scripts/Generation/FieldMath.cs` | smooth-max, smoothstep, island falloff |
| `Assets/Scripts/Generation/Island.cs` | `Island` struct |
| `Assets/Scripts/Generation/IslandLayout.cs` | Poisson-style island scatter |
| `Assets/Scripts/Generation/HeightFieldJob.cs` | base field + island union |
| `Assets/Scripts/Generation/ErosionBrush.cs` | brush offset/weight tables |
| `Assets/Scripts/Generation/ErosionJob.cs` | droplet hydraulic erosion |
| `Assets/Scripts/Generation/Climate.cs` | temperature/moisture evaluation |
| `Assets/Scripts/Generation/Envelope.cs` | feathered range weight |
| `Assets/Scripts/Generation/BiomeData.cs` | blittable biome record for jobs |
| `Assets/Scripts/Generation/SplatJob.cs` | layer weights from climate/height/slope |
| `Assets/Scripts/Generation/TerrainLayerLibrary.cs` | `Texture2D` → deduped `TerrainLayer` |
| `Assets/Scripts/Generation/TerrainBuilder.cs` | builds the single terrain, applies data |
| `Assets/Scripts/Map.cs` | orchestrator (rewritten) |
| `Assets/Scripts/Biome.cs` | climate envelopes + textures (rewritten) |
| `Assets/Scripts/Enums.cs` | `MaskType` removed |
| `Assets/Scripts/UnityTerrainGenerator.cs` | deleted |

### Deviations from the spec (deliberate, noted here so review catches them)

1. `Vector2`/`Mathf` instead of `float2`/`math` — `Unity.Mathematics` is not installed.
2. **Climate is static functions, not a job with its own arrays.** Stage 4 of the spec would allocate two extra 1024² buffers to be read once by stage 5. `Climate.cs` is called inline from `SplatJob` instead. Same output, two fewer allocations.
3. `ErosionJob` gains a `Gravity` parameter (default `4.0`) — the spec's speed update needs it and omitted it.
4. Droplets deposit leftover sediment when their loop ends, so the mass-conservation test has a tight tolerance.
5. `DeterministicErosion` is implemented as `job.Run(n)` versus `job.Schedule(n, 64)` — identical code path, sequential execution, so no duplicate erosion implementation exists.

---

## Task 1: Assembly definitions and test harness

**Files:**
- Create: `Assets/Scripts/IslandGen.asmdef`
- Create: `Assets/Tests/EditMode/IslandGen.Tests.asmdef`
- Test: `Assets/Tests/EditMode/HarnessTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: assembly `IslandGen` containing everything under `Assets/Scripts`; assembly `IslandGen.Tests` referencing it. Every later task's test file lives in `Assets/Tests/EditMode/`.

An EditMode test assembly **cannot** reference the predefined `Assembly-CSharp`, so `Assets/Scripts` must become a named assembly. Moving `Map`/`Biome`/`JukeBox` into an assembly is safe: the scene references scripts by file GUID, which does not change. Keep `rootNamespace` empty so Unity does not add namespaces to existing classes and break those references.

- [ ] **Step 1: Create the runtime assembly definition**

`Assets/Scripts/IslandGen.asmdef`:

```json
{
    "name": "IslandGen",
    "rootNamespace": "",
    "references": [],
    "includePlatforms": [],
    "excludePlatforms": [],
    "allowUnsafeCode": false,
    "overrideReferences": false,
    "precompiledReferences": [],
    "autoReferenced": true,
    "defineConstraints": [],
    "versionDefines": [],
    "noEngineReferences": false
}
```

- [ ] **Step 2: Create the test assembly definition**

`Assets/Tests/EditMode/IslandGen.Tests.asmdef`:

```json
{
    "name": "IslandGen.Tests",
    "rootNamespace": "",
    "references": [
        "IslandGen",
        "UnityEngine.TestRunner",
        "UnityEditor.TestRunner"
    ],
    "includePlatforms": [ "Editor" ],
    "excludePlatforms": [],
    "allowUnsafeCode": false,
    "overrideReferences": true,
    "precompiledReferences": [ "nunit.framework.dll" ],
    "autoReferenced": false,
    "defineConstraints": [ "UNITY_INCLUDE_TESTS" ],
    "versionDefines": [],
    "noEngineReferences": false
}
```

- [ ] **Step 3: Write a smoke test that proves the harness runs**

`Assets/Tests/EditMode/HarnessTests.cs`:

```csharp
using NUnit.Framework;

public class HarnessTests
{
    [Test]
    public void Harness_CanSeeRuntimeAssembly()
    {
        // Map lives in Assets/Scripts; if the asmdef wiring is wrong this will not compile.
        Assert.IsNotNull(typeof(Map));
    }
}
```

- [ ] **Step 4: Close the Unity Editor, then run the test**

Run the all-tests command from Global Constraints.
Expected: PASS, exit code 0. If it reports the project is locked, the Editor is still open.

- [ ] **Step 5: Commit**

```bash
git add Assets/Scripts/IslandGen.asmdef Assets/Tests
git commit -m "test: add IslandGen assembly definitions and EditMode harness"
```

---

## Task 2: Deterministic RNG and noise core

**Files:**
- Create: `Assets/Scripts/Generation/Rng.cs`, `Assets/Scripts/Generation/Noise.cs`
- Test: `Assets/Tests/EditMode/NoiseTests.cs`

**Interfaces:**
- Consumes: Task 1 assemblies
- Produces:
  - `struct Rng { Rng(uint seed); uint NextUInt(); float NextFloat(); float Range(float a, float b); }`
  - `static class Noise` with `uint Hash(uint x)`, `float Hash01(uint h)`, `float Gradient2D(float x, float y, uint seed)` returning −1..1, `float Fbm(float x, float y, uint seed, int octaves, float frequency)` returning −1..1, `float Fbm01(...)` returning 0..1, `float Ridged(float x, float y, uint seed, int octaves, float frequency)` returning 0..1, `Vector2 Warp(Vector2 p, uint seed, float amplitude, float frequency, int octaves)`

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/NoiseTests.cs`:

```csharp
using NUnit.Framework;
using UnityEngine;
using IslandGen.Generation;

public class NoiseTests
{
    [Test]
    public void Gradient2D_StaysInRange()
    {
        for (int i = 0; i < 20000; i++)
        {
            float x = i * 0.37f, y = i * 0.11f;
            float n = Noise.Gradient2D(x, y, 1234u);
            Assert.GreaterOrEqual(n, -1f, $"at {x},{y}");
            Assert.LessOrEqual(n, 1f, $"at {x},{y}");
        }
    }

    [Test]
    public void Gradient2D_IsDeterministicForSeed()
    {
        float a = Noise.Gradient2D(12.5f, -3.25f, 99u);
        float b = Noise.Gradient2D(12.5f, -3.25f, 99u);
        Assert.AreEqual(a, b);
        Assert.AreNotEqual(a, Noise.Gradient2D(12.5f, -3.25f, 100u));
    }

    [Test]
    public void Fbm01_StaysInUnitRange()
    {
        for (int i = 0; i < 20000; i++)
        {
            float v = Noise.Fbm01(i * 0.013f, i * 0.029f, 7u, 6, 1f);
            Assert.GreaterOrEqual(v, 0f);
            Assert.LessOrEqual(v, 1f);
        }
    }

    [Test]
    public void Ridged_StaysInUnitRange()
    {
        for (int i = 0; i < 20000; i++)
        {
            float v = Noise.Ridged(i * 0.017f, i * 0.023f, 5u, 4, 1f);
            Assert.GreaterOrEqual(v, 0f);
            Assert.LessOrEqual(v, 1f);
        }
    }

    [Test]
    public void Fbm_MoreOctavesAddsDetail()
    {
        // Higher octave count must change the value: proves octaves are actually summed.
        float one = Noise.Fbm(3.3f, 4.4f, 42u, 1, 1f);
        float six = Noise.Fbm(3.3f, 4.4f, 42u, 6, 1f);
        Assert.AreNotEqual(one, six);
    }

    [Test]
    public void Rng_IsDeterministicAndInRange()
    {
        var a = new Rng(2024u);
        var b = new Rng(2024u);
        for (int i = 0; i < 1000; i++)
        {
            float va = a.NextFloat();
            Assert.AreEqual(va, b.NextFloat());
            Assert.GreaterOrEqual(va, 0f);
            Assert.Less(va, 1f);
        }
    }

    [Test]
    public void Warp_DisplacesByAtMostAmplitude()
    {
        var p = new Vector2(100f, 200f);
        var w = Noise.Warp(p, 3u, 50f, 0.01f, 3);
        Assert.LessOrEqual(Mathf.Abs(w.x - p.x), 50.001f);
        Assert.LessOrEqual(Mathf.Abs(w.y - p.y), 50.001f);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "NoiseTests"`.
Expected: compile error — `Noise`/`Rng` do not exist.

- [ ] **Step 3: Implement `Rng.cs`**

```csharp
namespace IslandGen.Generation
{
    /// <summary>Deterministic xorshift32. Blittable, so it is legal inside jobs.</summary>
    public struct Rng
    {
        uint _state;

        public Rng(uint seed)
        {
            _state = seed == 0u ? 0x9E3779B9u : seed;
        }

        public uint NextUInt()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state;
        }

        /// <summary>Uniform in [0,1).</summary>
        public float NextFloat()
        {
            return (NextUInt() & 0xFFFFFFu) / 16777216f;
        }

        public float Range(float min, float max)
        {
            return min + (max - min) * NextFloat();
        }
    }
}
```

- [ ] **Step 4: Implement `Noise.cs`**

```csharp
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Pure C# gradient noise. Deliberately does NOT use Mathf.PerlinNoise, which is a
    /// native engine call and cannot be used inside jobs.
    /// </summary>
    public static class Noise
    {
        const float Tau = 6.28318530718f;
        // 2D gradient noise peaks at sqrt(2)/2; scale to fill -1..1.
        const float GradientNormalize = 1.41421356f;

        public static uint Hash(uint x)
        {
            x ^= 2747636419u; x *= 2654435769u;
            x ^= x >> 16;      x *= 2654435769u;
            x ^= x >> 16;      x *= 2654435769u;
            return x;
        }

        public static uint Hash(int x, int y, uint seed)
        {
            return Hash((uint)x * 73856093u ^ (uint)y * 19349663u ^ seed);
        }

        /// <summary>Uniform in [0,1) from a hash value.</summary>
        public static float Hash01(uint h)
        {
            return (h & 0xFFFFFFu) / 16777216f;
        }

        static void Gradient(int ix, int iy, uint seed, out float gx, out float gy)
        {
            float angle = Hash01(Hash(ix, iy, seed)) * Tau;
            gx = Mathf.Cos(angle);
            gy = Mathf.Sin(angle);
        }

        static float Fade(float t)
        {
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        /// <summary>Gradient (Perlin-style) noise in -1..1.</summary>
        public static float Gradient2D(float x, float y, uint seed)
        {
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.FloorToInt(y);
            float fx = x - x0;
            float fy = y - y0;

            Gradient(x0,     y0,     seed, out float g00x, out float g00y);
            Gradient(x0 + 1, y0,     seed, out float g10x, out float g10y);
            Gradient(x0,     y0 + 1, seed, out float g01x, out float g01y);
            Gradient(x0 + 1, y0 + 1, seed, out float g11x, out float g11y);

            float d00 = g00x * fx         + g00y * fy;
            float d10 = g10x * (fx - 1f)  + g10y * fy;
            float d01 = g01x * fx         + g01y * (fy - 1f);
            float d11 = g11x * (fx - 1f)  + g11y * (fy - 1f);

            float u = Fade(fx);
            float v = Fade(fy);

            float bottom = Mathf.Lerp(d00, d10, u);
            float top    = Mathf.Lerp(d01, d11, u);
            float n      = Mathf.Lerp(bottom, top, v) * GradientNormalize;

            return Mathf.Clamp(n, -1f, 1f);
        }

        /// <summary>Fractional Brownian motion in -1..1.</summary>
        public static float Fbm(float x, float y, uint seed, int octaves,
                                float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            float sum = 0f, amplitude = 1f, norm = 0f, f = frequency;
            int n = octaves < 1 ? 1 : octaves;

            for (int i = 0; i < n; i++)
            {
                sum += amplitude * Gradient2D(x * f, y * f, seed + (uint)i * 1013u);
                norm += amplitude;
                amplitude *= gain;
                f *= lacunarity;
            }

            return Mathf.Clamp(sum / norm, -1f, 1f);
        }

        /// <summary>fBm remapped to 0..1.</summary>
        public static float Fbm01(float x, float y, uint seed, int octaves,
                                  float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            return Fbm(x, y, seed, octaves, frequency, lacunarity, gain) * 0.5f + 0.5f;
        }

        /// <summary>Ridged multifractal in 0..1. Produces mountain spines, not rolling hills.</summary>
        public static float Ridged(float x, float y, uint seed, int octaves,
                                   float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            float sum = 0f, amplitude = 1f, norm = 0f, f = frequency;
            int n = octaves < 1 ? 1 : octaves;

            for (int i = 0; i < n; i++)
            {
                float r = 1f - Mathf.Abs(Gradient2D(x * f, y * f, seed + (uint)i * 7919u));
                sum += amplitude * r * r;
                norm += amplitude;
                amplitude *= gain;
                f *= lacunarity;
            }

            return Mathf.Clamp01(sum / norm);
        }

        /// <summary>Domain warp: displaces p by up to amplitude world units.</summary>
        public static Vector2 Warp(Vector2 p, uint seed, float amplitude,
                                   float frequency, int octaves)
        {
            float wx = Fbm(p.x, p.y, seed ^ 0x9E3779B9u, octaves, frequency);
            float wy = Fbm(p.x, p.y, seed ^ 0x85EBCA6Bu, octaves, frequency);
            return new Vector2(p.x + amplitude * wx, p.y + amplitude * wy);
        }
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run with `-testFilter "NoiseTests"`. Expected: 7 tests PASS.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Generation Assets/Tests/EditMode/NoiseTests.cs
git commit -m "feat: job-safe deterministic gradient noise, fBm, ridged and domain warp"
```

---

## Task 3: Field math — smooth-max, smoothstep, island falloff

**Files:**
- Create: `Assets/Scripts/Generation/FieldMath.cs`
- Test: `Assets/Tests/EditMode/FieldMathTests.cs`

**Interfaces:**
- Consumes: nothing from earlier tasks
- Produces: `static class FieldMath` with `float SmoothMax(float a, float b, float k)`, `float Smoothstep(float edge0, float edge1, float v)`, `float IslandFalloff(float distance, float radius, float coastWarp, float exponent)`

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/FieldMathTests.cs`:

```csharp
using NUnit.Framework;
using UnityEngine;
using IslandGen.Generation;

public class FieldMathTests
{
    [Test]
    public void SmoothMax_IsAtLeastHardMaxAndBoundedAbove()
    {
        const float k = 0.2f;
        for (int i = 0; i < 500; i++)
        {
            float a = i * 0.004f;
            float b = 1f - a;
            float s = FieldMath.SmoothMax(a, b, k);
            Assert.GreaterOrEqual(s, Mathf.Max(a, b) - 1e-5f);
            Assert.LessOrEqual(s, Mathf.Max(a, b) + k * 0.25f + 1e-5f);
        }
    }

    [Test]
    public void SmoothMax_IsMonotonicInFirstArgument()
    {
        float prev = float.NegativeInfinity;
        for (int i = 0; i <= 100; i++)
        {
            float s = FieldMath.SmoothMax(i * 0.01f, 0.5f, 0.15f);
            Assert.GreaterOrEqual(s, prev - 1e-6f);
            prev = s;
        }
    }

    [Test]
    public void SmoothMax_WithZeroSmoothingEqualsHardMax()
    {
        Assert.AreEqual(0.7f, FieldMath.SmoothMax(0.7f, 0.3f, 0f), 1e-6f);
    }

    [Test]
    public void IslandFalloff_IsOneAtCentreAndZeroBeyondRadius()
    {
        Assert.AreEqual(1f, FieldMath.IslandFalloff(0f, 100f, 0f, 1.6f), 1e-5f);
        Assert.AreEqual(0f, FieldMath.IslandFalloff(150f, 100f, 0f, 1.6f), 1e-6f);
        Assert.AreEqual(0f, FieldMath.IslandFalloff(100f, 100f, 0f, 1.6f), 1e-6f);
    }

    [Test]
    public void IslandFalloff_DecreasesWithDistance()
    {
        float prev = float.PositiveInfinity;
        for (int i = 0; i <= 100; i++)
        {
            float f = FieldMath.IslandFalloff(i, 100f, 0f, 1.6f);
            Assert.LessOrEqual(f, prev + 1e-6f);
            prev = f;
        }
    }

    [Test]
    public void IslandFalloff_PositiveCoastWarpShrinksTheIsland()
    {
        float plain = FieldMath.IslandFalloff(50f, 100f, 0f, 1.6f);
        float warped = FieldMath.IslandFalloff(50f, 100f, 0.4f, 1.6f);
        Assert.Less(warped, plain);
    }

    [Test]
    public void Smoothstep_ClampsOutsideEdges()
    {
        Assert.AreEqual(0f, FieldMath.Smoothstep(2f, 5f, 1f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.Smoothstep(2f, 5f, 9f), 1e-6f);
        Assert.AreEqual(0.5f, FieldMath.Smoothstep(2f, 5f, 3.5f), 1e-5f);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "FieldMathTests"`. Expected: compile error — `FieldMath` does not exist.

- [ ] **Step 3: Implement `FieldMath.cs`**

```csharp
using UnityEngine;

namespace IslandGen.Generation
{
    public static class FieldMath
    {
        /// <summary>
        /// Polynomial smooth maximum. Overlapping island falloffs merge into bays and
        /// peninsulas instead of intersecting with a visible crease.
        /// Result is in [max(a,b), max(a,b) + k/4].
        /// </summary>
        public static float SmoothMax(float a, float b, float k)
        {
            if (k <= 0f) return Mathf.Max(a, b);
            float h = Mathf.Clamp01(0.5f + 0.5f * (a - b) / k);
            return Mathf.Lerp(b, a, h) + k * h * (1f - h);
        }

        public static float Smoothstep(float edge0, float edge1, float v)
        {
            if (edge1 - edge0 <= 1e-9f) return v < edge0 ? 0f : 1f;
            float t = Mathf.Clamp01((v - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Radial island falloff in 0..1. coastWarp is a per-sample noise term that
        /// pushes the effective distance in or out, breaking the circular silhouette.
        /// </summary>
        public static float IslandFalloff(float distance, float radius,
                                          float coastWarp, float exponent)
        {
            if (radius <= 0f) return 0f;
            float d = distance / radius * (1f + coastWarp);
            float t = Mathf.Clamp01(1f - d);
            t = t * t * (3f - 2f * t);
            return exponent == 1f ? t : Mathf.Pow(t, exponent);
        }
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run with `-testFilter "FieldMathTests"`. Expected: 7 tests PASS.

- [ ] **Step 5: Commit**

```bash
git add Assets/Scripts/Generation/FieldMath.cs Assets/Tests/EditMode/FieldMathTests.cs
git commit -m "feat: smooth-max, smoothstep and warped island falloff"
```

---

## Task 4: Island layout

**Files:**
- Create: `Assets/Scripts/Generation/Island.cs`, `Assets/Scripts/Generation/IslandLayout.cs`
- Test: `Assets/Tests/EditMode/IslandLayoutTests.cs`

**Interfaces:**
- Consumes: `Rng` (Task 2)
- Produces:
  - `struct Island { public Vector2 Center; public float Radius; }` — blittable, used in `NativeArray<Island>`
  - `static class IslandLayout` with `List<Island> Generate(int count, float minSpacing, float radiusMin, float radiusMax, float mapSize, float margin, uint seed, int maxAttempts = 4096)`

Dart-throwing with rejection, not full Bridson — 12 islands does not justify a spatial grid.

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/IslandLayoutTests.cs`:

```csharp
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using IslandGen.Generation;

public class IslandLayoutTests
{
    static List<Island> Layout(uint seed)
    {
        return IslandLayout.Generate(
            count: 12, minSpacing: 260f, radiusMin: 120f, radiusMax: 380f,
            mapSize: 2048f, margin: 100f, seed: seed);
    }

    [Test]
    public void NoTwoIslandsAreCloserThanMinSpacing()
    {
        var islands = Layout(11u);
        for (int i = 0; i < islands.Count; i++)
            for (int j = i + 1; j < islands.Count; j++)
                Assert.GreaterOrEqual(
                    Vector2.Distance(islands[i].Center, islands[j].Center), 260f - 1e-3f,
                    $"islands {i} and {j} too close");
    }

    [Test]
    public void AllCentresLieInsideTheMapMargin()
    {
        foreach (var island in Layout(12u))
        {
            Assert.GreaterOrEqual(island.Center.x, 100f);
            Assert.LessOrEqual(island.Center.x, 2048f - 100f);
            Assert.GreaterOrEqual(island.Center.y, 100f);
            Assert.LessOrEqual(island.Center.y, 2048f - 100f);
        }
    }

    [Test]
    public void RadiiLieInRequestedRange()
    {
        foreach (var island in Layout(13u))
        {
            Assert.GreaterOrEqual(island.Radius, 120f);
            Assert.LessOrEqual(island.Radius, 380f);
        }
    }

    [Test]
    public void NeverReturnsMoreThanRequested()
    {
        Assert.LessOrEqual(Layout(14u).Count, 12);
    }

    [Test]
    public void SameSeedGivesIdenticalLayout()
    {
        var a = Layout(99u);
        var b = Layout(99u);
        Assert.AreEqual(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.AreEqual(a[i].Center.x, b[i].Center.x);
            Assert.AreEqual(a[i].Center.y, b[i].Center.y);
            Assert.AreEqual(a[i].Radius, b[i].Radius);
        }
    }

    [Test]
    public void DifferentSeedsGiveDifferentLayouts()
    {
        var a = Layout(1u);
        var b = Layout(2u);
        Assert.AreNotEqual(a[0].Center, b[0].Center);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "IslandLayoutTests"`. Expected: compile error — `Island`/`IslandLayout` do not exist.

- [ ] **Step 3: Implement `Island.cs`**

```csharp
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>Blittable so it can live in a NativeArray passed to jobs.</summary>
    public struct Island
    {
        public Vector2 Center;
        public float Radius;
    }
}
```

- [ ] **Step 4: Implement `IslandLayout.cs`**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace IslandGen.Generation
{
    public static class IslandLayout
    {
        /// <summary>
        /// Scatters up to <paramref name="count"/> island centres, rejecting any candidate
        /// closer than <paramref name="minSpacing"/> to an accepted one. Returns fewer than
        /// requested when the map cannot fit them within maxAttempts.
        /// </summary>
        public static List<Island> Generate(int count, float minSpacing,
                                            float radiusMin, float radiusMax,
                                            float mapSize, float margin, uint seed,
                                            int maxAttempts = 4096)
        {
            var result = new List<Island>(count > 0 ? count : 0);
            if (count <= 0) return result;

            var rng = new Rng(Noise.Hash(seed ^ 0x51ED270Bu));
            float lo = margin;
            float hi = mapSize - margin;
            if (hi <= lo) return result;

            float minSpacingSq = minSpacing * minSpacing;

            for (int attempt = 0; attempt < maxAttempts && result.Count < count; attempt++)
            {
                var candidate = new Vector2(rng.Range(lo, hi), rng.Range(lo, hi));

                bool tooClose = false;
                for (int i = 0; i < result.Count; i++)
                {
                    if ((result[i].Center - candidate).sqrMagnitude < minSpacingSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                result.Add(new Island
                {
                    Center = candidate,
                    Radius = rng.Range(radiusMin, radiusMax)
                });
            }

            return result;
        }
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run with `-testFilter "IslandLayoutTests"`. Expected: 6 tests PASS.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Generation/Island.cs Assets/Scripts/Generation/IslandLayout.cs Assets/Tests/EditMode/IslandLayoutTests.cs
git commit -m "feat: deterministic island scatter with minimum spacing"
```

---

## Task 5: Height field job

**Files:**
- Create: `Assets/Scripts/Generation/HeightFieldJob.cs`
- Test: `Assets/Tests/EditMode/HeightFieldJobTests.cs`

**Interfaces:**
- Consumes: `Noise`, `FieldMath`, `Island`
- Produces: `struct HeightFieldJob : IJobParallelFor` with public fields `Resolution`, `MapSize`, `Seed`, `OceanFloor01`, `BaseOctaves`, `BaseFrequency`, `RidgeOctaves`, `RidgeFrequency`, `WarpAmplitude`, `WarpFrequency`, `CoastWarpAmplitude`, `CoastWarpFrequency`, `IslandBlend`, `FalloffExponent`, `MountainThreshold`, `[ReadOnly] NativeArray<Island> Islands`, `[WriteOnly] NativeArray<float> Heights`. `Heights` is row-major, length `Resolution * Resolution`, index `y * Resolution + x`, values 0..1.

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/HeightFieldJobTests.cs`:

```csharp
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using IslandGen.Generation;

public class HeightFieldJobTests
{
    const int Res = 129;
    const float MapSize = 512f;

    static HeightFieldJob MakeJob(NativeArray<Island> islands, NativeArray<float> heights)
    {
        return new HeightFieldJob
        {
            Resolution = Res,
            MapSize = MapSize,
            Seed = 4242u,
            OceanFloor01 = 0.10f,
            BaseOctaves = 6,
            BaseFrequency = 0.004f,
            RidgeOctaves = 4,
            RidgeFrequency = 0.006f,
            WarpAmplitude = 90f,
            WarpFrequency = 0.002f,
            CoastWarpAmplitude = 0.35f,
            CoastWarpFrequency = 0.004f,
            IslandBlend = 0.15f,
            FalloffExponent = 1.6f,
            MountainThreshold = 0.55f,
            Islands = islands,
            Heights = heights
        };
    }

    static NativeArray<float> Run(NativeArray<Island> islands)
    {
        var heights = new NativeArray<float>(Res * Res, Allocator.TempJob);
        MakeJob(islands, heights).Schedule(heights.Length, 64).Complete();
        return heights;
    }

    static NativeArray<Island> OneCentredIsland()
    {
        var islands = new NativeArray<Island>(1, Allocator.TempJob);
        islands[0] = new Island { Center = new Vector2(256f, 256f), Radius = 180f };
        return islands;
    }

    [Test]
    public void AllHeightsAreInUnitRangeAndFinite()
    {
        var islands = OneCentredIsland();
        var heights = Run(islands);
        try
        {
            for (int i = 0; i < heights.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(heights[i]), $"NaN at {i}");
                Assert.IsFalse(float.IsInfinity(heights[i]), $"Inf at {i}");
                Assert.GreaterOrEqual(heights[i], 0f);
                Assert.LessOrEqual(heights[i], 1f);
            }
        }
        finally { heights.Dispose(); islands.Dispose(); }
    }

    [Test]
    public void WithNoIslandsEverythingSitsOnTheOceanFloor()
    {
        var islands = new NativeArray<Island>(0, Allocator.TempJob);
        var heights = Run(islands);
        try
        {
            for (int i = 0; i < heights.Length; i++)
                Assert.AreEqual(0.10f, heights[i], 1e-5f, $"index {i}");
        }
        finally { heights.Dispose(); islands.Dispose(); }
    }

    [Test]
    public void IslandCentreRisesAboveTheOceanFloor()
    {
        var islands = OneCentredIsland();
        var heights = Run(islands);
        try
        {
            int mid = (Res / 2) * Res + (Res / 2);
            Assert.Greater(heights[mid], 0.10f + 0.05f);
        }
        finally { heights.Dispose(); islands.Dispose(); }
    }

    [Test]
    public void MapCornerFarFromAnyIslandStaysAtOceanFloor()
    {
        var islands = OneCentredIsland();
        var heights = Run(islands);
        try
        {
            Assert.AreEqual(0.10f, heights[0], 1e-4f);
        }
        finally { heights.Dispose(); islands.Dispose(); }
    }

    [Test]
    public void SameSeedProducesIdenticalField()
    {
        var islands = OneCentredIsland();
        var a = Run(islands);
        var b = Run(islands);
        try
        {
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], $"index {i}");
        }
        finally { a.Dispose(); b.Dispose(); islands.Dispose(); }
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "HeightFieldJobTests"`. Expected: compile error — `HeightFieldJob` does not exist.

- [ ] **Step 3: Implement `HeightFieldJob.cs`**

```csharp
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Fills a row-major heightmap in world space. Because every sample is computed from
    /// world coordinates against a single shared field, there are no per-cell seams.
    /// </summary>
    public struct HeightFieldJob : IJobParallelFor
    {
        public int Resolution;
        public float MapSize;
        public uint Seed;

        public float OceanFloor01;
        public int BaseOctaves;
        public float BaseFrequency;
        public int RidgeOctaves;
        public float RidgeFrequency;
        public float WarpAmplitude;
        public float WarpFrequency;
        public float CoastWarpAmplitude;
        public float CoastWarpFrequency;
        public float IslandBlend;
        public float FalloffExponent;
        public float MountainThreshold;

        [ReadOnly] public NativeArray<Island> Islands;
        [WriteOnly] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            int y = index / Resolution;
            int x = index - y * Resolution;

            float step = MapSize / (Resolution - 1);
            var p = new Vector2(x * step, y * step);

            // Continent: smooth union of warped island falloffs.
            float coastWarp = CoastWarpAmplitude *
                Noise.Fbm(p.x, p.y, Seed ^ 0x1B873593u, 3, CoastWarpFrequency);

            float continent = 0f;
            for (int i = 0; i < Islands.Length; i++)
            {
                float d = Vector2.Distance(p, Islands[i].Center);
                float f = FieldMath.IslandFalloff(d, Islands[i].Radius, coastWarp, FalloffExponent);
                continent = i == 0 ? f : FieldMath.SmoothMax(continent, f, IslandBlend);
            }
            continent = Mathf.Clamp01(continent);

            if (continent <= 0f)
            {
                Heights[index] = Mathf.Clamp01(OceanFloor01);
                return;
            }

            // Surface detail: rolling fBm low down, ridged spines high up.
            Vector2 w = Noise.Warp(p, Seed, WarpAmplitude, WarpFrequency, 3);
            float basis = Noise.Fbm01(w.x, w.y, Seed ^ 0xCC9E2D51u, BaseOctaves, BaseFrequency);
            float ridge = Noise.Ridged(w.x, w.y, Seed ^ 0x27220A95u, RidgeOctaves, RidgeFrequency);

            float mountain = MountainThreshold >= 1f
                ? 0f
                : Mathf.Clamp01((continent - MountainThreshold) / (1f - MountainThreshold));

            float land = continent * Mathf.Lerp(basis, ridge, mountain);

            Heights[index] = Mathf.Clamp01(Mathf.Lerp(OceanFloor01, 1f, land));
        }
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run with `-testFilter "HeightFieldJobTests"`. Expected: 5 tests PASS.

- [ ] **Step 5: Commit**

```bash
git add Assets/Scripts/Generation/HeightFieldJob.cs Assets/Tests/EditMode/HeightFieldJobTests.cs
git commit -m "feat: world-space height field job with smooth-unioned island falloffs"
```

---

## Task 6: Droplet erosion

**Files:**
- Create: `Assets/Scripts/Generation/ErosionBrush.cs`, `Assets/Scripts/Generation/ErosionJob.cs`
- Test: `Assets/Tests/EditMode/ErosionJobTests.cs`

**Interfaces:**
- Consumes: `Rng`, `Noise`
- Produces:
  - `static class ErosionBrush` with `void Build(int radius, Allocator allocator, out NativeArray<int> offsetX, out NativeArray<int> offsetY, out NativeArray<float> weight)` — weights sum to 1
  - `struct ErosionJob : IJobParallelFor` with `Resolution`, `Seed`, `MaxSteps`, `Inertia`, `CapacityFactor`, `MinCapacity`, `ErodeRate`, `DepositRate`, `EvaporateRate`, `Gravity`, brush arrays, and `[NativeDisableParallelForRestriction] NativeArray<float> Heights`. Call `.Run(n)` for deterministic single-threaded erosion, `.Schedule(n, 64).Complete()` for parallel.

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/ErosionJobTests.cs`:

```csharp
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using IslandGen.Generation;

public class ErosionJobTests
{
    const int Res = 65;

    // A cone: high in the middle, sloping to zero. Guarantees droplets have somewhere to run.
    static NativeArray<float> Cone()
    {
        var h = new NativeArray<float>(Res * Res, Allocator.TempJob);
        var mid = new Vector2((Res - 1) * 0.5f, (Res - 1) * 0.5f);
        for (int y = 0; y < Res; y++)
            for (int x = 0; x < Res; x++)
                h[y * Res + x] = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(x, y), mid) / (Res * 0.5f));
        return h;
    }

    static float Sum(NativeArray<float> a)
    {
        float s = 0f;
        for (int i = 0; i < a.Length; i++) s += a[i];
        return s;
    }

    static ErosionJob MakeJob(NativeArray<float> heights, uint seed,
                              NativeArray<int> bx, NativeArray<int> by, NativeArray<float> bw)
    {
        return new ErosionJob
        {
            Resolution = Res,
            Seed = seed,
            MaxSteps = 32,
            Inertia = 0.05f,
            CapacityFactor = 4f,
            MinCapacity = 0.01f,
            ErodeRate = 0.3f,
            DepositRate = 0.3f,
            EvaporateRate = 0.02f,
            Gravity = 4f,
            BrushOffsetX = bx,
            BrushOffsetY = by,
            BrushWeight = bw,
            Heights = heights
        };
    }

    [Test]
    public void BrushWeightsSumToOne()
    {
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            Assert.Greater(bw.Length, 0);
            Assert.AreEqual(1f, Sum(bw), 1e-4f);
            Assert.AreEqual(bx.Length, bw.Length);
            Assert.AreEqual(by.Length, bw.Length);
        }
        finally { bx.Dispose(); by.Dispose(); bw.Dispose(); }
    }

    [Test]
    public void ErosionProducesNoNaNAndStaysInRange()
    {
        var h = Cone();
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            MakeJob(h, 7u, bx, by, bw).Run(20000);
            for (int i = 0; i < h.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(h[i]), $"NaN at {i}");
                Assert.IsFalse(float.IsInfinity(h[i]), $"Inf at {i}");
                Assert.GreaterOrEqual(h[i], 0f);
                Assert.LessOrEqual(h[i], 1f);
            }
        }
        finally { h.Dispose(); bx.Dispose(); by.Dispose(); bw.Dispose(); }
    }

    [Test]
    public void ErosionActuallyChangesTheTerrain()
    {
        var before = Cone();
        var after = Cone();
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            MakeJob(after, 7u, bx, by, bw).Run(20000);
            float diff = 0f;
            for (int i = 0; i < after.Length; i++) diff += Mathf.Abs(after[i] - before[i]);
            Assert.Greater(diff, 0.01f, "erosion did nothing");
        }
        finally { before.Dispose(); after.Dispose(); bx.Dispose(); by.Dispose(); bw.Dispose(); }
    }

    [Test]
    public void ErosionRoughlyConservesTotalMass()
    {
        var h = Cone();
        float before = Sum(h);
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            MakeJob(h, 7u, bx, by, bw).Run(20000);
            float after = Sum(h);
            Assert.AreEqual(before, after, before * 0.02f,
                "sediment should be moved, not created or destroyed");
        }
        finally { h.Dispose(); bx.Dispose(); by.Dispose(); bw.Dispose(); }
    }

    [Test]
    public void DeterministicRunIsReproducible()
    {
        var a = Cone();
        var b = Cone();
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            MakeJob(a, 555u, bx, by, bw).Run(5000);
            MakeJob(b, 555u, bx, by, bw).Run(5000);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], $"index {i}");
        }
        finally { a.Dispose(); b.Dispose(); bx.Dispose(); by.Dispose(); bw.Dispose(); }
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "ErosionJobTests"`. Expected: compile error — `ErosionBrush`/`ErosionJob` do not exist.

- [ ] **Step 3: Implement `ErosionBrush.cs`**

```csharp
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Precomputed disc of sample offsets and normalized weights. Spreading erosion over a
    /// brush instead of a single texel is what stops droplets carving single-pixel scratches.
    /// </summary>
    public static class ErosionBrush
    {
        public static void Build(int radius, Allocator allocator,
                                 out NativeArray<int> offsetX,
                                 out NativeArray<int> offsetY,
                                 out NativeArray<float> weight)
        {
            int r = Mathf.Max(1, radius);
            var xs = new List<int>();
            var ys = new List<int>();
            var ws = new List<float>();
            float total = 0f;

            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > r) continue;
                    float w = 1f - d / r;
                    xs.Add(dx); ys.Add(dy); ws.Add(w);
                    total += w;
                }
            }

            offsetX = new NativeArray<int>(xs.Count, allocator);
            offsetY = new NativeArray<int>(ys.Count, allocator);
            weight = new NativeArray<float>(ws.Count, allocator);

            for (int i = 0; i < ws.Count; i++)
            {
                offsetX[i] = xs[i];
                offsetY[i] = ys[i];
                weight[i] = ws[i] / total;
            }
        }
    }
}
```

- [ ] **Step 4: Implement `ErosionJob.cs`**

```csharp
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Droplet hydraulic erosion. One Execute call is one droplet's whole life.
    /// Run(n) executes sequentially and is reproducible; Schedule(n, 64) is parallel and
    /// lets concurrent droplets race on overlapping brush footprints — faster, not reproducible.
    /// </summary>
    public struct ErosionJob : IJobParallelFor
    {
        public int Resolution;
        public uint Seed;
        public int MaxSteps;
        public float Inertia;
        public float CapacityFactor;
        public float MinCapacity;
        public float ErodeRate;
        public float DepositRate;
        public float EvaporateRate;
        public float Gravity;

        [ReadOnly] public NativeArray<int> BrushOffsetX;
        [ReadOnly] public NativeArray<int> BrushOffsetY;
        [ReadOnly] public NativeArray<float> BrushWeight;

        [NativeDisableParallelForRestriction] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            var rng = new Rng(Noise.Hash((uint)index ^ Seed));

            float posX = rng.Range(2f, Resolution - 3f);
            float posY = rng.Range(2f, Resolution - 3f);
            float dirX = 0f, dirY = 0f;
            float speed = 1f, water = 1f, sediment = 0f;

            for (int step = 0; step < MaxSteps; step++)
            {
                float height = SampleWithGradient(posX, posY, out float gradX, out float gradY);

                dirX = dirX * Inertia - gradX * (1f - Inertia);
                dirY = dirY * Inertia - gradY * (1f - Inertia);

                float len = Mathf.Sqrt(dirX * dirX + dirY * dirY);
                if (len < 1e-6f) break;
                dirX /= len;
                dirY /= len;

                float nextX = posX + dirX;
                float nextY = posY + dirY;
                if (nextX < 2f || nextX > Resolution - 3f || nextY < 2f || nextY > Resolution - 3f)
                    break;

                float nextHeight = SampleWithGradient(nextX, nextY, out _, out _);
                float deltaHeight = nextHeight - height;

                float capacity = Mathf.Max(-deltaHeight * speed * water * CapacityFactor, MinCapacity);

                if (deltaHeight > 0f || sediment > capacity)
                {
                    // Uphill: fill the pit, capped at what we carry. Otherwise shed the excess.
                    float amount = deltaHeight > 0f
                        ? Mathf.Min(deltaHeight, sediment)
                        : (sediment - capacity) * DepositRate;
                    sediment -= amount;
                    ApplyBrush(posX, posY, amount);
                }
                else
                {
                    // Downhill and under capacity: pick material up. Never take more than the
                    // height difference, or the droplet digs a pit it cannot climb out of.
                    float amount = Mathf.Min((capacity - sediment) * ErodeRate, -deltaHeight);
                    sediment += amount;
                    ApplyBrush(posX, posY, -amount);
                }

                speed = Mathf.Sqrt(Mathf.Max(0f, speed * speed - deltaHeight * Gravity));
                water *= 1f - EvaporateRate;
                posX = nextX;
                posY = nextY;

                if (water < 1e-4f) break;
            }

            // Drop whatever is still in flight so total mass is conserved.
            if (sediment > 0f) ApplyBrush(posX, posY, sediment);
        }

        /// <summary>Bilinear height plus the gradient of the containing cell.</summary>
        float SampleWithGradient(float x, float y, out float gradX, out float gradY)
        {
            int x0 = (int)x;
            int y0 = (int)y;
            float fx = x - x0;
            float fy = y - y0;

            float h00 = Heights[y0 * Resolution + x0];
            float h10 = Heights[y0 * Resolution + x0 + 1];
            float h01 = Heights[(y0 + 1) * Resolution + x0];
            float h11 = Heights[(y0 + 1) * Resolution + x0 + 1];

            gradX = (h10 - h00) * (1f - fy) + (h11 - h01) * fy;
            gradY = (h01 - h00) * (1f - fx) + (h11 - h10) * fx;

            return h00 * (1f - fx) * (1f - fy) + h10 * fx * (1f - fy)
                 + h01 * (1f - fx) * fy        + h11 * fx * fy;
        }

        /// <summary>Positive amount deposits, negative erodes. Spread over the brush.</summary>
        void ApplyBrush(float x, float y, float amount)
        {
            if (amount == 0f) return;
            int cx = (int)x;
            int cy = (int)y;

            for (int i = 0; i < BrushWeight.Length; i++)
            {
                int px = cx + BrushOffsetX[i];
                int py = cy + BrushOffsetY[i];
                if (px < 0 || px >= Resolution || py < 0 || py >= Resolution) continue;

                int idx = py * Resolution + px;
                Heights[idx] = Mathf.Clamp01(Heights[idx] + amount * BrushWeight[i]);
            }
        }
    }
}
```

Sign convention to keep straight: `ApplyBrush` takes a **positive** amount to deposit and a
**negative** amount to erode. The deposit branch passes `+amount` and subtracts from
`sediment`; the erode branch passes `-amount` and adds to `sediment`.

- [ ] **Step 5: Run tests to verify they pass**

Run with `-testFilter "ErosionJobTests"`. Expected: 5 tests PASS.

If `ErosionRoughlyConservesTotalMass` fails, the cause is `Mathf.Clamp01` in `ApplyBrush`
discarding material at the 0 and 1 rails. Widen the tolerance only after confirming the sum
drift is clamp-driven and not a sign error in the erode branch.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Generation/ErosionBrush.cs Assets/Scripts/Generation/ErosionJob.cs Assets/Tests/EditMode/ErosionJobTests.cs
git commit -m "feat: droplet hydraulic erosion with brush spreading"
```

---

## Task 7: Climate and envelopes

**Files:**
- Create: `Assets/Scripts/Generation/Climate.cs`, `Assets/Scripts/Generation/Envelope.cs`
- Test: `Assets/Tests/EditMode/ClimateTests.cs`

**Interfaces:**
- Consumes: `Noise`, `FieldMath`
- Produces:
  - `static class Climate` with `float Temperature(float wx, float wy, float height01, uint seed, float frequency, float altitudeLapse)` and `float Moisture(float wx, float wy, uint seed, float frequency)`, both 0..1
  - `[System.Serializable] struct Envelope { public float Min, Max, Feather; public float Evaluate(float v); }` — blittable, inspector-editable

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/ClimateTests.cs`:

```csharp
using NUnit.Framework;
using IslandGen.Generation;

public class ClimateTests
{
    [Test]
    public void TemperatureAndMoistureStayInUnitRange()
    {
        for (int i = 0; i < 5000; i++)
        {
            float x = i * 1.7f, y = i * 2.3f;
            float h = (i % 100) / 100f;
            float t = Climate.Temperature(x, y, h, 5u, 0.001f, 0.8f);
            float m = Climate.Moisture(x, y, 5u, 0.001f);
            Assert.GreaterOrEqual(t, 0f); Assert.LessOrEqual(t, 1f);
            Assert.GreaterOrEqual(m, 0f); Assert.LessOrEqual(m, 1f);
        }
    }

    [Test]
    public void TemperatureFallsWithAltitude()
    {
        float low = Climate.Temperature(500f, 500f, 0.1f, 5u, 0.001f, 0.8f);
        float high = Climate.Temperature(500f, 500f, 0.9f, 5u, 0.001f, 0.8f);
        Assert.Less(high, low);
    }

    [Test]
    public void MoistureIgnoresAltitudeButVariesInSpace()
    {
        float a = Climate.Moisture(100f, 100f, 5u, 0.001f);
        float b = Climate.Moisture(100f, 100f, 5u, 0.001f);
        Assert.AreEqual(a, b);
        Assert.AreNotEqual(a, Climate.Moisture(4000f, 4000f, 5u, 0.001f));
    }

    [Test]
    public void EnvelopeIsOneInsideAndZeroWellOutside()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0.1f };
        Assert.AreEqual(1f, e.Evaluate(0.5f), 1e-5f);
        Assert.AreEqual(0f, e.Evaluate(0.2f), 1e-5f);
        Assert.AreEqual(0f, e.Evaluate(0.8f), 1e-5f);
    }

    [Test]
    public void EnvelopeFeathersAtTheEdges()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0.1f };
        float edge = e.Evaluate(0.35f);
        Assert.Greater(edge, 0f);
        Assert.Less(edge, 1f);
    }

    [Test]
    public void EnvelopeWithZeroFeatherIsAHardGate()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0f };
        Assert.AreEqual(1f, e.Evaluate(0.5f), 1e-6f);
        Assert.AreEqual(0f, e.Evaluate(0.39f), 1e-6f);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "ClimateTests"`. Expected: compile error — `Climate`/`Envelope` do not exist.

- [ ] **Step 3: Implement `Envelope.cs`**

```csharp
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// A feathered range. Returns 1 inside [Min,Max], smoothstepping to 0 across Feather
    /// on both sides. Hard gate when Feather is 0. Blittable, so jobs can hold it.
    /// </summary>
    [System.Serializable]
    public struct Envelope
    {
        public float Min;
        public float Max;
        public float Feather;

        public float Evaluate(float v)
        {
            if (Feather <= 0f) return (v >= Min && v <= Max) ? 1f : 0f;

            float lower = Mathf.Clamp01((v - (Min - Feather)) / Feather);
            float upper = Mathf.Clamp01(((Max + Feather) - v) / Feather);
            float t = Mathf.Min(lower, upper);
            return t * t * (3f - 2f * t);
        }
    }
}
```

- [ ] **Step 4: Implement `Climate.cs`**

```csharp
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Low-frequency climate fields. Static rather than a job: SplatJob is the only consumer,
    /// so materialising two full-resolution buffers would be wasted allocation.
    /// </summary>
    public static class Climate
    {
        public static float Temperature(float wx, float wy, float height01, uint seed,
                                        float frequency, float altitudeLapse)
        {
            float baseTemp = Noise.Fbm01(wx, wy, seed ^ 0xC2B2AE35u, 3, frequency);
            return Mathf.Clamp01(baseTemp - altitudeLapse * height01);
        }

        public static float Moisture(float wx, float wy, uint seed, float frequency)
        {
            return Mathf.Clamp01(Noise.Fbm01(wx, wy, seed ^ 0x27D4EB2Fu, 3, frequency));
        }
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run with `-testFilter "ClimateTests"`. Expected: 6 tests PASS.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Generation/Climate.cs Assets/Scripts/Generation/Envelope.cs Assets/Tests/EditMode/ClimateTests.cs
git commit -m "feat: climate fields and feathered envelope weighting"
```

---

## Task 8: Biome rewrite, layer library, and splat job

**Files:**
- Create: `Assets/Scripts/Generation/BiomeData.cs`, `Assets/Scripts/Generation/TerrainLayerLibrary.cs`, `Assets/Scripts/Generation/SplatJob.cs`
- Modify: `Assets/Scripts/Biome.cs` (full rewrite), `Assets/Scripts/Enums.cs`
- Test: `Assets/Tests/EditMode/SplatJobTests.cs`

**Interfaces:**
- Consumes: `Envelope`, `Climate`, `FieldMath`, `Noise`
- Produces:
  - `struct BiomeData { public Envelope Temperature, Moisture, Height, Slope; public int LayerLow, LayerMid, LayerHigh; }`
  - `class TerrainLayerLibrary` with `int MaxLayers` (default 12), `int Add(Texture2D texture)` returning a deduped layer index (−1 when full or null), `TerrainLayer[] Build()`
  - `struct SplatJob : IJobParallelFor` — see field list in implementation. Writes `NativeArray<float> Weights` of length `AlphaResolution * AlphaResolution * LayerCount`, index `(y * AlphaResolution + x) * LayerCount + layer`, each texel's weights summing to 1
  - `Biome` MonoBehaviour with `BiomeName`, `Temperature`, `Moisture`, `Height`, `Slope` envelopes, `List<Texture2D> TerrainTextures`, and `BiomeData ToData(TerrainLayerLibrary library)`

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/SplatJobTests.cs`:

```csharp
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using IslandGen.Generation;

public class SplatJobTests
{
    const int HeightRes = 65;
    const int AlphaRes = 32;

    static NativeArray<float> Ramp()
    {
        var h = new NativeArray<float>(HeightRes * HeightRes, Allocator.TempJob);
        for (int y = 0; y < HeightRes; y++)
            for (int x = 0; x < HeightRes; x++)
                h[y * HeightRes + x] = (float)x / (HeightRes - 1);   // 0..1 west to east
        return h;
    }

    static NativeArray<BiomeData> TwoBiomes()
    {
        var b = new NativeArray<BiomeData>(2, Allocator.TempJob);
        var wide = new Envelope { Min = 0f, Max = 1f, Feather = 0.1f };
        b[0] = new BiomeData
        {
            Temperature = wide, Moisture = wide, Height = wide, Slope = wide,
            LayerLow = 0, LayerMid = 1, LayerHigh = 2
        };
        b[1] = new BiomeData
        {
            Temperature = wide, Moisture = wide, Height = wide, Slope = wide,
            LayerLow = 3, LayerMid = 4, LayerHigh = 5
        };
        return b;
    }

    static SplatJob MakeJob(NativeArray<float> heights, NativeArray<BiomeData> biomes,
                            NativeArray<float> weights, int layerCount)
    {
        return new SplatJob
        {
            HeightResolution = HeightRes,
            AlphaResolution = AlphaRes,
            LayerCount = layerCount,
            MapSize = 512f,
            HeightScale = 125f,
            Seed = 31u,
            ClimateFrequency = 0.001f,
            AltitudeLapse = 0.8f,
            BandLowMid = 0.35f,
            BandMidHigh = 0.6f,
            BandFeather = 0.08f,
            RockSlopeMin = 0.5f,
            RockSlopeMax = 0.8f,
            WeightJitter = 0.05f,
            Biomes = biomes,
            Heights = heights,
            Weights = weights
        };
    }

    [Test]
    public void EveryTexelWeightSetSumsToOne()
    {
        const int layers = 6;
        var heights = Ramp();
        var biomes = TwoBiomes();
        var weights = new NativeArray<float>(AlphaRes * AlphaRes * layers, Allocator.TempJob);
        try
        {
            MakeJob(heights, biomes, weights, layers).Schedule(AlphaRes * AlphaRes, 16).Complete();

            for (int t = 0; t < AlphaRes * AlphaRes; t++)
            {
                float sum = 0f;
                for (int l = 0; l < layers; l++)
                {
                    float w = weights[t * layers + l];
                    Assert.GreaterOrEqual(w, 0f, $"negative weight at texel {t} layer {l}");
                    Assert.IsFalse(float.IsNaN(w), $"NaN at texel {t} layer {l}");
                    sum += w;
                }
                Assert.AreEqual(1f, sum, 1e-4f, $"texel {t} does not sum to 1");
            }
        }
        finally { heights.Dispose(); biomes.Dispose(); weights.Dispose(); }
    }

    [Test]
    public void LowGroundAndHighGroundUseDifferentLayers()
    {
        const int layers = 6;
        var heights = Ramp();
        var biomes = TwoBiomes();
        var weights = new NativeArray<float>(AlphaRes * AlphaRes * layers, Allocator.TempJob);
        try
        {
            MakeJob(heights, biomes, weights, layers).Schedule(AlphaRes * AlphaRes, 16).Complete();

            int row = AlphaRes / 2;
            int westTexel = row * AlphaRes + 1;                 // height ~0
            int eastTexel = row * AlphaRes + (AlphaRes - 2);    // height ~1

            float westLow = weights[westTexel * layers + 0] + weights[westTexel * layers + 3];
            float eastHigh = weights[eastTexel * layers + 2] + weights[eastTexel * layers + 5];

            Assert.Greater(westLow, 0.5f, "low ground should be dominated by low-band layers");
            Assert.Greater(eastHigh, 0.5f, "high ground should be dominated by high-band layers");
        }
        finally { heights.Dispose(); biomes.Dispose(); weights.Dispose(); }
    }

    [Test]
    public void LayerLibraryDedupesIdenticalTexturesAndRespectsCap()
    {
        var library = new TerrainLayerLibrary { MaxLayers = 3 };
        var a = new Texture2D(2, 2);
        var b = new Texture2D(2, 2);
        var c = new Texture2D(2, 2);
        var d = new Texture2D(2, 2);
        try
        {
            Assert.AreEqual(0, library.Add(a));
            Assert.AreEqual(0, library.Add(a), "same texture must reuse its layer");
            Assert.AreEqual(1, library.Add(b));
            Assert.AreEqual(2, library.Add(c));
            Assert.AreEqual(-1, library.Add(d), "cap exceeded must return -1");
            Assert.AreEqual(3, library.Build().Length);
            Assert.AreEqual(-1, library.Add(null), "null texture must return -1");
        }
        finally
        {
            Object.DestroyImmediate(a); Object.DestroyImmediate(b);
            Object.DestroyImmediate(c); Object.DestroyImmediate(d);
        }
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "SplatJobTests"`. Expected: compile error — `BiomeData`/`SplatJob`/`TerrainLayerLibrary` do not exist.

- [ ] **Step 3: Implement `BiomeData.cs`**

```csharp
namespace IslandGen.Generation
{
    /// <summary>Blittable projection of a Biome component, safe to pass into jobs.</summary>
    public struct BiomeData
    {
        public Envelope Temperature;
        public Envelope Moisture;
        public Envelope Height;
        public Envelope Slope;

        public int LayerLow;
        public int LayerMid;
        public int LayerHigh;
    }
}
```

- [ ] **Step 4: Implement `TerrainLayerLibrary.cs`**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Maps Texture2D references to deduped TerrainLayer indices. The built-in terrain
    /// shader renders four layers per pass, so the total is capped.
    /// </summary>
    public class TerrainLayerLibrary
    {
        public int MaxLayers = 12;

        readonly List<Texture2D> _textures = new List<Texture2D>();

        public int Count { get { return _textures.Count; } }

        /// <summary>Returns the layer index for this texture, or -1 if null or over cap.</summary>
        public int Add(Texture2D texture)
        {
            if (texture == null) return -1;

            int existing = _textures.IndexOf(texture);
            if (existing >= 0) return existing;

            if (_textures.Count >= MaxLayers)
            {
                Debug.LogWarning(
                    $"TerrainLayerLibrary: layer cap {MaxLayers} reached, ignoring '{texture.name}'. " +
                    "Reduce distinct biome textures or raise MaxLayers.");
                return -1;
            }

            _textures.Add(texture);
            return _textures.Count - 1;
        }

        public TerrainLayer[] Build()
        {
            var layers = new TerrainLayer[_textures.Count];
            for (int i = 0; i < _textures.Count; i++)
            {
                layers[i] = new TerrainLayer
                {
                    diffuseTexture = _textures[i],
                    tileSize = new Vector2(8f, 8f),
                    tileOffset = Vector2.zero
                };
            }
            return layers;
        }
    }
}
```

- [ ] **Step 5: Implement `SplatJob.cs`**

```csharp
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Blended splatmap. Biome weight comes from climate/height/slope envelopes; within a
    /// biome, height picks low/mid/high band and slope pushes cliffs toward the high (rock)
    /// texture. Replaces the old three hard height bands.
    /// </summary>
    public struct SplatJob : IJobParallelFor
    {
        public int HeightResolution;
        public int AlphaResolution;
        public int LayerCount;
        public float MapSize;
        public float HeightScale;
        public uint Seed;

        public float ClimateFrequency;
        public float AltitudeLapse;
        public float BandLowMid;
        public float BandMidHigh;
        public float BandFeather;
        public float RockSlopeMin;
        public float RockSlopeMax;
        public float WeightJitter;

        [ReadOnly] public NativeArray<BiomeData> Biomes;
        [ReadOnly] public NativeArray<float> Heights;
        [NativeDisableParallelForRestriction] public NativeArray<float> Weights;

        public void Execute(int texel)
        {
            int ty = texel / AlphaResolution;
            int tx = texel - ty * AlphaResolution;

            // Map alphamap texel to heightmap sample.
            float u = AlphaResolution > 1 ? (float)tx / (AlphaResolution - 1) : 0f;
            float v = AlphaResolution > 1 ? (float)ty / (AlphaResolution - 1) : 0f;
            int hx = Mathf.Clamp(Mathf.RoundToInt(u * (HeightResolution - 1)), 0, HeightResolution - 1);
            int hy = Mathf.Clamp(Mathf.RoundToInt(v * (HeightResolution - 1)), 0, HeightResolution - 1);

            float height01 = Heights[hy * HeightResolution + hx];
            float slope01 = Slope(hx, hy);

            float wx = u * MapSize;
            float wy = v * MapSize;
            float temperature = Climate.Temperature(wx, wy, height01, Seed, ClimateFrequency, AltitudeLapse);
            float moisture = Climate.Moisture(wx, wy, Seed, ClimateFrequency);

            int baseIndex = texel * LayerCount;
            for (int l = 0; l < LayerCount; l++) Weights[baseIndex + l] = 0f;

            // Band split within a biome, then slope override toward rock.
            float high = FieldMath.Smoothstep(BandMidHigh - BandFeather, BandMidHigh + BandFeather, height01);
            float low = 1f - FieldMath.Smoothstep(BandLowMid - BandFeather, BandLowMid + BandFeather, height01);
            float mid = Mathf.Max(0f, 1f - low - high);

            float rock = FieldMath.Smoothstep(RockSlopeMin, RockSlopeMax, slope01);
            low *= 1f - rock;
            mid *= 1f - rock;
            high = high * (1f - rock) + rock;

            float bandTotal = low + mid + high;
            if (bandTotal <= 1e-6f) { low = 1f; bandTotal = 1f; }
            low /= bandTotal; mid /= bandTotal; high /= bandTotal;

            float jitter = WeightJitter *
                Noise.Fbm(wx, wy, Seed ^ 0x9E3779B1u, 2, 0.02f);

            float total = 0f;
            for (int b = 0; b < Biomes.Length; b++)
            {
                BiomeData biome = Biomes[b];
                float weight = biome.Temperature.Evaluate(temperature)
                             * biome.Moisture.Evaluate(moisture)
                             * biome.Height.Evaluate(height01)
                             * biome.Slope.Evaluate(slope01);

                weight = Mathf.Max(0f, weight * (1f + jitter));
                if (weight <= 0f) continue;

                Accumulate(baseIndex, biome.LayerLow, weight * low);
                Accumulate(baseIndex, biome.LayerMid, weight * mid);
                Accumulate(baseIndex, biome.LayerHigh, weight * high);
                total += weight;
            }

            // Normalize; if no biome claimed this texel, put everything on layer 0.
            if (total <= 1e-6f)
            {
                Weights[baseIndex] = 1f;
                return;
            }

            float sum = 0f;
            for (int l = 0; l < LayerCount; l++) sum += Weights[baseIndex + l];
            if (sum <= 1e-6f) { Weights[baseIndex] = 1f; return; }
            for (int l = 0; l < LayerCount; l++) Weights[baseIndex + l] /= sum;
        }

        void Accumulate(int baseIndex, int layer, float amount)
        {
            if (layer < 0 || layer >= LayerCount || amount <= 0f) return;
            Weights[baseIndex + layer] += amount;
        }

        /// <summary>Normalized 0..1 steepness from the height gradient in world units.</summary>
        float Slope(int hx, int hy)
        {
            int xm = Mathf.Max(hx - 1, 0);
            int xp = Mathf.Min(hx + 1, HeightResolution - 1);
            int ym = Mathf.Max(hy - 1, 0);
            int yp = Mathf.Min(hy + 1, HeightResolution - 1);

            float spacing = MapSize / (HeightResolution - 1);
            float dx = (Heights[hy * HeightResolution + xp] - Heights[hy * HeightResolution + xm])
                       * HeightScale / ((xp - xm) * spacing);
            float dy = (Heights[yp * HeightResolution + hx] - Heights[ym * HeightResolution + hx])
                       * HeightScale / ((yp - ym) * spacing);

            float gradient = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(gradient);   // gradient 1.0 == 45 degrees
        }
    }
}
```

- [ ] **Step 6: Rewrite `Biome.cs`**

```csharp
using System.Collections.Generic;
using UnityEngine;
using IslandGen.Generation;

/// <summary>
/// A biome no longer owns terrain shape. It declares where in climate/height/slope space it
/// applies, and which three textures to use for its low, mid and high bands.
/// </summary>
public class Biome : MonoBehaviour
{
    /// <summary>Debug label only.</summary>
    public string BiomeName;

    [Header("Where this biome applies (all values 0..1)")]
    public Envelope Temperature = new Envelope { Min = 0f, Max = 1f, Feather = 0.15f };
    public Envelope Moisture = new Envelope { Min = 0f, Max = 1f, Feather = 0.15f };
    public Envelope Height = new Envelope { Min = 0f, Max = 1f, Feather = 0.10f };
    public Envelope Slope = new Envelope { Min = 0f, Max = 1f, Feather = 0.10f };

    /// <summary>Low, mid and high band textures, in that order. Exactly three expected.</summary>
    public List<Texture2D> TerrainTextures = new List<Texture2D>();

    /// <summary>Registers this biome's textures and returns its blittable job record.</summary>
    public BiomeData ToData(TerrainLayerLibrary library)
    {
        int low = TerrainTextures.Count > 0 ? library.Add(TerrainTextures[0]) : -1;
        int mid = TerrainTextures.Count > 1 ? library.Add(TerrainTextures[1]) : low;
        int high = TerrainTextures.Count > 2 ? library.Add(TerrainTextures[2]) : mid;

        if (low < 0)
        {
            Debug.LogWarning($"Biome '{name}' has no usable textures; it will not be painted.");
        }

        return new BiomeData
        {
            Temperature = Temperature,
            Moisture = Moisture,
            Height = Height,
            Slope = Slope,
            LayerLow = low,
            LayerMid = mid,
            LayerHigh = high
        };
    }
}
```

- [ ] **Step 7: Strip `MaskType` from `Enums.cs`**

Masks no longer exist. Replace the whole file with:

```csharp
public static class Enums
{
}
```

If nothing else ever lands in it, delete `Assets/Scripts/Enums.cs` and its `.meta` instead —
but only after Task 10 confirms no remaining reference to `Enums`.

- [ ] **Step 8: Run tests to verify they pass**

Run with `-testFilter "SplatJobTests"`. Expected: 3 tests PASS.
Then run the whole suite — Tasks 2-7 must still pass.

- [ ] **Step 9: Commit**

```bash
git add Assets/Scripts/Generation Assets/Scripts/Biome.cs Assets/Scripts/Enums.cs Assets/Tests/EditMode/SplatJobTests.cs
git commit -m "feat: climate-driven blended splatmap, biomes demoted to texturing"
```

---

## Task 9: Terrain builder

**Files:**
- Create: `Assets/Scripts/Generation/TerrainBuilder.cs`
- Delete: `Assets/Scripts/UnityTerrainGenerator.cs` and `Assets/Scripts/UnityTerrainGenerator.cs.meta`
- Test: `Assets/Tests/EditMode/TerrainBuilderTests.cs`

**Interfaces:**
- Consumes: nothing from earlier tasks except `TerrainLayer[]`
- Produces: `TerrainBuilder` MonoBehaviour with `Material MaterialTemplate`, and
  `Terrain Build(NativeArray<float> heights, int heightResolution, NativeArray<float> weights, int alphaResolution, TerrainLayer[] layers, float mapSize, float heightScale)`

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/TerrainBuilderTests.cs`:

```csharp
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using IslandGen.Generation;

public class TerrainBuilderTests
{
    const int HeightRes = 33;
    const int AlphaRes = 16;
    const int Layers = 2;

    GameObject _host;
    Terrain _terrain;

    [TearDown]
    public void TearDown()
    {
        if (_terrain != null) Object.DestroyImmediate(_terrain.gameObject);
        if (_host != null) Object.DestroyImmediate(_host);
    }

    Terrain Build(out NativeArray<float> heights)
    {
        _host = new GameObject("builder");
        var builder = _host.AddComponent<TerrainBuilder>();

        heights = new NativeArray<float>(HeightRes * HeightRes, Allocator.Temp);
        for (int i = 0; i < heights.Length; i++) heights[i] = 0.25f;

        var weights = new NativeArray<float>(AlphaRes * AlphaRes * Layers, Allocator.Temp);
        for (int t = 0; t < AlphaRes * AlphaRes; t++) weights[t * Layers] = 1f;

        var layers = new[]
        {
            new TerrainLayer { diffuseTexture = new Texture2D(2, 2) },
            new TerrainLayer { diffuseTexture = new Texture2D(2, 2) }
        };

        _terrain = builder.Build(heights, HeightRes, weights, AlphaRes, layers, 256f, 125f);
        weights.Dispose();
        return _terrain;
    }

    [Test]
    public void BuildsOneTerrainWithRequestedResolutionAndSize()
    {
        var terrain = Build(out var heights);
        try
        {
            Assert.IsNotNull(terrain);
            Assert.AreEqual(HeightRes, terrain.terrainData.heightmapResolution);
            Assert.AreEqual(AlphaRes, terrain.terrainData.alphamapResolution);
            Assert.AreEqual(new Vector3(256f, 125f, 256f), terrain.terrainData.size);
            Assert.AreEqual(Layers, terrain.terrainData.terrainLayers.Length);
            Assert.IsNotNull(terrain.GetComponent<TerrainCollider>());
        }
        finally { heights.Dispose(); }
    }

    [Test]
    public void HeightsReachTheTerrainData()
    {
        var terrain = Build(out var heights);
        try
        {
            float[,] read = terrain.terrainData.GetHeights(0, 0, HeightRes, HeightRes);
            Assert.AreEqual(0.25f, read[HeightRes / 2, HeightRes / 2], 1e-3f);
        }
        finally { heights.Dispose(); }
    }

    [Test]
    public void ColliderSharesTheSameTerrainData()
    {
        var terrain = Build(out var heights);
        try
        {
            Assert.AreSame(terrain.terrainData, terrain.GetComponent<TerrainCollider>().terrainData);
        }
        finally { heights.Dispose(); }
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "TerrainBuilderTests"`. Expected: compile error — `TerrainBuilder` does not exist.

- [ ] **Step 3: Implement `TerrainBuilder.cs`**

```csharp
using Unity.Collections;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Builds the single Terrain for the whole map. One terrain rather than per-cell chunks
    /// is what makes seams structurally impossible.
    /// </summary>
    public class TerrainBuilder : MonoBehaviour
    {
        [Tooltip("Terrain material. Leave empty to use Nature/Terrain/Standard. " +
                 "Terrain.materialType is a no-op in Unity 6, so this must be set explicitly.")]
        public Material MaterialTemplate;

        Terrain _terrain;

        public Terrain Build(NativeArray<float> heights, int heightResolution,
                             NativeArray<float> weights, int alphaResolution,
                             TerrainLayer[] layers, float mapSize, float heightScale)
        {
            if (_terrain != null) DestroyImmediate(_terrain.gameObject);

            var go = new GameObject("Terrain");
            go.transform.position = Vector3.zero;
            _terrain = go.AddComponent<Terrain>();
            var collider = go.AddComponent<TerrainCollider>();

            var data = new TerrainData
            {
                heightmapResolution = heightResolution
            };
            data.size = new Vector3(mapSize, heightScale, mapSize);
            data.alphamapResolution = alphaResolution;
            data.terrainLayers = layers;

            // SetHeights is indexed [y, x].
            var managedHeights = new float[heightResolution, heightResolution];
            for (int y = 0; y < heightResolution; y++)
                for (int x = 0; x < heightResolution; x++)
                    managedHeights[y, x] = heights[y * heightResolution + x];
            data.SetHeights(0, 0, managedHeights);

            // SetAlphamaps is indexed [y, x, layer].
            int layerCount = layers.Length;
            var managedWeights = new float[alphaResolution, alphaResolution, layerCount];
            for (int y = 0; y < alphaResolution; y++)
                for (int x = 0; x < alphaResolution; x++)
                    for (int l = 0; l < layerCount; l++)
                        managedWeights[y, x, l] = weights[(y * alphaResolution + x) * layerCount + l];
            data.SetAlphamaps(0, 0, managedWeights);

            _terrain.terrainData = data;
            collider.terrainData = data;

            _terrain.materialTemplate = MaterialTemplate != null
                ? MaterialTemplate
                : new Material(Shader.Find("Nature/Terrain/Standard"));

            return _terrain;
        }
    }
}
```

- [ ] **Step 4: Delete the old generator**

```bash
git rm Assets/Scripts/UnityTerrainGenerator.cs Assets/Scripts/UnityTerrainGenerator.cs.meta
```

- [ ] **Step 5: Run tests to verify they pass**

Run with `-testFilter "TerrainBuilderTests"`. Expected: 3 tests PASS.
Deleting `UnityTerrainGenerator` will break `Map.cs`, which still references it — that is
fixed in Task 10. If the suite will not compile, proceed to Task 10 and run tests at its end.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Generation/TerrainBuilder.cs Assets/Tests/EditMode/TerrainBuilderTests.cs
git commit -m "feat: single-terrain builder on TerrainLayer API, drop UnityTerrainGenerator"
```

---

## Task 10: Map orchestrator

**Files:**
- Modify: `Assets/Scripts/Map.cs` (full rewrite)
- Test: `Assets/Tests/EditMode/MapGenerationTests.cs`

**Interfaces:**
- Consumes: everything from Tasks 2-9
- Produces: `Map` MonoBehaviour with `Generate()` and `Vector3 FindSpawnPoint()`; fields per the spec's parameter table

- [ ] **Step 1: Write the failing tests**

`Assets/Tests/EditMode/MapGenerationTests.cs`:

```csharp
using NUnit.Framework;
using UnityEngine;
using IslandGen.Generation;

public class MapGenerationTests
{
    GameObject _root;
    Map _map;

    [SetUp]
    public void SetUp()
    {
        _root = new GameObject("map");
        _map = _root.AddComponent<Map>();
        _map.Builder = _root.AddComponent<TerrainBuilder>();

        // Small map keeps the test fast; the code path is identical at 2048.
        _map.MapSize = 256;
        _map.HeightResolution = 129;
        _map.AlphamapResolution = 32;
        _map.TerrainHeightScale = 125;
        _map.Seed = 4242u;
        _map.IslandCount = 3;
        _map.IslandRadiusMin = 40f;
        _map.IslandRadiusMax = 70f;
        _map.IslandMinSpacing = 60f;
        _map.ErosionDroplets = 2000;
        _map.DeterministicErosion = true;

        var biomeGo = new GameObject("biome");
        biomeGo.transform.SetParent(_root.transform);
        var biome = biomeGo.AddComponent<Biome>();
        biome.BiomeName = "test";
        biome.TerrainTextures.Add(new Texture2D(2, 2));
        biome.TerrainTextures.Add(new Texture2D(2, 2));
        biome.TerrainTextures.Add(new Texture2D(2, 2));
        _map.BiomeList.Add(biome);
    }

    [TearDown]
    public void TearDown()
    {
        var terrain = Object.FindFirstObjectByType<Terrain>();
        if (terrain != null) Object.DestroyImmediate(terrain.gameObject);
        Object.DestroyImmediate(_root);
    }

    [Test]
    public void GenerateProducesOneTerrainWithValidData()
    {
        Terrain terrain = _map.Generate();

        Assert.IsNotNull(terrain);
        Assert.AreEqual(129, terrain.terrainData.heightmapResolution);
        Assert.AreEqual(new Vector3(256f, 125f, 256f), terrain.terrainData.size);
        Assert.GreaterOrEqual(terrain.terrainData.terrainLayers.Length, 1);

        float[,] h = terrain.terrainData.GetHeights(0, 0, 129, 129);
        foreach (float v in h)
        {
            Assert.IsFalse(float.IsNaN(v));
            Assert.GreaterOrEqual(v, 0f);
            Assert.LessOrEqual(v, 1f);
        }
    }

    [Test]
    public void GenerateProducesBothLandAndOcean()
    {
        Terrain terrain = _map.Generate();
        float[,] h = terrain.terrainData.GetHeights(0, 0, 129, 129);

        bool land = false, ocean = false;
        foreach (float v in h)
        {
            if (v > _map.SeaLevel01) land = true;
            if (v <= _map.SeaLevel01) ocean = true;
        }
        Assert.IsTrue(land, "no land above sea level");
        Assert.IsTrue(ocean, "no ocean below sea level");
    }

    [Test]
    public void SpawnPointSitsAboveSeaLevelAndInsideTheMap()
    {
        _map.Generate();
        Vector3 spawn = _map.FindSpawnPoint();

        Assert.GreaterOrEqual(spawn.x, 0f);
        Assert.LessOrEqual(spawn.x, 256f);
        Assert.GreaterOrEqual(spawn.z, 0f);
        Assert.LessOrEqual(spawn.z, 256f);
        Assert.Greater(spawn.y, _map.SeaLevel01 * _map.TerrainHeightScale,
            "spawn must be on land, not in the ocean");
    }

    [Test]
    public void SameSeedGivesIdenticalHeightsWithDeterministicErosion()
    {
        float[,] first = _map.Generate().terrainData.GetHeights(0, 0, 129, 129);
        float[,] second = _map.Generate().terrainData.GetHeights(0, 0, 129, 129);

        for (int y = 0; y < 129; y++)
            for (int x = 0; x < 129; x++)
                Assert.AreEqual(first[y, x], second[y, x], $"mismatch at {x},{y}");
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run with `-testFilter "MapGenerationTests"`. Expected: compile error — `Map.Generate`,
`Map.Builder`, `Map.HeightResolution` and friends do not exist.

- [ ] **Step 3: Rewrite `Map.cs`**

```csharp
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using IslandGen.Generation;

/// <summary>
/// Orchestrates generation: island layout, height field, erosion, splatmap, terrain build.
/// One continuous world-space field, no cells, no per-cell noise origins.
/// </summary>
public class Map : MonoBehaviour
{
    [Header("Wiring")]
    public TerrainBuilder Builder;
    public List<Biome> BiomeList = new List<Biome>();
    public GameObject WaterObject;
    public GameObject UnityChan;

    [Header("Map")]
    public int MapSize = 2048;
    public int HeightResolution = 2049;
    public int AlphamapResolution = 1024;
    public int TerrainHeightScale = 125;
    [Tooltip("0 = pick a fresh seed at Start, then keep it for the session.")]
    public uint Seed = 0u;
    public int MaxTerrainLayers = 12;

    [Header("Sea")]
    [Range(0f, 1f)] public float SeaLevel01 = 0.35f;
    [Range(0f, 1f)] public float OceanFloor01 = 0.10f;

    [Header("Islands")]
    public int IslandCount = 12;
    public float IslandRadiusMin = 120f;
    public float IslandRadiusMax = 380f;
    public float IslandMinSpacing = 260f;
    public float IslandMargin = 100f;
    public float IslandBlend = 0.15f;
    public float FalloffExponent = 1.6f;

    [Header("Noise")]
    public int BaseOctaves = 6;
    public float BaseFrequency = 0.004f;
    public int RidgeOctaves = 4;
    public float RidgeFrequency = 0.006f;
    public float WarpAmplitude = 90f;
    public float WarpFrequency = 0.002f;
    public float CoastWarpAmplitude = 0.35f;
    public float CoastWarpFrequency = 0.004f;
    [Range(0f, 1f)] public float MountainThreshold = 0.55f;

    [Header("Erosion")]
    public int ErosionDroplets = 400000;
    public int ErosionMaxSteps = 32;
    public float Inertia = 0.05f;
    public float CapacityFactor = 4f;
    public float MinCapacity = 0.01f;
    public float ErodeRate = 0.3f;
    public float DepositRate = 0.3f;
    public float EvaporateRate = 0.02f;
    public float Gravity = 4f;
    public int ErosionBrushRadius = 3;
    [Tooltip("Single-threaded erosion. Slower, but the same seed reproduces exactly.")]
    public bool DeterministicErosion = false;

    [Header("Climate and texturing")]
    public float ClimateFrequency = 0.001f;
    public float AltitudeLapse = 0.8f;
    [Range(0f, 1f)] public float BandLowMid = 0.35f;
    [Range(0f, 1f)] public float BandMidHigh = 0.6f;
    public float BandFeather = 0.08f;
    public float RockSlopeMin = 0.5f;
    public float RockSlopeMax = 0.8f;
    public float WeightJitter = 0.05f;

    float[] _heights;           // cached for spawn lookup
    List<Island> _islands = new List<Island>();

    void Start()
    {
        if (Seed == 0u) Seed = (uint)System.Environment.TickCount | 1u;

        Generate();
        PlaceWater();
        PlaceCharacter();
    }

    public Terrain Generate()
    {
        _islands = IslandLayout.Generate(IslandCount, IslandMinSpacing,
            IslandRadiusMin, IslandRadiusMax, MapSize, IslandMargin, Seed);

        var islands = new NativeArray<Island>(_islands.Count, Allocator.TempJob);
        for (int i = 0; i < _islands.Count; i++) islands[i] = _islands[i];

        var heights = new NativeArray<float>(HeightResolution * HeightResolution, Allocator.TempJob);

        try
        {
            new HeightFieldJob
            {
                Resolution = HeightResolution,
                MapSize = MapSize,
                Seed = Seed,
                OceanFloor01 = OceanFloor01,
                BaseOctaves = BaseOctaves,
                BaseFrequency = BaseFrequency,
                RidgeOctaves = RidgeOctaves,
                RidgeFrequency = RidgeFrequency,
                WarpAmplitude = WarpAmplitude,
                WarpFrequency = WarpFrequency,
                CoastWarpAmplitude = CoastWarpAmplitude,
                CoastWarpFrequency = CoastWarpFrequency,
                IslandBlend = IslandBlend,
                FalloffExponent = FalloffExponent,
                MountainThreshold = MountainThreshold,
                Islands = islands,
                Heights = heights
            }.Schedule(heights.Length, 64).Complete();

            RunErosion(heights);

            var library = new TerrainLayerLibrary { MaxLayers = MaxTerrainLayers };
            var biomeData = new NativeArray<BiomeData>(BiomeList.Count, Allocator.TempJob);
            for (int i = 0; i < BiomeList.Count; i++) biomeData[i] = BiomeList[i].ToData(library);

            TerrainLayer[] layers = library.Build();
            int layerCount = Mathf.Max(1, layers.Length);

            var weights = new NativeArray<float>(
                AlphamapResolution * AlphamapResolution * layerCount, Allocator.TempJob);

            try
            {
                new SplatJob
                {
                    HeightResolution = HeightResolution,
                    AlphaResolution = AlphamapResolution,
                    LayerCount = layerCount,
                    MapSize = MapSize,
                    HeightScale = TerrainHeightScale,
                    Seed = Seed,
                    ClimateFrequency = ClimateFrequency,
                    AltitudeLapse = AltitudeLapse,
                    BandLowMid = BandLowMid,
                    BandMidHigh = BandMidHigh,
                    BandFeather = BandFeather,
                    RockSlopeMin = RockSlopeMin,
                    RockSlopeMax = RockSlopeMax,
                    WeightJitter = WeightJitter,
                    Biomes = biomeData,
                    Heights = heights,
                    Weights = weights
                }.Schedule(AlphamapResolution * AlphamapResolution, 64).Complete();

                _heights = heights.ToArray();

                return Builder.Build(heights, HeightResolution, weights, AlphamapResolution,
                                     layers, MapSize, TerrainHeightScale);
            }
            finally
            {
                weights.Dispose();
                biomeData.Dispose();
            }
        }
        finally
        {
            heights.Dispose();
            islands.Dispose();
        }
    }

    void RunErosion(NativeArray<float> heights)
    {
        if (ErosionDroplets <= 0) return;

        ErosionBrush.Build(ErosionBrushRadius, Allocator.TempJob,
                           out var brushX, out var brushY, out var brushW);
        try
        {
            var job = new ErosionJob
            {
                Resolution = HeightResolution,
                Seed = Seed,
                MaxSteps = ErosionMaxSteps,
                Inertia = Inertia,
                CapacityFactor = CapacityFactor,
                MinCapacity = MinCapacity,
                ErodeRate = ErodeRate,
                DepositRate = DepositRate,
                EvaporateRate = EvaporateRate,
                Gravity = Gravity,
                BrushOffsetX = brushX,
                BrushOffsetY = brushY,
                BrushWeight = brushW,
                Heights = heights
            };

            if (DeterministicErosion) job.Run(ErosionDroplets);
            else job.Schedule(ErosionDroplets, 64).Complete();
        }
        finally
        {
            brushX.Dispose();
            brushY.Dispose();
            brushW.Dispose();
        }
    }

    /// <summary>Highest point inside the largest island — the old map-centre spawn is now ocean.</summary>
    public Vector3 FindSpawnPoint()
    {
        if (_heights == null || _islands.Count == 0)
            return new Vector3(MapSize * 0.5f, TerrainHeightScale, MapSize * 0.5f);

        Island biggest = _islands[0];
        for (int i = 1; i < _islands.Count; i++)
            if (_islands[i].Radius > biggest.Radius) biggest = _islands[i];

        float step = (float)MapSize / (HeightResolution - 1);
        int minX = Mathf.Clamp(Mathf.FloorToInt((biggest.Center.x - biggest.Radius) / step), 0, HeightResolution - 1);
        int maxX = Mathf.Clamp(Mathf.CeilToInt((biggest.Center.x + biggest.Radius) / step), 0, HeightResolution - 1);
        int minY = Mathf.Clamp(Mathf.FloorToInt((biggest.Center.y - biggest.Radius) / step), 0, HeightResolution - 1);
        int maxY = Mathf.Clamp(Mathf.CeilToInt((biggest.Center.y + biggest.Radius) / step), 0, HeightResolution - 1);

        float best = -1f;
        int bestX = minX, bestY = minY;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                float h = _heights[y * HeightResolution + x];
                if (h > best) { best = h; bestX = x; bestY = y; }
            }
        }

        return new Vector3(bestX * step, best * TerrainHeightScale + 2f, bestY * step);
    }

    void PlaceWater()
    {
        if (WaterObject == null) return;
        float scale = MapSize * 1.37f / 1024f;
        WaterObject.transform.localScale = new Vector3(scale, 1f, scale);
        WaterObject.transform.position = new Vector3(
            MapSize * 0.5f, SeaLevel01 * TerrainHeightScale, MapSize * 0.5f);
    }

    void PlaceCharacter()
    {
        if (UnityChan == null) return;
        UnityChan.transform.position = FindSpawnPoint();
    }
}
```

- [ ] **Step 4: Run the whole suite**

Run all tests. Expected: every test from Tasks 1-10 PASSES, including 4 new
`MapGenerationTests`. `UnityTerrainGenerator` no longer being referenced means the project
compiles again.

- [ ] **Step 5: Confirm nothing still references removed API**

```powershell
Select-String -Path (Get-ChildItem -Recurse "Assets\Scripts","Assets\Tests" -Filter *.cs).FullName `
  -Pattern "UnityTerrainGenerator|SplatPrototype|MaskType|materialType|Mathf.PerlinNoise|System.Random|UnityEngine.Random"
```

Expected: no matches. Any hit is a leftover to remove.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/Map.cs Assets/Tests/EditMode/MapGenerationTests.cs
git commit -m "feat: Map orchestrates world-space generation, erosion and land spawn"
```

---

## Task 11: Scene migration and visual verification

**Files:**
- Modify: `Assets/Scenes/TerrainGenerator.unity` (via the Unity Editor, not by hand)
- Modify: `CLAUDE.md`

**Interfaces:**
- Consumes: all prior tasks
- Produces: a scene that generates on Play

`.gitattributes` has no Unity YAML merge driver, so never hand-merge this scene — resolve any
conflict by taking one side whole.

- [ ] **Step 1: Open the Editor and confirm a clean compile**

Open `Assets/Scenes/TerrainGenerator.unity`. Expect zero console errors. Six `Biome`
components will show new envelope fields; their `TerrainTextures` lists are still populated
because `Biome` deliberately kept that field.

- [ ] **Step 2: Rewire the scene**

1. Delete the six now-missing `UnityTerrainGenerator` component slots from the biome objects
   under `Biomes`.
2. Add one `TerrainBuilder` component to `TerrainController`.
3. On `Map`: assign `Builder` to that `TerrainBuilder`; confirm `BiomeList` holds all six
   biomes, `WaterObject` points at `ocean`, `UnityChan` points at the character.
4. Set the six biomes' envelopes so they do not all overlap. A starting split — `Water`
   `Height 0..0.36 Feather 0.05`; `Desert` `Temperature 0.62..1.0`; `Plains`
   `Temperature 0.35..0.7, Moisture 0.4..1.0`; `Snow` `Temperature 0..0.3`; `SnowCircle`
   `Temperature 0..0.35, Height 0.6..1.0`; `Cage` `Slope 0.6..1.0`.
5. Leave `Map.Seed` at 0 for a fresh archipelago each Play, or set a value to pin one.

- [ ] **Step 3: Press Play and check against the goal**

Confirm, and screenshot for the record:
- no straight-line seams anywhere
- coastlines are irregular, not circular
- islands vary in size, some merged into bays or peninsulas
- valleys and drainage lines visible on slopes; sediment gathered at shore
- cliffs textured as rock, not banded by altitude
- UnityChan standing on land, not floating over ocean
- ocean plane meets the shoreline at `SeaLevel01 * TerrainHeightScale`

- [ ] **Step 4: Measure generation time**

Wrap `Generate()` in a `System.Diagnostics.Stopwatch` temporarily, or read the Profiler.
Budget is under 5s at `MapSize 2048`. If it misses, cut `ErosionDroplets` first.
Record the actual number; do not report a guess.

- [ ] **Step 5: Update `CLAUDE.md`**

The architecture section describes the old grid pipeline and is now wrong. Replace the
pipeline description, the `DivisionCells`/`DivisionChance` gotchas, the shared-Biome-instance
warning, and the `SplatPrototype`/legacy-API note with the new pipeline, the asmdef layout,
and the test command. Keep the scene-merge warning and the `EditorBuildSettings` trap.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scenes/TerrainGenerator.unity CLAUDE.md
git commit -m "feat: rewire scene for world-space generation, refresh CLAUDE.md"
```

---

## Self-Review

**Spec coverage:**

| Spec item | Task |
|---|---|
| World-space continuous field, no chunking | 5, 9 |
| Poisson-disc islands, smooth-unioned warped falloffs | 3, 4, 5 |
| fBm + domain warp + ridged spines | 2, 5 |
| Droplet hydraulic erosion, parallel + deterministic toggle | 6, 10 |
| Climate temperature/moisture | 7 |
| Biomes as climate envelopes + textures | 7, 8 |
| Blended slope-aware splatmap | 8 |
| Layer dedupe, cap 12 | 8 |
| `TerrainLayer` + explicit `materialTemplate` | 9 |
| Single terrain 2049 / alphamap 1024 | 9, 10 |
| Seed determinism, no `System.Random` | 2, 4, 10 |
| Spawn on land, water at sea level | 10 |
| Delete `UnityTerrainGenerator`, `MaskType`, grid fields | 8, 9, 10 |
| Scene migration steps | 11 |
| Performance budget measurement | 11 |
| Test list from spec | 2-10 |

Every spec test bullet maps to a named test. The spec's `smoothMax(a,b,k) >= max(a,b) - k`
became the tighter two-sided assertion in Task 3, since the implementation guarantees
`[max, max + k/4]`.

**Placeholder scan:** none — every code step carries complete code, every test step names its
filter and expected result.

**Type consistency:** `Heights` is row-major `NativeArray<float>` indexed `y * Resolution + x`
in Tasks 5, 6, 8, 9, 10. `Weights` is indexed `(y * AlphaResolution + x) * LayerCount + layer`
in Tasks 8, 9, 10. `Envelope.Evaluate` is used identically in Tasks 7 and 8. `Island.Center`
is `Vector2` (world XZ) in Tasks 4, 5, 10. `TerrainLayerLibrary.Add` returns `int` with `-1`
for failure in Tasks 8 and 10.
