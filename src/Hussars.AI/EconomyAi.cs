using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>
    /// The land economy of the original AI, ported from <c>progresseconomicai.inc</c> (data/scripts/units/global.inc), run once a second
    /// per player like <c>ProgressAI</c>. Done so far: the peasant job split (<c>_ai_GainResourcesByPeasants</c> with the
    /// <c>_ai_ResourcesDistributionScript</c> shares of the wood era), food from the fields round the mill
    /// (<c>_ai_SendFreePeasantsToGainFood</c>), the opening (centre, then mill, houses on demand) and peasant production.
    /// Not yet: mines, markets and trade, upgrades, military production, towers, ports, the other nations' shares.
    /// </summary>
    // shortcut: the build order is the starter order (centre, mill, houses when 4 living places are left), not the full idea scoring of _ai_BuildHouses / _ai_ProcessIdeas
    public sealed class EconomyAi
    {
        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly UnitType _peasant, _centre, _house, _mill;
        private Unit? _hall, _millSite;
        private readonly List<Unit> _sites = new List<Unit>();
        private int _next;

        public int Player => _player;

        public EconomyAi(World world, int player, (float X, float Z) start, UnitType peasant, UnitType centre, UnitType house, UnitType mill)
        {
            _world = world; _player = player; _start = start; _peasant = peasant; _centre = centre; _house = house; _mill = mill;
        }

        /// <summary>The wood-era share of food (percent of all peasants), from the peasant count; the original's table for the nations other than Russia and Poland.</summary>
        public static int FoodShare(int peasants) => peasants < 30 ? 12 : peasants < 45 ? 21 : peasants < 85 ? 27 : peasants < 120 ? 36 : 45;

        public void Think()
        {
            var pl = _world.Player(_player);
            _sites.RemoveAll(s => s.Dead || s.Built);
            Construct(pl);
            if (_hall != null && _hall.Built && !_hall.Training && pl.FarmUsed < Math.Min(pl.Farm, 400)) _world.Train(_hall, _peasant);
            GainResources(pl);
        }

        private void Construct(PlayerState pl)
        {
            if (_hall == null || _hall.Dead) _hall = Place(_centre, 0);
            else if (_hall.Built && (_millSite == null || _millSite.Dead)) _millSite = Place(_mill, 1 + _next++ % 24);
            else if (_hall.Built && pl.Farm - pl.FarmUsed < 4 && _sites.Count == 0) Place(_house, 1 + _next++ % 24);
        }

        /// <summary>_ai_GainResourcesByPeasants: food first (fields), then wood and stone by their shares of the free peasants.</summary>
        private void GainResources(PlayerState pl)
        {
            var peasants = _world.Units.Where(u => u.Player == _player && !u.Dead && u.Type.Sid == _peasant.Sid).ToList();
            int onFood = 0, onWood = 0, onStone = 0;
            foreach (var u in peasants)
                if (u.GatheringType != 0)
                {
                    if (u.GatheringType == PlayerState.Food) onFood++;
                    else if (u.GatheringType == PlayerState.Wood) onWood++;
                    else if (u.GatheringType == PlayerState.Stone) onStone++;
                }
            var free = peasants.Where(u => u.Idle).ToList();
            var site = _sites.FirstOrDefault();   // idle peasants first finish the foundations (up to 6 on one)
            if (site != null) { foreach (var u in free.Take(6)) _world.Build(u, site); free = free.Skip(6).ToList(); }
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
            if (newWood > onWood) { Send(free, Math.Min(newWood - onWood, 10), PlayerState.Wood); }
            if (newStone > onStone) { Send(free, Math.Min(newStone - onStone, 10), PlayerState.Stone); }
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

        private Unit? Place(UnitType type, int slot)
        {
            for (var k = slot; k < slot + 24; k++)
            {
                var angle = k * 2.4;
                var r = k == 0 ? 0 : 6 + 2 * Math.Sqrt(k);
                float x = _start.X + (float)(r * Math.Cos(angle)), z = _start.Z + (float)(r * Math.Sin(angle));
                if (_world.Grid != null && _world.Grid.Blocked(x, z)) continue;
                if (_world.Units.Any(b => b.Type.IsBuilding && !b.Dead && Math.Abs(b.X - x) < 4 && Math.Abs(b.Z - z) < 4)) continue;
                var b = _world.Found(type, _player, x, z);
                if (b != null) _sites.Add(b);
                return b;
            }
            return null;
        }
    }
}
