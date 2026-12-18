using System;
using UnityEngine;

namespace JetCombat.Settings
{
    public enum GraphicsQualityLevel
    {
        Low = 0,
        Medium = 1,
        High = 2,
        Ultra = 3
    }

    [Serializable]
    public struct GraphicsPreset
    {
        [Min(100f)] public float treeDistance;
        [Min(20f)] public float detailObjectDistance;
        [Range(0f, 1f)] public float detailObjectDensity;
        [Min(20f)] public float treeBillboardDistance;
        [Range(1f, 50f)] public float terrainPixelError;
        [Min(200f)] public float basemapDistance;
        [Min(2000f)] public float viewDistance;
        [Range(0, 2)] public int textureMipmapLimit;
        [Min(20f)] public float shadowDistance;
        [Range(0f, 1.5f)] public float vfxEmissionMultiplier;
        [Range(0f, 1f)] public float cloudDensity;
        public bool enableCloudShadows;
        public bool enableWingVapour;
    }

    /// <summary>
    /// Holds Low, Medium, High, and Ultra presets for terrain, trees, details, and view/shadow distances.
    /// </summary>
    [CreateAssetMenu(fileName = "GraphicsSettingsData", menuName = "Jet Combat/Graphics Settings Data")]
    public class GraphicsSettingsData : ScriptableObject
    {
        public GraphicsPreset low = new GraphicsPreset
        {
            treeDistance = 900f,
            detailObjectDistance = 60f,
            detailObjectDensity = 0f,
            treeBillboardDistance = 90f,
            terrainPixelError = 14f,
            basemapDistance = 700f,
            viewDistance = 8000f,
            textureMipmapLimit = 2, // 1k textures
            shadowDistance = 80f,
            vfxEmissionMultiplier = 0.4f,
            cloudDensity = 0.35f,
            enableCloudShadows = false,
            enableWingVapour = true
        };

        public GraphicsPreset medium = new GraphicsPreset
        {
            treeDistance = 2000f,
            detailObjectDistance = 220f,
            detailObjectDensity = 0.6f,
            treeBillboardDistance = 180f,
            terrainPixelError = 6f,
            basemapDistance = 1400f,
            viewDistance = 11000f,
            textureMipmapLimit = 1, // 2k textures
            shadowDistance = 160f,
            vfxEmissionMultiplier = 0.75f,
            cloudDensity = 0.65f,
            enableCloudShadows = true,
            enableWingVapour = true
        };

        public GraphicsPreset high = new GraphicsPreset
        {
            treeDistance = 3000f,
            detailObjectDistance = 380f,
            detailObjectDensity = 0.85f,
            treeBillboardDistance = 280f,
            terrainPixelError = 3f,
            basemapDistance = 2200f,
            viewDistance = 13500f,
            textureMipmapLimit = 0, // 4k textures
            shadowDistance = 260f,
            vfxEmissionMultiplier = 1.0f,
            cloudDensity = 0.85f,
            enableCloudShadows = true,
            enableWingVapour = true
        };

        public GraphicsPreset ultra = new GraphicsPreset
        {
            treeDistance = 4200f,
            detailObjectDistance = 600f,
            detailObjectDensity = 1f,
            treeBillboardDistance = 400f,
            terrainPixelError = 1.5f,
            basemapDistance = 3500f,
            viewDistance = 15000f,
            textureMipmapLimit = 0, // 4k textures
            shadowDistance = 420f,
            vfxEmissionMultiplier = 1.25f,
            cloudDensity = 1.0f,
            enableCloudShadows = true,
            enableWingVapour = true
        };

        public GraphicsPreset GetPreset(GraphicsQualityLevel level)
        {
            return level switch
            {
                GraphicsQualityLevel.Low => low,
                GraphicsQualityLevel.High => high,
                GraphicsQualityLevel.Ultra => ultra,
                _ => medium
            };
        }
    }
}
