using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Blended splatmap. Biome weight comes from climate/height/slope envelopes; within a
    /// biome, height picks low/mid/high band and slope pushes cliffs toward the high (rock)
    /// texture. Replaces the old three hard height bands.
    /// </summary>
    public struct SplatJob : IJobParallelFor
    {
        public int HeightResolution;
        public int AlphaResolution;
        public int LayerCount;
        public float MapSize;
        public float HeightScale;
        public uint Seed;

        public float ClimateFrequency;
        public float AltitudeLapse;
        public float BandLowMid;
        public float BandMidHigh;
        public float BandFeather;
        public float RockSlopeMin;
        public float RockSlopeMax;
        public float WeightJitter;

        [ReadOnly] public NativeArray<BiomeData> Biomes;
        [ReadOnly] public NativeArray<float> Heights;
        [NativeDisableParallelForRestriction] public NativeArray<float> Weights;

        public void Execute(int texel)
        {
            int ty = texel / AlphaResolution;
            int tx = texel - ty * AlphaResolution;

            // Map alphamap texel to heightmap sample.
            float u = AlphaResolution > 1 ? (float)tx / (AlphaResolution - 1) : 0f;
            float v = AlphaResolution > 1 ? (float)ty / (AlphaResolution - 1) : 0f;
            int hx = Mathf.Clamp(Mathf.RoundToInt(u * (HeightResolution - 1)), 0, HeightResolution - 1);
            int hy = Mathf.Clamp(Mathf.RoundToInt(v * (HeightResolution - 1)), 0, HeightResolution - 1);

            float height01 = Heights[hy * HeightResolution + hx];
            float slope01 = Slope(hx, hy);

            float wx = u * MapSize;
            float wy = v * MapSize;
            float temperature = Climate.Temperature(wx, wy, height01, Seed, ClimateFrequency, AltitudeLapse);
            float moisture = Climate.Moisture(wx, wy, Seed, ClimateFrequency);

            int baseIndex = texel * LayerCount;
            for (int l = 0; l < LayerCount; l++) Weights[baseIndex + l] = 0f;

            // Band split within a biome, then slope override toward rock.
            float high = FieldMath.Smoothstep(BandMidHigh - BandFeather, BandMidHigh + BandFeather, height01);
            float low = 1f - FieldMath.Smoothstep(BandLowMid - BandFeather, BandLowMid + BandFeather, height01);
            float mid = Mathf.Max(0f, 1f - low - high);

            float rock = FieldMath.Smoothstep(RockSlopeMin, RockSlopeMax, slope01);
            low *= 1f - rock;
            mid *= 1f - rock;
            high = high * (1f - rock) + rock;

            float bandTotal = low + mid + high;
            if (bandTotal <= 1e-6f) { low = 1f; bandTotal = 1f; }
            low /= bandTotal; mid /= bandTotal; high /= bandTotal;

            float jitter = WeightJitter *
                Noise.Fbm(wx, wy, Seed ^ 0x9E3779B1u, 2, 0.02f);

            float total = 0f;
            for (int b = 0; b < Biomes.Length; b++)
            {
                BiomeData biome = Biomes[b];
                float weight = biome.Temperature.Evaluate(temperature)
                             * biome.Moisture.Evaluate(moisture)
                             * biome.Height.Evaluate(height01)
                             * biome.Slope.Evaluate(slope01);

                weight = Mathf.Max(0f, weight * (1f + jitter));
                if (weight <= 0f) continue;

                Accumulate(baseIndex, biome.LayerLow, weight * low);
                Accumulate(baseIndex, biome.LayerMid, weight * mid);
                Accumulate(baseIndex, biome.LayerHigh, weight * high);
                total += weight;
            }

            // Normalize; if no biome claimed this texel, put everything on layer 0.
            if (total <= 1e-6f)
            {
                Weights[baseIndex] = 1f;
                return;
            }

            float sum = 0f;
            for (int l = 0; l < LayerCount; l++) sum += Weights[baseIndex + l];
            if (sum <= 1e-6f) { Weights[baseIndex] = 1f; return; }
            for (int l = 0; l < LayerCount; l++) Weights[baseIndex + l] /= sum;
        }

        void Accumulate(int baseIndex, int layer, float amount)
        {
            if (layer < 0 || layer >= LayerCount || amount <= 0f) return;
            Weights[baseIndex + layer] += amount;
        }

        /// <summary>Normalized 0..1 steepness from the height gradient in world units.</summary>
        float Slope(int hx, int hy)
        {
            int xm = Mathf.Max(hx - 1, 0);
            int xp = Mathf.Min(hx + 1, HeightResolution - 1);
            int ym = Mathf.Max(hy - 1, 0);
            int yp = Mathf.Min(hy + 1, HeightResolution - 1);

            float spacing = MapSize / (HeightResolution - 1);
            float dx = (Heights[hy * HeightResolution + xp] - Heights[hy * HeightResolution + xm])
                       * HeightScale / ((xp - xm) * spacing);
            float dy = (Heights[yp * HeightResolution + hx] - Heights[ym * HeightResolution + hx])
                       * HeightScale / ((yp - ym) * spacing);

            float gradient = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(gradient);   // gradient 1.0 == 45 degrees
        }
    }
}
