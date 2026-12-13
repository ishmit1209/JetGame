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

        private bool isServicing;
        private float serviceDuration;
        private float serviceElapsed;
        private float startFuelNorm;
        private float startHealthNorm;
        private float startAmmoNorm;

        public ServiceZoneData Data => data;
        public bool IsPlayerReadyInZone =>
            jetInZone != null &&
            jetDamage != null &&
            !jetDamage.IsDestroyed &&
            jetInZone.GearDeployed &&
            jetInZone.IsGrounded &&
            jetInZone.Speed <= MaxSpeed;

        public bool IsServicing => isServicing;
        public float ServiceProgress => serviceDuration > 0.01f ? Mathf.Clamp01(serviceElapsed / serviceDuration) : 0f;
        public float DisplayFuelNorm => isServicing ? Mathf.Lerp(startFuelNorm, 1f, ServiceProgress) : (jetInZone != null ? jetInZone.FuelNormalized : 1f);
        public float DisplayHealthNorm => isServicing ? Mathf.Lerp(startHealthNorm, 1f, ServiceProgress) : GetAverageHealth();
        public float DisplayAmmoNorm => isServicing ? Mathf.Lerp(startAmmoNorm, 1f, ServiceProgress) : GetAverageAmmo();

        private float MaxSpeed => data != null ? data.maxSpeedForService : 5f;

        private void Awake()
        {
            if (triggerCollider == null) triggerCollider = GetComponent<BoxCollider>();
            if (triggerCollider != null)
            {
                triggerCollider.isTrigger = true;
                if (data != null) triggerCollider.size = data.zoneSize;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            FlightController fc = other.GetComponentInParent<FlightController>();
            if (fc == null || fc == jetInZone) return;

            jetInZone = fc;
            jetDamage = fc.GetComponent<DamageReceiver>();
            jetGear = fc.GetComponent<LandingGearController>();
            jetChute = fc.GetComponent<DragChuteController>();
            jetCannon = fc.GetComponentInChildren<CannonController>(true);
            jetHardpoints = fc.GetComponentsInChildren<HardpointController>(true);
        }

        private void OnTriggerExit(Collider other)
        {
            if (jetInZone == null) return;
            FlightController fc = other.GetComponentInParent<FlightController>();
            if (fc == jetInZone && !other.transform.IsChildOf(jetInZone.transform))
            {
                return;
            }
            if (fc == jetInZone)
            {
                CancelService();
                jetInZone = null;
                jetDamage = null;
                jetGear = null;
                jetChute = null;
                jetCannon = null;
                jetHardpoints = null;
            }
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
                if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame)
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
            Vector3 size = data != null ? data.zoneSize : (triggerCollider != null ? triggerCollider.size : new Vector3(45f, 10f, 55f));
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, size);
        }
    }
}
