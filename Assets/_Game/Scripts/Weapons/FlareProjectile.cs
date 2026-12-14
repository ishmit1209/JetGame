using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled countermeasure flare projectile: inherits jet velocity, arcs under gravity/drag,
    /// renders a pulsing additive sprite + halo with a thin white smoke TrailRenderer,
    /// and advertises a decaying HeatSource (~5s) to decoy IR missiles.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(HeatSource))]
    public class FlareProjectile : MonoBehaviour
    {
        private Rigidbody rb;
        private HeatSource heatSource;
        private Transform coreSprite;
        private Transform haloSprite;
        private TrailRenderer smokeTrail;
        private UnityEngine.Camera cachedCam;

        private float burnTimer;
        private float totalBurnDuration = 5f;
        private float initialHeat = 260f;
        private float baseCoreSize = 1.3f;
        private float baseHaloSize = 3.2f;
        private float pulseSeed;

        private void Awake()
        {
            EnsureComponents();
            pulseSeed = Random.Range(0f, 6.283f);
        }

        private void EnsureComponents()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (heatSource == null) heatSource = GetComponent<HeatSource>();
        }

        public void SetVisualReferences(Transform core, Transform halo, TrailRenderer trail)
        {
            coreSprite = core;
            haloSprite = halo;
            smokeTrail = trail;
        }

        public void Launch(Vector3 spawnPos, Vector3 inheritedVelocity, Vector3 ejectVelocity, FlareData data, bool lowQuality = false)
        {
            gameObject.SetActive(true);
            EnsureComponents();

            totalBurnDuration = data != null ? Mathf.Max(0.5f, data.burnDuration) : 5f;
            burnTimer = totalBurnDuration;
            initialHeat = data != null ? data.heatValue : 260f;
            baseCoreSize = data != null ? data.coreSpriteSize : 1.3f;
            baseHaloSize = data != null ? data.haloSpriteSize : 3.2f;
            float damping = data != null ? data.linearDamping : 1.15f;

            transform.position = spawnPos;
            if (rb != null)
            {
                rb.useGravity = true;
                rb.linearDamping = damping;
                rb.position = spawnPos;
                rb.linearVelocity = inheritedVelocity + ejectVelocity;
                rb.angularVelocity = Vector3.zero;
            }

            if (heatSource != null)
            {
                heatSource.Configure(initialHeat, true, rb, null);
            }

            if (coreSprite != null) coreSprite.localScale = Vector3.one * baseCoreSize;
            if (haloSprite != null) haloSprite.localScale = Vector3.one * baseHaloSize;

            if (smokeTrail != null)
            {
                smokeTrail.time = data != null
                    ? (lowQuality ? data.lowQualityTrailDuration : data.smokeTrailDuration)
                    : (lowQuality ? 1.8f : 5.0f);
                smokeTrail.Clear();
                smokeTrail.emitting = true;
            }
        }

        private void OnDisable()
        {
            if (smokeTrail != null) smokeTrail.emitting = false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            burnTimer -= dt;
            if (burnTimer <= 0f)
            {
                if (smokeTrail != null) smokeTrail.emitting = false;
                gameObject.SetActive(false);
                return;
            }

            float lifeFrac = Mathf.Clamp01(burnTimer / totalBurnDuration);
            if (heatSource != null)
            {
                heatSource.SetHeatValue(initialHeat * Mathf.Pow(lifeFrac, 0.75f));
            }

            float elapsed = totalBurnDuration - burnTimer;
            float pulse = 1f + 0.14f * Mathf.Sin(elapsed * 38f + pulseSeed);
            float shrink = Mathf.Clamp01(burnTimer / 0.85f);

            if (cachedCam == null || !cachedCam.isActiveAndEnabled) cachedCam = UnityEngine.Camera.main;
            if (cachedCam != null)
            {
                Quaternion billRot = cachedCam.transform.rotation;
                if (coreSprite != null) coreSprite.rotation = billRot;
                if (haloSprite != null) haloSprite.rotation = billRot;
            }

            if (coreSprite != null) coreSprite.localScale = Vector3.one * (baseCoreSize * pulse * shrink);
            if (haloSprite != null) haloSprite.localScale = Vector3.one * (baseHaloSize * (0.95f + 0.1f * pulse) * shrink);
        }
    }
}
