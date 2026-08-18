using System.Collections.Generic;
using UnityEngine;

namespace IslandGen.Generation
{
    public static class IslandLayout
    {
        /// <summary>
        /// Scatters up to <paramref name="count"/> island centres, rejecting any candidate
        /// closer than <paramref name="minSpacing"/> to an accepted one. Returns fewer than
        /// requested when the map cannot fit them within maxAttempts.
        /// </summary>
        public static List<Island> Generate(int count, float minSpacing,
                                            float radiusMin, float radiusMax,
                                            float mapSize, float margin, uint seed,
                                            int maxAttempts = 4096)
        {
            var result = new List<Island>(count > 0 ? count : 0);
            if (count <= 0) return result;

            var rng = new Rng(Noise.Hash(seed ^ 0x51ED270Bu));
            float lo = margin;
            float hi = mapSize - margin;
            if (hi <= lo) return result;

            float minSpacingSq = minSpacing * minSpacing;

            for (int attempt = 0; attempt < maxAttempts && result.Count < count; attempt++)
            {
                var candidate = new Vector2(rng.Range(lo, hi), rng.Range(lo, hi));

                bool tooClose = false;
                for (int i = 0; i < result.Count; i++)
                {
                    if ((result[i].Center - candidate).sqrMagnitude < minSpacingSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                result.Add(new Island
                {
                    Center = candidate,
                    Radius = rng.Range(radiusMin, radiusMax)
                });
            }

            return result;
        }
    }
}
