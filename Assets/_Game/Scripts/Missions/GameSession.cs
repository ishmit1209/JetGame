using JetCombat.Flight;
using UnityEngine;

namespace JetCombat.Missions
{
    public enum MenuReturnSection
    {
        Home = 0,
        SinglePlayer = 1,
        Multiplayer = 2
    }

    public enum SinglePlayerModeType
    {
        FreeFly = 0,
        DestroyMission = 1,
        TimeTrials = 2
    }

    /// <summary>
    /// Persistent session selection passed from MenuShowcase into gameplay scenes
    /// and back to Pause -> Main Menu. Zero allocations.
    /// </summary>
    public static class GameSession
    {
        public static bool HasLaunchSelection;
        public static SinglePlayerModeType SelectedMode = SinglePlayerModeType.FreeFly;
        public static MapData SelectedMap;
        public static MissionData SelectedMission;
        public static MissionDifficulty SelectedDifficulty = MissionDifficulty.Normal;
        public static JetData SelectedJet;
        public static bool IsMultiplayer;
        public static MenuReturnSection PendingMenuSection = MenuReturnSection.Home;
        public static bool IsReplacementJetSelect;
        public static System.Action<JetData> OnReplacementJetConfirmed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlayStart() => ResetAll();

        public static void SetSinglePlayerLaunch(SinglePlayerModeType mode, MapData map, JetData jet, MissionData mission = null, MissionDifficulty difficulty = MissionDifficulty.Normal)
        {
            HasLaunchSelection = true;
            IsMultiplayer = false;
            SelectedMode = mode;
            SelectedMap = map;
            SelectedMission = mission;
            SelectedDifficulty = difficulty;
            SelectedJet = jet;
            PendingMenuSection = MenuReturnSection.SinglePlayer;
        }

        public static void ClearLaunchSelection()
        {
            HasLaunchSelection = false;
        }

        public static void ResetAll()
        {
            HasLaunchSelection = false;
            IsMultiplayer = false;
            SelectedMode = SinglePlayerModeType.FreeFly;
            SelectedMap = null;
            SelectedMission = null;
            SelectedDifficulty = MissionDifficulty.Normal;
            SelectedJet = null;
            PendingMenuSection = MenuReturnSection.Home;
        }
    }
}
