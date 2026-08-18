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
    public void ParallelScheduleProducesFiniteHeightsInRange()
    {
        // The shipped default is DeterministicErosion = false, i.e. Schedule rather than Run.
        // Racy by design, so assert only finiteness and range, never reproducibility.
        var h = Cone();
        ErosionBrush.Build(3, Allocator.TempJob, out var bx, out var by, out var bw);
        try
        {
            MakeJob(h, 7u, bx, by, bw).Schedule(20000, 64).Complete();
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
