using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>
    /// A feathered range. Returns 1 inside [Min,Max], smoothstepping to 0 across Feather
    /// on both sides. Hard gate when Feather is 0. Blittable, so jobs can hold it.
    /// </summary>
    [System.Serializable]
    public struct Envelope
    {
        public float Min;
        public float Max;
        public float Feather;

        public float Evaluate(float v)
        {
            if (Feather <= 0f) return (v >= Min && v <= Max) ? 1f : 0f;

            float lower = Mathf.Clamp01((v - (Min - Feather)) / Feather);
            float upper = Mathf.Clamp01(((Max + Feather) - v) / Feather);
            float t = Mathf.Min(lower, upper);
            return t * t * (3f - 2f * t);
        }
    }
}
