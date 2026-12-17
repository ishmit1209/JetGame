using System;
using UnityEngine;

namespace JetCombat.Missions
{
    [Serializable]
    public struct TimeTrialGateNode
    {
        public Vector3 position;
        public Vector3 forward;
        [Min(10f)] public float radius;
    }

    /// <summary>
    /// Reusable ScriptableObject defining a Time Trial course (gates, spacing, time limit, best-time key).
    /// Designed for both runtime loading and the future Time Trial course editor.
    /// </summary>
    [CreateAssetMenu(fileName = "TimeTrialCourseData", menuName = "Jet Combat/Time Trial Course Data")]
    public class TimeTrialCourseData : ScriptableObject
    {
        public string courseName = "Airbase Circuit";
        [Min(10f)] public float timeLimitSeconds = 180f;
        [Min(10f)] public float defaultGateRadius = 42f;
        public TimeTrialGateNode[] gates = Array.Empty<TimeTrialGateNode>();

        public string BestTimePrefKey => $"MachZero_TT_Best_{courseName}";
    }
}
