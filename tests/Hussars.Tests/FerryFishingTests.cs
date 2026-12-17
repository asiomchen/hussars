using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Phase 3B-2 stream A: ferry boarding/landing and fishboat fishing in the simulation layer.</summary>
    public sealed class FerryFishingTests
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

        private static int[] Price(int food = 0, int wood = 0, int stone = 0, int gold = 0, int iron = 0, int coal = 0)
        {
            var p = new int[PlayerState.Count];
            p[PlayerState.Food] = food; p[PlayerState.Wood] = wood; p[PlayerState.Stone] = stone;
            p[PlayerState.Gold] = gold; p[PlayerState.Iron] = iron; p[PlayerState.Coal] = coal;
            return p;
        }

        private static UnitType PortType() => new UnitType
        {
            Sid = "testport", IsBuilding = true, Usage = Naval.UsagePort, MaxHp = 1000, BuildTime = 1f, NoHungry = true,
            Mask = new[] { "1" }, Price = Price(wood: 50, iron: 20),
        };

        private static UnitType LandUnit(string sid = "soldier") => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 2f, Radius = 0.1875f, Material = 1, SearchRadius = 0, Kmask = 0,
            CanKill = new bool[0], NoHungry = true,
        };

        private static UnitType FerryType() => new UnitType
        {
            Sid = "ferry", MaxHp = 1000, Water = true, Usage = Naval.UsageTransport, Radius = 0.75f, Speed = 4f, TurnRate = 360,
            BuildTime = 0.2f, Material = 1, SearchRadius = 0, Kmask = 0, NoHungry = true, Price = Price(wood: 300, gold: 50, iron: 100),
            Weapons = Array.Empty<WeaponType>(),
        };

        private static UnitType FishboatType() => new UnitType
        {
            Sid = "fishboat", MaxHp = 300, Water = true, Usage = Naval.UsageFisher, Radius = 0.5f, Speed = 8f, TurnRate = 360,
            BuildTime = 0.2f, Material = 1, SearchRadius = 0, Kmask = 0, NoHungry = true, Price = Price(wood: 600),
            Weapons = Array.Empty<WeaponType>(),
        };

        // ---- ferry transport ----

        [Fact]
        public void FerryBoardsAtShoreCarriesPassengersAndUnloadsAtNewLanding()
        {
            var grid = Coast();
            var world = new World(1, grid);
            var ferry = world.Spawn(FerryType(), 0, 5f, 0f);
            var p1 = world.Spawn(LandUnit("p1"), 0, 3f, 0f);
            var p2 = world.Spawn(LandUnit("p2"), 0, 3f, 1f);
            var p3 = world.Spawn(LandUnit("p3"), 0, 3.2f, -1f);
            Assert.Equal(120, ferry.TransportCapacity);
            Assert.True(world.CanBoard(ferry, p1, out var reason), reason);
            Assert.Equal(3, world.BoardUnits(ferry, new[] { p1, p2, p3 }));
            Assert.Equal(3, ferry.InsideCount);
            foreach (var p in new[] { p1, p2, p3 }) Assert.Same(ferry, p.Inside);
            Assert.False(world.CanBoard(ferry, p1, out var alreadyReason));
            Assert.Contains("inside", alreadyReason);

            // the ferry sails with the hidden passengers; they do not update, walk or get targeted on their own
            var oldP1X = p1.X; var oldP1Z = p1.Z;
            world.Order(ferry, 5f, 10f);
            world.Run(5 * World.TicksPerSecond);
            Assert.True(ferry.Z > 5f, $"ferry stayed at z {ferry.Z:0.0}");
            Assert.Same(ferry, p1.Inside);
            Assert.Equal(3, ferry.InsideCount);
            Assert.Equal(oldP1X, p1.X);
            Assert.Equal(oldP1Z, p1.Z);

            // hidden passengers are not enemy targets at their old spot on shore
            var watcherType = LandUnit("watcher");
            watcherType.SearchRadius = 2f;
            watcherType.Kmask = 2;
            var watcher = world.Spawn(watcherType, 1, 2.5f, 0f);
            world.Run(1 * World.TicksPerSecond);
            Assert.Null(watcher.Target);
            Assert.Same(ferry, p1.Inside);

            // unload at the new shore: passengers come back on foot on open land near the ferry
            Assert.True(world.FindLandingSpot(ferry, out var lx, out var lz));
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(lx, lz));
            Assert.True(world.Unload(ferry));
            Assert.Equal(0, ferry.InsideCount);
            foreach (var p in new[] { p1, p2, p3 })
            {
                Assert.Null(p.Inside);
                Assert.False(grid.Blocked(p.X, p.Z));
                Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(p.X, p.Z));
                Assert.True((p.X - ferry.X) * (p.X - ferry.X) + (p.Z - ferry.Z) * (p.Z - ferry.Z) < 8f * 8f);
                Assert.True(p.Z > 2f, $"passenger unloaded at old shore z {p.Z:0.0}");
            }
        }

        [Fact]
        public void FerryRefusesOverloadDistantWaterUnitsAndInvalidLandings()
        {
            var grid = Coast();
            var world = new World(2, grid);
            var ferry = world.Spawn(FerryType(), 0, 5f, 0f);

            var far = world.Spawn(LandUnit("far"), 0, 3f, 12f);
            Assert.False(world.CanBoard(ferry, far, out var farReason));
            Assert.Contains("far", farReason);
            var waterUnit = world.Spawn(FerryType(), 0, 10f, 0f);
            Assert.False(world.CanBoard(ferry, waterUnit, out var waterReason));
            Assert.Contains("land", waterReason);
            var enemy = world.Spawn(LandUnit("enemy"), 1, 3f, 0f);
            Assert.False(world.CanBoard(ferry, enemy, out var enemyReason));
            Assert.Contains("player", enemyReason);

            var units = new List<Unit>();
            for (var i = 0; i < 121; i++)
                units.Add(world.Spawn(LandUnit("man" + i), 0, 3.2f - i % 11 * 0.25f, -1.5f + i / 11 * 0.25f));
            Assert.Equal(120, world.BoardUnits(ferry, units));
            Assert.Equal(120, ferry.InsideCount);
            Assert.False(world.Board(ferry, units[120]));
            Assert.Null(units[120].Inside);
            Assert.False(world.CanBoard(ferry, units[120], out var fullReason));
            Assert.Contains("full", fullReason);

            // unload refusals: water, blocked building land, too far; passengers stay inside
            var world2 = new World(3, grid);
            var shoreFerry = world2.Spawn(FerryType(), 0, 5f, 0f);
            var cabin = new UnitType { Sid = "hut", IsBuilding = true, MaxHp = 100, NoHungry = true, Mask = new[] { "1" } };
            world2.Spawn(cabin, 0, 2f, 0f);
            var passenger = world2.Spawn(LandUnit("passenger"), 0, 3f, 1f);
            Assert.True(world2.Board(shoreFerry, passenger));
            Assert.False(world2.Unload(shoreFerry, 6f, 1f));        // water
            Assert.False(world2.Unload(shoreFerry, 2f, 0f));        // building cell
            Assert.False(world2.Unload(shoreFerry, 3f, 12f));       // too far from the ferry
            Assert.Same(shoreFerry, passenger.Inside);
            Assert.Equal(1, shoreFerry.InsideCount);
            Assert.True(world2.Unload(shoreFerry));
            Assert.Null(passenger.Inside);
            Assert.False(grid.Blocked(passenger.X, passenger.Z));

            // far out at sea there is no landing within shore range; loading and unloading are refused
            var seaWorld = new World(4, grid);
            var seaFerry = seaWorld.Spawn(FerryType(), 0, 20f, 0f);
            Assert.False(seaWorld.FindLandingSpot(seaFerry, out _, out _));
            var shoreMan = seaWorld.Spawn(LandUnit("shoreman"), 0, 3f, 0f);
            Assert.False(seaWorld.CanBoard(seaFerry, shoreMan, out var shoreReason));
            Assert.Contains("shore", shoreReason);
            Assert.False(seaWorld.Unload(seaFerry));

            // boarding at shore then sailing out to sea: unloading is refused until a landing is in range
            var tripWorld = new World(5, grid);
            var tripFerry = tripWorld.Spawn(FerryType(), 0, 5f, 0f);
            var rider = tripWorld.Spawn(LandUnit("rider"), 0, 3f, 0f);
            Assert.True(tripWorld.Board(tripFerry, rider));
            tripWorld.Order(tripFerry, 20f, 0f);
            tripWorld.Run(8 * World.TicksPerSecond);
            Assert.True(tripFerry.X > 12f, $"ferry at {tripFerry.X:0.0}");
            Assert.False(tripWorld.Unload(tripFerry));
            Assert.Same(tripFerry, rider.Inside);
            Assert.Equal(1, tripFerry.InsideCount);
        }

        private static Dictionary<string, object?> Up(string id, int itype, double value, string[]? sids = null, bool individual = false, double time = 2, int level = 1)
        {
            var s = new List<object?>();
            if (sids != null) s.AddRange(sids);
            while (s.Count < 20) s.Add("");
            return new Dictionary<string, object?>
            {
                ["id"] = id, ["itype"] = itype, ["value"] = value, ["level"] = level, ["time"] = time, ["enabled"] = true, ["bindividual"] = individual,
                ["price"] = new List<object?>(new int[7].Select(p => (object?)p)),
                ["iarrparam1"] = new List<object?>(new[] { 0, 0, 0 }.Select(k => (object?)k)),
                ["sarrparam2"] = s,
            };
        }

        private static UpgradeTable Table(IEnumerable<Dictionary<string, object?>> ups) =>
            UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = ups.Cast<object?>().ToList(),
                ["upgradelinks"] = new List<object?>(),
                ["accesscontrol"] = new List<object?>(),
                ["enabled"] = new List<object?> { "fishboat", "ferry" },
            });

        [Fact]
        public void SunkFerryTakesPassengersDown()
        {
            var world = new World(6, Coast());
            var ferry = world.Spawn(FerryType(), 0, 5f, 0f);
            var rider = world.Spawn(LandUnit("rider"), 0, 3f, 0f);
            Assert.True(world.Board(ferry, rider));
            world.Kill(ferry);
            Assert.True(ferry.Dead);
            Assert.True(rider.Dead);
            Assert.Null(rider.Inside);
            Assert.Equal(0, ferry.InsideCount);
        }

        [Fact]
        public void FerryInsideUpgradeRaisesCapacityAndFerryResearchCompletes()
        {
            var grid = Coast();
            var world = new World(4, grid);
            var table = Table(new[] { Up("ferry.1", UpgradeType.SingleInside, 200, sids: new[] { "ferry" }, individual: true, time: 2, level: 2) });
            world.SetUpgrades(0, table, sid => sid == "ferry" ? FerryType() : null);
            var ferry = world.Spawn(FerryType(), 0, 5f, 0f);
            Assert.Equal(120, ferry.TransportCapacity);
            Assert.True(world.Research(ferry, "ferry.1"));
            world.Run(5 * World.TicksPerSecond);
            Assert.Equal(1, ferry.UpgLevel);
            Assert.Equal(320, ferry.TransportCapacity);

            // upgraded capacity is used by boarding
            var units = new List<Unit>();
            for (var i = 0; i < 121; i++)
                units.Add(world.Spawn(LandUnit("man" + i), 0, 3.2f - i % 11 * 0.25f, -1.5f + i / 11 * 0.25f));
            Assert.Equal(121, world.BoardUnits(ferry, units));
            Assert.Equal(121, ferry.InsideCount);
        }

        // ---- fishing ----

        private static (Unit? boat, World world, Unit port) FishSetup(int seed, bool trainFromPort, UpgradeTable? upgrades = null)
        {
            var world = new World(seed, Coast());
            var fishType = FishboatType();
            var pl = world.Player(0);
            pl.Res[PlayerState.Wood] = 1000000;
            pl.Res[PlayerState.Food] = 0;
            pl.Farm = 1000;
            if (upgrades != null) world.SetUpgrades(0, upgrades, sid => sid == "fishboat" ? fishType : null);
            var port = world.Spawn(PortType(), 0, -2f, 0f);
            if (!trainFromPort)
            {
                var spawned = world.Spawn(fishType, 0, 10f, 0f);
                return (spawned, world, port);
            }
            Assert.True(world.Train(port, fishType));
            return (null, world, port);
        }

        [Fact]
        public void FishboatTrainsFromPortFishesAndDeliversFoodDeterministically()
        {
            (int Food, ulong Checksum, int Load) Run()
            {
                var (_, world, port) = FishSetup(7, trainFromPort: true);
                world.Run(2 * World.TicksPerSecond);
                var boat = world.Units.Single(u => u.Player == 0 && !u.Dead && u.Type.Sid == "fishboat");
                Assert.True(boat.IsFishing);
                Assert.Equal(1000, world.FishingCapacity(boat));
                Assert.Equal(12, world.FishingSpeed(boat));
                Assert.False(world.Grid!.ForWater(Naval.HullClearance(boat.Type)).Blocked(boat.X, boat.Z));
                Assert.Equal(PathGrid.CollisionTagWater, world.Grid.CollisionTagAt(boat.X, boat.Z));

                world.Run(3 * World.TicksPerSecond);   // 5 s: load accrues while sailing, nothing delivered yet
                Assert.True(boat.ResAmount > 0, $"fish load {boat.ResAmount}");
                Assert.Equal(0, world.Player(0).Res[PlayerState.Food]);
                world.Run(95 * World.TicksPerSecond);  // 100 s total: full 1000-fish hold, one delivery, next trip under way
                Assert.Equal(1000, world.Player(0).Res[PlayerState.Food]);
                Assert.Equal(1000, world.Player(0).Gathered[PlayerState.Food]);
                Assert.Equal(PlayerState.Food, boat.ResType);
                Assert.InRange(boat.ResAmount, 0, 999);
                return (world.Player(0).Res[PlayerState.Food], world.Checksum(), boat.ResAmount);
            }

            var first = Run();
            var second = Run();
            Assert.Equal(first.Food, second.Food);
            Assert.Equal(first.Load, second.Load);
            Assert.Equal(first.Checksum, second.Checksum);
        }

        [Fact]
        public void FishingUpgradeDoublesCapacityAndSpeedAndDeliversMoreFood()
        {
            var table = Table(new[] { Up("engaca.5", UpgradeType.FishingPerc, 100, sids: new[] { "fishboat" }, time: 2) });
            var setup = FishSetup(9, trainFromPort: false, upgrades: table);
            var world = setup.world;
            var boat = setup.boat!;
            Assert.Equal(1000, world.FishingCapacity(boat));
            Assert.Equal(12, world.FishingSpeed(boat));
            world.GrantUpgrade(0, "engaca.5");
            Assert.Equal(2000, world.FishingCapacity(boat));
            Assert.Equal(24, world.FishingSpeed(boat));

            world.Run(100 * World.TicksPerSecond);
            Assert.Equal(2000, world.Player(0).Res[PlayerState.Food]);
            Assert.Equal(2000, world.Player(0).Gathered[PlayerState.Food]);
            Assert.InRange(boat.ResAmount, 0, 1999);
        }
    }
}
