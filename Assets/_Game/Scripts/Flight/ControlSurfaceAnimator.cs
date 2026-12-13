using System;
using UnityEngine;

namespace JetCombat.Flight
{
    [Serializable]
    public class ControlSurfaceSettings
    {
        public Transform surface;
        public Vector3 rotationAxis = Vector3.right;
        [Range(0f, 60f)] public float maxAngle = 25f;
        [Tooltip("Deflection sign (+1 or -1) so you can flip direction in the Inspector.")]
        public int sign = 1;
        [Min(0.5f)] public float smoothingSpeed = 14f;

        private Quaternion baseLocalRotation;
        private float currentNormalized;
        private bool initialized;

        public void Initialize()
        {
            if (surface != null)
            {
                baseLocalRotation = surface.localRotation;
                initialized = true;
            }
        }

        public void UpdateDeflection(float targetNormalized, float deltaTime)
        {
            if (surface == null) return;
            if (!initialized) Initialize();

            currentNormalized = Mathf.Lerp(currentNormalized, targetNormalized, deltaTime * smoothingSpeed);
            float dirSign = sign >= 0 ? 1f : -1f;
            float angle = currentNormalized * maxAngle * dirSign;
            Vector3 axis = rotationAxis.sqrMagnitude > 0.0001f ? rotationAxis.normalized : Vector3.right;
            surface.localRotation = baseLocalRotation * Quaternion.AngleAxis(angle, axis);
        }
    }

    [Serializable]
    public class FowlerFlapSettings
    {
        public Transform flap;
        public Vector3 slideDirectionAxis = Vector3.back;

        [Header("Slide Distance Per Setting (m)")]
        [Min(0f)] public float combatSlideDistance = 0.28f;
        [Min(0f)] public float takeoffSlideDistance = 0.45f;
        [Min(0f)] public float landingSlideDistance = 0.62f;

        [Header("Tilt Angle Per Setting (deg)")]
        [Range(0f, 60f)] public float combatTiltAngle = 10f;
        [Range(0f, 60f)] public float takeoffTiltAngle = 22f;
        [Range(0f, 60f)] public float landingTiltAngle = 38f;

        [Header("Hinge & Smoothing")]
        [Tooltip("When true, rotates directly around the flap Transform's origin without mesh-bounds hinge offset or slide.")]
        public bool useOriginAsHinge;
        [Tooltip("Offset added to the mesh-derived front-edge hinge point in flap local space.")]
        public Vector3 hingeOffset = Vector3.zero;
        public Vector3 hingeAxis = Vector3.right;
        public bool invert = true;
        [Min(0.5f)] public float speed = 6f;

        private Vector3 baseLocalPosition;
        private Quaternion baseLocalRotation;
        private Vector3 computedHingeLocal;
        private float flapWidth = 1.6f;
        private float currentSlide;
        private float currentTilt;
        private bool initialized;

        public void Initialize()
        {
            if (flap == null) return;

            baseLocalPosition = flap.localPosition;
            baseLocalRotation = flap.localRotation;
            computedHingeLocal = ComputeMeshFrontEdgeLocal();
            initialized = true;
        }

        private Vector3 ComputeMeshFrontEdgeLocal()
        {
            var mf = flap.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
            {
                return hingeOffset;
            }

            Bounds b = mf.sharedMesh.bounds;
            Transform meshTf = mf.transform;
            Vector3 localCenter = meshTf == flap ? b.center : flap.InverseTransformPoint(meshTf.TransformPoint(b.center));
            Vector3 scaledExtents = Vector3.Scale(b.extents, meshTf == flap ? Vector3.one : meshTf.localScale);
            flapWidth = Mathf.Max(0.4f, scaledExtents.x * 2f);

            // Front edge of the flap mesh (+Z) is the hinge line at the wing's trailing edge.
            return new Vector3(localCenter.x, localCenter.y, localCenter.z + scaledExtents.z) + hingeOffset;
        }

        public void UpdateFlap(FlapSetting setting, bool damaged, float deltaTime)
        {
            if (flap == null) return;
            if (!initialized) Initialize();

            FlapSetting effective = damaged ? FlapSetting.Up : setting;
            if (useOriginAsHinge)
            {
                float targetAngle = GetTiltAngle(effective);
                currentTilt = Mathf.MoveTowards(currentTilt, targetAngle, deltaTime * speed * 18f);
                float originSign = invert ? -1f : 1f;
                Vector3 originAxis = hingeAxis.sqrMagnitude > 0.0001f ? hingeAxis.normalized : Vector3.right;
                flap.localRotation = baseLocalRotation * Quaternion.AngleAxis(currentTilt * originSign, originAxis);
                flap.localPosition = baseLocalPosition;
                return;
            }

            float targetSlide = GetSlideDistance(effective);
            float targetTilt = GetTiltAngle(effective);

            // Two-stage Fowler motion:
            // 1) Extending: slide backward out of the wing chord first; only tilt once slid clear.
            // 2) Retracting: un-tilt back to 0° first; only slide forward flush once flat.
            if (targetTilt > currentTilt)
            {
                currentSlide = Mathf.MoveTowards(currentSlide, targetSlide, deltaTime * speed * 0.35f);
                bool clearOfWing = targetSlide <= 0.001f || currentSlide >= targetSlide * 0.92f;
                if (clearOfWing)
                {
                    currentTilt = Mathf.MoveTowards(currentTilt, targetTilt, deltaTime * speed * 18f);
                }
            }
            else
            {
                currentTilt = Mathf.MoveTowards(currentTilt, targetTilt, deltaTime * speed * 18f);
                if (currentTilt <= 1.5f || targetSlide > 0.001f)
                {
                    currentSlide = Mathf.MoveTowards(currentSlide, targetSlide, deltaTime * speed * 0.35f);
                }
            }

            Vector3 slideDir = slideDirectionAxis.sqrMagnitude > 0.0001f ? slideDirectionAxis.normalized : Vector3.back;
            Vector3 slideOffset = baseLocalRotation * (slideDir * currentSlide);

            float sign = invert ? -1f : 1f;
            Vector3 axis = hingeAxis.sqrMagnitude > 0.0001f ? hingeAxis.normalized : Vector3.right;
            Quaternion tiltRot = Quaternion.AngleAxis(currentTilt * sign, axis);

            // Rotate strictly around the mesh-derived hinge point so the front edge never dips below the wing.
            flap.localRotation = baseLocalRotation * tiltRot;
            flap.localPosition = baseLocalPosition + slideOffset + baseLocalRotation * (computedHingeLocal - tiltRot * computedHingeLocal);
        }

        public void DrawGizmos()
        {
            if (flap == null) return;

            Vector3 hingeLocal = initialized ? computedHingeLocal : ComputeMeshFrontEdgeLocal();
            Vector3 hingeWorld = flap.TransformPoint(hingeLocal);
            Vector3 axisWorld = flap.TransformDirection(hingeAxis.sqrMagnitude > 0.0001f ? hingeAxis.normalized : Vector3.right);
            Vector3 slideWorld = flap.TransformDirection(slideDirectionAxis.sqrMagnitude > 0.0001f ? slideDirectionAxis.normalized : Vector3.back);

            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(hingeWorld - axisWorld * (flapWidth * 0.5f), hingeWorld + axisWorld * (flapWidth * 0.5f));
            Gizmos.DrawSphere(hingeWorld, 0.04f);

            Gizmos.color = Color.cyan;
            Gizmos.DrawRay(hingeWorld, slideWorld * landingSlideDistance);
        }

        private float GetSlideDistance(FlapSetting setting)
        {
            return setting switch
            {
                FlapSetting.Combat => combatSlideDistance,
                FlapSetting.Takeoff => takeoffSlideDistance,
                FlapSetting.Landing => landingSlideDistance,
                _ => 0f
            };
        }

        private float GetTiltAngle(FlapSetting setting)
        {
            return setting switch
            {
                FlapSetting.Combat => combatTiltAngle,
                FlapSetting.Takeoff => takeoffTiltAngle,
                FlapSetting.Landing => landingTiltAngle,
                _ => 0f
            };
        }
    }

    /// <summary>
    /// Animates aircraft control surfaces around their hinge lines using the exact deflection values from FlightController.
    /// </summary>
    public class ControlSurfaceAnimator : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;

        [Header("Elevators (Pitch)")]
        [SerializeField] private ControlSurfaceSettings elevatorLeft = new ControlSurfaceSettings
        {
            rotationAxis = Vector3.right,
            maxAngle = 25f,
            sign = -1,
            smoothingSpeed = 14f
        };
        [SerializeField] private ControlSurfaceSettings elevatorRight = new ControlSurfaceSettings
        {
            rotationAxis = Vector3.right,
            maxAngle = 25f,
            sign = -1,
            smoothingSpeed = 14f
        };

        [Header("Ailerons (Roll)")]
        [SerializeField] private ControlSurfaceSettings aileronLeft = new ControlSurfaceSettings
        {
            rotationAxis = Vector3.right,
            maxAngle = 22f,
            sign = 1,
            smoothingSpeed = 16f
        };
        [SerializeField] private ControlSurfaceSettings aileronRight = new ControlSurfaceSettings
        {
            rotationAxis = Vector3.right,
            maxAngle = 22f,
            sign = -1,
            smoothingSpeed = 16f
        };

        [Header("Rudder (Yaw)")]
        [SerializeField] private ControlSurfaceSettings rudder = new ControlSurfaceSettings
        {
            rotationAxis = Vector3.forward,
            maxAngle = 24f,
            sign = -1,
            smoothingSpeed = 14f
        };

        [Header("Fowler Flaps")]
        [SerializeField] private FowlerFlapSettings flapLeft = new FowlerFlapSettings();
        [SerializeField] private FowlerFlapSettings flapRight = new FowlerFlapSettings();

        private void Awake()
        {
            if (flightController == null)
            {
                flightController = GetComponentInParent<FlightController>();
            }

            elevatorLeft.Initialize();
            elevatorRight.Initialize();
            aileronLeft.Initialize();
            aileronRight.Initialize();
            rudder.Initialize();
            flapLeft.Initialize();
            flapRight.Initialize();
        }

        private void Update()
        {
            if (flightController == null) return;

            float dt = Time.deltaTime;
            elevatorLeft.UpdateDeflection(flightController.ElevatorDeflection, dt);
            elevatorRight.UpdateDeflection(flightController.ElevatorDeflection, dt);
            aileronLeft.UpdateDeflection(flightController.AileronDeflection, dt);
            aileronRight.UpdateDeflection(flightController.AileronDeflection, dt);
            rudder.UpdateDeflection(flightController.RudderDeflection, dt);
            flapLeft.UpdateFlap(flightController.CurrentFlapSetting, false, dt);
            flapRight.UpdateFlap(flightController.CurrentFlapSetting, false, dt);
        }

        private void OnDrawGizmosSelected()
        {
            flapLeft.DrawGizmos();
            flapRight.DrawGizmos();
        }
    }
}
