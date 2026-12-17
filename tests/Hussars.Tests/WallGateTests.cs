using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Walls and gates: sim placement/build/passability, real script types and the AI wall fallback.</summary>
    public sealed class WallGateTests
    {
        private static readonly Dictionary<int, (GameData Data, Hussars.Sim.MapGen.GeneratedMap Map)> Cache = new();

        private static SkirmishSession New(int seed = 1)
        {
            var install = InstallLocator.Find(null)!;
            var options = new SkirmishOptions { Seed = seed, Difficulty = new[] { 0, (int)AiDifficulty.VeryHard } };
            if (!Cache.TryGetValue(seed, out var cached))
            {
                var data = GameImporter.Import(install);
                var first = SkirmishSession.Create(install, data, options);
                Cache[seed] = cached = (data, first.Map);
                return first;
            }
            return SkirmishSession.Create(install, cached.Data, options, cached.Map);
        }

        private static (float X, float Z) FindValidSpot(SkirmishSession game, UnitType type, float aroundX, float aroundZ, float from = 4)
        {
            for (var k = 0; k < 900; k++)
            {
                var angle = k * 2.4;
                var r = from + 0.8 * Math.Sqrt(k);
                var check = game.CheckPlacement(type, aroundX + (float)(r * Math.Cos(angle)), aroundZ + (float)(r * Math.Sin(angle)));
                if (check.Valid) return (check.X, check.Z);
            }
            throw new Xunit.Sdk.XunitException("no valid placement spot found near " + aroundX + "," + aroundZ);
        }

        private static UnitType Peasant() => new UnitType
        {
            Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant, BuildTime = 12.5f, ConstructTime = 13 / 32f,
        };

        private static UnitType WallType() => new UnitType
        {
            Sid = "eurswa", MaxHp = 5000, IsBuilding = true, BWall = true, Material = 2, NoHungry = true, BuildTime = 1f,
            Mask = new[] { "1" }, Price = new[] { 0, 0, 0, 10 },
        };

        private static UnitType GateType() => new UnitType
        {
            Sid = "eursga", MaxHp = 5000, IsBuilding = true, BWall = true, BGate = true, Material = 2, NoHungry = true, BuildTime = 1f,
            Mask = new[] { "1" }, Price = new[] { 0, 0, 0, 10 },
        };

        private static UnitType Walker() => new UnitType
        {
            Sid = "walker", MaxHp = 100, Material = 1, Speed = 1.2f, Radius = 0.1f, SearchRadius = 0, Kmask = 0, CanKill = new bool[0],
        };

        private static PathGrid Corridor(int width = 20, int height = 20, int row = 10)
        {
            var blocked = new bool[width * height];
            for (var i = 0; i < blocked.Length; i++) blocked[i] = true;
            for (var x = 0; x < width; x++) blocked[row * width + x] = false;
            return new PathGrid(width, height, blocked);
        }

        [Fact]
        public void ATypeCatalogWithoutWallDataResolvesNull()
        {
            var data = new GameData { Nations = { new NationData { Id = 0, Sid = "xx", Objects = new List<ObjectData>() } } };
            var catalog = new TypeCatalog(data, "xx");
            Assert.Null(catalog.Wall);
            Assert.Null(catalog.Gate);
        }

        [Fact]
        public void AWallBlocksPathingAndDestructionRemovesCollision()
        {
            var grid = new PathGrid(40, 40, new bool[1600]);
            var world = new World(1, grid);
            var wall = world.Spawn(WallType(), 0, 0.25f, 0.25f);
            int wallCell = grid.CellOf(0.25f, 0.25f);
            Assert.True(grid.Blocked(0.25f, 0.25f));
            Assert.Equal(PathGrid.CollisionTagWall, grid.CollisionTagAt(0.25f, 0.25f));

            int from = grid.CellOf(-1.25f, 0.25f), goal = grid.CellOf(1.75f, 0.25f);
            var detour = grid.Field(goal, from)[from];
            Assert.True(detour > 6 * 5, $"expected a detour round the wall cell, cost {detour}");

            world.Kill(wall);
            Assert.False(grid.Blocked(0.25f, 0.25f));   // walls clear their footprint at death (OnTagStates -> PrepareDestroyGameObject)
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(wallCell));
            Assert.Equal(6 * 5, grid.Field(goal, from)[from]);
        }

        [Fact]
        public void AFinishedGatePassesOwnerAndAlliesOnlyAndAnUnfinishedGateBlocksEveryone()
        {
            var grid = Corridor();
            var world = new World(1, grid);
            world.SetTeams(new[] { 1, 1, 2, 2 });   // players 0 and 1 allies; player 2 enemy
            world.Player(0).Res[PlayerState.Stone] = 100;
            var gate = world.Found(GateType(), 0, 0.25f, 0.25f)!;
            int gateCell = grid.CellOf(0.25f, 0.25f);
            int fromCell = 10 * 20 + 2, goalCell = 10 * 20 + 18;
            int ownerSide = 1, enemySide = 2;

            Assert.False(gate.Built);
            Assert.True(grid.BlockedFor(gateCell, ownerSide));
            Assert.True(grid.BlockedFor(gateCell, enemySide));
            Assert.Equal(PathGrid.Unreachable, grid.Field(goalCell, fromCell, ownerSide)[fromCell]);

            var peasant = world.Spawn(Peasant(), 0, -0.25f, 0.25f);
            world.Build(peasant, gate);
            for (var t = 0; t < 5 * World.TicksPerSecond && !gate.Built; t++) world.Step();
            Assert.True(gate.Built);
            Assert.False(grid.BlockedFor(gateCell, ownerSide));
            Assert.False(grid.BlockedFor(gateCell, 1));   // an ally on the same team uses the same side
            Assert.True(grid.BlockedFor(gateCell, enemySide));
            Assert.True(grid.Blocked(gateCell));   // no side given: still a collision tag for placement/queries
            int cells = goalCell % 20 - fromCell % 20;
            Assert.Equal(cells * 5, grid.Field(goalCell, fromCell, ownerSide)[fromCell]);
            Assert.Equal(PathGrid.Unreachable, grid.Field(goalCell, fromCell, enemySide)[fromCell]);

            // owner and ally walk through the gate cell; the enemy cannot cross it
            var owner = world.Spawn(Walker(), 0, -3.75f, 0.25f);
            world.Order(owner, 3.75f, 0.25f);
            world.Run(20 * World.TicksPerSecond);
            Assert.True(owner.X > 2, $"owner stopped at {owner.X}");
            world.Kill(owner);

            var ally = world.Spawn(Walker(), 1, -3.75f, 0.25f);
            world.Order(ally, 3.75f, 0.25f);
            world.Run(20 * World.TicksPerSecond);
            Assert.True(ally.X > 2, $"ally stopped at {ally.X}");
            world.Kill(ally);

            var enemy = world.Spawn(Walker(), 2, -3.75f, 0.25f);
            world.Order(enemy, 3.75f, 0.25f);
            world.Run(20 * World.TicksPerSecond);
            Assert.True(enemy.X < -0.5f, $"enemy crossed the gate to {enemy.X}");
            world.Kill(enemy);

            // destruction removes the gate collision at once
            world.Kill(gate);
            Assert.False(grid.Blocked(gateCell));
            Assert.False(grid.BlockedFor(gateCell, enemySide));
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(gateCell));
            Assert.Equal(cells * 5, grid.Field(goalCell, fromCell, enemySide)[fromCell]);
        }

        [Fact]
        public void ArmyAttacksABlockingWallButKeepsPriorityTargetsAndTreatsWallsAsLastResort()
        {
            var pike = new UnitType
            {
                Sid = "pikeman", MaxHp = 90, Speed = 1.2f, Usage = 20,
                Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 8, RangeMax = 1.875f, CycleTime = 0.5f } },
            };
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = new List<object?> { "pikeman" },
                ["membersairole"] = new List<object?> { (long)AiRole.Infantry17 },
            }, sid => sid == "pikeman" ? pike : null);
            var enemyInfantry = new UnitType
            {
                Sid = "enemy", MaxHp = 90, Speed = 1.2f, Usage = 20,
                Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 8, RangeMax = 1.875f, CycleTime = 0.5f } },
            };

            // a corridor closed by an enemy wall: the peasant behind it is the priority target but unreachable, so the wall is attacked
            var grid = Corridor();
            var world = new World(2, grid);
            var war = new WarAi(world, 0, (0, 0), nation);
            var wall = world.Spawn(WallType(), 1, 0.25f, 0.25f);
            var peasant = world.Spawn(new UnitType { Sid = "peaeng", MaxHp = 50, Usage = UnitType.UsagePeasant, SearchRadius = 0, Kmask = 0 }, 1, 3.75f, 0.25f);
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, -4 + i % 6 * 0.01f, 0.1f + i / 6 * 0.005f)).ToList();
            war.Think();
            Assert.All(pikes, p => Assert.Same(wall, p.Target));

            // on open ground the closer/easier targets keep their original priority and a wall is chosen only when nothing else is left
            var open = new World(2);
            var openWar = new WarAi(open, 0, (0, 0), nation);
            var openWall = open.Spawn(WallType(), 1, 8, 0);
            var openPeasant = open.Spawn(new UnitType { Sid = "peaeng", MaxHp = 50, Usage = UnitType.UsagePeasant, SearchRadius = 0, Kmask = 0 }, 1, 5, 0);
            var openHouse = open.Spawn(new UnitType { Sid = "enghou", MaxHp = 5000, IsBuilding = true, Usage = 2, NoHungry = true }, 1, 6, 0);
            var openPikes = Enumerable.Range(0, 36).Select(i => open.Spawn(pike, 0, i % 6 * 0.01f, i / 6 * 0.01f)).ToList();
            openWar.Think();
            Assert.All(openPikes, p => Assert.Same(openPeasant, p.Target));
            open.Kill(openPeasant);
            openWar.Think();
            Assert.All(openPikes, p => Assert.Same(openHouse, p.Target));
            open.Kill(openHouse);
            openWar.Think();
            Assert.All(openPikes, p => Assert.Same(openWall, p.Target));
        }

        [SkirmishFact]
        public void WallAndGateTypesAreResolvedFromTheScriptData()
        {
            var game = New();
            var install = InstallLocator.Find(null)!;
            var data = Cache[1].Data;
            var objectsDir = System.IO.Path.Combine(install.DataDir, "objects");
            var eng = game.Types;
            Assert.NotNull(eng.Wall);
            Assert.NotNull(eng.Gate);
            Assert.Equal("eurswa", eng.Wall!.Sid);
            Assert.Equal("eursga", eng.Gate!.Sid);
            Assert.True(eng.Wall.BWall);
            Assert.False(eng.Wall.BGate);
            Assert.True(eng.Gate.BWall);
            Assert.True(eng.Gate.BGate);
            Assert.Equal(12, eng.Wall.Usage);
            Assert.NotEmpty(eng.Wall.Mask);
            Assert.NotEmpty(eng.Gate.Mask);
            Assert.NotEmpty(eng.Wall.BuilderPoints);
            Assert.NotEmpty(eng.Gate.BuilderPoints);

            // Russia gets russwa/russga; Ukraine only has the wooden ukrwwa/ukrwga (usage 13) and resolves those
            var rus = new TypeCatalog(data, "rus", objectsDir);
            Assert.Equal("russwa", rus.Wall!.Sid);
            Assert.Equal("russga", rus.Gate!.Sid);
            var ukr = new TypeCatalog(data, "ukr", objectsDir);
            Assert.Equal("ukrwwa", ukr.Wall!.Sid);
            Assert.Equal("ukrwga", ukr.Gate!.Sid);
            Assert.True(ukr.Wall.BWall && !ukr.Wall.BGate);
            Assert.True(ukr.Gate.BGate);
        }

        [SkirmishFact]
        public void WallsAndGatesUseTheGenericBuildPathAndReplayFromASave()
        {
            var game = New();
            var world = game.World;
            var wall = game.Types.Wall!;
            var gate = game.Types.Gate!;
            var peasants = world.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];

            // foundation, cost and collision stamping of a wall
            var (wx, wz) = FindValidSpot(game, wall, sx, sz, 5);
            var stoneBefore = world.Player(game.Human).Res[PlayerState.Stone];
            var wallSite = game.Build(wall.Sid, wx, wz, peasants);
            Assert.NotNull(wallSite);
            Assert.False(wallSite!.Built);
            Assert.True(world.Player(game.Human).Res[PlayerState.Stone] < stoneBefore);
            var wallCell = wall.MaskCells(wallSite.X, wallSite.Z)[0];
            Assert.True(world.Grid!.Blocked(wallCell.X, wallCell.Z));
            Assert.Equal(PathGrid.CollisionTagWall, world.Grid.CollisionTagAt(wallCell.X, wallCell.Z));
            game.Advance(90);
            Assert.True(wallSite.Built, $"wall progress {wallSite.BuildProgress:0.00}");
            Assert.Equal(wallSite.Type.MaxHp, wallSite.Hp);
            var refound = game.CheckPlacement(wall, wallSite.X, wallSite.Z);
            Assert.False(refound.Valid && refound.X == wallSite.X && refound.Z == wallSite.Z);   // exact spot refused (may adjust to a free neighbour)

            // the gate foundation blocks until the crew finishes it
            var (gx, gz) = FindValidSpot(game, gate, sx, sz, 12);
            var gateStone = world.Player(game.Human).Res[PlayerState.Stone];
            var gateSite = game.Build(gate.Sid, gx, gz, peasants);
            Assert.NotNull(gateSite);
            Assert.True(world.Player(game.Human).Res[PlayerState.Stone] < gateStone);
            var gateCell = gate.MaskCells(gateSite!.X, gateSite.Z)[0];
            Assert.True(world.Grid.Blocked(gateCell.X, gateCell.Z));
            for (var s = 0; s < 120 && !gateSite.Built; s++) game.Advance(1);
            Assert.True(gateSite.Built, $"gate progress {gateSite.BuildProgress:0.00}");

            // human build orders are logged and the saved game replays to the same state
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hussars-wallgate-test.hsav");
            SkirmishSave.Of(game, "walls").Write(path);
            var save = SkirmishSave.Read(path)!;
            var again = save.Restore(InstallLocator.Find(null)!, Cache[1].Data, out var matches, game.Map);
            System.IO.File.Delete(path);
            Assert.True(matches);
            Assert.Equal(world.Checksum(), again.World.Checksum());
            Assert.Equal(game.Log, again.Log);
            Assert.Contains(game.Log, l => l.Contains("|B|") && l.Contains(wall.Sid + "|"));
            Assert.Contains(game.Log, l => l.Contains("|B|") && l.Contains(gate.Sid + "|"));
        }

        [SkirmishFact]
        public void PlacementValidationRejectsBadWallAndGateSpots()
        {
            var game = New();
            var wall = game.Types.Wall!;
            var gate = game.Types.Gate!;
            var (sx, sz) = game.Map.Starts[game.Human];
            var terrain = game.Map.Terrain;

            var outsideWall = game.CheckPlacement(wall, terrain.Width, 0);
            Assert.False(outsideWall.Valid);
            Assert.Contains("outside", outsideWall.Reason);
            var outsideGate = game.CheckPlacement(gate, terrain.Width, 0);
            Assert.False(outsideGate.Valid);
            Assert.Contains("outside", outsideGate.Reason);

            // a gate already standing on the spot refuses another gate (its 7x7 footprint still overlaps every Â±1 adjustment)
            var (gx, gz) = FindValidSpot(game, gate, sx, sz, 8);
            var gateUnit = game.World.Spawn(gate, game.Human, gx, gz);
            Assert.False(PathGrid.PassesLandPath(game.World.Grid!.CollisionTagAt(gx, gz)));
            var occupied = game.CheckPlacement(gate, gx, gz);
            Assert.False(occupied.Valid);
            Assert.Contains("occupied", occupied.Reason);
            game.World.Kill(gateUnit);
            Assert.False(game.World.Grid.Blocked(gx, gz));

            // units standing on the gate's centre cell refuse it (units every half tile cover every Â±1 adjustment's centre cell)
            var (ux, uz) = FindValidSpot(game, gate, sx, sz, 8);
            var blockers = new List<Unit>();
            for (var ix = -3; ix <= 3; ix++)
                for (var iz = -3; iz <= 3; iz++)
                    blockers.Add(game.World.Spawn(game.Peasant, game.Human, ux + ix * 0.5f, uz + iz * 0.5f));
            var blockedByUnit = game.CheckPlacement(gate, ux, uz);
            Assert.False(blockedByUnit.Valid);
            Assert.Contains("occupied", blockedByUnit.Reason);
            foreach (var b in blockers) game.World.Kill(b);
        }
    }
}
