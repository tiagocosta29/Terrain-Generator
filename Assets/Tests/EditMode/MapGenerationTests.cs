using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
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

    [Test]
    public void GenerateSurvivesAnEmptyBiomeListSlot()
    {
        // BiomeList is inspector-populated, so an empty slot is a realistic misconfiguration.
        _map.BiomeList.Insert(0, null);
        LogAssert.Expect(LogType.Warning, "Map: BiomeList[0] is empty and will be ignored.");

        Terrain terrain = _map.Generate();

        Assert.IsNotNull(terrain, "an empty biome slot must be skipped, not crash generation");
        Assert.GreaterOrEqual(terrain.terrainData.terrainLayers.Length, 1);
    }

    [Test]
    public void SpawnPointSitsOnTheHighestPointOfTheTerrain()
    {
        Terrain terrain = _map.Generate();
        Vector3 spawn = _map.FindSpawnPoint();

        float[,] h = terrain.terrainData.GetHeights(0, 0, 129, 129);
        float highest = 0f;
        int bestX = 0, bestY = 0;
        for (int y = 0; y < 129; y++)
        {
            for (int x = 0; x < 129; x++)
            {
                if (h[y, x] > highest) { highest = h[y, x]; bestX = x; bestY = y; }
            }
        }

        // +2 offset above the surface, so compare against the surface height itself.
        Assert.AreEqual(highest * _map.TerrainHeightScale + 2f, spawn.y, 0.01f,
            "spawn must sit on the highest sample in the field");

        // GetHeights is indexed [y, x]; FindSpawnPoint must map that to world x/z without
        // swapping axes, or a bestX/bestY mixup in FindSpawnPoint would slip through.
        float step = (float)_map.MapSize / (_map.HeightResolution - 1);
        Assert.AreEqual(bestX * step, spawn.x, 0.01f, "spawn.x must match the argmax sample column");
        Assert.AreEqual(bestY * step, spawn.z, 0.01f, "spawn.z must match the argmax sample row");
    }

    static int InvokeSnap(int value)
    {
        MethodInfo m = typeof(Map).GetMethod("SnapToPowerOfTwoPlusOne",
            BindingFlags.NonPublic | BindingFlags.Static);
        return (int)m.Invoke(null, new object[] { value });
    }

    [Test]
    public void SnapToPowerOfTwoPlusOneLeavesValidResolutionsUnchanged()
    {
        // Production default and the test-suite value must both survive untouched.
        Assert.AreEqual(2049, InvokeSnap(2049));
        Assert.AreEqual(129, InvokeSnap(129));
    }

    [Test]
    public void SnapToPowerOfTwoPlusOneCorrectsAnInvalidResolution()
    {
        Assert.AreEqual(2049, InvokeSnap(2048));
    }

    [Test]
    public void OceanFloorAndIslandBlendKeepTheUnionArtifactSubmerged()
    {
        // The island-union fold can lift `continent` by up to IslandBlend where a second
        // island's falloff crosses zero. That must stay below sea level or it shows as a
        // step ring. This must read the DEFAULT field values, not SetUp's overrides, so a
        // fresh Map is constructed here rather than reusing _map (SetUp does not currently
        // touch OceanFloor01/IslandBlend/SeaLevel01, but a fresh instance keeps this test
        // correct even if that changes).
        var go = new GameObject("map-defaults");
        try
        {
            var map = go.AddComponent<Map>();

            float worstCaseHeight = Mathf.Lerp(map.OceanFloor01, 1f, map.IslandBlend);
            Assert.Less(worstCaseHeight, map.SeaLevel01,
                "OceanFloor01 and IslandBlend must satisfy lerp(OceanFloor01, 1, IslandBlend) < SeaLevel01");
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
