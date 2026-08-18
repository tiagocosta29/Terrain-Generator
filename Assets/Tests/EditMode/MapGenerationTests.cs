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
