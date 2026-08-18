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

    [Test]
    public void OpenOceanStaysAtOceanFloorWithManyIslands()
    {
        // Regression: the fold used to add IslandBlend/4 per island even where every falloff
        // was 0, lifting the seabed and making the continent<=0 branch unreachable.
        var islands = new NativeArray<Island>(12, Allocator.TempJob);
        for (int i = 0; i < 12; i++)
            islands[i] = new Island { Center = new Vector2(40f + i * 2f, 40f + i * 2f), Radius = 20f };

        var heights = Run(islands);
        try
        {
            // Far corner: world (512,512), ~636 units from the nearest island of radius 20.
            int corner = (Res - 1) * Res + (Res - 1);
            Assert.AreEqual(0.10f, heights[corner], 1e-5f, "open ocean must sit exactly on the ocean floor");
        }
        finally { heights.Dispose(); islands.Dispose(); }
    }
}
