using JetCombat.UI;
using JetCombat.VFX;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Destructible ground target (vehicle, radar, crate, building) with health,
    /// lockable flag, and Heat/Radar signatures so missiles can lock and hit it.
    /// </summary>
    public class GroundTarget : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float maxHealth = 100f;
        [SerializeField, Min(2f)] private float explosionRadius = 35f;
        [Header("Identity, Armour & Score")]
        [SerializeField] private string displayName = "Ground Target";
        [SerializeField, Min(0)] private int scoreValue = 150;
        [SerializeField, Range(0.05f, 2f)] private float cannonArmorMultiplier = 0.75f;
        [SerializeField] private bool lockable = true;
        [SerializeField, Min(0f)] private float heatSignature = 85f;
        [SerializeField, Min(0f)] private float radarCrossSection = 1.4f;
        [SerializeField] private Color intactColor = new Color(0.85f, 0.35f, 0.15f, 1f);
        [SerializeField] private Color destroyedColor = new Color(0.18f, 0.18f, 0.19f, 1f);

        private float currentHealth;
        private MeshRenderer meshRenderer;
        private MaterialPropertyBlock propBlock;
        private HeatSource heatSource;
        private RadarTarget radarTarget;
        private bool suppressDestroyExplosion;

        public void SetSuppressDestroyExplosion(bool suppress) => suppressDestroyExplosion = suppress;

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public int ScoreValue => scoreValue;
        public bool IsArmored => cannonArmorMultiplier < 0.5f;
        public float Health => currentHealth;
        public bool IsDestroyed => currentHealth <= 0f;
        public bool Lockable => lockable && !IsDestroyed;

        private void Awake()
        {
            currentHealth = maxHealth;
            meshRenderer = GetComponent<MeshRenderer>();
            propBlock = new MaterialPropertyBlock();
            EnsureSignatures();
            UpdateVisual();
        }

        public void ConfigureTarget(bool canLock, float heat, float rcs, float hp, Color? intact = null, string targetDisplayName = null, int targetScore = -1, float armorMult = -1f)
        {
            lockable = canLock;
            heatSignature = Mathf.Max(0f, heat);
            radarCrossSection = Mathf.Max(0f, rcs);
            maxHealth = Mathf.Max(1f, hp);
            currentHealth = maxHealth;
            if (!string.IsNullOrEmpty(targetDisplayName)) displayName = targetDisplayName;
            if (targetScore >= 0) scoreValue = targetScore;
            if (armorMult > 0f) cannonArmorMultiplier = Mathf.Clamp(armorMult, 0.05f, 2f);
            if (intact.HasValue) intactColor = intact.Value;
            EnsureSignatures();
            UpdateVisual();
        }

        private void EnsureSignatures()
        {
            if (heatSource == null) heatSource = GetComponent<HeatSource>();
            if (lockable && heatSignature > 0f)
            {
                if (heatSource == null) heatSource = gameObject.AddComponent<HeatSource>();
                heatSource.Configure(heatSignature, false);
                heatSource.enabled = !IsDestroyed;
            }
            else if (heatSource != null)
            {
                heatSource.enabled = false;
            }

            if (radarTarget == null) radarTarget = GetComponent<RadarTarget>();
            if (lockable && radarCrossSection > 0f)
            {
                if (radarTarget == null) radarTarget = gameObject.AddComponent<RadarTarget>();
                radarTarget.Configure(radarCrossSection);
                radarTarget.enabled = !IsDestroyed;
            }
            else if (radarTarget != null)
            {
                radarTarget.enabled = false;
            }
        }

        public void ApplyCannonDamage(float energy)
        {
            ApplyDamage(energy * cannonArmorMultiplier);
        }

        public void ApplyDamage(float energy)
        {
            if (IsDestroyed || energy <= 0f) return;

            currentHealth = Mathf.Max(0f, currentHealth - energy);
            if (IsDestroyed)
            {
                if (heatSource != null) heatSource.enabled = false;
                if (radarTarget != null) radarTarget.enabled = false;
                KillFeedHUD.ReportKill(DisplayName, scoreValue, "destroyed");
                if (!suppressDestroyExplosion && VFXPoolManager.Instance != null)
                {
                    VFXPoolManager.PlayExplosionForRadius(VfxType.VehicleExplosion, transform.position + Vector3.up, Quaternion.identity, explosionRadius, true, Vector3.up);
                    VFXPoolManager.AttachPersistentFire(transform, Vector3.up * 0.5f, 1.4f, 50f, 30f);
                    JetCombat.Camera.JetCameraController.TriggerExplosionShake(transform.position, 1.2f, 0.45f, false);
                }
            }
            UpdateVisual();
            Debug.Log($"[GroundTarget] {name} hit! energy={energy:0.0}, hp={currentHealth:0.0}/{maxHealth:0}");
        }

        public void ResetTarget()
        {
            VFXPoolManager.ReleasePersistentFiresOn(transform);
            currentHealth = maxHealth;
            EnsureSignatures();
            UpdateVisual();
        }

        private void UpdateVisual()
        {
            if (meshRenderer == null || propBlock == null) return;
            float t = Mathf.Clamp01(currentHealth / Mathf.Max(maxHealth, 1f));
            Color c = Color.Lerp(destroyedColor, intactColor, t);
            meshRenderer.GetPropertyBlock(propBlock);
            propBlock.SetColor("_BaseColor", c);
            propBlock.SetColor("_Color", c);
            meshRenderer.SetPropertyBlock(propBlock);
        }
    }
}
