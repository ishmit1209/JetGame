using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Shared hover/selection feedback for every menu button:
    /// smooth scale to 1.06 (0.12 s unscaled), outline/color highlight, subtle label slide, and hover/click SFX.
    /// Works identically for mouse, keyboard arrows, and joystick navigation.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MenuButtonFeedback : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler,
        ISelectHandler, IDeselectHandler,
        IPointerClickHandler, ISubmitHandler
    {
        public static AudioSource SharedAudioSource;
        public static AudioClip SharedHoverClip;
        public static AudioClip SharedClickClip;
        public static float SharedVolume = 0.65f;

        private const float TargetScale = 1.06f;
        private const float AnimDuration = 0.12f;

        private RectTransform rectTransform;
        private TMP_Text labelText;
        private Vector2 labelBasePos;
        private bool hasLabelBasePos;
        private Color labelBaseColor = Color.white;
        private Outline outline;
        private Image bgImage;
        private Color bgBaseColor;

        private bool pointerOver;
        private bool selected;
        private float animT;

        private void Awake()
        {
            rectTransform = GetComponent<RectTransform>();
            bgImage = GetComponent<Image>();
            if (bgImage != null) bgBaseColor = bgImage.color;

            outline = GetComponent<Outline>();
            if (outline == null)
            {
                outline = gameObject.AddComponent<Outline>();
                outline.effectDistance = new Vector2(2f, -2f);
            }
            outline.effectColor = new Color(0.78f, 0.16f, 0.14f, 0f);
            outline.enabled = false;

            labelText = GetComponentInChildren<TMP_Text>(true);
            if (labelText != null)
            {
                labelBasePos = labelText.rectTransform.anchoredPosition;
                labelBaseColor = labelText.color;
                hasLabelBasePos = true;
            }
        }

        private void OnDisable()
        {
            pointerOver = false;
            selected = false;
            animT = 0f;
            ApplyVisual(0f);
        }

        private void Update()
        {
            bool active = pointerOver || selected;
            float target = active ? 1f : 0f;
            if (Mathf.Approximately(animT, target)) return;

            animT = Mathf.MoveTowards(animT, target, Time.unscaledDeltaTime / AnimDuration);
            float smooth = animT * animT * (3f - 2f * animT);
            ApplyVisual(smooth);
        }

        private void ApplyVisual(float t)
        {
            float s = Mathf.Lerp(1f, TargetScale, t);
            if (rectTransform != null) rectTransform.localScale = new Vector3(s, s, 1f);

            if (outline != null)
            {
                outline.enabled = t > 0.01f;
                outline.effectColor = new Color(0.84f, 0.18f, 0.15f, t * 0.95f);
            }

            if (labelText != null)
            {
                if (hasLabelBasePos)
                {
                    labelText.rectTransform.anchoredPosition = labelBasePos + new Vector2(t * 6f, 0f);
                }
                labelText.color = Color.Lerp(labelBaseColor, Color.white, t);
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!pointerOver && !selected) PlayClip(SharedHoverClip, 0.6f);
            pointerOver = true;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            pointerOver = false;
        }

        public void OnSelect(BaseEventData eventData)
        {
            if (!pointerOver && !selected) PlayClip(SharedHoverClip, 0.6f);
            selected = true;
        }

        public void OnDeselect(BaseEventData eventData)
        {
            selected = false;
        }

        public void OnPointerClick(PointerEventData eventData) => PlayClip(SharedClickClip, 1f);
        public void OnSubmit(BaseEventData eventData) => PlayClip(SharedClickClip, 1f);

        private static void PlayClip(AudioClip clip, float scale)
        {
            if (SharedAudioSource != null && clip != null)
            {
                SharedAudioSource.PlayOneShot(clip, SharedVolume * scale);
            }
        }

        public static void AttachToAllButtons(Transform root)
        {
            if (root == null) return;
            var buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] != null && buttons[i].GetComponent<MenuButtonFeedback>() == null)
                {
                    buttons[i].gameObject.AddComponent<MenuButtonFeedback>();
                }
            }
        }
    }
}
