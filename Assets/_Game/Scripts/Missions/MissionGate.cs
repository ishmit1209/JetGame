using TMPro;
using UnityEngine;

namespace JetCombat.Missions
{
    public enum MissionGateState
    {
        Hidden = 0,
        Upcoming = 1,
        Active = 2,
        Passed = 3
    }

    /// <summary>
    /// Chamfered square Time Trial gate matching the reference aesthetic:
    /// dark metallic frame, cyan outer glow, orange inner glow, translucent cyan energy field,
    /// gate number/chevron, next-gate highlight, and 0.5s fade-out when passed.
    /// </summary>
    public class MissionGate : MonoBehaviour
    {
        private const int CornerCount = 8;

        private LineRenderer outerCyanLine;
        private LineRenderer innerOrangeLine;
        private LineRenderer frameDarkLine;
        private MeshRenderer energyFieldRenderer;
        private TMP_Text gateLabel;

        private Material cyanMat;
        private Material orangeMat;
        private Material darkFrameMat;
        private Material energyMat;

        private MissionGateState currentState = MissionGateState.Hidden;
        private float fadeOutTimer;
        private bool built;

        private void Awake()
        {
            BuildGate();
        }

        private void BuildGate()
        {
            if (built) return;
            built = true;

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");

            darkFrameMat = CreateGateMat(unlit, "GateFrame_Dark", new Color(0.14f, 0.16f, 0.19f, 1f), false);
            cyanMat = CreateGateMat(unlit, "GateGlow_Cyan", new Color(0.20f, 1.40f, 1.80f, 1f), true);
            orangeMat = CreateGateMat(unlit, "GateGlow_Orange", new Color(1.80f, 0.85f, 0.15f, 1f), true);
            energyMat = CreateGateMat(unlit, "GateEnergy_Cyan", new Color(0.15f, 0.80f, 1.00f, 0.14f), true);

            frameDarkLine = CreateLoop("FrameDark", 6.2f, darkFrameMat);
            outerCyanLine = CreateLoop("OuterCyanGlow", 2.2f, cyanMat);
            innerOrangeLine = CreateLoop("InnerOrangeGlow", 2.0f, orangeMat);

            var fieldGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fieldGo.name = "EnergyField";
            Destroy(fieldGo.GetComponent<Collider>());
            fieldGo.transform.SetParent(transform, false);
            energyFieldRenderer = fieldGo.GetComponent<MeshRenderer>();
            energyFieldRenderer.sharedMaterial = energyMat;
            energyFieldRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            energyFieldRenderer.receiveShadows = false;

            var lblGo = new GameObject("GateNumberLabel");
            lblGo.transform.SetParent(transform, false);
            gateLabel = lblGo.AddComponent<TextMeshPro>();
            gateLabel.fontSize = 90f;
            gateLabel.fontStyle = FontStyles.Bold;
            gateLabel.alignment = TextAlignmentOptions.Center;
            gateLabel.color = new Color(0.45f, 0.95f, 1.0f, 0.95f);
        }

        private LineRenderer CreateLoop(string objName, float width, Material mat)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = CornerCount;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.sharedMaterial = mat;
            return lr;
        }

        private static Material CreateGateMat(Shader shader, string matName, Color col, bool transparent)
        {
            var m = new Material(shader) { name = matName };
            m.SetColor("_BaseColor", col);
            m.SetColor("_Color", col);
            if (transparent)
            {
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                m.renderQueue = 3000;
            }
            return m;
        }

        public void Configure(Vector3 worldPos, Quaternion worldRot, float radius, int gateNumber = 1)
        {
            BuildGate();
            transform.SetPositionAndRotation(worldPos, worldRot);

            float s = Mathf.Max(12f, radius);
            float c = s * 0.24f; // chamfer bevel
            SetChamferLoop(frameDarkLine, s * 1.03f, c * 1.03f, 0f);
            SetChamferLoop(outerCyanLine, s * 1.08f, c * 1.08f, -0.4f);
            SetChamferLoop(innerOrangeLine, s * 0.96f, c * 0.96f, 0.4f);

            if (energyFieldRenderer != null)
            {
                energyFieldRenderer.transform.localScale = new Vector3(s * 1.9f, s * 1.9f, 1f);
            }
            if (gateLabel != null)
            {
                gateLabel.transform.localPosition = new Vector3(0f, s + 9f, 0f);
                gateLabel.text = $"{gateNumber:00}  >";
            }
        }

        private static void SetChamferLoop(LineRenderer lr, float s, float c, float zOff)
        {
            if (lr == null) return;
            float b = s - c;
            lr.SetPosition(0, new Vector3(-b, s, zOff));
            lr.SetPosition(1, new Vector3(b, s, zOff));
            lr.SetPosition(2, new Vector3(s, b, zOff));
            lr.SetPosition(3, new Vector3(s, -b, zOff));
            lr.SetPosition(4, new Vector3(b, -s, zOff));
            lr.SetPosition(5, new Vector3(-b, -s, zOff));
            lr.SetPosition(6, new Vector3(-s, -b, zOff));
            lr.SetPosition(7, new Vector3(-s, b, zOff));
        }

        public void SetState(MissionGateState state)
        {
            BuildGate();
            currentState = state;
            if (state == MissionGateState.Hidden)
            {
                fadeOutTimer = 0f;
                gameObject.SetActive(false);
                return;
            }
            if (state == MissionGateState.Passed)
            {
                fadeOutTimer = 0.5f;
                gameObject.SetActive(true);
                return;
            }

            fadeOutTimer = 0f;
            gameObject.SetActive(true);
            bool active = state == MissionGateState.Active;
            ApplyVisualIntensity(active ? 1f : 0.35f, active);
        }

        private void Update()
        {
            if (currentState != MissionGateState.Passed) return;
            fadeOutTimer -= Time.deltaTime;
            if (fadeOutTimer <= 0f)
            {
                currentState = MissionGateState.Hidden;
                gameObject.SetActive(false);
                return;
            }
            ApplyVisualIntensity(Mathf.Clamp01(fadeOutTimer / 0.5f) * 0.6f, false);
        }

        private void ApplyVisualIntensity(float alpha, bool isActive)
        {
            float cyanBoost = isActive ? 1.5f : 0.7f;
            float orangeBoost = isActive ? 1.6f : 0.65f;
            if (cyanMat != null) cyanMat.SetColor("_BaseColor", new Color(0.20f * cyanBoost, 0.90f * cyanBoost, 1.15f * cyanBoost, alpha));
            if (orangeMat != null) orangeMat.SetColor("_BaseColor", new Color(1.15f * orangeBoost, 0.55f * orangeBoost, 0.12f * orangeBoost, alpha));
            if (energyMat != null) energyMat.SetColor("_BaseColor", new Color(0.15f, 0.80f, 1.00f, (isActive ? 0.16f : 0.05f) * alpha));
            if (gateLabel != null)
            {
                Color lc = isActive ? new Color(0.55f, 1f, 1f, alpha) : new Color(0.45f, 0.8f, 1f, alpha * 0.6f);
                gateLabel.color = lc;
            }
        }
    }
}
