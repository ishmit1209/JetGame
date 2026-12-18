using System.Collections.Generic;
using System.IO;
using JetCombat.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class AlpineTerrainLayersBuilder
    {
        private const string WorldTexturesFolder = "Assets/_Game/Textures/World";
        private const string GeneratedTexturesFolder = "Assets/_Game/Terrain/Textures";
        private const string TerrainLayersFolder = "Assets/_Game/Terrain/Layers";

        [MenuItem("Jet Combat/Terrain/Build Terrain Layers & Splat (7 Layers)")]
        public static void BuildTerrainLayersAndSplat()
        {
            if (!Directory.Exists(WorldTexturesFolder)) Directory.CreateDirectory(WorldTexturesFolder);
            if (!Directory.Exists(GeneratedTexturesFolder)) Directory.CreateDirectory(GeneratedTexturesFolder);
            if (!Directory.Exists(TerrainLayersFolder)) Directory.CreateDirectory(TerrainLayersFolder);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineTerrainLayers] No active Terrain found.");
                return;
            }

            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 2500f;
            terrain.drawInstanced = true;

            string[] worldTexPaths = CollectWorldTextures();
            TerrainData td = terrain.terrainData;
            TerrainLayer[] layers = BuildSevenLayers(worldTexPaths);
            td.terrainLayers = layers;

            TerrainBiomeProfile profile = TerrainHeightmapImporter.LoadOrCreateDefaultProfile();
            ApplySlopeHeightCurvatureSplat(td, profile);

            EditorUtility.SetDirty(td);
            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[AlpineTerrainLayers] Built {layers.Length} PBR layers and painted slope/height/curvature splatmap.");
        }

        private static string[] CollectWorldTextures()
        {
            var found = new List<string>();
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { WorldTexturesFolder });
            foreach (string g in guids)
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (!string.IsNullOrEmpty(p)) found.Add(p);
            }
            return found.ToArray();
        }

        private static TerrainLayer[] BuildSevenLayers(string[] worldTexPaths)
        {
            return new[]
            {
                CreateOrUpdateLayer("Layer_00_GrassMeadow", 32f, 0.12f, new Color(0.24f, 0.38f, 0.18f), new Color(0.16f, 0.28f, 0.11f), worldTexPaths, "grass", "meadow"),
                CreateOrUpdateLayer("Layer_01_ForestFloor", 24f, 0.10f, new Color(0.17f, 0.23f, 0.12f), new Color(0.11f, 0.15f, 0.08f), worldTexPaths, "forest", "moss"),
                CreateOrUpdateLayer("Layer_02_DryDirt", 28f, 0.08f, new Color(0.38f, 0.31f, 0.22f), new Color(0.27f, 0.22f, 0.15f), worldTexPaths, "dirt", "soil"),
                CreateOrUpdateLayer("Layer_03_ScreeGravel", 22f, 0.16f, new Color(0.40f, 0.39f, 0.37f), new Color(0.26f, 0.26f, 0.25f), worldTexPaths, "gravel", "scree", "sand"),
                CreateOrUpdateLayer("Layer_04_SteepRockCliff", 48f, 0.22f, new Color(0.33f, 0.33f, 0.35f), new Color(0.19f, 0.20f, 0.22f), worldTexPaths, "namaqualand", "cliff", "rock"),
                CreateOrUpdateLayer("Layer_05_Snow", 36f, 0.45f, new Color(0.92f, 0.95f, 0.98f), new Color(0.80f, 0.86f, 0.92f), worldTexPaths, "snow", "ice"),
                CreateOrUpdateLayer("Layer_06_Riverbed", 18f, 0.35f, new Color(0.22f, 0.24f, 0.22f), new Color(0.14f, 0.15f, 0.14f), worldTexPaths, "river", "pebble")
            };
        }

        private static TerrainLayer CreateOrUpdateLayer(
            string layerName,
            float tileSize,
            float smoothness,
            Color colA,
            Color colB,
            string[] worldTexPaths,
            params string[] keywords)
        {
            string assetPath = $"{TerrainLayersFolder}/{layerName}.terrainlayer";
            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(assetPath);
            if (layer == null)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, assetPath);
            }

            Texture2D albedo = FindWorldTexture(worldTexPaths, false, keywords);
            Texture2D normal = FindWorldTexture(worldTexPaths, true, keywords);
            if (albedo == null)
            {
                albedo = EnsureProceduralTexture($"{GeneratedTexturesFolder}/{layerName}_Albedo.png", colA, colB, false);
            }
            if (normal == null)
            {
                normal = EnsureProceduralTexture($"{GeneratedTexturesFolder}/{layerName}_Normal.png", colA, colB, true);
            }

            layer.diffuseTexture = albedo;
            layer.normalMapTexture = normal;
            layer.normalScale = 1.15f;
            layer.tileSize = new Vector2(tileSize, tileSize);
            layer.metallic = 0f;
            layer.smoothness = smoothness;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        private static Texture2D FindWorldTexture(string[] paths, bool wantNormal, params string[] keywords)
        {
            for (int i = 0; i < paths.Length; i++)
            {
                string lower = Path.GetFileNameWithoutExtension(paths[i]).ToLowerInvariant();
                bool isNormal = lower.Contains("norm") || lower.Contains("nrm") || lower.Contains("_nor");
                if (isNormal != wantNormal) continue;
                for (int k = 0; k < keywords.Length; k++)
                {
                    if (lower.Contains(keywords[k]))
                    {
                        return AssetDatabase.LoadAssetAtPath<Texture2D>(paths[i]);
                    }
                }
            }
            return null;
        }

        private static Texture2D EnsureProceduralTexture(string path, Color colA, Color colB, bool isNormal)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 256;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true, isNormal);
            float[,] h = new float[size, size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float v = y / (float)size;
                    // Seamless periodic noise approximation
                    float n = Mathf.PerlinNoise(Mathf.Cos(u * 6.28318f) * 2.2f + 5f, Mathf.Sin(v * 6.28318f) * 2.2f + 5f) * 0.6f +
                              Mathf.PerlinNoise(u * 16f + 1.3f, v * 16f + 2.7f) * 0.4f;
                    h[y, x] = n;
                    if (!isNormal)
                    {
                        tex.SetPixel(x, y, Color.Lerp(colA, colB, n));
                    }
                }
            }

            if (isNormal)
            {
                for (int y = 0; y < size; y++)
                {
                    int ym = (y - 1 + size) % size;
                    int yp = (y + 1) % size;
                    for (int x = 0; x < size; x++)
                    {
                        int xm = (x - 1 + size) % size;
                        int xp = (x + 1) % size;
                        float dx = (h[y, xp] - h[y, xm]) * 2.5f;
                        float dy = (h[yp, x] - h[ym, x]) * 2.5f;
                        Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                        tex.SetPixel(x, y, new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f));
                    }
                }
            }

            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = 8;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void ApplySlopeHeightCurvatureSplat(TerrainData td, TerrainBiomeProfile profile)
        {
            td.alphamapResolution = 1025;
            int aRes = td.alphamapResolution;
            int layers = td.alphamapLayers;
            if (layers < 7) return;

            float[,,] alpha = new float[aRes, aRes, layers];
            float inv = 1f / (aRes - 1);

            for (int y = 0; y < aRes; y++)
            {
                float nz = y * inv;
                float wz = profile.terrainOriginXZ.y + nz * profile.terrainSizeMeters;
                for (int x = 0; x < aRes; x++)
                {
                    float nx = x * inv;
                    float wx = profile.terrainOriginXZ.x + nx * profile.terrainSizeMeters;

                    float h = td.GetInterpolatedHeight(nx, nz);
                    float slope = td.GetSteepness(nx, nz);
                    float hL = td.GetInterpolatedHeight(Mathf.Clamp01(nx - inv), nz);
                    float hR = td.GetInterpolatedHeight(Mathf.Clamp01(nx + inv), nz);
                    float hD = td.GetInterpolatedHeight(nx, Mathf.Clamp01(nz - inv));
                    float hU = td.GetInterpolatedHeight(nx, Mathf.Clamp01(nz + inv));
                    float curvature = (hL + hR + hD + hU) * 0.25f - h; // >0 in gullies, <0 on ridges

                    float macroNoise = Mathf.PerlinNoise(wx * 0.0025f + 3.1f, wz * 0.0025f + 7.4f);

                    // 0: Grass, 1: Forest, 2: Dirt, 3: Scree, 4: Cliff, 5: Snow, 6: Riverbed
                    float wGrass = Mathf.SmoothStep(900f, 150f, h) * Mathf.SmoothStep(24f, 8f, slope) * (0.6f + 0.4f * macroNoise);
                    float wForest = Mathf.SmoothStep(180f, 450f, h) * Mathf.SmoothStep(profile.treeLineAltitude + 150f, 950f, h) * Mathf.SmoothStep(28f, 12f, slope);
                    float wDirt = Mathf.SmoothStep(1200f, 300f, h) * Mathf.SmoothStep(12f, 22f, slope) * (1f - macroNoise) * 0.65f;
                    float wScree = Mathf.SmoothStep(900f, 1500f, h) * Mathf.SmoothStep(34f, 18f, slope) + Mathf.Clamp01(curvature * 0.08f) * 0.4f;
                    float wCliff = Mathf.SmoothStep(profile.cliffSlopeDeg - 6f, profile.cliffSlopeDeg + 10f, slope) * 1.6f;
                    float wSnow = Mathf.SmoothStep(profile.snowLineAltitude - 180f - curvature * 25f, profile.snowLineAltitude + 120f, h) *
                                  Mathf.SmoothStep(profile.snowMaxSlopeDeg + 8f, profile.snowMaxSlopeDeg - 10f, slope) * 1.4f;
                    float wRiver = Mathf.SmoothStep(profile.riverLevel + 18f, profile.riverLevel - 15f, h) * Mathf.SmoothStep(22f, 5f, slope);

                    float sum = wGrass + wForest + wDirt + wScree + wCliff + wSnow + wRiver;
                    if (sum < 0.0001f) { wGrass = 1f; sum = 1f; }

                    alpha[y, x, 0] = wGrass / sum;
                    alpha[y, x, 1] = wForest / sum;
                    alpha[y, x, 2] = wDirt / sum;
                    alpha[y, x, 3] = wScree / sum;
                    alpha[y, x, 4] = wCliff / sum;
                    alpha[y, x, 5] = wSnow / sum;
                    alpha[y, x, 6] = wRiver / sum;
                }
            }

            td.SetAlphamaps(0, 0, alpha);
        }
    }
}
