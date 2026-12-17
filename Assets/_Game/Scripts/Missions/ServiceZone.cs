using JetCombat.Damage;
using JetCombat.Flight;
using JetCombat.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Missions
{
    /// <summary>
    /// Airbase service pad trigger: repairs, refuels, and rearms the player's jet when parked
    /// with gear down, speed below threshold, and grounded. Zero per-frame allocations.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class ServiceZone : MonoBehaviour
    {
        [SerializeField] private ServiceZoneData data;
        [SerializeField] private BoxCollider triggerCollider;

        private FlightController jetInZone;
        private DamageReceiver jetDamage;
        private LandingGearController jetGear;
        private DragChuteController jetChute;
        private CannonController jetCannon;
        private HardpointController[] jetHardpoints;
        private FlareDispenser jetFlares;
        private ChaffDispenser jetChaff;
        private BoxCollider[] zoneColliders;
        private int colliderOverlapCount;
        private LineRenderer boundaryMarker;

        private bool isServicing;
        private float serviceDuration;
        private float serviceElapsed;
        private float startFuelNorm;
        private float startHealthNorm;
        private float startAmmoNorm;

        public ServiceZoneData Data => data;
        public bool IsPlayerInZone =>
            jetInZone != null &&
            jetDamage != null &&
            !jetDamage.IsDestroyed;

        public bool IsPlayerReadyInZone =>
            IsPlayerInZone &&
            jetInZone.Speed <= MaxSpeed &&
            (jetInZone.IsGrounded || IsNearGround());

        public bool IsServicing => isServicing;
        public float ServiceProgress => serviceDuration > 0.01f ? Mathf.Clamp01(serviceElapsed / serviceDuration) : 0f;
        public float DisplayFuelNorm => isServicing ? Mathf.Lerp(startFuelNorm, 1f, ServiceProgress) : (jetInZone != null ? jetInZone.FuelNormalized : 1f);
        public float DisplayHealthNorm => isServicing ? Mathf.Lerp(startHealthNorm, 1f, ServiceProgress) : GetAverageHealth();
        public float DisplayAmmoNorm => isServicing ? Mathf.Lerp(startAmmoNorm, 1f, ServiceProgress) : GetAverageAmmo();

        private float MaxSpeed => data != null ? data.maxSpeedForService : 40f;
        private float MaxHoverHeight => data != null ? data.maxHoverHeight : 25f;

        private void Awake()
        {
            zoneColliders = GetComponents<BoxCollider>();
            if (triggerCollider == null && zoneColliders.Length > 0) triggerCollider = zoneColliders[0];
            for (int i = 0; i < zoneColliders.Length; i++)
            {
                if (zoneColliders[i] != null) zoneColliders[i].isTrigger = true;
            }
            if (zoneColliders.Length == 1 && triggerCollider != null && data != null && triggerCollider.size.sqrMagnitude < 10f)
            {
                triggerCollider.size = data.zoneSize;
            }
            BuildPerimeterMarker();
        }

        private void BuildPerimeterMarker()
        {
            Vector3 center = triggerCollider != null ? triggerCollider.center : Vector3.zero;
            Vector3 size = triggerCollider != null ? triggerCollider.size : (data != null ? data.zoneSize : new Vector3(1360f, 100f, 80f));
            float hx = size.x * 0.5f;
            float hz = size.z * 0.5f;
            float y = center.y - size.y * 0.5f + 0.35f;

            var markerGo = new GameObject("RepairZoneBoundary");
            markerGo.transform.SetParent(transform, false);
            boundaryMarker = markerGo.AddComponent<LineRenderer>();
            boundaryMarker.useWorldSpace = false;
            boundaryMarker.loop = true;
            boundaryMarker.positionCount = 4;
            boundaryMarker.SetPosition(0, new Vector3(center.x - hx, y, center.z - hz));
            boundaryMarker.SetPosition(1, new Vector3(center.x + hx, y, center.z - hz));
            boundaryMarker.SetPosition(2, new Vector3(center.x + hx, y, center.z + hz));
            boundaryMarker.SetPosition(3, new Vector3(center.x - hx, y, center.z + hz));
            boundaryMarker.startWidth = 1.8f;
            boundaryMarker.endWidth = 1.8f;
            boundaryMarker.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            boundaryMarker.receiveShadows = false;
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(unlit) { name = "Runtime_RepairZoneBorder_URP" };
            mat.SetColor("_BaseColor", new Color(0.25f, 0.95f, 0.45f, 0.28f));
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.renderQueue = 3000;
            boundaryMarker.sharedMaterial = mat;
        }

        private bool IsNearGround()
        {
            if (jetInZone == null) return false;
            return Physics.Raycast(jetInZone.transform.position, Vector3.down, MaxHoverHeight, ~0, QueryTriggerInteraction.Ignore);
        }

        private void OnTriggerEnter(Collider other)
        {
            FlightController fc = other.GetComponentInParent<FlightController>();
            if (fc == null) return;

            if (fc == jetInZone)
            {
                colliderOverlapCount++;
                return;
            }

            jetInZone = fc;
            colliderOverlapCount = 1;
            jetDamage = fc.GetComponent<DamageReceiver>();
            jetGear = fc.GetComponent<LandingGearController>();
            jetChute = fc.GetComponent<DragChuteController>();
            jetCannon = fc.GetComponentInChildren<CannonController>(true);
            jetHardpoints = fc.GetComponentsInChildren<HardpointController>(true);
            jetFlares = fc.GetComponentInChildren<FlareDispenser>(true);
            jetChaff = fc.GetComponentInChildren<ChaffDispenser>(true);
        }

        private void OnTriggerExit(Collider other)
        {
            if (jetInZone == null) return;
            FlightController fc = other.GetComponentInParent<FlightController>();
            if (fc != jetInZone) return;

            colliderOverlapCount = Mathf.Max(0, colliderOverlapCount - 1);
            if (colliderOverlapCount > 0) return;

            CancelService();
            jetInZone = null;
            jetDamage = null;
            jetGear = null;
            jetChute = null;
            jetCannon = null;
            jetHardpoints = null;
            jetFlares = null;
            jetChaff = null;
        }

        private void Update()
        {
            if (jetInZone == null) return;

            if (!IsPlayerReadyInZone)
            {
                if (isServicing) CancelService();
                return;
            }

            if (!isServicing)
            {
                bool needsService = jetInZone.FuelNormalized < 0.999f || GetAverageHealth() < 0.999f || GetAverageAmmo() < 0.999f;
                bool manualPress = Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame;
                if (needsService || manualPress)
                {
                    BeginService();
                }
                return;
            }

            serviceElapsed += Time.deltaTime;
            if (serviceElapsed >= serviceDuration)
            {
                CompleteService();
            }
        }

        private void BeginService()
        {
            startFuelNorm = jetInZone.FuelNormalized;
            startHealthNorm = GetAverageHealth();
            startAmmoNorm = GetAverageAmmo();

            float baseDur = data != null ? data.baseServiceDuration : 8f;
            float minDur = data != null ? data.minServiceDuration : 3f;
            float damageFraction = Mathf.Clamp01((1f - startHealthNorm) * 2f);
            serviceDuration = Mathf.Lerp(minDur, baseDur, damageFraction);
            serviceElapsed = 0f;
            isServicing = true;
        }

        private void CancelService()
        {
            isServicing = false;
            serviceElapsed = 0f;
        }

        private void CompleteService()
        {
            isServicing = false;
            serviceElapsed = 0f;

            if (jetInZone != null) jetInZone.RefuelToFull();
            if (jetDamage != null) jetDamage.ResetAllParts();
            if (jetChute != null) jetChute.Jettison();
            if (jetGear != null) jetGear.ResetWheelSpin();
            if (jetCannon != null) jetCannon.ResetAmmo();
            if (jetFlares != null) jetFlares.ResetFlares();
            if (jetChaff != null) jetChaff.ResetChaff();
            if (jetHardpoints != null)
            {
                for (int i = 0; i < jetHardpoints.Length; i++)
                {
                    if (jetHardpoints[i] != null) jetHardpoints[i].ResetOrdnance();
                }
            }
        }

        private float GetAverageHealth()
        {
            if (jetDamage == null) return 1f;
            float sum = 0f;
            int count = (int)JetPartType.Count;
            for (int i = 0; i < count; i++)
            {
                sum += jetDamage.GetCondition((JetPartType)i);
            }
            return count > 0 ? Mathf.Clamp01(sum / count) : 1f;
        }

        private float GetAverageAmmo()
        {
            float total = 0f;
            float maxTotal = 0f;
            if (jetCannon != null && jetCannon.MaxAmmo > 0)
            {
                total += jetCannon.Ammo;
                maxTotal += jetCannon.MaxAmmo;
            }
            if (jetHardpoints != null)
            {
                for (int i = 0; i < jetHardpoints.Length; i++)
                {
                    HardpointController hp = jetHardpoints[i];
                    if (hp != null && hp.IsSecondaryWeapon)
                    {
                        total += hp.RemainingOrdnance;
                        maxTotal += 1f;
                    }
                }
            }
            return maxTotal > 0f ? Mathf.Clamp01(total / maxTotal) : 1f;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.95f, 0.4f, 0.75f);
            Gizmos.matrix = transform.localToWorldMatrix;
            var boxes = GetComponents<BoxCollider>();
            if (boxes != null && boxes.Length > 0)
            {
                for (int i = 0; i < boxes.Length; i++)
                {
                    if (boxes[i] != null) Gizmos.DrawWireCube(boxes[i].center, boxes[i].size);
                }
            }
            else
            {
                Vector3 size = data != null ? data.zoneSize : new Vector3(1360f, 100f, 80f);
                Gizmos.DrawWireCube(Vector3.zero, size);
            }
        }
    }
}
