using JetCombat.Flight;
using JetCombat.Missions;
using UnityEngine;

namespace JetCombat.UI
{
    /// <summary>
    /// Single source of truth for menu title, mode/map/jet lists, UI sound hooks, and Donate QR Sprite.
    /// </summary>
    [CreateAssetMenu(fileName = "MenuConfigData", menuName = "Jet Combat/Menu Config Data")]
    public class MenuConfigData : ScriptableObject
    {
        [Header("Title")]
        public string gameTitle = "MACH ZERO";

        [Header("Home Background (2D Photo + Pre-blurred)")]
        public Sprite homeBackground;
        public Sprite homeBlurredBackground;

        [Header("Mode Card Previews (1920x1080)")]
        public Sprite freeFlyPreview;
        public Sprite destroyMissionPreview;
        public Sprite timeTrialsPreview;

        [Header("Map, Mission & Jet Catalogs")]
        public MapData[] maps;
        public MissionData[] missions;
        public JetData[] jets;

        [Header("UI Audio Hooks")]
        public AudioClip hoverClip;
        public AudioClip clickClip;
        [Range(0f, 1f)] public float uiAudioVolume = 0.65f;

        [Header("Donate Screen (Part F)")]
        public Sprite donateQrSprite;
        [TextArea(2, 5)]
        public string donateThankYouText = "Thank you for supporting development!";
    }
}
