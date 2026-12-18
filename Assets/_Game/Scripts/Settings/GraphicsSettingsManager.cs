using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JetCombat.Settings
{
    public enum EnemyDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2
    }

    /// <summary>
    /// Applies GraphicsSettingsData presets (Low, Medium, High, Ultra) to Terrains and URP shadow distance,
    /// and stores global EnemyDifficulty (Easy, Normal, Hard).
    /// </summary>
    public class GraphicsSettingsManager : MonoBehaviour
    {
        public static EnemyDifficulty CurrentEnemyDifficulty { get; private set; } = EnemyDifficulty.Normal;
        public static float EnemyDamageMultiplier => CurrentEnemyDifficulty switch { EnemyDifficulty.Easy => 0.5f, EnemyDifficulty.Hard => 1.5f, _ => 1f };
        public static float EnemySpreadMultiplier => CurrentEnemyDifficulty switch { EnemyDifficulty.Easy => 1.5f, EnemyDifficulty.Hard => 0.7f, _ => 1f };
        public static float EnemyFireRateMultiplier => CurrentEnemyDifficulty switch { EnemyDifficulty.Easy => 0.75f, EnemyDifficulty.Hard => 1.3f, _ => 1f };

        [SerializeField] private GraphicsSettingsData settingsData;
        [SerializeField] private GraphicsQualityLevel currentLevel = GraphicsQualityLevel.Medium;
        [SerializeField] private GraphicsQualityLevel effectsLevel = GraphicsQualityLevel.Low;
        [SerializeField] private EnemyDifficulty enemyDifficulty = EnemyDifficulty.Normal;

        public GraphicsQualityLevel CurrentLevel => currentLevel;
        public GraphicsQualityLevel EffectsLevel => effectsLevel;
        public GraphicsPreset CurrentPreset => settingsData != null ? settingsData.GetPreset(currentLevel) : default;
        public event Action<GraphicsQualityLevel, GraphicsPreset> OnQualityChanged;
        public event Action<GraphicsQualityLevel> OnEffectsQualityChanged;

        private void Start()
        {
            CurrentEnemyDifficulty = enemyDifficulty;
            ApplyQualityLevel(currentLevel);
            ApplyEffectsLevel(effectsLevel);
        }

        public void CycleEffectsLevel()
        {
            GraphicsQualityLevel next = (GraphicsQualityLevel)(((int)effectsLevel + 1) % 4);
            ApplyEffectsLevel(next);
        }

        public void ApplyEffectsLevel(GraphicsQualityLevel level)
        {
            effectsLevel = level;
            OnEffectsQualityChanged?.Invoke(effectsLevel);
        }

        public void CycleEnemyDifficulty()
        {
            EnemyDifficulty next = (EnemyDifficulty)(((int)enemyDifficulty + 1) % 3);
            ApplyEnemyDifficulty(next);
        }

        public void ApplyEnemyDifficulty(EnemyDifficulty difficulty)
        {
            enemyDifficulty = difficulty;
            CurrentEnemyDifficulty = difficulty;
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f4Key.wasPressedThisFrame)
            {
                CycleQualityLevel();
            }
        }

        public void CycleQualityLevel()
        {
            GraphicsQualityLevel next = (GraphicsQualityLevel)(((int)currentLevel + 1) % 4);
            ApplyQualityLevel(next);
        }

        public void ApplyQualityLevel(GraphicsQualityLevel level)
        {
            currentLevel = level;
            if (settingsData == null) return;

            GraphicsPreset preset = settingsData.GetPreset(level);
            QualitySettings.globalTextureMipmapLimit = preset.textureMipmapLimit;

            Terrain[] terrains = Terrain.activeTerrains;
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null) continue;
                t.treeDistance = preset.treeDistance;
                t.detailObjectDistance = preset.detailObjectDistance;
                t.detailObjectDensity = preset.detailObjectDensity;
                t.treeBillboardDistance = preset.treeBillboardDistance;
                t.heightmapPixelError = preset.terrainPixelError;
                t.basemapDistance = preset.basemapDistance > 0f ? preset.basemapDistance : 2000f;
            }

            if (UnityEngine.Camera.main != null && preset.viewDistance > 1000f)
            {
                UnityEngine.Camera.main.farClipPlane = preset.viewDistance;
            }

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = preset.shadowDistance;
            }

            OnQualityChanged?.Invoke(currentLevel, preset);
        }
    }
}
