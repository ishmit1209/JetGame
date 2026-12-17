using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using JetCombat.VFX;

namespace JetCombat.Editor
{
    public static class VfxRebuildSetup
    {
        [MenuItem("Tools/Jet Combat/Rebuild VFX Assets")]
        public static void Run()
        {
            const string flashTexPath = "Assets/_Game/VFX/Textures/MuzzleFlash_Flipbook.png";
            const string smokeTexPath = "Assets/_Game/VFX/Textures/Smoke_Puff_Flipbook.png";
            const string vaporTexPath = "Assets/_Game/VFX/Textures/Vapor_Puff.png";

            Texture2D flashTex = ConfigureTexture(flashTexPath, 2048);
            Texture2D smokeTex = ConfigureTexture(smokeTexPath, 2048);
            Texture2D vaporTex = ConfigureTexture(vaporTexPath, 2048);

            Material flashMat = CreateOrUpdateParticleMat(
                "Assets/_Game/VFX/Materials/MuzzleFlash_Add.mat",
                flashTex,
                additive: true,
                new Color(1.6f, 1.45f, 1.2f, 1f),
                0.15f, 1.2f);

            Material smokeMat = CreateOrUpdateParticleMat(
                "Assets/_Game/VFX/Materials/GunSmoke_Alpha.mat",
                smokeTex,
                additive: false,
                new Color(0.85f, 0.87f, 0.90f, 1f),
                0.2f, 1.5f);

            Material vaporMat = CreateOrUpdateParticleMat(
                "Assets/_Game/VFX/Materials/VaporPuff_Alpha.mat",
                vaporTex,
                additive: false,
                Color.white,
                0.25f, 1.8f);

            GameObject muzzlePrefab = RebuildMuzzleFlashPrefab("Assets/_Game/VFX/Prefabs/VFX_MuzzleFlash.prefab", flashMat);
            GameObject gunSmokePrefab = CreateGunSmokePrefab("Assets/_Game/VFX/Prefabs/VFX_GunSmoke.prefab", smokeMat);

            UpdatePlayerJetPrefab("Assets/_Game/Prefabs/PlayerJet.prefab", vaporMat, vaporTex);
            UpdateAssets(muzzlePrefab, gunSmokePrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VfxRebuildSetup] Completed rebuilding MuzzleFlash, GunSmoke, and WingVapour assets.");
        }

        [MenuItem("Tools/Jet Combat/Rebuild Wing Vapour Only")]
        public static void RebuildWingVapourOnly()
        {
            Material vaporMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Game/VFX/Materials/VaporPuff_Alpha.mat");
            GameObject root = PrefabUtility.LoadPrefabContents("Assets/_Game/Prefabs/PlayerJet.prefab");
            if (root != null && vaporMat != null)
            {
                // Remove old World-space ParticleSystems from Wingtip and WingRoot
                foreach (var oldPath in new[] { "Jet_Hero/Wingtip_L", "Jet_Hero/Wingtip_R", "Jet_Hero/WingRoot_L", "Jet_Hero/WingRoot_R" })
                {
                    Transform t = root.transform.Find(oldPath);
                    if (t != null)
                    {
                        var oldPs = t.GetComponent<ParticleSystem>();
                        if (oldPs != null) Object.DestroyImmediate(oldPs);
                    }
                }

                // Short, faint high-G wingtip vortex trails (0.5s max, 0.15m tapering to 0, alpha <= 0.25)
                TrailRenderer ConfigureVortexTrail(string childPath)
                {
                    Transform t = root.transform.Find(childPath);
                    if (t == null) return null;
                    var tr = t.GetComponent<TrailRenderer>();
                    if (tr == null) tr = t.gameObject.AddComponent<TrailRenderer>();
                    tr.time = 0.5f;
                    tr.widthMultiplier = 0.15f;
                    tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
                    tr.minVertexDistance = 1.0f;
                    tr.sharedMaterial = vaporMat;
                    tr.shadowCastingMode = ShadowCastingMode.Off;
                    tr.receiveShadows = false;
                    tr.emitting = false;
                    return tr;
                }

                var trL = ConfigureVortexTrail("Jet_Hero/Wingtip_L");
                var trR = ConfigureVortexTrail("Jet_Hero/Wingtip_R");

                // Local-space upper-wing condensation (root to ~75% span, leading-edge to mid-chord)
                ParticleSystem ConfigureWingSurface(string childPath, Vector3 localPos)
                {
                    Transform t = root.transform.Find(childPath);
                    if (t == null) return null;
                    t.localPosition = localPos;
                    var ps = t.GetComponent<ParticleSystem>();
                    if (ps == null) ps = t.gameObject.AddComponent<ParticleSystem>();

                    var main = ps.main;
                    main.duration = 2f;
                    main.loop = true;
                    main.playOnAwake = true;
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.7f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
                    main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.startColor = new Color(0.95f, 0.97f, 1f, 0f);
                    main.maxParticles = 64;

                    var emission = ps.emission;
                    emission.enabled = true;
                    emission.rateOverTime = 0f;
                    emission.rateOverDistance = 0f;

                    var shape = ps.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(2.6f, 0.18f, 1.4f);

                    var vol = ps.velocityOverLifetime;
                    vol.enabled = true;
                    vol.space = ParticleSystemSimulationSpace.Local;
                    vol.z = -0.8f;

                    var sol = ps.sizeOverLifetime;
                    sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 1.4f)));

                    var col = ps.colorOverLifetime;
                    col.enabled = true;
                    var grad = new Gradient();
                    grad.SetKeys(
                        new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                        new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0f, 1f) });
                    col.color = grad;

                    var noise = ps.noise;
                    noise.enabled = true;
                    noise.strength = 0.35f;
                    noise.frequency = 0.5f;

                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    r.renderMode = ParticleSystemRenderMode.Billboard;
                    r.alignment = ParticleSystemRenderSpace.View;
                    r.sharedMaterial = vaporMat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;

                    return ps;
                }

                var wuL = ConfigureWingSurface("Jet_Hero/WingVapour_Upper_L", new Vector3(-2.55f, 0.22f, -0.50f));
                var wuR = ConfigureWingSurface("Jet_Hero/WingVapour_Upper_R", new Vector3(2.55f, 0.22f, -0.50f));

                var wvc = root.GetComponent<WingVapourController>();
                if (wvc != null)
                {
                    var so = new SerializedObject(wvc);
                    SetPsArray(so.FindProperty("upperWingParticles"), wuL, wuR);
                    var trailsProp = so.FindProperty("wingtipTrails");
                    if (trailsProp != null)
                    {
                        trailsProp.arraySize = 2;
                        trailsProp.GetArrayElementAtIndex(0).objectReferenceValue = trL;
                        trailsProp.GetArrayElementAtIndex(1).objectReferenceValue = trR;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, "Assets/_Game/Prefabs/PlayerJet.prefab");
                PrefabUtility.UnloadPrefabContents(root);
            }

            var fxData = AssetDatabase.LoadAssetAtPath<JetEffectsData>("Assets/_Game/Data/DefaultJetEffectsData.asset");
            if (fxData != null)
            {
                fxData.vapourMinG = 4.0f;
                fxData.vapourOffG = 3.5f;
                fxData.vapourFullG = 9.0f;
                fxData.vapourMinAoA = 12f;
                fxData.vapourOffAoA = 10f;
                fxData.vapourFullAoA = 26f;
                fxData.transonicVapourMinMach = 0.90f;
                fxData.transonicVapourMaxMach = 1.10f;
                fxData.vapourLifetime = 0.55f;
                fxData.vapourFadeRate = 3.33f;
                fxData.maxUpperWingEmission = 45f;
                fxData.wingtipTrailMinG = 4.0f;
                fxData.wingtipTrailFullG = 9.0f;
                fxData.wingtipTrailTime = 0.5f;
                fxData.wingtipTrailWidth = 0.15f;
                fxData.wingtipTrailMaxAlpha = 0.25f;
                EditorUtility.SetDirty(fxData);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VfxRebuildSetup] Completed RebuildWingVapourOnly.");
        }

        private static Texture2D ConfigureTexture(string path, int maxSize)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true;
                ti.sRGBTexture = true;
                ti.mipmapEnabled = true;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.maxTextureSize = maxSize;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Material CreateOrUpdateParticleMat(string path, Texture2D tex, bool additive, Color tint, float softNear, float softFar)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }

            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", additive ? 2f : 0f); // 0=Alpha, 2=Additive in URP Particles/Unlit
            mat.SetFloat("_SrcBlend", additive ? (float)BlendMode.SrcAlpha : (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SoftParticlesEnabled", 1f);
            mat.SetFloat("_SoftParticlesNearFadeDistance", softNear);
            mat.SetFloat("_SoftParticlesFarFadeDistance", softFar);
            mat.SetVector("_SoftParticleFadeParams", new Vector4(softNear, 1f / Mathf.Max(0.01f, softFar - softNear), 0f, 0f));
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_SOFTPARTICLES_ON");
            if (additive)
            {
                mat.EnableKeyword("_BLENDMODE_ADD");
            }
            else
            {
                mat.DisableKeyword("_BLENDMODE_ADD");
            }
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject RebuildMuzzleFlashPrefab(string path, Material flashMat)
        {
            var root = new GameObject("VFX_MuzzleFlash");
            var ps = root.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.08f;
            main.loop = false;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.06f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = Color.white;
            main.maxParticles = 8;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.numTilesX = 4;
            tsa.numTilesY = 4;
            tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            tsa.cycleCount = 1;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.sharedMaterial = flashMat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            var lightGo = new GameObject("MuzzleLight");
            lightGo.transform.SetParent(root.transform, false);
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.72f, 0.35f);
            lt.intensity = 6f;
            lt.range = 8f;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateGunSmokePrefab(string path, Material smokeMat)
        {
            var root = new GameObject("VFX_GunSmoke");
            var ps = root.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.1f;
            main.loop = false;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.85f, 0.87f, 0.90f, 0.75f);
            main.maxParticles = 16;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = 0.05f;

            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.numTilesX = 8;
            tsa.numTilesY = 8;
            tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            tsa.cycleCount = 1;

            var vol = ps.velocityOverLifetime;
            vol.enabled = true;
            vol.space = ParticleSystemSimulationSpace.World;
            vol.y = 0.8f;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 4f)));

            var rol = ps.rotationOverLifetime;
            rol.enabled = true;
            rol.z = new ParticleSystem.MinMaxCurve(-40f * Mathf.Deg2Rad, 40f * Mathf.Deg2Rad);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.88f, 0.9f, 0.92f), 0f), new GradientColorKey(new Color(0.75f, 0.77f, 0.80f), 1f) },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.35f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.4f;
            noise.frequency = 0.3f;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.sharedMaterial = smokeMat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static void UpdatePlayerJetPrefab(string path, Material vaporMat, Texture2D vaporTex)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            if (root == null) return;

            ParticleSystem ConfigureVapourEmitter(string childPath)
            {
                Transform t = root.transform.Find(childPath);
                if (t == null) return null;

                var oldTrail = t.GetComponent<TrailRenderer>();
                if (oldTrail != null) Object.DestroyImmediate(oldTrail);

                var ps = t.GetComponent<ParticleSystem>();
                if (ps == null) ps = t.gameObject.AddComponent<ParticleSystem>();

                var main = ps.main;
                main.duration = 2f;
                main.loop = true;
                main.playOnAwake = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
                main.startSpeed = 0.5f;
                main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.95f, 0.97f, 1f, 0f);
                main.maxParticles = 90;

                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 0f;

                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 2.4f)));

                var col = ps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.45f, 0.5f), new GradientAlphaKey(0f, 1f) });
                col.color = grad;

                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.35f;
                noise.frequency = 0.4f;

                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Billboard;
                r.alignment = ParticleSystemRenderSpace.View;
                r.sharedMaterial = vaporMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;

                return ps;
            }

            var wtL = ConfigureVapourEmitter("Jet_Hero/Wingtip_L");
            var wtR = ConfigureVapourEmitter("Jet_Hero/Wingtip_R");
            var wrL = ConfigureVapourEmitter("Jet_Hero/WingRoot_L");
            var wrR = ConfigureVapourEmitter("Jet_Hero/WingRoot_R");
            var wuL = ConfigureVapourEmitter("Jet_Hero/WingVapour_Upper_L");
            var wuR = ConfigureVapourEmitter("Jet_Hero/WingVapour_Upper_R");

            var wvc = root.GetComponent<WingVapourController>();
            if (wvc != null)
            {
                var so = new SerializedObject(wvc);
                SetPsArray(so.FindProperty("upperWingParticles"), wuL, wuR);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // Soften Prandtl-Glauert VapourCone material with Vapor_Puff texture if available
            var coneTf = root.transform.Find("Jet_Hero/VapourCone");
            if (coneTf != null && coneTf.TryGetComponent<Renderer>(out var coneRend) && coneRend.sharedMaterial != null && vaporTex != null)
            {
                coneRend.sharedMaterial.SetTexture("_BaseMap", vaporTex);
                EditorUtility.SetDirty(coneRend.sharedMaterial);
            }

            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }

        private static void SetPsArray(SerializedProperty prop, ParticleSystem a, ParticleSystem b)
        {
            if (prop == null) return;
            prop.arraySize = 2;
            prop.GetArrayElementAtIndex(0).objectReferenceValue = a;
            prop.GetArrayElementAtIndex(1).objectReferenceValue = b;
        }

        private static void UpdateAssets(GameObject muzzlePrefab, GameObject gunSmokePrefab)
        {
            var vfxSettings = AssetDatabase.LoadAssetAtPath<VfxQualitySettingsData>("Assets/_Game/Data/DefaultVfxQualitySettings.asset");
            if (vfxSettings != null)
            {
                vfxSettings.muzzleFlashPrefab = muzzlePrefab;
                vfxSettings.gunSmokePrefab = gunSmokePrefab;
                vfxSettings.muzzlePoolSize = 24;
                vfxSettings.gunSmokePoolSize = 24;
                EditorUtility.SetDirty(vfxSettings);
            }

            var fxData = AssetDatabase.LoadAssetAtPath<JetEffectsData>("Assets/_Game/Data/DefaultJetEffectsData.asset");
            if (fxData != null)
            {
                fxData.vapourMinG = 4.0f;
                fxData.vapourOffG = 3.5f;
                fxData.vapourFullG = 9.0f;
                fxData.vapourMinAoA = 12f;
                fxData.vapourOffAoA = 10f;
                fxData.vapourFullAoA = 26f;
                fxData.transonicVapourMinMach = 0.90f;
                fxData.transonicVapourMaxMach = 1.10f;
                fxData.vapourLifetime = 0.55f;
                fxData.vapourFadeRate = 3.33f;
                fxData.maxUpperWingEmission = 45f;
                EditorUtility.SetDirty(fxData);
            }
        }
    }
}
