using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiTradeTowerTests
    {
        private static UnitType PeasantType(string cid = "eng") => new UnitType
        {
            Sid = "pea" + cid, MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f,
        };

        private static UnitType BuildingType(string sid, params int[] price) => new UnitType
        {
            Sid = sid, MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true,
            Price = price.Length == 0 ? new int[PlayerState.Count] : price,
        };

        private static AiNation Nation(IReadOnlyList<UnitType> types, IReadOnlyList<int> roles,
            IDictionary<string, object?>? extra = null)
        {
            var bySid = types.ToDictionary(t => t.Sid, t => t);
            var data = extra ?? new Dictionary<string, object?>();
            data["members"] = types.Select(t => (object?)t.Sid).ToList();
            data["membersairole"] = roles.Select(r => (object?)r).ToList();
            return AiNation.FromScript(data, sid => bySid.TryGetValue(sid, out var t) ? t : null);
        }

        // ---- towers ----

        private static (World World, EconomyAi Ai, UnitType TowerType) TowerAi(int peasants, AiDifficulty difficulty,
            bool towerRole = true, bool academy = true, int existingTowers = 0)
        {
            var pea = PeasantType();
            var center = BuildingType("engcen");
            var mill = BuildingType("eurmil");
            var aca = BuildingType("engaca");
            var tower = BuildingType("eurtow", 0, 0, 100, 100, 150, 0, 0);
            var types = new List<UnitType> { pea, center, mill };
            var roles = new List<int> { AiRole.Peasant, AiRole.Center, AiRole.Mill };
            if (academy) { types.Add(aca); roles.Add(AiRole.Academy); }
            if (towerRole) { types.Add(tower); roles.Add(AiRole.Tower); }
            var nation = Nation(types, roles);
            var world = new World(1);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), difficulty, 0);
            var pl = world.Player(1);
            pl.Res[PlayerState.Wood] = 10000; pl.Res[PlayerState.Stone] = 10000; pl.Res[PlayerState.Gold] = 10000; pl.Res[PlayerState.Food] = 10000;
            for (var i = 0; i < 5; i++) world.Spawn(center, 1, -50 + i * 3, 0);   // enough centres that the build order only asks for towers
            world.Spawn(mill, 1, -20, 0);
            if (academy) world.Spawn(aca, 1, -15, 0);
            for (var i = 0; i < existingTowers; i++) world.Spawn(tower, 1, -10 + i * 4, 0);
            for (var i = 0; i < peasants; i++) world.Spawn(pea, 1, i % 10 * 0.3f, 5 + i / 10 * 0.3f);
            return (world, ai, tower);
        }

        private static int Towers(World world, UnitType tower) =>
            world.Units.Count(u => u.Player == 1 && !u.Dead && u.Type.Sid == tower.Sid);

        [Fact]
        public void TowerDemandRespectsDifficultyAcademyRoleAndCountCap()
        {
            var (world, ai, tower) = TowerAi(60, AiDifficulty.Normal);
            ai.Think();
            Assert.Equal(1, Towers(world, tower));
            Assert.Contains(world.Units, u => u.Player == 1 && u.Type.Sid == tower.Sid && !u.Built);   // a foundation, not finished

            (world, ai, tower) = TowerAi(60, AiDifficulty.Easy);
            ai.Think();
            Assert.Equal(0, Towers(world, tower));

            (world, ai, tower) = TowerAi(60, AiDifficulty.Normal, academy: false);
            ai.Think();
            Assert.Equal(0, Towers(world, tower));

            (world, ai, tower) = TowerAi(60, AiDifficulty.Normal, towerRole: false);
            ai.Think();   // no tower role: safe, nothing built
            Assert.Equal(0, Towers(world, tower));
        }

        [Fact]
        public void TowerCountGrowsByAtMostOneToThree()
        {
            // 300 peasants want 3 towers: from zero only one is ordered this tick
            var (world, ai, tower) = TowerAi(300, AiDifficulty.VeryHard);
            ai.Think();
            Assert.Equal(1, Towers(world, tower));

            // with one built, the target min(3, 150/75)=2 is reached
            (world, ai, tower) = TowerAi(150, AiDifficulty.VeryHard, existingTowers: 1);
            ai.Think();
            Assert.Equal(2, Towers(world, tower));

            // target 2 is already met: no extra tower
            (world, ai, tower) = TowerAi(150, AiDifficulty.VeryHard, existingTowers: 2);
            ai.Think();
            Assert.Equal(2, Towers(world, tower));

            // never more than three, even with many peasants
            (world, ai, tower) = TowerAi(400, AiDifficulty.VeryHard, existingTowers: 3);
            ai.Think();
            Assert.Equal(3, Towers(world, tower));
        }

        private static Dictionary<string, object?> UpgradeRecord(string id, int level, int priceGold) => new Dictionary<string, object?>
        {
            ["id"] = id, ["itype"] = UpgradeType.SingleAttPausePerc, ["value"] = -10, ["level"] = level, ["time"] = 0.1,
            ["enabled"] = true, ["bindividual"] = true,
            ["price"] = Enumerable.Range(0, PlayerState.Count).Select(i => (object?)(i == PlayerState.Gold ? priceGold : 0)).ToList(),
            ["iarrparam1"] = new List<object?> { (object?)UnitType.KindBullet, (object?)0, (object?)0 },
            ["sarrparam2"] = new List<object?> { (object?)"eurtow", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"", (object?)"" },
        };

        private static (World World, EconomyAi Ai, Unit Tower) TowerUpgradeAi(AiDifficulty difficulty, bool stone200)
        {
            var pea = PeasantType();
            var center = BuildingType("engcen");
            var mill = BuildingType("eurmil");
            var aca = BuildingType("engaca");
            var tower = BuildingType("eurtow");
            var types = new[] { pea, center, mill, aca, tower }.ToDictionary(t => t.Sid);
            var nation = Nation(new List<UnitType> { pea, center, mill, aca, tower },
                new List<int> { AiRole.Peasant, AiRole.Center, AiRole.Mill, AiRole.Academy, AiRole.Tower });
            var records = Enumerable.Range(1, 5)
                .Select(i => (object?)UpgradeRecord("eurtow." + i, i + 1, 10)).ToList();
            var table = UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = records,
                ["upgradelinks"] = new List<object?>(),
                ["accesscontrol"] = new List<object?>(),
                ["enabled"] = new List<object?>(),
            });
            var world = new World(1);
            world.SetUpgrades(1, table, sid => types.TryGetValue(sid, out var t) ? t : null);
            var pl = world.Player(1);
            pl.Res[PlayerState.Gold] = 10000; pl.Res[PlayerState.Wood] = 10000; pl.Res[PlayerState.Stone] = 10000;
            if (stone200) pl.UpgradesDone.Add("engaca.24");
            for (var i = 0; i < 5; i++) world.Spawn(center, 1, -50 + i * 3, 0);
            world.Spawn(mill, 1, -20, 0);
            world.Spawn(aca, 1, -15, 0);
            var t = world.Spawn(tower, 1, 0, 0);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), difficulty, 0);
            return (world, ai, t);
        }

        [Theory]
        [InlineData(AiDifficulty.Easy, false, 1)]
        [InlineData(AiDifficulty.Easy, true, 1)]     // easy cap is 2
        [InlineData(AiDifficulty.Normal, false, 1)]   // capped at 2 without stone200
        [InlineData(AiDifficulty.Normal, true, 2)]
        [InlineData(AiDifficulty.Hard, true, 3)]
        [InlineData(AiDifficulty.VeryHard, true, 4)]
        public void TowerUpgradeFollowsDifficultyAndStone200Caps(AiDifficulty difficulty, bool stone200, int expectedLevel)
        {
            var (world, ai, tower) = TowerUpgradeAi(difficulty, stone200);
            for (var i = 0; i < 6; i++)
            {
                ai.Think();
                world.Run(3 * World.TicksPerSecond);
            }
            Assert.Equal(expectedLevel, tower.UpgLevel);
        }

        // ---- market trades ----

        private static (World World, EconomyAi Ai, PlayerState Pl) TradeAi(string cid = "eng", int startResources = 0, bool market = true)
        {
            var pea = PeasantType(cid);
            var marketType = BuildingType("eurmar");
            marketType.BMarket = true;
            var nation = Nation(new List<UnitType> { pea, marketType }, new List<int> { AiRole.Peasant, AiRole.Market });
            var world = new World(1);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>(), AiDifficulty.VeryHard, startResources);
            var pl = world.Player(1);
            for (var r = 1; r < PlayerState.Count; r++) pl.Res[r] = 0;
            if (market) world.Spawn(marketType, 1, 20, 20);
            return (world, ai, pl);
        }

        [Fact]
        public void InitialTradeFiresOnceAndStops()
        {
            var (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Coal] = 1000;
            ai.Think();
            Assert.Equal(0, pl.Res[PlayerState.Coal]);
            Assert.Equal(2400, pl.Res[PlayerState.Food]);   // 1000 coal * 60 / 25 food
            Assert.Equal(1000, pl.MarketSold[PlayerState.Coal]);

            // stock the coal again: the one-time flag stops a second initial trade
            pl.Res[PlayerState.Coal] = 1000;
            pl.Res[PlayerState.Food] = 10000;
            ai.Think();
            Assert.Equal(1000, pl.Res[PlayerState.Coal]);
            Assert.Equal(1000, pl.MarketSold[PlayerState.Coal]);
        }

        [Fact]
        public void InitialTradeUsesUkraineAndThousandsRules()
        {
            var (_, ukrAi, ukr) = TradeAi("ukr", 0);
            ukr.Res[PlayerState.Coal] = 1000;
            ukrAi.Think();
            Assert.Equal(500, ukr.MarketSold[PlayerState.Coal]);
            Assert.True(ukr.Res[PlayerState.Food] > 0);

            var (_, engAi, eng) = TradeAi("eng", 1);
            eng.Res[PlayerState.Coal] = 5000;
            eng.Res[PlayerState.Food] = 10000;
            engAi.Think();
            Assert.Equal(4500, eng.MarketSold[PlayerState.Coal]);   // coal->wood 3000 + coal->stone 1500
            Assert.True(eng.Res[PlayerState.Wood] > 0 && eng.Res[PlayerState.Stone] > 0);

            var (_, rusAi, rus) = TradeAi("rus", 1);
            rus.Res[PlayerState.Coal] = 5000;
            rus.Res[PlayerState.Gold] = 2000;
            rus.Res[PlayerState.Food] = 10000;
            rusAi.Think();
            Assert.Equal(1500, rus.MarketSold[PlayerState.Gold]);
            Assert.True(rus.Res[PlayerState.Food] > 10000);
        }

        [Fact]
        public void NoTradeWithoutBuiltMarketOrBeforeThirtyMinutesAtMillions()
        {
            var (_, noMarketAi, noMarket) = TradeAi("eng", 0, market: false);
            noMarket.Res[PlayerState.Coal] = 1000;
            noMarket.Res[PlayerState.Food] = 50;
            noMarketAi.Think();
            Assert.Equal(1000, noMarket.Res[PlayerState.Coal]);
            Assert.Equal(50, noMarket.Res[PlayerState.Food]);
            Assert.All(noMarket.MarketSold, v => Assert.Equal(0, v));

            var (millionsWorld, millionsAi, millions) = TradeAi("eng", 3);
            millions.Res[PlayerState.Food] = 50;
            millions.Res[PlayerState.Stone] = 300000;
            millions.Res[PlayerState.Wood] = 400000;
            millions.Res[PlayerState.Gold] = 1000;
            millions.Res[PlayerState.Coal] = 1000;
            millionsAi.Think();
            Assert.Equal(50, millions.Res[PlayerState.Food]);
            Assert.Equal(300000, millions.Res[PlayerState.Stone]);
            Assert.Equal(400000, millions.Res[PlayerState.Wood]);
            Assert.All(millions.MarketSold, v => Assert.Equal(0, v));

            millionsWorld.Run(30 * 60 * World.TicksPerSecond);
            millionsAi.Think();
            Assert.True(millions.MarketSold[PlayerState.Stone] > 0);
        }

        [Fact]
        public void FamineSellsWoodAndStoneWhenFoodIsLow()
        {
            var (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Food] = 1000;
            pl.Res[PlayerState.Wood] = 6000;
            ai.Think();
            Assert.Equal(1000, pl.Res[PlayerState.Wood]);        // sold 5000 wood
            Assert.Equal(7000, pl.Res[PlayerState.Food]);        // 1000 + floor(5000 * 30 / 25) = 1000 + 6000
            ai.Think();
            Assert.Equal(1000, pl.Res[PlayerState.Wood]);        // food recovered: stops

            (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Food] = 1000;
            pl.Res[PlayerState.Stone] = 6000;
            ai.Think();
            Assert.Equal(1000, pl.Res[PlayerState.Stone]);
            Assert.True(pl.Res[PlayerState.Food] > 5000);
        }

        [Fact]
        public void DoNotStarveSellsAThirdOfTheMostPlentifulNonFoodResource()
        {
            var (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Food] = 40;
            pl.Res[PlayerState.Gold] = 300;
            pl.Res[PlayerState.Iron] = 90;
            ai.Think();
            Assert.Equal(100, pl.MarketSold[PlayerState.Gold]);
            Assert.Equal(200, pl.Res[PlayerState.Gold]);
            Assert.Equal(480, pl.Res[PlayerState.Food]);   // 40 + floor(100 * 110 / 25) = 40 + 440
        }

        [Fact]
        public void LateGameReserveTradesSellOnlySurplusAboveTheDocumentedThreshold()
        {
            var (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Stone] = 300000;
            pl.Res[PlayerState.Gold] = 1000;
            pl.Res[PlayerState.Food] = 10000;
            ai.Think();
            Assert.Equal(220000, pl.MarketSold[PlayerState.Stone]);
            Assert.Equal(80000, pl.Res[PlayerState.Stone]);
            Assert.True(pl.Res[PlayerState.Gold] > 1000);

            (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Wood] = 400000;
            pl.Res[PlayerState.Gold] = 1000;
            pl.Res[PlayerState.Food] = 10000;
            ai.Think();
            Assert.Equal(200000, pl.MarketSold[PlayerState.Wood]);
            Assert.Equal(200000, pl.Res[PlayerState.Wood]);
            Assert.True(pl.Res[PlayerState.Gold] > 1000);

            (_, ai, pl) = TradeAi("eng", 0);
            pl.Res[PlayerState.Food] = 400000;
            pl.Res[PlayerState.Gold] = 1000;
            ai.Think();
            Assert.Equal(200000, pl.MarketSold[PlayerState.Food]);
            Assert.True(pl.Res[PlayerState.Gold] > 1000);

            // non-Ukraine reserve sale only; Ukraine still has its own upgrade trades (see AiEconomyDepthTests)
            (_, ai, pl) = TradeAi("ukr", 0);
            pl.Res[PlayerState.Stone] = 300000;
            pl.Res[PlayerState.Gold] = 1000;
            pl.Res[PlayerState.Food] = 10000;
            pl.UpgradesDone.Add("ukrbla.3"); pl.UpgradesDone.Add("ukrbla.5");
            ai.Think();
            Assert.Equal(0, pl.MarketSold[PlayerState.Stone]);
        }
    }
}
