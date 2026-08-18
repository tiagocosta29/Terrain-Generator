using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Droplet hydraulic erosion. One Execute call is one droplet's whole life.
    /// Run(n) executes sequentially and is reproducible; Schedule(n, 64) is parallel and
    /// lets concurrent droplets race on overlapping brush footprints — faster, not reproducible.
    /// </summary>
    public struct ErosionJob : IJobParallelFor
    {
        public int Resolution;
        public uint Seed;
        public int MaxSteps;
        public float Inertia;
        public float CapacityFactor;
        public float MinCapacity;
        public float ErodeRate;
        public float DepositRate;
        public float EvaporateRate;
        public float Gravity;

        [ReadOnly] public NativeArray<int> BrushOffsetX;
        [ReadOnly] public NativeArray<int> BrushOffsetY;
        [ReadOnly] public NativeArray<float> BrushWeight;

        [NativeDisableParallelForRestriction] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            var rng = new Rng(Noise.Hash((uint)index ^ Seed));

            float posX = rng.Range(2f, Resolution - 3f);
            float posY = rng.Range(2f, Resolution - 3f);
            float dirX = 0f, dirY = 0f;
            float speed = 1f, water = 1f, sediment = 0f;

            for (int step = 0; step < MaxSteps; step++)
            {
                float height = SampleWithGradient(posX, posY, out float gradX, out float gradY);

                dirX = dirX * Inertia - gradX * (1f - Inertia);
                dirY = dirY * Inertia - gradY * (1f - Inertia);

                float len = Mathf.Sqrt(dirX * dirX + dirY * dirY);
                if (len < 1e-6f) break;
                dirX /= len;
                dirY /= len;

                float nextX = posX + dirX;
                float nextY = posY + dirY;
                if (nextX < 2f || nextX > Resolution - 3f || nextY < 2f || nextY > Resolution - 3f)
                    break;

                float nextHeight = SampleWithGradient(nextX, nextY, out _, out _);
                float deltaHeight = nextHeight - height;

                float capacity = Mathf.Max(-deltaHeight * speed * water * CapacityFactor, MinCapacity);

                if (deltaHeight > 0f || sediment > capacity)
                {
                    // Uphill: fill the pit, capped at what we carry. Otherwise shed the excess.
                    float amount = deltaHeight > 0f
                        ? Mathf.Min(deltaHeight, sediment)
                        : (sediment - capacity) * DepositRate;
                    sediment -= amount;
                    ApplyBrush(posX, posY, amount);
                }
                else
                {
                    // Downhill and under capacity: pick material up. Never take more than the
                    // height difference, or the droplet digs a pit it cannot climb out of.
                    float amount = Mathf.Min((capacity - sediment) * ErodeRate, -deltaHeight);
                    sediment += amount;
                    ApplyBrush(posX, posY, -amount);
                }

                speed = Mathf.Sqrt(Mathf.Max(0f, speed * speed - deltaHeight * Gravity));
                water *= 1f - EvaporateRate;
                posX = nextX;
                posY = nextY;

                if (water < 1e-4f) break;
            }

            // Drop whatever is still in flight so total mass is conserved.
            if (sediment > 0f) ApplyBrush(posX, posY, sediment);
        }

        /// <summary>Bilinear height plus the gradient of the containing cell.</summary>
        float SampleWithGradient(float x, float y, out float gradX, out float gradY)
        {
            int x0 = (int)x;
            int y0 = (int)y;
            float fx = x - x0;
            float fy = y - y0;

            float h00 = Heights[y0 * Resolution + x0];
            float h10 = Heights[y0 * Resolution + x0 + 1];
            float h01 = Heights[(y0 + 1) * Resolution + x0];
            float h11 = Heights[(y0 + 1) * Resolution + x0 + 1];

            gradX = (h10 - h00) * (1f - fy) + (h11 - h01) * fy;
            gradY = (h01 - h00) * (1f - fx) + (h11 - h10) * fx;

            return h00 * (1f - fx) * (1f - fy) + h10 * fx * (1f - fy)
                 + h01 * (1f - fx) * fy        + h11 * fx * fy;
        }

        /// <summary>Positive amount deposits, negative erodes. Spread over the brush.</summary>
        void ApplyBrush(float x, float y, float amount)
        {
            if (amount == 0f) return;
            int cx = (int)x;
            int cy = (int)y;

            for (int i = 0; i < BrushWeight.Length; i++)
            {
                int px = cx + BrushOffsetX[i];
                int py = cy + BrushOffsetY[i];
                if (px < 0 || px >= Resolution || py < 0 || py >= Resolution) continue;

                int idx = py * Resolution + px;
                Heights[idx] = Mathf.Clamp01(Heights[idx] + amount * BrushWeight[i]);
            }
        }
    }
}
