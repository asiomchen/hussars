using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiEconomyDepthTests
    {
        private static readonly string[] UpgradeTails =
        {
            "aca.1", "aca.2", "aca.3", "aca.4", "aca.8", "aca.9", "aca.10", "aca.11",
            "aca.12", "aca.13", "aca.14", "aca.15", "aca.16", "aca.17", "aca.18", "aca.20",
            "aca.23", "aca.24", "aca.32", "aca.34", "aca.35", "aca.36",
            "bla.1", "bla.2", "bla.3", "bla.4", "bla.5", "bla.6", "cen.1", "mil.1", "mil.2",
        };

        private static string CommonPrefix(string cid) => cid switch
        {
            "rus" or "ukr" => "rus",
            "tur" or "alg" => "tur",
            _ => "eur",
        };

        private static string UpgradeSid(string cid, string tail) => (tail.StartsWith("mil.", StringComparison.Ordinal) ? CommonPrefix(cid) : cid) + tail;

        private static UnitType TestType(string sid) => new UnitType { Sid = sid, MaxHp = 1000, Speed = 1 };

        private static UnitType PeasantType(string cid = "eng") => new UnitType
        {
            Sid = "pea" + cid, MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f,
        };

        private static Dictionary<string, object?> UpgradeRecord(string id) => new Dictionary<string, object?>
        {
            ["id"] = id, ["itype"] = UpgradeType.Shield, ["value"] = 1, ["level"] = 1, ["time"] = 0.01,
            ["enabled"] = true, ["bindividual"] = false,
            ["price"] = Enumerable.Range(0, PlayerState.Count).Select(_ => (object?)0).ToList(),
            ["iarrparam1"] = new List<object?>(),
            ["sarrparam2"] = new List<object?>(),
        };

        private static UpgradeTable TestUpgradeTable(string cid) => UpgradeTable.FromScript(new Dictionary<string, object?>
        {
            ["upgrade"] = UpgradeTails.Select(t => (object?)UpgradeRecord(UpgradeSid(cid, t))).ToList(),
            ["upgradelinks"] = new List<object?>(),
            ["accesscontrol"] = new List<object?>(),
            ["enabled"] = new List<object?>(),
        });

        private static bool Started(PlayerState pl, string id) => pl.UpgradesBusy.Contains(id) || pl.UpgradesDone.Contains(id);

        private static (World World, EconomyAi Ai, PlayerState Pl) UpgradeAi(string cid,
            (string Sid, int Role, int Count)[] spawns, AiDifficulty difficulty = AiDifficulty.Hard,
            int startResources = 0, bool water = false, string[]? done = null)
        {
            var all = spawns.ToList();
            if (!all.Any(s => s.Role == AiRole.Peasant)) all.Add(("pea" + cid, AiRole.Peasant, 1));
            if (!all.Any(s => s.Role == AiRole.Center)) all.Add((cid + "cen", AiRole.Center, 1));
            var unique = all.GroupBy(s => s.Sid).Select(g => (g.Key, g.First().Role)).ToList();
            var types = unique.ToDictionary(x => x.Key, x => TestType(x.Key));
            var peasantType = all.First(s => s.Role == AiRole.Peasant).Sid;
            var table = TestUpgradeTable(cid);
            foreach (var id in UpgradeTails.Select(t => UpgradeSid(cid, t)))
            {
                var place = id.Substring(0, id.IndexOf('.'));
                if (!types.ContainsKey(place)) types[place] = TestType(place);
            }
            // keep the country's peasant type as a copy of the shared peasant type
            if (types.ContainsKey(peasantType)) types[peasantType] = PeasantType(cid);
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = unique.Select(x => (object?)x.Key).ToList(),
                ["membersairole"] = unique.Select(x => (object?)x.Role).ToList(),
            }, sid => types.TryGetValue(sid, out var t) ? t : null);
            var world = new World(1);
            world.SetUpgrades(1, table, sid => types.TryGetValue(sid, out var t) ? t : null);
            var pl = world.Player(1);
            foreach (var id in done ?? Array.Empty<string>()) pl.UpgradesDone.Add(id);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 10000000;
            var x = 10f;
            foreach (var s in all)
            {
                var t = s.Role == AiRole.Peasant ? PeasantType(cid) : types[s.Sid];
                for (var i = 0; i < s.Count; i++) world.Spawn(t, 1, x + i * 0.1f, 10);
                x += 1;
            }
            var placeX = 1000f;
            foreach (var id in UpgradeTails.Select(t => UpgradeSid(cid, t)))
            {
                var place = id.Substring(0, id.IndexOf('.'));
                if (all.Any(s => s.Sid == place)) continue;
                world.Spawn(types[place], 1, placeX, 1000);
                placeX += 2;
            }
            return (world, new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), difficulty, startResources, water), pl);
        }

        [Fact]
        public void CommonAndNationUpgradeIdsResolve()
        {
            var (_, rusAi, rus) = UpgradeAi("rus", new[] { ("rusmil", AiRole.Mill, 1), ("rusaca", AiRole.Academy, 1), ("rusbar", AiRole.Barracks17, 1), ("rusbla", AiRole.Smith, 1) }, done: new[] { "rusmil.1" });
            rusAi.Think();
            Assert.True(Started(rus, "rusaca.1"));
            Assert.True(Started(rus, "rusbla.1"));
            Assert.False(Started(rus, "engaca.1"));

            var (_, turAi, tur) = UpgradeAi("tur", new[] { ("turmil", AiRole.Mill, 1), ("turaca", AiRole.Academy, 1), ("turcen", AiRole.Center, 2) }, done: new[] { "turmil.1" });
            turAi.Think();
            Assert.True(Started(tur, "turaca.1"));
            Assert.True(Started(tur, "turcen.1"));
        }

        [Fact]
        public void BricksFortAndDifficultyGatesFollowTheOriginal()
        {
            var easy = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2) }, AiDifficulty.Easy);
            easy.Ai.Think();
            Assert.False(Started(easy.Pl, "engaca.9"));    // bricks1 needs difficulty > normal
            Assert.True(Started(easy.Pl, "engbla.2"));     // bricks2 is tried for non-Ukraine even on easy
            Assert.False(Started(easy.Pl, "engaca.11"));   // fort needs difficulty > easy

            var normal = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2) }, AiDifficulty.Normal);
            normal.Ai.Think();
            Assert.False(Started(normal.Pl, "engaca.9"));
            Assert.True(Started(normal.Pl, "engbla.2"));
            Assert.True(Started(normal.Pl, "engaca.11"));    // fort needs difficulty > easy (internal Normal)

            var hard = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2) }, AiDifficulty.Hard);
            hard.Ai.Think();
            Assert.True(Started(hard.Pl, "engaca.9"));
            Assert.True(Started(hard.Pl, "engbla.2"));
            Assert.True(Started(hard.Pl, "engaca.11"));

            var ukr = UpgradeAi("ukr", new[] { ("ukraca", AiRole.Academy, 1), ("ukrcen", AiRole.Center, 2) }, AiDifficulty.Hard, done: new[] { "ukrbla.3" });
            ukr.Ai.Think();
            Assert.False(Started(ukr.Pl, "ukraca.11"));    // fort skips Ukraine
            Assert.True(Started(ukr.Pl, "ukraca.9"));      // hard+ bricks1
            Assert.True(Started(ukr.Pl, "ukrbla.2"));

            var ukrEasy = UpgradeAi("ukr", new[] { ("ukraca", AiRole.Academy, 1), ("ukrcen", AiRole.Center, 2) }, AiDifficulty.Easy, done: new[] { "ukrbla.3" });
            ukrEasy.Ai.Think();
            Assert.False(Started(ukrEasy.Pl, "ukraca.9"));
            Assert.False(Started(ukrEasy.Pl, "ukrbla.2"));  // Ukraine needs difficulty > easy for the bricks block
        }

        [Fact]
        public void ResourceUpgradesNeedPikeLevelsButUkraineSkipsThatGate()
        {
            var noLevels = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("pikeman", AiRole.Infantry17, 1) }, AiDifficulty.Hard);
            noLevels.Ai.Think();
            Assert.False(Started(noLevels.Pl, "engaca.4"));
            Assert.False(Started(noLevels.Pl, "engaca.8"));
            Assert.False(Started(noLevels.Pl, "engbla.3"));

            var levels = new List<string>();
            for (var i = 1; i <= 3; i++) { levels.Add("engbar.pikeman.1." + i); levels.Add("engbar.pikeman.2." + i); }
            var withLevels = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("pikeman", AiRole.Infantry17, 1) }, AiDifficulty.Hard, done: levels.ToArray());
            withLevels.Ai.Think();
            Assert.True(Started(withLevels.Pl, "engaca.4"));
            Assert.True(Started(withLevels.Pl, "engaca.8"));
            Assert.True(Started(withLevels.Pl, "engbla.3"));

            var easyOneLevel = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("pikeman", AiRole.Infantry17, 1) }, AiDifficulty.Easy,
                done: new[] { "engbar.pikeman.1.1", "engbar.pikeman.2.1" });
            easyOneLevel.Ai.Think();
            Assert.True(Started(easyOneLevel.Pl, "engaca.4"));   // easy needs min(3, maxLevelAtt)=1

            var normalOneLevel = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("pikeman", AiRole.Infantry17, 1) }, AiDifficulty.Normal,
                done: new[] { "engbar.pikeman.1.1", "engbar.pikeman.2.1" });
            normalOneLevel.Ai.Think();
            Assert.False(Started(normalOneLevel.Pl, "engaca.4")); // normal needs min(3, 2)=2

            var ukr = UpgradeAi("ukr", new[] { ("ukraca", AiRole.Academy, 1), ("pikemantur", AiRole.Infantry17, 1) }, AiDifficulty.Hard);
            ukr.Ai.Think();
            Assert.True(Started(ukr.Pl, "ukraca.4"));
            Assert.True(Started(ukr.Pl, "ukraca.8"));
            Assert.True(Started(ukr.Pl, "ukrbla.3"));
        }

        [Fact]
        public void StoneArmorAndArtilleryUpgradesFollowNationAndDifficulty()
        {
            var noHorse = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engbar", AiRole.Barracks17, 2) }, AiDifficulty.Hard);
            noHorse.Ai.Think();
            Assert.True(Started(noHorse.Pl, "engaca.23"));    // Europe with ba17 >= 2 gets stone100 before horse
            Assert.False(Started(noHorse.Pl, "engaca.24"));
            Assert.False(Started(noHorse.Pl, "engaca.34"));

            var withHorse = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engbar", AiRole.Barracks17, 2) }, AiDifficulty.Hard, done: new[] { "engbla.3" });
            withHorse.Ai.Think();
            Assert.True(Started(withHorse.Pl, "engaca.23"));
            Assert.True(Started(withHorse.Pl, "engaca.24"));
            Assert.True(Started(withHorse.Pl, "engbla.5"));
            Assert.True(Started(withHorse.Pl, "engaca.34"));

            var easyHorse = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engbar", AiRole.Barracks17, 2) }, AiDifficulty.Easy, done: new[] { "engbla.3" });
            easyHorse.Ai.Think();
            Assert.False(Started(easyHorse.Pl, "engbla.5"));
            Assert.False(Started(easyHorse.Pl, "engaca.34"));

            var pol = UpgradeAi("pol", new[] { ("polaca", AiRole.Academy, 1), ("polba2", AiRole.Barracks18, 1) }, AiDifficulty.Hard, done: new[] { "polbla.3" });
            pol.Ai.Think();
            Assert.True(Started(pol.Pl, "polaca.34"));        // Poland arms in the 18th century

            var tur = UpgradeAi("tur", new[] { ("turaca", AiRole.Academy, 1) }, AiDifficulty.Hard, done: new[] { "turbla.3" });
            tur.Ai.Think();
            Assert.False(Started(tur.Pl, "turaca.34"));

            var easyGuns = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("cannon", AiRole.Cannon, 5) }, AiDifficulty.Easy);
            easyGuns.Ai.Think();
            Assert.False(Started(easyGuns.Pl, "engaca.20"));
            Assert.False(Started(easyGuns.Pl, "engaca.17"));

            var hardGuns = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("cannon", AiRole.Cannon, 5) }, AiDifficulty.Hard);
            hardGuns.Ai.Think();
            Assert.True(Started(hardGuns.Pl, "engaca.20"));
            Assert.True(Started(hardGuns.Pl, "engaca.18"));
            Assert.False(Started(hardGuns.Pl, "engaca.17"));   // no 18th century yet

            var centuryGuns = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("cannon", AiRole.Cannon, 5) }, AiDifficulty.Hard, done: new[] { "engcen.1" });
            centuryGuns.Ai.Think();
            Assert.True(Started(centuryGuns.Pl, "engaca.17"));

            var ukrGuns = UpgradeAi("ukr", new[] { ("ukraca", AiRole.Academy, 1), ("cannon", AiRole.Cannon, 5) }, AiDifficulty.Hard);
            ukrGuns.Ai.Think();
            Assert.True(Started(ukrGuns.Pl, "ukraca.17"));
        }

        [Fact]
        public void CenturyAndFood250FollowBuildingsAndNation()
        {
            var eng = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2) }, AiDifficulty.Hard);
            eng.Ai.Think();
            Assert.True(Started(eng.Pl, "engcen.1"));
            Assert.False(Started(eng.Pl, "eurmil.2"));

            var engDone = UpgradeAi("eng", new[] { ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2), ("engba2", AiRole.Barracks18, 3) }, AiDifficulty.Hard, done: new[] { "engcen.1" });
            engDone.Ai.Think();
            Assert.True(Started(engDone.Pl, "eurmil.2"));
            Assert.True(Started(engDone.Pl, "engaca.32"));
            Assert.True(Started(engDone.Pl, "engbla.4"));
            Assert.True(Started(engDone.Pl, "engbla.6"));
            Assert.True(Started(engDone.Pl, "engaca.35"));

            var sco = UpgradeAi("sco", new[] { ("scoaca", AiRole.Academy, 1), ("scocen", AiRole.Center, 2) }, AiDifficulty.Hard);
            sco.Ai.Think();
            Assert.True(Started(sco.Pl, "eurmil.2"));
            Assert.True(Started(sco.Pl, "scoaca.32"));
            Assert.True(Started(sco.Pl, "scobla.4"));

            var ukr = UpgradeAi("ukr", new[] { ("ukraca", AiRole.Academy, 1), ("ukrcen", AiRole.Center, 1) }, AiDifficulty.Hard);
            ukr.Ai.Think();
            Assert.True(Started(ukr.Pl, "rusmil.2"));
        }

        [Fact]
        public void PowderAndNewSteelNeedUnitGradesOrBarracks18()
        {
            var drag = new List<string>();
            for (var i = 1; i <= 6; i++) drag.Add("engsta.dragoon18.1." + i);
            var powder = UpgradeAi("eng", new[]
            {
                ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2), ("dragoon18", AiRole.Dragoon18, 1),
            }, AiDifficulty.Hard, done: new[] { "engcen.1" }.Concat(drag).Concat(new[] { "engaca.15", "engaca.14", "engaca.13" }).ToArray());
            powder.Ai.Think();
            Assert.True(Started(powder.Pl, "engaca.12"));   // powder30->20->15->10 chain reaches aca.12

            var noPowder = UpgradeAi("eng", new[]
            {
                ("engaca", AiRole.Academy, 1), ("engcen", AiRole.Center, 2), ("dragoon18", AiRole.Dragoon18, 1),
            }, AiDifficulty.Hard, done: new[] { "engcen.1" });
            noPowder.Ai.Think();
            Assert.False(Started(noPowder.Pl, "engaca.15"));

            var levels = Enumerable.Range(1, 6).Select(i => "engba2.musketeer18.1." + i).ToArray();
            var steel = UpgradeAi("eng", new[]
            {
                ("engaca", AiRole.Academy, 1), ("engba2", AiRole.Barracks18, 5), ("musketeer18", AiRole.Musketeer18, 1),
            }, AiDifficulty.Hard, done: levels);
            steel.Ai.Think();
            Assert.True(Started(steel.Pl, "engaca.36"));

            var noSteel = UpgradeAi("eng", new[]
            {
                ("engaca", AiRole.Academy, 1), ("engba2", AiRole.Barracks18, 5), ("musketeer18", AiRole.Musketeer18, 1),
            }, AiDifficulty.Hard);
            noSteel.Ai.Think();
            Assert.False(Started(noSteel.Pl, "engaca.36"));
        }

        // ---- nation predicates and unit choices ----

        [Fact]
        public void NationPredicatesMatchTheScript()
        {
            foreach (var cid in new[] { "eng", "rus", "fra", "pol", "pru" }) Assert.True(EconomyAi.NationIsEurope(cid));
            foreach (var cid in new[] { "eng", "rus", "fra", "pru" }) Assert.True(EconomyAi.DoArmor(cid));
            foreach (var cid in new[] { "ukr", "tur", "alg", "sco" })
            {
                Assert.False(EconomyAi.NationIsEurope(cid));
                Assert.False(EconomyAi.DoArmor(cid));
            }
            Assert.False(EconomyAi.DoArmor("pol"));
            foreach (var cid in new[] { "ukr", "rus", "tur", "alg" }) Assert.True(EconomyAi.BuildBarracks17(cid));
            foreach (var cid in new[] { "eng", "pol", "sco", "fra" }) Assert.False(EconomyAi.BuildBarracks17(cid));
        }

        private static UnitType PriceType(string sid) => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 1,
            Price = Enumerable.Range(0, PlayerState.Count).Select(_ => 0).ToArray(),
        };

        private static (World World, EconomyAi Ai, Unit Producer) ProductionAi(string cid, bool water, bool century,
            (string Sid, int Role)[] roles, string[] produced, (string Sid, int Count)[]? extra = null)
        {
            var types = roles.ToDictionary(r => r.Sid, r => PriceType(r.Sid));
            types["pea" + cid] = PeasantType(cid);
            if (!roles.Any(r => r.Role == AiRole.Peasant)) roles = roles.Append(("pea" + cid, AiRole.Peasant)).ToArray();
            var builds = produced.Select(s => (object?)new Dictionary<string, object?> { ["id"] = s, ["x"] = 0L, ["y"] = 0L }).ToList();
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = roles.Select(r => (object?)r.Sid).ToList(),
                ["membersairole"] = roles.Select(r => (object?)r.Role).ToList(),
                ["fixedproduce"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["id"] = "producer", ["build"] = builds },
                },
            }, sid => roles.Any(r => r.Sid == sid) ? types[sid] : (UnitType?)null);
            var world = new World(1);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 1000000;
            pl.UpgradesDone.Add(UpgradeSid(cid, "mil.1"));
            if (century) pl.UpgradesDone.Add(cid + "cen.1");
            var prodType = PriceType("producer");
            var producerUnit = world.Spawn(prodType, 1, 0, 0);
            foreach (var r in roles.Skip(1)) world.Spawn(PriceType(r.Sid), 1, 20, 20);
            for (var i = 0; i < 30; i++) world.Spawn(PriceType("dummy"), 1, i * 0.1f, 30);
            foreach (var e in extra ?? Array.Empty<(string, int)>())
                for (var i = 0; i < e.Count; i++) world.Spawn(PriceType(e.Sid), 1, 40 + i, 40);
            return (world, new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), AiDifficulty.VeryHard, 0, water), producerUnit);
        }

        [Fact]
        public void AlgeriaUsesWaterMapUniqueInfantryAndWaterArcherCap()
        {
            var roles = new[]
            {
                ("algcen", AiRole.Center), ("algbar", AiRole.Barracks17), ("lightinfantry", AiRole.Infantry17),
                ("pikemantur", AiRole.UniqInf17), ("archer", AiRole.Archer),
            };
            var land = ProductionAi("alg", water: false, century: false, roles, new[] { "lightinfantry", "pikemantur", "archer" },
                extra: new[] { ("archer", 8) });
            land.Ai.Think();
            Assert.Equal(2, land.Producer.Queued("lightinfantry"));
            Assert.Equal(2, land.Producer.Queued("archer"));

            var sea = ProductionAi("alg", water: true, century: false, roles, new[] { "lightinfantry", "pikemantur", "archer" },
                extra: new[] { ("archer", 8) });
            sea.Ai.Think();
            Assert.Equal(2, sea.Producer.Queued("pikemantur"));
            Assert.Equal(0, sea.Producer.Queued("archer"));
        }

        [Fact]
        public void Cavalry17StopsAfterCenturyOnlyForEurope()
        {
            var eng = ProductionAi("eng", water: false, century: false,
                new[] { ("engcen", AiRole.Center), ("engsta", AiRole.Stable), ("reiter", AiRole.Reitar) }, new[] { "reiter" });
            eng.Ai.Think();
            Assert.Equal(2, eng.Producer.Queued("reiter"));

            var engCentury = ProductionAi("eng", water: false, century: true,
                new[] { ("engcen", AiRole.Center), ("engsta", AiRole.Stable), ("reiter", AiRole.Reitar) }, new[] { "reiter" });
            engCentury.Ai.Think();
            Assert.Equal(0, engCentury.Producer.Queued("reiter"));

            var turCentury = ProductionAi("tur", water: false, century: true,
                new[] { ("turcen", AiRole.Center), ("tursta", AiRole.Stable), ("spakh", AiRole.Reitar) }, new[] { "spakh" });
            turCentury.Ai.Think();
            Assert.Equal(2, turCentury.Producer.Queued("spakh"));
        }

        // ---- trade blocks ----

        private static (World World, EconomyAi Ai, PlayerState Pl) TradeAi(string cid = "eng", int startResources = 0, bool water = false)
        {
            var pea = PeasantType(cid);
            var marketType = new UnitType { Sid = "eurmar", MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, BMarket = true };
            var types = new Dictionary<string, UnitType>
            {
                [pea.Sid] = pea, ["eurmar"] = marketType, ["serdiuk"] = TestType("serdiuk"), ["reitar"] = TestType("reitar"),
            };
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = new List<object?> { pea.Sid, "eurmar", "serdiuk", "reitar" },
                ["membersairole"] = new List<object?> { AiRole.Peasant, AiRole.Market, AiRole.Musketeer17, AiRole.Reitar },
            }, sid => types.TryGetValue(sid, out var t) ? t : null);
            var world = new World(1);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), AiDifficulty.VeryHard, startResources, water);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 0;
            world.Spawn(marketType, 1, 20, 20);
            return (world, ai, pl);
        }

        [Fact]
        public void EuropePreCenturyTradesUseSurplusAndRespectWaterAndCenturyGates()
        {
            var land = TradeAi("eng");
            land.Pl.Res[PlayerState.Food] = 10000;
            land.Pl.Res[PlayerState.Stone] = 40000;
            land.Pl.Res[PlayerState.Wood] = 40000;
            land.Ai.Think();
            Assert.Equal(30000, land.Pl.MarketSold[PlayerState.Stone]);
            Assert.Equal(35000, land.Pl.MarketSold[PlayerState.Wood]);

            var sea = TradeAi("eng", water: true);
            sea.Pl.Res[PlayerState.Food] = 10000;
            sea.Pl.Res[PlayerState.Stone] = 40000;
            sea.Ai.Think();
            Assert.Equal(0, sea.Pl.MarketSold[PlayerState.Stone]);   // water maps keep 65k stone

            var seaHigh = TradeAi("eng", water: true);
            seaHigh.Pl.Res[PlayerState.Food] = 10000;
            seaHigh.Pl.Res[PlayerState.Stone] = 70000;
            seaHigh.Ai.Think();
            Assert.Equal(65000, seaHigh.Pl.MarketSold[PlayerState.Stone]);

            var century = TradeAi("eng");
            century.Pl.UpgradesDone.Add("engcen.1");
            century.Pl.Res[PlayerState.Food] = 10000;
            century.Pl.Res[PlayerState.Stone] = 40000;
            century.Pl.Res[PlayerState.Wood] = 40000;
            century.Ai.Think();
            Assert.Equal(0, century.Pl.MarketSold[PlayerState.Stone]);
            Assert.Equal(0, century.Pl.MarketSold[PlayerState.Wood]);
        }

        [Fact]
        public void LateGameReserveTargetsAndWeightedStoneTradeUseGuardrails()
        {
            var (world, ai, pl) = TradeAi("eng", 2);
            world.Run(16 * 60 * World.TicksPerSecond);
            pl.Res[PlayerState.Food] = 10000;
            pl.Res[PlayerState.Stone] = 20000;
            pl.Res[PlayerState.Gold] = 0;
            pl.Res[PlayerState.Iron] = 5000;
            pl.Res[PlayerState.Coal] = 5000;
            ai.Think();
            Assert.Equal(5000, pl.MarketSold[PlayerState.Stone]);    // gold below the 2k target at 16 min
            Assert.Equal(0, pl.MarketSold[PlayerState.Iron]);
            Assert.Equal(0, pl.MarketSold[PlayerState.Coal]);

            var (woodWorld, woodAi, wood) = TradeAi("eng", 2);
            woodWorld.Run(16 * 60 * World.TicksPerSecond);
            wood.UpgradesDone.Add("engcen.1");
            wood.Res[PlayerState.Food] = 10000;
            wood.Res[PlayerState.Stone] = 5000;
            wood.Res[PlayerState.Wood] = 20000;
            wood.Res[PlayerState.Gold] = 0;
            wood.Res[PlayerState.Iron] = 5000;
            wood.Res[PlayerState.Coal] = 5000;
            woodAi.Think();
            Assert.Equal(5000, wood.MarketSold[PlayerState.Wood]);

            var (stoneWorld, stoneAi, stone) = TradeAi("eng", 2);
            stoneWorld.Run(16 * 60 * World.TicksPerSecond);
            // 210k stone stays above the 200k weighted threshold without triggering the 220k reserve trade
            stone.UpgradesDone.Add("engcen.1");
            stone.Res[PlayerState.Food] = 10000;
            stone.Res[PlayerState.Stone] = 210000;
            stone.Res[PlayerState.Gold] = 100000;
            stone.Res[PlayerState.Iron] = 2000;
            stone.Res[PlayerState.Coal] = 10000;
            stoneAi.Think();
            Assert.Equal(150000, stone.MarketSold[PlayerState.Stone]);   // 210k > 200k: weighted 150k stone for missing iron
            Assert.Equal(60000, stone.Res[PlayerState.Stone]);
            Assert.True(stone.Res[PlayerState.Iron] > 2000);
        }

        [Fact]
        public void EarlyMillionsTradesOnlyForEuropeInFirstTenMinutes()
        {
            var (world, ai, pl) = TradeAi("eng", 3);
            pl.Res[PlayerState.Food] = 10000;
            pl.Res[PlayerState.Iron] = 1000000;
            pl.Res[PlayerState.Coal] = 1000000;
            pl.Res[PlayerState.Stone] = 600000;
            ai.Think();
            Assert.Equal(600000, pl.MarketSold[PlayerState.Iron]);
            Assert.Equal(600000, pl.MarketSold[PlayerState.Coal]);
            Assert.Equal(400000, pl.MarketSold[PlayerState.Stone]);

            world.Run(10 * 60 * World.TicksPerSecond);
            pl.Res[PlayerState.Iron] = 1000000;
            pl.Res[PlayerState.Coal] = 1000000;
            pl.Res[PlayerState.Stone] = 600000;
            var soldIron = pl.MarketSold[PlayerState.Iron];
            ai.Think();
            Assert.Equal(soldIron, pl.MarketSold[PlayerState.Iron]);   // first 10 minutes only

            var (_, turAi, tur) = TradeAi("tur", 3);
            tur.Res[PlayerState.Food] = 10000;
            tur.Res[PlayerState.Iron] = 1000000;
            tur.Res[PlayerState.Coal] = 1000000;
            tur.Res[PlayerState.Stone] = 600000;
            turAi.Think();
            Assert.Equal(0, tur.MarketSold[PlayerState.Iron]);
        }

        // ---- build-order nation branches ----

        private static (World World, EconomyAi Ai, PlayerState Pl) BuildAi(string cid,
            (string Sid, int Role, int Count)[] spawns, bool water = false, int startResources = 0, IReadOnlyList<OreSpot>? ores = null)
        {
            var all = spawns.ToList();
            if (!all.Any(s => s.Role == AiRole.Peasant)) all.Add(("pea" + cid, AiRole.Peasant, 1));
            if (!all.Any(s => s.Role == AiRole.Center)) all.Add((cid + "cen", AiRole.Center, 1));
            var unique = all.GroupBy(s => s.Sid).Select(g => (g.Key, g.First().Role)).ToList();
            UnitType Make(string sid, int role) => role == AiRole.Peasant
                ? PeasantType(cid)
                : new UnitType { Sid = sid, MaxHp = 1000, IsBuilding = true, Material = 2, NoHungry = true, Price = new int[PlayerState.Count] };
            var types = unique.ToDictionary(x => x.Key, x => Make(x.Key, x.Role));
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = unique.Select(x => (object?)x.Key).ToList(),
                ["membersairole"] = unique.Select(x => (object?)x.Role).ToList(),
            }, sid => types.TryGetValue(sid, out var t) ? t : null);
            var world = new World(1);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 100000;
            var x = 0f;
            foreach (var s in all)
                for (var i = 0; i < s.Count; i++) { world.Spawn(types[s.Sid], 1, x, 0); x += 1; }
            return (world, new EconomyAi(world, 1, (0, 0), nation, ores ?? Array.Empty<OreSpot>(), AiDifficulty.VeryHard, startResources, water), pl);
        }

        private static (World World, PlayerState Pl) MinerSetup(string cid, int foodPeasants, OreSpot[] ores)
        {
            var spawns = new List<(string, int, int)>
            {
                (cid + "cen", AiRole.Center, 2), (cid == "eng" ? "eurmil" : "rusmil", AiRole.Mill, 1),
                ("eurgol", AiRole.MineGold, 0), ("euriro", AiRole.MineIron, 0), ("eurcoa", AiRole.MineCoal, 0),
            };
            // zero-count role entries are only needed for the nation type map; BuildAi ignores Count 0 spawns
            var setup = BuildAi(cid, spawns.ToArray(), ores: ores, startResources: 0);
            setup.Pl.UpgradesDone.Add(UpgradeSid(cid, "mil.1"));
            var food = setup.World.AddResource(PlayerState.Food, 20, 20, 100000);
            var wood = setup.World.AddResource(PlayerState.Wood, 24, 20, 100000);
            var stone = setup.World.AddResource(PlayerState.Stone, 28, 20, 100000);
            var pea = PeasantType(cid);
            for (var i = 0; i < foodPeasants; i++) { var p = setup.World.Spawn(pea, 1, 0, 0); setup.World.Gather(p, food); }
            for (var i = 0; i < 3; i++) { var p = setup.World.Spawn(pea, 1, 0, 0); setup.World.Gather(p, wood); }
            for (var i = 0; i < 3; i++) { var p = setup.World.Spawn(pea, 1, 0, 0); setup.World.Gather(p, stone); }
            return (setup.World, setup.Pl);
        }

        [Fact]
        public void UkraineSkipsTheFirstMineBlockAndGetsSpecialMinesOver45Peasants()
        {
            var ores = new[] { new OreSpot(50, 0, PlayerState.Gold), new OreSpot(60, 2, PlayerState.Iron), new OreSpot(70, 4, PlayerState.Coal) };
            var (ukrWorld, ukr) = MinerSetup("ukr", 25, ores);
            // BuildAi's EconomyAi is created before the gathering setup; construct it again after setup and run one pass
            var ukrAi = new EconomyAi(ukrWorld, 1, (0, 0), NationFor("ukr", new[] { ("ukrcen", AiRole.Center), ("rusmil", AiRole.Mill), ("eurgol", AiRole.MineGold), ("euriro", AiRole.MineIron), ("eurcoa", AiRole.MineCoal) }), ores, AiDifficulty.VeryHard, 0);
            ukrAi.Think();
            Assert.DoesNotContain(ukrWorld.Units, u => u.Player == 1 && u.Type.Sid is "eurgol" or "euriro" or "eurcoa");

            var (ukr46World, _) = MinerSetup("ukr", 40, ores);
            var ukr46Ai = new EconomyAi(ukr46World, 1, (0, 0), NationFor("ukr", new[] { ("ukrcen", AiRole.Center), ("rusmil", AiRole.Mill), ("eurgol", AiRole.MineGold), ("euriro", AiRole.MineIron), ("eurcoa", AiRole.MineCoal) }), ores, AiDifficulty.VeryHard, 0);
            ukr46Ai.Think();
            Assert.Contains(ukr46World.Units, u => u.Player == 1 && u.Type.Sid == "eurgol");
            Assert.Contains(ukr46World.Units, u => u.Player == 1 && u.Type.Sid == "euriro");
            Assert.Contains(ukr46World.Units, u => u.Player == 1 && u.Type.Sid == "eurcoa");

            var (engWorld, _) = MinerSetup("eng", 25, ores);
            var engAi = new EconomyAi(engWorld, 1, (0, 0), NationFor("eng", new[] { ("engcen", AiRole.Center), ("eurmil", AiRole.Mill), ("eurgol", AiRole.MineGold), ("euriro", AiRole.MineIron), ("eurcoa", AiRole.MineCoal) }), ores, AiDifficulty.VeryHard, 0);
            engAi.Think();
            Assert.Contains(engWorld.Units, u => u.Player == 1 && u.Type.Sid == "eurgol");
            Assert.Contains(engWorld.Units, u => u.Player == 1 && u.Type.Sid == "euriro");
        }

        private static AiNation NationFor(string cid, (string Sid, int Role)[] roles)
        {
            var list = roles.ToList();
            if (!list.Any(r => r.Role == AiRole.Peasant)) list.Add(("pea" + cid, AiRole.Peasant));
            var types = list.ToDictionary(r => r.Sid, r => r.Role == AiRole.Peasant
                ? PeasantType(cid)
                : new UnitType { Sid = r.Sid, MaxHp = 1000, IsBuilding = true, Material = 2, NoHungry = true, Price = new int[PlayerState.Count] });
            return AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = list.Select(r => (object?)r.Sid).ToList(),
                ["membersairole"] = list.Select(r => (object?)r.Role).ToList(),
            }, sid => types.TryGetValue(sid, out var t) ? t : null);
        }

        [Fact]
        public void TurkeyBuildsAnEarlyHouseOnNormalResourcesButEnglandDoesNot()
        {
            var tur = BuildAi("tur", new[]
            {
                ("turcen", AiRole.Center, 1), ("turmil", AiRole.Mill, 1), ("turbla", AiRole.Smith, 1),
                ("tursto", AiRole.Store, 1), ("turmar", AiRole.Market, 1), ("turbar", AiRole.Barracks17, 1), ("turhou", AiRole.House, 0),
            });
            tur.Ai.Think();
            Assert.Contains(tur.World.Units, u => u.Player == 1 && u.Type.Sid == "turhou");

            var eng = BuildAi("eng", new[]
            {
                ("engcen", AiRole.Center, 1), ("eurmil", AiRole.Mill, 1), ("engbla", AiRole.Smith, 1),
                ("eursto", AiRole.Store, 1), ("eurmar", AiRole.Market, 1), ("engbar", AiRole.Barracks17, 1), ("enghou", AiRole.House, 0),
            });
            eng.Ai.Think();
            Assert.DoesNotContain(eng.World.Units, u => u.Player == 1 && u.Type.Sid == "enghou");
        }

        [Fact]
        public void EasternTradesSellSurplusToFundUpgrades()
        {
            var (_, ukrAi, ukr) = TradeAi("ukr");
            ukr.Res[PlayerState.Food] = 10000;
            ukr.Res[PlayerState.Gold] = 60000;
            ukr.Res[PlayerState.Coal] = 10000;
            ukr.Res[PlayerState.Iron] = 0;
            ukr.UpgradesDone.Add("ukrbar.serdiuk.1.5");
            ukrAi.Think();
            Assert.Equal(20000, ukr.MarketSold[PlayerState.Gold]);   // gold->coal 10k and gold->iron 10k
            Assert.True(ukr.Res[PlayerState.Coal] > 10000);
            Assert.True(ukr.Res[PlayerState.Iron] > 0);

            var (_, turAi, tur) = TradeAi("tur");
            tur.Res[PlayerState.Food] = 120000;
            tur.Res[PlayerState.Stone] = 120000;
            turAi.Think();
            Assert.Equal(100000, tur.MarketSold[PlayerState.Food]);
            Assert.Equal(100000, tur.MarketSold[PlayerState.Stone]);
            Assert.True(tur.Res[PlayerState.Food] > 0 && tur.Res[PlayerState.Stone] > 0);
            Assert.True(tur.Res[PlayerState.Gold] > 0 && tur.Res[PlayerState.Iron] > 0 && tur.Res[PlayerState.Coal] > 0);

            var (_, doneAi, done) = TradeAi("tur");
            done.UpgradesDone.Add("turbla.3");
            done.UpgradesDone.Add("turbla.5");
            done.Res[PlayerState.Food] = 120000;
            done.Res[PlayerState.Stone] = 120000;
            doneAi.Think();
            Assert.Equal(0, done.MarketSold[PlayerState.Food]);
            Assert.Equal(0, done.MarketSold[PlayerState.Stone]);
        }
    }
}
