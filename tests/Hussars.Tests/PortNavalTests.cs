using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.AI;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Ports and ship production: shore dock rule, port placement/building, port training and ship spawn on water, sailing/firing.</summary>
    public sealed class PortNavalTests
    {
        // ---- synthetic maps and types (no game install needed) ----

        /// <summary>An 80 x 80 tile map: land for x &lt; seaX, open sea from seaX east (half-tile collision: 0 land, 2 water).</summary>
        private static PathGrid Coast(float seaX = 4f, float seaWidth = float.MaxValue)
        {
            const int tiles = 80, half = tiles * 2;
            var tags = new byte[half * half];
            for (var cz = 0; cz < half; cz++)
                for (var cx = 0; cx < half; cx++)
                {
                    var x = (cx - half / 2) * 0.5f;
                    tags[cz * half + cx] = x >= seaX && x < seaX + seaWidth ? PathGrid.TagWater : (byte)0;
                }
            return PathGrid.FromCollision(tiles, tiles, tags);
        }

        private static UnitType PortType() => new UnitType
        {
            Sid = "testport", IsBuilding = true, Usage = Naval.UsagePort, MaxHp = 1000, BuildTime = 1f, NoHungry = true,
            Mask = new[] { "1" }, Price = Price(wood: 50, iron: 20),
        };

        private static UnitType PeasantType() => new UnitType
        {
            Sid = "testpeasant", MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant, ConstructTime = 13 / 32f,
        };

        private static int[] Price(int food = 0, int wood = 0, int stone = 0, int gold = 0, int iron = 0, int coal = 0)
        {
            var p = new int[PlayerState.Count];
            p[PlayerState.Food] = food; p[PlayerState.Wood] = wood; p[PlayerState.Stone] = stone;
            p[PlayerState.Gold] = gold; p[PlayerState.Iron] = iron; p[PlayerState.Coal] = coal;
            return p;
        }

        private static UnitType ShipType(string sid, float radius = 0.75f, int[]? price = null, WeaponType? weapon = null) => new UnitType
        {
            Sid = sid, MaxHp = 1000, Water = true, Radius = radius, Speed = 2f, TurnRate = 90, BuildTime = 0.2f,
            Material = 1, SearchRadius = 0, Kmask = 0, NoHungry = true, Price = price ?? Price(wood: 60),
            Weapons = weapon == null ? Array.Empty<WeaponType>() : new[] { weapon },
        };

        private static void GiveResources(World world, int player = 0)
        {
            var pl = world.Player(player);
            for (var i = 1; i < PlayerState.Count; i++) pl.Res[i] = 100000;
            pl.Farm = 1000;
        }

        [Fact]
        public void PortDockNeedsOpenWaterWithinElevenTilesAndReturnsAWaterPoint()
        {
            var sea = Coast();
            Assert.True(Naval.TryPortDock(sea, 0, 0, out var dockX, out var dockZ));
            Assert.False(sea.ForWater(Naval.PortWaterClearance).Blocked(dockX, dockZ));   // enough clearance for a frigate hull
            var dist = Math.Sqrt(dockX * dockX + dockZ * dockZ);
            Assert.InRange(dist, Naval.PortDockMinDistance - 1e-3f, Naval.PortDockMaxDistance + 1e-3f);

            // a spot whose far probe at 11 tiles cannot reach water is land-locked
            Assert.False(Naval.TryPortDock(sea, -6, 0, out _, out _));
            Assert.False(Naval.TryPortDock(sea, -20, 0, out _, out _));
            Assert.False(Naval.TryPortDock(null, 0, 0, out _, out _));

            // a narrow 2-tile inlet has water but no room for a ship hull (3x3-cell probe / ForWater(3))
            var inlet = Coast(seaX: 4f, seaWidth: 2f);
            Assert.False(inlet.ForWater(0).Blocked(4.75f, 0));   // water for a small hull
            Assert.False(Naval.TryPortDock(inlet, 0, 0, out _, out _));
        }

        [Fact]
        public void PortBuildsAndTrainsShipsOnWaterThatCanSailAndFire()
        {
            var grid = Coast();
            var world = new World(1, grid);
            GiveResources(world);
            var portType = PortType();
            var shipType = ShipType("testship");

            // foundation pays the price, stamps collision and finishes through the normal builder path
            var wood = world.Player(0).Res[PlayerState.Wood];
            var port = world.Found(portType, 0, -2, 0)!;
            Assert.False(port.Built);
            Assert.Equal(wood - 50, world.Player(0).Res[PlayerState.Wood]);
            var cell = portType.MaskCells(port.X, port.Z)[0];
            Assert.True(grid.Blocked(cell.X, cell.Z));
            var builder = world.Spawn(PeasantType(), 0, -3, 0);
            world.Build(builder, port);
            world.Run(5 * World.TicksPerSecond);
            Assert.True(port.Built, $"progress {port.BuildProgress:0.00}");
            Assert.Equal(portType.MaxHp, port.Hp);

            // port trains a ship: charged now, spawns on free water near the dock point, never on land
            Assert.True(world.Train(port, shipType));
            Assert.True(port.Training);
            world.Run(1 * World.TicksPerSecond);
            var ships = world.Units.Where(u => u.Player == 0 && !u.Dead && u.Type.Sid == shipType.Sid).ToList();
            Assert.Single(ships);
            var ship = ships[0];
            var water = grid.ForWater(Naval.HullClearance(shipType));
            Assert.False(water.Blocked(ship.X, ship.Z));
            Assert.Equal(PathGrid.CollisionTagWater, grid.CollisionTagAt(ship.X, ship.Z));
            Assert.True(Math.Abs(ship.X - port.X) + Math.Abs(ship.Z - port.Z) < 20f);

            // a second ship takes another free water cell instead of stacking
            Assert.True(world.Train(port, shipType));
            world.Run(1 * World.TicksPerSecond);
            var second = world.Units.Last(u => u.Player == 0 && !u.Dead && u.Type.Sid == shipType.Sid);
            Assert.NotEqual(ship.Id, second.Id);
            Assert.False(water.Blocked(second.X, second.Z));
            Assert.True((second.X - ship.X) * (second.X - ship.X) + (second.Z - ship.Z) * (second.Z - ship.Z) > 0.25f);

            // sailing: the ship moves east across open water and stays on water when sent to a land-only point
            var startX = ship.X;
            world.Order(ship, 30, ship.Z);
            world.Run(4 * World.TicksPerSecond);
            Assert.True(ship.X > startX + 1f, $"ship at {ship.X:0.0},{ship.Z:0.0}");
            Assert.False(water.Blocked(ship.X, ship.Z));
            world.Order(ship, -30, 0);
            world.Run(20 * World.TicksPerSecond);
            Assert.False(water.Blocked(ship.X, ship.Z));
            Assert.Equal(PathGrid.CollisionTagWater, grid.CollisionTagAt(ship.X, ship.Z));

            // land units cannot sail into the water
            var man = world.Spawn(new UnitType { Sid = "walker", MaxHp = 10, Speed = 1.2f, Material = 1, SearchRadius = 0, Kmask = 0, CanKill = new bool[0] }, 0, 0, 0);
            world.Order(man, 15, 0);
            world.Run(10 * World.TicksPerSecond);
            Assert.False(grid.Blocked(man.X, man.Z));
            Assert.True(man.X < 4f, $"man walked onto the sea to {man.X:0.0}");

            // ship guns fire through the existing ship attack rules
            var shooterType = ShipType("shooter", weapon: new WeaponType { Slot = 0, Kind = 7, Damage = 10, RangeMax = 10, Pause = 1, CycleTime = 0.5f });
            var targetType = ShipType("target");
            var shooter = world.Spawn(shooterType, 0, 10, 0);
            var target = world.Spawn(targetType, 1, 16, 0);
            world.Attack(shooter, target);
            world.Run(2 * World.TicksPerSecond);
            Assert.True(shooter.Hits >= 1, "ship did not fire");
            Assert.True(target.Hp < targetType.MaxHp, "ship shot did not damage the target");
        }

        [Fact]
        public void PortTrainingIsDeterministic()
        {
            ulong Run()
            {
                var grid = Coast();
                var world = new World(7, grid);
                GiveResources(world);
                var port = world.Found(PortType(), 0, -2, 0)!;
                // instantly finished port for a short deterministic loop
                var builder = world.Spawn(PeasantType(), 0, -3, 0);
                world.Build(builder, port);
                world.Run(5 * World.TicksPerSecond);
                Assert.True(port.Built);
                Assert.True(world.Train(port, ShipType("testship")));
                world.Run(3 * World.TicksPerSecond);
                return world.Checksum();
            }
            Assert.Equal(Run(), Run());
        }

        // ---- real script data and generated map (skipped without a Cossacks 3 install) ----

        private sealed class InstallCache
        {
            public GameInstall Install = null!;
            public GameData Data = null!;
            public SkirmishOptions Options = null!;
            public Hussars.Sim.MapGen.GeneratedMap Map = null!;
            public SkirmishSession New() => SkirmishSession.Create(Install, Data, Options, Map);
        }

        private static readonly Lazy<InstallCache> Shared = new Lazy<InstallCache>(() =>
        {
            var install = InstallLocator.Find(null)!;
            var data = GameImporter.Import(install);
            var options = new SkirmishOptions { Seed = 1, Terrain = "Islands", Difficulty = new[] { 0, 0 }, Resources = 1 };
            var game = SkirmishSession.Create(install, data, options);
            return new InstallCache { Install = install, Data = data, Options = options, Map = game.Map };
        });

        private static bool CandidatePortAt(SkirmishSession game, UnitType port, float x, float z)
        {
            var grid = game.World.Grid!;
            var terrain = game.Map.Terrain;
            var sx = (float)Math.Floor(x * 2) * 0.5f + 0.25f;
            var sz = (float)Math.Floor(z * 2) * 0.5f + 0.25f;
            var cells = port.MaskCells(sx, sz);
            if (cells.Length == 0) return false;
            foreach (var (cx, cz) in cells)
            {
                if (Math.Abs(cx) > terrain.Width * 0.5f || Math.Abs(cz) > terrain.Height * 0.5f) return false;
                if (grid.CollisionTagAt(cx, cz) != PathGrid.CollisionTagLand) return false;
            }
            return Naval.TryPortDock(grid, sx, sz, out _, out _);
        }

        /// <summary>Finds a snapped spot where <see cref="SkirmishSession.CheckPlacement"/> accepts the port, near start first then across the map.</summary>
        private static bool FindPortSpot(SkirmishSession game, UnitType port, out float x, out float z)
        {
            var (sx, sz) = game.Map.Starts[game.Human];
            var max = Math.Max(game.Map.Terrain.Width, game.Map.Terrain.Height);
            x = z = 0;
            foreach (var (cx, cz, radius) in new[] { (sx, sz, 80f), (0f, 0f, max / 2f) })
            {
                var found = false;
                var fx = 0f; var fz = 0f;
                bool Try(float px, float pz)
                {
                    if (!CandidatePortAt(game, port, px, pz)) return false;
                    var check = game.CheckPlacement(port, px, pz);
                    if (!check.Valid) return false;
                    fx = check.X; fz = check.Z;
                    return true;
                }
                if (Try(cx, cz)) found = true;
                for (var r = 2f; r <= radius && !found; r += 2f)
                    for (var d = -r; d <= r && !found; d += 2f)
                        if (Try(cx + d, cz - r) || Try(cx + d, cz + r) || Try(cx - r, cz + d) || Try(cx + r, cz + d)) found = true;
                if (found) { x = fx; z = fz; return true; }
            }
            return false;
        }

        /// <summary>Finds land inside the map where the port footprint fits, no ±1 adjustment reaches water, so CheckPlacement refuses it for water.</summary>
        private static bool FindLandlockedPortSpot(SkirmishSession game, UnitType port, out float x, out float z)
        {
            var grid = game.World.Grid!;
            var terrain = game.Map.Terrain;
            float halfW = terrain.Width * 0.5f, halfH = terrain.Height * 0.5f;
            for (var px = -halfW + 2f; px < halfW - 2f; px += 4f)
                for (var pz = -halfH + 2f; pz < halfH - 2f; pz += 4f)
                {
                    var sx = (float)Math.Floor(px * 2) * 0.5f + 0.25f;
                    var sz = (float)Math.Floor(pz * 2) * 0.5f + 0.25f;
                    var water = false;
                    foreach (var (cx, cz) in port.MaskCells(sx, sz))
                    {
                        if (Math.Abs(cx) > halfW || Math.Abs(cz) > halfH || grid.CollisionTagAt(cx, cz) != PathGrid.CollisionTagLand) { water = true; break; }
                    }
                    if (water) continue;
                    var landlocked = true;
                    for (var dx = -1f; dx <= 1f && landlocked; dx += 0.5f)
                        for (var dz = -1f; dz <= 1f; dz += 0.5f)
                            if (Naval.TryPortDock(grid, sx + dx, sz + dz, out _, out _)) { landlocked = false; break; }
                    if (!landlocked) continue;
                    var check = game.CheckPlacement(port, sx, sz);
                    if (!check.Valid && check.Reason.Contains("water", StringComparison.Ordinal)) { x = sx; z = sz; return true; }
                }
            x = z = 0;
            return false;
        }

        [SkirmishFact]
        public void PortTypesResolveFromScriptAndShipsAreProducedByThePort()
        {
            var shared = Shared.Value;
            var objectsDir = Path.Combine(shared.Install.DataDir, "objects");
            var expected = new Dictionary<string, string> { ["eng"] = "eurpor", ["rus"] = "ruspor", ["tur"] = "turpor", ["ukr"] = "ukrpor", ["por"] = "porpor" };
            foreach (var (nation, expectedSid) in expected)
            {
                var catalog = new TypeCatalog(shared.Data, nation, objectsDir);
                var port = catalog.Port;
                Assert.NotNull(port);
                Assert.Equal(expectedSid, port!.Sid);
                Assert.True(port.IsBuilding);
                Assert.Equal(Naval.UsagePort, port.Usage);
                Assert.NotEmpty(port.Mask);
                Assert.NotEmpty(port.BuilderPoints);
                Assert.True(port.Price.Sum() > 0);

                var ai = AiNation.FromScript(catalog.NationData.Country, sid => catalog.Has(sid) ? catalog.Get(sid) : null);
                Assert.Equal(port.Sid, ai.Role(AiRole.Port)!.Sid);
                var produces = ai.Produces(port.Sid).ToList();
                Assert.Contains("fishboat", produces);
                Assert.All(produces, sid =>
                {
                    var ship = catalog.Get(sid);
                    Assert.True(ship.Water, $"{nation} port makes non-water {sid}");
                    Assert.False(ship.IsBuilding, $"{nation} port makes building {sid}");
                });
                var warships = produces.Select(sid => catalog.Get(sid)).Where(t => t.Water && t.Weapons.Count > 0).ToList();
                Assert.NotEmpty(warships);
            }
            var eng = new TypeCatalog(shared.Data, "eng", objectsDir);
            Assert.Contains("eurmar", eng.RequirementsOf("eurpor"));   // the shipyard needs a built market
            Assert.Contains("engart", eng.RequirementsOf("frigate"));
            Assert.Contains("engaca.6", eng.RequirementsOf("frigate"));
            var empty = new TypeCatalog(new GameData { Nations = { new NationData { Id = 0, Sid = "xx", Objects = new List<ObjectData>() } } }, "xx");
            Assert.Null(empty.Port);
        }

        [SkirmishFact]
        public void RealPortPlacementAcceptsShoreAndRejectsLandlockedGround()
        {
            var game = Shared.Value.New();
            var port = game.Port!;
            Assert.NotNull(port);
            Assert.True(FindPortSpot(game, port, out var sx, out var sz), "no valid port spot found on the islands map");
            var accepted = game.CheckPlacement(port, sx, sz);
            Assert.True(accepted.Valid, accepted.Reason);
            Assert.True(Naval.TryPortDock(game.World.Grid!, accepted.X, accepted.Z, out var dockX, out var dockZ));
            Assert.False(game.World.Grid!.ForWater(Naval.PortWaterClearance).Blocked(dockX, dockZ));

            Assert.True(FindLandlockedPortSpot(game, port, out var lx, out var lz), "no landlocked spot found on the islands map");
            var refused = game.CheckPlacement(port, lx, lz);
            Assert.False(refused.Valid);
            Assert.Contains("water", refused.Reason);
        }

        [SkirmishFact]
        public void RealPortBuildsTrainsShipsWithRequirementsAndReplaysFromASave()
        {
            var shared = Shared.Value;
            var game = shared.New();
            var world = game.World;
            var portType = game.Port!;
            var pl = world.Player(game.Human);
            var (startX, startZ) = game.Map.Starts[game.Human];

            // a town hall first so the player has living places for the trained ship
            var centre = game.Centre;
            var centreSpot = FindValidSpot(game, centre, startX, startZ, 6);
            var peasants = world.Units.Where(u => u.Player == game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var hall = game.Build(centre.Sid, centreSpot.X, centreSpot.Z, peasants);
            Assert.NotNull(hall);
            AdvanceUntil(game, () => hall!.Built, 120);
            Assert.True(hall!.Built, $"hall {hall.BuildProgress:0.00}");

            // port foundation: cost, footprint collision, crew completion
            Assert.True(FindPortSpot(game, portType, out var portX, out var portZ), "no valid port spot found near the human start");
            peasants = world.Units.Where(u => u.Player == game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var before = (int[])pl.Res.Clone();
            var cost = world.Cost(portType, game.Human);   // before the port stands: costpercent counts living buildings
            var port = game.Build(portType.Sid, portX, portZ, peasants);
            Assert.NotNull(port);
            Assert.False(port!.Built);
            Assert.True(cost[PlayerState.Wood] > 0);
            Assert.Equal(before[PlayerState.Wood] - cost[PlayerState.Wood], pl.Res[PlayerState.Wood]);
            var cell = portType.MaskCells(port.X, port.Z)[0];
            Assert.True(world.Grid!.Blocked(cell.X, cell.Z));
            Assert.Equal(PathGrid.CollisionTagBuilding, world.Grid.CollisionTagAt(cell.X, cell.Z));
            Assert.False(game.Train(port, "fishboat"));   // not built yet
            AdvanceUntil(game, () => port.Built, 300);
            Assert.True(port.Built, $"port {port.BuildProgress:0.00}");

            // fishboat has no requirements: queues, trains and appears on water at the dock point
            pl.Farm = Math.Max(pl.Farm, pl.FarmUsed + 5);
            var fishBefore = world.Units.Count(u => u.Player == game.Human && !u.Dead && u.Type.Sid == "fishboat");
            Assert.True(game.Train(port, "fishboat"));
            Assert.True(port.Training);
            AdvanceUntil(game, () => world.Units.Count(u => u.Player == game.Human && !u.Dead && u.Type.Sid == "fishboat") > fishBefore, 60);
            var fish = world.Units.First(u => u.Player == game.Human && !u.Dead && u.Type.Sid == "fishboat");
            var fishType = game.Types.Get("fishboat");
            Assert.True(fishType.Water);
            Assert.False(world.Grid.ForWater(Naval.HullClearance(fishType)).Blocked(fish.X, fish.Z));
            Assert.Equal(PathGrid.CollisionTagWater, world.Grid.CollisionTagAt(fish.X, fish.Z));

            // human build/train orders are logged and the saved game replays to the same state
            var path = Path.Combine(Path.GetTempPath(), "hussars-port-test.hsav");
            SkirmishSave.Of(game, "port").Write(path);
            var save = SkirmishSave.Read(path)!;
            var again = save.Restore(shared.Install, shared.Data, out var matches, shared.Map);
            File.Delete(path);
            Assert.True(matches);
            Assert.Equal(world.Checksum(), again.World.Checksum());
            Assert.Equal(game.Log, again.Log);
            Assert.Contains(game.Log, l => l.Contains("|B|") && l.Contains(portType.Sid + "|"));
            Assert.Contains(game.Log, l => l.Contains("|T|") && l.Contains("|fishboat"));

            // requirements: yacht needs the artillery depot built; frigate also needs the enable upgrade (engaca.6)
            for (var i = 1; i < PlayerState.Count; i++) pl.Res[i] = 100000;   // debug: cover the ship prices after the replay check
            Assert.False(game.Train(port, "yacht"));
            var art = game.Types.Get("engart");
            var artSpot = FindValidSpot(game, art, startX, startZ, 6, preferNear: centreSpot);
            world.Spawn(art, game.Human, artSpot.X, artSpot.Z);
            Assert.True(game.Train(port, "yacht"));
            Assert.False(game.Train(port, "frigate"));
            world.GrantUpgrade(game.Human, "engaca.6");
            Assert.True(game.Train(port, "frigate"));
        }

        private static void AdvanceUntil(SkirmishSession game, Func<bool> done, int maxSeconds)
        {
            for (var s = 0; s < maxSeconds && !done(); s++) game.Advance(1);
        }

        private static (float X, float Z) FindValidSpot(SkirmishSession game, UnitType type, float aroundX, float aroundZ, float from = 4, (float X, float Z)? preferNear = null)
        {
            var (cx, cz) = preferNear ?? (aroundX, aroundZ);
            for (var k = 0; k < 900; k++)
            {
                var angle = k * 2.4;
                var r = from + 0.8 * Math.Sqrt(k);
                var check = game.CheckPlacement(type, cx + (float)(r * Math.Cos(angle)), cz + (float)(r * Math.Sin(angle)));
                if (check.Valid) return (check.X, check.Z);
            }
            throw new Xunit.Sdk.XunitException("no valid placement spot found near " + aroundX + "," + aroundZ);
        }
    }
}
