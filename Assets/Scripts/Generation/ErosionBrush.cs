using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// Precomputed disc of sample offsets and normalized weights. Spreading erosion over a
    /// brush instead of a single texel is what stops droplets carving single-pixel scratches.
    /// </summary>
    public static class ErosionBrush
    {
        public static void Build(int radius, Allocator allocator,
                                 out NativeArray<int> offsetX,
                                 out NativeArray<int> offsetY,
                                 out NativeArray<float> weight)
        {
            int r = Mathf.Max(1, radius);
            var xs = new List<int>();
            var ys = new List<int>();
            var ws = new List<float>();
            float total = 0f;

            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > r) continue;
                    float w = 1f - d / r;
                    xs.Add(dx); ys.Add(dy); ws.Add(w);
                    total += w;
                }
            }

            offsetX = new NativeArray<int>(xs.Count, allocator);
            offsetY = new NativeArray<int>(ys.Count, allocator);
            weight = new NativeArray<float>(ws.Count, allocator);

            for (int i = 0; i < ws.Count; i++)
            {
                offsetX[i] = xs[i];
                offsetY[i] = ys[i];
                weight[i] = ws[i] / total;
            }
        }
    }
}
