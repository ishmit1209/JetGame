using UnityEngine;

namespace JetCombat.Missions
{
    public enum MissionType
    {
        Destroy = 0,
        TimedPath = 1
    }

    public enum MissionDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2,
        Extreme = 3
    }

    /// <summary>
    /// Data-driven configuration for Destroy (AI jets + ground targets) and Timed Path missions.
    /// </summary>
    [CreateAssetMenu(fileName = "MissionData", menuName = "Jet Combat/Mission Data")]
    public class MissionData : ScriptableObject
    {
        [Header("General")]
        public int missionNumber = 1;
        public MissionType missionType = MissionType.Destroy;
        public string missionTitle = "Operation Clear Skies";
        [TextArea(2, 4)] public string missionSubtitle = "Destroy 60% of the enemy base and air defense network.";
        public string objectiveSummary = "Strike Enemy Base (60%)";
        public bool comingSoon = false;

        [Header("Destroy Mission")]
        [Min(0)] public int requiredAiJets = 2;
        [Min(0)] public int requiredGroundTargets = 12;
        [Range(0.2f, 1f)] public float requiredBaseKillFraction = 0.6f;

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

        public string BestScorePrefKey => $"MachZero_BestScore_M{missionNumber}_{name}";

        public static void GetDifficultySpec(
            MissionDifficulty diff,
            out int totalGroundTargets,
            out float weaponShare,
            out int enemyJets,
            out float aiSkill)
        {
            switch (diff)
            {
                case MissionDifficulty.Easy:
                    totalGroundTargets = 12;
                    weaponShare = 0.15f;
                    enemyJets = 1;
                    aiSkill = 0.25f;
                    break;
                case MissionDifficulty.Hard:
                    totalGroundTargets = 32;
                    weaponShare = 0.45f;
                    enemyJets = 3;
                    aiSkill = 0.75f;
                    break;
                case MissionDifficulty.Extreme:
                    totalGroundTargets = 45;
                    weaponShare = 0.60f;
                    enemyJets = 4;
                    aiSkill = 0.95f;
                    break;
                default: // Normal
                    totalGroundTargets = 20;
                    weaponShare = 0.30f;
                    enemyJets = 2;
                    aiSkill = 0.50f;
                    break;
            }
        }
    }
}
