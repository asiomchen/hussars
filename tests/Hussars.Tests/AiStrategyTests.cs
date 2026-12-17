using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiStrategyTests
    {
        private static UnitType UnitTypeOf(string sid, int? role = null) => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 1, Price = new int[PlayerState.Count],
            Usage = role == AiRole.Peasant ? UnitType.UsagePeasant : 0,
        };

        private static AiNation Nation(string cid, (string Sid, int Role)[] roles, (string Sid, string[] Units)? produce = null)
        {
            var list = roles.ToList();
            if (!list.Any(r => r.Role == AiRole.Peasant)) list.Insert(0, ("pea" + cid, AiRole.Peasant));
            var types = list.ToDictionary(r => r.Sid, r => UnitTypeOf(r.Sid, r.Role));
            var country = new Dictionary<string, object?>
            {
                ["members"] = list.Select(r => (object?)r.Sid).ToList(),
                ["membersairole"] = list.Select(r => (object?)r.Role).ToList(),
            };
            if (produce != null)
                country["fixedproduce"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = produce.Value.Sid,
                        ["build"] = produce.Value.Units.Select(s => (object?)new Dictionary<string, object?> { ["id"] = s, ["x"] = 0L, ["y"] = 0L }).ToList(),
                    },
                };
            return AiNation.FromScript(country, sid => types.TryGetValue(sid, out var t) ? t : null);
        }

        private static EconomyAi MakeAi(string cid, (string Sid, int Role)[] roles, AiStrategyFlags? flags = null,
            bool water = false, int player = 1, int seed = 0, World? world = null)
        {
            var nation = Nation(cid, roles);
            return new EconomyAi(world ?? new World(1), player, (0, 0), nation, Array.Empty<OreSpot>(),
                AiDifficulty.VeryHard, 0, water, seed, flags);
        }

        private static readonly (string Sid, int Role)[] UnitRoles =
        {
            ("pikeman", AiRole.Infantry17), ("lightinfantry", AiRole.UniqInf17),
            ("reiter", AiRole.Reitar), ("dragoon17", AiRole.Dragoon17), ("winged", AiRole.UniqCav17),
            ("musketeer18", AiRole.Musketeer18), ("grenadier", AiRole.Grenadier), ("highlander", AiRole.UniqInf18),
            ("dragoon18", AiRole.Dragoon18), ("cuirassier", AiRole.Cuirassier), ("hussar", AiRole.Hussar),
        };

        [Fact]
        public void RolledFlagsAreDeterministicPerSeedAndPlayer()
        {
            var nation = Nation("eng", Array.Empty<(string, int)>());
            var a = new EconomyAi(new World(1), 5, (0, 0), nation, Array.Empty<OreSpot>(), seed: 42);
            var b = new EconomyAi(new World(1), 5, (0, 0), nation, Array.Empty<OreSpot>(), seed: 42);
            Assert.Equal(a.StrategyFlags, b.StrategyFlags);

            var p0 = new EconomyAi(new World(1), 0, (0, 0), nation, Array.Empty<OreSpot>(), seed: 42);
            var p1 = new EconomyAi(new World(1), 1, (0, 0), nation, Array.Empty<OreSpot>(), seed: 42);
            Assert.NotEqual(p0.StrategyFlags, p1.StrategyFlags);

            var distinctSeeds = Enumerable.Range(0, 32).Select(s => AiStrategyFlags.Roll(s, 0, "eng")).Distinct().Count();
            Assert.True(distinctSeeds > 1);
            Assert.Equal(AiStrategyFlags.Roll(42, 7, "eng"), AiStrategyFlags.Roll(42, 7, "eng"));
        }

        [Fact]
        public void RolledFlagRatesAndExclusiveDrawsMatchSetupDevelopingStrategy()
        {
            const int n = 4000;
            var eng = Enumerable.Range(0, n).Select(s => AiStrategyFlags.Roll(s, 0, "eng")).ToList();
            var sco = Enumerable.Range(0, n).Select(s => AiStrategyFlags.Roll(s, 0, "sco")).ToList();
            Assert.InRange(eng.Count(f => f.EconomicExp) / (double)n, 0.075, 0.125);
            Assert.InRange(eng.Count(f => f.UniqInf17) / (double)n, 0.37, 0.43);
            Assert.InRange(eng.Count(f => f.UniqCav17) / (double)n, 0.27, 0.33);
            Assert.InRange(eng.Count(f => f.DragCav17) / (double)n, 0.17, 0.23);
            Assert.InRange(eng.Count(f => f.UniqInf18) / (double)n, 0.37, 0.43);
            Assert.InRange(eng.Count(f => f.Hussar) / (double)n, 0.27, 0.33);
            Assert.InRange(eng.Count(f => f.Cuirassiers) / (double)n, 0.27, 0.33);
            Assert.All(eng, f =>
            {
                Assert.False(f.UniqCav17 && f.DragCav17);
                Assert.False(f.UniqInf18 && f.Grenadier);
                Assert.False(f.Hussar && f.Cuirassiers);
                Assert.False(f.Grenadier);   // grenadier is rolled only for Scotland
            });
            Assert.InRange(sco.Count(f => f.UniqInf18) / (double)n, 0.37, 0.43);
            Assert.InRange(sco.Count(f => f.Grenadier) / (double)n, 0.17, 0.23);
            Assert.All(sco, f => Assert.False(f.UniqInf18 && f.Grenadier));
        }

        [Fact]
        public void Inf17RoleFollowsAlgeriaAustriaTurkeyWaterAndFlag()
        {
            Assert.Equal(AiRole.Infantry17, MakeAi("eng", UnitRoles, new AiStrategyFlags { UniqInf17 = true }).Inf17Role());
            Assert.Equal(AiRole.Infantry17, MakeAi("alg", UnitRoles, AiStrategyFlags.None).Inf17Role());
            Assert.Equal(AiRole.UniqInf17, MakeAi("alg", UnitRoles, new AiStrategyFlags { UniqInf17 = true }).Inf17Role());
            Assert.Equal(AiRole.UniqInf17, MakeAi("alg", UnitRoles, AiStrategyFlags.None, water: true).Inf17Role());
            Assert.Equal(AiRole.UniqInf17, MakeAi("alg", UnitRoles, new AiStrategyFlags { UniqInf17 = true }, water: true).Inf17Role());
            Assert.Equal(AiRole.UniqInf17, MakeAi("aus", UnitRoles, new AiStrategyFlags { UniqInf17 = true }).Inf17Role());
            Assert.Equal(AiRole.Infantry17, MakeAi("aus", UnitRoles, new AiStrategyFlags { UniqInf17 = true }, water: true).Inf17Role());
            Assert.Equal(AiRole.UniqInf17, MakeAi("tur", UnitRoles, new AiStrategyFlags { UniqInf17 = true }).Inf17Role());
            Assert.Equal(AiRole.Infantry17, MakeAi("tur", UnitRoles, AiStrategyFlags.None).Inf17Role());
        }

        [Fact]
        public void Cav17RoleFollowsEuropeDragAndNationUniqFlag()
        {
            Assert.Equal(AiRole.Reitar, MakeAi("eng", UnitRoles, AiStrategyFlags.None).Cav17Role());
            Assert.Equal(AiRole.Dragoon17, MakeAi("eng", UnitRoles, new AiStrategyFlags { DragCav17 = true }).Cav17Role());
            Assert.Equal(AiRole.Reitar, MakeAi("eng", UnitRoles, new AiStrategyFlags { UniqCav17 = true }).Cav17Role());
            Assert.Equal(AiRole.Dragoon17, MakeAi("aus", UnitRoles, new AiStrategyFlags { DragCav17 = true }).Cav17Role());
            Assert.Equal(AiRole.UniqCav17, MakeAi("aus", UnitRoles, new AiStrategyFlags { UniqCav17 = true }).Cav17Role());
            Assert.Equal(AiRole.UniqCav17, MakeAi("aus", UnitRoles, new AiStrategyFlags { DragCav17 = true, UniqCav17 = true }).Cav17Role());
            Assert.Equal(AiRole.Reitar, MakeAi("alg", UnitRoles, new AiStrategyFlags { UniqCav17 = true, DragCav17 = true }).Cav17Role());
            foreach (var cid in new[] { "ukr", "pol", "rus", "tur" })
                Assert.Equal(AiRole.UniqCav17, MakeAi(cid, UnitRoles, new AiStrategyFlags { UniqCav17 = true }).Cav17Role());
        }

        [Fact]
        public void Inf18RoleFollowsFlagsNationAndPrussia()
        {
            Assert.Equal(AiRole.Musketeer18, MakeAi("eng", UnitRoles, AiStrategyFlags.None).Inf18Role());
            Assert.Equal(AiRole.Grenadier, MakeAi("eng", UnitRoles, new AiStrategyFlags { Grenadier = true }).Inf18Role());
            foreach (var cid in new[] { "aus", "fra", "eng", "sco" })
                Assert.Equal(AiRole.UniqInf18, MakeAi(cid, UnitRoles, new AiStrategyFlags { UniqInf18 = true }).Inf18Role());
            Assert.Equal(AiRole.Musketeer18, MakeAi("rus", UnitRoles, new AiStrategyFlags { UniqInf18 = true }).Inf18Role());
            Assert.Equal(AiRole.UniqInf18, MakeAi("eng", UnitRoles, new AiStrategyFlags { Grenadier = true, UniqInf18 = true }).Inf18Role());
            Assert.Equal(AiRole.Musketeer18, MakeAi("pru", UnitRoles, new AiStrategyFlags { Grenadier = true, UniqInf18 = true }).Inf18Role());
        }

        [Fact]
        public void Cav18RoleFollowsFlagsPrussiaAndPolandReiterBranch()
        {
            Assert.Equal(AiRole.Dragoon18, MakeAi("eng", UnitRoles, AiStrategyFlags.None).Cav18Role());
            Assert.Equal(AiRole.Cuirassier, MakeAi("eng", UnitRoles, new AiStrategyFlags { Cuirassiers = true }).Cav18Role());
            Assert.Equal(AiRole.Hussar, MakeAi("eng", UnitRoles, new AiStrategyFlags { Hussar = true }).Cav18Role());
            Assert.Equal(AiRole.Hussar, MakeAi("eng", UnitRoles, new AiStrategyFlags { Hussar = true, Cuirassiers = true }).Cav18Role());
            Assert.Equal(AiRole.Hussar, MakeAi("pru", UnitRoles, AiStrategyFlags.None).Cav18Role());
            Assert.Equal(AiRole.Hussar, MakeAi("pru", UnitRoles, new AiStrategyFlags { Cuirassiers = true }).Cav18Role());
            Assert.Equal(AiRole.Dragoon18, MakeAi("pol", UnitRoles, AiStrategyFlags.None).Cav18Role());
            Assert.Equal(AiRole.Reitar, MakeAi("pol", UnitRoles, new AiStrategyFlags { Hussar = true }).Cav18Role());
            Assert.Equal(AiRole.Reitar, MakeAi("pol", UnitRoles, new AiStrategyFlags { Cuirassiers = true }).Cav18Role());
            Assert.Equal(AiRole.Hussar, MakeAi("pol", UnitRoles, new AiStrategyFlags { Hussar = true, UniqCav17 = true }).Cav18Role());
            Assert.Equal(AiRole.Cuirassier, MakeAi("pol", UnitRoles, new AiStrategyFlags { Cuirassiers = true, DragCav17 = true }).Cav18Role());
        }

        private static (World World, EconomyAi Ai, Unit Producer) ProductionAi(string cid, (string Sid, int Role)[] roles,
            AiStrategyFlags flags, bool century, AiDifficulty difficulty = AiDifficulty.VeryHard, int startResources = 0)
        {
            var list = roles.ToList();
            if (!list.Any(r => r.Role == AiRole.Peasant)) list.Insert(0, ("pea" + cid, AiRole.Peasant));
            var nation = Nation(cid, list.ToArray(), ("producer", list.Select(r => r.Sid).ToArray()));
            var world = new World(1);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 1000000;
            pl.UpgradesDone.Add((cid is "rus" or "ukr" ? "rus" : cid is "tur" or "alg" ? "tur" : "eur") + "mil.1");
            if (century) pl.UpgradesDone.Add(cid + "cen.1");
            var producer = world.Spawn(UnitTypeOf("producer"), 1, 0, 0);
            foreach (var r in list)
                if (r.Role is AiRole.Stable or AiRole.Barracks18) world.Spawn(UnitTypeOf(r.Sid, r.Role), 1, 20, 20);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), difficulty, startResources, false, 0, flags);
            return (world, ai, producer);
        }

        [Fact]
        public void InjectedFlagsDriveCavalryAndInfantryProductionBranches()
        {
            var engCav17 = new[] { ("engsta", AiRole.Stable), ("reiter", AiRole.Reitar), ("dragoon17", AiRole.Dragoon17) };
            var drag = ProductionAi("eng", engCav17, new AiStrategyFlags { DragCav17 = true }, century: false);
            drag.Ai.Think();
            Assert.Equal(2, drag.Producer.Queued("dragoon17"));
            Assert.Equal(0, drag.Producer.Queued("reiter"));

            var reiter = ProductionAi("eng", engCav17, AiStrategyFlags.None, century: false);
            reiter.Ai.Think();
            Assert.Equal(2, reiter.Producer.Queued("reiter"));
            Assert.Equal(0, reiter.Producer.Queued("dragoon17"));

            var eng18Roles = new[]
            {
                ("engsta", AiRole.Stable), ("engba2", AiRole.Barracks18),
                ("dragoon18", AiRole.Dragoon18), ("hussar", AiRole.Hussar), ("cuirassier", AiRole.Cuirassier),
                ("musketeer18", AiRole.Musketeer18), ("highlander", AiRole.UniqInf18),
            };
            var flags18 = ProductionAi("eng", eng18Roles, new AiStrategyFlags { Hussar = true, UniqInf18 = true }, century: true);
            flags18.Ai.Think();
            Assert.Equal(2, flags18.Producer.Queued("hussar"));
            Assert.Equal(2, flags18.Producer.Queued("highlander"));
            Assert.Equal(0, flags18.Producer.Queued("dragoon18"));
            Assert.Equal(0, flags18.Producer.Queued("musketeer18"));

            var plain18 = ProductionAi("eng", eng18Roles, AiStrategyFlags.None, century: true);
            plain18.Ai.Think();
            Assert.Equal(2, plain18.Producer.Queued("dragoon18"));
            Assert.Equal(2, plain18.Producer.Queued("musketeer18"));

            var scoRoles = new[]
            {
                ("scosta", AiRole.Stable), ("scoba2", AiRole.Barracks18), ("reiter", AiRole.Reitar),
                ("musketeer18", AiRole.Musketeer18), ("grenadier", AiRole.Grenadier), ("highlander", AiRole.UniqInf18),
            };
            var sco = ProductionAi("sco", scoRoles, new AiStrategyFlags { Grenadier = true }, century: false);
            sco.Ai.Think();
            Assert.Equal(2, sco.Producer.Queued("grenadier"));
            Assert.Equal(0, sco.Producer.Queued("musketeer18"));

            var polRoles = new[]
            {
                ("polsta", AiRole.Stable), ("polba2", AiRole.Barracks18), ("reiter", AiRole.Reitar),
                ("hussar", AiRole.Hussar), ("cuirassier", AiRole.Cuirassier), ("dragoon18", AiRole.Dragoon18),
            };
            var pol = ProductionAi("pol", polRoles, new AiStrategyFlags { Cuirassiers = true }, century: true);
            pol.Ai.Think();
            Assert.Equal(2, pol.Producer.Queued("reiter"));   // Poland's reiter cav18 fallback when cav17 is reiter
            Assert.Equal(0, pol.Producer.Queued("cuirassier"));
        }

        [Fact]
        public void MercenaryProductionFollowsDifficultyAndMillionsGates()
        {
            var roles = new[]
            {
                ("engdip", AiRole.DipCenter), ("dragundip", AiRole.DragunDip), ("grendip", AiRole.GrenDip),
                ("cossackdip", AiRole.CossackDip), ("archer", AiRole.Archer),
            };

            var normal = ProductionAi("eng", roles, AiStrategyFlags.None, century: false, AiDifficulty.Normal);
            normal.World.Player(1).Res[PlayerState.Gold] = 500;
            normal.Ai.Think();
            Assert.Equal(0, normal.Producer.Queued("dragundip"));   // needs difficulty > Normal
            Assert.Equal(36, normal.Producer.Queued("archer"));     // gold <= 1000
            Assert.Equal(36, normal.Producer.Queued("grendip"));
            Assert.Equal(0, normal.Producer.Queued("cossackdip"));  // Normal rolls 0 divers

            var hard = ProductionAi("eng", roles, AiStrategyFlags.None, century: false, AiDifficulty.Hard);
            hard.World.Player(1).Res[PlayerState.Gold] = 500;
            hard.Ai.Think();
            Assert.Equal(32, hard.Producer.Queued("dragundip"));    // Hard+ and gold <= 3600
            Assert.Equal(20, hard.Producer.Queued("cossackdip"));   // 2 divers * 10

            var richVeryHard = ProductionAi("eng", roles, AiStrategyFlags.None, century: false, AiDifficulty.VeryHard);
            richVeryHard.World.Player(1).Res[PlayerState.Gold] = 5000;
            richVeryHard.Ai.Think();
            Assert.Equal(0, richVeryHard.Producer.Queued("dragundip"));
            Assert.Equal(0, richVeryHard.Producer.Queued("archer"));
            Assert.Equal(40, richVeryHard.Producer.Queued("cossackdip"));   // 4 divers * 10

            var easy = ProductionAi("eng", roles, AiStrategyFlags.None, century: false, AiDifficulty.Easy);
            easy.World.Player(1).Res[PlayerState.Gold] = 0;
            easy.Ai.Think();
            Assert.Equal(0, easy.Producer.Queued("cossackdip"));    // Easy also rolls 0 divers
            Assert.Equal(36, easy.Producer.Queued("grendip"));

            var millions = ProductionAi("eng", roles, AiStrategyFlags.None, century: false, AiDifficulty.VeryHard, startResources: 3);
            millions.World.Player(1).Res[PlayerState.Gold] = 500;
            millions.Ai.Think();
            Assert.Equal(200, millions.Producer.Queued("dragundip"));   // Europe at Millions
            Assert.Equal(0, millions.Producer.Queued("archer"));
            Assert.Equal(0, millions.Producer.Queued("cossackdip"));
        }
    }
}
