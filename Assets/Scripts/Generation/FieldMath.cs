using UnityEngine;

namespace IslandGen.Generation
{
    public static class FieldMath
    {
        /// <summary>Smallest permitted coast-warp multiplier. Bounds an island at 20x its nominal radius.</summary>
        const float MinWarpFactor = 0.05f;

        /// <summary>
        /// Polynomial smooth maximum. Overlapping island falloffs merge into bays and
        /// peninsulas instead of intersecting with a visible crease.
        /// Result is in [max(a,b), max(a,b) + k/4].
        /// </summary>
        public static float SmoothMax(float a, float b, float k)
        {
            if (k <= 0f) return Mathf.Max(a, b);
            float h = Mathf.Clamp01(0.5f + 0.5f * (a - b) / k);
            return Mathf.Lerp(b, a, h) + k * h * (1f - h);
        }

        public static float Smoothstep(float edge0, float edge1, float v)
        {
            if (edge1 - edge0 <= 1e-9f) return v < edge0 ? 0f : 1f;
            float t = Mathf.Clamp01((v - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Radial island falloff in 0..1. coastWarp is a per-sample noise term that
        /// pushes the effective distance in or out, breaking the circular silhouette.
        /// </summary>
        public static float IslandFalloff(float distance, float radius,
                                          float coastWarp, float exponent)
        {
            if (radius <= 0f) return 0f;

            // coastWarp < 0 grows the island, > 0 shrinks it. A factor of zero or less would
            // invert the falloff so it never decays, so floor it: the island can reach at most
            // 1/MinWarpFactor times its nominal radius.
            float warpFactor = Mathf.Max(MinWarpFactor, 1f + coastWarp);
            float d = distance / radius * warpFactor;
            float t = Mathf.Clamp01(1f - d);
            t = t * t * (3f - 2f * t);
            return exponent == 1f ? t : Mathf.Pow(t, exponent);
        }
    }
}
