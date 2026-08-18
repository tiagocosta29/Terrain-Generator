using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Fills a row-major heightmap in world space. Because every sample is computed from
    /// world coordinates against a single shared field, there are no per-cell seams.
    /// </summary>
    public struct HeightFieldJob : IJobParallelFor
    {
        public int Resolution;
        public float MapSize;
        public uint Seed;

        public float OceanFloor01;
        public int BaseOctaves;
        public float BaseFrequency;
        public int RidgeOctaves;
        public float RidgeFrequency;
        public float WarpAmplitude;
        public float WarpFrequency;
        public float CoastWarpAmplitude;
        public float CoastWarpFrequency;
        public float IslandBlend;
        public float FalloffExponent;
        public float MountainThreshold;

        [ReadOnly] public NativeArray<Island> Islands;
        [WriteOnly] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            int y = index / Resolution;
            int x = index - y * Resolution;

            float step = MapSize / (Resolution - 1);
            var p = new Vector2(x * step, y * step);

            // Continent: smooth union of warped island falloffs.
            float coastWarp = CoastWarpAmplitude *
                Noise.Fbm(p.x, p.y, Seed ^ 0x1B873593u, 3, CoastWarpFrequency);

            float continent = 0f;
            bool seeded = false;
            for (int i = 0; i < Islands.Length; i++)
            {
                float d = Vector2.Distance(p, Islands[i].Center);
                float f = FieldMath.IslandFalloff(d, Islands[i].Radius, coastWarp, FalloffExponent);
                if (f <= 0f) continue;   // an island out of range must not raise this sample
                continent = seeded ? FieldMath.SmoothMax(continent, f, IslandBlend) : f;
                seeded = true;
            }
            continent = Mathf.Clamp01(continent);

            if (continent <= 0f)
            {
                Heights[index] = Mathf.Clamp01(OceanFloor01);
                return;
            }

            // Surface detail: rolling fBm low down, ridged spines high up.
            Vector2 w = Noise.Warp(p, Seed, WarpAmplitude, WarpFrequency, 3);
            float basis = Noise.Fbm01(w.x, w.y, Seed ^ 0xCC9E2D51u, BaseOctaves, BaseFrequency);
            float ridge = Noise.Ridged(w.x, w.y, Seed ^ 0x27220A95u, RidgeOctaves, RidgeFrequency);

            float mountain = MountainThreshold >= 1f
                ? 0f
                : Mathf.Clamp01((continent - MountainThreshold) / (1f - MountainThreshold));

            float land = continent * Mathf.Lerp(basis, ridge, mountain);

            Heights[index] = Mathf.Clamp01(Mathf.Lerp(OceanFloor01, 1f, land));
        }
    }
}
