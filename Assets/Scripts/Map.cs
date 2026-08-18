using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Placeholder. The world-space generation orchestrator lands in Task 10; this stub exists so the
/// project compiles once Biome loses its geometry API. Keeps only the scene wiring fields so the
/// existing references in TerrainGenerator.unity survive.
/// </summary>
public class Map : MonoBehaviour
{
    [Header("Wiring")]
    public List<Biome> BiomeList = new List<Biome>();
    public GameObject WaterObject;
    public GameObject UnityChan;

    [Header("Map")]
    public int MapSize = 2048;
    public int TerrainHeightScale = 125;
}
