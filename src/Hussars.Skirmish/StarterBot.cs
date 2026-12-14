using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.Skirmish
{
    /// <summary>
    /// A stand-in player until the AI (PLAN P8): it builds a town centre at its start point, then a mill, then houses when
    /// living places run low, keeps every idle peasant on food, wood or stone (a third each) and trains peasants while it can pay.
    /// </summary>
    // shortcut: no military, no mines, no upgrades; just enough to run the economy end to end
    public sealed class StarterBot
    {
        private readonly World _world;
        private readonly int _player;
        public int Player => _player;
        private readonly (float X, float Z) _start;
        private readonly UnitType _peasant, _centre, _house, _mill;
        private Unit? _hall, _millSite;
        private readonly List<Unit> _sites = new List<Unit>();
        private int _next;

        public StarterBot(World world, int player, (float X, float Z) start, UnitType peasant, UnitType centre, UnitType house, UnitType mill)
        {
            _world = world; _player = player; _start = start; _peasant = peasant; _centre = centre; _house = house; _mill = mill;
        }

        public void Think()
        {
            var pl = _world.Player(_player);
            _sites.RemoveAll(s => s.Dead || s.Built);
            if (_hall == null || _hall.Dead) _hall = Place(_centre, 0);
            else if (_hall.Built && (_millSite == null || _millSite.Dead)) _millSite = Place(_mill, 1 + _next++ % 24);
            else if (_hall.Built && pl.Farm - pl.FarmUsed < 4 && _sites.Count == 0) Place(_house, 1 + _next++ % 24);
            if (_hall != null && _hall.Built && !_hall.Training && pl.FarmUsed < Math.Min(pl.Farm, 80)) _world.Train(_hall, _peasant);

            var i = 0;
            foreach (var u in _world.Units)
            {
                if (u.Player != _player || u.Dead || !u.Idle || u.Type.Sid != _peasant.Sid) continue;
                var site = _sites.FirstOrDefault();
                if (site != null && i++ < 6) { _world.Build(u, site); continue; }
                var want = u.Id % 3 == 0 ? PlayerState.Food : u.Id % 3 == 1 ? PlayerState.Wood : PlayerState.Stone;
                var node = Nearest(u, want) ?? Nearest(u, PlayerState.Wood);
                if (node != null) _world.Gather(u, node);
            }
        }

        /// <summary>A free spot on a ring of 8-tile steps around the start point (slot 0 is the start itself).</summary>
        private Unit? Place(UnitType type, int slot)
        {
            for (var k = slot; k < slot + 24; k++)
            {
                var angle = k * 2.4;   // golden-angle spread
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

        private ResourceNode? Nearest(Unit u, int type)
        {
            ResourceNode? best = null;
            var bestD = float.MaxValue;
            foreach (var r in _world.Resources)
            {
                if (r.Gone || r.Type != type) continue;
                float dx = r.X - _start.X, dz = r.Z - _start.Z, d = dx * dx + dz * dz;   // near home, so trips stay short
                if (d < bestD) { bestD = d; best = r; }   // trees block their own cell, so blocked is no reason to skip a node
            }
            return best;
        }
    }
}
