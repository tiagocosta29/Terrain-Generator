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
