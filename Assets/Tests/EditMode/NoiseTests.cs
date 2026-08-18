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
