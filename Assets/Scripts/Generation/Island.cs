using UnityEngine;

namespace IslandGen.Generation
{
    /// <summary>Blittable so it can live in a NativeArray passed to jobs.</summary>
    public struct Island
    {
        public Vector2 Center;
        public float Radius;
    }
}
