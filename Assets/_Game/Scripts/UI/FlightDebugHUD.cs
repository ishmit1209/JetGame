using System.Text;
using JetCombat.Flight;
using JetCombat.VFX;
using JetCombat.Weapons;
using TMPro;
using UnityEngine;

namespace JetCombat.UI
{
    /// <summary>
    /// Displays real-time flight telemetry and VFX emission rates from FlightController on screen.
    /// </summary>
    public class FlightDebugHUD : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private WingVapourController vapourController;
        [SerializeField] private CannonController cannonController;
        [SerializeField] private TMP_Text readoutText;

        private readonly StringBuilder sb = new StringBuilder(320);

        private void Awake()
        {
            if (flightController != null)
            {
                if (vapourController == null) vapourController = flightController.GetComponentInChildren<WingVapourController>();
                if (cannonController == null) cannonController = flightController.GetComponentInChildren<CannonController>();
            }
        }

        private void Update()
        {
            if (flightController == null || readoutText == null) return;

            sb.Clear();
            float speedKmh = flightController.Speed * 3.6f;
            sb.AppendFormat("SPD : {0:0.0} m/s ({1:0} km/h)\n", flightController.Speed, speedKmh);
            sb.AppendFormat("ALT : {0:0.0} m\n", flightController.Altitude);
            sb.AppendFormat("THR : {0:0}%{1}\n", flightController.Throttle * 100f,
                flightController.AfterburnerActive ? " [AB]" : string.Empty);
            sb.AppendFormat("G   : {0:0.00} G | AoA : {1:0.0}°{2} | MCH : {3:0.00}\n",
                flightController.GForce,
                flightController.AngleOfAttack,
                flightController.IsStalling ? " [STALL!]" : string.Empty,
                flightController.MachNumber);
            float vapL = vapourController != null ? vapourController.LeftCondensationIntensity : 0f;
            float vapR = vapourController != null ? vapourController.RightCondensationIntensity : 0f;
            float smkRate = cannonController != null ? cannonController.GunSmokeEmissionRate : 0f;
            sb.AppendFormat("VAP L/R : {0:0.00} / {1:0.00} | SMK : {2:0.0}/s\n", vapL, vapR, smkRate);
            sb.AppendFormat("PARTICLES : {0}\n", VfxParticleCounter.GetActiveParticleCount());
            sb.AppendFormat("SYS : GEAR {0} | FLAPS {1} | BRK {2}",
                flightController.GearDeployed ? "DN" : "UP",
                flightController.CurrentFlapSetting.ToString().ToUpperInvariant(),
                flightController.AirbrakeActive ? "ON" : "OFF");

            readoutText.text = sb.ToString();
        }
    }
}
