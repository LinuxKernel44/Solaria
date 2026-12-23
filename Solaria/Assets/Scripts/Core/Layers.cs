namespace Solaria
{
    /// <summary>Couches Unity utilisées (nommées par l'outil de construction).</summary>
    public static class Layers
    {
        public const int Water = 4, Terrain = 8, Structure = 9, Vegetation = 10, Vehicle = 11, Player = 12, Debris = 13;
        public const int Hittable = 1 << Terrain | 1 << Structure | 1 << Vegetation | 1 << Vehicle | 1;
    }
}
