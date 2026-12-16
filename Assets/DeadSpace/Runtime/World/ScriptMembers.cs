using System;
using System.Collections.Generic;

namespace DeadSpace.World
{
    /// <summary>
    /// Which level scripts an actor belongs to (DSScriptMemberComponent{Name} and
    /// DSScriptMemberListComponent{ScriptMembers[]}): the spawn zones a quarantine releases, the doors it locks.
    /// </summary>
    public static class ScriptMembers
    {
        public static List<string> Of(ActorDefinition actor)
        {
            var names = new List<string>();
            if (actor.TryGetComponentData("DSScriptMemberComponent", out var member)) Add(names, member["Name"].AsString());
            if (actor.TryGetComponentData("DSScriptMemberListComponent", out var list))
                foreach (var value in list["ScriptMembers"].AsArray())
                    Add(names, value.AsObject()["Name"].AsString());
            return names;
        }

        public static bool Contains(IReadOnlyList<string> scripts, string script)
        {
            foreach (var s in scripts)
                if (string.Equals(s, script, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void Add(List<string> names, string name)
        {
            if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
    }
}
