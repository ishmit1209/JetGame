using JetCombat.Settings;
using JetCombat.Weapons;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.VFX
{
    /// <summary>
    /// Interactive VFX test range controller with spawn buttons, slow-motion toggle,
    /// quality tier selector, and live FPS + active particle count readout.
    /// </summary>
    public class VfxTestSceneController : MonoBehaviour
    {
        [SerializeField] private GraphicsSettingsManager graphicsSettings;
        [SerializeField] private VFXPoolManager poolManager;
        [SerializeField] private JetAfterburnerVFX testAfterburner;
        [SerializeField] private TMP_Text statsText;
        [SerializeField] private TMP_Text slowMoButtonText;
        [SerializeField] private TMP_Text qualityButtonText;
        [SerializeField] private FlareData flareData;

        private bool slowMotion;
        private bool afterburnerOn;
        private float fpsSmooth = 60f;
        private int tierIndex = 1; // Medium default

        private void Start()
        {
            Time.timeScale = 1f;
            if (graphicsSettings == null) graphicsSettings = FindAnyObjectByType<GraphicsSettingsManager>();
            if (poolManager == null) poolManager = FindAnyObjectByType<VFXPoolManager>();
            if (graphicsSettings != null) tierIndex = (int)graphicsSettings.EffectsLevel;
            UpdateLabels();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f) fpsSmooth = Mathf.Lerp(fpsSmooth, 1f / dt, 0.1f);

            if (statsText != null)
            {
                string tierName = ((GraphicsQualityLevel)tierIndex).ToString();
                int particles = VfxParticleCounter.GetActiveParticleCount();
                statsText.text = $"FPS: {fpsSmooth:0.0} | PARTICLES: {particles} | QUALITY: {tierName} | TIME: {Time.timeScale:0.00}x";
            }
        }

        public void SpawnGroundExplosion()
        {
            VFXPoolManager.PlayExplosionForRadius(VfxType.VehicleExplosion, new Vector3(0f, 0.2f, 0f), Quaternion.identity, 15f, true, Vector3.up);
        }

        public void SpawnBombExplosion()
        {
            VFXPoolManager.PlayExplosionForRadius(VfxType.BombExplosion, new Vector3(0f, 0.2f, 0f), Quaternion.identity, 25f, true, Vector3.up);
        }

        public void SpawnFuelTankExplosion()
        {
            VFXPoolManager.PlayExplosionForRadius(VfxType.FuelTankExplosion, new Vector3(0f, 0.2f, 0f), Quaternion.identity, 22f, true, Vector3.up);
        }

        public void SpawnSmallExplosion()
        {
            VFXPoolManager.PlayExplosionForRadius(VfxType.SmallExplosion, new Vector3(0f, 0.2f, 0f), Quaternion.identity, 8f, true, Vector3.up);
        }

        public void SpawnAirExplosion()
        {
            VFXPoolManager.PlayOneShot(VfxType.AirExplosion, new Vector3(0f, 18f, 0f), Quaternion.identity, 1.4f, false, Vector3.up);
        }

        public void SpawnMissileLaunchPuff()
        {
            VFXPoolManager.PlayMissileLaunchPuff(new Vector3(-6f, 2f, 0f), Quaternion.LookRotation(Vector3.forward), true);
        }

        public void SpawnPersistentFire()
        {
            VFXPoolManager.AttachPersistentFire(transform, new Vector3(6f, 0.1f, 0f), 1.3f, 25f, 20f);
        }

        public void ToggleAfterburner()
        {
            afterburnerOn = !afterburnerOn;
            if (testAfterburner != null)
            {
                testAfterburner.SetManualAfterburner(afterburnerOn, afterburnerOn ? 1f : 0.4f);
            }
        }

        public void ToggleSlowMotion()
        {
            slowMotion = !slowMotion;
            Time.timeScale = slowMotion ? 0.25f : 1f;
            UpdateLabels();
        }

        public void CycleQualityTier()
        {
            tierIndex = (tierIndex + 1) % 4;
            if (graphicsSettings != null)
            {
                graphicsSettings.ApplyQualityLevel((GraphicsQualityLevel)tierIndex);
                graphicsSettings.ApplyEffectsLevel((GraphicsQualityLevel)tierIndex);
            }
            UpdateLabels();
        }

        private void UpdateLabels()
        {
            if (slowMoButtonText != null) slowMoButtonText.text = slowMotion ? "Slow Mo: ON (0.25x)" : "Slow Mo: OFF (1.0x)";
            if (qualityButtonText != null) qualityButtonText.text = $"Quality: {(GraphicsQualityLevel)tierIndex}";
        }
    }
}
