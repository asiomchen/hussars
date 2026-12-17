using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>
    /// Port shore rule and ship spawn geometry from the scripts: <c>_misc_GetPortResourcePoint</c> (misc.script:4506) is
    /// used by <c>_misc_CanPlaceBuilding</c> for ports (usage 19) and by <c>DoProgressOrders</c> to spawn finished ships.
    /// </summary>
    public static class Naval
    {
        /// <summary>gc_obj_usage_port (dmscript.global:326).</summary>
        public const int UsagePort = 19;
        /// <summary>Half-tile cells of open water kept around a probe point (the scripts' 3x3 collision probe with shore border tags): a 1.5-tile hull (frigate/battleship) fits.</summary>
        public const int PortWaterClearance = 3;
        public const int PortRayCount = 72, PortScanMin = 3, PortScanMax = 10, PortProbeDistance = 11;
        public const float PortDockMinDistance = 7.5f, PortDockMaxDistance = 11f;

        /// <summary>gc_obj_usage_fisher and gc_obj_usage_transport (dmscript.global:323,336).</summary>
        public const int UsageFisher = 16, UsageTransport = 29;
        /// <summary>
        /// Fishboat base values from unit.script (1855-1870): <c>fishingspeed := 50 div 4 = 12</c>, <c>fishingmax := 1000</c>.
        /// Shortcut: <c>UnitType.FromScript</c> does not import fishingmax/fishingspeed/transport, so these script base values live here
        /// and are matched by usage (or the fishboat/ferry sid) until the importer carries them on UnitType.
        /// </summary>
        public const int FishBaseSpeed = 12, FishBaseCapacity = 1000;
        public const float FishMoveRadius = 15f;   // gc_fisher_radius_move_change (unit.script:12005)
        public const int FishSpotTries = 20;        // _unit_GetRandomWaterPosition tries 20 random points
        public const float FishDropRadius = 4f;     // gc_gameplay_resourceDropRadiusSqr = 4*4 (unit.script:12027)
        /// <summary>unit.script 2033-2052: <c>transport := 80+40{c3} = 120</c>; ferry.1 single_inside adds 200.</summary>
        public const int FerryBaseCapacity = 120, FerryInsideUpgrade = 200;
        /// <summary>
        /// Load/unload reach around a transport. The ferry's last exit point is 5.5 tiles off its side (objcustom.cfg), so shore,
        /// landing and boarding are accepted within 6 tiles (exit point plus a small tolerance).
        /// </summary>
        public const float FerryShoreRange = 6f, FerryLoadRange = 6f;

        public static bool IsFisher(UnitType type) =>
            type.Water && !type.IsBuilding && (type.Usage == UsageFisher || type.Sid == "fishboat");
        public static bool IsTransport(UnitType type) =>
            type.Water && !type.IsBuilding && (type.Usage == UsageTransport || type.Sid == "ferry");
        /// <summary><c>transport + individual.addtransport</c>; the single_inside upgrade is tracked on Unit.UpgLevel.</summary>
        public static int TransportCapacity(Unit transport) =>
            IsTransport(transport.Type) ? FerryBaseCapacity + FerryInsideUpgrade * Math.Max(0, transport.UpgLevel) : 0;

        /// <summary>Ship hull clearance in half-tile cells, as <c>World.GridFor</c> builds its water grid: floor(radius / 0.5).</summary>
        public static int HullClearance(UnitType type) => (int)(type.Radius / PathGrid.CellSize);

        /// <summary>
        /// <c>_misc_GetPortResourcePoint</c> with bPrecise = True: cast 72 rays (5 degrees apart) out to 11 tiles, and for each ray whose
        /// far probe is water find the first water point from 3 to 10 tiles. Cardinal directions score 1.1 times their distance.
        /// The nearest ray wins, and the dock point is that distance along it, pushed out to at least 7.5 tiles (the script's clamp
        /// keeps the point clear of the port's footprint). Returns false when no ray finds open water within 11 tiles (a port needs a shore).
        /// shortcut: the script probes the engine's 3x3 water tag including land/water border tags; here the probe asks for
        /// <see cref="PortWaterClearance"/> cells of open water around the point, which is also enough for the largest ship hull.
        /// </summary>
        public static bool TryPortDock(PathGrid? grid, float x, float z, out float dockX, out float dockZ)
        {
            dockX = x; dockZ = z;
            if (grid == null) return false;
            var water = grid.ForWater(PortWaterClearance);
            var best = float.MaxValue;
            var bestIndex = -1;
            var bestRaw = 0f;
            for (var i = 0; i < PortRayCount; i++)
            {
                var rad = i * (2 * Math.PI / PortRayCount);   // 360 / 72 = 5 degrees
                float dx = (float)Math.Cos(rad), dz = (float)Math.Sin(rad);
                if (water.Blocked(x + dx * PortProbeDistance, z + dz * PortProbeDistance)) continue;
                for (var j = PortScanMin; j <= PortScanMax; j++)
                {
                    if (water.Blocked(x + dx * j, z + dz * j)) continue;
                    var score = (float)j;
                    var m = i % 18;   // cardinal rays: 84..96, 174..186, 264..276, 354..366 and 0..6 degrees
                    if (m <= 1 || m >= 17) score *= 1.1f;
                    if (score < best) { best = score; bestIndex = i; bestRaw = j; }
                    break;
                }
            }
            if (bestIndex < 0) return false;
            var angle = bestIndex * (2 * Math.PI / PortRayCount);
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            var distance = Math.Max(PortDockMinDistance, best);
            var px = x + cos * distance; var pz = z + sin * distance;
            if (water.Blocked(px, pz)) { px = x + cos * bestRaw; pz = z + sin * bestRaw; }   // the clamp can land ashore on a curved coast; the raw water point still fits
            dockX = px; dockZ = pz;
            return true;
        }
    }

    public sealed partial class World
    {
        /// <summary>
        /// Spawns a finished ship on a free water cell near the port's dock point (<c>_misc_GetPortResourcePoint</c>,
        /// <c>DoProgressOrders</c> completion). The cell must fit the type's hull (<see cref="PathGrid.ForWater"/>) and no living
        /// ship may be within the two hulls' radii plus 0.5 tiles. Returns null when no free water is near.
        /// </summary>
        internal bool TryPortSpawn(Unit port, UnitType type, out float x, out float z)
        {
            x = z = 0;
            if (Grid == null || !Naval.TryPortDock(Grid, port.X, port.Z, out var dockX, out var dockZ)) return false;
            var water = Grid.ForWater(Naval.HullClearance(type));
            return FindFreeWaterCell(type, water, water.CellOf(dockX, dockZ), out x, out z);
        }

        /// <summary>Spawns a finished ship at the port's dock point on free water, facing away from the port; null when none is free.</summary>
        public Unit? SpawnShipAtPort(Unit port, UnitType type)
        {
            if (port.Dead || !port.Built || Grid == null || !type.Water) return null;
            if (!TryPortSpawn(port, type, out var x, out var z)) return null;
            return Spawn(type, port.Player, x, z, (float)Math.Atan2(z - port.Z, x - port.X));
        }

        /// <summary>Spawns a finished ship on free water around a world point (HUSSARS_AUTO spawnship/enemyship); null when none is free.</summary>
        public Unit? SpawnShipNear(float nearX, float nearZ, UnitType type, int player)
        {
            if (Grid == null || !type.Water) return null;
            var water = Grid.ForWater(Naval.HullClearance(type));
            if (!FindFreeWaterCell(type, water, Grid.CellOf(nearX, nearZ), out var x, out var z)) return null;
            return Spawn(type, player, x, z, (float)Math.Atan2(z - nearZ, x - nearX));
        }

        /// <summary>Nearest open water cell to <paramref name="startCell"/> (up to 16 half-tile rings = 8 tiles) with room for the hull and no other ship.</summary>
        private bool FindFreeWaterCell(UnitType type, PathGrid water, int startCell, out float x, out float z)
        {
            x = z = 0;
            if (startCell < 0 || startCell >= water.Width * water.Height) return false;
            int gx = startCell % water.Width, gz = startCell / water.Width;
            const int maxRing = 16;
            for (var r = 0; r <= maxRing; r++)
                for (var dz = -r; dz <= r; dz++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                        int nx = gx + dx, nz = gz + dz;
                        if (nx < 0 || nz < 0 || nx >= water.Width || nz >= water.Height) continue;
                        var cell = nz * water.Width + nx;
                        if (water.Blocked(cell)) continue;
                        var (cx, cz) = water.CentreOf(cell);
                        var free = true;
                        foreach (var u in _units)
                        {
                            if (u.Dead || !u.Type.Water) continue;
                            float ox = u.X - cx, oz = u.Z - cz, min = type.Radius + u.Type.Radius + 0.5f;
                            if (ox * ox + oz * oz < min * min) { free = false; break; }
                        }
                        if (!free) continue;
                        x = cx; z = cz;
                        return true;
                    }
            return false;
        }

        // ---- ferries: boarding and landing (unit.script _unit_CanGoInside / _unit_OrderGoInside / _unit_DoUnitsGoOutside) ----
        // shortcut: `_unit_OrderUnitsToGoInside` walks boarding units to the transport's exit point with a gototransport order and
        // hides them on arrival; the sim exposes immediate Board/BoardUnits/Unload APIs for selected units already at shore (within
        // FerryLoadRange). Transport rally/exit-point routing and unload spacing (exitMaxDelay) are not modelled.
        // shortcut: the scripts do not define a numeric shore/load range; 6 tiles stands in for the 5.5-tile ferry exit offset.

        /// <summary>Nearest open walkable land cell within <see cref="Naval.FerryShoreRange"/> of the ferry, for landing or as its shore check.</summary>
        public bool FindLandingSpot(Unit ferry, out float x, out float z)
        {
            x = z = 0;
            if (ferry == null || ferry.Dead || !Naval.IsTransport(ferry.Type) || Grid == null) return false;
            int cell = Grid.CellOf(ferry.X, ferry.Z);
            if (cell < 0) return false;
            int gx = cell % Grid.Width, gz = cell / Grid.Width;
            var side = SideOf(ferry.Player);
            var max2 = Naval.FerryShoreRange * Naval.FerryShoreRange;
            var maxRing = (int)Math.Ceiling(Naval.FerryShoreRange / PathGrid.CellSize);
            for (var r = 1; r <= maxRing; r++)
                for (var dz = -r; dz <= r; dz++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                        int nx = gx + dx, nz = gz + dz;
                        if (nx < 0 || nz < 0 || nx >= Grid.Width || nz >= Grid.Height) continue;
                        var c = nz * Grid.Width + nx;
                        if (Grid.BlockedFor(c, side) || !PathGrid.PassesLandPath(Grid.CollisionTagAt(c))) continue;
                        var (cx, cz) = Grid.CentreOf(c);
                        float ddx = cx - ferry.X, ddz = cz - ferry.Z;
                        if (ddx * ddx + ddz * ddz > max2) continue;
                        x = cx; z = cz;
                        return true;
                    }
            return false;
        }

        private bool ValidLanding(Unit ferry, float x, float z, out string reason)
        {
            reason = "";
            if (ferry == null || ferry.Dead || !Naval.IsTransport(ferry.Type)) { reason = "ferry is not a transport"; return false; }
            if (Grid == null) { reason = "no map grid"; return false; }
            float dx = x - ferry.X, dz = z - ferry.Z;
            if (dx * dx + dz * dz > Naval.FerryShoreRange * Naval.FerryShoreRange) { reason = "landing spot is too far from the ferry"; return false; }
            int cell = Grid.CellOf(x, z);
            if (cell < 0 || Grid.BlockedFor(cell, SideOf(ferry.Player)) || !PathGrid.PassesLandPath(Grid.CollisionTagAt(cell)))
            { reason = "landing spot must be open walkable land, not water, steep ground or blocked"; return false; }
            return true;
        }

        /// <summary>Whether <paramref name="unit"/> can board <paramref name="ferry"/> now; <paramref name="reason"/> says why not.</summary>
        public bool CanBoard(Unit ferry, Unit unit, out string reason)
        {
            reason = "";
            if (ferry == null || ferry.Dead || !Naval.IsTransport(ferry.Type)) { reason = "ferry is not a transport"; return false; }
            if (unit == null || unit == ferry || unit.Dead) { reason = "unit is not alive"; return false; }
            if (!AreAllies(unit.Player, ferry.Player)) { reason = "unit belongs to another player"; return false; }
            if (unit.Type.IsBuilding || unit.Type.Water) { reason = "only land units can board"; return false; }
            if (unit.Inside != null) { reason = "unit is already inside"; return false; }
            if (ferry.InsideCount >= Naval.TransportCapacity(ferry)) { reason = "transport is full"; return false; }
            if (!FindLandingSpot(ferry, out _, out _)) { reason = "ferry is not near a shore landing"; return false; }
            float dx = unit.X - ferry.X, dz = unit.Z - ferry.Z;
            if (dx * dx + dz * dz > Naval.FerryLoadRange * Naval.FerryLoadRange) { reason = "unit is too far from the ferry"; return false; }
            return true;
        }

        /// <summary>
        /// Boards one land unit within <see cref="Naval.FerryLoadRange"/> of a transport that has a shore landing spot and free room
        /// (<c>_unit_CanGoInside</c> + capacity from <c>transport + individual.addtransport</c>). The unit is hidden inside the ferry
        /// (Inside = ferry, off the map, not updated or searchable) with its orders and squad cleared.
        /// </summary>
        public bool Board(Unit ferry, Unit unit)
        {
            if (!CanBoard(ferry, unit, out _)) return false;
            LeaveSquad(unit);
            Stop(unit);
            unit.Walking = false;
            unit.Inside = ferry;
            ferry.InsideCount++;
            return true;
        }

        /// <summary>Boards the selected units in order until the transport is full; returns how many boarded.</summary>
        public int BoardUnits(Unit ferry, IEnumerable<Unit> units)
        {
            var loaded = 0;
            if (units == null) return 0;
            foreach (var unit in units) if (Board(ferry, unit)) loaded++;
            return loaded;
        }

        /// <summary>Unloads every passenger at the nearest open walkable landing spot within shore range.</summary>
        public bool Unload(Unit ferry)
        {
            if (!FindLandingSpot(ferry, out var x, out var z)) return false;
            return Unload(ferry, x, z);
        }

        /// <summary>
        /// Unloads every passenger at (x, z), refused when that spot is not open walkable land within
        /// <see cref="Naval.FerryShoreRange"/> of the ferry; passengers stay inside on refusal. They appear on foot around
        /// the landing point, in id order. No transport loading/unloading animation or exit delay.
        /// </summary>
        public bool Unload(Unit ferry, float x, float z)
        {
            if (ferry == null || ferry.Dead || !Naval.IsTransport(ferry.Type) || !ValidLanding(ferry, x, z, out _)) return false;
            var any = false;
            foreach (var v in _units) if (!v.Dead && v.Inside == ferry) { any = true; break; }
            if (!any) return false;
            var k = 0;
            foreach (var v in _units)
            {
                if (v.Dead || v.Inside != ferry) continue;
                var angle = k * 2.399963f;   // golden angle: deterministic compact spread round the landing spot
                var radius = 0.35f * (float)Math.Sqrt(k + 1);
                var (px, pz) = FreeSpot(Grid, x + (float)Math.Cos(angle) * radius, z + (float)Math.Sin(angle) * radius, SideOf(v.Player));
                v.Inside = null;
                Stop(v);
                v.Walking = false;
                v.X = px; v.Z = pz;
                k++;
            }
            ferry.InsideCount = 0;
            return true;
        }

        // ---- fishing: automatic order loop from _misc_DoProgressOrders (fisher with no orders -> _unit_OrderDoFishing),
        // _unit_TryFishing (unit.script:12002), _unit_CheckReturnToPort and _unit_DoReturnToPort ----

        private static bool SidListed(string[] sids, string sid)
        {
            foreach (var s in sids) if (s == sid) return true;
            return false;
        }

        private static int RoundFishing(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        /// <summary>Fishboat fishingspeed/fishingmax after the player's done fishing% upgrades (Round(old * (1 + value / 100)) each).</summary>
        private void FishingStats(Unit u, out int capacity, out int speed)
        {
            capacity = Naval.FishBaseCapacity; speed = Naval.FishBaseSpeed;
            if (!Naval.IsFisher(u.Type)) { capacity = speed = 0; return; }
            var pl = Player(u.Player);
            if (pl.Upgrades == null || pl.UpgradesDone.Count == 0) return;
            foreach (var up in pl.Upgrades.All)
            {
                if (up.Kind != UpgradeType.FishingPerc || !pl.UpgradesDone.Contains(up.Id) || !SidListed(up.Sids, u.Type.Sid)) continue;
                var factor = 1 + up.Value / 100.0;
                capacity = RoundFishing(capacity * factor);
                speed = RoundFishing(speed * factor);
            }
        }

        /// <summary>Current fish load capacity of a fisher (<c>_unit_GetFishBoatMaxCapacity</c>).</summary>
        public int FishingCapacity(Unit u) { FishingStats(u, out var capacity, out _); return capacity; }
        /// <summary>Current food per second while sailing between fishing spots (fishingspeed).</summary>
        public int FishingSpeed(Unit u) { FishingStats(u, out _, out var speed); return speed; }

        /// <summary>Stops the automatic fishing order without touching the ship's orders or load (called when another order starts or Stop).</summary>
        internal static void CancelFishing(Unit u)
        {
            u.FishingActive = false;
            u.FishReturning = false;
            u.FishHasDock = false;
            u.FishPort = null;
            u.FishRemainder = 0;
        }

        /// <summary>Starts the trip home with a full hold; caches the nearest port's dock point until delivery or port loss.</summary>
        private void BeginFishingReturn(Unit u)
        {
            u.FishReturning = true;
            u.FishHasDock = false;
            u.FishPort = NearestPort(u);
            if (u.FishPort == null) { u.HasGoal = false; return; }
            if (Grid != null && Naval.TryPortDock(Grid, u.FishPort.X, u.FishPort.Z, out var dockX, out var dockZ))
            {
                u.FishHasDock = true; u.FishDockX = dockX; u.FishDockZ = dockZ;
                SetShipGoal(u, dockX, dockZ);
            }
            else u.HasGoal = false;
        }

        private static void SetShipGoal(Unit u, float x, float z)
        {
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true; u.AttackMove = false; u.Target = null; u.Phase = Phase.None;
        }

        private Unit? NearestPort(Unit u)
        {
            Unit? best = null;
            var bestD = float.MaxValue;
            foreach (var b in _units)
            {
                if (b == u || b.Dead || b.Player != u.Player || !b.Built || b.Type.Usage != Naval.UsagePort) continue;
                float dx = b.X - u.X, dz = b.Z - u.Z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        /// <summary><c>_unit_GetRandomWaterPosition</c>: up to 20 random angles and radii (<c>(0.5+random)*15</c>), each point raw water.</summary>
        private bool TryFishingSpot(Unit u, out float x, out float z)
        {
            x = z = 0;
            if (Grid == null)
            {
                var a = _random.NextFloat() * 2 * Math.PI;
                var r = (0.5f + _random.NextFloat()) * Naval.FishMoveRadius;
                x = u.X + (float)Math.Cos(a) * r; z = u.Z + (float)Math.Sin(a) * r;
                return true;
            }
            var water = Grid.ForWater(Naval.HullClearance(u.Type));
            for (var i = 0; i < Naval.FishSpotTries; i++)
            {
                var angle = _random.NextFloat() * 2 * Math.PI;
                var radius = (0.5f + _random.NextFloat()) * Naval.FishMoveRadius;
                var px = u.X + (float)Math.Cos(angle) * radius;
                var pz = u.Z + (float)Math.Sin(angle) * radius;
                if (Grid.CollisionTagAt(px, pz) != PathGrid.CollisionTagWater) continue;   // GetMapCollisionTag(..., false) = water
                if (water.Blocked(px, pz)) continue;
                x = px; z = pz;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Automatic fishing order for fisher ships: when idle, pick a water point and sail there; fish accrue (fishingmax clamps
        /// the hold) only while under way (fishingspeed * dt with a fractional remainder). When full, sail to the nearest own built
        /// port's dock point and, within <see cref="Naval.FishDropRadius"/>, add a full fishingmax of food to Res[Food]/Gathered[Food]
        /// and start a new trip. A manual order replaces it; after that order finishes the boat starts fishing again.
        /// shortcut: no scan-cell ownership check for the random water point (the sim has no territory ownership); picks only points
        /// where the hull grid is open. No separate fishing order type/queue entry; automatic like the script's idle auto-order.
        /// </summary>
        private void StepFishing(Unit u)
        {
            if (!Naval.IsFisher(u.Type)) return;
            if (!u.FishingActive)
            {
                if (u.Job != Job.None || u.HasGoal || u.Target != null || u.Running || u.Inside != null || u.Mode != OrderMode.None
                    || (u.Pending != null && u.Pending.Count > 0)) return;
                u.FishingActive = true; u.FishReturning = false; u.FishPort = null; u.FishRemainder = 0;
                u.ResType = PlayerState.Food;
                if (u.ResAmount >= FishingCapacity(u))
                {
                    u.ResAmount = FishingCapacity(u);
                    BeginFishingReturn(u);
                    return;
                }
                if (TryFishingSpot(u, out var sx, out var sz)) SetShipGoal(u, sx, sz);
                return;
            }
            var capacity = FishingCapacity(u);
            if (u.ResAmount >= capacity)
            {
                if (u.ResAmount > capacity) u.ResAmount = capacity;
                if (!u.FishReturning) { BeginFishingReturn(u); return; }
            }
            if (!u.FishReturning)
            {
                if (u.HasGoal)
                {
                    float gx = u.GoalX - u.X, gz = u.GoalZ - u.Z;
                    if (gx * gx + gz * gz > EpsilonDistance * EpsilonDistance)
                    {
                        var add = FishingSpeed(u) * Dt + u.FishRemainder;
                        var whole = (int)Math.Floor(add);
                        u.ResAmount += whole;
                        u.FishRemainder = add - whole;
                    }
                }
                else if (TryFishingSpot(u, out var sx, out var sz)) SetShipGoal(u, sx, sz);
                return;
            }
            // returning a full catch to the nearest own built port
            u.ResAmount = capacity;
            var port = u.FishPort;
            if (port == null || port.Dead || !port.Built || port.Type.Usage != Naval.UsagePort)
            {
                port = u.FishPort = NearestPort(u);
                u.FishHasDock = false;
                if (port == null) { u.HasGoal = false; return; }
            }
            if (!u.FishHasDock)
            {
                if (Grid == null || !Naval.TryPortDock(Grid, port.X, port.Z, out var dockX, out var dockZ)) { u.HasGoal = false; return; }
                u.FishHasDock = true; u.FishDockX = dockX; u.FishDockZ = dockZ;
            }
            float ddx = u.FishDockX - u.X, ddz = u.FishDockZ - u.Z;
            if (ddx * ddx + ddz * ddz < Naval.FishDropRadius * Naval.FishDropRadius)
            {
                var pl = Player(u.Player);
                pl.Res[PlayerState.Food] += capacity;
                pl.Gathered[PlayerState.Food] += capacity;
                u.ResAmount = 0; u.FishRemainder = 0; u.FishReturning = false; u.FishHasDock = false; u.FishPort = null;
                u.HasGoal = false;
                if (TryFishingSpot(u, out var sx, out var sz)) SetShipGoal(u, sx, sz);
                return;
            }
            if (!u.HasGoal || Math.Abs(u.GoalX - u.FishDockX) > 0.01f || Math.Abs(u.GoalZ - u.FishDockZ) > 0.01f) SetShipGoal(u, u.FishDockX, u.FishDockZ);
        }
    }
}
