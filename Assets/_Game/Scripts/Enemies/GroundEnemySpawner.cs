using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using JetCombat.Missions;
using JetCombat.Weapons;

namespace JetCombat.Enemies
{
    [DefaultExecutionOrder(10)]
    public sealed class GroundEnemySpawner : MonoBehaviour
    {
        [Header("Combat Vehicle Prefabs")]
        [SerializeField] private GameObject radarPrefab, gunPrefab, strykerPrefab, radarStationPrefab, samRadarPrefab, samIrPrefab;
        [SerializeField] private GameObject airbaseAssetsPrefab;

        [Header("Normalized Base Prop Prefabs")]
        [SerializeField] private GameObject propHangarDouble;
        [SerializeField] private GameObject propShelter;
        [SerializeField] private GameObject propHangarSmall;
        [SerializeField] private GameObject propBarracks;
        [SerializeField] private GameObject propControlTower;
        [SerializeField] private GameObject propCommsMast;
        [SerializeField] private GameObject propFuelTank;
        [SerializeField] private GameObject propFuelCistern;
        [SerializeField] private GameObject propBunker;
        [SerializeField] private GameObject propAntenna;
        [SerializeField] private GameObject propTruck;
        [SerializeField] private GameObject propHumvee;
        [SerializeField] private GameObject propFuelTruck;
        [SerializeField] private GameObject propApc;

        [Header("Base Roads & Perimeter Materials")]
        [SerializeField] private Material roadMaterial;
        [SerializeField] private Material apronMaterial;
        [SerializeField] private Material wallMaterial;

        [Header("Layout Settings")]
        [SerializeField] private Vector3 baseWorldPosition = new Vector3(0f, 0f, 5700f);
        [SerializeField] private Transform[] spawnPoints;
        [SerializeField, Min(40f)] private float minVehicleSpacing = 45f;

        private readonly List<GameObject> spawnedObjects = new List<GameObject>(96);
        private readonly List<Vector3> occupiedPositions = new List<Vector3>(64);
        private readonly List<GroundEnemyVehicle> pooledVehicles = new List<GroundEnemyVehicle>(32);
        private readonly List<Vector3> initialPositions = new List<Vector3>(32);
        private readonly List<Quaternion> initialRotations = new List<Quaternion>(32);

        private struct CullEntry
        {
            public Renderer[] renderers;
            public Vector3 position;
            public float cullDistSq;
            public float shadowDistSq;
            public bool allowShadows;
            public bool isVisible;
            public bool shadowsOn;
        }
        private readonly List<CullEntry> cullEntries = new List<CullEntry>(64);
        private Transform playerTransform;
        private float cullTimer;
        private int cullCursor;

        private Transform baseInfraRoot;
        private bool hasSpawned;

        private void Awake()
        {
            SpawnInitial();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
            {
                RespawnAll();
            }

            UpdateDistanceCulling();
        }

        private void UpdateDistanceCulling()
        {
            if (cullEntries.Count == 0) return;
            cullTimer -= Time.unscaledDeltaTime;
            if (cullTimer > 0f) return;
            cullTimer = 0.2f; // 5 Hz staggered cull pass

            if (playerTransform == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null) playerTransform = p.transform;
                else
                {
                    var cam = UnityEngine.Camera.main;
                    if (cam != null) playerTransform = cam.transform;
                }
            }
            if (playerTransform == null) return;

            Vector3 pPos = playerTransform.position;
            int count = Mathf.Min(16, cullEntries.Count);
            for (int n = 0; n < count; n++)
            {
                cullCursor = (cullCursor + 1) % cullEntries.Count;
                CullEntry entry = cullEntries[cullCursor];
                if (entry.renderers == null) continue;

                float dSq = (entry.position - pPos).sqrMagnitude;
                bool vis = dSq <= entry.cullDistSq;
                bool shd = vis && entry.allowShadows && dSq <= entry.shadowDistSq;

                if (vis != entry.isVisible || shd != entry.shadowsOn)
                {
                    entry.isVisible = vis;
                    entry.shadowsOn = shd;
                    for (int r = 0; r < entry.renderers.Length; r++)
                    {
                        var rend = entry.renderers[r];
                        if (rend == null) continue;
                        rend.enabled = vis;
                        if (vis)
                        {
                            rend.shadowCastingMode = shd ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                    }
                    cullEntries[cullCursor] = entry;
                }
            }
        }

        private void SpawnInitial()
        {
            if (hasSpawned) return;
            hasSpawned = true;

            if (baseWorldPosition.sqrMagnitude > 1f)
            {
                SnapToTerrain(baseWorldPosition, Quaternion.identity, out Vector3 snappedBase, out _);
                transform.position = snappedBase;
            }

            MissionData.GetDifficultySpec(GameSession.SelectedDifficulty, out int totalGroundTargets, out float weaponShare, out _, out _);
            bool isFreeFly = GameSession.SelectedMode == SinglePlayerModeType.FreeFly;
            int weaponCount = Mathf.Clamp(Mathf.RoundToInt(totalGroundTargets * weaponShare), isFreeFly ? 0 : 2, totalGroundTargets);
            int plainCount = Mathf.Max(0, totalGroundTargets - weaponCount);

            MissionManager mission = FindAnyObjectByType<MissionManager>();
            occupiedPositions.Clear();

            Vector3 baseCenter = transform.position;

            // 1. Build base roads, hangar/bunker aprons, and perimeter wall with gates
            BuildBaseRoadsAndPerimeter(baseCenter);

            // 2. Spawn weapon vehicles on perimeter defense rings (>= 45m apart)
            int spawnedWeapon = 0;
            int spawnedPlain = 0;

            if (radarStationPrefab != null && spawnedWeapon < weaponCount)
            {
                Vector3 p = SnapPosOnly(baseCenter + new Vector3(130f, 0f, 110f));
                Quaternion facing = Quaternion.LookRotation(Vector3.back, Vector3.up);
                SpawnWeaponVehicle(radarStationPrefab, "Radar Station", p, facing, mission, true, false);
                spawnedWeapon++;
            }

            if (samRadarPrefab != null && spawnedWeapon < weaponCount)
            {
                Vector3 p = baseCenter + new Vector3(-250f, 0f, 220f);
                SnapToTerrain(p, Quaternion.LookRotation(Vector3.back, Vector3.up), out p, out Quaternion rot);
                SpawnWeaponVehicle(samRadarPrefab, "SAM Radar Launcher", p, rot, mission, true, true);
                spawnedWeapon++;
            }

            if (samIrPrefab != null && spawnedWeapon < weaponCount)
            {
                Vector3 p = baseCenter + new Vector3(250f, 0f, 220f);
                SnapToTerrain(p, Quaternion.LookRotation(Vector3.back, Vector3.up), out p, out Quaternion rot);
                SpawnWeaponVehicle(samIrPrefab, "SAM IR Launcher", p, rot, mission, true, true);
                spawnedWeapon++;
            }

            float ringAngleStep = 360f / Mathf.Max(1, weaponCount - spawnedWeapon);
            int ringAttempt = 0;
            while (spawnedWeapon < weaponCount && ringAttempt < 64)
            {
                float angle = (ringAttempt * ringAngleStep + 25f) * Mathf.Deg2Rad;
                float radius = (ringAttempt % 2 == 0) ? 295f : 365f;
                Vector3 candidate = baseCenter + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);

                GameObject prefab = ResolveWeaponPrefab(ringAttempt);
                if (prefab != null && FindFlatSpot(candidate, 50f, true, true, out Vector3 pos, out Quaternion rot))
                {
                    Vector3 outDir = (pos - baseCenter);
                    outDir.y = 0f;
                    Quaternion facing = outDir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(outDir.normalized, Vector3.up) : Quaternion.identity;
                    SnapToTerrain(pos, facing, out pos, out rot);
                    bool isKey = prefab == radarPrefab || prefab == radarStationPrefab || prefab == samRadarPrefab || prefab == samIrPrefab;
                    SpawnWeaponVehicle(prefab, prefab.name, pos, rot, mission, isKey, true);
                    spawnedWeapon++;
                }
                ringAttempt++;
            }

            // 3. Spawn neat courtyard / road-facing buildings (strictly vertical)
            SpawnCourtyardBuildings(baseCenter, mission, ref spawnedPlain, plainCount);

            // 4. Spawn moving convoys strictly along the base ring road & connecting road
            int remainingForConvoys = Mathf.Max(0, plainCount - spawnedPlain);
            if (remainingForConvoys > 0)
            {
                SpawnRoadConvoys(baseCenter, remainingForConvoys, mission);
            }
        }

        private void BuildBaseRoadsAndPerimeter(Vector3 center)
        {
            if (baseInfraRoot != null) Destroy(baseInfraRoot.gameObject);
            var rootGo = new GameObject("EnemyBase_RoadsAndPerimeter");
            rootGo.transform.position = center;
            baseInfraRoot = rootGo.transform;

            // Ring road loop: X in [-200, +200], Z in [-150, +150], width 12m
            const float roadW = 12f;
            const float roadY = 0.04f;
            const float apronY = 0.025f;

            // North & South ring segments
            CreateGroundStrip("Road_North", center + new Vector3(0f, 0f, 150f), 412f, roadW, roadY, roadMaterial, false);
            CreateGroundStrip("Road_South", center + new Vector3(0f, 0f, -150f), 412f, roadW, roadY, roadMaterial, false);
            // West & East ring segments (between north & south inner edges to avoid overlap)
            CreateGroundStrip("Road_West", center + new Vector3(-200f, 0f, 0f), roadW, 288f, roadY, roadMaterial, false);
            CreateGroundStrip("Road_East", center + new Vector3(200f, 0f, 0f), roadW, 288f, roadY, roadMaterial, false);

            // Central North-South avenue & East-West connecting road
            CreateGroundStrip("Road_CenterNS", center + new Vector3(0f, 0f, 0f), 10f, 288f, roadY, roadMaterial, false);
            CreateGroundStrip("Road_CenterEW", center + new Vector3(0f, 0f, 0f), 388f, 10f, roadY, roadMaterial, false);
            // South gate entry road
            CreateGroundStrip("Road_SouthEntry", center + new Vector3(0f, 0f, -205f), 14f, 98f, roadY, roadMaterial, false);

            // Aprons in front of West hangars/shelters and East barracks/fuel courtyard
            CreateGroundStrip("Apron_WestHangars", center + new Vector3(-115f, 0f, 55f), 90f, 80f, apronY, apronMaterial, false);
            CreateGroundStrip("Apron_EastBarracks", center + new Vector3(110f, 0f, -55f), 85f, 70f, apronY, apronMaterial, false);
            CreateGroundStrip("Apron_FuelDepot", center + new Vector3(115f, 0f, 70f), 80f, 70f, apronY, apronMaterial, false);

            // Perimeter walls (520m x 420m) with 36m wide South Gate at X=0
            const float wallH = 3.5f;
            const float wallT = 1.5f;
            CreateWallSegment("Wall_North", center + new Vector3(0f, 0f, 210f), 520f, wallH, wallT);
            CreateWallSegment("Wall_West", center + new Vector3(-260f, 0f, 0f), wallT, wallH, 420f);
            CreateWallSegment("Wall_East", center + new Vector3(260f, 0f, 0f), wallT, wallH, 420f);
            CreateWallSegment("Wall_SouthLeft", center + new Vector3(-139f, 0f, -210f), 242f, wallH, wallT);
            CreateWallSegment("Wall_SouthRight", center + new Vector3(139f, 0f, -210f), 242f, wallH, wallT);

            if (roadMaterial != null) roadMaterial.enableInstancing = true;
            if (apronMaterial != null) apronMaterial.enableInstancing = true;
            if (wallMaterial != null) wallMaterial.enableInstancing = true;
            StaticBatchingUtility.Combine(baseInfraRoot.gameObject);
        }

        private void CreateGroundStrip(string stripName, Vector3 worldCenter, float sizeX, float sizeZ, float yOffset, Material mat, bool addCollider)
        {
            Vector3 snapped = SnapPosOnly(worldCenter);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = stripName;
            go.isStatic = true;
            go.transform.SetParent(baseInfraRoot, true);
            go.transform.position = new Vector3(snapped.x, snapped.y + yOffset - 0.05f, snapped.z);
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = new Vector3(sizeX, 0.1f, sizeZ);
            if (!addCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (mat != null) mr.sharedMaterial = mat;
            }
        }

        private void CreateWallSegment(string wallName, Vector3 worldCenter, float sizeX, float height, float sizeZ)
        {
            Vector3 snapped = SnapPosOnly(worldCenter);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = wallName;
            go.isStatic = true;
            go.transform.SetParent(baseInfraRoot, true);
            go.transform.position = new Vector3(snapped.x, snapped.y + height * 0.5f, snapped.z);
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = new Vector3(sizeX, height, sizeZ);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (wallMaterial != null) mr.sharedMaterial = wallMaterial;
            }
        }

        private void SpawnCourtyardBuildings(Vector3 baseCenter, MissionManager mission, ref int spawnedPlain, int plainBudget)
        {
            // Neat courtyard rows facing the central avenues & ring road (strictly vertical)
            (GameObject prefab, string display, Vector3 offset, float yawDeg, bool isKey)[] layout =
            {
                // West Airfield Row (facing +X East toward central avenue)
                (propHangarDouble, "Command Hangar", new Vector3(-135f, 0f, 75f), 90f, false),
                (propShelter, "Aircraft Shelter", new Vector3(-135f, 0f, 28f), 90f, false),
                (propHangarSmall, "Maintenance Hangar", new Vector3(-135f, 0f, -45f), 90f, false),
                (propControlTower, "Control Tower", new Vector3(-65f, 0f, 38f), 90f, false),

                // East Barracks & Fuel Courtyard (facing -X West toward central avenue)
                (propBarracks, "North Barracks", new Vector3(90f, 0f, -35f), 270f, false),
                (propBarracks, "South Barracks", new Vector3(90f, 0f, -82f), 270f, false),
                (propFuelTank, "Fuel Tank Alpha", new Vector3(110f, 0f, 55f), 0f, true),
                (propFuelTank, "Fuel Tank Bravo", new Vector3(110f, 0f, 95f), 0f, true),
                (propFuelCistern, "Fuel Cistern", new Vector3(60f, 0f, 75f), 270f, true),

                // North & South Guard / Comms Positions
                (propCommsMast, "Comms Tower", new Vector3(-55f, 0f, 105f), 0f, true),
                (propAntenna, "Radar Antenna", new Vector3(-55f, 0f, -95f), 180f, true),
                (propBunker, "Gate Bunker West", new Vector3(-42f, 0f, -182f), 180f, false),
                (propBunker, "Gate Bunker East", new Vector3(42f, 0f, -182f), 180f, false)
            };

            int structureCap = plainBudget > 4 ? Mathf.Min(layout.Length, plainBudget - 4) : Mathf.Min(layout.Length, plainBudget);

            for (int i = 0; i < structureCap; i++)
            {
                var item = layout[i];
                if (item.prefab == null) continue;

                Vector3 pos = SnapPosOnly(baseCenter + item.offset);
                Quaternion rot = Quaternion.Euler(0f, item.yawDeg, 0f); // Buildings stay strictly vertical!

                GameObject go = Instantiate(item.prefab, pos, rot);
                go.name = item.display;
                go.isStatic = true;

                bool isSmallProp = item.prefab == propFuelCistern || item.prefab == propAntenna || item.prefab == propCommsMast;
                RegisterForDistanceCulling(go, isSmallProp ? 800f : 3000f, isSmallProp ? 0f : 800f, !isSmallProp);

                GroundTarget gt = go.GetComponent<GroundTarget>();
                if (gt != null && mission != null)
                {
                    mission.RegisterGroundTarget(gt, item.isKey);
                }

                occupiedPositions.Add(pos);
                spawnedObjects.Add(go);
                spawnedPlain++;
            }
        }

        private void SpawnRoadConvoys(Vector3 baseCenter, int count, MissionManager mission)
        {
            if (count <= 0) return;

            // Route A: Ring road clockwise
            Vector3[] ringLoop =
            {
                SnapPosOnly(baseCenter + new Vector3(-200f, 0f, -150f)),
                SnapPosOnly(baseCenter + new Vector3(-200f, 0f, 150f)),
                SnapPosOnly(baseCenter + new Vector3(200f, 0f, 150f)),
                SnapPosOnly(baseCenter + new Vector3(200f, 0f, -150f))
            };

            // Route B: Inner courtyard figure/loop along central avenues
            Vector3[] innerLoop =
            {
                SnapPosOnly(baseCenter + new Vector3(0f, 0f, -150f)),
                SnapPosOnly(baseCenter + new Vector3(0f, 0f, 150f)),
                SnapPosOnly(baseCenter + new Vector3(200f, 0f, 150f)),
                SnapPosOnly(baseCenter + new Vector3(200f, 0f, 0f)),
                SnapPosOnly(baseCenter + new Vector3(-200f, 0f, 0f)),
                SnapPosOnly(baseCenter + new Vector3(-200f, 0f, -150f))
            };

            GameObject[] vehiclePrefabs = { propTruck, propHumvee, propFuelTruck, propApc };
            string[] vehicleNames = { "Supply Truck", "Recon Humvee", "Fuel Truck", "Armored APC" };

            int ringCount = Mathf.CeilToInt(count * 0.6f);
            for (int i = 0; i < count; i++)
            {
                bool useRing = i < ringCount;
                Vector3[] loop = useRing ? ringLoop : innerLoop;
                int localIdx = useRing ? i : (i - ringCount);
                int localTotal = useRing ? ringCount : (count - ringCount);

                float t = (float)localIdx / Mathf.Max(1, localTotal);
                int seg = Mathf.FloorToInt(t * loop.Length) % loop.Length;
                int nextSeg = (seg + 1) % loop.Length;
                float segT = (t * loop.Length) - Mathf.Floor(t * loop.Length);

                Vector3 rawPos = Vector3.Lerp(loop[seg], loop[nextSeg], segT);
                Vector3 dir = (loop[nextSeg] - loop[seg]).normalized;
                Quaternion baseFacing = dir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(dir, Vector3.up) : Quaternion.identity;

                // Vehicles align up to terrain normal
                SnapToTerrain(rawPos, baseFacing, out Vector3 pos, out Quaternion rot);

                int vIdx = i % vehiclePrefabs.Length;
                GameObject vPrefab = vehiclePrefabs[vIdx];
                if (vPrefab == null) continue;

                GameObject go = Instantiate(vPrefab, pos, rot);
                go.name = vehicleNames[vIdx];
                RegisterForDistanceCulling(go, 900f, 0f, false);

                var gt = go.GetComponent<GroundTarget>();
                if (gt != null && mission != null)
                {
                    mission.RegisterGroundTarget(gt, vPrefab == propFuelTruck);
                }

                var follower = go.AddComponent<ConvoyWaypointFollower>();
                follower.Initialize(loop, useRing ? 8.5f : 6.5f, nextSeg);

                occupiedPositions.Add(pos);
                spawnedObjects.Add(go);
            }
        }

        private void RegisterForDistanceCulling(GameObject go, float cullDist, float shadowDist, bool allowShadows)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null) continue;
                r.shadowCastingMode = allowShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null) mats[m].enableInstancing = true;
                }
            }
            cullEntries.Add(new CullEntry
            {
                renderers = rends,
                position = go.transform.position,
                cullDistSq = cullDist * cullDist,
                shadowDistSq = shadowDist * shadowDist,
                allowShadows = allowShadows,
                isVisible = true,
                shadowsOn = allowShadows
            });
        }

        private void SpawnWeaponVehicle(GameObject prefab, string objName, Vector3 pos, Quaternion rot, MissionManager mission, bool isKeyTarget, bool alignToNormal)
        {
            if (alignToNormal)
            {
                SnapToTerrain(pos, rot, out pos, out rot);
            }
            else
            {
                pos = SnapPosOnly(pos);
            }

            GameObject go = Instantiate(prefab, pos, rot);
            go.name = objName;
            occupiedPositions.Add(pos);
            spawnedObjects.Add(go);

            GroundEnemyVehicle vehicle = go.GetComponent<GroundEnemyVehicle>();
            if (vehicle != null)
            {
                pooledVehicles.Add(vehicle);
                initialPositions.Add(pos);
                initialRotations.Add(rot);
            }

            if (mission != null)
            {
                GroundTarget gt = go.GetComponent<GroundTarget>();
                if (gt != null) mission.RegisterGroundTarget(gt, isKeyTarget);
            }
        }

        public void RespawnAll()
        {
            if (!hasSpawned)
            {
                SpawnInitial();
                return;
            }

            for (int i = 0; i < pooledVehicles.Count; i++)
            {
                GroundEnemyVehicle vehicle = pooledVehicles[i];
                if (vehicle == null) continue;
                vehicle.transform.SetPositionAndRotation(initialPositions[i], initialRotations[i]);
                vehicle.ResetVehicle();
            }
        }

        private GameObject ResolveWeaponPrefab(int index)
        {
            int mod = index % 4;
            if (mod == 0 && gunPrefab != null) return gunPrefab;
            if (mod == 1 && strykerPrefab != null) return strykerPrefab;
            if (mod == 2 && radarPrefab != null) return radarPrefab;
            if (mod == 3 && samIrPrefab != null) return samIrPrefab;
            return gunPrefab != null ? gunPrefab : (strykerPrefab != null ? strykerPrefab : radarPrefab);
        }

        private bool FindFlatSpot(Vector3 desired, float searchRadius, bool enforceSpacing, bool alignNormal, out Vector3 snappedPos, out Quaternion alignedRot)
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                Vector3 candidate = desired;
                if (attempt > 0)
                {
                    float angle = (attempt * 30f) * Mathf.Deg2Rad;
                    float dist = Mathf.Lerp(10f, searchRadius, attempt / 11f);
                    candidate += new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);
                }

                SnapToTerrain(candidate, Quaternion.identity, out Vector3 pos, out Quaternion rot);
                float slope = Vector3.Angle(rot * Vector3.up, Vector3.up);
                if (slope > 22f) continue;
                if (enforceSpacing && !HasMinSpacing(pos)) continue;

                snappedPos = pos;
                alignedRot = alignNormal ? rot : Quaternion.identity;
                return true;
            }

            SnapToTerrain(desired, Quaternion.identity, out snappedPos, out alignedRot);
            if (!alignNormal) alignedRot = Quaternion.identity;
            return false;
        }

        private bool HasMinSpacing(Vector3 candidate)
        {
            float minSq = minVehicleSpacing * minVehicleSpacing;
            for (int i = 0; i < occupiedPositions.Count; i++)
            {
                Vector3 d = occupiedPositions[i] - candidate;
                d.y = 0f;
                if (d.sqrMagnitude < minSq) return false;
            }
            return true;
        }

        private static Vector3 SnapPosOnly(Vector3 worldPos)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null) return worldPos;
            float y = terrain.SampleHeight(worldPos) + terrain.transform.position.y;
            return new Vector3(worldPos.x, y, worldPos.z);
        }

        private static void SnapToTerrain(Vector3 worldPos, Quaternion baseRot, out Vector3 snappedPos, out Quaternion alignedRot)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                snappedPos = worldPos;
                alignedRot = baseRot;
                return;
            }

            TerrainData td = terrain.terrainData;
            Vector3 tPos = terrain.transform.position;
            float y = terrain.SampleHeight(worldPos) + tPos.y;
            snappedPos = new Vector3(worldPos.x, y, worldPos.z);

            float normX = Mathf.Clamp01((worldPos.x - tPos.x) / td.size.x);
            float normZ = Mathf.Clamp01((worldPos.z - tPos.z) / td.size.z);
            Vector3 normal = td.GetInterpolatedNormal(normX, normZ);
            Vector3 fwd = Vector3.ProjectOnPlane(baseRot * Vector3.forward, normal);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.ProjectOnPlane(Vector3.forward, normal);
            alignedRot = Quaternion.LookRotation(fwd.normalized, normal);
        }
    }
}
