using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class UpgradeTests
    {
        private static Dictionary<string, object?> Up(string id, int itype, double value, int[]? kinds = null, string[]? sids = null, int[]? price = null, double time = 10, bool enabled = true, bool individual = false)
        {
            var s = new List<object?>(); if (sids != null) s.AddRange(sids);
            while (s.Count < 20) s.Add("");
            return new Dictionary<string, object?>
            {
                ["id"] = id, ["itype"] = itype, ["value"] = value, ["level"] = 1, ["time"] = time, ["enabled"] = enabled, ["bindividual"] = individual,
                ["price"] = new List<object?>((price ?? new int[7]).Select(p => (object?)p)),
                ["iarrparam1"] = new List<object?>((kinds ?? new int[3]).Select(k => (object?)k)),
                ["sarrparam2"] = s,
            };
        }

        private static UpgradeTable Table(IEnumerable<Dictionary<string, object?>> ups, IEnumerable<string[]>? links = null, IEnumerable<(string, string[])>? access = null) =>
            UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = ups.Cast<object?>().ToList(),
                ["upgradelinks"] = (links ?? new string[0][]).Select(l => (object?)l.Cast<object?>().ToList()).ToList(),
                ["accesscontrol"] = (access ?? new (string, string[])[0]).Select(a => (object?)new Dictionary<string, object?> { ["id"] = a.Item1, ["req"] = a.Item2.Cast<object?>().ToList() }).ToList(),
                ["enabled"] = new List<object?> { "musketeer", "peaeng" },
            });

        private static UnitType Musketeer() => new UnitType
        {
            Sid = "musketeer", MaxHp = 100, Shield = 0, Speed = 1, Price = new[] { 0, 50, 0, 0, 0, 20 }, BuildTime = 10,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindBullet, Damage = 20, DamageInit = 20, RangeMax = 10, Pause = 4 } },
        };

        private static UnitType Academy() => new UnitType { Sid = "engaca", MaxHp = 5000, IsBuilding = true, NoHungry = true };

        private static (World world, Unit academy) Setup(UpgradeTable table, params UnitType[] extra)
        {
            var world = new World(1);
            var types = new[] { Musketeer() }.Concat(extra).ToDictionary(t => t.Sid);
            world.SetUpgrades(0, table, sid => types.TryGetValue(sid, out var t) ? t : null);
            var academy = world.Spawn(Academy(), 0, 0, 0);
            return (world, academy);
        }

        [Fact]
        public void ResearchCostsTheFullPriceNowAndAppliesAfterItsTime()
        {
            var table = Table(new[] { Up("engaca.5", UpgradeType.Shield, 85, sids: new[] { "musketeer" }, price: new[] { 0, 0, 0, 0, 300 }, time: 2) });
            var (world, academy) = Setup(table);
            Assert.False(world.Research(academy, "engaca.5"));   // no gold
            world.Player(0).Res[PlayerState.Gold] = 300;
            Assert.True(world.Research(academy, "engaca.5"));
            Assert.Equal(0, world.Player(0).Res[PlayerState.Gold]);
            Assert.False(world.CanResearch(academy, "engaca.5"));   // one at a time
            world.Run(3 * World.TicksPerSecond);   // 2 s of research after the 1.15 s wait
            Assert.DoesNotContain("engaca.5", world.Player(0).UpgradesDone);
            world.Run(World.TicksPerSecond / 2);
            Assert.Contains("engaca.5", world.Player(0).UpgradesDone);
            Assert.False(world.CanResearch(academy, "engaca.5"));   // done
            Assert.Equal(85, world.Spawn(Musketeer(), 0, 5, 5).Type.Shield);
        }

        [Fact]
        public void UpgradesChangeOnlyTheResearchingPlayersUnits()
        {
            var table = Table(new[] { Up("engaca.5", UpgradeType.Shield, 85, sids: new[] { "musketeer" }) });
            var (world, _) = Setup(table);
            var mine = world.Spawn(Musketeer(), 0, 5, 5);
            var theirs = world.Spawn(Musketeer(), 1, 5, 6);
            world.GrantUpgrade(0, "engaca.5");
            Assert.Equal(85, mine.Type.Shield);       // the unit on the map is changed too
            Assert.Equal(0, theirs.Type.Shield);
            Assert.Equal(85, world.Spawn(Musketeer(), 0, 5, 7).Type.Shield);
            Assert.Equal(0, world.Spawn(Musketeer(), 1, 5, 8).Type.Shield);
        }

        [Fact]
        public void DamageUpgradesFollowTheScriptFormula()
        {
            var table = Table(new[]
            {
                Up("a.1", UpgradeType.DamagePerc, 10, new[] { UnitType.KindBullet }, new[] { "musketeer" }),
                Up("a.2", UpgradeType.Damage, 5, new[] { UnitType.KindBullet }, new[] { "musketeer" }),
                Up("a.3", UpgradeType.Damage, 5, new[] { UnitType.KindSword }, new[] { "musketeer" }),
            });
            var (world, _) = Setup(table);
            world.GrantUpgrade(0, "a.1");
            Assert.Equal(22, world.Spawn(Musketeer(), 0, 0, 0).Type.Weapons[0].Damage);   // floor(20 * 1.10)
            world.GrantUpgrade(0, "a.2");
            Assert.Equal(27, world.Spawn(Musketeer(), 0, 0, 0).Type.Weapons[0].Damage);   // floor((20 + 5) * 1.10)
            world.GrantUpgrade(0, "a.3");   // a sword upgrade leaves a gun alone
            Assert.Equal(27, world.Spawn(Musketeer(), 0, 0, 0).Type.Weapons[0].Damage);
            Assert.Equal(20, Musketeer().Weapons[0].Damage);   // the shared type is untouched
        }

        [Fact]
        public void LifeProtectionPauseRangeSpeedAndPriceUpgrades()
        {
            var price = Up("a.9", UpgradeType.PricePerc, 0, sids: new[] { "musketeer" });
            var sarr = (List<object?>)price["sarrparam2"]!;
            sarr[13] = "-50"; sarr[17] = "-50";   // slots 12 + food .. coal: food is 13, coal is 18
            sarr[18] = "-25";
            var table = Table(new[]
            {
                Up("a.1", UpgradeType.LifePerc, 50, sids: new[] { "musketeer" }),
                Up("a.2", UpgradeType.Protection, 2, new[] { UnitType.KindPike, UnitType.KindSword }, new[] { "musketeer" }),
                Up("a.3", UpgradeType.AttPausePerc, -30, new[] { UnitType.KindBullet }, new[] { "musketeer" }),
                Up("a.4", UpgradeType.AttRangePerc, 10, sids: new[] { "musketeer" }),
                Up("a.5", UpgradeType.SpeedPerc, 40, sids: new[] { "musketeer" }),
                price,
            });
            var (world, _) = Setup(table);
            var alive = world.Spawn(Musketeer(), 0, 0, 0);
            foreach (var id in new[] { "a.1", "a.2", "a.3", "a.4", "a.5", "a.9" }) world.GrantUpgrade(0, id);
            Assert.Equal(150, alive.Type.MaxHp);
            Assert.Equal(150, alive.Hp);   // units on the map grow with the type
            Assert.Equal(new[] { 0, 2, 2 }, alive.Type.Protection.Take(3));
            Assert.Equal(2.8f, alive.Type.Weapons[0].Pause, 3);
            Assert.Equal(11f, alive.Type.Weapons[0].RangeMax, 3);
            Assert.Equal(25f / 17f, alive.Type.Speed, 3);   // floor(25 ms * 1 / 1.4) = 17 ms per step, as measured on a frigate (1.47 times as fast)
            Assert.Equal(1f / 1.4f, alive.Type.SpeedFactor, 4);
            Assert.Equal(25, world.Cost(Musketeer(), 0)[PlayerState.Food]);
        }

        [Fact]
        public void GatheringUpgradesRaiseWhatPeasantsBring()
        {
            var table = Table(new[] { Up("e.1", UpgradeType.EffectWood, 50), Up("e.2", UpgradeType.EffectFoodPerc, 100), Up("e.3", UpgradeType.FieldLifePerc, 200) });
            var (world, _) = Setup(table);
            foreach (var id in new[] { "e.1", "e.2", "e.3" }) world.GrantUpgrade(0, id);
            var pl = world.Player(0);
            Assert.Equal(150, pl.ResEfficiency[PlayerState.Wood]);
            Assert.Equal(200, pl.ResEfficiency[PlayerState.Food]);
            Assert.Equal(100, pl.ResEfficiency[PlayerState.Stone]);
            Assert.Equal(200, pl.FieldLife);
        }

        [Fact]
        public void BetterToolsGiveMoreWoodPerLoad()
        {
            var table = Table(new[] { Up("e.1", UpgradeType.EffectWood, 50) });
            var (world, _) = Setup(table);
            world.GrantUpgrade(0, "e.1");
            var peasant = new UnitType { Sid = "peaeng", MaxHp = 50, Speed = 1.2f, WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f };
            var p = world.Spawn(peasant, 0, 0, 0);
            world.Spawn(new UnitType { Sid = "eursto", MaxHp = 10000, IsBuilding = true, Material = 2, NoHungry = true, ResourceBase = new[] { false, false, true, true } }, 0, -1, 0);
            world.Gather(p, world.AddResource(PlayerState.Wood, 0.5f, 0, 100));
            world.Run(14 * 19 + 1);
            Assert.Equal(42, world.Player(0).Res[PlayerState.Wood]);   // 28 * 150 / 100
        }

        [Fact]
        public void LinksOpenTheNextLevelAndPrerequisitesGateResearch()
        {
            var table = Table(
                new[] { Up("engaca.1", UpgradeType.Shield, 1, sids: new[] { "musketeer" }), Up("engaca.2", UpgradeType.Shield, 1, sids: new[] { "musketeer" }, enabled: false),
                        Up("engaca.3", UpgradeType.Shield, 1, sids: new[] { "musketeer" }) },
                links: new[] { new[] { "engaca.1", "engaca.2" } },
                access: new[] { ("engaca.3", new[] { "engbla" }) });
            var (world, academy) = Setup(table);
            Assert.False(world.CanResearch(academy, "engaca.2"));   // locked until engaca.1 is done
            Assert.True(world.Research(academy, "engaca.1"));
            world.Run(12 * World.TicksPerSecond);
            Assert.True(world.CanResearch(academy, "engaca.2"));
            Assert.False(world.CanResearch(academy, "engaca.3"));   // needs a blacksmith
            world.Spawn(new UnitType { Sid = "engbla", MaxHp = 1000, IsBuilding = true, NoHungry = true }, 0, 9, 9);
            Assert.True(world.CanResearch(academy, "engaca.3"));
            Assert.False(world.CanResearch(world.Spawn(new UnitType { Sid = "engcen", MaxHp = 1, IsBuilding = true, NoHungry = true }, 0, 20, 20), "engaca.3"));   // wrong building
        }

        [Fact]
        public void IndividualMineUpgradesRaiseOneMinesPeasantLimit()
        {
            var table = Table(new[] { Up("mine.1", UpgradeType.SingleInsideMine, 5, individual: true, enabled: true) });
            var world = new World(1);
            world.SetUpgrades(0, table, _ => null);
            var mine = world.Spawn(new UnitType { Sid = "mine", MaxHp = 100, IsBuilding = true, NoHungry = true }, 0, 0, 0);
            world.GrantUpgrade(0, "mine.1", mine);
            Assert.Equal(5, mine.AddAbsorber);
            Assert.Equal(1, mine.UpgLevel);
            Assert.DoesNotContain("mine.1", world.Player(0).UpgradesDone);   // not done for the player
        }
    }
}
