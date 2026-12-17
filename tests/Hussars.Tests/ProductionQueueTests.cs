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
    /// <summary>Phase 3C Wave 1: production batch/infinite/cancel queue, research cancel, panel metadata and replay.</summary>
    public sealed class ProductionQueueTests
    {
        private static int[] Price(int food = 0, int wood = 0, int stone = 0, int gold = 0, int iron = 0, int coal = 0)
        {
            var p = new int[PlayerState.Count];
            p[PlayerState.Food] = food; p[PlayerState.Wood] = wood; p[PlayerState.Stone] = stone;
            p[PlayerState.Gold] = gold; p[PlayerState.Iron] = iron; p[PlayerState.Coal] = coal;
            return p;
        }

        private static UnitType TheCentre() => new UnitType { Sid = "testcen", MaxHp = 1000, IsBuilding = true, NoHungry = true };

        private static UnitType Soldier(string sid = "musk", int[]? price = null, float buildTime = 1f) => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 0, BuildTime = buildTime, Price = price ?? Price(food: 10),
            Material = 1, SearchRadius = 0, Kmask = 0, NoHungry = true,
        };

        private static (World World, Unit Centre, UnitType Musk) Setup(int food = 1000, int farm = 100, float buildTime = 1f)
        {
            var world = new World(1);
            var centre = world.Spawn(TheCentre(), 0, 0, 0);
            var pl = world.Player(0);
            pl.Res[PlayerState.Food] = food;
            pl.Farm = farm;
            return (world, centre, Soldier(buildTime: buildTime));
        }

        private static int Spawned(World world, string sid) => world.Units.Count(u => !u.Dead && u.Type.Sid == sid);

        [Fact]
        public void FiniteBatchOrdersChargeAtOrderAndSupportOneFiveAndHundred()
        {
            var world = new World(1);
            var centre = world.Spawn(TheCentre(), 0, 0, 0);
            var pl = world.Player(0);
            pl.Res[PlayerState.Food] = 2000;
            pl.Farm = 1000;
            var musk = Soldier();

            Assert.Equal(0, world.Train(centre, musk, 0));
            Assert.Equal(2000, pl.Res[PlayerState.Food]);
            Assert.Equal(1, world.Train(centre, musk, 1));
            Assert.Equal(1990, pl.Res[PlayerState.Food]);
            Assert.Equal(1, centre.Queued("musk"));
            Assert.Equal("musk", centre.TrainingHead);
            Assert.Equal(0f, centre.TrainFraction);

            Assert.Equal(5, world.Train(centre, musk, 5));
            Assert.Equal(1940, pl.Res[PlayerState.Food]);
            Assert.Equal(6, centre.Queued("musk"));
            Assert.Equal(60, pl.SpentOnUnits[PlayerState.Food]);

            Assert.Equal(100, world.Train(centre, musk, 100));
            Assert.Equal(940, pl.Res[PlayerState.Food]);
            Assert.Equal(106, centre.Queued("musk"));
            Assert.Equal(1060, pl.SpentOnUnits[PlayerState.Food]);
            Assert.True(centre.Training);
            Assert.Single(centre.ProductionOrders);   // same sid and costpercent merges into one order
            Assert.Equal(106, centre.ProductionOrders[0].Amount);
        }

        [Fact]
        public void PartialAffordabilityQueuesAsManyAsPayableAndStops()
        {
            var (world, centre, musk) = Setup(food: 25);
            var pl = world.Player(0);
            Assert.Equal(2, world.Train(centre, musk, 5));
            Assert.Equal(5, pl.Res[PlayerState.Food]);
            Assert.Equal(20, pl.SpentOnUnits[PlayerState.Food]);
            Assert.Equal(2, centre.Queued("musk"));
            Assert.False(world.Train(centre, musk));
            Assert.Equal(2, centre.Queued("musk"));

            world.Run(3 * World.TicksPerSecond);
            Assert.Equal(2, Spawned(world, "musk"));
            Assert.False(centre.Training);
            Assert.Equal(0, centre.Queued("musk"));
        }

        [Fact]
        public void InfiniteOrderPaysPerUnitAtStartStopsWhenBrokeAndResumes()
        {
            var (world, centre, musk) = Setup(food: 100);
            var pl = world.Player(0);

            Assert.Equal(1, world.Train(centre, musk, ProductionOrder.Infinite));
            Assert.Equal(100, pl.Res[PlayerState.Food]);   // nothing charged at ordering
            Assert.Equal(0, pl.SpentOnUnits[PlayerState.Food]);
            Assert.Equal(0, centre.Queued("musk"));
            Assert.Equal(1, centre.InfiniteQueued("musk"));
            Assert.True(centre.IsInfinite("musk"));
            Assert.True(centre.Training);

            world.Step();   // starts the first unit and pays for it
            Assert.Equal(90, pl.Res[PlayerState.Food]);
            Assert.Equal(10, pl.SpentOnUnits[PlayerState.Food]);
            Assert.True(centre.TrainFraction > 0);
            Assert.Equal(0, world.Train(centre, musk, 5));   // finite order on an endless sid is ignored (no charge)
            Assert.Equal(90, pl.Res[PlayerState.Food]);

            world.Run(400);
            Assert.Equal(10, Spawned(world, "musk"));   // 100 food / 10 each
            Assert.Equal(0, pl.Res[PlayerState.Food]);
            Assert.Equal(100, pl.SpentOnUnits[PlayerState.Food]);
            Assert.True(centre.Training);
            Assert.Equal(1, centre.InfiniteQueued("musk"));
            Assert.Equal(0f, centre.TrainFraction);   // stalled at progress 0, waiting for resources

            pl.Res[PlayerState.Food] = 20;
            world.Step();
            Assert.Equal(10, pl.Res[PlayerState.Food]);   // paid for the next unit
            Assert.True(centre.TrainFraction > 0);
            world.Run(40);
            Assert.Equal(11, Spawned(world, "musk"));   // resumed
            Assert.True(centre.Training);
        }

        [Fact]
        public void InfiniteOrderPausesAtPopulationCapWithoutChargingAndResumes()
        {
            var (world, centre, musk) = Setup(food: 1000);
            var pl = world.Player(0);
            pl.UnitLimit = 1;

            Assert.Equal(1, world.Train(centre, musk, ProductionOrder.Infinite));
            world.Run(70);
            Assert.Equal(1, Spawned(world, "musk"));
            Assert.Equal(1, pl.FarmUsed);
            Assert.Equal(990, pl.Res[PlayerState.Food]);
            Assert.Equal(10, pl.SpentOnUnits[PlayerState.Food]);
            Assert.Equal(0f, centre.TrainFraction);   // capped before buying the next one

            world.Run(100);
            Assert.Equal(1, Spawned(world, "musk"));
            Assert.Equal(990, pl.Res[PlayerState.Food]);   // no payment while capped

            pl.UnitLimit = 5;
            world.Step();   // cap raised: buys and starts the next unit
            Assert.Equal(980, pl.Res[PlayerState.Food]);
            Assert.Equal(20, pl.SpentOnUnits[PlayerState.Food]);
            Assert.True(centre.TrainFraction > 0);
            world.Run(31);
            Assert.Equal(2, Spawned(world, "musk"));
        }

        [Fact]
        public void CancelFiniteQueuedAndInProgressRefundsAndPreventsCompletion()
        {
            var (world, centre, musk) = Setup(food: 1000);
            var pl = world.Player(0);
            Assert.Equal(5, world.Train(centre, musk, 5));
            Assert.Equal(950, pl.Res[PlayerState.Food]);

            Assert.Equal(2, world.CancelTrain(centre, musk, 2));
            Assert.Equal(3, centre.Queued("musk"));
            Assert.Equal(970, pl.Res[PlayerState.Food]);
            Assert.Equal(70, pl.SpentOnUnits[PlayerState.Food]);   // script adds the refund to stat.resonunits

            world.Run(16);
            var progress = centre.TrainFraction;
            Assert.True(progress > 0 && progress < 1);

            Assert.Equal(1, world.CancelTrain(centre, musk));
            Assert.Equal(2, centre.Queued("musk"));
            Assert.Equal(progress, centre.TrainFraction);   // partial order keeps the head's progress (amount stays > 0)
            Assert.Equal(980, pl.Res[PlayerState.Food]);
            Assert.Equal(80, pl.SpentOnUnits[PlayerState.Food]);

            Assert.Equal(2, world.CancelTrain(centre, musk, 10));
            Assert.False(centre.Training);
            Assert.Equal(0, centre.Queued("musk"));
            Assert.Equal(1000, pl.Res[PlayerState.Food]);
            Assert.Equal(100, pl.SpentOnUnits[PlayerState.Food]);
            var units = world.Units.Count;
            world.Run(3 * World.TicksPerSecond);
            Assert.Equal(units, world.Units.Count);   // nothing finishes after cancellation
            Assert.Equal(0, world.CancelTrain(centre, musk));
        }

        [Fact]
        public void CancelInfiniteRefundsOnlyStartedUnitAndRemovesOrder()
        {
            var (world, centre, musk) = Setup(food: 200);
            var pl = world.Player(0);

            Assert.Equal(1, world.Train(centre, musk, ProductionOrder.Infinite));
            Assert.Equal(1, world.CancelTrain(centre, musk));   // progress 0: nothing was paid yet
            Assert.False(centre.Training);
            Assert.Equal(200, pl.Res[PlayerState.Food]);
            Assert.Equal(0, pl.SpentOnUnits[PlayerState.Food]);
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(0, Spawned(world, "musk"));

            Assert.Equal(1, world.Train(centre, musk, ProductionOrder.Infinite));
            world.Step();
            Assert.Equal(190, pl.Res[PlayerState.Food]);
            Assert.Equal(10, pl.SpentOnUnits[PlayerState.Food]);
            Assert.True(centre.TrainFraction > 0);
            Assert.Equal(1, world.CancelTrain(centre, musk));   // progress > 0: refunds the started unit and drops the order
            Assert.False(centre.Training);
            Assert.Equal(200, pl.Res[PlayerState.Food]);
            Assert.Equal(20, pl.SpentOnUnits[PlayerState.Food]);
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(0, Spawned(world, "musk"));
        }

        [Fact]
        public void ConvertingFiniteOrderToInfiniteRefundsQueuedUnitsAndKeepsHeadProgress()
        {
            var (world, centre, musk) = Setup(food: 1000);
            var pl = world.Player(0);
            Assert.Equal(4, world.Train(centre, musk, 4));
            world.Step();
            var progress = centre.TrainFraction;
            Assert.True(progress > 0);
            Assert.Equal(960, pl.Res[PlayerState.Food]);

            Assert.Equal(1, world.Train(centre, musk, ProductionOrder.Infinite));
            Assert.True(centre.IsInfinite("musk"));
            Assert.Equal(0, centre.Queued("musk"));
            Assert.Equal(990, pl.Res[PlayerState.Food]);   // 4 units ordered, head kept: 3 refunded (10 stays paid for the head)
            Assert.Equal(progress, centre.TrainFraction);
            Assert.Equal(70, pl.SpentOnUnits[PlayerState.Food]);   // 40 paid + 30 refunded (script adds refunds to the stat)

            world.Run(33);
            Assert.Equal(1, Spawned(world, "musk"));
            Assert.True(centre.IsInfinite("musk"));
            Assert.Equal(980, pl.Res[PlayerState.Food]);   // next unit paid when its progress started
        }

        [Theory]
        [InlineData(false, false, false, false, 1)]
        [InlineData(true, false, false, false, 5)]
        [InlineData(false, true, false, false, -1)]
        [InlineData(false, false, true, false, 1)]
        [InlineData(false, true, true, false, 100)]
        [InlineData(true, true, false, false, -5)]
        [InlineData(true, true, true, false, 100)]
        [InlineData(false, false, false, true, -1)]
        [InlineData(false, true, false, true, 1)]
        [InlineData(true, true, false, true, -5)]
        public void ModifierMappingMatchesEventUnitControl(bool shift, bool ctrl, bool alt, bool infiniteOnLeftClick, int expected)
        {
            Assert.Equal(expected, ProductionAmount.FromModifiers(shift, ctrl, alt, infiniteOnLeftClick));
            Assert.Equal(Math.Abs(expected), ProductionAmount.CancelCount(shift, ctrl, alt, infiniteOnLeftClick));
        }

        private static Dictionary<string, object?> Up(string id, int itype, double value, double time, int gold, bool enabled = true, int x = 0, int y = 0)
        {
            var s = new List<object?>(); while (s.Count < 20) s.Add("");
            var price = new List<object?> { 0, 0, 0, 0, gold, 0, 0 };
            return new Dictionary<string, object?>
            {
                ["id"] = id, ["itype"] = itype, ["value"] = value, ["level"] = 1, ["x"] = x, ["y"] = y, ["time"] = time,
                ["enabled"] = enabled, ["bindividual"] = false, ["price"] = price,
                ["iarrparam1"] = new List<object?> { 0, 0, 0 }, ["sarrparam2"] = s,
            };
        }

        [Fact]
        public void ResearchQueueStateAndCancellationRefundFullPriceAndFreeBusy()
        {
            var table = UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = new List<object?>
                {
                    Up("engaca.1", UpgradeType.Balloon, 1, 2, 100, x: 1, y: 2),
                    Up("engaca.2", UpgradeType.Balloon, 1, 2, 50, x: 2, y: 2),
                },
                ["upgradelinks"] = new List<object?>(),
                ["accesscontrol"] = new List<object?>(),
                ["enabled"] = new List<object?> { "musk" },
            });
            var world = new World(1);
            world.SetUpgrades(0, table, _ => null);
            var academy = world.Spawn(new UnitType { Sid = "engaca", MaxHp = 1000, IsBuilding = true, NoHungry = true }, 0, 0, 0);
            var pl = world.Player(0);
            pl.Res[PlayerState.Gold] = 200;

            Assert.True(world.Research(academy, "engaca.1"));
            Assert.True(world.Research(academy, "engaca.2"));
            Assert.Equal(50, pl.Res[PlayerState.Gold]);
            Assert.Equal(150, pl.SpentOnUpgrades[PlayerState.Gold]);
            Assert.True(academy.IsResearching);
            Assert.Equal("engaca.1", academy.ResearchHead);
            Assert.Equal(2, academy.QueuedResearch().Count());
            Assert.Equal(1, academy.ResearchQueued("engaca.2"));
            Assert.Equal(1, academy.ResearchPosition("engaca.2"));
            Assert.Contains("engaca.1", pl.UpgradesBusy);
            Assert.Contains("engaca.2", pl.UpgradesBusy);

            world.Run(2 * World.TicksPerSecond);
            Assert.True(academy.ResearchFraction > 0);
            Assert.True(world.CancelResearch(academy, "engaca.1"));
            Assert.Equal(150, pl.Res[PlayerState.Gold]);   // full refund of the head
            Assert.Equal(50, pl.SpentOnUpgrades[PlayerState.Gold]);
            Assert.DoesNotContain("engaca.1", pl.UpgradesBusy);
            Assert.Equal("engaca.2", academy.ResearchHead);
            Assert.Equal(0, academy.ResearchPosition("engaca.2"));
            Assert.Equal(0f, academy.ResearchFraction);
            Assert.False(world.CancelResearch(academy, "engaca.1"));
            Assert.True(world.CanResearch(academy, "engaca.1"));

            world.Run(5 * World.TicksPerSecond);
            Assert.Contains("engaca.2", pl.UpgradesDone);
            Assert.DoesNotContain("engaca.1", pl.UpgradesDone);
            Assert.False(academy.IsResearching);
            Assert.DoesNotContain("engaca.2", pl.UpgradesBusy);
            Assert.Equal(50, pl.SpentOnUpgrades[PlayerState.Gold]);
        }

        [Fact]
        public void RuleAllowsEnabledUnitsAndPopulationLimitGateOrders()
        {
            var (world, centre, musk) = Setup(food: 1000);
            var pl = world.Player(0);
            pl.Res[PlayerState.Gold] = 100;

            var artillery = Soldier("cannon", Price(gold: 10));
            artillery.BArtillery = true;
            world.CannonMode = 1;
            Assert.Equal(0, world.Train(centre, artillery, 5));   // No Cannons/Towers/Walls lobby rule
            Assert.Equal(0, world.Train(centre, artillery, ProductionOrder.Infinite));
            world.CannonMode = 0;
            Assert.Equal(1, world.Train(centre, artillery, 1));

            var locked = Soldier("locked", Price(food: 5));
            world.SetUpgrades(0, UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = new List<object?>(), ["upgradelinks"] = new List<object?>(),
                ["accesscontrol"] = new List<object?>(), ["enabled"] = new List<object?> { "musk" },
            }), _ => null);
            Assert.Equal(0, world.Train(centre, locked, 5));   // not in the enabled unit list
            Assert.Equal(1000, pl.Res[PlayerState.Food]);

            pl.UnitLimit = 1;
            pl.Farm = 100;
            world.Spawn(musk, 0, 5, 5);   // fills the cap
            Assert.Equal(0, world.Train(centre, musk, 5));
            Assert.Equal(0, world.Train(centre, musk, ProductionOrder.Infinite));
            pl.UnitLimit = 5;
            Assert.Equal(2, world.Train(centre, musk, 2));
        }

        [Fact]
        public void DefaultSingleTrainOverloadKeepsChargingAtOrderAndQueueBehaviour()
        {
            var (world, centre, musk) = Setup(food: 15);
            var pl = world.Player(0);
            Assert.True(world.Train(centre, musk));
            Assert.Equal(5, pl.Res[PlayerState.Food]);
            Assert.Equal(1, centre.Queued("musk"));
            Assert.False(world.Train(centre, musk));   // 5 left, 10 price
            Assert.Equal(1, centre.Queued("musk"));
            Assert.Equal(5, pl.Res[PlayerState.Food]);
        }

        // ---- real data: panel grid metadata, requirements and save/replay ----

        private static readonly Dictionary<int, (GameData Data, Hussars.Sim.MapGen.GeneratedMap Map)> Cache =
            new Dictionary<int, (GameData, Hussars.Sim.MapGen.GeneratedMap)>();

        private static SkirmishSession NewGame(int seed = 1)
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
            for (var k = 0; k < 600; k++)
            {
                var angle = k * 2.4;
                var r = from + 0.8 * Math.Sqrt(k);
                float x = aroundX + (float)(r * Math.Cos(angle)), z = aroundZ + (float)(r * Math.Sin(angle));
                var check = game.CheckPlacement(type, x, z);
                if (check.Valid) return (check.X, check.Z);
            }
            throw new Xunit.Sdk.XunitException("no valid placement spot found");
        }

        [SkirmishFact]
        public void CountryRecordsExposeProduceAndUpgradeGridCellsInRecordOrder()
        {
            var install = InstallLocator.Find(null)!;
            var data = Cache.TryGetValue(1, out var cached) ? cached.Data : GameImporter.Import(install);
            var catalog = new TypeCatalog(data, "eng", Path.Combine(install.DataDir, "objects"));
            var ai = AiNation.FromScript(catalog.NationData.Country, sid => catalog.Has(sid) ? catalog.Get(sid) : null);

            var centreSlots = catalog.ProduceSlots("engcen");
            Assert.Contains(centreSlots, s => s.Sid == "peaeng" && s.X == 0 && s.Y == 0);
            Assert.Equal((0, 0), catalog.ProduceCell("engcen", "peaeng"));
            Assert.Null(catalog.ProduceCell("engcen", "not-a-unit"));
            Assert.Equal(Enumerable.Range(0, centreSlots.Count), centreSlots.Select(s => s.Index));

            var barracksSlots = catalog.ProduceSlots("engbar");
            Assert.NotEmpty(barracksSlots);
            foreach (var s in barracksSlots)
                Assert.Equal(ai.CellOf("engbar", s.Sid), (s.X, s.Y));
            Assert.Equal(barracksSlots.Select(s => s.Sid).OrderBy(x => x).ToList(), ai.Produces("engbar").OrderBy(x => x).ToList());

            var buildSlots = catalog.ProduceSlots("peaeng");
            var houseSlot = buildSlots.First(s => s.Sid == "enghou");
            Assert.Contains("engcen", houseSlot.Requirements);
            Assert.Equal(catalog.RequirementsOf("enghou"), houseSlot.Requirements);

            var hallUpgrades = catalog.UpgradesOf("engcen");
            Assert.NotEmpty(hallUpgrades);
            Assert.Contains(hallUpgrades, u => u.X == 2 && u.Y == 2);
            var first = hallUpgrades[0];
            Assert.Equal((first.X, first.Y), catalog.UpgradeCell(first.Id));
            Assert.Null(catalog.UpgradeCell("no.such.upgrade"));
        }

        [SkirmishFact]
        public void SessionAccessControlRequirementsGateBatchOrders()
        {
            var game = NewGame();
            var data = Cache[1].Data;
            var catalog = game.Types;
            var pl = game.World.Player(game.Human);
            for (var i = 1; i < PlayerState.Count; i++) pl.Res[i] = 100000;
            pl.Farm = 1000;

            // a real fixedproduce unit with accesscontrol requirements
            string? unitSid = null, producerSid = null;
            foreach (var producerObj in catalog.NationData.Objects.Where(o => o.IsBuilding))
            {
                foreach (var slot in catalog.ProduceSlots(producerObj.Sid))
                {
                    if (catalog.RequirementsOf(slot.Sid).Length == 0) continue;
                    if (!catalog.Has(slot.Sid)) continue;
                    var type = catalog.Get(slot.Sid);
                    if (type.IsBuilding) continue;
                    unitSid = slot.Sid; producerSid = producerObj.Sid; break;
                }
                if (unitSid != null) break;
            }
            if (unitSid == null || producerSid == null) throw new Xunit.Sdk.XunitException("no fixedproduce unit with accesscontrol requirements found for eng");
            var enabled = new List<object?>(catalog.Upgrades.EnabledUnits.Cast<object?>());
            if (!enabled.Contains(unitSid)) enabled.Add(unitSid);
            var country = new Dictionary<string, object?>(catalog.NationData.Country) { ["enabled"] = enabled };
            game.World.SetUpgrades(game.Human, UpgradeTable.FromScript(country), sid => catalog.Has(sid) ? catalog.Get(sid) : null);
            var producer = game.World.Spawn(catalog.Get(producerSid), game.Human, 20, 20);
            var before = pl.Res.ToArray();
            Assert.Equal(0, game.Train(producer, unitSid, 5));
            Assert.Equal(before, pl.Res);   // requirements failed: nothing charged
            Assert.Contains(game.Log, l => l.Contains("|T|") && l.Contains("|" + unitSid + "|5"));

            foreach (var req in catalog.RequirementsOf(unitSid))
            {
                if (catalog.Has(req)) game.World.Spawn(catalog.Get(req), game.Human, 30, 30);
                else pl.UpgradesDone.Add(req);
            }
            Assert.True(game.Train(producer, unitSid, 5) > 0);
            Assert.True(producer.Queued(unitSid) > 0);
        }

        [SkirmishFact]
        public void BatchCancelAndInfiniteOrdersReplayFromTheSaveLog()
        {
            var install = InstallLocator.Find(null)!;
            var data = Cache.TryGetValue(1, out var cached) ? cached.Data : GameImporter.Import(install);
            var game = NewGame(1);
            var mine = game.World.Units.Where(u => u.Player == game.Human).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];
            var (px, pz) = FindValidSpot(game, game.Centre, sx, sz, 6);
            var site = game.Build(game.Centre.Sid, px, pz, mine);
            Assert.NotNull(site);
            game.Advance(130);
            Assert.True(site!.Built);

            Assert.True(game.Train(site, game.Peasant.Sid));          // old-format T line
            Assert.Equal(5, game.Train(site, game.Peasant.Sid, 5));   // batch T line with amount
            game.Advance(1);
            Assert.True(game.CancelTrain(site, game.Peasant.Sid, 2) > 0);   // C line
            game.Advance(1);
            Assert.Equal(1, game.Train(site, game.Peasant.Sid, ProductionAmount.Infinite));
            game.Advance(1);
            Assert.True(game.CancelTrain(site, game.Peasant.Sid, ProductionAmount.CancelCount(false, true, false)) > 0);
            game.Advance(2);

            var path = Path.Combine(Path.GetTempPath(), "hussars-production-test.hsav");
            SkirmishSave.Of(game, "production").Write(path);
            var save = SkirmishSave.Read(path)!;
            var again = save.Restore(install, data, out var matches, game.Map);
            File.Delete(path);
            Assert.True(matches);
            Assert.Equal(game.World.Checksum(), again.World.Checksum());
            Assert.Equal(game.Log, again.Log);
            Assert.Contains(game.Log, l => l.Contains("|T|") && l.Contains("|" + game.Peasant.Sid + "|5"));
            Assert.Contains(game.Log, l => l.Contains("|T|") && l.Contains("|" + game.Peasant.Sid + "|-1"));
            Assert.Contains(game.Log, l => l.Contains("|C|"));
        }

        [SkirmishFact]
        public void SessionResearchCancelIsLoggedAndRefunds()
        {
            var game = NewGame(1);
            var catalog = game.Types;
            var pl = game.World.Player(game.Human);
            for (var i = 1; i < PlayerState.Count; i++) pl.Res[i] = 100000;
            var academy = game.World.Spawn(catalog.Get("engaca"), game.Human, 20, 20);
            var up = catalog.UpgradesOf("engaca").FirstOrDefault(u => u.Enabled && !u.Individual);
            Assert.NotNull(up);
            var before = pl.Res.ToArray();
            Assert.True(game.Research(academy, up!.Id));
            Assert.True(game.CancelResearch(academy, up.Id));
            Assert.Equal(before, pl.Res);
            Assert.Contains(game.Log, l => l.Contains("|R|") && l.Contains(up.Id));
            Assert.Contains(game.Log, l => l.Contains("|U|") && l.Contains(up.Id));
            Assert.False(game.CancelResearch(academy, up.Id));
        }
    }
}
