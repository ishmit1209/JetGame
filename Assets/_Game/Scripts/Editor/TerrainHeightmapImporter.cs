using System.IO;
using JetCombat.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class TerrainHeightmapImporter
    {
        private const int TargetRes = 4097;

        [MenuItem("Jet Combat/Terrain/Import Heightmap")]
        public static void ImportHeightmapMenu()
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                EditorUtility.DisplayDialog("Import Heightmap", "No active Terrain found in the scene.", "OK");
                return;
            }

            string path = EditorUtility.OpenFilePanel("Select 16-bit RAW or PNG Heightmap", "Assets/_Game/Terrain/Heightmaps", "raw,r16,png");
            if (string.IsNullOrEmpty(path)) return;

            TerrainBiomeProfile profile = LoadOrCreateDefaultProfile();
            float[,] heights = LoadAndResampleHeightmap(path, TargetRes);
            if (heights == null)
            {
                EditorUtility.DisplayDialog("Import Heightmap", "Failed to read heightmap file.", "OK");
                return;
            }

            ApplyToTerrain(terrain, profile, heights);
            Debug.Log($"[TerrainImporter] Imported {Path.GetFileName(path)} -> {TargetRes}x{TargetRes} ({profile.terrainSizeMeters}m x {profile.maxHeightMeters}m).");
        }

        public static TerrainBiomeProfile LoadOrCreateDefaultProfile()
        {
            const string path = "Assets/_Game/Data/Terrain/AlpineBiomeProfile.asset";
            var profile = AssetDatabase.LoadAssetAtPath<TerrainBiomeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<TerrainBiomeProfile>();
                if (!AssetDatabase.IsValidFolder("Assets/_Game/Data/Terrain"))
                {
                    AssetDatabase.CreateFolder("Assets/_Game/Data", "Terrain");
                }
                AssetDatabase.CreateAsset(profile, path);
                AssetDatabase.SaveAssets();
            }
            return profile;
        }

        public static void ApplyToTerrain(Terrain terrain, TerrainBiomeProfile profile, float[,] heights)
        {
            TerrainData td = terrain.terrainData;
            terrain.transform.position = new Vector3(profile.terrainOriginXZ.x, profile.baseElevationOffset, profile.terrainOriginXZ.y);
            td.heightmapResolution = TargetRes;
            td.size = new Vector3(profile.terrainSizeMeters, profile.maxHeightMeters, profile.terrainSizeMeters);
            terrain.drawInstanced = true;

            FlattenPads(heights, TargetRes, profile);
            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);

            var tc = terrain.GetComponent<TerrainCollider>();
            if (tc != null) tc.terrainData = td;

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
        }

        public static void FlattenPads(float[,] heights, int res, TerrainBiomeProfile p)
        {
            FlattenRectPad(heights, res, p, p.airbaseCenterXZ, p.airbaseHalfSizeXZ, p.airbaseWorldY, p.airbaseBlendMargin);
            FlattenRectPad(heights, res, p, p.enemyBaseCenterXZ, p.enemyBaseHalfSizeXZ, p.enemyBaseWorldY, p.enemyBaseBlendMargin);
        }

        private static void FlattenRectPad(float[,] heights, int res, TerrainBiomeProfile p, Vector2 centerXZ, Vector2 halfSizeXZ, float targetWorldY, float blendMargin)
        {
            float normH = Mathf.Clamp01((targetWorldY - p.baseElevationOffset) / p.maxHeightMeters);
            float invRes = 1f / (res - 1);

            for (int y = 0; y < res; y++)
            {
                float wz = p.terrainOriginXZ.y + y * invRes * p.terrainSizeMeters;
                float dz = Mathf.Max(0f, Mathf.Abs(wz - centerXZ.y) - halfSizeXZ.y);
                if (dz > blendMargin) continue;

                for (int x = 0; x < res; x++)
                {
                    float wx = p.terrainOriginXZ.x + x * invRes * p.terrainSizeMeters;
                    float dx = Mathf.Max(0f, Mathf.Abs(wx - centerXZ.x) - halfSizeXZ.x);
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist > blendMargin) continue;

                    float t = Mathf.Clamp01(dist / Mathf.Max(1f, blendMargin));
                    float smooth = t * t * (3f - 2f * t);
                    heights[y, x] = Mathf.Lerp(normH, heights[y, x], smooth);
                }
            }
        }

        private static float[,] LoadAndResampleHeightmap(string filePath, int targetRes)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".png")
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!tex.LoadImage(bytes)) { Object.DestroyImmediate(tex); return null; }

                float[,] result = new float[targetRes, targetRes];
                for (int y = 0; y < targetRes; y++)
                {
                    float v = y / (float)(targetRes - 1);
                    for (int x = 0; x < targetRes; x++)
                    {
                        float u = x / (float)(targetRes - 1);
                        result[y, x] = tex.GetPixelBilinear(u, v).grayscale;
                    }
                }
                Object.DestroyImmediate(tex);
                return result;
            }

            byte[] raw = File.ReadAllBytes(filePath);
            int srcRes = Mathf.RoundToInt(Mathf.Sqrt(raw.Length / 2f));
            if (srcRes * srcRes * 2 != raw.Length || srcRes < 33) return null;

            float[,] src = new float[srcRes, srcRes];
            for (int y = 0; y < srcRes; y++)
            {
                for (int x = 0; x < srcRes; x++)
                {
                    int idx = (y * srcRes + x) * 2;
                    ushort val = (ushort)(raw[idx] | (raw[idx + 1] << 8));
                    src[y, x] = val / 65535f;
                }
            }

            if (srcRes == targetRes) return src;

            float[,] resampled = new float[targetRes, targetRes];
            for (int y = 0; y < targetRes; y++)
            {
                float sy = (y / (float)(targetRes - 1)) * (srcRes - 1);
                int y0 = Mathf.FloorToInt(sy);
                int y1 = Mathf.Min(srcRes - 1, y0 + 1);
                float ty = sy - y0;
                for (int x = 0; x < targetRes; x++)
                {
                    float sx = (x / (float)(targetRes - 1)) * (srcRes - 1);
                    int x0 = Mathf.FloorToInt(sx);
                    int x1 = Mathf.Min(srcRes - 1, x0 + 1);
                    float tx = sx - x0;

                    float a = Mathf.Lerp(src[y0, x0], src[y0, x1], tx);
                    float b = Mathf.Lerp(src[y1, x0], src[y1, x1], tx);
                    resampled[y, x] = Mathf.Lerp(a, b, ty);
                }
            }
            return resampled;
        }
    }
}
