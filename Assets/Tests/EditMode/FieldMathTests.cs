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

    [Test]
    public void IslandFalloff_ExtremeNegativeCoastWarpStillDecaysMonotonicallyToZero()
    {
        // coastWarp <= -1 must not invert the falloff. It grows the island (floor 0.05 caps
        // the extent at 20x radius = 2000), but decay stays monotonic and still reaches 0.
        Assert.AreEqual(1f, FieldMath.IslandFalloff(0f, 100f, -5f, 1.6f), 1e-5f);
        Assert.AreEqual(0f, FieldMath.IslandFalloff(2100f, 100f, -5f, 1.6f), 1e-6f);
        Assert.AreEqual(0f, FieldMath.IslandFalloff(2100f, 100f, -1f, 1.6f), 1e-6f);

        float prev = float.PositiveInfinity;
        for (int i = 0; i <= 300; i++)
        {
            float f = FieldMath.IslandFalloff(i * 10f, 100f, -5f, 1.6f);
            Assert.LessOrEqual(f, prev + 1e-6f, $"not monotonic at distance {i * 10f}");
            prev = f;
        }
    }

    [Test]
    public void Smoothstep_DegenerateOrReversedEdgesActAsAHardStepAtEdge0()
    {
        // Equal edges: hard step at edge0.
        Assert.AreEqual(0f, FieldMath.Smoothstep(5f, 5f, 4.99f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.Smoothstep(5f, 5f, 5f), 1e-6f);

        // Reversed edges are a caller error; the guard treats them the same way rather than
        // producing a descending ramp. Documented so callers do not rely on inversion.
        Assert.AreEqual(0f, FieldMath.Smoothstep(5f, 2f, 3f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.Smoothstep(5f, 2f, 6f), 1e-6f);
    }
}
