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

            if (layers.Length == 0)
            {
                Debug.LogWarning(
                    "Map: no biome supplied any terrain texture, so the terrain cannot be painted. " +
                    "Falling back to a single blank TerrainLayer. Assign textures to the biomes in BiomeList.");
                layers = new[] { new TerrainLayer() };
            }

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
