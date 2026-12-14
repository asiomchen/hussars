using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>
    /// The land economy of the original AI, ported from <c>progresseconomicai.inc</c> (data/scripts/units/global.inc) and run once a second
    /// per player like <c>ProgressAI</c>. Done: the peasant job split (<c>_ai_GainResourcesByPeasants</c> with the wood-era shares of
    /// <c>_ai_ResourcesDistributionScript</c>), food from the fields round the mill (<c>_ai_SendFreePeasantsToGainFood</c>), and the
    /// build order of <c>_ai_BuildHouses</c> as a list of "have N of this role" ideas (<c>_ai_TryUnit</c>) that <c>_ai_ProcessIdeas</c>
    /// works through from the last to the first, at most 12 foundations at a time. Not yet: mines, trade, upgrades, military
    /// production, towers, ports and the other nations' shares and special cases.
    /// </summary>
    // shortcut: foundations go on a golden-angle spiral round the start (the original searches random spots near the centre by topology zone); crews are the nearest idle or wood/stone peasants, 4 per site; no storehouse placement near resources
    public sealed class EconomyAi
    {
        private const int MaxConstructionSites = 12;   // gc_ai_max_construction_sites
        private const int CrewSize = 4;

        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly AiNation _nation;
        private readonly UnitType _peasant;
        private readonly Dictionary<string, int> _roleOfSid = new Dictionary<string, int>();
        private readonly List<(int Role, int Count)> _ideas = new List<(int, int)>();
        private readonly List<Unit> _sites = new List<Unit>();
        private readonly Dictionary<int, int> _count = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _inProgress = new Dictionary<int, int>();
        private int _next;
        private bool _woodEra;

        public int Player => _player;

        public EconomyAi(World world, int player, (float X, float Z) start, AiNation nation)
        {
            _world = world; _player = player; _start = start; _nation = nation;
            _peasant = nation.Role(AiRole.Peasant) ?? throw new ArgumentException("the nation has no peasant role");
            for (var role = 1; role <= 54; role++)
            {
                var t = nation.Role(role);
                if (t != null) _roleOfSid[t.Sid] = role;
            }
        }

        /// <summary>The wood-era share of food (percent of all peasants), from the peasant count; the original's table for the nations other than Russia and Poland.</summary>
        public static int FoodShare(int peasants) => peasants < 30 ? 12 : peasants < 45 ? 21 : peasants < 85 ? 27 : peasants < 120 ? 36 : 45;

        public void Think()
        {
            var pl = _world.Player(_player);
            Enumerate();
            _ideas.Clear();
            BuildHouses(pl);
            ProcessIdeas();
            CrewSites();
            foreach (var centre in _world.Units.Where(u => u.Player == _player && !u.Dead && u.Built && u.Type.Sid == _nation.Role(AiRole.Center)?.Sid))
                if (!centre.Training && pl.FarmUsed < Math.Min(pl.Farm, 400)) _world.Train(centre, _peasant);
            GainResources(pl);
        }

        // ---- _ai_EnumUnits: units per role, foundations included ----

        private void Enumerate()
        {
            _count.Clear(); _inProgress.Clear();
            _sites.RemoveAll(s => s.Dead || s.Built);
            foreach (var u in _world.Units)
            {
                if (u.Player != _player || u.Dead || !_roleOfSid.TryGetValue(u.Type.Sid, out var role)) continue;
                _count[role] = Count(role) + 1;
            }
            foreach (var s in _sites)
                if (_roleOfSid.TryGetValue(s.Type.Sid, out var role)) _inProgress[role] = _inProgress.GetValueOrDefault(role) + 1;
        }

        private int Count(int role) => _count.GetValueOrDefault(role);

        // ---- _ai_TryUnit ----

        /// <summary>An idea to build up to <paramref name="count"/> of a role: it needs the role to exist, the price in hand and the required buildings standing.</summary>
        private void Try(int role, int count)
        {
            var type = _nation.Role(role);
            if (type == null || count == 0 || !type.IsBuilding) return;
            if (!_world.Player(_player).CanPay(_world.Cost(type, _player))) return;
            foreach (var req in _nation.Requires(type.Sid))
                if (_world.BuiltCount(_player, req) <= 0) return;
            var busy = _inProgress.GetValueOrDefault(role);
            var open = role == AiRole.House ? busy < 3 : Count(role) + busy < count;
            if (open) _ideas.Add((role, count));
        }

        private int TimeFromStart => (int)(_world.Time / 60);   // _ai_GetTimeFromStart, in minutes

        // ---- _ai_BuildHouses (wood era, land map, the AI's own settings) ----

        private void BuildHouses(PlayerState pl)
        {
            var centres = Count(AiRole.Center);
            if (Count(AiRole.Mill) > 0) _woodEra = true;
            if (!_woodEra)
            {
                if (Count(AiRole.Mill) == 0) Try(AiRole.Mill, 1);
                Try(AiRole.Center, centres == 0 ? 1 : 2);
                return;
            }
            Try(AiRole.Mill, 1);
            Try(AiRole.Center, centres == 0 ? 1 : 2);
            Try(AiRole.Market, 1);
            Try(AiRole.Mill, 1);
            Try(AiRole.Smith, 1);
            if (centres >= 3) Try(AiRole.Barracks17, 3);
            else if (centres >= 2) Try(AiRole.Barracks17, 2);
            else if (!pl.CanPay(_world.Cost(_nation.Role(AiRole.Center)!, _player))) Try(AiRole.Barracks17, 2);
            else Try(AiRole.Barracks17, 1);
            if (centres >= 2) Try(AiRole.Center, 5);
            if (centres >= 2) Try(AiRole.Barracks17, 8);   // _ai_BuildBarracks17 holds for the European nations
            if (Count(AiRole.Barracks18) >= 5) { Try(AiRole.Barracks17, 3); Try(AiRole.Center, 6); }
            if (Count(AiRole.Barracks17) >= 2 && centres >= 2) Try(AiRole.Academy, 1);
            if (Count(AiRole.Barracks17) >= 2 && centres >= 2 && Count(AiRole.Academy) > 0)
            {
                Try(AiRole.DipCenter, 1);
                var dip = _nation.Role(AiRole.DipCenter);
                if (Count(AiRole.DipCenter) > 0 || dip == null)
                {
                    Try(AiRole.Stable, 1);
                    Try(AiRole.Stable, 4);
                    Try(AiRole.ArtDepot, 2);
                    Try(AiRole.Temple, 1);
                }
            }
            var onWoodStone = Peasants().Count(u => u.GatheringType == PlayerState.Wood || u.GatheringType == PlayerState.Stone);
            var wantStores = Math.Min(25, onWoodStone / 25);
            if (wantStores > 0) { if (Count(AiRole.Store) < wantStores && _inProgress.GetValueOrDefault(AiRole.Store) == 0) Try(AiRole.Store, Count(AiRole.Store) + 1); }
            else Try(AiRole.Store, 1);
            if (TimeFromStart > 3 && centres > 0 && pl.Farm - pl.FarmUsed < 20) Try(AiRole.House, 400);
            if (Count(AiRole.ArtDepot) > 0) Try(AiRole.Mill, 2);
            if (pl.Famine) { Try(AiRole.Market, 1); Try(AiRole.Store, 1); }
            var iron = pl.Res[PlayerState.Iron];
            var depots = Count(AiRole.ArtDepot);
            if (iron < 200000 && depots >= 7) Try(AiRole.ArtDepot, 8);
            else if (iron < 150000 && depots >= 6) Try(AiRole.ArtDepot, 7);
            else if (iron < 100000 && depots >= 5) Try(AiRole.ArtDepot, 6);
            else if (iron < 50000 && depots >= 4) Try(AiRole.ArtDepot, 5);
            else if (iron < 20000) Try(AiRole.ArtDepot, 4);
            else if (iron < 9000) Try(AiRole.ArtDepot, 3);
        }

        // ---- _ai_ProcessIdeas: from the last idea to the first, one new foundation per idea while a construction site is free ----

        private void ProcessIdeas()
        {
            for (var i = _ideas.Count - 1; i >= 0; i--)
            {
                if (_sites.Count >= MaxConstructionSites) break;
                var (role, count) = _ideas[i];
                var type = _nation.Role(role)!;
                // an idea can be a duplicate of one taken this second: ask again with the counts so far
                var busy = _inProgress.GetValueOrDefault(role);
                if (role == AiRole.House ? busy >= 3 : Count(role) + busy >= count) continue;
                var site = Place(type, role == AiRole.Center ? 0 : 1 + _next++ % 24);
                if (site != null) _inProgress[role] = busy + 1;
            }
        }

        private Unit? Place(UnitType type, int slot)
        {
            for (var k = slot; k < slot + 24; k++)
            {
                var angle = k * 2.4;
                var r = k == 0 ? 0 : 6 + 2 * Math.Sqrt(k);
                float x = _start.X + (float)(r * Math.Cos(angle)), z = _start.Z + (float)(r * Math.Sin(angle));
                if (_world.Grid != null && _world.Grid.Blocked(x, z)) continue;
                if (_world.Units.Any(b => b.Type.IsBuilding && !b.Dead && Math.Abs(b.X - x) < 4 && Math.Abs(b.Z - z) < 4)) continue;
                var site = _world.Found(type, _player, x, z);
                if (site != null) _sites.Add(site);
                return site;
            }
            return null;
        }

        // ---- _ai_CallPeasantsToBuildProject ----

        private void CrewSites()
        {
            var peasants = Peasants();
            foreach (var site in _sites)
            {
                var crew = peasants.Count(u => u.BuildSite == site);
                if (crew >= CrewSize) continue;
                var pool = peasants.Where(u => u.BuildSite == null && (u.Idle || u.GatheringType == PlayerState.Wood || u.GatheringType == PlayerState.Stone))
                    .OrderBy(u => (u.Idle ? 0 : 1000) + Dist(u.X, u.Z, site.X, site.Z));
                foreach (var u in pool.Take(CrewSize - crew)) _world.Build(u, site);
            }
        }

        // ---- _ai_GainResourcesByPeasants ----

        private List<Unit> Peasants() => _world.Units.Where(u => u.Player == _player && !u.Dead && u.Type.Sid == _peasant.Sid).ToList();

        private void GainResources(PlayerState pl)
        {
            var peasants = Peasants();
            int onFood = 0, onWood = 0, onStone = 0;
            foreach (var u in peasants)
            {
                if (u.GatheringType == PlayerState.Food) onFood++;
                else if (u.GatheringType == PlayerState.Wood) onWood++;
                else if (u.GatheringType == PlayerState.Stone) onStone++;
            }
            var free = peasants.Where(u => u.Idle).ToList();
            var requiredFood = FoodShare(peasants.Count) * peasants.Count / 100 + pl.FarmUsed / 350 * 5;
            var mill = _world.Units.FirstOrDefault(u => u.Player == _player && !u.Dead && u.Built && u.Type.Usage == 1);
            if (mill != null && (onFood < requiredFood || pl.Famine))
            {
                var fields = _world.Resources.Where(r => r.IsField && r.Ripe && Dist(r.X, r.Z, mill.X, mill.Z) < 30).ToList();
                if (fields.Count > 0)
                {
                    var want = Math.Max(requiredFood - onFood, pl.Famine ? 1 : 0);
                    foreach (var u in free.Take(want)) _world.Gather(u, fields[(u.Id + onFood) % fields.Count]);
                    var sent = Math.Min(want, free.Count);
                    free = free.Skip(sent).ToList();
                    onFood += sent;
                    // critical: when still short of food, move wood and stone peasants over, keeping 4 on wood and stone
                    if (onFood < requiredFood || pl.Famine)
                    {
                        var movable = peasants.Where(u => u.GatheringType != 0 && u.GatheringType != PlayerState.Food).ToList();
                        var move = Math.Min(Math.Max(requiredFood - onFood, 0), Math.Max(movable.Count - 4, 0));
                        foreach (var u in movable.Take(move)) _world.Gather(u, fields[(u.Id + onFood) % fields.Count]);
                    }
                }
            }
            if (free.Count == 0) return;
            const int woodShare = 60, stoneShare = 40;   // the wood era's balance for the nations that are not Ukraine, Russia, Algeria or Turkey
            var total = onWood + onStone + free.Count;
            var newWood = total * woodShare / 100;
            var newStone = total * stoneShare / 100;
            if (newWood > onWood) Send(free, Math.Min(newWood - onWood, 10), PlayerState.Wood);
            if (newStone > onStone) Send(free, Math.Min(newStone - onStone, 10), PlayerState.Stone);
            if (free.Count > 0) Send(free, Math.Min(free.Count, 2), PlayerState.Wood);
        }

        private void Send(List<Unit> free, int count, int type)
        {
            var node = Nearest(type);
            if (node == null) return;
            foreach (var u in free.Take(count)) _world.Gather(u, node);
            free.RemoveRange(0, Math.Min(count, free.Count));
        }

        private static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        private ResourceNode? Nearest(int type)
        {
            ResourceNode? best = null;
            var bestD = float.MaxValue;
            foreach (var r in _world.Resources)
            {
                if (r.Gone || r.Type != type || r.IsField) continue;
                float dx = r.X - _start.X, dz = r.Z - _start.Z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }
    }
}
