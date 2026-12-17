using JetCombat.Camera;
using JetCombat.Damage;
using JetCombat.VFX;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Attached to each Hardpoint_01..Hardpoint_08 transform.
    /// Mounts 1 weapon mesh/projectile on the pylon once in Awake; when fired, that exact
    /// mounted mesh unparents in the same pose and becomes the live projectile.
    /// For RocketPod slots, mounts a placeholder pod mesh and fires pooled unguided rocket salvos.
    /// </summary>
    public class HardpointController : MonoBehaviour
    {
        [SerializeField] private WeaponLoadoutData loadoutData;
        [SerializeField] private GameObject fallbackOrdnancePrefab;
        [SerializeField] private MissileData defaultMissileData;
        [SerializeField] private RocketData defaultRocketData;
        [SerializeField, Range(0, 7)] private int hardpointIndex;
        [SerializeField] private bool autoDetectIndexFromName = true;

        private OrdnanceProjectile mountedProjectile;
        private OrdnanceProjectile[] rocketPool;
        private int rocketPoolCursor;
        private GameObject rocketPodVisual;
        private GameObject pylonVisual;
        private GameObject explosionVisual;
        private Collider[] jetColliders;
        private Rigidbody jetRigidbody;
        private DamageReceiver damageReceiver;
        private JetCameraController cameraController;
        private Transform visualWeaponChild;
        private Renderer[] visualWeaponRenderers;
        private Transform visualWeaponExhaust;
        private Material runtimeMat;

        private Vector3 mountedLocalPos;
        private Vector3 mountedLocalScale;
        private int remainingOrdnance;
        private int salvoPending;
        private float salvoTimer;

        public WeaponLoadoutData LoadoutData => loadoutData;
        public int HardpointIndex => hardpointIndex;
        public Transform VisualWeaponChild
        {
            get
            {
                if (visualWeaponChild == null) ResolveVisualV2Weapon();
                return visualWeaponChild;
            }
        }

        public HardpointWeaponType WeaponType =>
            loadoutData != null ? loadoutData.GetSlot(hardpointIndex).weaponType : HardpointWeaponType.Empty;

        public MissileData SlotMissileData
        {
            get
            {
                if (loadoutData != null)
                {
                    var slot = loadoutData.GetSlot(hardpointIndex);
                    if (slot.missileData != null) return slot.missileData;
                }
                return defaultMissileData;
            }
        }

        public RocketData SlotRocketData
        {
            get
            {
                if (loadoutData != null)
                {
                    var slot = loadoutData.GetSlot(hardpointIndex);
                    if (slot.rocketData != null) return slot.rocketData;
                }
                return defaultRocketData;
            }
        }

        public bool IsSecondaryWeapon =>
            WeaponType == HardpointWeaponType.HeatSeekingMissile ||
            WeaponType == HardpointWeaponType.RadarMissile ||
            WeaponType == HardpointWeaponType.MissilePlaceholder ||
            WeaponType == HardpointWeaponType.RocketPod ||
            WeaponType == HardpointWeaponType.Bomb;

        public bool IsHeatSeekingMissile =>
            (WeaponType == HardpointWeaponType.HeatSeekingMissile || WeaponType == HardpointWeaponType.MissilePlaceholder) &&
            (SlotMissileData == null || SlotMissileData.guidanceMode == MissileGuidanceMode.Infrared);

        public bool IsRadarGuidedMissile =>
            WeaponType == HardpointWeaponType.RadarMissile ||
            (SlotMissileData != null && SlotMissileData.guidanceMode == MissileGuidanceMode.Radar);

        public int RemainingOrdnance => remainingOrdnance;
        public bool CanFireSecondary =>
            IsSecondaryWeapon && remainingOrdnance > 0 &&
            (WeaponType == HardpointWeaponType.RocketPod ? rocketPool != null && salvoPending == 0 : mountedProjectile != null);

        private void Awake()
        {
            damageReceiver = GetComponentInParent<DamageReceiver>();
            jetRigidbody = GetComponentInParent<Rigidbody>();
            cameraController = FindAnyObjectByType<JetCameraController>();
            if (autoDetectIndexFromName)
            {
                hardpointIndex = ParseIndexFromName(name, hardpointIndex);
            }

            ResolveVisualV2Weapon();

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            runtimeMat = new Material(lit) { name = "Runtime_Hardpoint_URP", color = new Color(0.24f, 0.26f, 0.29f, 1f) };

            BuildMountedWeapon();
        }

        private void ResolveVisualV2Weapon()
        {
            Transform root = damageReceiver != null ? damageReceiver.transform : transform.root;
            Transform v2 = root != null ? root.Find("Visual_V2") : null;
            if (v2 == null) return;

            string childName = hardpointIndex switch
            {
                0 or 1 or 2 or 3 => $"Missile_Heat_{hardpointIndex + 1:00}",
                4 or 5 => $"Missile_Radar_{hardpointIndex + 1:00}",
                6 or 7 => $"Bomb_{hardpointIndex + 1:00}",
                _ => null
            };
            if (string.IsNullOrEmpty(childName)) return;

            visualWeaponChild = v2.Find(childName);
            if (visualWeaponChild != null)
            {
                visualWeaponRenderers = visualWeaponChild.GetComponentsInChildren<Renderer>(true);
                visualWeaponExhaust = visualWeaponChild.Find($"Exhaust_{childName}");
            }
        }

        public void SetMountedVisualVisible(bool visible)
        {
            if (visualWeaponRenderers == null) return;
            for (int i = 0; i < visualWeaponRenderers.Length; i++)
            {
                if (visualWeaponRenderers[i] != null) visualWeaponRenderers[i].enabled = visible;
            }
        }

        public void HideForDetachedWing()
        {
            SetMountedVisualVisible(false);
            remainingOrdnance = 0;
            salvoPending = 0;
            if (mountedProjectile != null) mountedProjectile.SetMeshVisible(false);
            if (rocketPodVisual != null) rocketPodVisual.SetActive(false);
            if (pylonVisual != null) pylonVisual.SetActive(false);
        }

        private void OnEnable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset += ResetOrdnance;
        }

        private void OnDisable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset -= ResetOrdnance;
        }

        private void FixedUpdate()
        {
            if (salvoPending <= 0 || rocketPool == null) return;

            salvoTimer -= Time.fixedDeltaTime;
            if (salvoTimer <= 0f)
            {
                FireSingleRocketFromPod();
                salvoPending--;
                if (salvoPending > 0)
                {
                    RocketData rd = SlotRocketData;
                    salvoTimer = rd != null ? rd.salvoInterval : 0.06f;
                }
            }
        }

        private static int ParseIndexFromName(string objName, int fallback)
        {
            if (string.IsNullOrEmpty(objName) || objName.Length < 2) return fallback;
            string tail = objName.Substring(objName.Length - 2);
            if (int.TryParse(tail, out int num) && num >= 1 && num <= 8) return num - 1;
            return fallback;
        }

        private void BuildMountedWeapon()
        {
            if (loadoutData == null) return;
            HardpointSlotConfig slot = loadoutData.GetSlot(hardpointIndex);
            if (slot.weaponType == HardpointWeaponType.Empty || slot.weaponType == HardpointWeaponType.Gun)
            {
                remainingOrdnance = 0;
                return;
            }

            jetColliders = transform.root != null ? transform.root.GetComponentsInChildren<Collider>(true) : null;
            float scaleMult = Mathf.Clamp(loadoutData.projectileScaleMultiplier, 1f, 4f);

            if (slot.weaponType == HardpointWeaponType.RocketPod)
            {
                BuildRocketPod(slot, scaleMult);
                return;
            }

            GameObject prefab = slot.placeholderPrefab != null ? slot.placeholderPrefab : fallbackOrdnancePrefab;
            GameObject weaponGo;
            if (prefab != null)
            {
                weaponGo = Instantiate(prefab);
                weaponGo.name = $"WP_{hardpointIndex + 1:00}_{slot.weaponType}";
            }
            else
            {
                weaponGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                weaponGo.name = $"WP_{hardpointIndex + 1:00}_{slot.weaponType}";
                weaponGo.GetComponent<MeshRenderer>().sharedMaterial = runtimeMat;
            }

            mountedLocalPos = new Vector3(0f, -0.18f * scaleMult * 0.5f, 0f);
            mountedLocalScale = Vector3.one * scaleMult;

            OrdnanceProjectile proj = weaponGo.GetComponent<OrdnanceProjectile>();
            if (proj == null) proj = weaponGo.AddComponent<OrdnanceProjectile>();
            bool hasTrail = slot.weaponType != HardpointWeaponType.Bomb;
            proj.EnsureTrailSystems(hasTrail);

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material expMat = new Material(unlit) { name = "Runtime_Explosion_URP", color = new Color(1f, 0.55f, 0.12f, 0.85f) };
            explosionVisual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            explosionVisual.name = $"{name}_Explosion";
            Destroy(explosionVisual.GetComponent<Collider>());
            explosionVisual.GetComponent<MeshRenderer>().sharedMaterial = expMat;
            explosionVisual.SetActive(false);
            proj.SetExplosionVisual(explosionVisual);

            if (visualWeaponChild != null)
            {
                mountedLocalPos = Vector3.zero;
                mountedLocalScale = Vector3.one;
                MeshFilter srcMf = visualWeaponChild.GetComponent<MeshFilter>();
                MeshRenderer srcMr = visualWeaponChild.GetComponent<MeshRenderer>();
                if (srcMf != null && srcMr != null)
                {
                    Quaternion localRot = Quaternion.Inverse(transform.rotation) * visualWeaponChild.rotation;
                    proj.SetVisualFromHardpointChild(srcMf.sharedMesh, srcMr.sharedMaterials, localRot, visualWeaponChild.lossyScale);
                }
            }

            proj.SetLoadoutContext(loadoutData, cameraController);
            proj.MountOnPylon(transform, mountedLocalPos, Quaternion.identity, mountedLocalScale);
            if (visualWeaponChild != null)
            {
                proj.SetMeshVisible(false);
                SetMountedVisualVisible(true);
            }

            mountedProjectile = proj;
            remainingOrdnance = 1;
            EnsurePylonVisual(slot.weaponType == HardpointWeaponType.Bomb);
            SetMountedVisualVisible(remainingOrdnance > 0);
        }

        private void EnsurePylonVisual(bool isBomb)
        {
            if (pylonVisual != null) return;
            pylonVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pylonVisual.name = $"Pylon_{hardpointIndex + 1:00}";
            Collider c = pylonVisual.GetComponent<Collider>();
            if (c != null) Destroy(c);
            pylonVisual.transform.SetParent(transform, false);

            Vector3 pylonScale = isBomb ? new Vector3(0.11f, 0.24f, 0.95f) : new Vector3(0.07f, 0.18f, 1.35f);
            Vector3 pylonOffset = new Vector3(0f, 0.08f, 0f);
            if (visualWeaponChild != null)
            {
                Vector3 localWeaponPos = transform.InverseTransformPoint(visualWeaponChild.position);
                pylonOffset = new Vector3(localWeaponPos.x, localWeaponPos.y + pylonScale.y * 0.65f, localWeaponPos.z);
            }
            pylonVisual.transform.localPosition = pylonOffset;
            pylonVisual.transform.localRotation = Quaternion.identity;
            pylonVisual.transform.localScale = pylonScale;

            MeshRenderer mr = pylonVisual.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = runtimeMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private void BuildRocketPod(HardpointSlotConfig slot, float scaleMult)
        {
            mountedLocalPos = new Vector3(0f, -0.22f, 0f);
            mountedLocalScale = new Vector3(0.32f, 0.95f, 0.32f);

            rocketPodVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rocketPodVisual.name = $"WP_{hardpointIndex + 1:00}_RocketPod";
            Destroy(rocketPodVisual.GetComponent<Collider>());
            rocketPodVisual.transform.SetParent(transform, false);
            rocketPodVisual.transform.localPosition = mountedLocalPos;
            rocketPodVisual.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            rocketPodVisual.transform.localScale = mountedLocalScale;
            rocketPodVisual.GetComponent<MeshRenderer>().sharedMaterial = runtimeMat;

            RocketData rd = SlotRocketData;
            int salvoCount = rd != null ? Mathf.Clamp(rd.salvoCount, 4, 8) : 6;
            int poolSize = rd != null ? Mathf.Max(salvoCount, rd.poolSizePerPod) : 8;
            rocketPool = new OrdnanceProjectile[poolSize];

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material expMat = new Material(unlit) { name = "Runtime_RocketExp_URP", color = new Color(1f, 0.55f, 0.12f, 0.85f) };

            GameObject poolRoot = new GameObject($"{name}_RocketPool");
            for (int i = 0; i < poolSize; i++)
            {
                GameObject rGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                rGo.name = $"Rocket_{hardpointIndex + 1:00}_{i}";
                rGo.transform.SetParent(poolRoot.transform, false);
                rGo.transform.localScale = new Vector3(0.14f, 0.55f, 0.14f) * (scaleMult * 0.7f);
                rGo.GetComponent<MeshRenderer>().sharedMaterial = runtimeMat;
                var rb = rGo.AddComponent<Rigidbody>();
                rb.mass = 8f;

                var exp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                exp.name = $"{rGo.name}_Exp";
                Destroy(exp.GetComponent<Collider>());
                exp.GetComponent<MeshRenderer>().sharedMaterial = expMat;
                exp.SetActive(false);

                OrdnanceProjectile proj = rGo.AddComponent<OrdnanceProjectile>();
                proj.EnsureTrailSystems(true, false);
                proj.SetExplosionVisual(exp);
                rGo.SetActive(false);
                rocketPool[i] = proj;
            }

            remainingOrdnance = salvoCount;
        }

        public bool TryFireOrdnance(
            Vector3 inheritedVelocity,
            HeatSource lockedIrTarget = null,
            RadarTarget lockedRadarTarget = null,
            RadarSeeker radarSeeker = null)
        {
            if (!CanFireSecondary) return false;

            if (WeaponType == HardpointWeaponType.RocketPod)
            {
                RocketData rd = SlotRocketData;
                int count = rd != null ? Mathf.Clamp(rd.salvoCount, 4, 8) : 6;
                int toFire = Mathf.Min(remainingOrdnance, count);
                if (toFire <= 0) return false;

                FireSingleRocketFromPod();
                salvoPending = toFire - 1;
                salvoTimer = rd != null ? rd.salvoInterval : 0.06f;
                return true;
            }

            remainingOrdnance = 0;
            SetMountedVisualVisible(false);
            if (visualWeaponChild != null)
            {
                mountedProjectile.transform.SetPositionAndRotation(visualWeaponChild.position, transform.rotation);
                if (visualWeaponExhaust != null)
                {
                    Vector3 localOffset = Quaternion.Inverse(transform.rotation) * (visualWeaponExhaust.position - visualWeaponChild.position);
                    mountedProjectile.SetTrailLocalOffset(localOffset);
                }
            }

            bool isBomb = WeaponType == HardpointWeaponType.Bomb;
            HeatSource irTarget = IsHeatSeekingMissile ? lockedIrTarget : null;
            RadarTarget radTarget = IsRadarGuidedMissile ? lockedRadarTarget : null;
            RadarSeeker datalink = IsRadarGuidedMissile ? radarSeeker : null;
            mountedProjectile.SetLoadoutContext(loadoutData, cameraController);
            mountedProjectile.Launch(inheritedVelocity, jetColliders, SlotMissileData, irTarget, isBomb, radTarget, datalink);
            ApplyLaunchFeedback(isBomb ? 1.35f : 1f);
            return true;
        }

        private void ApplyLaunchFeedback(float multiplier)
        {
            float impulse = loadoutData != null ? loadoutData.launchImpulse * multiplier : 450f * multiplier;
            if (jetRigidbody != null && !jetRigidbody.isKinematic && impulse > 0.01f)
            {
                Vector3 kick = (-transform.up * 0.35f - transform.forward) * impulse;
                jetRigidbody.AddForceAtPosition(kick, transform.position, ForceMode.Impulse);
            }
            if (cameraController != null && loadoutData != null && loadoutData.launchShakeIntensity > 0.001f)
            {
                cameraController.TriggerShake(loadoutData.launchShakeIntensity * multiplier, loadoutData.launchShakeDuration);
            }
            Vector3 railPos = pylonVisual != null ? pylonVisual.transform.position : transform.position;
            VFXPoolManager.PlayOneShot(VfxType.GunSmoke, railPos, Quaternion.LookRotation(-transform.forward, Vector3.up), 0.85f);
        }

        private void FireSingleRocketFromPod()
        {
            if (rocketPool == null || remainingOrdnance <= 0) return;
            remainingOrdnance--;

            RocketData rd = SlotRocketData;
            float spread = rd != null ? rd.spreadAngleDeg : 1.8f;
            float yawOff = Random.Range(-spread, spread);
            float pitchOff = Random.Range(-spread, spread);
            Quaternion rot = transform.rotation * Quaternion.Euler(pitchOff, yawOff, 0f);
            Vector3 spawnPos = transform.position + transform.TransformDirection(mountedLocalPos) + transform.forward * 1.1f;
            Vector3 jetVel = jetRigidbody != null ? jetRigidbody.linearVelocity : Vector3.zero;

            OrdnanceProjectile proj = rocketPool[rocketPoolCursor];
            rocketPoolCursor = (rocketPoolCursor + 1) % rocketPool.Length;
            if (proj != null)
            {
                proj.LaunchRocket(spawnPos, rot, jetVel, jetColliders, rd);
            }
        }

        public void ResetOrdnance()
        {
            salvoPending = 0;
            salvoTimer = 0f;

            if (WeaponType == HardpointWeaponType.RocketPod)
            {
                RocketData rd = SlotRocketData;
                remainingOrdnance = rd != null ? Mathf.Clamp(rd.salvoCount, 4, 8) : 6;
                if (rocketPool != null)
                {
                    for (int i = 0; i < rocketPool.Length; i++)
                    {
                        if (rocketPool[i] != null) rocketPool[i].gameObject.SetActive(false);
                    }
                }
                return;
            }

            if (mountedProjectile == null) return;
            if (pylonVisual != null) pylonVisual.SetActive(true);
            mountedProjectile.MountOnPylon(transform, mountedLocalPos, Quaternion.identity, mountedLocalScale);
            remainingOrdnance = IsSecondaryWeapon ? 1 : 0;
            if (visualWeaponChild != null)
            {
                mountedProjectile.SetMeshVisible(false);
            }
            SetMountedVisualVisible(remainingOrdnance > 0);
        }
    }
}
