#if UNITY_EDITOR
using JetCombat.Settings;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace JetCombat.VFX.Editor
{
    /// <summary>
    /// Builds Assets/_Game/Scenes/VfxTestScene.unity with spawn buttons, slow-motion toggle,
    /// quality tier switcher, and live FPS + active particle counter.
    /// </summary>
    public static class VfxTestSceneBuilder
    {
        private const string ScenePath = "Assets/_Game/Scenes/VfxTestScene.unity";

        [MenuItem("Jet Combat/VFX/Build VFX Test Scene")]
        public static void BuildScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // Ground pad
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "TestGround";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(50f, 1f, 50f);

            // Camera framing
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            if (cam != null)
            {
                cam.transform.position = new Vector3(0f, 16f, -65f);
                cam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
                cam.farClipPlane = 12000f;
            }

            // Managers
            GameObject mgrGo = new GameObject("VfxManagers");
            var gsm = mgrGo.AddComponent<GraphicsSettingsManager>();
            var pool = mgrGo.AddComponent<VFXPoolManager>();
            string[] guids = AssetDatabase.FindAssets("t:VfxQualitySettingsData");
            if (guids.Length > 0)
            {
                var data = AssetDatabase.LoadAssetAtPath<VfxQualitySettingsData>(AssetDatabase.GUIDToAssetPath(guids[0]));
                var so = new SerializedObject(pool);
                so.FindProperty("settings").objectReferenceValue = data;
                so.FindProperty("graphicsSettings").objectReferenceValue = gsm;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // Test Afterburner rig
            GameObject abGo = new GameObject("TestAfterburnerRig");
            abGo.transform.position = new Vector3(-14f, 6f, 0f);
            abGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            var ab = abGo.AddComponent<JetAfterburnerVFX>();
            var abSo = new SerializedObject(ab);
            abSo.FindProperty("glowMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/_Game/VFX/Materials/Mat_VFX_Spark_Add.mat");
            abSo.FindProperty("heatHazeMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Vefects/Free Fire VFX URP/Materials/M_VFX_Heat_Haze_02.mat");
            abSo.ApplyModifiedPropertiesWithoutUndo();

            // EventSystem
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>();

            // UI Canvas
            var canvasGo = new GameObject("VfxTestCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasGo.AddComponent<GraphicRaycaster>();

            var ctrl = canvasGo.AddComponent<VfxTestSceneController>();
            var ctrlSo = new SerializedObject(ctrl);
            ctrlSo.FindProperty("graphicsSettings").objectReferenceValue = gsm;
            ctrlSo.FindProperty("poolManager").objectReferenceValue = pool;
            ctrlSo.FindProperty("testAfterburner").objectReferenceValue = ab;

            // Stats bar
            TMP_Text statsText = CreateLabel(canvasGo.transform, "StatsText", new Vector2(20f, -20f), new Vector2(900f, 44f), "FPS: 60.0 | PARTICLES: 0");
            ctrlSo.FindProperty("statsText").objectReferenceValue = statsText;

            // Buttons panel on left
            var panel = new GameObject("ButtonsPanel");
            panel.transform.SetParent(canvasGo.transform, false);
            var prt = panel.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0f, 1f);
            prt.anchorMax = new Vector2(0f, 1f);
            prt.pivot = new Vector2(0f, 1f);
            prt.anchoredPosition = new Vector2(20f, -75f);
            prt.sizeDelta = new Vector2(250f, 650f);
            var vlg = panel.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 8f;
            vlg.childControlHeight = false;
            vlg.childControlWidth = true;

            CreateButton(panel.transform, "Ground Explosion (1x)", ctrl.SpawnGroundExplosion);
            CreateButton(panel.transform, "Bomb Explosion (2.5x)", ctrl.SpawnBombExplosion);
            CreateButton(panel.transform, "Fuel Tank (2x + Sec)", ctrl.SpawnFuelTankExplosion);
            CreateButton(panel.transform, "Small Explosion (0.6x)", ctrl.SpawnSmallExplosion);
            CreateButton(panel.transform, "Air Explosion", ctrl.SpawnAirExplosion);
            CreateButton(panel.transform, "Missile Launch Puff", ctrl.SpawnMissileLaunchPuff);
            CreateButton(panel.transform, "Persistent Fire", ctrl.SpawnPersistentFire);
            CreateButton(panel.transform, "Toggle Afterburner", ctrl.ToggleAfterburner);
            TMP_Text slowTxt = CreateButton(panel.transform, "Slow Mo: OFF (1.0x)", ctrl.ToggleSlowMotion);
            TMP_Text qualTxt = CreateButton(panel.transform, "Quality: Medium", ctrl.CycleQualityTier);

            ctrlSo.FindProperty("slowMoButtonText").objectReferenceValue = slowTxt;
            ctrlSo.FindProperty("qualityButtonText").objectReferenceValue = qualTxt;
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[VFXOverhaul] Built VFX test scene at {ScenePath}");
        }

        private static TMP_Text CreateLabel(Transform parent, string name, Vector2 pos, Vector2 size, string text)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = 24f;
            tmp.color = Color.white;
            return tmp;
        }

        private static TMP_Text CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
        {
            var go = new GameObject($"Btn_{label}");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(240f, 44f);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.12f, 0.14f, 0.18f, 0.88f);
            var btn = go.AddComponent<Button>();
            UnityEventTools.AddPersistentListener(btn.onClick, action);

            var txtGo = new GameObject("Text");
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            var tmp = txtGo.AddComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 18f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            return tmp;
        }
    }
}
#endif
