using System.Collections.Generic;
using JetCombat.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class AlpineVegetationBuilder
    {
        [MenuItem("Jet Combat/Terrain/Populate Vegetation & Details")]
        public static void PopulateVegetation()
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineVegetation] No active Terrain found.");
                return;
            }

            TerrainData td = terrain.terrainData;
            TerrainBiomeProfile profile = TerrainHeightmapImporter.LoadOrCreateDefaultProfile();

            GameObject pine = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/PineTree.prefab");
            GameObject broadleaf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/BroadleafTree.prefab");
            GameObject bush = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/Bush.prefab");
            GameObject boulder = FindOrCreateBoulderPrefab();

            var protos = new List<TreePrototype>();
            if (pine != null) protos.Add(new TreePrototype { prefab = pine, bendFactor = 0.2f });
            if (broadleaf != null) protos.Add(new TreePrototype { prefab = broadleaf, bendFactor = 0.25f });
            if (bush != null) protos.Add(new TreePrototype { prefab = bush, bendFactor = 0.3f });
            if (boulder != null) protos.Add(new TreePrototype { prefab = boulder, bendFactor = 0f });
            td.treePrototypes = protos.ToArray();

            if (protos.Count > 0)
            {
                var instances = new List<TreeInstance>(14000);
                int pineIdx = 0;
                int broadIdx = broadleaf != null ? 1 : 0;
                int bushIdx = bush != null ? (broadleaf != null ? 2 : 1) : 0;
                int rockIdx = protos.Count - 1;

                // Deterministic grid + jitter scatter (~12,000 trees/bushes/boulders)
                const int grid = 155;
                for (int gy = 0; gy < grid; gy++)
                {
                    for (int gx = 0; gx < grid; gx++)
                    {
                        float jx = Mathf.PerlinNoise(gx * 0.73f, gy * 0.91f);
                        float jz = Mathf.PerlinNoise(gx * 0.47f + 12f, gy * 0.63f + 8f);
                        float nx = Mathf.Clamp01((gx + jx) / grid);
                        float nz = Mathf.Clamp01((gy + jz) / grid);

                        float wx = profile.terrainOriginXZ.x + nx * profile.terrainSizeMeters;
                        float wz = profile.terrainOriginXZ.y + nz * profile.terrainSizeMeters;

                        if (IsInsidePad(wx, wz, profile.airbaseCenterXZ, profile.airbaseHalfSizeXZ + new Vector2(180f, 180f))) continue;
                        if (IsInsidePad(wx, wz, profile.enemyBaseCenterXZ, profile.enemyBaseHalfSizeXZ + new Vector2(180f, 180f))) continue;

                        float h = td.GetInterpolatedHeight(nx, nz);
                        float slope = td.GetSteepness(nx, nz);
                        float worldY = profile.baseElevationOffset + h;
                        if (worldY < profile.riverLevel + profile.baseElevationOffset + 8f) continue;

                        float forestNoise = Mathf.PerlinNoise(wx * 0.0018f + 5.2f, wz * 0.0018f + 2.9f);
                        if (h > 60f && h < profile.treeLineAltitude && slope < 27f && forestNoise > 0.42f)
                        {
                            int proto = (h < 550f && jx > 0.65f) ? broadIdx : ((jz > 0.78f) ? bushIdx : pineIdx);
                            float scale = Mathf.Lerp(0.85f, 1.45f, jx);
                            instances.Add(new TreeInstance
                            {
                                position = new Vector3(nx, h / profile.maxHeightMeters, nz),
                                prototypeIndex = proto,
                                widthScale = scale,
                                heightScale = scale * Mathf.Lerp(0.9f, 1.2f, jz),
                                rotation = jx * 6.28318f,
                                color = Color.white,
                                lightmapColor = Color.white
                            });
                        }
                        else if (boulder != null && h > 150f && h < profile.snowLineAltitude + 250f && slope > 14f && slope < 42f && jx > 0.76f)
                        {
                            float scale = Mathf.Lerp(1.2f, 3.8f, jz);
                            instances.Add(new TreeInstance
                            {
                                position = new Vector3(nx, h / profile.maxHeightMeters, nz),
                                prototypeIndex = rockIdx,
                                widthScale = scale,
                                heightScale = scale * 0.75f,
                                rotation = jx * 6.28318f,
                                color = Color.white,
                                lightmapColor = Color.white
                            });
                        }
                    }
                }
                td.SetTreeInstances(instances.ToArray(), true);
                Debug.Log($"[AlpineVegetation] Placed {instances.Count} trees, bushes, and boulders.");
            }

            // Meadow grass & wildflower details
            Texture2D grassTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/Data/Terrain/Textures/GrassTex.png");
            if (grassTex != null)
            {
                td.SetDetailResolution(512, 16);
                var grassProto = new DetailPrototype
                {
                    prototypeTexture = grassTex,
                    renderMode = DetailRenderMode.GrassBillboard,
                    minWidth = 0.8f,
                    maxWidth = 1.6f,
                    minHeight = 0.6f,
                    maxHeight = 1.3f,
                    healthyColor = new Color(0.32f, 0.52f, 0.20f, 1f),
                    dryColor = new Color(0.55f, 0.52f, 0.25f, 1f),
                    noiseSpread = 0.3f
                };
                var flowerProto = new DetailPrototype
                {
                    prototypeTexture = grassTex,
                    renderMode = DetailRenderMode.GrassBillboard,
                    minWidth = 0.5f,
                    maxWidth = 0.9f,
                    minHeight = 0.5f,
                    maxHeight = 0.9f,
                    healthyColor = new Color(0.90f, 0.82f, 0.32f, 1f),
                    dryColor = new Color(0.82f, 0.55f, 0.30f, 1f),
                    noiseSpread = 0.4f
                };
                td.detailPrototypes = new[] { grassProto, flowerProto };

                int dRes = td.detailResolution;
                int[,] grassLayer = new int[dRes, dRes];
                int[,] flowerLayer = new int[dRes, dRes];
                for (int y = 0; y < dRes; y++)
                {
                    float nz = y / (float)(dRes - 1);
                    float wz = profile.terrainOriginXZ.y + nz * profile.terrainSizeMeters;
                    for (int x = 0; x < dRes; x++)
                    {
                        float nx = x / (float)(dRes - 1);
                        float wx = profile.terrainOriginXZ.x + nx * profile.terrainSizeMeters;
                        if (IsInsidePad(wx, wz, profile.airbaseCenterXZ, profile.airbaseHalfSizeXZ)) continue;
                        if (IsInsidePad(wx, wz, profile.enemyBaseCenterXZ, profile.enemyBaseHalfSizeXZ)) continue;

                        float h = td.GetInterpolatedHeight(nx, nz);
                        float slope = td.GetSteepness(nx, nz);
                        if (h > 40f && h < 850f && slope < 20f)
                        {
                            float n = Mathf.PerlinNoise(wx * 0.01f, wz * 0.01f);
                            grassLayer[y, x] = n > 0.35f ? Mathf.RoundToInt(n * 8f) : 0;
                            flowerLayer[y, x] = n > 0.68f ? 2 : 0;
                        }
                    }
                }
                td.SetDetailLayer(0, 0, 0, grassLayer);
                td.SetDetailLayer(0, 0, 1, flowerLayer);
            }

            EditorUtility.SetDirty(td);
            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
        }

        private static bool IsInsidePad(float wx, float wz, Vector2 center, Vector2 halfSize)
        {
            return Mathf.Abs(wx - center.x) <= halfSize.x && Mathf.Abs(wz - center.y) <= halfSize.y;
        }

        private static GameObject FindOrCreateBoulderPrefab()
        {
            string[] guids = AssetDatabase.FindAssets("boulder t:Prefab", new[] { "Assets/_Game" });
            if (guids.Length > 0) return AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[0]));

            const string path = "Assets/_Game/Prefabs/Environment/AlpineBoulder.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "AlpineBoulder";
            go.transform.localScale = new Vector3(1.6f, 1.0f, 1.3f);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(lit) { color = new Color(0.36f, 0.35f, 0.33f, 1f) };
            mat.enableInstancing = true;
            AssetDatabase.CreateAsset(mat, "Assets/_Game/Data/Materials/AlpineBoulderMat.mat");
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return saved;
        }
    }
}
