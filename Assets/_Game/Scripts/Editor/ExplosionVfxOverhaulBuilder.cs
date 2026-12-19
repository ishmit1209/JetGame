#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace JetCombat.VFX.Editor
{
    /// <summary>
    /// Builds URP soft-particle materials, all layered explosion/fire/smoke/missile prefabs,
    /// and populates EffectsLibrary.asset + VfxQualitySettingsData.
    /// </summary>
    public static class ExplosionVfxOverhaulBuilder
    {
        private const string MatDir = "Assets/_Game/VFX/Materials";
        private const string PrefabDir = "Assets/_Game/VFX/Prefabs";
        private const string DataDir = "Assets/_Game/Data";

        [MenuItem("Jet Combat/VFX/Rebuild All Explosion & Combat VFX")]
        public static void RebuildAll()
        {
            EnsureFolders();
            EnableUrpDepthTexture();

            string[] flipbookPaths =
            {
                "Assets/_Game/VFX/Textures/Smoke_Puff_Flipbook.png",
                "Assets/_Game/VFX/Textures/MuzzleFlash_Flipbook.png",
                "Assets/_Game/VFX/Textures/Vapor_Puff.png",
                "Assets/_Game/VFX/Textures/FlareRadialGlow.png",
                "Assets/_Game/VFX/Textures/Explosion FREE 1.png",
                "Assets/_Game/VFX/Textures/Explosion FREE 2.png"
            };
            for (int i = 0; i < flipbookPaths.Length; i++) EnsureFlipbookTextureSettings(flipbookPaths[i]);

            Texture2D smokeFlip = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/VFX/Textures/Smoke_Puff_Flipbook.png");
            Texture2D flashFlip = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/VFX/Textures/MuzzleFlash_Flipbook.png");
            Texture2D glowTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/VFX/Textures/FlareRadialGlow.png");
            Texture2D exp1Tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/VFX/Textures/Explosion FREE 1.png");
            Texture2D vaporTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/VFX/Textures/Vapor_Puff.png");

            Material heatHazeMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Free Fire VFX URP/Materials/M_VFX_Heat_Haze_01.mat");
            Material vefectsFireMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Free Fire VFX URP/Materials/M_VFX_Fire_01.mat");

            Material matFlashAdd = CreateParticleMaterial("Mat_VFX_Flash_Add", flashFlip != null ? flashFlip : glowTex, additive: true, lit: false, softFade: 1.5f);
            Material matFireCore = CreateParticleMaterial("Mat_VFX_Fireball_Core", flashFlip != null ? flashFlip : exp1Tex, additive: true, lit: false, softFade: 1.2f);
            Material matFireOuter = CreateParticleMaterial("Mat_VFX_Fireball_Outer", smokeFlip, additive: false, lit: false, softFade: 1.4f);
            Material matSmokeCol = CreateParticleMaterial("Mat_VFX_SmokeColumn_Lit", smokeFlip, additive: false, lit: true, softFade: 2.0f);
            Material matWhiteSmoke = CreateParticleMaterial("Mat_VFX_WhiteSmoke_Lit", smokeFlip != null ? smokeFlip : vaporTex, additive: false, lit: true, softFade: 1.8f);
            Material matDustWave = CreateParticleMaterial("Mat_VFX_DustWave_Lit", smokeFlip != null ? smokeFlip : vaporTex, additive: false, lit: true, softFade: 1.6f);
            Material matSparkAdd = CreateParticleMaterial("Mat_VFX_Spark_Add", glowTex, additive: true, lit: false, softFade: 0.5f);
            Material matDebris = CreateLitSolidMaterial("Mat_VFX_Debris_Lit", new Color(0.14f, 0.12f, 0.11f, 1f));

            GameObject vehExp = BuildGroundExplosionPrefab("VFX_VehicleExplosion", 1.0f, true, false,
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matDustWave, matSparkAdd, matDebris, heatHazeMat);
            GameObject bombExp = BuildGroundExplosionPrefab("VFX_BombExplosion", 2.5f, true, false,
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matDustWave, matSparkAdd, matDebris, heatHazeMat);
            GameObject fuelExp = BuildGroundExplosionPrefab("VFX_FuelTankExplosion", 2.0f, true, true,
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matDustWave, matSparkAdd, matDebris, heatHazeMat);
            GameObject smallExp = BuildGroundExplosionPrefab("VFX_SmallExplosion", 0.6f, true, false,
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matDustWave, matSparkAdd, matDebris, heatHazeMat);
            GameObject missileExp = BuildGroundExplosionPrefab("VFX_MissileExplosion", 1.0f, false, false,
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matDustWave, matSparkAdd, matDebris, heatHazeMat);
            GameObject airExp = BuildAirExplosionPrefab("VFX_AirExplosion",
                matFlashAdd, matFireCore, matFireOuter, matSmokeCol, matSparkAdd, matDebris);
            GameObject launchPuff = BuildMissileLaunchPuffPrefab("VFX_MissileLaunchPuff", matWhiteSmoke, matDustWave);
            GameObject missileFlame = BuildMissileFlamePrefab("VFX_MissileFlame", matFireCore, matSparkAdd, glowTex);
            GameObject persistentFire = BuildPersistentFirePrefab("VFX_PersistentFire", vefectsFireMat != null ? vefectsFireMat : matFireCore, matSmokeCol, heatHazeMat);

            EffectsLibrary library = BuildOrUpdateLibrary(vehExp, bombExp, fuelExp, smallExp, airExp, launchPuff, missileFlame, persistentFire);
            WireQualitySettings(vehExp, bombExp, fuelExp, smallExp, airExp, launchPuff, missileExp, missileFlame, persistentFire, library);

            Material heatHaze2Mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Free Fire VFX URP/Materials/M_VFX_Heat_Haze_02.mat") ?? heatHazeMat;
            AttachAfterburnerToJetPrefab("Assets/_Game/Prefabs/PlayerJet.prefab", matFireCore, matSparkAdd, heatHaze2Mat);
            AttachAfterburnerToJetPrefab("Assets/_Game/Prefabs/Enemies/EnemyJet.prefab", matFireCore, matSparkAdd, heatHaze2Mat);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VFXOverhaul] Rebuilt all explosion, fire, smoke, and missile VFX prefabs + EffectsLibrary.");
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) Directory.CreateDirectory(MatDir);
            if (!AssetDatabase.IsValidFolder(PrefabDir)) Directory.CreateDirectory(PrefabDir);
            if (!AssetDatabase.IsValidFolder(DataDir)) Directory.CreateDirectory(DataDir);
        }

        private static Material CreateParticleMaterial(string name, Texture2D tex, bool additive, bool lit, float softFade)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = lit
                ? (Shader.Find("Universal Render Pipeline/Particles/Lit") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit"))
                : Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");

            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }

            mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_SoftParticlesEnabled")) mat.SetFloat("_SoftParticlesEnabled", 1f);
            if (mat.HasProperty("_SoftParticleFadeParams")) mat.SetVector("_SoftParticleFadeParams", new Vector4(0f, softFade, 0f, 0f));
            if (mat.HasProperty("_SoftParticlesNearFadeDistance")) mat.SetFloat("_SoftParticlesNearFadeDistance", 0f);
            if (mat.HasProperty("_SoftParticlesFarFadeDistance")) mat.SetFloat("_SoftParticlesFarFadeDistance", softFade);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_SOFTPARTICLES_ON");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHAMODULATE_ON");
            if (additive) mat.EnableKeyword("_BLENDMODE_ADD"); else mat.DisableKeyword("_BLENDMODE_ADD");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = additive ? 3050 : 3000;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void EnsureFlipbookTextureSettings(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            bool changed = false;
            if (!importer.sRGBTexture) { importer.sRGBTexture = true; changed = true; }
            if (importer.alphaSource != TextureImporterAlphaSource.FromInput) { importer.alphaSource = TextureImporterAlphaSource.FromInput; changed = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; changed = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; changed = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; changed = true; }
            if (importer.mipMapsPreserveCoverage) { importer.mipMapsPreserveCoverage = false; changed = true; }
            if (changed) importer.SaveAndReimport();
        }

        private static void EnableUrpDepthTexture()
        {
            string[] guids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
            for (int i = 0; i < guids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                var urp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(p);
                if (urp == null) continue;
                var so = new SerializedObject(urp);
                var prop = so.FindProperty("m_RequireDepthTexture");
                if (prop != null && !prop.boolValue)
                {
                    prop.boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(urp);
                }
            }
        }

        private static Material CreateLitSolidMaterial(string name, Color color)
        {
            string path = $"{MatDir}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject BuildGroundExplosionPrefab(
            string prefabName, float scaleMult, bool includeColumn, bool extraDenseBlack,
            Material matFlash, Material matFireCore, Material matFireOuter, Material matSmokeCol,
            Material matDust, Material matSpark, Material matDebris, Material matHeatHaze)
        {
            GameObject root = new GameObject(prefabName);

            // (a) 0.1s White-Hot Flash + Point Light
            var flashGo = CreateChild(root, "Flash_WhiteHot");
            var flashPs = flashGo.AddComponent<ParticleSystem>();
            ConfigureBase(flashPs, 0.12f, 2, 0.08f, 0.12f, 18f * scaleMult, new Color(1f, 0.96f, 0.85f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(flashPs, 2);
            SetupFlipbook(flashPs, 4, 4);
            SetupRenderer(flashPs, matFlash, 2);

            var lightGo = CreateChild(root, "FlashLight");
            lightGo.transform.localPosition = new Vector3(0f, 3f * scaleMult, 0f);
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.72f, 0.32f);
            lt.range = 75f * scaleMult;
            lt.intensity = 28f * scaleMult;

            // (b) Layered Fireball (Core -> Mid -> Dark Red Outer)
            var coreGo = CreateChild(root, "Fireball_Core");
            var corePs = coreGo.AddComponent<ParticleSystem>();
            ConfigureBase(corePs, 1.5f, 12, 0.8f, 1.4f, 9f * scaleMult, new Color(1f, 0.75f, 0.28f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(corePs, 10);
            SetupShapeSphere(corePs, 1.2f * scaleMult);
            SetupVelocityUp(corePs, 4f * scaleMult, 12f * scaleMult);
            SetupSizeOverLifetime(corePs, 0.45f, 1.65f);
            SetupColorFade(corePs, new Color(1f, 0.88f, 0.55f, 1f), new Color(1f, 0.42f, 0.08f, 0.9f), 0f);
            SetupFlipbook(corePs, 4, 4);
            SetupRenderer(corePs, matFireCore, 1);

            var outerGo = CreateChild(root, "Fireball_Outer");
            var outerPs = outerGo.AddComponent<ParticleSystem>();
            ConfigureBase(outerPs, 1.8f, 18, 1.1f, 1.8f, 12f * scaleMult, new Color(0.85f, 0.24f, 0.05f, 0.92f), ParticleSystemSimulationSpace.World);
            AddBurst(outerPs, 14);
            SetupShapeSphere(outerPs, 2.2f * scaleMult);
            SetupVelocityUp(outerPs, 6f * scaleMult, 16f * scaleMult);
            SetupSizeOverLifetime(outerPs, 0.5f, 1.85f);
            SetupColorFade(outerPs, new Color(1f, 0.45f, 0.1f, 0.95f), new Color(0.32f, 0.07f, 0.03f, 0.7f), 0f);
            SetupFlipbook(outerPs, 8, 8);
            SetupRenderer(outerPs, matFireOuter, 0);

            // (c) Secondary Billowing Smoke Column (150-300m rise, 30-60s, lit orange from below)
            if (includeColumn)
            {
                var smokeGo = CreateChild(root, "SmokeColumn_Billow");
                var smokePs = smokeGo.AddComponent<ParticleSystem>();
                float lifeMin = extraDenseBlack ? 38f : 30f;
                float lifeMax = extraDenseBlack ? 58f : 48f;
                int burstCount = extraDenseBlack ? 42 : 30;
                ConfigureBase(smokePs, 4.5f, 72, lifeMin, lifeMax, 14f * scaleMult, new Color(0.14f, 0.13f, 0.13f, 0.94f), ParticleSystemSimulationSpace.World);
                AddBurst(smokePs, (short)burstCount, 0.18f, 1, 0f);
                var em = smokePs.emission;
                em.rateOverTime = extraDenseBlack ? 7f : 5f;
                SetupShapeSphere(smokePs, 3.6f * scaleMult);
                SetupVelocityUp(smokePs, 7.5f * scaleMult, 12.5f * scaleMult);
                SetupNoise(smokePs, 2.0f, 0.25f);
                SetupSizeOverLifetime(smokePs, 0.65f, 2.8f);
                SetupColorFade(smokePs, new Color(0.55f, 0.28f, 0.12f, 0.95f), new Color(0.10f, 0.10f, 0.11f, 0.85f), 0f);
                SetupFlipbook(smokePs, 8, 8);
                SetupRenderer(smokePs, matSmokeCol, -1);
            }

            // (d) Ground Shockwave Ring + Low Dust Cloud (ground-only)
            var ringGo = CreateChild(root, "Ground_ShockwaveRing");
            var ringPs = ringGo.AddComponent<ParticleSystem>();
            ConfigureBase(ringPs, 2.0f, 24, 1.2f, 2.2f, 6f * scaleMult, new Color(0.68f, 0.62f, 0.54f, 0.62f), ParticleSystemSimulationSpace.World);
            AddBurst(ringPs, 22);
            var ringShape = ringPs.shape;
            ringShape.enabled = true;
            ringShape.shapeType = ParticleSystemShapeType.Circle;
            ringShape.radius = 1.5f * scaleMult;
            ringShape.rotation = new Vector3(90f, 0f, 0f);
            var ringMain = ringPs.main;
            ringMain.startSpeed = new ParticleSystem.MinMaxCurve(14f * scaleMult, 24f * scaleMult);
            SetupSizeOverLifetime(ringPs, 0.6f, 2.4f);
            SetupColorFade(ringPs, new Color(0.75f, 0.68f, 0.58f, 0.65f), new Color(0.55f, 0.50f, 0.44f, 0.35f), 0f);
            SetupFlipbook(ringPs, 8, 8);
            SetupRenderer(ringPs, matDust, -2);

            // (e) Debris Chunks + Bouncing Sparks with Trails
            var debrisGo = CreateChild(root, "Debris_Chunks");
            var debrisPs = debrisGo.AddComponent<ParticleSystem>();
            ConfigureBase(debrisPs, 4.5f, 24, 2.5f, 4.2f, 0.65f * scaleMult, Color.white, ParticleSystemSimulationSpace.World);
            AddBurst(debrisPs, 16);
            var dMain = debrisPs.main;
            dMain.gravityModifier = 2.4f;
            dMain.startSpeed = new ParticleSystem.MinMaxCurve(12f * scaleMult, 34f * scaleMult);
            SetupShapeHemisphere(debrisPs, 1.5f * scaleMult);
            SetupCollisionBounce(debrisPs, 0.42f, 0.35f);
            SetupTrails(debrisPs, matSmokeCol, 0.45f, 0.6f * scaleMult, new Color(0.15f, 0.14f, 0.14f, 0.7f));
            var dRend = debrisPs.GetComponent<ParticleSystemRenderer>();
            dRend.renderMode = ParticleSystemRenderMode.Mesh;
            dRend.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            dRend.sharedMaterial = matDebris;

            var sparksGo = CreateChild(root, "Sparks_Burst");
            var sparksPs = sparksGo.AddComponent<ParticleSystem>();
            ConfigureBase(sparksPs, 2.4f, 36, 0.8f, 2.0f, 0.38f * scaleMult, new Color(1f, 0.78f, 0.32f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(sparksPs, 30);
            var sMain = sparksPs.main;
            sMain.gravityModifier = 1.6f;
            sMain.startSpeed = new ParticleSystem.MinMaxCurve(18f * scaleMult, 46f * scaleMult);
            SetupShapeHemisphere(sparksPs, 1.0f * scaleMult);
            SetupCollisionBounce(sparksPs, 0.55f, 0.2f);
            SetupTrails(sparksPs, matSpark, 0.18f, 0.25f * scaleMult, new Color(1f, 0.7f, 0.25f, 1f));
            SetupRenderer(sparksPs, matSpark, 2);

            // (h) Heat Distortion above fire
            if (matHeatHaze != null)
            {
                var hazeGo = CreateChild(root, "HeatHaze_Column");
                var hazePs = hazeGo.AddComponent<ParticleSystem>();
                ConfigureBase(hazePs, 3.5f, 10, 1.5f, 2.5f, 11f * scaleMult, new Color(1f, 1f, 1f, 0.55f), ParticleSystemSimulationSpace.World);
                var hEm = hazePs.emission;
                hEm.rateOverTime = 4f;
                SetupShapeSphere(hazePs, 2.2f * scaleMult);
                SetupVelocityUp(hazePs, 5f * scaleMult, 9f * scaleMult);
                SetupRenderer(hazePs, matHeatHaze, 5);
            }

            return SavePrefab(root, prefabName);
        }

        private static GameObject BuildAirExplosionPrefab(
            string prefabName, Material matFlash, Material matFireCore, Material matFireOuter,
            Material matSmokeCol, Material matSpark, Material matDebris)
        {
            GameObject root = new GameObject(prefabName);

            var flashGo = CreateChild(root, "Flash_WhiteHot");
            var flashPs = flashGo.AddComponent<ParticleSystem>();
            ConfigureBase(flashPs, 0.12f, 2, 0.08f, 0.12f, 20f, new Color(1f, 0.96f, 0.85f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(flashPs, 2);
            SetupFlipbook(flashPs, 4, 4);
            SetupRenderer(flashPs, matFlash, 2);

            var lightGo = CreateChild(root, "FlashLight");
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.72f, 0.35f);
            lt.range = 80f;
            lt.intensity = 24f;

            var coreGo = CreateChild(root, "Fireball_Core");
            var corePs = coreGo.AddComponent<ParticleSystem>();
            ConfigureBase(corePs, 1.4f, 14, 0.7f, 1.3f, 11f, new Color(1f, 0.7f, 0.25f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(corePs, 12);
            SetupShapeSphere(corePs, 2.0f);
            SetupSizeOverLifetime(corePs, 0.5f, 1.7f);
            SetupFlipbook(corePs, 4, 4);
            SetupRenderer(corePs, matFireCore, 1);

            var smokeGo = CreateChild(root, "Smoke_Burst");
            var smokePs = smokeGo.AddComponent<ParticleSystem>();
            ConfigureBase(smokePs, 12f, 24, 6f, 12f, 12f, new Color(0.15f, 0.14f, 0.14f, 0.9f), ParticleSystemSimulationSpace.World);
            AddBurst(smokePs, 20);
            SetupShapeSphere(smokePs, 3.0f);
            SetupNoise(smokePs, 1.5f, 0.25f);
            SetupSizeOverLifetime(smokePs, 0.6f, 2.3f);
            SetupColorFade(smokePs, new Color(0.45f, 0.22f, 0.1f, 0.9f), new Color(0.12f, 0.12f, 0.12f, 0.75f), 0f);
            SetupFlipbook(smokePs, 8, 8);
            SetupRenderer(smokePs, matSmokeCol, -1);

            var debrisGo = CreateChild(root, "Debris_Air");
            var debrisPs = debrisGo.AddComponent<ParticleSystem>();
            ConfigureBase(debrisPs, 5f, 20, 2.5f, 4.5f, 0.7f, Color.white, ParticleSystemSimulationSpace.World);
            AddBurst(debrisPs, 16);
            var dMain = debrisPs.main;
            dMain.gravityModifier = 1.4f;
            dMain.startSpeed = new ParticleSystem.MinMaxCurve(18f, 48f);
            SetupShapeSphere(debrisPs, 2.0f);
            SetupTrails(debrisPs, matSmokeCol, 0.85f, 0.8f, new Color(0.16f, 0.15f, 0.15f, 0.8f));
            var dRend = debrisPs.GetComponent<ParticleSystemRenderer>();
            dRend.renderMode = ParticleSystemRenderMode.Mesh;
            dRend.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            dRend.sharedMaterial = matDebris;

            var sparksGo = CreateChild(root, "Sparks_Air");
            var sparksPs = sparksGo.AddComponent<ParticleSystem>();
            ConfigureBase(sparksPs, 1.5f, 30, 0.6f, 1.4f, 0.45f, new Color(1f, 0.78f, 0.3f, 1f), ParticleSystemSimulationSpace.World);
            AddBurst(sparksPs, 28);
            var sMain = sparksPs.main;
            sMain.startSpeed = new ParticleSystem.MinMaxCurve(20f, 52f);
            SetupShapeSphere(sparksPs, 1.5f);
            SetupTrails(sparksPs, matSpark, 0.2f, 0.3f, new Color(1f, 0.7f, 0.25f, 1f));
            SetupRenderer(sparksPs, matSpark, 2);

            return SavePrefab(root, prefabName);
        }

        private static GameObject BuildMissileLaunchPuffPrefab(string prefabName, Material matWhiteSmoke, Material matDust)
        {
            GameObject root = new GameObject(prefabName);

            var puffGo = CreateChild(root, "Launch_WhiteSmoke");
            var puffPs = puffGo.AddComponent<ParticleSystem>();
            ConfigureBase(puffPs, 3.5f, 20, 2.2f, 4.0f, 3.2f, new Color(0.92f, 0.92f, 0.94f, 0.85f), ParticleSystemSimulationSpace.World);
            AddBurst(puffPs, 18);
            var main = puffPs.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 14f);
            SetupShapeSphere(puffPs, 0.8f);
            SetupNoise(puffPs, 0.9f, 0.35f);
            SetupSizeOverLifetime(puffPs, 0.5f, 2.4f);
            SetupColorFade(puffPs, new Color(0.95f, 0.95f, 0.96f, 0.85f), new Color(0.85f, 0.85f, 0.88f, 0.45f), 0f);
            SetupFlipbook(puffPs, 8, 8);
            SetupRenderer(puffPs, matWhiteSmoke, 0);

            var ringGo = CreateChild(root, "Ground_BlastRing");
            var ringPs = ringGo.AddComponent<ParticleSystem>();
            ConfigureBase(ringPs, 1.8f, 16, 1.0f, 1.8f, 3.5f, new Color(0.75f, 0.7f, 0.62f, 0.55f), ParticleSystemSimulationSpace.World);
            AddBurst(ringPs, 16);
            var rs = ringPs.shape;
            rs.enabled = true;
            rs.shapeType = ParticleSystemShapeType.Circle;
            rs.radius = 1.0f;
            rs.rotation = new Vector3(90f, 0f, 0f);
            var rm = ringPs.main;
            rm.startSpeed = new ParticleSystem.MinMaxCurve(8f, 15f);
            SetupSizeOverLifetime(ringPs, 0.6f, 2.0f);
            SetupColorFade(ringPs, new Color(0.78f, 0.72f, 0.64f, 0.6f), new Color(0.6f, 0.56f, 0.5f, 0.3f), 0f);
            SetupFlipbook(ringPs, 8, 8);
            SetupRenderer(ringPs, matDust, -1);

            return SavePrefab(root, prefabName);
        }

        private static GameObject BuildMissileFlamePrefab(string prefabName, Material matFireCore, Material matSpark, Texture2D glowTex)
        {
            GameObject root = new GameObject(prefabName);

            var flameGo = CreateChild(root, "MotorFlame");
            var flamePs = flameGo.AddComponent<ParticleSystem>();
            ConfigureBase(flamePs, 1f, 30, 0.08f, 0.14f, 1.15f, new Color(1f, 0.72f, 0.25f, 1f), ParticleSystemSimulationSpace.Local, loop: true);
            var em = flamePs.emission;
            em.rateOverTime = 60f;
            var main = flamePs.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(18f, 28f);
            SetupShapeCone(flamePs, 6f, 0.12f);
            SetupSizeOverLifetime(flamePs, 1.0f, 0.25f);
            SetupFlipbook(flamePs, 4, 4);
            SetupRenderer(flamePs, matFireCore, 2);

            var glowGo = CreateChild(root, "MotorGlow");
            var glowPs = glowGo.AddComponent<ParticleSystem>();
            ConfigureBase(glowPs, 1f, 6, 0.06f, 0.08f, 2.2f, new Color(1f, 0.65f, 0.2f, 0.85f), ParticleSystemSimulationSpace.Local, loop: true);
            var gEm = glowPs.emission;
            gEm.rateOverTime = 25f;
            SetupRenderer(glowPs, matSpark, 3);

            var lightGo = CreateChild(root, "MotorLight");
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.68f, 0.28f);
            lt.range = 10f;
            lt.intensity = 4.5f;
            lt.shadows = LightShadows.None;
            lt.enabled = false;

            return SavePrefab(root, prefabName);
        }

        private static GameObject BuildPersistentFirePrefab(string prefabName, Material matFire, Material matSmoke, Material matHeatHaze)
        {
            GameObject root = new GameObject(prefabName);

            var flameGo = CreateChild(root, "GroundFire_Flames");
            var flamePs = flameGo.AddComponent<ParticleSystem>();
            ConfigureBase(flamePs, 2f, 28, 0.8f, 1.4f, 4.2f, new Color(1f, 0.62f, 0.18f, 0.95f), ParticleSystemSimulationSpace.World, loop: true);
            var fEm = flamePs.emission;
            fEm.rateOverTime = 16f;
            SetupShapeSphere(flamePs, 1.6f);
            SetupVelocityUp(flamePs, 2.5f, 5.5f);
            SetupSizeOverLifetime(flamePs, 0.7f, 1.3f);
            SetupFlipbook(flamePs, 4, 4);
            SetupRenderer(flamePs, matFire, 1);

            var smokeGo = CreateChild(root, "GroundFire_BlackSmoke");
            var smokePs = smokeGo.AddComponent<ParticleSystem>();
            ConfigureBase(smokePs, 2f, 48, 8f, 14f, 7.5f, new Color(0.12f, 0.12f, 0.12f, 0.88f), ParticleSystemSimulationSpace.World, loop: true);
            var sEm = smokePs.emission;
            sEm.rateOverTime = 5f;
            SetupShapeSphere(smokePs, 1.8f);
            SetupVelocityUp(smokePs, 4.5f, 8.0f);
            SetupNoise(smokePs, 1.2f, 0.25f);
            SetupSizeOverLifetime(smokePs, 0.6f, 2.4f);
            SetupColorFade(smokePs, new Color(0.35f, 0.18f, 0.08f, 0.85f), new Color(0.1f, 0.1f, 0.1f, 0.75f), 0f);
            SetupFlipbook(smokePs, 8, 8);
            SetupRenderer(smokePs, matSmoke, -1);

            if (matHeatHaze != null)
            {
                var hazeGo = CreateChild(root, "HeatHaze_Fire");
                var hazePs = hazeGo.AddComponent<ParticleSystem>();
                ConfigureBase(hazePs, 2f, 8, 1.2f, 1.8f, 6.0f, new Color(1f, 1f, 1f, 0.5f), ParticleSystemSimulationSpace.World, loop: true);
                var hEm = hazePs.emission;
                hEm.rateOverTime = 4f;
                SetupShapeSphere(hazePs, 1.2f);
                SetupVelocityUp(hazePs, 3f, 6f);
                SetupRenderer(hazePs, matHeatHaze, 4);
            }

            var lightGo = CreateChild(root, "FireLight");
            lightGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.52f, 0.15f);
            lt.range = 28f;
            lt.intensity = 7.5f;

            return SavePrefab(root, prefabName);
        }

        private static EffectsLibrary BuildOrUpdateLibrary(
            GameObject vehExp, GameObject bombExp, GameObject fuelExp, GameObject smallExp,
            GameObject airExp, GameObject launchPuff, GameObject missileFlame, GameObject persistentFire)
        {
            string path = $"{DataDir}/EffectsLibrary.asset";
            EffectsLibrary lib = AssetDatabase.LoadAssetAtPath<EffectsLibrary>(path);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<EffectsLibrary>();
                AssetDatabase.CreateAsset(lib, path);
            }

            lib.entries = new[]
            {
                new EffectEntry { id = EffectId.GroundExplosion, displayName = "Ground Explosion", prefab = vehExp, baseScale = 1f, visualScale = 2.5f, baseDuration = 50f, spawnsPersistentFire = true, persistentFireDuration = 25f },
                new EffectEntry { id = EffectId.BombExplosion, displayName = "Bomb Explosion", prefab = bombExp, baseScale = 1f, visualScale = 4.0f, baseDuration = 60f, spawnsPersistentFire = true, persistentFireDuration = 28f },
                new EffectEntry { id = EffectId.FuelTankExplosion, displayName = "Fuel Tank Explosion", prefab = fuelExp, baseScale = 1f, visualScale = 3.5f, baseDuration = 60f, hasSecondaryExplosion = true, secondaryDelay = 0.65f, secondaryScale = 1.15f, spawnsPersistentFire = true, persistentFireDuration = 30f },
                new EffectEntry { id = EffectId.SmallExplosion, displayName = "Small Explosion", prefab = smallExp, baseScale = 1f, visualScale = 1.0f, baseDuration = 25f },
                new EffectEntry { id = EffectId.AirExplosion, displayName = "Air Explosion", prefab = airExp, baseScale = 1f, visualScale = 3.0f, baseDuration = 20f },
                new EffectEntry { id = EffectId.MissileExplosion, displayName = "Missile Hit Explosion", prefab = vehExp, baseScale = 1f, visualScale = 2.5f, baseDuration = 30f },
                new EffectEntry { id = EffectId.MissileLaunchPuff, displayName = "Missile Launch Puff", prefab = launchPuff, baseScale = 1f, visualScale = 1.5f, baseDuration = 5f },
                new EffectEntry { id = EffectId.MissileMotorFlame, displayName = "Missile Motor Flame", prefab = missileFlame, baseScale = 1f, visualScale = 1f, baseDuration = 6f },
                new EffectEntry { id = EffectId.PersistentFire, displayName = "Persistent Ground Fire", prefab = persistentFire, baseScale = 1f, visualScale = 1.5f, baseDuration = 28f }
            };

            EditorUtility.SetDirty(lib);
            return lib;
        }

        private static void WireQualitySettings(
            GameObject vehExp, GameObject bombExp, GameObject fuelExp, GameObject smallExp,
            GameObject airExp, GameObject launchPuff, GameObject missileExp, GameObject missileFlame,
            GameObject persistentFire, EffectsLibrary library)
        {
            string[] guids = AssetDatabase.FindAssets("t:VfxQualitySettingsData");
            for (int i = 0; i < guids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                var data = AssetDatabase.LoadAssetAtPath<VfxQualitySettingsData>(p);
                if (data == null) continue;
                data.vehicleExplosionPrefab = vehExp;
                data.bombExplosionPrefab = bombExp;
                data.fuelTankExplosionPrefab = fuelExp;
                data.smallExplosionPrefab = smallExp;
                data.airExplosionPrefab = airExp;
                data.missileLaunchPuffPrefab = launchPuff;
                data.missileExplosionPrefab = missileExp;
                data.missileFlamePrefab = missileFlame;
                data.persistentFirePrefab = persistentFire;
                data.effectsLibrary = library;
                EditorUtility.SetDirty(data);
            }
        }

        private static void AttachAfterburnerToJetPrefab(string prefabPath, Material flameMat, Material glowMat, Material hazeMat)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null) return;
            var ab = root.GetComponent<JetAfterburnerVFX>();
            if (ab == null) ab = root.AddComponent<JetAfterburnerVFX>();
            var so = new SerializedObject(ab);
            so.FindProperty("flameMaterial").objectReferenceValue = flameMat;
            so.FindProperty("glowMaterial").objectReferenceValue = glowMat;
            so.FindProperty("heatHazeMaterial").objectReferenceValue = hazeMat;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
        }

        private static GameObject CreateChild(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        private static void ConfigureBase(
            ParticleSystem ps, float duration, int maxParticles, float lifeMin, float lifeMax,
            float startSize, Color startColor, ParticleSystemSimulationSpace space, bool loop = false)
        {
            var main = ps.main;
            main.duration = duration;
            main.loop = loop;
            main.playOnAwake = false;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSize = new ParticleSystem.MinMaxCurve(startSize * 0.8f, startSize * 1.2f);
            main.startColor = startColor;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startSpeed = 0f;
            main.simulationSpace = space;
            var em = ps.emission;
            em.rateOverTime = 0f;
        }

        private static void AddBurst(ParticleSystem ps, short count, float time = 0f, int cycles = 1, float interval = 0f)
        {
            var em = ps.emission;
            em.enabled = true;
            em.SetBursts(new[] { new ParticleSystem.Burst(time, count, count, cycles, interval) });
        }

        private static void SetupShapeSphere(ParticleSystem ps, float radius)
        {
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = radius;
        }

        private static void SetupShapeHemisphere(ParticleSystem ps, float radius)
        {
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Hemisphere;
            sh.radius = radius;
            sh.rotation = new Vector3(-90f, 0f, 0f);
        }

        private static void SetupShapeCone(ParticleSystem ps, float angle, float radius)
        {
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = angle;
            sh.radius = radius;
        }

        private static void SetupVelocityUp(ParticleSystem ps, float minY, float maxY)
        {
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.y = new ParticleSystem.MinMaxCurve(minY, maxY);
        }

        private static void SetupNoise(ParticleSystem ps, float strength, float freq)
        {
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = strength;
            noise.frequency = freq;
            noise.scrollSpeed = 0.25f;
        }

        private static void SetupSizeOverLifetime(ParticleSystem ps, float startMult, float endMult)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, startMult),
                new Keyframe(0.25f, Mathf.Lerp(startMult, endMult, 0.6f)),
                new Keyframe(1f, endMult)));
        }

        private static void SetupColorFade(ParticleSystem ps, Color start, Color mid, float endAlpha)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(start, 0f), new GradientColorKey(mid, 0.25f), new GradientColorKey(mid * 0.7f, 1f) },
                new[] { new GradientAlphaKey(start.a, 0f), new GradientAlphaKey(mid.a, 0.35f), new GradientAlphaKey(endAlpha, 1f) });
            col.color = grad;
        }

        private static void SetupFlipbook(ParticleSystem ps, int tilesX, int tilesY)
        {
            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.mode = ParticleSystemAnimationMode.Grid;
            tsa.numTilesX = tilesX;
            tsa.numTilesY = tilesY;
            tsa.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            tsa.cycleCount = 1;
        }

        private static void SetupCollisionBounce(ParticleSystem ps, float bounce, float dampen)
        {
            var col = ps.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.bounce = bounce;
            col.dampen = dampen;
            col.radiusScale = 0.4f;
        }

        private static void SetupTrails(ParticleSystem ps, Material trailMat, float lifetime, float width, Color color)
        {
            var tr = ps.trails;
            tr.enabled = true;
            tr.lifetime = lifetime;
            tr.widthOverTrail = new ParticleSystem.MinMaxCurve(width, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
            tr.colorOverLifetime = new Gradient
            {
                colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(0f, 1f) }
            };
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null && trailMat != null) rend.trailMaterial = trailMat;
        }

        private static void SetupRenderer(ParticleSystem ps, Material mat, int sortingFudge)
        {
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend == null) return;
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.alignment = ParticleSystemRenderSpace.View;
            rend.sortingFudge = sortingFudge;
            if (mat != null) rend.sharedMaterial = mat;
        }

        private static GameObject SavePrefab(GameObject root, string prefabName)
        {
            string path = $"{PrefabDir}/{prefabName}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}
#endif
