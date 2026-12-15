using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class AlpineTerrainGenerator
    {
        private const string HeightmapsFolder = "Assets/_Game/Terrain/Heightmaps";

        [MenuItem("Jet Combat/Terrain/Generate Alpine Terrain (Part A)")]
        public static void GenerateAlpineTerrain()
        {
            if (!Directory.Exists(HeightmapsFolder)) Directory.CreateDirectory(HeightmapsFolder);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineTerrain] No active Terrain found in scene.");
                return;
            }

            TerrainData td = terrain.terrainData;
            const int res = 1025;
            const float maxHeight = 1800f;
            const float baseY = -180f;

            terrain.transform.position = new Vector3(-10000f, baseY, -10000f);
            td.heightmapResolution = res;
            td.size = new Vector3(20000f, maxHeight, 20000f);
            terrain.drawInstanced = true;

            float[,] heights = TryLoadCustomHeightmap(res);
            if (heights == null)
            {
                heights = BuildErodedAlpineHeights(res, baseY, maxHeight);
            }

            ApplyFlatPads(heights, res, baseY, maxHeight);
            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[AlpineTerrain] Generated {res}x{res} eroded alpine terrain (maxHeight={maxHeight}m, Runway=0m, EnemyBase=11.84m).");
        }

        private static float[,] TryLoadCustomHeightmap(int targetRes)
        {
            string[] files = Directory.GetFiles(HeightmapsFolder);
            foreach (string file in files)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".png")
                {
                    var importer = AssetImporter.GetAtPath(file) as TextureImporter;
                    if (importer != null && !importer.isReadable)
                    {
                        importer.isReadable = true;
                        importer.SaveAndReimport();
                    }
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(file);
                    if (tex != null)
                    {
                        float[,] h = new float[targetRes, targetRes];
                        for (int z = 0; z < targetRes; z++)
                        {
                            float v = z / (float)(targetRes - 1);
                            for (int x = 0; x < targetRes; x++)
                            {
                                float u = x / (float)(targetRes - 1);
                                float sample = tex.GetPixelBilinear(u, v).grayscale;
                                h[z, x] = Mathf.Lerp(0.10f, 0.95f, sample);
                            }
                        }
                        Debug.Log($"[AlpineTerrain] Loaded custom PNG heightmap: {file}");
                        return h;
                    }
                }
            }
            return null;
        }

        private static float[,] BuildErodedAlpineHeights(int res, float baseY, float maxHeight)
        {
            float[,] h = new float[res, res];
            float zeroNorm = (0f - baseY) / maxHeight; // 0.10 = 0m world Y

            // 1. Ridged multifractal alpine peaks + rolling valley floor
            for (int z = 0; z < res; z++)
            {
                float wz = -10000f + (z / (float)(res - 1)) * 20000f;
                for (int x = 0; x < res; x++)
                {
                    float wx = -10000f + (x / (float)(res - 1)) * 20000f;

                    float distRunway = Mathf.Sqrt(wx * wx * 0.65f + (wz - 1800f) * (wz - 1800f) * 0.28f);
                    float mountainMask = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((distRunway - 1400f) / 4800f));
                    float rimMask = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz)) - 6200f) / 3400f));

                    float ridge1 = RidgedFbm(wx * 0.00028f + 13.7f, wz * 0.00028f + 7.1f, 5);
                    float ridge2 = RidgedFbm(wx * 0.00062f - 4.3f, wz * 0.00062f + 19.4f, 4);
                    float valleyHills = Mathf.PerlinNoise(wx * 0.00035f + 50f, wz * 0.00035f + 50f);

                    float meters = valleyHills * 45f * mountainMask
                                 + ridge1 * 920f * mountainMask
                                 + ridge2 * 480f * Mathf.Max(mountainMask * 0.6f, rimMask)
                                 + rimMask * 420f;

                    h[z, x] = Mathf.Clamp01(zeroNorm + meters / maxHeight);
                }
            }

            // 2. Thermal erosion pass (sharpens ridges & fills talus gullies)
            const float talus = 0.0042f;
            for (int iter = 0; iter < 18; iter++)
            {
                for (int z = 1; z < res - 1; z++)
                {
                    for (int x = 1; x < res - 1; x++)
                    {
                        float center = h[z, x];
                        float maxDiff = 0f;
                        int bx = x, bz = z;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                float diff = center - h[z + dz, x + dx];
                                if (diff > maxDiff) { maxDiff = diff; bx = x + dx; bz = z + dz; }
                            }
                        }
                        if (maxDiff > talus)
                        {
                            float delta = (maxDiff - talus) * 0.35f;
                            h[z, x] -= delta;
                            h[bz, bx] += delta;
                        }
                    }
                }
            }

            // 3. Light hydraulic droplet erosion for natural gullies
            var rng = new System.Random(42);
            for (int d = 0; d < 28000; d++)
            {
                float px = rng.Next(2, res - 3);
                float pz = rng.Next(2, res - 3);
                float dirX = 0f, dirZ = 0f;
                float speed = 1f, water = 1f, sediment = 0f;

                for (int step = 0; step < 26; step++)
                {
                    int ix = (int)px;
                    int iz = (int)pz;
                    if (ix < 1 || ix >= res - 2 || iz < 1 || iz >= res - 2) break;

                    float h00 = h[iz, ix];
                    float h10 = h[iz, ix + 1];
                    float h01 = h[iz + 1, ix];
                    float gx = h10 - h00;
                    float gz = h01 - h00;

                    dirX = dirX * 0.35f - gx;
                    dirZ = dirZ * 0.35f - gz;
                    float len = Mathf.Sqrt(dirX * dirX + dirZ * dirZ);
                    if (len < 0.00001f) break;
                    dirX /= len;
                    dirZ /= len;

                    float nx = px + dirX;
                    float nz = pz + dirZ;
                    int nix = Mathf.Clamp((int)nx, 1, res - 2);
                    int niz = Mathf.Clamp((int)nz, 1, res - 2);
                    float deltaH = h[niz, nix] - h00;

                    float cap = Mathf.Max(-deltaH * speed * water * 4f, 0.0002f);
                    if (sediment > cap || deltaH > 0f)
                    {
                        float dep = deltaH > 0f ? Mathf.Min(deltaH, sediment) : (sediment - cap) * 0.25f;
                        sediment -= dep;
                        h[iz, ix] += dep;
                    }
                    else
                    {
                        float erode = Mathf.Min((cap - sediment) * 0.25f, -deltaH);
                        h[iz, ix] -= erode;
                        sediment += erode;
                    }

                    speed = Mathf.Sqrt(Mathf.Max(0.01f, speed * speed + Mathf.Max(0f, -deltaH) * 8f));
                    water *= 0.94f;
                    px = nx;
                    pz = nz;
                }
            }

            return h;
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
            return sum;
        }

        private static void ApplyFlatPads(float[,] h, int res, float baseY, float maxHeight)
        {
            float runwayNorm = (0f - baseY) / maxHeight;
            float enemyNorm = (11.84f - baseY) / maxHeight;

            for (int z = 0; z < res; z++)
            {
                float wz = -10000f + (z / (float)(res - 1)) * 20000f;
                for (int x = 0; x < res; x++)
                {
                    float wx = -10000f + (x / (float)(res - 1)) * 20000f;

                    // 1. Runway + ServiceZone flat pad: x in [-450, 450], z in [-1400, 1400]
                    float dxR = Mathf.Max(0f, Mathf.Abs(wx) - 450f);
                    float dzR = Mathf.Max(0f, Mathf.Abs(wz) - 1400f);
                    float distR = Mathf.Sqrt(dxR * dxR + dzR * dzR);
                    if (distR < 650f)
                    {
                        float t = Mathf.SmoothStep(0f, 1f, distR / 650f);
                        h[z, x] = Mathf.Lerp(runwayNorm, h[z, x], t);
                    }

                    // 2. EnemyBase flat pad: (0, 5700), radius 350m + 550m skirt
                    float distE = Mathf.Sqrt(wx * wx + (wz - 5700f) * (wz - 5700f));
                    if (distE < 900f)
                    {
                        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((distE - 350f) / 550f));
                        h[z, x] = Mathf.Lerp(enemyNorm, h[z, x], t);
                    }
                }
            }
        }
    }
}
