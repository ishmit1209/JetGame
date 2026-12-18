using System.IO;
using JetCombat.World;
using UnityEditor;
using UnityEngine;

namespace JetCombat.Editor
{
    public static class AlpineTerrainGenerator
    {
        private const string HeightmapsFolder = "Assets/_Game/Terrain/Heightmaps";
        private const int TargetRes = 4097;

        [MenuItem("Jet Combat/Terrain/Generate Alpine Terrain (4097x4097)")]
        public static void GenerateAlpineTerrain()
        {
            if (!Directory.Exists(HeightmapsFolder)) Directory.CreateDirectory(HeightmapsFolder);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineTerrain] No active Terrain found in scene.");
                return;
            }

            TerrainBiomeProfile profile = TerrainHeightmapImporter.LoadOrCreateDefaultProfile();
            float[,] heights = BuildErodedAlpineHeights(TargetRes, profile);
            TerrainHeightmapImporter.ApplyToTerrain(terrain, profile, heights);

            Debug.Log($"[AlpineTerrain] Generated {TargetRes}x{TargetRes} eroded alpine terrain ({profile.terrainSizeMeters}m x {profile.maxHeightMeters}m).");
        }

        private static float[,] BuildErodedAlpineHeights(int res, TerrainBiomeProfile p)
        {
            float[,] h = new float[res, res];
            float inv = 1f / (res - 1);
            float baseFloorNorm = Mathf.Clamp01((0f - p.baseElevationOffset) / p.maxHeightMeters);

            // Pass 1: Ridged alpine peaks, central valley corridor & river channel
            for (int y = 0; y < res; y++)
            {
                float nz = y * inv;
                float wz = p.terrainOriginXZ.y + nz * p.terrainSizeMeters;

                for (int x = 0; x < res; x++)
                {
                    float nx = x * inv;
                    float wx = p.terrainOriginXZ.x + nx * p.terrainSizeMeters;

                    float ridge = RidgedFbm(nx * 6.5f + 1.3f, nz * 6.5f + 2.7f, 5);
                    float detail = RidgedFbm(nx * 20f + 7.1f, nz * 20f + 4.2f, 3) * 0.14f;
                    float mtnMask = Mathf.Clamp01((Mathf.Abs(wx) - 1100f) / 3600f);
                    mtnMask = mtnMask * mtnMask * (3f - 2f * mtnMask);

                    // Distant perimeter wall around the 12x12 km map
                    float edgeX = Mathf.Clamp01((Mathf.Abs(wx) - 4400f) / 1500f);
                    float edgeZ = Mathf.Clamp01((Mathf.Abs(wz - 1000f) - 4500f) / 1500f);
                    float rim = Mathf.Max(edgeX, edgeZ);
                    mtnMask = Mathf.Max(mtnMask, rim * 0.9f);

                    // Gently meandering valley river channel east of runway
                    float riverCenterX = 720f + Mathf.Sin(wz * 0.0008f) * 340f;
                    float riverDist = Mathf.Abs(wx - riverCenterX);
                    float riverCarve = 0f;
                    if (Mathf.Abs(wx) > 350f && riverDist < 220f)
                    {
                        float rt = 1f - riverDist / 220f;
                        riverCarve = rt * rt * 0.025f;
                    }

                    float mountainHeight = (ridge * 0.78f + detail) * mtnMask;
                    float rollingValley = Mathf.PerlinNoise(nx * 9f + 4f, nz * 9f + 1f) * 0.025f * (1f - mtnMask * 0.5f);
                    h[y, x] = Mathf.Clamp01(baseFloorNorm + mountainHeight + rollingValley - riverCarve);
                }
            }

            // Pass 2: Fast thermal-style talus smoothing on steep slopes (erosion pass)
            float[,] temp = new float[res, res];
            System.Array.Copy(h, temp, h.Length);
            const float talus = 0.0042f;
            for (int y = 1; y < res - 1; y++)
            {
                for (int x = 1; x < res - 1; x++)
                {
                    float c = h[y, x];
                    float avg = (h[y - 1, x] + h[y + 1, x] + h[y, x - 1] + h[y, x + 1]) * 0.25f;
                    float diff = c - avg;
                    if (Mathf.Abs(diff) > talus)
                    {
                        temp[y, x] = c - diff * 0.32f;
                    }
                }
            }

            return temp;
        }

        private static float RidgedFbm(float x, float z, int octaves)
        {
            float sum = 0f;
            float amp = 0.55f;
            float freq = 1f;
            float weight = 1f;

            for (int i = 0; i < octaves; i++)
            {
                float n = Mathf.PerlinNoise(x * freq, z * freq);
                float signal = 1f - Mathf.Abs(n * 2f - 1f);
                signal *= signal * weight;
                weight = Mathf.Clamp01(signal * 1.8f);
                sum += signal * amp;
                freq *= 2.08f;
                amp *= 0.48f;
            }
            return Mathf.Clamp01(sum);
        }
    }
}
