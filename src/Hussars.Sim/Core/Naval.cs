using System;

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
    }
}
