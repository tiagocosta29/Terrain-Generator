using System.Collections.Generic;
using UnityEngine;
using IslandGen.Generation;

/// <summary>
/// A biome no longer owns terrain shape. It declares where in climate/height/slope space it
/// applies, and which three textures to use for its low, mid and high bands.
/// </summary>
public class Biome : MonoBehaviour
{
    /// <summary>Debug label only.</summary>
    public string BiomeName;

    [Header("Where this biome applies (all values 0..1)")]
    public Envelope Temperature = new Envelope { Min = 0f, Max = 1f, Feather = 0.15f };
    public Envelope Moisture = new Envelope { Min = 0f, Max = 1f, Feather = 0.15f };
    public Envelope Height = new Envelope { Min = 0f, Max = 1f, Feather = 0.10f };
    public Envelope Slope = new Envelope { Min = 0f, Max = 1f, Feather = 0.10f };

    /// <summary>Low, mid and high band textures, in that order. Exactly three expected.</summary>
    public List<Texture2D> TerrainTextures = new List<Texture2D>();

    /// <summary>Registers this biome's textures and returns its blittable job record.</summary>
    public BiomeData ToData(TerrainLayerLibrary library)
    {
        int low = TerrainTextures.Count > 0 ? library.Add(TerrainTextures[0]) : -1;
        int mid = TerrainTextures.Count > 1 ? library.Add(TerrainTextures[1]) : low;
        int high = TerrainTextures.Count > 2 ? library.Add(TerrainTextures[2]) : mid;

        if (low < 0)
        {
            Debug.LogWarning($"Biome '{name}' has no usable textures; it will not be painted.");
        }

        return new BiomeData
        {
            Temperature = Temperature,
            Moisture = Moisture,
            Height = Height,
            Slope = Slope,
            LayerLow = low,
            LayerMid = mid,
            LayerHigh = high
        };
    }
}
