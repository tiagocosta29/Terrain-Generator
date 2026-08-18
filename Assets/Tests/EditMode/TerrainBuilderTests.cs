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
