using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>The original's <c>gc_ai_unit_*</c> roles (dmscript.global): what a nation's unit or building does for the AI.</summary>
    public static class AiRole
    {
        public const int None = 0, Peasant = 1, Boat = 2, Center = 3, Mill = 4, Barracks17 = 5, Barracks18 = 6, Store = 7, Academy = 8, Stable = 9,
            DipCenter = 10, ArtDepot = 11, Market = 12, Tower = 13, Smith = 14, Temple = 15, Port = 16, House = 17,
            MineGold = 18, MineIron = 19, MineCoal = 20;
    }

    /// <summary>One nation as the AI sees it: which unit type plays each role (<c>aiunit</c>, from the country's members and their airole) and what each building needs (<c>accesscontrol</c>).</summary>
    public sealed class AiNation
    {
        private readonly Dictionary<int, UnitType> _byRole = new Dictionary<int, UnitType>();
        private readonly Dictionary<string, string[]> _requires = new Dictionary<string, string[]>();

        public UnitType? Role(int role) => _byRole.TryGetValue(role, out var t) ? t : null;

        /// <summary>Sids of the buildings that must stand before <paramref name="sid"/> may be built or used (accesscontrol).</summary>
        public string[] Requires(string sid) => _requires.TryGetValue(sid, out var r) ? r : Array.Empty<string>();

        public static AiNation FromScript(IDictionary<string, object?> country, Func<string, UnitType?> typeOf)
        {
            var nation = new AiNation();
            var members = country.TryGetValue("members", out var m) && m is IList ml ? ml : new List<object?>();
            var roles = country.TryGetValue("membersairole", out var r) && r is IList rl ? rl : new List<object?>();
            for (var i = 0; i < Math.Min(members.Count, roles.Count); i++)
            {
                var role = Convert.ToInt32(roles[i] ?? 0);
                if (role == AiRole.None || !(members[i] is string sid)) continue;
                var type = typeOf(sid);
                if (type != null && !nation._byRole.ContainsKey(role)) nation._byRole[role] = type;
            }
            if (country.TryGetValue("accesscontrol", out var ac) && ac is IList al)
                foreach (var o in al)
                    if (o is IDictionary<string, object?> a && a.TryGetValue("id", out var id) && id is string sid && a.TryGetValue("req", out var req) && req is IList rq)
                        nation._requires[sid] = rq.Cast<object?>().OfType<string>().Where(s => s.Length > 0).ToArray();
            return nation;
        }
    }
}
