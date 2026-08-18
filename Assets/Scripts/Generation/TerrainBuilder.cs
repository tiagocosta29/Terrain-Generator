using Unity.Collections;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Builds the single Terrain for the whole map. One terrain rather than per-cell chunks
    /// is what makes seams structurally impossible.
    /// </summary>
    public class TerrainBuilder : MonoBehaviour
    {
        [Tooltip("Terrain material. Leave empty to use Nature/Terrain/Standard. " +
                 "Terrain.materialType is a no-op in Unity 6, so this must be set explicitly.")]
        public Material MaterialTemplate;

        Terrain _terrain;

        public Terrain Build(NativeArray<float> heights, int heightResolution,
                             NativeArray<float> weights, int alphaResolution,
                             TerrainLayer[] layers, float mapSize, float heightScale)
        {
            if (_terrain != null)
            {
                if (Application.isPlaying) Destroy(_terrain.gameObject);
                else DestroyImmediate(_terrain.gameObject);
            }

            var go = new GameObject("Terrain");
            go.transform.position = Vector3.zero;
            _terrain = go.AddComponent<Terrain>();
            var collider = go.AddComponent<TerrainCollider>();

            var data = new TerrainData
            {
                heightmapResolution = heightResolution
            };
            data.size = new Vector3(mapSize, heightScale, mapSize);
            data.alphamapResolution = alphaResolution;
            data.terrainLayers = layers;

            // SetHeights is indexed [y, x].
            var managedHeights = new float[heightResolution, heightResolution];
            for (int y = 0; y < heightResolution; y++)
                for (int x = 0; x < heightResolution; x++)
                    managedHeights[y, x] = heights[y * heightResolution + x];
            data.SetHeights(0, 0, managedHeights);

            // SetAlphamaps is indexed [y, x, layer].
            int layerCount = layers.Length;
            var managedWeights = new float[alphaResolution, alphaResolution, layerCount];
            for (int y = 0; y < alphaResolution; y++)
                for (int x = 0; x < alphaResolution; x++)
                    for (int l = 0; l < layerCount; l++)
                        managedWeights[y, x, l] = weights[(y * alphaResolution + x) * layerCount + l];
            data.SetAlphamaps(0, 0, managedWeights);

            _terrain.terrainData = data;
            collider.terrainData = data;

            if (MaterialTemplate != null)
            {
                _terrain.materialTemplate = MaterialTemplate;
            }
            else
            {
                Shader fallback = Shader.Find("Nature/Terrain/Standard");
                if (fallback != null)
                {
                    _terrain.materialTemplate = new Material(fallback);
                }
                else
                {
                    Debug.LogError(
                        "TerrainBuilder: shader 'Nature/Terrain/Standard' not found and no MaterialTemplate assigned. " +
                        "The terrain will render with Unity's default material. Assign MaterialTemplate explicitly.");
                }
            }

            return _terrain;
        }
    }
}
