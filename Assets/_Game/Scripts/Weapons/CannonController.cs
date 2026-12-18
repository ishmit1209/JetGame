using JetCombat.Camera;
using JetCombat.Damage;
using JetCombat.VFX;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled Muzzle cannon controller shared by player and AI aircraft.
    /// Zero per-frame allocations; fires fast raycast-swept projectiles with tracers every Nth round.
    /// </summary>
    public class CannonController : MonoBehaviour
    {
        private struct ProjectileSlot
        {
            public bool active;
            public bool isTracer;
            public Vector3 position;
            public Vector3 velocity;
            public float age;
            public float distanceTravelled;
            public GameObject tracerVisual;
        }

        [SerializeField] private CannonData cannonData;
        [SerializeField] private GameObject tracerPrefab;
        [SerializeField] private Transform muzzleTransform;
        [SerializeField] private Rigidbody jetRigidbody;
        [SerializeField] private DamageReceiver damageReceiver;
        [SerializeField] private JetCameraController cameraController;

        private ProjectileSlot[] pool;
        private int poolCursor;
        private float fireCooldown;
        private int shotsFiredCount;
        private bool isFiring;
        private Material runtimeTracerMat;
        private Mesh sharedCubeMesh;
        private string damageSourceReason;
        private string damageSourceObject;
        private float spreadOverrideDeg = -1f;
        private float energyOverride = -1f;
        private float fireRateMultiplier = 1f;
        private float gunSmokeEmissionRate;

        public float GunSmokeEmissionRate => gunSmokeEmissionRate;

        public void SetExternalOverrides(float spreadDeg, float dmgEnergy, float rateMult)
        {
            spreadOverrideDeg = spreadDeg;
            energyOverride = dmgEnergy;
            fireRateMultiplier = rateMult > 0.05f ? rateMult : 1f;
        }

        public void SetDamageSource(string reason, string sourceObj)
        {
            damageSourceReason = reason;
            damageSourceObject = sourceObj;
        }

        public CannonData Data => cannonData;
        public Transform MuzzleTransform => muzzleTransform;
        public int Ammo { get; private set; }
        public int MaxAmmo => cannonData != null ? cannonData.maxAmmo : 600;
        public bool IsFiring => isFiring && Ammo > 0 && (damageReceiver == null || !damageReceiver.IsDestroyed);

        private void Awake()
        {
            if (jetRigidbody == null) jetRigidbody = GetComponent<Rigidbody>();
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            bool isLocalPlayer = GetComponentInParent<JetCombat.Input.PlayerJetInput>() != null &&
                                 GetComponentInParent<JetCombat.Enemies.GroundEnemyVehicle>() == null &&
                                 GetComponentInParent<AiJetPilot>() == null;
            if (isLocalPlayer && cameraController == null)
            {
                cameraController = FindAnyObjectByType<JetCameraController>();
            }
            else if (!isLocalPlayer)
            {
                cameraController = null;
            }
            if (muzzleTransform == null) ResolveMuzzle();

            Ammo = MaxAmmo;
            BuildPool();
        }

        private void OnEnable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset += ResetAmmo;
        }

        private void OnDisable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset -= ResetAmmo;
            isFiring = false;
        }

        public void SetFiring(bool firing)
        {
            isFiring = firing;
        }

        public void ResetAmmo()
        {
            Ammo = MaxAmmo;
            fireCooldown = 0f;
            shotsFiredCount = 0;
            if (pool != null)
            {
                for (int i = 0; i < pool.Length; i++)
                {
                    pool[i].active = false;
                    if (pool[i].tracerVisual != null) pool[i].tracerVisual.SetActive(false);
                }
            }
        }

        private void ResolveMuzzle()
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Muzzle")
                {
                    muzzleTransform = t;
                    return;
                }
            }
            muzzleTransform = transform;
        }

        private void BuildPool()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            runtimeTracerMat = new Material(unlit) { name = "Runtime_Tracer_URP", color = new Color(1f, 0.78f, 0.22f, 1f) };

            GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sharedCubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);

            int size = cannonData != null ? Mathf.Clamp(cannonData.poolSize, 16, 200) : 40;
            pool = new ProjectileSlot[size];

            GameObject poolRoot = new GameObject($"{name}_BulletPool");
            for (int i = 0; i < size; i++)
            {
                GameObject tracer;
                if (tracerPrefab != null)
                {
                    tracer = Instantiate(tracerPrefab, poolRoot.transform, false);
                    tracer.name = $"Tracer_{i}";
                }
                else
                {
                    tracer = new GameObject($"Tracer_{i}");
                    tracer.transform.SetParent(poolRoot.transform, false);
                    tracer.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
                    MeshRenderer mr = tracer.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.sharedMaterial = runtimeTracerMat;
                    tracer.transform.localScale = new Vector3(0.08f, 0.08f, 3.2f);
                }
                tracer.SetActive(false);

                pool[i].tracerVisual = tracer;
            }
        }

        private void Update()
        {
            if (cannonData == null) return;

            float dt = Time.deltaTime;
            fireCooldown = Mathf.Max(0f, fireCooldown - dt);

            bool canFire = isFiring && Ammo > 0 && (damageReceiver == null || !damageReceiver.IsDestroyed);
            float rpm = Mathf.Max(cannonData.roundsPerMinute * fireRateMultiplier, 60f);
            float targetSmokeRate = canFire ? (rpm / 60f) / 3f : 0f;
            gunSmokeEmissionRate = Mathf.MoveTowards(gunSmokeEmissionRate, targetSmokeRate, dt * 30f);

            if (canFire && fireCooldown <= 0f)
            {
                FireOneRound();
                fireCooldown = 60f / rpm;
            }

            StepProjectiles(dt);
        }

        private void FireOneRound()
        {
            Transform muzzle = muzzleTransform != null ? muzzleTransform : transform;
            Vector3 dir = muzzle.forward;

            float spread = spreadOverrideDeg >= 0f ? spreadOverrideDeg : cannonData.spreadDegrees;
            if (spread > 0.001f)
            {
                Vector2 rand = Random.insideUnitCircle * spread;
                dir = (muzzle.rotation * Quaternion.Euler(rand.x, rand.y, 0f)) * Vector3.forward;
            }

            Vector3 jetVel = jetRigidbody != null ? jetRigidbody.linearVelocity : Vector3.zero;
            Vector3 projVel = jetVel + dir * cannonData.muzzleSpeed;

            Ammo--;
            shotsFiredCount++;
            bool isTracer = (shotsFiredCount % Mathf.Max(1, cannonData.tracerInterval)) == 0;
            VFXPoolManager.PlayOneShot(VfxType.MuzzleFlash, muzzle.position, muzzle.rotation, 1f);
            if ((shotsFiredCount % 3) == 0)
            {
                Quaternion smokeRot = Quaternion.LookRotation(-muzzle.forward, Vector3.up);
                VFXPoolManager.PlayOneShot(VfxType.GunSmoke, muzzle.position, smokeRot, 1f);
            }
            if (jetRigidbody != null && !jetRigidbody.isKinematic && cannonData.recoilPitchImpulse > 0.01f)
            {
                jetRigidbody.AddRelativeTorque(new Vector3(-cannonData.recoilPitchImpulse, Random.Range(-4f, 4f), 0f), ForceMode.Impulse);
            }
            if (cameraController != null && cannonData.recoilShakeIntensity > 0.001f)
            {
                cameraController.TriggerShake(cannonData.recoilShakeIntensity, cannonData.recoilShakeDuration);
            }

            ref ProjectileSlot slot = ref pool[poolCursor];
            poolCursor = (poolCursor + 1) % pool.Length;

            slot.active = true;
            slot.isTracer = isTracer;
            slot.position = muzzle.position;
            slot.velocity = projVel;
            slot.age = 0f;
            slot.distanceTravelled = 0f;

            if (slot.tracerVisual != null)
            {
                if (isTracer)
                {
                    slot.tracerVisual.transform.SetPositionAndRotation(slot.position, Quaternion.LookRotation(dir));
                    slot.tracerVisual.SetActive(true);
                }
                else
                {
                    slot.tracerVisual.SetActive(false);
                }
            }
        }

        private void StepProjectiles(float dt)
        {
            if (pool == null || dt <= 0f) return;

            float maxLife = cannonData.bulletLifetime;
            float maxDist = cannonData.maxRange;

            for (int i = 0; i < pool.Length; i++)
            {
                if (!pool[i].active) continue;

                ref ProjectileSlot slot = ref pool[i];
                slot.age += dt;
                if (slot.age >= maxLife || slot.distanceTravelled >= maxDist)
                {
                    DeactivateSlot(ref slot);
                    continue;
                }

                if (cannonData.gravityScale > 0.001f)
                {
                    slot.velocity += Physics.gravity * (cannonData.gravityScale * dt);
                }

                Vector3 step = slot.velocity * dt;
                float stepLen = step.magnitude;
                if (stepLen <= 0.0001f) continue;

                if (Physics.Raycast(slot.position, step / stepLen, out RaycastHit hit, stepLen, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!hit.collider.transform.IsChildOf(transform))
                    {
                        HandleHit(hit, slot.velocity);
                        DeactivateSlot(ref slot);
                        continue;
                    }
                }

                slot.position += step;
                slot.distanceTravelled += stepLen;
                if (slot.isTracer && slot.tracerVisual != null)
                {
                    slot.tracerVisual.transform.SetPositionAndRotation(slot.position, Quaternion.LookRotation(slot.velocity));
                }
            }
        }

        private void HandleHit(in RaycastHit hit, Vector3 bulletVelocity)
        {
            float speed = bulletVelocity.magnitude;
            float energy = energyOverride > 0f
                ? energyOverride
                : 0.5f * cannonData.bulletMassKg * speed * speed * cannonData.damageEnergyScale;

            var hb = hit.collider.GetComponent<JetPartHitbox>();
            if (hb != null && hb.Receiver != null)
            {
                VFXPoolManager.PlayBulletImpact(hit.point, hit.normal, true);
                if (!UnitTeam.AreHostile(this, hb.Receiver)) return;
                float partMult = hb.PartType == JetPartType.Engine || hb.PartType == JetPartType.Fuselage ? 1.25f : 1.0f;
                hb.Receiver.ApplyHitDamage(hb.PartType, hit.point, energy * partMult, -1f, damageSourceReason, damageSourceObject);
                return;
            }

            var dr = hit.collider.GetComponentInParent<DamageReceiver>();
            if (dr != null)
            {
                VFXPoolManager.PlayBulletImpact(hit.point, hit.normal, true);
                if (!UnitTeam.AreHostile(this, dr)) return;
                dr.ApplyHitDamage(JetPartType.Fuselage, hit.point, energy, -1f, damageSourceReason, damageSourceObject);
                return;
            }

            var target = hit.collider.GetComponentInParent<GroundTarget>();
            if (target != null)
            {
                VFXPoolManager.PlayBulletImpact(hit.point, hit.normal, target.IsArmored);
                if (!UnitTeam.AreHostile(this, target)) return;
                target.ApplyCannonDamage(energy);
                return;
            }

            bool isHardSurface = hit.collider.GetComponent<Terrain>() == null;
            VFXPoolManager.PlayBulletImpact(hit.point, hit.normal, isHardSurface);
        }

        private static void DeactivateSlot(ref ProjectileSlot slot)
        {
            slot.active = false;
            if (slot.tracerVisual != null) slot.tracerVisual.SetActive(false);
        }
    }
}
