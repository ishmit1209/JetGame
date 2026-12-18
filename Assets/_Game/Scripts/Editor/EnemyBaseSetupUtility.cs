using System.Collections.Generic;
using JetCombat.Enemies;
using JetCombat.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace JetCombat.Editor
{
    public static class EnemyBaseSetupUtility
    {
        private struct PropDef
        {
            public string prefabName;
            public string sourceChild;
            public string displayName;
            public Vector3 visualEuler;
            public float uniformScale;
            public float hp;
            public int score;
            public float armorMult;
            public bool isVehicle;
        }

        [MenuItem("Tools/Jet Combat/Fix Enemy Base Props & Pad")]
        public static void Run()
        {
            const string outDir = "Assets/_Game/Prefabs/Enemies/BaseProps";
            EnsureFolder("Assets/_Game/Prefabs/Enemies", "BaseProps");

            GameObject airbaseAssets = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/Airbase_Assets.prefab");
            if (airbaseAssets == null)
            {
                Debug.LogError("[EnemyBaseSetup] Airbase_Assets.prefab not found!");
                return;
            }

            // Every AST_* mesh in Airbase_Assets.fbx has +Z as up in mesh space.
            // Euler (-90, yaw, 0) maps mesh +Z -> world +Y and aligns long axis cleanly.
            PropDef[] defs =
            {
                new PropDef { prefabName = "Prop_HangarDouble", sourceChild = "AST_1_hangar_double_front", displayName = "Command Hangar", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1f, hp = 260f, score = 250, armorMult = 0.35f },
                new PropDef { prefabName = "Prop_Shelter", sourceChild = "AST_SHELTER_no_wall_Grass", displayName = "Aircraft Shelter", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1f, hp = 220f, score = 200, armorMult = 0.35f },
                new PropDef { prefabName = "Prop_HangarSmall", sourceChild = "AST_hangar_007", displayName = "Maintenance Hangar", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1f, hp = 220f, score = 200, armorMult = 0.35f },
                new PropDef { prefabName = "Prop_Barracks", sourceChild = "AST_hangar_008", displayName = "Barracks", visualEuler = new Vector3(-90f, 90f, 0f), uniformScale = 1f, hp = 140f, score = 150, armorMult = 0.65f },
                new PropDef { prefabName = "Prop_ControlTower", sourceChild = "AST_tower_building", displayName = "Control Tower", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1f, hp = 200f, score = 220, armorMult = 0.40f },
                new PropDef { prefabName = "Prop_CommsMast", sourceChild = "AST_GSM_001", displayName = "Comms Tower", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1f, hp = 90f, score = 150, armorMult = 0.75f },
                new PropDef { prefabName = "Prop_FuelTank", sourceChild = "AST_tank_003", displayName = "Fuel Tank", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 2.8f, hp = 95f, score = 180, armorMult = 0.85f },
                new PropDef { prefabName = "Prop_FuelCistern", sourceChild = "AST_cistern_001", displayName = "Fuel Cistern", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 3.2f, hp = 85f, score = 180, armorMult = 0.85f },
                new PropDef { prefabName = "Prop_Bunker", sourceChild = "AST_protection_002", displayName = "Bunker", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 8.0f, hp = 260f, score = 200, armorMult = 0.30f },
                new PropDef { prefabName = "Prop_Antenna", sourceChild = "AST_antenna_001", displayName = "Radar Antenna", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 2.8f, hp = 80f, score = 150, armorMult = 0.80f },
                new PropDef { prefabName = "Prop_Truck", sourceChild = "AST_truck_001", displayName = "Supply Truck", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1.25f, hp = 70f, score = 120, armorMult = 0.90f, isVehicle = true },
                new PropDef { prefabName = "Prop_Humvee", sourceChild = "AST_hummer_001", displayName = "Recon Humvee", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1.6f, hp = 65f, score = 110, armorMult = 0.90f, isVehicle = true },
                new PropDef { prefabName = "Prop_FuelTruck", sourceChild = "AST_tank_car_001", displayName = "Fuel Truck", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1.6f, hp = 75f, score = 180, armorMult = 0.85f, isVehicle = true },
                new PropDef { prefabName = "Prop_APC", sourceChild = "AST_APC_001", displayName = "Armored APC", visualEuler = new Vector3(-90f, 0f, 0f), uniformScale = 1.25f, hp = 140f, score = 150, armorMult = 0.35f, isVehicle = true }
            };

            var createdPrefabs = new Dictionary<string, GameObject>();
            foreach (var d in defs)
            {
                Transform src = FindChildRecursive(airbaseAssets.transform, d.sourceChild);
                if (src == null)
                {
                    Debug.LogWarning($"[EnemyBaseSetup] Missing child {d.sourceChild}");
                    continue;
                }

                GameObject root = new GameObject(d.prefabName);
                root.transform.position = Vector3.zero;
                root.transform.rotation = Quaternion.identity;

                GameObject visual = Object.Instantiate(src.gameObject, root.transform);
                visual.name = "Visual";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.Euler(d.visualEuler);
                visual.transform.localScale = Vector3.one * d.uniformScale;

                Bounds b = CalculateWorldBounds(visual);
                visual.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);

                BoxCollider col = root.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, b.size.y * 0.5f, 0f);
                col.size = new Vector3(Mathf.Max(2f, b.size.x), Mathf.Max(1.5f, b.size.y), Mathf.Max(2f, b.size.z));

                GroundTarget gt = root.AddComponent<GroundTarget>();
                gt.ConfigureTarget(true, d.isVehicle ? 80f : 70f, d.isVehicle ? 1.3f : 1.5f, d.hp, null, d.displayName, d.score, d.armorMult);

                string assetPath = $"{outDir}/{d.prefabName}.prefab";
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                Object.DestroyImmediate(root);
                createdPrefabs[d.prefabName] = saved;

                Debug.Log($"[EnemyBaseSetup] Saved {d.prefabName}: size=({b.size.x:F1}, {b.size.y:F1}, {b.size.z:F1})");
            }

            // Create URP Lit materials for base road, apron, and perimeter wall
            Material roadMat = EnsureLitMaterial("Assets/_Game/Data/Materials/BaseRoadMat.mat", new Color(0.16f, 0.17f, 0.19f, 1f), 0.18f);
            Material apronMat = EnsureLitMaterial("Assets/_Game/Data/Materials/BaseApronMat.mat", new Color(0.36f, 0.36f, 0.34f, 1f), 0.12f);
            Material wallMat = EnsureLitMaterial("Assets/_Game/Data/Materials/BaseWallMat.mat", new Color(0.42f, 0.40f, 0.36f, 1f), 0.10f);

            // Flatten & paint Terrain pad under Enemy Base (0, 0, 5700)
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/_Game/Data/Terrain/FlightTestTerrainData.asset");
            if (td != null)
            {
                FlattenAndPaintEnemyBasePad(td, new Vector3(0f, 0f, 5700f), 640f, 560f, 60f);
            }

            // Wire prefabs & materials onto GroundEnemySpawner in FlightTest.unity
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string prevScene = activeScene.path;
            bool openedFlightTest = prevScene != "Assets/_Game/Scenes/FlightTest.unity";
            var flightScene = openedFlightTest
                ? EditorSceneManager.OpenScene("Assets/_Game/Scenes/FlightTest.unity", OpenSceneMode.Single)
                : activeScene;

            GroundEnemySpawner spawner = Object.FindAnyObjectByType<GroundEnemySpawner>();
            if (spawner != null)
            {
                SerializedObject so = new SerializedObject(spawner);
                AssignPrefab(so, "propHangarDouble", createdPrefabs, "Prop_HangarDouble");
                AssignPrefab(so, "propShelter", createdPrefabs, "Prop_Shelter");
                AssignPrefab(so, "propHangarSmall", createdPrefabs, "Prop_HangarSmall");
                AssignPrefab(so, "propBarracks", createdPrefabs, "Prop_Barracks");
                AssignPrefab(so, "propControlTower", createdPrefabs, "Prop_ControlTower");
                AssignPrefab(so, "propCommsMast", createdPrefabs, "Prop_CommsMast");
                AssignPrefab(so, "propFuelTank", createdPrefabs, "Prop_FuelTank");
                AssignPrefab(so, "propFuelCistern", createdPrefabs, "Prop_FuelCistern");
                AssignPrefab(so, "propBunker", createdPrefabs, "Prop_Bunker");
                AssignPrefab(so, "propAntenna", createdPrefabs, "Prop_Antenna");
                AssignPrefab(so, "propTruck", createdPrefabs, "Prop_Truck");
                AssignPrefab(so, "propHumvee", createdPrefabs, "Prop_Humvee");
                AssignPrefab(so, "propFuelTruck", createdPrefabs, "Prop_FuelTruck");
                AssignPrefab(so, "propApc", createdPrefabs, "Prop_APC");

                SetProp(so, "roadMaterial", roadMat);
                SetProp(so, "apronMaterial", apronMat);
                SetProp(so, "wallMaterial", wallMat);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(spawner);
                EditorSceneManager.SaveScene(flightScene);
            }

            if (openedFlightTest && !string.IsNullOrEmpty(prevScene))
            {
                EditorSceneManager.OpenScene(prevScene, OpenSceneMode.Single);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[EnemyBaseSetup] Completed prop normalization, terrain pad flattening/painting, and spawner wiring.");
        }

        private static void AssignPrefab(SerializedObject so, string propName, Dictionary<string, GameObject> map, string key)
        {
            if (map.TryGetValue(key, out GameObject go))
            {
                SetProp(so, propName, go);
            }
        }

        private static void SetProp(SerializedObject so, string propName, Object val)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p != null) p.objectReferenceValue = val;
        }

        private static Material EnsureLitMaterial(string path, Color color, float smoothness)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(urpLit != null ? urpLit : Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void FlattenAndPaintEnemyBasePad(TerrainData td, Vector3 worldCenter, float widthX, float depthZ, float blendMargin)
        {
            // FlightTest terrain is centered at (-size.x/2, 0, -size.z/2)
            Vector3 tPos = new Vector3(-td.size.x * 0.5f, 0f, -td.size.z * 0.5f);
            int hRes = td.heightmapResolution;
            float[,] heights = td.GetHeights(0, 0, hRes, hRes);

            float normCX = Mathf.Clamp01((worldCenter.x - tPos.x) / td.size.x);
            float normCZ = Mathf.Clamp01((worldCenter.z - tPos.z) / td.size.z);
            float targetNormH = heights[Mathf.RoundToInt(normCZ * (hRes - 1)), Mathf.RoundToInt(normCX * (hRes - 1))];

            float halfX = widthX * 0.5f;
            float halfZ = depthZ * 0.5f;

            for (int y = 0; y < hRes; y++)
            {
                float wz = tPos.z + (y / (float)(hRes - 1)) * td.size.z;
                float dz = Mathf.Max(0f, Mathf.Abs(wz - worldCenter.z) - halfZ);
                if (dz > blendMargin) continue;

                for (int x = 0; x < hRes; x++)
                {
                    float wx = tPos.x + (x / (float)(hRes - 1)) * td.size.x;
                    float dx = Mathf.Max(0f, Mathf.Abs(wx - worldCenter.x) - halfX);
                    float distOut = Mathf.Sqrt(dx * dx + dz * dz);
                    if (distOut > blendMargin) continue;

                    float t = Mathf.Clamp01(distOut / blendMargin);
                    float smooth = t * t * (3f - 2f * t);
                    heights[y, x] = Mathf.Lerp(targetNormH, heights[y, x], smooth);
                }
            }
            td.SetHeights(0, 0, heights);

            // Paint gravel/dirt layer over the flattened pad
            int aRes = td.alphamapResolution;
            int layers = td.alphamapLayers;
            if (layers >= 2)
            {
                float[,,] alpha = td.GetAlphamaps(0, 0, aRes, aRes);
                int padLayer = layers >= 4 ? 3 : 1; // sand/gravel if 4 layers, else dirt

                for (int y = 0; y < aRes; y++)
                {
                    float wz = tPos.z + (y / (float)(aRes - 1)) * td.size.z;
                    float dz = Mathf.Max(0f, Mathf.Abs(wz - worldCenter.z) - halfZ);
                    if (dz > blendMargin * 0.6f) continue;

                    for (int x = 0; x < aRes; x++)
                    {
                        float wx = tPos.x + (x / (float)(aRes - 1)) * td.size.x;
                        float dx = Mathf.Max(0f, Mathf.Abs(wx - worldCenter.x) - halfX);
                        float distOut = Mathf.Sqrt(dx * dx + dz * dz);
                        if (distOut > blendMargin * 0.6f) continue;

                        float w = 1f - Mathf.SmoothStep(0f, blendMargin * 0.6f, distOut);
                        for (int l = 0; l < layers; l++)
                        {
                            alpha[y, x, l] *= (1f - w);
                        }
                        alpha[y, x, padLayer] += w;
                    }
                }
                td.SetAlphamaps(0, 0, alpha);
            }

            EditorUtility.SetDirty(td);
            Debug.Log($"[EnemyBaseSetup] Flattened terrain pad at {worldCenter} (targetY={targetNormH * td.size.y:F1}m) and painted layer.");
        }

        private static Bounds CalculateWorldBounds(GameObject go)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return new Bounds(Vector3.zero, new Vector3(4f, 3f, 4f));
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }

        private static Transform FindChildRecursive(Transform root, string n)
        {
            if (root.name == n) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindChildRecursive(root.GetChild(i), n);
                if (f != null) return f;
            }
            return null;
        }

        private static void EnsureFolder(string parent, string folder)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{folder}"))
            {
                AssetDatabase.CreateFolder(parent, folder);
            }
        }
    }
}
