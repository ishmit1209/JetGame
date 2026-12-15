using System.Collections.Generic;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled countermeasure chaff cloud: blooms from ~1 m to 30-40 m over 1.5 s,
    /// drifts with airflow, slowly sinks, and fades over ~8 s with shimmering glints and haze.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ChaffCloud : MonoBehaviour
    {
        public static readonly List<ChaffCloud> ActiveClouds = new List<ChaffCloud>(32);

        private Rigidbody rb;
        private ParticleSystem glintParticles;
        private ParticleSystem hazeParticles;
        private float age;
        private float maxDuration = 8f;
        private float radarReflectValue = 280f;
        private Vector3 velocity;
        private float gravity = 2.8f;
        private float airDrag = 1.4f;

        public float RadarReflectValue => radarReflectValue;
        public Vector3 WorldPosition => transform.position;
        public Vector3 Velocity => velocity;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.constraints = RigidbodyConstraints.FreezeRotation;
            }
        }

        private void OnEnable()
        {
            if (!ActiveClouds.Contains(this)) ActiveClouds.Add(this);
        }

        private void OnDisable()
        {
            ActiveClouds.Remove(this);
            velocity = Vector3.zero;
            if (glintParticles != null) glintParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (hazeParticles != null) hazeParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        public void SetParticleSystems(ParticleSystem glints, ParticleSystem haze)
        {
            glintParticles = glints;
            hazeParticles = haze;
            if (glintParticles != null) glintParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (hazeParticles != null) hazeParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        public void Launch(Vector3 position, Vector3 jetVelocity, Vector3 ejectVelocity, ChaffData data, float qualityMultiplier = 1f)
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            age = 0f;
            maxDuration = data != null ? data.cloudDuration : 8f;
            radarReflectValue = data != null ? data.radarReflectValue : 280f;
            float baseGrav = data != null ? data.gravity : 9.81f;
            float gravMult = data != null ? data.chaffGravityMultiplier : 0.6f;
            gravity = baseGrav * gravMult;
            airDrag = data != null ? data.airDrag : 1.1f;
            velocity = jetVelocity * 0.45f + ejectVelocity;

            if (glintParticles != null)
            {
                int baseGlints = data != null ? data.glintParticlesPerBundle : 32;
                int count = Mathf.Clamp(Mathf.RoundToInt(baseGlints * qualityMultiplier), 8, 48);
                var em = glintParticles.emission;
                em.SetBurst(0, new ParticleSystem.Burst(0f, count));
                var main = glintParticles.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(maxDuration * 0.75f, maxDuration);
            }

            if (hazeParticles != null)
            {
                int baseHaze = data != null ? data.hazeParticlesPerBundle : 8;
                int count = Mathf.Clamp(Mathf.RoundToInt(baseHaze * qualityMultiplier), 2, 16);
                var em = hazeParticles.emission;
                em.SetBurst(0, new ParticleSystem.Burst(0f, count));
                var main = hazeParticles.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(maxDuration * 0.8f, maxDuration);
            }

            transform.position = position;
            gameObject.SetActive(true);

            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }

            if (glintParticles != null) glintParticles.Play(true);
            if (hazeParticles != null) hazeParticles.Play(true);
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            age += dt;
            if (age >= maxDuration)
            {
                gameObject.SetActive(false);
                return;
            }
            velocity *= Mathf.Max(0f, 1f - airDrag * dt);
            velocity.y -= gravity * dt;
            transform.position += velocity * dt;
        }
    }
}
