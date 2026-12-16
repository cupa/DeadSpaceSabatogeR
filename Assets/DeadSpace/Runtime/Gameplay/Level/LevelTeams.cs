using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Teams (DSTeamComponent{Name}): objects that share a team name form a group, and the level's
    /// "script_team" object with that name owns it. A member leaves when it has done its part (a panel is
    /// used, a locator entered, a spawn zone runs dry, a script ends); when the last one leaves, the owner's
    /// "kill" triggers fire. This is how "power all three panels to open the door" works.
    /// </summary>
    public sealed class LevelTeams
    {
        private readonly Dictionary<string, Team> _teams = new(StringComparer.OrdinalIgnoreCase);

        public int Count => _teams.Count;

        public void SetOwner(string team, LevelTriggers owner, Transform ownerObject = null)
        {
            if (string.IsNullOrEmpty(team)) return;
            var t = Get(team);
            t.Owner = owner;
            if (ownerObject != null) _byOwner[ownerObject] = t;
        }

        private readonly Dictionary<Transform, Team> _byOwner = new();

        /// <summary>
        /// Where the locator should lead for <paramref name="target"/>: a team's owner (the script_team object,
        /// placed at the origin) stands for its remaining member nearest <paramref name="from"/>
        /// (ScriptTeam::getTargetMember); anything else is itself.
        /// </summary>
        public Transform TargetFor(Transform target, Vector3 from)
        {
            if (target == null || !_byOwner.TryGetValue(target, out var team)) return target;
            Transform best = null;
            var bestDistance = float.MaxValue;
            foreach (var member in team.Members)
            {
                var at = member is Component c && c != null ? c.transform : member as Transform;
                if (at == null) continue;
                var distance = (at.position - from).sqrMagnitude;
                if (distance >= bestDistance) continue;
                best = at;
                bestDistance = distance;
            }
            return best != null ? best : target;
        }

        public void Join(string team, object member)
        {
            if (string.IsNullOrEmpty(team) || member == null) return;
            Get(team).Members.Add(member);
        }

        /// <summary>Removes a member; fires the owner's "kill" triggers when it was the last. Leaving twice is harmless.</summary>
        public void Leave(string team, object member)
        {
            if (string.IsNullOrEmpty(team) || !_teams.TryGetValue(team, out var t)) return;
            if (!t.Members.Remove(member) || t.Members.Count > 0 || t.Finished) return;
            t.Finished = true;
            t.Owner?.Fire(TriggerKind.Kill);
        }

        public int MembersLeft(string team) => _teams.TryGetValue(team, out var t) ? t.Members.Count : 0;

        private Team Get(string name)
        {
            if (!_teams.TryGetValue(name, out var team)) _teams[name] = team = new Team();
            return team;
        }

        private sealed class Team
        {
            public readonly HashSet<object> Members = new();
            public LevelTriggers Owner;
            public bool Finished;
        }
    }
}
