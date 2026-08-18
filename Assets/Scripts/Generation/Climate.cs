using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Low-frequency climate fields. Static rather than a job: SplatJob is the only consumer,
    /// so materialising two full-resolution buffers would be wasted allocation.
    /// </summary>
    public static class Climate
    {
        public static float Temperature(float wx, float wy, float height01, uint seed,
                                        float frequency, float altitudeLapse)
        {
            float baseTemp = Noise.Fbm01(wx, wy, seed ^ 0xC2B2AE35u, 3, frequency);
            return Mathf.Clamp01(baseTemp - altitudeLapse * height01);
        }

        public static float Moisture(float wx, float wy, uint seed, float frequency)
        {
            return Mathf.Clamp01(Noise.Fbm01(wx, wy, seed ^ 0x27D4EB2Fu, 3, frequency));
        }
    }
}
