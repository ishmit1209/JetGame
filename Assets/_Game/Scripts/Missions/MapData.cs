using UnityEngine;

namespace JetCombat.Missions
{
    /// <summary>
    /// Data-driven map slot for the Single Player Map Select screen.
    /// </summary>
    [CreateAssetMenu(fileName = "MapData", menuName = "Jet Combat/Map Data")]
    public class MapData : ScriptableObject
    {
        public string mapName = "Alpine Valley";
        public Sprite previewSprite;
        public string sceneName = "FlightTest";
        public bool isLocked;
        public string lockedLabel = "Coming soon";
    }
}
