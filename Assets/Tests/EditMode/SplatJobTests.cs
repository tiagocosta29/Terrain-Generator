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
