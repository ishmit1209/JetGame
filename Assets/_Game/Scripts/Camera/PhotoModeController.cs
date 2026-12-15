using System;
using System.Collections.Generic;
using System.IO;
using JetCombat.Input;
using JetCombat.Missions;
using JetCombat.Settings;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace JetCombat.Camera
{
    public enum PhotoCompareMode
    {
        Off = 0,
        Overlay = 1,
        Split = 2
    }

    /// <summary>
    /// Free camera Photo Mode (P): pauses gameplay, hides HUD, supports mouse look, WASD, Q/E,
    /// Scroll FOV, Shift speed boost, F12 3840x2160 screenshot export, and reference PNG compare overlay.
    /// Zero per-frame allocations during active camera movement.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class PhotoModeController : MonoBehaviour
    {
        public static bool IsPhotoModeActive { get; private set; }

        [Header("Camera Movement")]
        [SerializeField] private float moveSpeed = 35f;
        [SerializeField] private float fastMultiplier = 4f;
        [SerializeField] private float lookSensitivity = 0.14f;
        [SerializeField] private float fovScrollStep = 3f;
        [SerializeField] private float minFov = 12f;
        [SerializeField] private float maxFov = 100f;

        [Header("4K Screenshot")]
        [SerializeField] private int screenshotWidth = 3840;
        [SerializeField] private int screenshotHeight = 2160;

        private UnityEngine.Camera targetCamera;
        private CinemachineBrain cinemachineBrain;
        private JetCameraController jetCameraController;
        private CameraModeController cameraModeController;
        private PlayerJetInput playerJetInput;
        private ServiceZone serviceZone;
        private GraphicsSettingsManager graphicsManager;

        // Saved state for clean restore
        private float savedTimeScale = 1f;
        private CursorLockMode savedCursorLock;
        private bool savedCursorVisible;
        private Vector3 savedCamPos;
        private Quaternion savedCamRot;
        private float savedCamFov;
        private bool savedBrainEnabled;
        private bool savedJetCamEnabled;
        private bool savedCamModeEnabled;
        private bool savedPlayerInputEnabled;

        private readonly List<Canvas> hiddenCanvases = new List<Canvas>(16);
        private readonly List<bool> hiddenCanvasStates = new List<bool>(16);

        private float yaw;
        private float pitch;
        private float currentFov = 60f;
        private bool cursorUnlockedForUi;

        // Photo Mode UI & Reference Compare
        private Canvas photoCanvas;
        private RawImage compareRawImage;
        private RectTransform compareRect;
        private RectTransform splitDividerRect;
        private GameObject barRoot;
        private TMP_Text barStatusText;
        private TMP_Text toastText;
        private float toastTimer;

        private readonly List<Texture2D> refTextures = new List<Texture2D>(8);
        private readonly List<string> refNames = new List<string>(8);
        private bool refLoaded;
        private int refIndex;
        private PhotoCompareMode compareMode = PhotoCompareMode.Off;
        private float compareAmount = 0.5f;
        private bool uiHiddenByUser;

        private void Awake()
        {
            IsPhotoModeActive = false;
        }

        private void OnDestroy()
        {
            if (IsPhotoModeActive)
            {
                ExitPhotoMode();
            }
            for (int i = 0; i < refTextures.Count; i++)
            {
                if (refTextures[i] != null) Destroy(refTextures[i]);
            }
            refTextures.Clear();
        }

        private void Update()
        {
            if (Keyboard.current == null) return;

            if (toastTimer > 0f)
            {
                toastTimer -= Time.unscaledDeltaTime;
                if (toastTimer <= 0f && toastText != null)
                {
                    toastText.gameObject.SetActive(false);
                }
            }

            if (Keyboard.current.pKey.wasPressedThisFrame)
            {
                if (IsPhotoModeActive)
                {
                    ExitPhotoMode();
                    return;
                }

                if (CanEnterPhotoMode())
                {
                    EnterPhotoMode();
                    return;
                }
            }

            if (!IsPhotoModeActive) return;

            float dt = Time.unscaledDeltaTime;

            if (Keyboard.current.tabKey.wasPressedThisFrame)
            {
                cursorUnlockedForUi = !cursorUnlockedForUi;
                Cursor.lockState = cursorUnlockedForUi ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = cursorUnlockedForUi;
            }

            if (Keyboard.current.hKey.wasPressedThisFrame)
            {
                uiHiddenByUser = !uiHiddenByUser;
                if (barRoot != null) barRoot.SetActive(!uiHiddenByUser);
            }

            if (Keyboard.current.oKey.wasPressedThisFrame)
            {
                CycleReferencePhoto();
            }

            if (Keyboard.current.mKey.wasPressedThisFrame)
            {
                CycleCompareMode();
            }

            if (Keyboard.current.leftBracketKey.isPressed)
            {
                compareAmount = Mathf.Clamp(compareAmount - 0.6f * dt, 0.05f, 0.95f);
                ApplyCompareOverlay();
            }
            if (Keyboard.current.rightBracketKey.isPressed)
            {
                compareAmount = Mathf.Clamp(compareAmount + 0.6f * dt, 0.05f, 0.95f);
                ApplyCompareOverlay();
            }

            if (Keyboard.current.f12Key.wasPressedThisFrame)
            {
                Capture4KScreenshot();
            }

            UpdateFreeCamera(dt);
        }

        private bool CanEnterPhotoMode()
        {
            if (serviceZone == null) serviceZone = FindAnyObjectByType<ServiceZone>();
            if (serviceZone != null && serviceZone.IsPlayerReadyInZone) return false;

            // Avoid opening over an already-paused menu
            if (Time.timeScale <= 0.01f) return false;
            return UnityEngine.Camera.main != null;
        }

        private void EnterPhotoMode()
        {
            targetCamera = UnityEngine.Camera.main;
            if (targetCamera == null) return;

            if (cinemachineBrain == null) cinemachineBrain = targetCamera.GetComponent<CinemachineBrain>();
            if (jetCameraController == null) jetCameraController = FindAnyObjectByType<JetCameraController>();
            if (cameraModeController == null) cameraModeController = FindAnyObjectByType<CameraModeController>();
            if (playerJetInput == null) playerJetInput = FindAnyObjectByType<PlayerJetInput>();
            if (graphicsManager == null) graphicsManager = FindAnyObjectByType<GraphicsSettingsManager>();

            savedTimeScale = Time.timeScale;
            savedCursorLock = Cursor.lockState;
            savedCursorVisible = Cursor.visible;
            savedCamPos = targetCamera.transform.position;
            savedCamRot = targetCamera.transform.rotation;
            savedCamFov = targetCamera.fieldOfView;
            savedBrainEnabled = cinemachineBrain != null && cinemachineBrain.enabled;
            savedJetCamEnabled = jetCameraController != null && jetCameraController.enabled;
            savedCamModeEnabled = cameraModeController != null && cameraModeController.enabled;
            savedPlayerInputEnabled = playerJetInput != null && playerJetInput.enabled;

            EnsurePhotoUI();
            LoadReferencePhotosIfNeeded();

            hiddenCanvases.Clear();
            hiddenCanvasStates.Clear();
            Canvas[] allCanvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
            for (int i = 0; i < allCanvases.Length; i++)
            {
                Canvas c = allCanvases[i];
                if (c == null || c == photoCanvas) continue;
                hiddenCanvases.Add(c);
                hiddenCanvasStates.Add(c.enabled);
                c.enabled = false;
            }

            if (cinemachineBrain != null) cinemachineBrain.enabled = false;
            if (jetCameraController != null) jetCameraController.enabled = false;
            if (cameraModeController != null) cameraModeController.enabled = false;
            if (playerJetInput != null) playerJetInput.enabled = false;

            Vector3 euler = savedCamRot.eulerAngles;
            yaw = euler.y;
            pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            currentFov = savedCamFov;

            Time.timeScale = 0f;
            cursorUnlockedForUi = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            IsPhotoModeActive = true;
            uiHiddenByUser = false;
            if (photoCanvas != null) photoCanvas.enabled = true;
            if (barRoot != null) barRoot.SetActive(true);
            ApplyCompareOverlay();
            RefreshBarText();
        }

        private void ExitPhotoMode()
        {
            IsPhotoModeActive = false;

            if (photoCanvas != null) photoCanvas.enabled = false;

            for (int i = 0; i < hiddenCanvases.Count; i++)
            {
                if (hiddenCanvases[i] != null)
                {
                    hiddenCanvases[i].enabled = hiddenCanvasStates[i];
                }
            }
            hiddenCanvases.Clear();
            hiddenCanvasStates.Clear();

            if (targetCamera != null)
            {
                targetCamera.transform.SetPositionAndRotation(savedCamPos, savedCamRot);
                targetCamera.fieldOfView = savedCamFov;
            }

            if (cinemachineBrain != null) cinemachineBrain.enabled = savedBrainEnabled;
            if (jetCameraController != null) jetCameraController.enabled = savedJetCamEnabled;
            if (cameraModeController != null) cameraModeController.enabled = savedCamModeEnabled;
            if (playerJetInput != null) playerJetInput.enabled = savedPlayerInputEnabled;

            Time.timeScale = savedTimeScale > 0.01f ? savedTimeScale : 1f;
            Cursor.lockState = savedCursorLock;
            Cursor.visible = savedCursorVisible;
        }

        private void UpdateFreeCamera(float dt)
        {
            if (targetCamera == null) return;

            if (!cursorUnlockedForUi && Mouse.current != null)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                yaw += delta.x * lookSensitivity;
                pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, -89f, 89f);
                targetCamera.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            if (Mouse.current != null)
            {
                float scroll = Mouse.current.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    currentFov = Mathf.Clamp(currentFov - Mathf.Sign(scroll) * fovScrollStep, minFov, maxFov);
                    targetCamera.fieldOfView = currentFov;
                }
            }

            Vector3 move = Vector3.zero;
            Transform t = targetCamera.transform;
            if (Keyboard.current.wKey.isPressed) move += t.forward;
            if (Keyboard.current.sKey.isPressed) move -= t.forward;
            if (Keyboard.current.dKey.isPressed) move += t.right;
            if (Keyboard.current.aKey.isPressed) move -= t.right;
            if (Keyboard.current.eKey.isPressed) move += Vector3.up;
            if (Keyboard.current.qKey.isPressed) move -= Vector3.up;

            if (move.sqrMagnitude > 0.0001f)
            {
                bool fast = Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
                float spd = moveSpeed * (fast ? fastMultiplier : 1f);
                t.position += move.normalized * (spd * dt);
            }
        }

        private void Capture4KScreenshot()
        {
            if (targetCamera == null) return;

            bool prevUi = photoCanvas != null && photoCanvas.enabled;
            if (photoCanvas != null) photoCanvas.enabled = false;

            RenderTexture rt = RenderTexture.GetTemporary(screenshotWidth, screenshotHeight, 24, RenderTextureFormat.ARGB32);
            RenderTexture prevTarget = targetCamera.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            targetCamera.targetTexture = rt;
            targetCamera.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(screenshotWidth, screenshotHeight, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, screenshotWidth, screenshotHeight), 0, 0);
            tex.Apply();

            targetCamera.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);

            string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Screenshots");
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);

            string tier = graphicsManager != null ? graphicsManager.CurrentLevel.ToString() : "Medium";
            string fileName = $"Shot_{DateTime.Now:yyyyMMdd_HHmmss}_{tier}.png";
            string fullPath = Path.Combine(folder, fileName);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Destroy(tex);

            if (photoCanvas != null) photoCanvas.enabled = prevUi;
            ShowToast($"Saved {screenshotWidth}x{screenshotHeight}: Screenshots/{fileName}");
            Debug.Log($"[PhotoMode] Saved 4K screenshot: {fullPath}");
        }

        private void LoadReferencePhotosIfNeeded()
        {
            if (refLoaded) return;
            refLoaded = true;

            string photosDir = Path.Combine(Application.dataPath, "_Game/UI/Photos");
            if (!Directory.Exists(photosDir)) return;

            string[] files = Directory.GetFiles(photosDir, "*.png", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                byte[] bytes = File.ReadAllBytes(files[i]);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes))
                {
                    refTextures.Add(tex);
                    refNames.Add(Path.GetFileName(files[i]));
                }
                else
                {
                    Destroy(tex);
                }
            }
        }

        private void CycleReferencePhoto()
        {
            if (refTextures.Count == 0)
            {
                ShowToast("No PNGs found in Assets/_Game/UI/Photos");
                return;
            }
            refIndex = (refIndex + 1) % refTextures.Count;
            if (compareMode == PhotoCompareMode.Off) compareMode = PhotoCompareMode.Overlay;
            ApplyCompareOverlay();
            RefreshBarText();
        }

        private void CycleCompareMode()
        {
            compareMode = (PhotoCompareMode)(((int)compareMode + 1) % 3);
            ApplyCompareOverlay();
            RefreshBarText();
        }

        private void ApplyCompareOverlay()
        {
            if (compareRawImage == null || compareRect == null) return;

            bool active = compareMode != PhotoCompareMode.Off && refTextures.Count > 0;
            compareRawImage.gameObject.SetActive(active);
            if (splitDividerRect != null) splitDividerRect.gameObject.SetActive(active && compareMode == PhotoCompareMode.Split);
            if (!active) return;

            Texture2D tex = refTextures[Mathf.Clamp(refIndex, 0, refTextures.Count - 1)];
            compareRawImage.texture = tex;

            if (compareMode == PhotoCompareMode.Overlay)
            {
                compareRect.anchorMin = Vector2.zero;
                compareRect.anchorMax = Vector2.one;
                compareRect.offsetMin = Vector2.zero;
                compareRect.offsetMax = Vector2.zero;
                compareRawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
                compareRawImage.color = new Color(1f, 1f, 1f, compareAmount);
            }
            else
            {
                compareRect.anchorMin = Vector2.zero;
                compareRect.anchorMax = new Vector2(compareAmount, 1f);
                compareRect.offsetMin = Vector2.zero;
                compareRect.offsetMax = Vector2.zero;
                compareRawImage.uvRect = new Rect(0f, 0f, compareAmount, 1f);
                compareRawImage.color = Color.white;

                if (splitDividerRect != null)
                {
                    splitDividerRect.anchorMin = new Vector2(compareAmount, 0f);
                    splitDividerRect.anchorMax = new Vector2(compareAmount, 1f);
                    splitDividerRect.anchoredPosition = Vector2.zero;
                }
            }

            RefreshBarText();
        }

        private void RefreshBarText()
        {
            if (barStatusText == null) return;
            string photoLabel = refNames.Count > 0 ? refNames[Mathf.Clamp(refIndex, 0, refNames.Count - 1)] : "None";
            barStatusText.text = $"PHOTO MODE  |  [P] Exit   [WASD/QE] Move   [Shift] Fast   [Scroll] FOV   [F12] 4K Shot   [H] Hide UI   |   [O] Ref: {photoLabel}   [M] Compare: {compareMode} ({Mathf.RoundToInt(compareAmount * 100f)}%)   [ [ / ] ] Blend";
        }

        private void ShowToast(string msg)
        {
            if (toastText == null) return;
            toastText.text = msg;
            toastText.gameObject.SetActive(true);
            toastTimer = 3.5f;
        }

        private void EnsurePhotoUI()
        {
            if (photoCanvas != null) return;

            var canvasGo = new GameObject("PhotoModeCanvas");
            canvasGo.transform.SetParent(transform, false);
            photoCanvas = canvasGo.AddComponent<Canvas>();
            photoCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            photoCanvas.sortingOrder = 200;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Reference compare RawImage
            var cmpGo = new GameObject("ReferenceCompareImage");
            cmpGo.transform.SetParent(canvasGo.transform, false);
            compareRect = cmpGo.AddComponent<RectTransform>();
            compareRect.anchorMin = Vector2.zero;
            compareRect.anchorMax = Vector2.one;
            compareRect.offsetMin = Vector2.zero;
            compareRect.offsetMax = Vector2.zero;
            compareRawImage = cmpGo.AddComponent<RawImage>();
            compareRawImage.raycastTarget = false;
            cmpGo.SetActive(false);

            // Split divider line
            var divGo = new GameObject("SplitDivider");
            divGo.transform.SetParent(canvasGo.transform, false);
            splitDividerRect = divGo.AddComponent<RectTransform>();
            splitDividerRect.sizeDelta = new Vector2(3f, 0f);
            var divImg = divGo.AddComponent<Image>();
            divImg.color = new Color(1f, 1f, 1f, 0.85f);
            divImg.raycastTarget = false;
            divGo.SetActive(false);

            // Bottom help bar
            barRoot = new GameObject("PhotoModeBar");
            barRoot.transform.SetParent(canvasGo.transform, false);
            var barRt = barRoot.AddComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0f, 0f);
            barRt.anchorMax = new Vector2(1f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.sizeDelta = new Vector2(0f, 44f);
            var barBg = barRoot.AddComponent<Image>();
            barBg.color = new Color(0.03f, 0.05f, 0.08f, 0.78f);
            barBg.raycastTarget = false;

            var txtGo = new GameObject("PhotoModeBarText");
            txtGo.transform.SetParent(barRoot.transform, false);
            var txtRt = txtGo.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(16f, 0f);
            txtRt.offsetMax = new Vector2(-16f, 0f);
            barStatusText = txtGo.AddComponent<TextMeshProUGUI>();
            barStatusText.fontSize = 18f;
            barStatusText.alignment = TextAlignmentOptions.Center;
            barStatusText.color = new Color(0.92f, 0.96f, 1f, 0.96f);
            barStatusText.raycastTarget = false;

            // Toast notification
            var toastGo = new GameObject("PhotoModeToast");
            toastGo.transform.SetParent(canvasGo.transform, false);
            var toastRt = toastGo.AddComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 1f);
            toastRt.anchorMax = new Vector2(0.5f, 1f);
            toastRt.pivot = new Vector2(0.5f, 1f);
            toastRt.anchoredPosition = new Vector2(0f, -24f);
            toastRt.sizeDelta = new Vector2(900f, 40f);
            toastText = toastGo.AddComponent<TextMeshProUGUI>();
            toastText.fontSize = 22f;
            toastText.fontStyle = FontStyles.Bold;
            toastText.alignment = TextAlignmentOptions.Center;
            toastText.color = new Color(0.45f, 0.95f, 0.55f, 1f);
            toastText.raycastTarget = false;
            toastGo.SetActive(false);

            photoCanvas.enabled = false;
        }
    }
}
