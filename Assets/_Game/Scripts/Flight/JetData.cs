using UnityEngine;
using System;

namespace JetCombat.Flight
{
    [Serializable]
    public struct FlapProfile
    {
        [Tooltip("Extra effective AoA degrees provided by this flap setting.")]
        [Min(0f)] public float liftAoABonus;
        [Tooltip("Multiplier on aerodynamic lift.")]
        [Min(0.1f)] public float liftGain;
        [Tooltip("Multiplier on aerodynamic drag (1.0 = clean, 1.3 = +30% drag).")]
        [Min(0.1f)] public float dragFactor;
        [Tooltip("Additional drag coefficient for this flap setting.")]
        [Min(0f)] public float dragBonus;
        [Tooltip("Control authority / agility multiplier (COMBAT = 1.0 = 100%).")]
        [Range(0.1f, 1.5f)] public float controlAuthority;
        [Tooltip("Maximum sustained pitch rate (deg/s) for this flap setting.")]
        [Min(5f)] public float maxPitchRate;
        [Tooltip("Maximum safe airspeed (m/s) for this flap setting.")]
        [Min(0f)] public float maxSpeed;
    }

    [Serializable]
    public struct WheelSuspensionSettings
    {
        [Min(1000f)] public float spring;
        [Min(100f)] public float damper;
        [Range(0.35f, 0.5f)] public float travel;
        [Range(0.2f, 0.35f)] public float sag;
        [Min(0.05f)] public float wheelRadius;
    }

    /// <summary>
    /// Holds all physical, aerodynamic, control surface, flap, trim, and assist parameters for an aircraft.
    /// </summary>
    [CreateAssetMenu(fileName = "JetData", menuName = "Jet Combat/Jet Data")]
    public class JetData : ScriptableObject
    {
        [Header("Hangar & Menu Stats")]
        public string jetDisplayName = "F-16 Viper";
        public string hangarId = "Hangar A";
        public bool isLocked;
        [Range(0f, 1f)] public float statSpeed = 0.85f;
        [Range(0f, 1f)] public float statAgility = 0.88f;
        [Range(0f, 1f)] public float statFirepower = 0.82f;
        [Range(0f, 1f)] public float statArmour = 0.65f;
        public string loadoutSummary = "4x Heat Missile | 2x Radar Missile | 2x Bomb | 20mm Cannon";

        [Header("Mass, Inertia & Damping")]
        [Min(100f)] public float mass = 10000f;
        public Vector3 centerOfMass = new Vector3(0f, 0f, 0.25f);
        public Vector3 inertiaTensor = new Vector3(48000f, 58000f, 16000f);
        [Min(0f)] public float linearDamping = 0.015f;
        [Min(0f)] public float angularDamping = 0.6f;

        [Header("Thrust, Afterburner & Fuel")]
        [Min(0f)] public float maxThrust = 115000f;
        [Min(0f)] public float afterburnerThrust = 175000f;
        [Min(0.05f)] public float throttleResponseRate = 0.6f;
        [Range(0.5f, 1f)] public float afterburnerThreshold = 0.98f;
        [Range(0f, 1f)] public float altitudeThrustLapseExponent = 0.4f;
        [Min(100f)] public float maxFuel = 3500f;
        [Min(0f)] public float dryFuelRate = 1.2f;
        [Min(0f)] public float afterburnerFuelRate = 6.5f;

        [Header("Lift & Stall")]
        [Min(0.1f)] public float wingArea = 32f;
        [Min(0.1f)] public float airDensity = 1.225f;
        [Min(0f)] public float liftCoefficient = 4.2f;
        public float zeroLiftAoA = 2.5f;
        [Range(10f, 45f)] public float stallAoA = 22f;
        [Range(0f, 1f)] public float stallLiftFactor = 0.25f;
        [Min(0f)] public float stallPitchDownTorque = 52000f;
        [Range(0.05f, 1f)] public float stallControlMultiplier = 0.35f;

        [Header("Drag")]
        [Min(0f)] public float baseDragCoefficient = 0.025f;
        [Min(0f)] public float inducedDragFactor = 0.06f;
        [Min(0f)] public float transonicDragFactor = 0.065f;
        [Min(0f)] public float sideSlipDragFactor = 1.2f;
        [Min(0f)] public float airbrakeDragBonus = 0.14f;

        [Header("Airbrake & Drag Chute")]
        [Min(1f)] public float airbrakeDragMultiplier = 2.6f;
        [Min(0.2f)] public float airbrakeDeployRate = 3.5f;
        [Min(10f)] public float dragChuteMaxSpeed = 120f;
        [Min(0.5f)] public float pilotChuteDragArea = 6f;
        [Min(0f)] public float pilotChuteDragCoefficient = 1.4f;
        [Min(1f)] public float mainChuteDragArea = 26f;
        [Min(0f)] public float mainChuteDragCoefficient = 2.4f;
        [Min(0f)] public float mainChutePullDelay = 0.45f;
        [Min(0.05f)] public float mainChuteRampTime = 0.6f;
        [Min(0f)] public float dragChuteAutoDetachSpeed = 8f;

        [Header("Control Surface Authority (Airspeed^2)")]
        [Min(0f)] public float elevatorAuthority = 105000f;
        [Min(0f)] public float aileronAuthority = 140000f;
        [Min(0f)] public float rudderAuthority = 45000f;
        [Tooltip("Airspeed (m/s) where dynamic pressure control authority reaches 1.0.")]
        [Min(10f)] public float referenceControlSpeed = 120f;
        [Tooltip("Optimal turning (corner) speed in m/s.")]
        [Min(20f)] public float cornerSpeed = 135f;
        [Tooltip("Controls how much turn authority stiffens above cornerSpeed.")]
        [Range(0f, 1f)] public float highSpeedStiffness = 0.55f;
        [Range(0f, 0.2f)] public float minGroundControlAuthority = 0.04f;

        [Header("Pitch Trim")]
        [Min(0.05f)] public float trimStepRate = 0.25f;
        [Range(0.1f, 0.8f)] public float maxPitchTrim = 0.45f;

        [Header("Flaps (Up, Combat, Takeoff, Landing)")]
        public FlapProfile upFlaps = new FlapProfile { liftAoABonus = 0f, liftGain = 1.0f, dragFactor = 1.0f, dragBonus = 0f, controlAuthority = 0.55f, maxPitchRate = 33f, maxSpeed = 999f };
        public FlapProfile combatFlaps = new FlapProfile { liftAoABonus = 4.0f, liftGain = 1.28f, dragFactor = 1.18f, dragBonus = 0.004f, controlAuthority = 1.28f, maxPitchRate = 85f, maxSpeed = 275f };
        public FlapProfile takeoffFlaps = new FlapProfile { liftAoABonus = 6.5f, liftGain = 1.38f, dragFactor = 1.75f, dragBonus = 0.04f, controlAuthority = 0.70f, maxPitchRate = 40f, maxSpeed = 125f };
        public FlapProfile landingFlaps = new FlapProfile { liftAoABonus = 9.5f, liftGain = 1.55f, dragFactor = 2.40f, dragBonus = 0.09f, controlAuthority = 0.60f, maxPitchRate = 35f, maxSpeed = 95f };

        [Header("Landing Gear & Ground Handling")]
        [Min(0f)] public float gearDragBonus = 0.018f;
        [Min(0.1f)] public float gearTransitionTime = 0.6f;
        [Tooltip("Wheel braking force in Newtons (combined with WheelCollider brakeTorque to hold up to ~87% military thrust).")]
        [Min(0f)] public float brakeForce = 85000f;
        [Tooltip("Brake torque applied to each WheelCollider when holding brake.")]
        [Min(0f)] public float wheelBrakeTorque = 1200f;
        [Tooltip("Maximum thrust (N) that stationary wheel brakes can hold on the runway (~87% of maxThrust).")]
        [Min(0f)] public float brakeHoldMaxThrust = 100000f;
        [Tooltip("Maximum nose-down dip angle in degrees under full braking on the ground.")]
        [Range(1f, 8f)] public float maxBrakeNoseDipDeg = 4f;
        [Tooltip("Additional pitch-down torque applied at full braking effort while grounded.")]
        [Min(0f)] public float brakeNoseDipTorque = 95000f;
        [Tooltip("Extra visual nose-gear strut compression in metres under full braking.")]
        [Range(0f, 0.3f)] public float noseGearBrakeExtraCompress = 0.14f;
        [Tooltip("Smoothing rate for nose-gear compression visual when engaging or releasing brakes.")]
        [Min(1f)] public float noseGearCompressionSmoothRate = 6f;
        [Tooltip("Maximum nose-wheel steering angle in degrees (fades out above 60 km/h).")]
        [Range(0f, 60f)] public float steerAngle = 35f;
        [Tooltip("Sideways tyre grip strength (1/s) while grounded.")]
        [Min(0f)] public float sidewaysTyreGrip = 12f;

        [Header("Wheel Suspension")]
        public WheelSuspensionSettings frontWheelSuspension = new WheelSuspensionSettings
        {
            spring = 208500f,
            damper = 38800f,
            travel = 0.42f,
            sag = 0.28f,
            wheelRadius = 0.25f
        };
        public WheelSuspensionSettings mainWheelSuspension = new WheelSuspensionSettings
        {
            spring = 312800f,
            damper = 58200f,
            travel = 0.42f,
            sag = 0.28f,
            wheelRadius = 0.25f
        };

        [Header("Light Stability Assist (Fades at High AoA)")]
        [Range(0f, 1f)] public float stabilityAssistStrength = 0.15f;
        [Min(0f)] public float pitchRateDamping = 38000f;
        [Min(0f)] public float rollRateDamping = 42000f;
        [Min(0f)] public float yawRateDamping = 32000f;

        [Header("Earned Post-Stall / Cobra")]
        public bool supportsPostStallManeuvers = true;
        [Min(10f)] public float postStallMinSpeed = 45f;
        [Min(30f)] public float postStallMaxSpeed = 140f;
        [Range(0f, 1f)] public float postStallMinThrottle = 0.6f;
        [Range(0.5f, 1f)] public float postStallPitchPullThreshold = 0.85f;
        [Min(0f)] public float postStallHighAoADragBonus = 0.5f;
        [Min(0f)] public float thrustVectoringPitchTorque = 78000f;
        [Min(0f)] public float thrustVectoringRollTorque = 52000f;
        [Min(0f)] public float thrustVectoringYawTorque = 38000f;

        [Header("High-AoA Cobra Blend (> 25 deg)")]
        [Range(15f, 40f)] public float highAoaStartDeg = 25f;
        [Range(35f, 75f)] public float highAoaFullDeg = 55f;
        [Min(80f)] public float highAoaMaxSpeed = 220f;
        [Min(10f)] public float highAoaMaxExtraPitchRate = 40f;
        [Min(0.5f)] public float highAoaAuthorityRateLimit = 2.5f;
        [Min(1f)] public float highAoaSafetyAngVelRad = 4.0f;
        [Range(60f, 95f)] public float highAoaRestoreStartDeg = 80f;
        [Range(85f, 120f)] public float highAoaLimiterDeg = 100f;
        [Min(0f)] public float highAoaPitchDamping = 65000f;
        [Min(0f)] public float highAoaRestoreTorque = 95000f;

        public FlapProfile GetFlapProfile(FlapSetting setting)
        {
            return setting switch
            {
                FlapSetting.Combat => combatFlaps,
                FlapSetting.Takeoff => takeoffFlaps,
                FlapSetting.Landing => landingFlaps,
                _ => upFlaps
            };
        }
    }
}
