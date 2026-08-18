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
    public void IslandFalloff_ExtremeNegativeCoastWarpStillDecaysToZero()
    {
        // coastWarp <= -1 must not invert the falloff: beyond the radius it stays 0.
        Assert.AreEqual(0f, FieldMath.IslandFalloff(150f, 100f, -1f, 1.6f), 1e-6f);
        Assert.AreEqual(0f, FieldMath.IslandFalloff(150f, 100f, -5f, 1.6f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.IslandFalloff(0f, 100f, -5f, 1.6f), 1e-5f);

        // And it must remain non-increasing in distance.
        float prev = float.PositiveInfinity;
        for (int i = 0; i <= 100; i++)
        {
            float f = FieldMath.IslandFalloff(i * 2f, 100f, -3f, 1.6f);
            Assert.LessOrEqual(f, prev + 1e-6f);
            prev = f;
        }
    }

    [Test]
    public void Smoothstep_DegenerateEdgesActAsAHardStep()
    {
        Assert.AreEqual(0f, FieldMath.Smoothstep(5f, 5f, 4.99f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.Smoothstep(5f, 5f, 5f), 1e-6f);
        Assert.AreEqual(1f, FieldMath.Smoothstep(5f, 2f, 3f), 1e-6f);
    }
}
