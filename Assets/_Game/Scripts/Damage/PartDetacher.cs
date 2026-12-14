using System;
using JetCombat.VFX;
using JetCombat.Weapons;
using UnityEngine;

namespace JetCombat.Damage
{
    public enum WingBreakPiece
    {
        LeftOuter = 0,
        LeftMain = 1,
        RightOuter = 2,
        RightMain = 3
    }

    /// <summary>
    /// Handles wing and tail detachment at 0% condition (and optional outer-wing break at heavy damage):
    /// hides intact meshes, shows broken stubs, hides wing hardpoint weapons, and spawns pooled
    /// Rigidbody debris with smoke & fire that disables after 20 seconds.
    /// </summary>
    public class PartDetacher : MonoBehaviour
    {
        private const float DebrisLifetimeSeconds = 20f;

        [Serializable]
        public class HardpointBreakMapping
        {
            [Range(1, 8)] public int hardpointNumber = 1;
            public WingBreakPiece piece = WingBreakPiece.RightOuter;
            [Tooltip("If true (e.g. inner bombs 7-8), detaches only when the whole wing breaks, not partial damage.")]
            public bool detachWithWholeWingOnly;

            [HideInInspector] public HardpointController hardpoint;
            [HideInInspector] public GameObject outerDebrisVisual;
            [HideInInspector] public GameObject mainDebrisVisual;
        }

        [Serializable]
        public class DetachablePartSlot
        {
            public JetPartType part;
            public GameObject[] intactObjects;
            public GameObject brokenStubObject;
            public GameObject[] brokenStubObjects;
            public HardpointController[] attachedHardpoints;
            [Header("Optional Outer Wing Break")]
            public GameObject outerPieceObject;
            public HardpointController outerHardpoint;
            [Range(0f, 0.9f)] public float outerBreakThreshold = 0.35f;

            public GameObject detachedPiecePrefab;
            public Vector3 placeholderSize = new Vector3(3.2f, 0.22f, 1.6f);
            public Vector3 stubSize = new Vector3(0.65f, 0.25f, 1.2f);

            [HideInInspector] public bool detached;
            [HideInInspector] public bool outerDetached;
            [HideInInspector] public bool createdPlaceholderStub;
            [HideInInspector] public GameObject pooledDetachedPiece;
            [HideInInspector] public Rigidbody pooledRb;
            [HideInInspector] public float debrisTimer;
            [HideInInspector] public ParticleSystem[] debrisParticles;
            [HideInInspector] public GameObject pooledOuterPiece;
            [HideInInspector] public Rigidbody pooledOuterRb;
            [HideInInspector] public float outerDebrisTimer;
            [HideInInspector] public ParticleSystem[] outerDebrisParticles;
        }

        [SerializeField] private DamageReceiver damageReceiver;
        [SerializeField] private DamageVisuals damageVisuals;
        [SerializeField] private Rigidbody jetRigidbody;
        [SerializeField] private DetachablePartSlot[] slots = new DetachablePartSlot[]
        {
            new DetachablePartSlot
            {
                part = JetPartType.WingLeft,
                placeholderSize = new Vector3(3.4f, 0.22f, 1.8f),
                stubSize = new Vector3(0.65f, 0.24f, 1.2f)
            },
            new DetachablePartSlot
            {
                part = JetPartType.WingRight,
                placeholderSize = new Vector3(3.4f, 0.22f, 1.8f),
                stubSize = new Vector3(0.65f, 0.24f, 1.2f)
            },
            new DetachablePartSlot
            {
                part = JetPartType.Tail,
                placeholderSize = new Vector3(0.25f, 2.1f, 1.4f),
                stubSize = new Vector3(0.35f, 0.45f, 1.0f)
            }
        };

        [Header("Hardpoint -> Wing Piece Mapping")]
        [SerializeField] private HardpointBreakMapping[] hardpointBreakTable = new HardpointBreakMapping[]
        {
            new HardpointBreakMapping { hardpointNumber = 1, piece = WingBreakPiece.RightOuter, detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 2, piece = WingBreakPiece.LeftOuter,  detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 3, piece = WingBreakPiece.RightMain,  detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 4, piece = WingBreakPiece.LeftMain,   detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 5, piece = WingBreakPiece.RightMain,  detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 6, piece = WingBreakPiece.LeftMain,   detachWithWholeWingOnly = false },
            new HardpointBreakMapping { hardpointNumber = 7, piece = WingBreakPiece.RightMain,  detachWithWholeWingOnly = true },
            new HardpointBreakMapping { hardpointNumber = 8, piece = WingBreakPiece.LeftMain,   detachWithWholeWingOnly = true }
        };

        private Material runtimeStubMat;
        private Material runtimeSmokeMat;
        private Material runtimeFireMat;

        private void Awake()
        {
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            if (jetRigidbody == null) jetRigidbody = GetComponent<Rigidbody>();

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            runtimeStubMat = new Material(lit) { name = "Runtime_DetachPlaceholder_URP", color = new Color(0.28f, 0.30f, 0.33f, 1f) };

            Shader partShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            runtimeSmokeMat = new Material(partShader) { name = "Runtime_DebrisSmoke_URP" };
            runtimeSmokeMat.SetColor("_BaseColor", Color.white);
            if (runtimeSmokeMat.HasProperty("_Surface")) runtimeSmokeMat.SetFloat("_Surface", 1f);

            runtimeFireMat = new Material(partShader) { name = "Runtime_DebrisFire_URP" };
            runtimeFireMat.SetColor("_BaseColor", Color.white);
            if (runtimeFireMat.HasProperty("_Surface")) runtimeFireMat.SetFloat("_Surface", 1f);
            if (runtimeFireMat.HasProperty("_Blend")) runtimeFireMat.SetFloat("_Blend", 2f);

            InitializeSlots();
        }

        private void Update()
        {
            if (slots == null) return;
            float dt = Time.deltaTime;
            for (int i = 0; i < slots.Length; i++)
            {
                DetachablePartSlot s = slots[i];
                if (s == null) continue;

                if (s.debrisTimer > 0f && s.pooledDetachedPiece != null && s.pooledDetachedPiece.activeSelf)
                {
                    s.debrisTimer -= dt;
                    if (s.debrisTimer <= 0f)
                    {
                        StopParticles(s.debrisParticles);
                        s.pooledDetachedPiece.SetActive(false);
                    }
                }

                if (s.outerDebrisTimer > 0f && s.pooledOuterPiece != null && s.pooledOuterPiece.activeSelf)
                {
                    s.outerDebrisTimer -= dt;
                    if (s.outerDebrisTimer <= 0f)
                    {
                        StopParticles(s.outerDebrisParticles);
                        s.pooledOuterPiece.SetActive(false);
                    }
                }
            }
        }

        private void OnEnable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnPartDamaged += HandlePartDamaged;
                damageReceiver.OnPartsReset += HandlePartsReset;
            }
        }

        private void OnDisable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnPartDamaged -= HandlePartDamaged;
                damageReceiver.OnPartsReset -= HandlePartsReset;
            }
        }

        private void InitializeSlots()
        {
            if (slots == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                DetachablePartSlot slot = slots[i];
                if (slot == null) continue;

                Transform anchor = damageReceiver != null ? damageReceiver.GetPartTransform(slot.part) : transform;
                Vector3 localCenter = damageReceiver != null
                    ? anchor.InverseTransformPoint(damageReceiver.GetPartWorldCenter(slot.part))
                    : Vector3.zero;

                bool hasAnyStub = slot.brokenStubObject != null || (slot.brokenStubObjects != null && slot.brokenStubObjects.Length > 0);
                if (!hasAnyStub)
                {
                    Debug.LogWarning($"[PartDetacher] {slot.part} brokenStubObject slot is null — creating URP placeholder stub.", this);
                    GameObject stub = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    stub.name = $"Stub_{slot.part}";
                    stub.transform.SetParent(anchor, false);
                    stub.transform.localPosition = localCenter;
                    stub.transform.localScale = slot.stubSize;
                    Destroy(stub.GetComponent<Collider>());
                    MeshRenderer stubMr = stub.GetComponent<MeshRenderer>();
                    if (stubMr != null) stubMr.sharedMaterial = runtimeStubMat;
                    slot.brokenStubObject = stub;
                    slot.createdPlaceholderStub = true;
                    SetStubsActive(slot, false);
                }
                else
                {
                    slot.createdPlaceholderStub = false;
                    // Visual_V2 Stub_* meshes are permanent inner wing/tail/fin roots and must stay visible when intact.
                    SetStubsActive(slot, true);
                }

                GameObject piece = BuildPooledDebrisPiece(slot.part.ToString(), slot.detachedPiecePrefab, slot.intactObjects, slot.placeholderSize, out Rigidbody pieceRb, out ParticleSystem[] particles);
                slot.pooledDetachedPiece = piece;
                slot.pooledRb = pieceRb;
                slot.debrisParticles = particles;
                slot.detached = false;
                slot.debrisTimer = 0f;

                if (slot.outerPieceObject != null)
                {
                    GameObject[] outerArr = new GameObject[] { slot.outerPieceObject };
                    slot.pooledOuterPiece = BuildPooledDebrisPiece($"{slot.part}_Outer", null, outerArr, new Vector3(1.2f, 0.2f, 1.0f), out Rigidbody outerRb, out ParticleSystem[] outerParticles);
                    slot.pooledOuterRb = outerRb;
                    slot.outerDebrisParticles = outerParticles;
                    slot.outerDetached = false;
                    slot.outerDebrisTimer = 0f;
                }
            }

            InitializeHardpointDebris();
        }

        private void InitializeHardpointDebris()
        {
            if (hardpointBreakTable == null) return;
            HardpointController[] allHps = GetComponentsInChildren<HardpointController>(true);

            DetachablePartSlot leftSlot = FindSlot(JetPartType.WingLeft);
            DetachablePartSlot rightSlot = FindSlot(JetPartType.WingRight);

            for (int i = 0; i < hardpointBreakTable.Length; i++)
            {
                HardpointBreakMapping m = hardpointBreakTable[i];
                if (m == null) continue;

                m.hardpoint = null;
                for (int h = 0; h < allHps.Length; h++)
                {
                    if (allHps[h] != null && allHps[h].HardpointIndex == m.hardpointNumber - 1)
                    {
                        m.hardpoint = allHps[h];
                        break;
                    }
                }
                if (m.hardpoint == null || m.hardpoint.VisualWeaponChild == null) continue;

                Transform src = m.hardpoint.VisualWeaponChild;
                DetachablePartSlot wingSlot = (m.piece == WingBreakPiece.LeftOuter || m.piece == WingBreakPiece.LeftMain) ? leftSlot : rightSlot;
                if (wingSlot == null) continue;

                bool isOuter = m.piece == WingBreakPiece.LeftOuter || m.piece == WingBreakPiece.RightOuter;
                if (isOuter && wingSlot.pooledOuterPiece != null && wingSlot.outerPieceObject != null)
                {
                    m.outerDebrisVisual = CloneVisualChildIntoDebris(src, wingSlot.outerPieceObject.transform, wingSlot.pooledOuterPiece.transform);
                }

                if (wingSlot.pooledDetachedPiece != null && wingSlot.intactObjects != null && wingSlot.intactObjects.Length > 0 && wingSlot.intactObjects[0] != null)
                {
                    m.mainDebrisVisual = CloneVisualChildIntoDebris(src, wingSlot.intactObjects[0].transform, wingSlot.pooledDetachedPiece.transform);
                }
            }
        }

        private DetachablePartSlot FindSlot(JetPartType part)
        {
            if (slots == null) return null;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && slots[i].part == part) return slots[i];
            }
            return null;
        }

        private static GameObject CloneVisualChildIntoDebris(Transform src, Transform refTf, Transform debrisRoot)
        {
            MeshFilter srcMf = src.GetComponent<MeshFilter>();
            MeshRenderer srcMr = src.GetComponent<MeshRenderer>();
            if (srcMf == null || srcMr == null) return null;

            GameObject child = new GameObject($"Debris_{src.name}");
            child.transform.SetParent(debrisRoot, false);
            child.transform.localPosition = refTf.InverseTransformPoint(src.position);
            child.transform.localRotation = Quaternion.Inverse(refTf.rotation) * src.rotation;
            child.transform.localScale = src.lossyScale;
            child.AddComponent<MeshFilter>().sharedMesh = srcMf.sharedMesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = srcMr.sharedMaterials;
            child.SetActive(false);
            return child;
        }

        private GameObject BuildPooledDebrisPiece(string label, GameObject prefab, GameObject[] sourceVisuals, Vector3 fallbackSize, out Rigidbody pieceRb, out ParticleSystem[] particles)
        {
            GameObject piece;
            if (prefab != null)
            {
                piece = Instantiate(prefab);
                piece.name = $"Detached_{label}";
            }
            else if (sourceVisuals != null && sourceVisuals.Length > 0 && sourceVisuals[0] != null)
            {
                piece = new GameObject($"Detached_{label}");
                Transform refTf = sourceVisuals[0].transform;
                for (int v = 0; v < sourceVisuals.Length; v++)
                {
                    GameObject src = sourceVisuals[v];
                    if (src == null) continue;
                    MeshFilter srcMf = src.GetComponent<MeshFilter>();
                    MeshRenderer srcMr = src.GetComponent<MeshRenderer>();
                    if (srcMf == null || srcMr == null) continue;

                    GameObject child = new GameObject(src.name);
                    child.transform.SetParent(piece.transform, false);
                    child.transform.position = refTf.InverseTransformPoint(src.transform.position);
                    child.transform.rotation = Quaternion.Inverse(refTf.rotation) * src.transform.rotation;
                    child.transform.localScale = src.transform.lossyScale;
                    child.AddComponent<MeshFilter>().sharedMesh = srcMf.sharedMesh;
                    child.AddComponent<MeshRenderer>().sharedMaterials = srcMr.sharedMaterials;
                }
                BoxCollider box = piece.AddComponent<BoxCollider>();
                box.size = new Vector3(1.2f, 0.35f, 1.2f);
            }
            else
            {
                piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.name = $"Detached_{label}";
                piece.transform.localScale = fallbackSize;
                MeshRenderer mr = piece.GetComponent<MeshRenderer>();
                if (mr != null) mr.sharedMaterial = runtimeStubMat;
            }

            pieceRb = piece.GetComponent<Rigidbody>();
            if (pieceRb == null) pieceRb = piece.AddComponent<Rigidbody>();
            pieceRb.mass = 180f;
            pieceRb.collisionDetectionMode = CollisionDetectionMode.Continuous;

            Collider pieceCol = piece.GetComponentInChildren<Collider>();
            if (pieceCol != null)
            {
                Collider[] jetCols = GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < jetCols.Length; c++)
                {
                    if (jetCols[c] != null && jetCols[c] != pieceCol)
                        Physics.IgnoreCollision(pieceCol, jetCols[c], true);
                }
            }

            ParticleSystem smoke = null;
            ParticleSystem fire = null;
            var vfxSettings = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.Settings : null;
            if (vfxSettings != null && vfxSettings.damageSmokePrefab != null)
            {
                GameObject sGo = Instantiate(vfxSettings.damageSmokePrefab, piece.transform);
                sGo.name = "DebrisSmoke";
                smoke = sGo.GetComponentInChildren<ParticleSystem>(true);
            }
            else
            {
                smoke = CreateDebrisEmitter(piece.transform, "DebrisSmoke", new Color(0.22f, 0.22f, 0.24f, 0.7f), 1.4f, 2.2f, 22f, runtimeSmokeMat);
            }

            if (vfxSettings != null && vfxSettings.jetDamageFirePrefab != null)
            {
                GameObject fGo = Instantiate(vfxSettings.jetDamageFirePrefab, piece.transform);
                fGo.name = "DebrisFire";
                fire = fGo.GetComponentInChildren<ParticleSystem>(true);
            }
            else
            {
                fire = CreateDebrisEmitter(piece.transform, "DebrisFire", new Color(1f, 0.45f, 0.08f, 0.9f), 0.85f, 0.5f, 26f, runtimeFireMat);
            }

            particles = new ParticleSystem[] { smoke, fire };
            piece.AddComponent<DebrisGroundImpact>();

            piece.SetActive(false);
            return piece;
        }

        private static ParticleSystem CreateDebrisEmitter(Transform parent, string name, Color color, float size, float life, float rate, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = life;
            main.startSpeed = 1.5f;
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size * 1.25f);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            return ps;
        }

        private static void SetStubsActive(DetachablePartSlot slot, bool active)
        {
            if (slot.brokenStubObject != null) slot.brokenStubObject.SetActive(active);
            if (slot.brokenStubObjects != null)
            {
                for (int i = 0; i < slot.brokenStubObjects.Length; i++)
                {
                    if (slot.brokenStubObjects[i] != null) slot.brokenStubObjects[i].SetActive(active);
                }
            }
        }

        private static void PlayParticles(ParticleSystem[] list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null) list[i].Play(true);
            }
        }

        private static void StopParticles(ParticleSystem[] list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i] != null) list[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        public void DetachOuterWing(bool left)
        {
            if (slots == null) return;
            JetPartType target = left ? JetPartType.WingLeft : JetPartType.WingRight;
            for (int i = 0; i < slots.Length; i++)
            {
                DetachablePartSlot slot = slots[i];
                if (slot != null && slot.part == target && !slot.outerDetached && !slot.detached)
                {
                    DetachOuterSlot(slot);
                }
            }
        }

        private void HandlePartDamaged(JetPartType part, float newCondition)
        {
            if (slots == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                DetachablePartSlot slot = slots[i];
                if (slot == null || slot.part != part) continue;

                if (newCondition > 0.0001f && newCondition <= slot.outerBreakThreshold && !slot.outerDetached && !slot.detached && slot.outerPieceObject != null)
                {
                    DetachOuterSlot(slot);
                }
                else if (newCondition <= 0.0001f && !slot.detached)
                {
                    DetachSlot(slot);
                }
            }
        }

        private void DetachOuterSlot(DetachablePartSlot slot)
        {
            slot.outerDetached = true;
            if (slot.outerPieceObject != null) slot.outerPieceObject.SetActive(false);
            if (slot.outerHardpoint != null) slot.outerHardpoint.HideForDetachedWing();

            WingBreakPiece targetPiece = slot.part == JetPartType.WingLeft ? WingBreakPiece.LeftOuter : WingBreakPiece.RightOuter;
            DetachMappedHardpoints(targetPiece, false, true);

            if (slot.pooledOuterPiece != null && slot.outerPieceObject != null)
            {
                slot.pooledOuterPiece.transform.SetPositionAndRotation(slot.outerPieceObject.transform.position, slot.outerPieceObject.transform.rotation);
                slot.pooledOuterPiece.SetActive(true);
                slot.outerDebrisTimer = DebrisLifetimeSeconds;
                PlayParticles(slot.outerDebrisParticles);
                ApplyDebrisImpulse(slot.pooledOuterRb, slot.outerPieceObject.transform.position);
            }
        }

        private void DetachSlot(DetachablePartSlot slot)
        {
            slot.detached = true;

            int hiddenCount = 0;
            if (slot.intactObjects != null)
            {
                for (int i = 0; i < slot.intactObjects.Length; i++)
                {
                    if (slot.intactObjects[i] != null)
                    {
                        slot.intactObjects[i].SetActive(false);
                        hiddenCount++;
                    }
                }
            }
            if (slot.outerPieceObject != null) slot.outerPieceObject.SetActive(false);

            if (slot.attachedHardpoints != null)
            {
                for (int i = 0; i < slot.attachedHardpoints.Length; i++)
                {
                    if (slot.attachedHardpoints[i] != null) slot.attachedHardpoints[i].HideForDetachedWing();
                }
            }
            if (slot.outerHardpoint != null) slot.outerHardpoint.HideForDetachedWing();

            if (slot.part == JetPartType.WingLeft)
            {
                DetachMappedHardpoints(WingBreakPiece.LeftMain, true, false);
                DetachMappedHardpoints(WingBreakPiece.LeftOuter, true, false);
            }
            else if (slot.part == JetPartType.WingRight)
            {
                DetachMappedHardpoints(WingBreakPiece.RightMain, true, false);
                DetachMappedHardpoints(WingBreakPiece.RightOuter, true, false);
            }

            SetStubsActive(slot, true);

            Vector3 spawnPos = (slot.intactObjects != null && slot.intactObjects.Length > 0 && slot.intactObjects[0] != null)
                ? slot.intactObjects[0].transform.position
                : (damageReceiver != null ? damageReceiver.GetPartWorldCenter(slot.part) : transform.position);
            Quaternion spawnRot = (slot.intactObjects != null && slot.intactObjects.Length > 0 && slot.intactObjects[0] != null)
                ? slot.intactObjects[0].transform.rotation
                : transform.rotation;

            if (slot.pooledDetachedPiece != null)
            {
                slot.pooledDetachedPiece.transform.SetPositionAndRotation(spawnPos, spawnRot);
                slot.pooledDetachedPiece.SetActive(true);
                slot.debrisTimer = DebrisLifetimeSeconds;
                PlayParticles(slot.debrisParticles);
                ApplyDebrisImpulse(slot.pooledRb, spawnPos);
            }
            VFXPoolManager.PlayOneShot(VfxType.HitSparks, spawnPos, Quaternion.identity, 2.2f);

            Debug.Log($"[PartDetacher] Detached {slot.part} at {spawnPos} (hid {hiddenCount} visual part(s)).");
        }

        private void ApplyDebrisImpulse(Rigidbody rbTarget, Vector3 spawnPos)
        {
            if (rbTarget == null) return;
            Vector3 jetVel = jetRigidbody != null ? jetRigidbody.linearVelocity : Vector3.zero;
            Vector3 outward = spawnPos - transform.position;
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized * 4.5f : transform.up * 4.5f;
            rbTarget.linearVelocity = jetVel + outward + Vector3.up * 2.0f;
            rbTarget.angularVelocity = new Vector3(
                UnityEngine.Random.Range(-4f, 4f),
                UnityEngine.Random.Range(-3f, 3f),
                UnityEngine.Random.Range(-6f, 6f));
        }

        private void HandlePartsReset()
        {
            if (slots == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                DetachablePartSlot slot = slots[i];
                if (slot == null) continue;

                slot.detached = false;
                slot.outerDetached = false;
                slot.debrisTimer = 0f;
                slot.outerDebrisTimer = 0f;
                SetStubsActive(slot, !slot.createdPlaceholderStub);
                if (slot.pooledDetachedPiece != null)
                {
                    StopParticles(slot.debrisParticles);
                    slot.pooledDetachedPiece.SetActive(false);
                }
                if (slot.pooledOuterPiece != null)
                {
                    StopParticles(slot.outerDebrisParticles);
                    slot.pooledOuterPiece.SetActive(false);
                }

                if (slot.intactObjects != null)
                {
                    for (int j = 0; j < slot.intactObjects.Length; j++)
                    {
                        if (slot.intactObjects[j] != null) slot.intactObjects[j].SetActive(true);
                    }
                }
                if (slot.outerPieceObject != null) slot.outerPieceObject.SetActive(true);
            }

            ResetHardpointDebrisVisuals();
        }

        private void DetachMappedHardpoints(WingBreakPiece piece, bool includeWholeWingOnly, bool isOuterDebris)
        {
            if (hardpointBreakTable == null) return;
            for (int i = 0; i < hardpointBreakTable.Length; i++)
            {
                HardpointBreakMapping m = hardpointBreakTable[i];
                if (m == null || m.piece != piece) continue;
                if (m.detachWithWholeWingOnly && !includeWholeWingOnly) continue;
                if (m.hardpoint == null) continue;

                bool hadWeapon = m.hardpoint.RemainingOrdnance > 0;
                GameObject debrisVis = isOuterDebris ? m.outerDebrisVisual : m.mainDebrisVisual;
                if (debrisVis != null) debrisVis.SetActive(hadWeapon);
                if (hadWeapon) m.hardpoint.HideForDetachedWing();
            }
        }

        private void ResetHardpointDebrisVisuals()
        {
            if (hardpointBreakTable == null) return;
            for (int i = 0; i < hardpointBreakTable.Length; i++)
            {
                HardpointBreakMapping m = hardpointBreakTable[i];
                if (m == null) continue;
                if (m.outerDebrisVisual != null) m.outerDebrisVisual.SetActive(false);
                if (m.mainDebrisVisual != null) m.mainDebrisVisual.SetActive(false);
            }
        }
    }

    public class DebrisGroundImpact : MonoBehaviour
    {
        private bool impacted;

        private void OnEnable()
        {
            impacted = false;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (impacted) return;
            impacted = true;
            Vector3 pos = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            Vector3 norm = collision.contactCount > 0 ? collision.GetContact(0).normal : Vector3.up;
            if (VFXPoolManager.Instance != null)
            {
                VFXPoolManager.PlayExplosionForRadius(VfxType.MissileExplosion, pos, Quaternion.identity, 14f, true, norm);
            }
        }
    }
}
