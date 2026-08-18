using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Pure C# gradient noise. Deliberately does NOT use Mathf.PerlinNoise, which is a
    /// native engine call and cannot be used inside jobs.
    /// </summary>
    public static class Noise
    {
        const float Tau = 6.28318530718f;
        // 2D gradient noise peaks at sqrt(2)/2; scale to fill -1..1.
        const float GradientNormalize = 1.41421356f;

        public static uint Hash(uint x)
        {
            x ^= 2747636419u; x *= 2654435769u;
            x ^= x >> 16;      x *= 2654435769u;
            x ^= x >> 16;      x *= 2654435769u;
            return x;
        }

        public static uint Hash(int x, int y, uint seed)
        {
            return Hash((uint)x * 73856093u ^ (uint)y * 19349663u ^ seed);
        }

        /// <summary>Uniform in [0,1) from a hash value.</summary>
        public static float Hash01(uint h)
        {
            return (h & 0xFFFFFFu) / 16777216f;
        }

        static void Gradient(int ix, int iy, uint seed, out float gx, out float gy)
        {
            float angle = Hash01(Hash(ix, iy, seed)) * Tau;
            gx = Mathf.Cos(angle);
            gy = Mathf.Sin(angle);
        }

        static float Fade(float t)
        {
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        /// <summary>Gradient (Perlin-style) noise in -1..1.</summary>
        public static float Gradient2D(float x, float y, uint seed)
        {
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.FloorToInt(y);
            float fx = x - x0;
            float fy = y - y0;

            Gradient(x0,     y0,     seed, out float g00x, out float g00y);
            Gradient(x0 + 1, y0,     seed, out float g10x, out float g10y);
            Gradient(x0,     y0 + 1, seed, out float g01x, out float g01y);
            Gradient(x0 + 1, y0 + 1, seed, out float g11x, out float g11y);

            float d00 = g00x * fx         + g00y * fy;
            float d10 = g10x * (fx - 1f)  + g10y * fy;
            float d01 = g01x * fx         + g01y * (fy - 1f);
            float d11 = g11x * (fx - 1f)  + g11y * (fy - 1f);

            float u = Fade(fx);
            float v = Fade(fy);

            float bottom = Mathf.Lerp(d00, d10, u);
            float top    = Mathf.Lerp(d01, d11, u);
            float n      = Mathf.Lerp(bottom, top, v) * GradientNormalize;

            return Mathf.Clamp(n, -1f, 1f);
        }

        /// <summary>Fractional Brownian motion in -1..1.</summary>
        public static float Fbm(float x, float y, uint seed, int octaves,
                                float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            float sum = 0f, amplitude = 1f, norm = 0f, f = frequency;
            int n = octaves < 1 ? 1 : octaves;

            for (int i = 0; i < n; i++)
            {
                sum += amplitude * Gradient2D(x * f, y * f, seed + (uint)i * 1013u);
                norm += amplitude;
                amplitude *= gain;
                f *= lacunarity;
            }

            return Mathf.Clamp(sum / norm, -1f, 1f);
        }

        /// <summary>fBm remapped to 0..1.</summary>
        public static float Fbm01(float x, float y, uint seed, int octaves,
                                  float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            return Fbm(x, y, seed, octaves, frequency, lacunarity, gain) * 0.5f + 0.5f;
        }

        /// <summary>Ridged multifractal in 0..1. Produces mountain spines, not rolling hills.</summary>
        public static float Ridged(float x, float y, uint seed, int octaves,
                                   float frequency, float lacunarity = 2f, float gain = 0.5f)
        {
            float sum = 0f, amplitude = 1f, norm = 0f, f = frequency;
            int n = octaves < 1 ? 1 : octaves;

            for (int i = 0; i < n; i++)
            {
                float r = 1f - Mathf.Abs(Gradient2D(x * f, y * f, seed + (uint)i * 7919u));
                sum += amplitude * r * r;
                norm += amplitude;
                amplitude *= gain;
                f *= lacunarity;
            }

            return Mathf.Clamp01(sum / norm);
        }

        /// <summary>Domain warp: displaces p by up to amplitude world units.</summary>
        public static Vector2 Warp(Vector2 p, uint seed, float amplitude,
                                   float frequency, int octaves)
        {
            float wx = Fbm(p.x, p.y, seed ^ 0x9E3779B9u, octaves, frequency);
            float wy = Fbm(p.x, p.y, seed ^ 0x85EBCA6Bu, octaves, frequency);
            return new Vector2(p.x + amplitude * wx, p.y + amplitude * wy);
        }
    }
}
