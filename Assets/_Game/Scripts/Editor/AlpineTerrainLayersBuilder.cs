using System.Collections.Generic;
using System.IO;
using JetCombat.Settings;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class AlpineTerrainLayersBuilder
    {
        private const string WorldTexturesFolder = "Assets/_Game/Textures/World";
        private const string TerrainLayersFolder = "Assets/_Game/Terrain/Layers";

        [MenuItem("Jet Combat/Terrain/Build Terrain Layers & Splat (Part B)")]
        public static void BuildTerrainLayersAndSplat()
        {
            if (!Directory.Exists(WorldTexturesFolder)) Directory.CreateDirectory(WorldTexturesFolder);
            if (!Directory.Exists(TerrainLayersFolder)) Directory.CreateDirectory(TerrainLayersFolder);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineTerrainLayers] No active Terrain found.");
                return;
            }

            // 1. Improve Pixel Error & Basemap Distance on Terrain + GraphicsSettings
            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 2000f;
            terrain.drawInstanced = true;

            var gfxData = AssetDatabase.LoadAssetAtPath<GraphicsSettingsData>("Assets/_Game/Data/DefaultGraphicsSettings.asset");
            if (gfxData != null)
            {
                gfxData.low.terrainPixelError = 6f;
                gfxData.medium.terrainPixelError = 3f;
                gfxData.high.terrainPixelError = 2f;
                gfxData.ultra.terrainPixelError = 1.5f;
                EditorUtility.SetDirty(gfxData);
            }

            // 2. Configure any user-imported textures in Assets/_Game/Textures/World
            string[] worldTexPaths = ConfigureWorldTextures();

            TerrainData td = terrain.terrainData;
            TerrainLayer[] layers = BuildOrUpdateLayers(td, worldTexPaths);
            td.terrainLayers = layers;

            // 3. Apply slope + height + gully-based splatmap with Perlin anti-tiling noise
            ApplyAlpineSplatmap(td, layers.Length);

            EditorUtility.SetDirty(td);
            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[AlpineTerrainLayers] Applied {layers.Length} terrain layers (worldTextures={worldTexPaths.Length}), pixelError=3, basemapDist=2000m, and slope/height/gully splat.");
        }

        private static string[] ConfigureWorldTextures()
        {
            var list = new List<string>();
            if (!Directory.Exists(WorldTexturesFolder)) return list.ToArray();

            string[] files = Directory.GetFiles(WorldTexturesFolder, "*.*", SearchOption.AllDirectories);
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".tga" && ext != ".tif" && ext != ".exr") continue;

                string assetPath = f.Replace('\\', '/');
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp != null)
                {
                    bool isNormal = assetPath.ToLowerInvariant().Contains("normal") ||
                                    assetPath.ToLowerInvariant().Contains("nrm") ||
                                    assetPath.ToLowerInvariant().Contains("nor_");
                    imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    imp.mipmapEnabled = true;
                    imp.filterMode = FilterMode.Trilinear;
                    imp.anisoLevel = 8;
                    imp.maxTextureSize = 2048;
                    imp.textureCompression = TextureImporterCompression.CompressedHQ;
                    imp.SaveAndReimport();
                }
                list.Add(assetPath);
            }
            return list.ToArray();
        }

        private static TerrainLayer[] BuildOrUpdateLayers(TerrainData td, string[] worldTexPaths)
        {
            TerrainLayer[] existing = td.terrainLayers;
            // Upgrade existing textures' filtering/aniso so they don't look blocky
            if (existing != null)
            {
                foreach (var l in existing)
                {
                    if (l == null) continue;
                    ConfigureExistingTex(l.diffuseTexture);
                    ConfigureExistingTex(l.normalMapTexture);
                }
            }

            // If user dropped textures into Assets/_Game/Textures/World, bind them by keyword (grass, dirt, rock, snow)
            if (worldTexPaths.Length > 0)
            {
                var grass = CreateOrUpdateLayer("Layer_Grass", new Vector2(28f, 28f), FindTex(worldTexPaths, "grass", false), FindTex(worldTexPaths, "grass", true), Color.white);
                var dirt = CreateOrUpdateLayer("Layer_Dirt", new Vector2(24f, 24f), FindTex(worldTexPaths, "dirt", false) ?? FindTex(worldTexPaths, "mud", false), FindTex(worldTexPaths, "dirt", true) ?? FindTex(worldTexPaths, "mud", true), Color.white);
                var rock = CreateOrUpdateLayer("Layer_Rock", new Vector2(36f, 36f), FindTex(worldTexPaths, "rock", false), FindTex(worldTexPaths, "rock", true), Color.white);
                var snow = CreateOrUpdateLayer("Layer_Snow", new Vector2(30f, 30f), FindTex(worldTexPaths, "snow", false), FindTex(worldTexPaths, "snow", true), new Color(0.95f, 0.97f, 1f, 1f));
                return new[] { grass, dirt, rock, snow };
            }

            // Fallback: tune existing 4 layers' tile sizes & filtering
            if (existing != null && existing.Length >= 4)
            {
                existing[0].tileSize = new Vector2(28f, 28f); // Grass
                existing[1].tileSize = new Vector2(24f, 24f); // Dirt
                existing[2].tileSize = new Vector2(38f, 38f); // Rock
                existing[3].tileSize = new Vector2(30f, 30f); // Sand / Snow
                existing[3].diffuseRemapMax = new Color(1.0f, 1.0f, 1.05f, 1f);
                foreach (var l in existing) if (l != null) EditorUtility.SetDirty(l);
                return existing;
            }

            return existing ?? System.Array.Empty<TerrainLayer>();
        }

        private static TerrainLayer CreateOrUpdateLayer(string assetName, Vector2 tileSize, Texture2D diffuse, Texture2D normal, Color tint)
        {
            string path = $"{TerrainLayersFolder}/{assetName}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layer == null)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, path);
            }
            layer.tileSize = tileSize;
            if (diffuse != null) layer.diffuseTexture = diffuse;
            if (normal != null) layer.normalMapTexture = normal;
            layer.diffuseRemapMax = tint;
            layer.smoothness = 0.15f;
            layer.metallic = 0f;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        private static Texture2D FindTex(string[] paths, string keyword, bool normal)
        {
            foreach (string p in paths)
            {
                string low = p.ToLowerInvariant();
                if (!low.Contains(keyword)) continue;
                bool isNrm = low.Contains("normal") || low.Contains("nrm") || low.Contains("nor_");
                if (isNrm == normal) return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            }
            return null;
        }

        private static void ConfigureExistingTex(Texture2D tex)
        {
            if (tex == null) return;
            string p = AssetDatabase.GetAssetPath(tex);
            var imp = AssetImporter.GetAtPath(p) as TextureImporter;
            if (imp != null && (imp.anisoLevel < 8 || imp.filterMode != FilterMode.Trilinear))
            {
                imp.mipmapEnabled = true;
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = 8;
                imp.SaveAndReimport();
            }
        }

        private static void ApplyAlpineSplatmap(TerrainData td, int layerCount)
        {
            if (layerCount < 4) return;

            int aw = td.alphamapWidth;
            int ah = td.alphamapHeight;
            float[,,] splat = new float[ah, aw, layerCount];
            float maxH = td.size.y;
            float baseY = -180f;

            for (int y = 0; y < ah; y++)
            {
                float ny = y / (float)(ah - 1);
                for (int x = 0; x < aw; x++)
                {
                    float nx = x / (float)(aw - 1);
                    float worldH = td.GetInterpolatedHeight(nx, ny) + baseY;
                    float slope = td.GetSteepness(nx, ny); // degrees 0..90

                    // Curvature proxy for gullies (negative = concave gully that holds snow)
                    float hL = td.GetInterpolatedHeight(Mathf.Max(0f, nx - 0.003f), ny);
                    float hR = td.GetInterpolatedHeight(Mathf.Min(1f, nx + 0.003f), ny);
                    float hD = td.GetInterpolatedHeight(nx, Mathf.Max(0f, ny - 0.003f));
                    float hU = td.GetInterpolatedHeight(nx, Mathf.Min(1f, ny + 0.003f));
                    float hC = td.GetInterpolatedHeight(nx, ny);
                    float gully = ((hL + hR + hD + hU) * 0.25f - hC) / Mathf.Max(1f, maxH * 0.002f);

                    // Macro break-up noise
                    float macro = Mathf.PerlinNoise(nx * 14f + 3.1f, ny * 14f + 7.4f);
                    float micro = Mathf.PerlinNoise(nx * 45f + 19.2f, ny * 45f + 11.7f);

                    float snowLine = 420f + (macro - 0.5f) * 180f - Mathf.Clamp01(gully) * 160f;
                    float snow = Mathf.Clamp01((worldH - snowLine) / 140f) * Mathf.Clamp01(1f - (slope - 36f) / 16f);

                    float rock = Mathf.Clamp01((slope - (24f + (micro - 0.5f) * 8f)) / 14f);
                    float dirt = Mathf.Clamp01((slope - 10f) / 14f) * (1f - rock) * 0.75f + (macro * 0.25f);
                    float grass = Mathf.Clamp01(1f - rock - dirt * 0.7f) * (1f - snow);

                    // Ensure non-zero sum
                    float sum = grass + dirt + rock + snow;
                    if (sum < 0.001f) { grass = 1f; sum = 1f; }

                    splat[y, x, 0] = grass / sum;
                    splat[y, x, 1] = dirt / sum;
                    splat[y, x, 2] = rock / sum;
                    splat[y, x, 3] = snow / sum;
                }
            }

            td.SetAlphamaps(0, 0, splat);
        }
    }
}
