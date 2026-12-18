using UnityEngine;

namespace JetCombat.World
{
    public enum BiomeKind
    {
        Alpine = 0,
        Canyon = 1
    }

    /// <summary>
    /// Reusable terrain biome configuration (Alpine, Canyon, etc.) shared by heightmap
    /// generation/import, splatmap painting, vegetation scatter, and water placement.
    /// </summary>
    [CreateAssetMenu(fileName = "TerrainBiomeProfile", menuName = "Jet Combat/Terrain Biome Profile")]
    public class TerrainBiomeProfile : ScriptableObject
    {
        [Header("Biome & Dimensions")]
        public BiomeKind biome = BiomeKind.Alpine;
        public float terrainSizeMeters = 12000f;
        public float maxHeightMeters = 2500f;
        public float baseElevationOffset = -120f;
        public Vector2 terrainOriginXZ = new Vector2(-6000f, -5000f);

        [Header("Elevation Rules (Meters above Base)")]
        public float riverLevel = 110f;
        public float treeLineAltitude = 1450f;
        public float snowLineAltitude = 1800f;
        [Range(10f, 60f)] public float cliffSlopeDeg = 32f;
        [Range(5f, 40f)] public float snowMaxSlopeDeg = 36f;

        [Header("Flat Base Pads (World XZ)")]
        public Vector2 airbaseCenterXZ = new Vector2(0f, 0f);
        public Vector2 airbaseHalfSizeXZ = new Vector2(900f, 360f);
        public float airbaseWorldY = 0f;
        public float airbaseBlendMargin = 180f;

        public Vector2 enemyBaseCenterXZ = new Vector2(0f, 5700f);
        public Vector2 enemyBaseHalfSizeXZ = new Vector2(360f, 320f);
        public float enemyBaseWorldY = 12f;
        public float enemyBaseBlendMargin = 120f;
    }
}
