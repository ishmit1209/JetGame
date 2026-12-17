using JetCombat.Enemies;
using JetCombat.Flight;
using UnityEngine;

namespace JetCombat.Weapons
{
    public enum TeamId
    {
        Player = 0,
        Enemy = 1,
        Neutral = 2
    }

    /// <summary>
    /// Lightweight team/IFF component for aircraft, ground vehicles, and targets.
    /// Zero per-frame allocations.
    /// </summary>
    public class UnitTeam : MonoBehaviour
    {
        [SerializeField] private TeamId team = TeamId.Enemy;

        public TeamId Team => team;

        public void SetTeam(TeamId newTeam) => team = newTeam;

        public static TeamId GetTeam(Component comp)
        {
            if (comp == null) return TeamId.Neutral;

            UnitTeam ut = comp.GetComponentInParent<UnitTeam>();
            if (ut != null) return ut.team;

            if (comp.GetComponentInParent<AiJetPilot>() != null ||
                comp.GetComponentInParent<GroundEnemyVehicle>() != null ||
                comp.GetComponentInParent<GroundTarget>() != null ||
                comp.GetComponentInParent<TargetDrone>() != null)
            {
                return TeamId.Enemy;
            }

            if (comp.GetComponentInParent<FlightController>() != null)
            {
                return TeamId.Player;
            }

            return TeamId.Neutral;
        }

        public static bool AreHostile(Component a, Component b)
        {
            if (a == null || b == null) return false;
            TeamId ta = GetTeam(a);
            TeamId tb = GetTeam(b);
            if (ta == TeamId.Neutral || tb == TeamId.Neutral) return false;
            return ta != tb;
        }
    }
}
