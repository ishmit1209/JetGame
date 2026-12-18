using JetCombat.Flight;
using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    /// <summary>
    /// Renders layered afterburner flame, pulsing shock diamonds, exhaust glow/light,
    /// and heat shimmer behind a jet's exhaust nozzle. Zero per-frame allocation.
    /// </summary>
    public class JetAfterburnerVFX : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private Transform nozzleTransform;
        [SerializeField] private Vector3 fallbackNozzleLocalPos = new Vector3(0f, 0.1f, -6.2f);
        [SerializeField] private Material flameMaterial;
        [SerializeField] private Material glowMaterial;
        [SerializeField] private Material heatHazeMaterial;

        private Transform vfxRoot;
        private ParticleSystem flamePs;
        private ParticleSystem hazePs;
        private Transform[] shockDiamonds;
        private MeshRenderer[] diamondRenderers;
        private Transform glowDisc;
        private Light exhaustLight;
        private MaterialPropertyBlock mpb;

        private float currentAbBlend;
        private float currentThrottle;
        private bool manualOverride;
        private bool manualAb;
        private float manualThrottle;
        private bool allowHeatHaze = true;
        private bool allowLight = true;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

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
            if (nozzleTransform != null) return;
            var children = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                string n = children[i].name.ToLowerInvariant();
                if (n.Contains("nozzle") || n.Contains("exhaust") || n.Contains("afterburner"))
                {
                    nozzleTransform = children[i];
                    return;
                }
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
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                flameMaterial = new Material(sh) { name = "Runtime_AfterburnerFlame" };
                flameMaterial.SetColor(BaseColorId, new Color(1f, 0.65f, 0.22f, 1f));
                if (flameMaterial.HasProperty("_Surface")) flameMaterial.SetFloat("_Surface", 1f);
                if (flameMaterial.HasProperty("_Blend")) flameMaterial.SetFloat("_Blend", 2f);
            }
            if (glowMaterial == null) glowMaterial = flameMaterial;

            // 1. Layered Core Flame
            var flameGo = new GameObject("AB_CoreFlame");
            flameGo.transform.SetParent(vfxRoot, false);
            flameGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            flamePs = flameGo.AddComponent<ParticleSystem>();
            var fm = flamePs.main;
            fm.playOnAwake = false;
            fm.loop = true;
            fm.maxParticles = 40;
            fm.startLifetime = 0.09f;
            fm.startSpeed = 28f;
            fm.startSize = new ParticleSystem.MinMaxCurve(0.65f, 1.05f);
            fm.startColor = new Color(1f, 0.72f, 0.3f, 0.9f);
            fm.simulationSpace = ParticleSystemSimulationSpace.Local;
            var fEm = flamePs.emission;
            fEm.rateOverTime = 0f;
            var fSh = flamePs.shape;
            fSh.shapeType = ParticleSystemShapeType.Cone;
            fSh.angle = 5f;
            fSh.radius = 0.28f;
            var fSol = flamePs.sizeOverLifetime;
            fSol.enabled = true;
            fSol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.15f)));
            flameGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = flameMaterial;

            // 2. Shock Diamonds (4 glowing discs behind nozzle)
            Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            shockDiamonds = new Transform[4];
            diamondRenderers = new MeshRenderer[4];
            for (int i = 0; i < 4; i++)
            {
                var dGo = new GameObject($"ShockDiamond_{i}");
                dGo.transform.SetParent(vfxRoot, false);
                dGo.transform.localPosition = new Vector3(0f, 0f, -0.55f - i * 0.75f);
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

            // 3. Exhaust Glow + PointLight
            var glowGo = new GameObject("AB_Glow");
            glowGo.transform.SetParent(vfxRoot, false);
            glowGo.transform.localPosition = new Vector3(0f, 0f, -0.25f);
            var gmf = glowGo.AddComponent<MeshFilter>();
            gmf.sharedMesh = quad;
            var gmr = glowGo.AddComponent<MeshRenderer>();
            gmr.sharedMaterial = glowMaterial;
            gmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowDisc = glowGo.transform;
            glowGo.SetActive(false);

            var lightGo = new GameObject("AB_PointLight");
            lightGo.transform.SetParent(vfxRoot, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, -1.2f);
            exhaustLight = lightGo.AddComponent<Light>();
            exhaustLight.type = LightType.Point;
            exhaustLight.color = new Color(1f, 0.62f, 0.25f);
            exhaustLight.range = 16f;
            exhaustLight.intensity = 0f;
            exhaustLight.enabled = false;

            // 4. Heat Shimmer
            if (heatHazeMaterial != null)
            {
                var hazeGo = new GameObject("AB_HeatHaze");
                hazeGo.transform.SetParent(vfxRoot, false);
                hazeGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                hazePs = hazeGo.AddComponent<ParticleSystem>();
                var hm = hazePs.main;
                hm.playOnAwake = false;
                hm.loop = true;
                hm.maxParticles = 18;
                hm.startLifetime = 0.28f;
                hm.startSpeed = 16f;
                hm.startSize = 1.6f;
                hm.startColor = new Color(1f, 1f, 1f, 0.55f);
                hm.simulationSpace = ParticleSystemSimulationSpace.Local;
                var hEm = hazePs.emission;
                hEm.rateOverTime = 0f;
                hazeGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = heatHazeMaterial;
            }
        }

        private void LateUpdate()
        {
            bool ab = manualOverride ? manualAb : (flightController != null && flightController.AfterburnerActive);
            float thr = manualOverride ? manualThrottle : (flightController != null ? flightController.Throttle : 0f);

            currentAbBlend = Mathf.MoveTowards(currentAbBlend, ab ? 1f : 0f, Time.deltaTime * 6f);
            currentThrottle = Mathf.MoveTowards(currentThrottle, thr, Time.deltaTime * 5f);

            if (flamePs != null)
            {
                var em = flamePs.emission;
                em.rateOverTime = currentAbBlend * 75f;
                if (currentAbBlend > 0.02f && !flamePs.isPlaying) flamePs.Play(true);
                else if (currentAbBlend <= 0.02f && flamePs.isPlaying) flamePs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (hazePs != null)
            {
                bool showHaze = allowHeatHaze && currentThrottle > 0.35f;
                var hem = hazePs.emission;
                hem.rateOverTime = showHaze ? Mathf.Lerp(10f, 28f, Mathf.Max(currentThrottle, currentAbBlend)) : 0f;
                if (showHaze && !hazePs.isPlaying) hazePs.Play(true);
                else if (!showHaze && hazePs.isPlaying) hazePs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            UnityEngine.Camera cam = UnityEngine.Camera.main;
            Quaternion billRot = cam != null ? cam.transform.rotation : transform.rotation;
            float flicker = 0.88f + 0.12f * Mathf.Sin(Time.time * 42f);

            bool showDiamonds = currentAbBlend > 0.05f;
            for (int i = 0; i < shockDiamonds.Length; i++)
            {
                if (shockDiamonds[i] == null) continue;
                shockDiamonds[i].gameObject.SetActive(showDiamonds);
                if (!showDiamonds) continue;

                float falloff = 1f - i * 0.18f;
                float pulse = 0.85f + 0.22f * Mathf.Sin(Time.time * 55f - i * 1.4f);
                shockDiamonds[i].rotation = billRot;
                shockDiamonds[i].localScale = Vector3.one * (0.72f * falloff * pulse * currentAbBlend);

                if (diamondRenderers[i] != null)
                {
                    Color c = Color.Lerp(new Color(0.55f, 0.78f, 1f, 0.9f), new Color(1f, 0.65f, 0.22f, 0.85f), i / 3f);
                    c.a *= currentAbBlend * flicker;
                    mpb.SetColor(BaseColorId, c);
                    diamondRenderers[i].SetPropertyBlock(mpb);
                }
            }

            if (glowDisc != null)
            {
                glowDisc.gameObject.SetActive(showDiamonds);
                if (showDiamonds)
                {
                    glowDisc.rotation = billRot;
                    glowDisc.localScale = Vector3.one * (1.35f * flicker * currentAbBlend);
                }
            }

            if (exhaustLight != null)
            {
                bool on = allowLight && currentAbBlend > 0.05f;
                exhaustLight.enabled = on;
                if (on) exhaustLight.intensity = 5.5f * currentAbBlend * flicker;
            }
        }
    }
}
