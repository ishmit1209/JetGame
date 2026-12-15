using System;
using UnityEngine;

namespace JetCombat.World
{
    public enum TimeOfDayMode
    {
        Day = 0,
        Sunset = 1
    }

    [Serializable]
    public struct TimeOfDayPreset
    {
        [Header("Sun Directional Light")]
        public Vector3 sunEulerAngles;
        public Color sunColor;
        [Min(0f)] public float sunIntensity;

        [Header("Procedural Skybox")]
        [Range(0.2f, 3f)] public float atmosphereThickness;
        public Color skyTint;
        public Color groundColor;
        [Range(0.2f, 2.5f)] public float skyExposure;
        [Range(0.01f, 0.2f)] public float sunSize;
        [Range(1f, 10f)] public float sunSizeConvergence;

        [Header("Ambient & Distance Haze Fog")]
        public Color ambientSkyColor;
        public Color ambientEquatorColor;
        public Color ambientGroundColor;
        public Color fogColor;
        [Min(100f)] public float fogStartDistance;
        [Min(500f)] public float fogEndDistance;
    }

    /// <summary>
    /// ScriptableObject holding Day (default) and Sunset sky, sun, ambient, and fog presets.
    /// </summary>
    [CreateAssetMenu(fileName = "TimeOfDaySettingsData", menuName = "Jet Combat/Time Of Day Settings")]
    public class TimeOfDaySettingsData : ScriptableObject
    {
        public TimeOfDayMode defaultMode = TimeOfDayMode.Day;

        [Header("Shadows")]
        [Min(100f)] public float shadowDistance = 800f;
        [Range(1, 4)] public int shadowCascades = 2;

        [Header("Day Preset")]
        public TimeOfDayPreset day = new TimeOfDayPreset
        {
            sunEulerAngles = new Vector3(44f, 325f, 0f),
            sunColor = new Color(1f, 0.965f, 0.90f, 1f),
            sunIntensity = 1.65f,
            atmosphereThickness = 0.95f,
            skyTint = new Color(0.50f, 0.68f, 0.92f, 1f),
            groundColor = new Color(0.32f, 0.35f, 0.38f, 1f),
            skyExposure = 1.15f,
            sunSize = 0.035f,
            sunSizeConvergence = 6.5f,
            ambientSkyColor = new Color(0.58f, 0.72f, 0.92f, 1f),
            ambientEquatorColor = new Color(0.55f, 0.64f, 0.76f, 1f),
            ambientGroundColor = new Color(0.24f, 0.25f, 0.24f, 1f),
            fogColor = new Color(0.64f, 0.77f, 0.92f, 1f),
            fogStartDistance = 1500f,
            fogEndDistance = 8000f
        };

        [Header("Sunset Preset")]
        public TimeOfDayPreset sunset = new TimeOfDayPreset
        {
            sunEulerAngles = new Vector3(9f, 295f, 0f),
            sunColor = new Color(1f, 0.62f, 0.32f, 1f),
            sunIntensity = 1.35f,
            atmosphereThickness = 1.45f,
            skyTint = new Color(0.86f, 0.56f, 0.42f, 1f),
            groundColor = new Color(0.24f, 0.20f, 0.18f, 1f),
            skyExposure = 1.05f,
            sunSize = 0.055f,
            sunSizeConvergence = 4.5f,
            ambientSkyColor = new Color(0.52f, 0.44f, 0.56f, 1f),
            ambientEquatorColor = new Color(0.72f, 0.48f, 0.36f, 1f),
            ambientGroundColor = new Color(0.18f, 0.15f, 0.14f, 1f),
            fogColor = new Color(0.76f, 0.56f, 0.46f, 1f),
            fogStartDistance = 1200f,
            fogEndDistance = 7000f
        };

        public TimeOfDayPreset GetPreset(TimeOfDayMode mode)
        {
            return mode == TimeOfDayMode.Sunset ? sunset : day;
        }
    }
}
