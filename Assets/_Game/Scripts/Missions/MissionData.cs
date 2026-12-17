using UnityEngine;

namespace JetCombat.Missions
{
    public enum MissionType
    {
        Destroy = 0,
        TimedPath = 1
    }

    /// <summary>
    /// Data-driven configuration for Destroy (AI jets + ground targets) and Timed Path (sky ring gates) missions.
    /// </summary>
    [CreateAssetMenu(fileName = "MissionData", menuName = "Jet Combat/Mission Data")]
    public class MissionData : ScriptableObject
    {
        [Header("General")]
        public MissionType missionType = MissionType.Destroy;
        public string missionTitle = "Operation Clear Skies";
        public string missionSubtitle = "Destroy all hostile air and ground targets.";

        [Header("Destroy Mission")]
        [Min(0)] public int requiredAiJets = 2;
        [Min(0)] public int requiredGroundTargets = 3;

        [Header("Timed Path Mission")]
        public TimeTrialCourseData courseData;
        [Min(10f)] public float timeLimitSeconds = 120f;
        [Min(10f)] public float gateRadius = 38f;
        public Vector3[] gatePositions = new Vector3[]
        {
            new Vector3(0f, 180f, 650f),
            new Vector3(120f, 220f, 1300f),
            new Vector3(260f, 260f, 1950f),
            new Vector3(140f, 300f, 2650f),
            new Vector3(-140f, 270f, 3300f),
            new Vector3(-260f, 230f, 3950f),
            new Vector3(-110f, 190f, 4600f),
            new Vector3(0f, 160f, 5300f)
        };
    }
}
