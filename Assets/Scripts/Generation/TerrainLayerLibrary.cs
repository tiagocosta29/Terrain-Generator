using System.Collections.Generic;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Maps Texture2D references to deduped TerrainLayer indices. The built-in terrain
    /// shader renders four layers per pass, so the total is capped.
    /// </summary>
    public class TerrainLayerLibrary
    {
        public int MaxLayers = 12;

        readonly List<Texture2D> _textures = new List<Texture2D>();

        public int Count { get { return _textures.Count; } }

        /// <summary>Returns the layer index for this texture, or -1 if null or over cap.</summary>
        public int Add(Texture2D texture)
        {
            if (texture == null) return -1;

            int existing = _textures.IndexOf(texture);
            if (existing >= 0) return existing;

            if (_textures.Count >= MaxLayers)
            {
                Debug.LogWarning(
                    $"TerrainLayerLibrary: layer cap {MaxLayers} reached, ignoring '{texture.name}'. " +
                    "Reduce distinct biome textures or raise MaxLayers.");
                return -1;
            }

            _textures.Add(texture);
            return _textures.Count - 1;
        }

        public TerrainLayer[] Build()
        {
            var layers = new TerrainLayer[_textures.Count];
            for (int i = 0; i < _textures.Count; i++)
            {
                layers[i] = new TerrainLayer
                {
                    diffuseTexture = _textures[i],
                    tileSize = new Vector2(8f, 8f),
                    tileOffset = Vector2.zero
                };
            }
            return layers;
        }
    }
}
