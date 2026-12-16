using System.Collections.Generic;
using JetCombat.Damage;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Registers an aircraft engine or countermeasure flare as an IR heat signature
    /// with zero per-frame allocations.
    /// </summary>
    public class HeatSource : MonoBehaviour
    {
        public static readonly List<HeatSource> ActiveSources = new List<HeatSource>(32);

        [SerializeField, Min(0f)] private float heatValue = 100f;
        [SerializeField] private bool isFlare;
        [SerializeField] private Rigidbody sourceRigidbody;
        [SerializeField] private DamageReceiver damageReceiver;

        public float HeatValue => !isFlare && parentFlight != null && parentFlight.AfterburnerActive ? heatValue * 1.6f : heatValue;
        public bool IsFlare => isFlare;
        public DamageReceiver Receiver => damageReceiver;
        public Vector3 WorldPosition => transform.position;
        public Vector3 Velocity => sourceRigidbody != null ? sourceRigidbody.linearVelocity : fallbackVelocity;

        private JetCombat.Flight.FlightController parentFlight;
        private Vector3 lastPosition;
        private Vector3 fallbackVelocity;

        private void Awake()
        {
            if (sourceRigidbody == null) sourceRigidbody = GetComponentInParent<Rigidbody>();
            if (damageReceiver == null) damageReceiver = GetComponentInParent<DamageReceiver>();
            parentFlight = GetComponentInParent<JetCombat.Flight.FlightController>();
            lastPosition = transform.position;
        }

        private void OnEnable()
        {
            lastPosition = transform.position;
            if (!ActiveSources.Contains(this))
            {
                ActiveSources.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveSources.Remove(this);
        }

        private void FixedUpdate()
        {
            if (sourceRigidbody == null)
            {
                float dt = Time.fixedDeltaTime;
                if (dt > 0.0001f)
                {
                    fallbackVelocity = (transform.position - lastPosition) / dt;
                }
                lastPosition = transform.position;
            }
        }

        public void Configure(float heat, bool flare, Rigidbody rb = null, DamageReceiver dr = null)
        {
            heatValue = heat;
            isFlare = flare;
            if (rb != null) sourceRigidbody = rb;
            if (dr != null) damageReceiver = dr;
        }

        public void SetHeatValue(float heat)
        {
            heatValue = Mathf.Max(0f, heat);
        }
    }
}
