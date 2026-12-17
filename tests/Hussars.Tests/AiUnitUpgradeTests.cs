using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiUnitUpgradeTests
    {
        private static int[] Cost(int food = 0, int gold = 0, int wood = 0, int stone = 0, int iron = 0, int coal = 0) =>
            new[] { 0, food, wood, stone, gold, iron, coal };

        private static UnitType PeasantType(string cid = "eng") => new UnitType
        {
            Sid = "pea" + cid, MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f,
            Price = new int[PlayerState.Count],
        };

        private static UnitType UnitTypeOf(string sid, int[]? price = null) => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 1.2f, Price = price ?? new int[PlayerState.Count],
        };

        private static UnitType BuildingType(string sid) => new UnitType
        {
            Sid = sid, MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, Price = new int[PlayerState.Count],
        };

        private static Dictionary<string, object?> UpRecord(string id, int food = 0, int gold = 0, int wood = 0, int stone = 0,
            int iron = 0, int coal = 0, bool enabled = true, bool individual = false) => new Dictionary<string, object?>
        {
            ["id"] = id, ["itype"] = UpgradeType.Shield, ["value"] = 1, ["level"] = 1, ["time"] = 0.01,
            ["enabled"] = enabled, ["bindividual"] = individual,
            ["price"] = Cost(food, gold, wood, stone, iron, coal).Select(x => (object?)x).ToList(),
            ["iarrparam1"] = new List<object?>(),
            ["sarrparam2"] = new List<object?>(),
        };

        private static UpgradeTable Table(List<Dictionary<string, object?>> records, List<(string From, string To)>? links = null, IEnumerable<string>? enabled = null) =>
            UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = records.Cast<object?>().ToList(),
                ["upgradelinks"] = (links ?? new List<(string, string)>()).Select(l => (object?)new List<object?> { l.From, l.To }).ToList(),
                ["accesscontrol"] = new List<object?>(),
                ["enabled"] = (enabled ?? Array.Empty<string>()).Select(s => (object?)s).ToList(),
            });

        private static void AddChain(List<Dictionary<string, object?>> records, List<(string From, string To)> links,
            string cid, string place, string unitSid, int node, int levels,
            int food = 0, int gold = 0, int wood = 0, int stone = 0, int iron = 0, int coal = 0, bool allEnabled = false)
        {
            for (var i = 1; i <= levels; i++)
            {
                var id = $"{cid}{place}.{unitSid}.{node}.{i}";
                records.Add(UpRecord(id, food, gold, wood, stone, iron, coal, enabled: allEnabled || i == 1));
                if (i > 1) links.Add(($"{cid}{place}.{unitSid}.{node}.{i - 1}", id));
            }
        }

        private static string Mil1(string cid) => (cid is "rus" or "ukr" ? "rus" : cid is "tur" or "alg" ? "tur" : "eur") + "mil.1";
        private static string Mil2(string cid) => (cid is "rus" or "ukr" ? "rus" : cid is "tur" or "alg" ? "tur" : "eur") + "mil.2";

        private static (World World, EconomyAi Ai, PlayerState Pl, Dictionary<string, UnitType> Types) Create(
            string cid, UpgradeTable? table, IEnumerable<UnitType> types, IEnumerable<(string Sid, int Role)> roles,
            AiDifficulty difficulty = AiDifficulty.Hard, int startResources = 0,
            IEnumerable<(string Producer, string[] Units)>? fixedProduce = null)
        {
            var map = types.ToDictionary(t => t.Sid, t => t);
            var pea = PeasantType(cid);
            if (!map.ContainsKey(pea.Sid)) map[pea.Sid] = pea;
            var roleList = new List<(string Sid, int Role)> { (pea.Sid, AiRole.Peasant) };
            roleList.AddRange(roles);
            var country = new Dictionary<string, object?>
            {
                ["members"] = roleList.Select(r => (object?)r.Sid).ToList(),
                ["membersairole"] = roleList.Select(r => (object?)r.Role).ToList(),
            };
            if (fixedProduce != null)
                country["fixedproduce"] = fixedProduce.Select(fp => (object?)new Dictionary<string, object?>
                {
                    ["id"] = fp.Producer,
                    ["build"] = fp.Units.Select(u => (object?)new Dictionary<string, object?>
                    {
                        ["id"] = u, ["x"] = 0L, ["y"] = 0L,
                    }).ToList(),
                }).ToList();
            var nation = AiNation.FromScript(country, sid => map.TryGetValue(sid, out var t) ? t : null);
            var world = new World(1);
            if (table != null) world.SetUpgrades(1, table, sid => map.TryGetValue(sid, out var t) ? t : null);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 10000000;
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), difficulty, startResources);
            return (world, ai, pl, map);
        }

        private static int MaxDone(PlayerState pl, string prefix)
        {
            var n = 0;
            while (pl.UpgradesDone.Contains(prefix + (n + 1))) n++;
            return n;
        }

        private static void Cycle(EconomyAi ai, World world, int cycles = 1)
        {
            for (var i = 0; i < cycles; i++) { ai.Think(); world.Run(2 * World.TicksPerSecond); }
        }

        private static void GrantDone(PlayerState pl, params string[] ids)
        {
            foreach (var id in ids) pl.UpgradesDone.Add(id);
        }

        [Fact]
        public void UnitGradeCostRequiresAllResourcesPlusAiReserveButChargesBasePrice()
        {
            var bar = BuildingType("engbar");
            var pike = UnitTypeOf("pikeman");
            var records = new List<Dictionary<string, object?>>();
            AddChain(records, new List<(string, string)>(), "eng", "bar", "pikeman", 1, 1, food: 200, gold: 50, iron: 10);
            var table = Table(records);
            var (world, ai, pl, _) = Create("eng", table, new[] { bar, pike }, new[] { ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17) });
            world.Spawn(bar, 1, 0, 0);
            for (var i = 0; i < 11; i++) world.Spawn(pike, 1, 2 + i * 0.2f, 0);

            pl.Res[PlayerState.Food] = 1299; pl.Res[PlayerState.Gold] = 200; pl.Res[PlayerState.Iron] = 10;
            pl.Res[PlayerState.Wood] = pl.Res[PlayerState.Stone] = pl.Res[PlayerState.Coal] = 0;
            ai.Think();
            Assert.DoesNotContain("engbar.pikeman.1.1", pl.UpgradesBusy);   // 1299 < 200 + 1100 reserve

            pl.Res[PlayerState.Food] = 1300; pl.Res[PlayerState.Gold] = 199;
            ai.Think();
            Assert.DoesNotContain("engbar.pikeman.1.1", pl.UpgradesBusy);   // 199 < 50 + 150 reserve

            pl.Res[PlayerState.Food] = 1300; pl.Res[PlayerState.Gold] = 200; pl.Res[PlayerState.Iron] = 9;
            ai.Think();
            Assert.DoesNotContain("engbar.pikeman.1.1", pl.UpgradesBusy);   // all resources must cover the price

            pl.Res[PlayerState.Iron] = 10;
            ai.Think();
            Assert.Contains("engbar.pikeman.1.1", pl.UpgradesBusy);
            Assert.Equal(1100, pl.Res[PlayerState.Food]);   // base 200 charged, +1100 is only the AI check reserve
            Assert.Equal(150, pl.Res[PlayerState.Gold]);    // base 50 charged, +150 is only the AI check reserve
            Assert.Equal(0, pl.Res[PlayerState.Iron]);

            var cheapRecords = new List<Dictionary<string, object?>>();
            AddChain(cheapRecords, new List<(string, string)>(), "eng", "bar", "pikeman", 1, 1, gold: 50);
            var (w2, ai2, pl2, _) = Create("eng", Table(cheapRecords), new[] { bar, pike }, new[] { ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17) });
            w2.Spawn(bar, 1, 0, 0);
            for (var i = 0; i < 11; i++) w2.Spawn(pike, 1, 2 + i * 0.2f, 0);
            pl2.Res[PlayerState.Food] = pl2.Res[PlayerState.Wood] = pl2.Res[PlayerState.Stone] = pl2.Res[PlayerState.Iron] = pl2.Res[PlayerState.Coal] = 0;
            pl2.Res[PlayerState.Gold] = 199;
            ai2.Think();
            Assert.DoesNotContain("engbar.pikeman.1.1", pl2.UpgradesBusy);
            pl2.Res[PlayerState.Gold] = 200;
            ai2.Think();
            Assert.Contains("engbar.pikeman.1.1", pl2.UpgradesBusy);   // zero-cost resources add no reserve
            Assert.Equal(0, pl2.Res[PlayerState.Food]);
            Assert.Equal(150, pl2.Res[PlayerState.Gold]);
        }

        [Fact]
        public void DifficultyCapsPikeGradesFromMakeUpgrades()
        {
            var bar = BuildingType("engbar");
            var pike = UnitTypeOf("pikeman");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "bar", "pikeman", 1, 3);
            AddChain(records, links, "eng", "bar", "pikeman", 2, 3);
            var table = Table(records, links);

            foreach (var (difficulty, attackCap, defenceCap) in new[] { (AiDifficulty.Easy, 1, 2), (AiDifficulty.Hard, 2, 2) })
            {
                var (world, ai, pl, _) = Create("eng", table, new[] { bar, pike },
                    new[] { ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17) }, difficulty);
                world.Spawn(bar, 1, 0, 0);
                world.Spawn(bar, 1, 3, 0);
                for (var i = 0; i < 11; i++) world.Spawn(pike, 1, 6 + i * 0.2f, 0);

                Cycle(ai, world, 5);
                Assert.Equal(attackCap, MaxDone(pl, "engbar.pikeman.1."));
                Assert.Equal(defenceCap, MaxDone(pl, "engbar.pikeman.2."));
                Assert.DoesNotContain($"engbar.pikeman.1.{attackCap + 1}", pl.UpgradesBusy);
                Assert.DoesNotContain($"engbar.pikeman.2.{defenceCap + 1}", pl.UpgradesBusy);
            }
        }

        [Fact]
        public void PikeCountThresholdUsesLowerBarForTurkeyAndAlgeriaAndOfficerProducedUnlocksBeyondThree()
        {
            foreach (var cid in new[] { "alg", "tur" })
            {
                var barSid = cid + "bar";
                var bar = BuildingType(barSid);
                var pike = UnitTypeOf("pikeman");
                var officer = UnitTypeOf("officer");
                var records = new List<Dictionary<string, object?>>();
                var links = new List<(string, string)>();
                AddChain(records, links, cid, "bar", "pikeman", 1, 4, allEnabled: true);
                AddChain(records, links, cid, "bar", "pikeman", 2, 4, allEnabled: true);
                var table = Table(records, links);
                var (world, ai, pl, _) = Create(cid, table, new[] { bar, pike, officer },
                    new[] { (barSid, AiRole.Barracks17), ("pikeman", AiRole.Infantry17), ("officer", AiRole.Officer17) });
                world.Spawn(bar, 1, 0, 0);
                world.Spawn(bar, 1, 3, 0);
                for (var i = 0; i < 20; i++) world.Spawn(pike, 1, 6 + i * 0.1f, 0);
                GrantDone(pl, Enumerable.Range(1, 3).SelectMany(l => new[] { $"{cid}bar.pikeman.1.{l}", $"{cid}bar.pikeman.2.{l}" }).ToArray());

                ai.Think();
                Assert.DoesNotContain($"{cid}bar.pikeman.1.4", pl.UpgradesBusy);
                Assert.DoesNotContain($"{cid}bar.pikeman.2.4", pl.UpgradesBusy);

                world.Spawn(officer, 1, 20, 0);
                world.Spawn(officer, 1, 21, 0);
                ai.Think();
                Assert.Contains($"{cid}bar.pikeman.1.4", pl.UpgradesBusy);
                Assert.Contains($"{cid}bar.pikeman.2.4", pl.UpgradesBusy);
            }

            var engBar = BuildingType("engbar");
            var engPike = UnitTypeOf("pikeman");
            var engOfficer = UnitTypeOf("officer");
            var engRecords = new List<Dictionary<string, object?>>();
            var engLinks = new List<(string, string)>();
            AddChain(engRecords, engLinks, "eng", "bar", "pikeman", 1, 4, allEnabled: true);
            AddChain(engRecords, engLinks, "eng", "bar", "pikeman", 2, 4, allEnabled: true);
            var engTable = Table(engRecords, engLinks);
            var (engWorld, engAi, eng, _) = Create("eng", engTable, new[] { engBar, engPike, engOfficer },
                new[] { ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17), ("officer", AiRole.Officer17) });
            engWorld.Spawn(engBar, 1, 0, 0);
            engWorld.Spawn(engBar, 1, 3, 0);
            for (var i = 0; i < 20; i++) engWorld.Spawn(engPike, 1, 6 + i * 0.1f, 0);
            GrantDone(eng, Enumerable.Range(1, 3).SelectMany(l => new[] { $"engbar.pikeman.1.{l}", $"engbar.pikeman.2.{l}" }).ToArray());
            engAi.Think();
            Assert.DoesNotContain("engbar.pikeman.1.4", eng.UpgradesBusy);   // England still needs 40 pikes
        }

        [Fact]
        public void MusketeerGradesTriggerAt21OrMillionsAndCapAt4And3()
        {
            var bar = BuildingType("engbar");
            var musk = UnitTypeOf("musketeer");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "bar", "musketeer", 1, 5);
            AddChain(records, links, "eng", "bar", "musketeer", 2, 4);
            var table = Table(records, links);

            var (world, ai, pl, _) = Create("eng", table, new[] { bar, musk }, new[] { ("musketeer", AiRole.Musketeer17) });
            world.Spawn(bar, 1, 0, 0);
            world.Spawn(bar, 1, 3, 0);
            for (var i = 0; i < 21; i++) world.Spawn(musk, 1, 6 + i * 0.1f, 0);
            Cycle(ai, world, 5);
            Assert.Equal(4, MaxDone(pl, "engbar.musketeer.1."));
            Assert.Equal(3, MaxDone(pl, "engbar.musketeer.2."));
            Assert.DoesNotContain("engbar.musketeer.1.5", pl.UpgradesBusy);
            Assert.DoesNotContain("engbar.musketeer.2.4", pl.UpgradesBusy);

            var (w20, ai20, pl20, _) = Create("eng", table, new[] { bar, musk }, new[] { ("musketeer", AiRole.Musketeer17) });
            w20.Spawn(bar, 1, 0, 0);
            w20.Spawn(bar, 1, 3, 0);
            for (var i = 0; i < 20; i++) w20.Spawn(musk, 1, 6 + i * 0.1f, 0);
            ai20.Think();
            Assert.DoesNotContain("engbar.musketeer.1.1", pl20.UpgradesBusy);
            Assert.DoesNotContain("engbar.musketeer.2.1", pl20.UpgradesBusy);

            var (worldM, aiM, plM, _) = Create("eng", table, new[] { bar, musk }, new[] { ("musketeer", AiRole.Musketeer17) }, startResources: 3);
            worldM.Spawn(bar, 1, 0, 0);
            worldM.Spawn(bar, 1, 3, 0);
            aiM.Think();
            Assert.Contains("engbar.musketeer.1.1", plM.UpgradesBusy);
            Assert.Contains("engbar.musketeer.2.1", plM.UpgradesBusy);
        }

        [Fact]
        public void QuickShotNeeds21ProducedAndUnlocksSecond()
        {
            var aca = BuildingType("engaca");
            var musk = UnitTypeOf("musketeer");
            var drag18 = UnitTypeOf("dragoon18");
            var records = new List<Dictionary<string, object?>> { UpRecord("engaca.31"), UpRecord("engaca.33", enabled: false) };
            var table = Table(records, new List<(string, string)> { ("engaca.31", "engaca.33") });

            var (world, ai, pl, _) = Create("eng", table, new[] { aca, musk }, new[] { ("musketeer", AiRole.Musketeer17) });
            world.Spawn(aca, 1, 0, 0);
            for (var i = 0; i < 21; i++) world.Spawn(musk, 1, 4 + i * 0.1f, 0);
            ai.Think();
            Assert.Contains("engaca.31", pl.UpgradesBusy);
            Assert.DoesNotContain("engaca.33", pl.UpgradesBusy);
            world.Run(2 * World.TicksPerSecond);
            ai.Think();
            Assert.Contains("engaca.33", pl.UpgradesBusy);

            var (w20, ai20, pl20, _) = Create("eng", table, new[] { aca, musk }, new[] { ("musketeer", AiRole.Musketeer17) });
            w20.Spawn(aca, 1, 0, 0);
            for (var i = 0; i < 20; i++) w20.Spawn(musk, 1, 4 + i * 0.1f, 0);
            ai20.Think();
            Assert.DoesNotContain("engaca.31", pl20.UpgradesBusy);

            var (wD, aiD, plD, _) = Create("eng", table, new[] { aca, drag18 }, new[] { ("dragoon18", AiRole.Dragoon18) });
            wD.Spawn(aca, 1, 0, 0);
            for (var i = 0; i < 21; i++) wD.Spawn(drag18, 1, 4 + i * 0.1f, 0);
            aiD.Think();
            Assert.Contains("engaca.31", plD.UpgradesBusy);
        }

        [Fact]
        public void ArcherAttackNeeds36ProducedAndPikeLevelsAndNeverResearchesDefence()
        {
            var bar = BuildingType("engbar");
            var pike = UnitTypeOf("pikeman");
            var archer = UnitTypeOf("archer");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "bar", "archer", 1, 2, allEnabled: true);
            AddChain(records, links, "eng", "bar", "archer", 2, 1, allEnabled: true);
            var table = Table(records, links);
            var pikeLevels = Enumerable.Range(1, 3).SelectMany(l => new[] { $"engbar.pikeman.1.{l}", $"engbar.pikeman.2.{l}" }).ToArray();

            var (world, ai, pl, _) = Create("eng", table, new[] { bar, pike, archer },
                new[] { ("pikeman", AiRole.Infantry17), ("archer", AiRole.Archer) });
            world.Spawn(bar, 1, 0, 0);
            world.Spawn(bar, 1, 3, 0);
            for (var i = 0; i < 36; i++) world.Spawn(archer, 1, 6 + i * 0.1f, 0);
            GrantDone(pl, pikeLevels);
            ai.Think();
            Assert.Contains("engbar.archer.1.1", pl.UpgradesBusy);
            Assert.DoesNotContain("engbar.archer.2.1", pl.UpgradesBusy);

            var (wLow, aiLow, plLow, _) = Create("eng", table, new[] { bar, pike, archer },
                new[] { ("pikeman", AiRole.Infantry17), ("archer", AiRole.Archer) });
            wLow.Spawn(bar, 1, 0, 0);
            for (var i = 0; i < 36; i++) wLow.Spawn(archer, 1, 6 + i * 0.1f, 0);
            GrantDone(plLow, Enumerable.Range(1, 2).SelectMany(l => new[] { $"engbar.pikeman.1.{l}", $"engbar.pikeman.2.{l}" }).ToArray());
            aiLow.Think();
            Assert.DoesNotContain("engbar.archer.1.1", plLow.UpgradesBusy);
        }

        [Fact]
        public void ArtilleryUnitGradesNeedHorseStoneAndArtDepot()
        {
            var art = BuildingType("engart");
            var howitzer = UnitTypeOf("howitzer");
            var cannon = UnitTypeOf("cannon");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "art", "howitzer", 2, 1, allEnabled: true);
            AddChain(records, links, "eng", "art", "cannon", 2, 1, allEnabled: true);
            var table = Table(records, links);

            var (world, ai, pl, _) = Create("eng", table, new[] { art, howitzer, cannon },
                new[] { ("engart", AiRole.ArtDepot), ("howitzer", AiRole.Howitzer), ("cannon", AiRole.Cannon) });
            world.Spawn(art, 1, 0, 0);
            world.Spawn(art, 1, 3, 0);
            GrantDone(pl, "engbla.3", "engaca.23");
            ai.Think();
            Assert.Contains("engart.howitzer.2.1", pl.UpgradesBusy);
            Assert.Contains("engart.cannon.2.1", pl.UpgradesBusy);

            var (wNoStone, aiNoStone, plNoStone, _) = Create("eng", table, new[] { art, howitzer, cannon },
                new[] { ("engart", AiRole.ArtDepot), ("howitzer", AiRole.Howitzer), ("cannon", AiRole.Cannon) });
            wNoStone.Spawn(art, 1, 0, 0);
            GrantDone(plNoStone, "engbla.3");
            aiNoStone.Think();
            Assert.DoesNotContain("engart.howitzer.2.1", plNoStone.UpgradesBusy);

            var (wNoHorse, aiNoHorse, plNoHorse, _) = Create("eng", table, new[] { art, howitzer, cannon },
                new[] { ("engart", AiRole.ArtDepot), ("howitzer", AiRole.Howitzer), ("cannon", AiRole.Cannon) });
            wNoHorse.Spawn(art, 1, 0, 0);
            GrantDone(plNoHorse, "engaca.23");
            aiNoHorse.Think();
            Assert.DoesNotContain("engart.howitzer.2.1", plNoHorse.UpgradesBusy);
        }

        private static (World World, EconomyAi Ai, PlayerState Pl) CavWorld(
            string cid, string cavSid, int cavRole, int produced, UpgradeTable table,
            AiDifficulty difficulty = AiDifficulty.Hard, bool horse = false, string[]? done = null)
        {
            var stable = BuildingType(cid + "sta");
            var cav = UnitTypeOf(cavSid);
            var (world, ai, pl, _) = Create(cid, table, new[] { stable, cav },
                new[] { (cid + "sta", AiRole.Stable), (cavSid, cavRole) }, difficulty);
            pl.UpgradesDone.Add(Mil1(cid));
            if (horse) pl.UpgradesDone.Add(cid + "bla.3");
            foreach (var id in done ?? Array.Empty<string>()) pl.UpgradesDone.Add(id);
            world.Spawn(stable, 1, 0, 0);
            world.Spawn(stable, 1, 3, 0);
            for (var i = 0; i < produced; i++) world.Spawn(cav, 1, 6 + i * 0.1f, 0);
            return (world, ai, pl);
        }

        [Fact]
        public void Cavalry17GradesFollowEuropeHorseAndDifficultyCaps()
        {
            var reiterRecords = new List<Dictionary<string, object?>>();
            var reiterLinks = new List<(string, string)>();
            AddChain(reiterRecords, reiterLinks, "eng", "sta", "reiter", 1, 4, allEnabled: true);
            AddChain(reiterRecords, reiterLinks, "eng", "sta", "reiter", 2, 6, allEnabled: true);
            var reiterTable = Table(reiterRecords, reiterLinks);

            // Europe before horse: reiter both capped at min(3, maxLevelAtt - 1) = 3, and needs > 5 produced.
            var reiterDone3 = new[] { "engsta.reiter.1.1", "engsta.reiter.1.2", "engsta.reiter.1.3", "engsta.reiter.2.1", "engsta.reiter.2.2", "engsta.reiter.2.3" };
            var pre = CavWorld("eng", "reiter", AiRole.Reitar, 6, reiterTable, done: reiterDone3);
            pre.Ai.Think();
            Assert.DoesNotContain("engsta.reiter.1.4", pre.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.reiter.2.4", pre.Pl.UpgradesBusy);

            var pre5 = CavWorld("eng", "reiter", AiRole.Reitar, 5, reiterTable);
            pre5.Ai.Think();
            Assert.DoesNotContain("engsta.reiter.1.1", pre5.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.reiter.2.1", pre5.Pl.UpgradesBusy);

            // After horse: reiter attack capped at 3 and defence at min(5, maxLevelAtt - 1) = 5.
            var postDone = reiterDone3.Concat(new[] { "engsta.reiter.2.4", "engsta.reiter.2.5" }).ToArray();
            var post = CavWorld("eng", "reiter", AiRole.Reitar, 6, reiterTable, horse: true, done: postDone);
            post.Ai.Think();
            Assert.DoesNotContain("engsta.reiter.1.4", post.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.reiter.2.6", post.Pl.UpgradesBusy);

            var fresh = CavWorld("eng", "reiter", AiRole.Reitar, 6, reiterTable, horse: true);
            fresh.Ai.Think();
            Assert.Contains("engsta.reiter.1.1", fresh.Pl.UpgradesBusy);
            Assert.Contains("engsta.reiter.2.1", fresh.Pl.UpgradesBusy);

            // UniqCav17 (the role chosen when a nation has no reiter): no European pre-horse grades; after horse, attack
            // goes to maxLevelAtt and defence to maxLevelDef (capped 2/3 on Normal by the request-time difficulty caps).
            var uniqRecords = new List<Dictionary<string, object?>>();
            var uniqLinks = new List<(string, string)>();
            AddChain(uniqRecords, uniqLinks, "eng", "sta", "wingedhussar", 1, 6, allEnabled: true);
            AddChain(uniqRecords, uniqLinks, "eng", "sta", "wingedhussar", 2, 6, allEnabled: true);
            var uniqTable = Table(uniqRecords, uniqLinks);
            var uniqPre = CavWorld("eng", "wingedhussar", AiRole.UniqCav17, 6, uniqTable);
            uniqPre.Ai.Think();
            Assert.DoesNotContain("engsta.wingedhussar.1.1", uniqPre.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.wingedhussar.2.1", uniqPre.Pl.UpgradesBusy);

            var uniqNormal = CavWorld("eng", "wingedhussar", AiRole.UniqCav17, 6, uniqTable, AiDifficulty.Normal, horse: true,
                done: new[] { "engsta.wingedhussar.1.1", "engsta.wingedhussar.1.2", "engsta.wingedhussar.2.1", "engsta.wingedhussar.2.2", "engsta.wingedhussar.2.3" });
            uniqNormal.Ai.Think();
            Assert.DoesNotContain("engsta.wingedhussar.1.3", uniqNormal.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.wingedhussar.2.4", uniqNormal.Pl.UpgradesBusy);

            var uniqFreshRecords = new List<Dictionary<string, object?>>();
            var uniqFreshLinks = new List<(string, string)>();
            AddChain(uniqFreshRecords, uniqFreshLinks, "eng", "sta", "wingedhussar", 1, 6);
            AddChain(uniqFreshRecords, uniqFreshLinks, "eng", "sta", "wingedhussar", 2, 6);
            var uniqFresh = CavWorld("eng", "wingedhussar", AiRole.UniqCav17, 6, Table(uniqFreshRecords, uniqFreshLinks), horse: true);
            uniqFresh.Ai.Think();
            Assert.Contains("engsta.wingedhussar.1.1", uniqFresh.Pl.UpgradesBusy);
            Assert.Contains("engsta.wingedhussar.2.1", uniqFresh.Pl.UpgradesBusy);

            // Non-Europe: no pre-horse grades; request caps 0/0 on Easy, 2/3 on Normal, 7/7 on Hard.
            var turRecords = new List<Dictionary<string, object?>>();
            var turLinks = new List<(string, string)>();
            AddChain(turRecords, turLinks, "tur", "sta", "reiter", 1, 3, allEnabled: true);
            AddChain(turRecords, turLinks, "tur", "sta", "reiter", 2, 4, allEnabled: true);
            var turTable = Table(turRecords, turLinks);
            var turPre = CavWorld("tur", "reiter", AiRole.Reitar, 6, turTable);
            turPre.Ai.Think();
            Assert.DoesNotContain("tursta.reiter.1.1", turPre.Pl.UpgradesBusy);

            var turEasy = CavWorld("tur", "reiter", AiRole.Reitar, 6, turTable, AiDifficulty.Easy, horse: true);
            turEasy.Ai.Think();
            Assert.DoesNotContain("tursta.reiter.1.1", turEasy.Pl.UpgradesBusy);
            Assert.DoesNotContain("tursta.reiter.2.1", turEasy.Pl.UpgradesBusy);

            var turNormal = CavWorld("tur", "reiter", AiRole.Reitar, 6, turTable, AiDifficulty.Normal, horse: true,
                done: new[] { "tursta.reiter.1.1", "tursta.reiter.1.2", "tursta.reiter.2.1", "tursta.reiter.2.2", "tursta.reiter.2.3" });
            turNormal.Ai.Think();
            Assert.DoesNotContain("tursta.reiter.1.3", turNormal.Pl.UpgradesBusy);
            Assert.DoesNotContain("tursta.reiter.2.4", turNormal.Pl.UpgradesBusy);

            var turHard = CavWorld("tur", "reiter", AiRole.Reitar, 6, turTable, horse: true);
            turHard.Ai.Think();
            Assert.Contains("tursta.reiter.1.1", turHard.Pl.UpgradesBusy);
            Assert.Contains("tursta.reiter.2.1", turHard.Pl.UpgradesBusy);
        }

        private static (World World, EconomyAi Ai, PlayerState Pl) Inf18World(
            string cid, string infSid, int infRole, string cavSid, int cavRole, UpgradeTable table,
            int infCount, int cavCount, bool century, bool food250, bool barracks18Role,
            AiDifficulty difficulty = AiDifficulty.Hard)
        {
            var ba2 = BuildingType(cid + "ba2");
            var sta = BuildingType(cid + "sta");
            var inf = UnitTypeOf(infSid);
            var cav = UnitTypeOf(cavSid);
            var roles = new List<(string Sid, int Role)>
            {
                (cid + "sta", AiRole.Stable), (infSid, infRole), (cavSid, cavRole),
            };
            if (barracks18Role) roles.Add((cid + "ba2", AiRole.Barracks18));
            var (world, ai, pl, _) = Create(cid, table, new[] { ba2, sta, inf, cav }, roles, difficulty);
            pl.UpgradesDone.Add(Mil1(cid));
            if (century) pl.UpgradesDone.Add(cid + "cen.1");
            if (food250) pl.UpgradesDone.Add(Mil2(cid));
            world.Spawn(ba2, 1, 0, 0);
            world.Spawn(ba2, 1, 0, 3);
            world.Spawn(sta, 1, 4, 0);
            world.Spawn(sta, 1, 4, 3);
            for (var i = 0; i < infCount; i++) world.Spawn(inf, 1, 10 + i * 0.1f, 0);
            for (var i = 0; i < cavCount; i++) world.Spawn(cav, 1, 10 + i * 0.1f, 3);
            return (world, ai, pl);
        }

        private static UpgradeTable CenturyTable(string cid, bool allEnabled)
        {
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, cid, "ba2", "musketeer18", 1, 2, allEnabled: allEnabled);
            AddChain(records, links, cid, "ba2", "musketeer18", 2, 2, allEnabled: allEnabled);
            AddChain(records, links, cid, "sta", "dragoon18", 1, 2, allEnabled: allEnabled);
            AddChain(records, links, cid, "sta", "dragoon18", 2, 3, allEnabled: allEnabled);
            return Table(records, links);
        }

        [Fact]
        public void CenturyInfantryAndCavalryGradesNeedCenturyFood250CountsAndBarracks18()
        {
            var table = CenturyTable("eng", allEnabled: false);
            var noCentury = Inf18World("eng", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                table, 41, 41, century: false, food250: true, barracks18Role: true);
            noCentury.Ai.Think();
            Assert.DoesNotContain("engba2.musketeer18.1.1", noCentury.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.dragoon18.1.1", noCentury.Pl.UpgradesBusy);

            var noFood250 = Inf18World("eng", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                table, 41, 41, century: true, food250: false, barracks18Role: true);
            noFood250.Ai.Think();
            Assert.DoesNotContain("engba2.musketeer18.1.1", noFood250.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.dragoon18.1.1", noFood250.Pl.UpgradesBusy);

            var noBa18 = Inf18World("eng", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                table, 41, 41, century: true, food250: true, barracks18Role: false);
            noBa18.Ai.Think();
            Assert.Contains("engba2.musketeer18.1.1", noBa18.Pl.UpgradesBusy);
            Assert.Contains("engba2.musketeer18.2.1", noBa18.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.dragoon18.1.1", noBa18.Pl.UpgradesBusy);
            Assert.DoesNotContain("engsta.dragoon18.2.1", noBa18.Pl.UpgradesBusy);

            var ready = Inf18World("eng", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                table, 41, 41, century: true, food250: true, barracks18Role: true);
            ready.Ai.Think();
            Assert.Contains("engba2.musketeer18.1.1", ready.Pl.UpgradesBusy);
            Assert.Contains("engba2.musketeer18.2.1", ready.Pl.UpgradesBusy);
            Assert.Contains("engsta.dragoon18.1.1", ready.Pl.UpgradesBusy);
            Assert.Contains("engsta.dragoon18.2.1", ready.Pl.UpgradesBusy);

            // Dragoon18 defence is capped at 2 after the century/food250 and ba18 conditions.
            var capTable = CenturyTable("eng", allEnabled: true);
            var cap = Inf18World("eng", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                capTable, 0, 41, century: true, food250: true, barracks18Role: true);
            GrantDone(cap.Pl, "engsta.dragoon18.2.1", "engsta.dragoon18.2.2");
            cap.Ai.Think();
            Assert.DoesNotContain("engsta.dragoon18.2.3", cap.Pl.UpgradesBusy);
            Assert.Contains("engsta.dragoon18.1.1", cap.Pl.UpgradesBusy);

            // Scotland's ordinary 18c infantry line grades at 41 produced without century or food250.
            var scoTable = CenturyTable("sco", allEnabled: false);
            var sco = Inf18World("sco", "musketeer18", AiRole.Musketeer18, "dragoon18", AiRole.Dragoon18,
                scoTable, 41, 41, century: false, food250: false, barracks18Role: true);
            sco.Ai.Think();
            Assert.Contains("scoba2.musketeer18.1.1", sco.Pl.UpgradesBusy);
            Assert.Contains("scoba2.musketeer18.2.1", sco.Pl.UpgradesBusy);
        }

        [Fact]
        public void Officer17GradeNeedsAcademyPikeLevelsAndTenOfficers()
        {
            var aca = BuildingType("engaca");
            var bar = BuildingType("engbar");
            var pike = UnitTypeOf("pikeman");
            var officer = UnitTypeOf("officer");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "bar", "officer", 1, 2, allEnabled: true);
            AddChain(records, links, "eng", "bar", "officer", 2, 2, allEnabled: true);
            var table = Table(records, links);
            var pikeLevels = Enumerable.Range(1, 3).SelectMany(l => new[] { $"engbar.pikeman.1.{l}", $"engbar.pikeman.2.{l}" }).ToArray();

            var (world, ai, pl, _) = Create("eng", table, new[] { aca, bar, pike, officer },
                new[] { ("engaca", AiRole.Academy), ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17), ("officer", AiRole.Officer17) });
            world.Spawn(aca, 1, 0, 0);
            world.Spawn(bar, 1, 4, 0);
            world.Spawn(bar, 1, 7, 0);
            for (var i = 0; i < 10; i++) world.Spawn(officer, 1, 10 + i * 0.1f, 0);
            pl.UpgradesDone.Add(Mil1("eng"));
            GrantDone(pl, pikeLevels);
            ai.Think();
            Assert.Contains("engbar.officer.1.1", pl.UpgradesBusy);
            Assert.Contains("engbar.officer.2.1", pl.UpgradesBusy);

            var (wLow, aiLow, plLow, _) = Create("eng", table, new[] { aca, bar, pike, officer },
                new[] { ("engaca", AiRole.Academy), ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17), ("officer", AiRole.Officer17) });
            wLow.Spawn(aca, 1, 0, 0);
            wLow.Spawn(bar, 1, 4, 0);
            for (var i = 0; i < 10; i++) wLow.Spawn(officer, 1, 10 + i * 0.1f, 0);
            plLow.UpgradesDone.Add(Mil1("eng"));
            GrantDone(plLow, Enumerable.Range(1, 2).SelectMany(l => new[] { $"engbar.pikeman.1.{l}", $"engbar.pikeman.2.{l}" }).ToArray());
            aiLow.Think();
            Assert.DoesNotContain("engbar.officer.1.1", plLow.UpgradesBusy);

            var (w9, ai9, pl9, _) = Create("eng", table, new[] { aca, bar, pike, officer },
                new[] { ("engaca", AiRole.Academy), ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17), ("officer", AiRole.Officer17) });
            w9.Spawn(aca, 1, 0, 0);
            w9.Spawn(bar, 1, 4, 0);
            for (var i = 0; i < 9; i++) w9.Spawn(officer, 1, 10 + i * 0.1f, 0);
            pl9.UpgradesDone.Add(Mil1("eng"));
            GrantDone(pl9, pikeLevels);
            ai9.Think();
            Assert.DoesNotContain("engbar.officer.1.1", pl9.UpgradesBusy);
        }

        [Fact]
        public void PikeGradesUnlockNonUkraineFieldsWoodAndHorseUpgrades()
        {
            foreach (var pikeCount in new[] { 11, 40 })
            {
                var aca = BuildingType("engaca");
                var bar = BuildingType("engbar");
                var smith = BuildingType("engbla");
                var pike = UnitTypeOf("pikeman");
                var records = new List<Dictionary<string, object?>>();
                var links = new List<(string, string)>();
                AddChain(records, links, "eng", "bar", "pikeman", 1, 3);
                AddChain(records, links, "eng", "bar", "pikeman", 2, 3);
                records.Add(UpRecord("engaca.4"));
                records.Add(UpRecord("engaca.8"));
                records.Add(UpRecord("engbla.3"));
                var table = Table(records, links);
                var (world, ai, pl, _) = Create("eng", table, new[] { aca, bar, smith, pike },
                    new[] { ("engaca", AiRole.Academy), ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17) });
                world.Spawn(aca, 1, 0, 0);
                world.Spawn(bar, 1, 4, 0);
                world.Spawn(bar, 1, 7, 0);
                world.Spawn(smith, 1, 10, 0);
                for (var i = 0; i < pikeCount; i++) world.Spawn(pike, 1, 12 + i * 0.1f, 0);

                Cycle(ai, world, 5);
                if (pikeCount == 40)
                {
                    Assert.Equal(3, MaxDone(pl, "engbar.pikeman.1."));
                    Assert.Equal(3, MaxDone(pl, "engbar.pikeman.2."));
                    Assert.Contains("engaca.4", pl.UpgradesDone);
                    Assert.Contains("engaca.8", pl.UpgradesDone);
                    Assert.Contains("engbla.3", pl.UpgradesDone);
                }
                else
                {
                    Assert.Equal(2, MaxDone(pl, "engbar.pikeman.1."));
                    Assert.Equal(2, MaxDone(pl, "engbar.pikeman.2."));
                    Assert.DoesNotContain("engaca.4", pl.UpgradesBusy);
                    Assert.DoesNotContain("engaca.4", pl.UpgradesDone);
                    Assert.DoesNotContain("engaca.8", pl.UpgradesBusy);
                    Assert.DoesNotContain("engaca.8", pl.UpgradesDone);
                    Assert.DoesNotContain("engbla.3", pl.UpgradesBusy);
                    Assert.DoesNotContain("engbla.3", pl.UpgradesDone);
                }
            }
        }

        [Fact]
        public void UkraineRequestsMusketeerAttackGradeAndQuickShotOne()
        {
            var bar = BuildingType("ukrbar");
            var aca = BuildingType("ukraca");
            var musk = UnitTypeOf("serdiuk");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "ukr", "bar", "serdiuk", 1, 2, allEnabled: true);
            AddChain(records, links, "ukr", "bar", "serdiuk", 2, 2, allEnabled: true);
            records.Add(UpRecord("ukraca.31"));
            var table = Table(records, links);
            var (world, ai, pl, _) = Create("ukr", table, new[] { bar, aca, musk },
                new[] { ("ukrbar", AiRole.Barracks17), ("ukraca", AiRole.Academy), ("serdiuk", AiRole.Musketeer17) });
            world.Spawn(bar, 1, 0, 0);
            world.Spawn(aca, 1, 4, 0);
            pl.UpgradesDone.Add(Mil1("ukr"));
            ai.Think();
            Assert.Contains("ukrbar.serdiuk.1.1", pl.UpgradesBusy);
            Assert.DoesNotContain("ukrbar.serdiuk.2.1", pl.UpgradesBusy);
            Assert.Contains("ukraca.31", pl.UpgradesBusy);
        }

        [Fact]
        public void CavalryProductionComesBeforeCavalryGradeSpending()
        {
            var stable = BuildingType("engsta");
            var reiter = UnitTypeOf("reiter", Cost(food: 10, gold: 50));
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "sta", "reiter", 1, 1, gold: 1000, allEnabled: true);
            var table = Table(records, links, enabled: new[] { "reiter" });

            (World World, EconomyAi Ai, PlayerState Pl, Dictionary<string, UnitType> Types) Make(int gold)
            {
                var made = Create("eng", table, new[] { stable, reiter },
                    new[] { ("engsta", AiRole.Stable), ("reiter", AiRole.Reitar) },
                    fixedProduce: new[] { ("engsta", new[] { "reiter" }) });
                made.Pl.UpgradesDone.Add(Mil1("eng"));
                made.Pl.UpgradesDone.Add("engbla.3");
                made.Pl.Res[PlayerState.Food] = 1000;
                made.Pl.Res[PlayerState.Gold] = gold;
                made.Pl.Res[PlayerState.Wood] = made.Pl.Res[PlayerState.Stone] = made.Pl.Res[PlayerState.Iron] = made.Pl.Res[PlayerState.Coal] = 0;
                return made;
            }

            // 1160 gold: either 4 reiters (200 gold) or the upgrade (1000 gold + 150 reserve) individually, not both.
            var scarce = Make(1160);
            var s1 = scarce.World.Spawn(stable, 1, 0, 0);
            var s2 = scarce.World.Spawn(stable, 1, 3, 0);
            for (var i = 0; i < 6; i++) scarce.World.Spawn(reiter, 1, 6 + i * 0.1f, 0);
            scarce.Ai.Think();
            Assert.Equal(4, s1.Queued("reiter") + s2.Queued("reiter"));
            Assert.DoesNotContain("engsta.reiter.1.1", scarce.Pl.UpgradesBusy);
            Assert.Equal(960, scarce.Pl.Res[PlayerState.Gold]);   // production charged first

            var plenty = Make(1400);
            var p1 = plenty.World.Spawn(stable, 1, 0, 0);
            var p2 = plenty.World.Spawn(stable, 1, 3, 0);
            for (var i = 0; i < 6; i++) plenty.World.Spawn(reiter, 1, 6 + i * 0.1f, 0);
            plenty.Ai.Think();
            Assert.Equal(4, p1.Queued("reiter") + p2.Queued("reiter"));
            Assert.Contains("engsta.reiter.1.1", plenty.Pl.UpgradesBusy);
            Assert.Equal(200, plenty.Pl.Res[PlayerState.Gold]);   // 1400 - 200 production - 1000 base research
        }

        [Fact]
        public void UnitGradeDoesNotSpamWhileBusyOrDone()
        {
            var bar = BuildingType("engbar");
            var pike = UnitTypeOf("pikeman");
            var records = new List<Dictionary<string, object?>>();
            var links = new List<(string, string)>();
            AddChain(records, links, "eng", "bar", "pikeman", 1, 3, food: 100, gold: 50, allEnabled: true);
            var table = Table(records, links);
            var (world, ai, pl, _) = Create("eng", table, new[] { bar, pike },
                new[] { ("engbar", AiRole.Barracks17), ("pikeman", AiRole.Infantry17) });
            var barracks = world.Spawn(bar, 1, 0, 0);
            for (var i = 0; i < 11; i++) world.Spawn(pike, 1, 4 + i * 0.1f, 0);
            pl.Res[PlayerState.Food] = 10000; pl.Res[PlayerState.Gold] = 10000;
            pl.Res[PlayerState.Wood] = pl.Res[PlayerState.Stone] = pl.Res[PlayerState.Iron] = pl.Res[PlayerState.Coal] = 0;

            ai.Think();
            Assert.Equal("engbar.pikeman.1.1", barracks.ResearchHead);
            Assert.Equal(9900, pl.Res[PlayerState.Food]);
            Assert.Equal(9950, pl.Res[PlayerState.Gold]);

            ai.Think();
            ai.Think();
            Assert.Equal("engbar.pikeman.1.1", barracks.ResearchHead);
            Assert.Equal(9900, pl.Res[PlayerState.Food]);   // neither re-queued nor charged again
            Assert.Equal(9950, pl.Res[PlayerState.Gold]);

            world.Run(2 * World.TicksPerSecond);
            Assert.Contains("engbar.pikeman.1.1", pl.UpgradesDone);
            var foodAfterRun = pl.Res[PlayerState.Food];
            var goldAfterRun = pl.Res[PlayerState.Gold];
            ai.Think();
            Assert.Equal("engbar.pikeman.1.2", barracks.ResearchHead);
            Assert.Equal(foodAfterRun - 100, pl.Res[PlayerState.Food]);
            Assert.Equal(goldAfterRun - 50, pl.Res[PlayerState.Gold]);

            ai.Think();
            Assert.Equal(foodAfterRun - 100, pl.Res[PlayerState.Food]);

            world.Run(2 * World.TicksPerSecond);
            Assert.Contains("engbar.pikeman.1.2", pl.UpgradesDone);
            var foodDone = pl.Res[PlayerState.Food];
            var goldDone = pl.Res[PlayerState.Gold];
            ai.Think();
            ai.Think();
            Assert.Null(barracks.ResearchHead);
            Assert.DoesNotContain("engbar.pikeman.1.3", pl.UpgradesBusy);
            Assert.DoesNotContain("engbar.pikeman.1.3", pl.UpgradesDone);   // produced>10 caps at 2
            Assert.Equal(foodDone, pl.Res[PlayerState.Food]);
            Assert.Equal(goldDone, pl.Res[PlayerState.Gold]);
        }
    }
}
