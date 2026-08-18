namespace IslandGen.Generation
{
    /// <summary>Blittable projection of a Biome component, safe to pass into jobs.</summary>
    public struct BiomeData
    {
        public Envelope Temperature;
        public Envelope Moisture;
        public Envelope Height;
        public Envelope Slope;

        public int LayerLow;
        public int LayerMid;
        public int LayerHigh;
    }
}
