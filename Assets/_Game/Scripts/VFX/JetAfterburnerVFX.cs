using JetCombat.Flight;
using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    /// <summary>
    /// Renders a tapered layered afterburner cone (white-blue core, orange-yellow body, red outer),
    /// 5 flickering shock diamonds, nozzle glow + red-orange nozzle emission, heat shimmer,
    /// sparse world-space sparks, and an AB-only 7m point light. Zero per-frame allocation.
    /// </summary>
    public class JetAfterburnerVFX : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private Transform nozzleTransform;
        [SerializeField] private Vector3 fallbackNozzleLocalPos = new Vector3(0f, 0.1f, -6.2f);
        [SerializeField] private Material flameMaterial;
        [SerializeField] private Material glowMaterial;
        [SerializeField] private Material heatHazeMaterial;
        [SerializeField] private float fullAfterburnerLength = 9.0f;

        private Transform vfxRoot;
        private Transform coreCone;
        private Transform bodyCone;
        private Transform outerCone;
        private MeshRenderer coreRend;
        private MeshRenderer bodyRend;
        private MeshRenderer outerRend;
        private Renderer nozzleRenderer;

        private Transform[] shockDiamonds;
        private MeshRenderer[] diamondRenderers;
        private Transform nozzleGlow;
        private MeshRenderer nozzleGlowRend;

        private ParticleSystem localFlamePs;
        private ParticleSystem worldSparksPs;
        private ParticleSystem hazePs;
        private Light exhaustLight;
        private MaterialPropertyBlock mpb;

        private float currentAbBlend;
        private float currentMilBlend;
        private float currentThrottle;
        private bool manualOverride;
        private bool manualAb;
        private float manualThrottle;
        private bool allowHeatHaze = true;
        private bool allowLight = true;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static Mesh sharedTaperedConeMesh;

        private void Awake()
        {
            if (flightController == null) flightController = GetComponent<FlightController>();
            mpb = new MaterialPropertyBlock();
            FindNozzle();
            BuildVisuals();
            RefreshQuality();
        }

        private void OnEnable()
        {
            var gsm = FindAnyObjectByType<GraphicsSettingsManager>();
            if (gsm != null) gsm.OnEffectsQualityChanged += OnQualityChanged;
        }

        private void OnDisable()
        {
            var gsm = FindAnyObjectByType<GraphicsSettingsManager>();
            if (gsm != null) gsm.OnEffectsQualityChanged -= OnQualityChanged;
            if (exhaustLight != null) exhaustLight.enabled = false;
        }

        private void OnQualityChanged(GraphicsQualityLevel level)
        {
            allowHeatHaze = level != GraphicsQualityLevel.Low;
            allowLight = level >= GraphicsQualityLevel.Medium;
            if (!allowHeatHaze && hazePs != null) hazePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (!allowLight && exhaustLight != null) exhaustLight.enabled = false;
        }

        private void RefreshQuality()
        {
            var gsm = FindAnyObjectByType<GraphicsSettingsManager>();
            OnQualityChanged(gsm != null ? gsm.EffectsLevel : GraphicsQualityLevel.Medium);
        }

        public void SetManualAfterburner(bool active, float throttle)
        {
            manualOverride = true;
            manualAb = active;
            manualThrottle = Mathf.Clamp01(throttle);
        }

        private void FindNozzle()
        {
            if (nozzleTransform == null)
            {
                var children = GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < children.Length; i++)
                {
                    string n = children[i].name.ToLowerInvariant();
                    if (n.Contains("nozzle") || n.Contains("exhaust") || n.Contains("afterburner"))
                    {
                        nozzleTransform = children[i];
                        break;
                    }
                }
            }
            if (nozzleTransform != null)
            {
                nozzleRenderer = nozzleTransform.GetComponentInChildren<Renderer>(true);
            }
        }

        private void BuildVisuals()
        {
            var rootGo = new GameObject("AfterburnerVFX_Root");
            vfxRoot = rootGo.transform;
            if (nozzleTransform != null)
            {
                vfxRoot.SetParent(nozzleTransform, false);
                vfxRoot.localPosition = Vector3.zero;
            }
            else
            {
                vfxRoot.SetParent(transform, false);
                vfxRoot.localPosition = fallbackNozzleLocalPos;
            }

            if (flameMaterial == null)
            {
                flameMaterial = CreateAdditiveMat("Runtime_AB_Plume", null, new Color(1f, 0.72f, 0.3f, 0.9f));
            }
            if (glowMaterial == null)
            {
                glowMaterial = flameMaterial;
            }

            Mesh coneMesh = GetOrCreateTaperedConeMesh();
            CreatePlumeCone("AB_CoreCone", coneMesh, flameMaterial, out coreCone, out coreRend);
            CreatePlumeCone("AB_BodyCone", coneMesh, flameMaterial, out bodyCone, out bodyRend);
            CreatePlumeCone("AB_OuterCone", coneMesh, flameMaterial, out outerCone, out outerRend);

            // 5 Shock Diamonds along the plume
            Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            shockDiamonds = new Transform[5];
            diamondRenderers = new MeshRenderer[5];
            for (int i = 0; i < shockDiamonds.Length; i++)
            {
                var dGo = new GameObject($"ShockDiamond_{i}");
                dGo.transform.SetParent(vfxRoot, false);
                var mf = dGo.AddComponent<MeshFilter>();
                mf.sharedMesh = quad;
                var mr = dGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = glowMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                shockDiamonds[i] = dGo.transform;
                diamondRenderers[i] = mr;
                dGo.SetActive(false);
            }

            // Nozzle mouth additive glow
            var glowGo = new GameObject("AB_NozzleGlow");
            glowGo.transform.SetParent(vfxRoot, false);
            glowGo.transform.localPosition = new Vector3(0f, 0f, -0.15f);
            var gmf = glowGo.AddComponent<MeshFilter>();
            gmf.sharedMesh = quad;
            nozzleGlowRend = glowGo.AddComponent<MeshRenderer>();
            nozzleGlowRend.sharedMaterial = glowMaterial;
            nozzleGlowRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            nozzleGlow = glowGo.transform;
            glowGo.SetActive(false);

            // Local-space dense flame particles inside the cone
            var flameGo = new GameObject("AB_LocalFlame");
            flameGo.transform.SetParent(vfxRoot, false);
            flameGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            localFlamePs = flameGo.AddComponent<ParticleSystem>();
            var fm = localFlamePs.main;
            fm.playOnAwake = false;
            fm.loop = true;
            fm.maxParticles = 48;
            fm.startLifetime = 0.16f;
            fm.startSpeed = 42f;
            fm.startSize = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
            fm.startColor = new Color(1f, 0.72f, 0.28f, 0.75f);
            fm.simulationSpace = ParticleSystemSimulationSpace.Local;
            var fEm = localFlamePs.emission;
            fEm.rateOverTime = 0f;
            var fSh = localFlamePs.shape;
            fSh.shapeType = ParticleSystemShapeType.Cone;
            fSh.angle = 3f;
            fSh.radius = 0.35f;
            var fSol = localFlamePs.sizeOverLifetime;
            fSol.enabled = true;
            fSol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));
            flameGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = glowMaterial;

            // Sparse world-space sparks during afterburner
            var sparkGo = new GameObject("AB_WorldSparks");
            sparkGo.transform.SetParent(vfxRoot, false);
            sparkGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            worldSparksPs = sparkGo.AddComponent<ParticleSystem>();
            var sm = worldSparksPs.main;
            sm.playOnAwake = false;
            sm.loop = true;
            sm.maxParticles = 24;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.32f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(12f, 24f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            sm.startColor = new Color(1f, 0.78f, 0.35f, 1f);
            sm.simulationSpace = ParticleSystemSimulationSpace.World;
            var sEm = worldSparksPs.emission;
            sEm.rateOverTime = 0f;
            sparkGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = glowMaterial;

            // AB-only PointLight (range 7m, no shadows, orange-white)
            var lightGo = new GameObject("AB_PointLight");
            lightGo.transform.SetParent(vfxRoot, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, -1.0f);
            exhaustLight = lightGo.AddComponent<Light>();
            exhaustLight.type = LightType.Point;
            exhaustLight.color = new Color(1f, 0.76f, 0.44f);
            exhaustLight.range = 7f;
            exhaustLight.intensity = 0f;
            exhaustLight.shadows = LightShadows.None;
            exhaustLight.enabled = false;

            // Subtle heat shimmer behind nozzle
            if (heatHazeMaterial != null)
            {
                var hazeGo = new GameObject("AB_HeatHaze");
                hazeGo.transform.SetParent(vfxRoot, false);
                hazeGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                hazePs = hazeGo.AddComponent<ParticleSystem>();
                var hm = hazePs.main;
                hm.playOnAwake = false;
                hm.loop = true;
                hm.maxParticles = 16;
                hm.startLifetime = 0.25f;
                hm.startSpeed = 18f;
                hm.startSize = 1.6f;
                hm.startColor = new Color(1f, 1f, 1f, 0.5f);
                hm.simulationSpace = ParticleSystemSimulationSpace.Local;
                var hEm = hazePs.emission;
                hEm.rateOverTime = 0f;
                hazeGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = heatHazeMaterial;
            }
        }

        private void CreatePlumeCone(string goName, Mesh mesh, Material mat, out Transform tr, out MeshRenderer mr)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(vfxRoot, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            tr = go.transform;
            go.SetActive(false);
        }

        private void LateUpdate()
        {
            bool ab = manualOverride ? manualAb : (flightController != null && flightController.AfterburnerActive);
            float thr = manualOverride ? manualThrottle : (flightController != null ? flightController.Throttle : 0f);

            // Smooth 0.3s ignition and shutdown
            float abRate = Time.deltaTime / 0.3f;
            currentAbBlend = Mathf.MoveTowards(currentAbBlend, ab ? 1f : 0f, abRate);
            currentThrottle = Mathf.MoveTowards(currentThrottle, thr, Time.deltaTime * 5f);
            float milTarget = (!ab && currentThrottle > 0.15f) ? Mathf.InverseLerp(0.15f, 1f, currentThrottle) : 0f;
            currentMilBlend = Mathf.MoveTowards(currentMilBlend, milTarget, abRate);

            float flicker = 0.90f + 0.10f * Mathf.Sin(Time.time * 48f);
            float plumeLen = Mathf.Lerp(currentMilBlend * 2.0f, fullAfterburnerLength * flicker, currentAbBlend);
            bool showPlume = plumeLen > 0.12f;

            // Layered tapered cones
            UpdateCone(coreCone, coreRend, showPlume,
                new Vector3(0.32f, 0.32f, plumeLen * 0.65f),
                Color.Lerp(new Color(0.45f, 0.72f, 1f, 0.45f * currentMilBlend), new Color(0.88f, 0.95f, 1f, 0.92f), currentAbBlend));

            UpdateCone(bodyCone, bodyRend, currentAbBlend > 0.03f,
                new Vector3(0.52f, 0.52f, plumeLen * 0.95f),
                new Color(1f, 0.65f, 0.18f, 0.72f * currentAbBlend));

            UpdateCone(outerCone, outerRend, currentAbBlend > 0.05f,
                new Vector3(0.68f, 0.68f, plumeLen * 1.05f),
                new Color(1f, 0.25f, 0.05f, 0.34f * currentAbBlend));

            // 5 Shock Diamonds
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            Quaternion billRot = cam != null ? cam.transform.rotation : transform.rotation;
            bool showAb = currentAbBlend > 0.05f;
            for (int i = 0; i < shockDiamonds.Length; i++)
            {
                if (shockDiamonds[i] == null) continue;
                shockDiamonds[i].gameObject.SetActive(showAb);
                if (!showAb) continue;

                float t = (i + 0.6f) / shockDiamonds.Length;
                shockDiamonds[i].localPosition = new Vector3(0f, 0f, -plumeLen * t * 0.85f);
                shockDiamonds[i].rotation = billRot;
                float falloff = 1f - t * 0.55f;
                float pulse = 0.86f + 0.22f * Mathf.Sin(Time.time * 58f - i * 1.3f);
                shockDiamonds[i].localScale = Vector3.one * (0.68f * falloff * pulse * currentAbBlend);

                if (diamondRenderers[i] != null)
                {
                    Color c = Color.Lerp(new Color(0.75f, 0.9f, 1f, 0.95f), new Color(1f, 0.68f, 0.24f, 0.85f), t);
                    c.a *= currentAbBlend * flicker;
                    mpb.SetColor(BaseColorId, c);
                    diamondRenderers[i].SetPropertyBlock(mpb);
                }
            }

            // Nozzle mouth glow + red-orange nozzle emission
            if (nozzleGlow != null)
            {
                nozzleGlow.gameObject.SetActive(showAb);
                if (showAb)
                {
                    nozzleGlow.rotation = billRot;
                    nozzleGlow.localScale = Vector3.one * (1.25f * flicker * currentAbBlend);
                    if (nozzleGlowRend != null)
                    {
                        mpb.SetColor(BaseColorId, new Color(1f, 0.62f, 0.22f, 0.65f * currentAbBlend));
                        nozzleGlowRend.SetPropertyBlock(mpb);
                    }
                }
            }

            if (nozzleRenderer != null)
            {
                mpb.SetColor(EmissionColorId, new Color(1f, 0.32f, 0.05f, 1f) * (2.2f * currentAbBlend));
                nozzleRenderer.SetPropertyBlock(mpb);
            }

            // Local flame particles + sparse world sparks + heat shimmer
            if (localFlamePs != null)
            {
                var em = localFlamePs.emission;
                em.rateOverTime = showAb ? 55f * currentAbBlend : 0f;
                if (showAb && !localFlamePs.isPlaying) localFlamePs.Play(true);
                else if (!showAb && localFlamePs.isPlaying) localFlamePs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (worldSparksPs != null)
            {
                var sem = worldSparksPs.emission;
                sem.rateOverTime = showAb ? 16f * currentAbBlend : 0f;
                if (showAb && !worldSparksPs.isPlaying) worldSparksPs.Play(true);
                else if (!showAb && worldSparksPs.isPlaying) worldSparksPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (hazePs != null)
            {
                bool showHaze = allowHeatHaze && currentThrottle > 0.35f;
                var hem = hazePs.emission;
                hem.rateOverTime = showHaze ? Mathf.Lerp(8f, 24f, Mathf.Max(currentThrottle, currentAbBlend)) : 0f;
                if (showHaze && !hazePs.isPlaying) hazePs.Play(true);
                else if (!showHaze && hazePs.isPlaying) hazePs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            // Point light ONLY when AB is on
            if (exhaustLight != null)
            {
                bool on = allowLight && showAb;
                exhaustLight.enabled = on;
                if (on)
                {
                    exhaustLight.range = 7f;
                    exhaustLight.intensity = 4.5f * currentAbBlend * flicker;
                }
            }
        }

        private void UpdateCone(Transform tr, MeshRenderer mr, bool visible, Vector3 scale, Color color)
        {
            if (tr == null || mr == null) return;
            tr.gameObject.SetActive(visible);
            if (!visible) return;
            tr.localScale = scale;
            mpb.SetColor(BaseColorId, color);
            mr.SetPropertyBlock(mpb);
        }

        private static Material CreateAdditiveMat(string name, Texture2D tex, Color color)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            var mat = new Material(sh) { name = name };
            if (tex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            mat.SetColor(BaseColorId, color);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3050;
            return mat;
        }

        private static Mesh GetOrCreateTaperedConeMesh()
        {
            if (sharedTaperedConeMesh != null) return sharedTaperedConeMesh;
            const int segs = 16;
            Vector3[] verts = new Vector3[(segs + 1) * 2];
            Vector2[] uvs = new Vector2[(segs + 1) * 2];
            int[] tris = new int[segs * 6];

            for (int i = 0; i <= segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[i] = new Vector3(c * 0.9f, s * 0.9f, 0f);
                verts[i + segs + 1] = new Vector3(c * 0.1f, s * 0.1f, -1f);
                uvs[i] = new Vector2(i / (float)segs, 0f);
                uvs[i + segs + 1] = new Vector2(i / (float)segs, 1f);
            }

            for (int i = 0; i < segs; i++)
            {
                int b = i * 6;
                int n = i + 1;
                int top = i + segs + 1;
                int topN = n + segs + 1;
                tris[b] = i; tris[b + 1] = n; tris[b + 2] = top;
                tris[b + 3] = n; tris[b + 4] = topN; tris[b + 5] = top;
            }

            sharedTaperedConeMesh = new Mesh { name = "AfterburnerTaperedCone" };
            sharedTaperedConeMesh.vertices = verts;
            sharedTaperedConeMesh.uv = uvs;
            sharedTaperedConeMesh.triangles = tris;
            sharedTaperedConeMesh.RecalculateNormals();
            return sharedTaperedConeMesh;
        }
    }
}
