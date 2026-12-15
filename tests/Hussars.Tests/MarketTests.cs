using System;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class MarketTests
    {
        private const double FoodSellDef = 18.24095 * 0.8333;
        private const double StoneSellDef = 19.29725 * 1.08306;

        [Fact]
        public void DefaultPricesMatchTheScriptAndBuyAmountUsesTheRatio()
        {
            var world = new World(1);
            var buy = new[] { 0, 25.0, 50, 50, 190, 140, 140 };
            var sell = new[] { 0, FoodSellDef, 30.0, StoneSellDef, 110, 60, 60 };
            for (var r = PlayerState.Food; r <= PlayerState.Coal; r++)
            {
                Assert.Equal(buy[r], world.MarketBuyCost(r), 10);
                Assert.Equal(sell[r], world.MarketSellCost(r), 10);
            }
            Assert.Equal(120, world.MarketCalculateBuyAmount(PlayerState.Wood, PlayerState.Food, 100));   // floor(100 * 30 / 25)
            Assert.Equal(440, world.MarketCalculateBuyAmount(PlayerState.Gold, PlayerState.Food, 100));   // floor(100 * 110 / 25)
            Assert.Equal(0, world.MarketCalculateBuyAmount(0, PlayerState.Food, 100));
        }

        [Fact]
        public void TradeClampsTheSaleToStockAndTransfersResources()
        {
            var world = new World(1);
            var pl = world.Player(0);
            pl.Res[PlayerState.Wood] = 50;
            pl.Res[PlayerState.Food] = 1000;
            Assert.Equal(60, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 100));   // clamps to 50 wood: floor(50 * 30 / 25)
            Assert.Equal(0, pl.Res[PlayerState.Wood]);
            Assert.Equal(1060, pl.Res[PlayerState.Food]);
            Assert.Equal(50, pl.MarketSold[PlayerState.Wood]);
            Assert.Equal(60, pl.MarketBought[PlayerState.Food]);
            Assert.Equal(0, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 10));   // no stock, no trade
            Assert.Equal(1060, pl.Res[PlayerState.Food]);
        }

        [Fact]
        public void TradesMoveBothPricesOfEachTradedResourceTowardTheirLimits()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Wood] = 1000;
            Assert.Equal(1200, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 1000));

            var wBuy = 1200 * 0.00002;
            Assert.Equal((25.0 + 40 * wBuy) / (1 + wBuy), world.MarketBuyCost(PlayerState.Food), 10);
            Assert.Equal((FoodSellDef + FoodSellDef * 1.3 * wBuy) / (1 + wBuy), world.MarketSellCost(PlayerState.Food), 10);
            var wSell = 1000 * 0.00002;
            Assert.Equal((50.0 + 40 * wSell) / (1 + wSell), world.MarketBuyCost(PlayerState.Wood), 10);
            Assert.Equal((30.0 + 20 * wSell) / (1 + wSell), world.MarketSellCost(PlayerState.Wood), 10);

            // prices are global: another player gets the moved price
            world.Player(1).Res[PlayerState.Wood] = 1000;
            Assert.Equal(1175, world.MarketTrade(1, PlayerState.Wood, PlayerState.Food, 1000));   // floor(1000 * moved wood sell / moved food buy)
        }

        [Fact]
        public void DriftRelaxesBothPricesTowardDefaultsAfterATrade()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Wood] = 1000;
            Assert.Equal(1200, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 1000));

            var foodBuy = world.MarketBuyCost(PlayerState.Food);
            var foodSell = world.MarketSellCost(PlayerState.Food);
            var woodBuy = world.MarketBuyCost(PlayerState.Wood);
            var woodSell = world.MarketSellCost(PlayerState.Wood);
            Assert.True(foodBuy > 25 && foodSell > FoodSellDef);
            Assert.True(woodBuy < 50 && woodSell < 30);

            world.ProcessEconomy(1f);   // food stock 1200 clamps to target 1000 (dt 0.25); wood target 1 (dt 0.025)

            Assert.Equal(25 + (foodBuy - 25) * 0.75, world.MarketBuyCost(PlayerState.Food), 10);
            Assert.Equal(FoodSellDef + (foodSell - FoodSellDef) * 0.75, world.MarketSellCost(PlayerState.Food), 10);
            Assert.Equal(50 - (50 - woodBuy) * 0.975, world.MarketBuyCost(PlayerState.Wood), 10);
            Assert.Equal(30 - (30 - woodSell) * 0.975, world.MarketSellCost(PlayerState.Wood), 10);
            Assert.Equal(50, world.MarketBuyCost(PlayerState.Stone), 10);
            Assert.Equal(110, world.MarketSellCost(PlayerState.Gold), 10);
        }

        [Fact]
        public void DeltaResourcesSmoothPerResourceAndSumStocksAcrossPlayers()
        {
            var world = new World(1);
            var p0 = world.Player(0);
            var p1 = world.Player(1);
            p0.Res[PlayerState.Wood] = 10000;
            Assert.Equal(600, world.MarketTrade(0, PlayerState.Wood, PlayerState.Stone, 1000));

            // Move stone and wood prices, then set the stocks the delta step should measure.
            p0.Res[PlayerState.Wood] = 0;
            p0.Res[PlayerState.Stone] = 301;
            p1.Res[PlayerState.Stone] = 400;   // summed 701 across both players
            var stoneBuy = world.MarketBuyCost(PlayerState.Stone);
            var stoneSell = world.MarketSellCost(PlayerState.Stone);
            var woodBuy = world.MarketBuyCost(PlayerState.Wood);
            var woodSell = world.MarketSellCost(PlayerState.Wood);

            // Stone target = clamp(701, 1, 1000); round(701 * 0.5) = round(350.5) = 350 (banker's rounding), factor 3.5.
            // Wood target = clamp(0, 1, 1000) = 1; round(1 * 0.5) = round(0.5) = 0, factor max(1, 0) = 1.
            world.ProcessEconomy(0.5f);
            var stoneDt = 0.5 * 0.025 * 3.5;
            var woodDt = 0.5 * 0.025 * 1;
            Assert.Equal(50 + (stoneBuy - 50) * (1 - stoneDt), world.MarketBuyCost(PlayerState.Stone), 10);
            Assert.Equal(StoneSellDef + (stoneSell - StoneSellDef) * (1 - stoneDt), world.MarketSellCost(PlayerState.Stone), 10);
            Assert.Equal(woodBuy + (50 - woodBuy) * woodDt, world.MarketBuyCost(PlayerState.Wood), 10);
            Assert.Equal(woodSell + (30 - woodSell) * woodDt, world.MarketSellCost(PlayerState.Wood), 10);
            Assert.Equal(25, world.MarketBuyCost(PlayerState.Food), 10);

            // Second pass: stone target sums to 0, so old delta 350 smooths toward 1 -> round(175.5) = 176 (factor 1.76).
            var stoneBuy2 = world.MarketBuyCost(PlayerState.Stone);
            var stoneSell2 = world.MarketSellCost(PlayerState.Stone);
            var woodBuy2 = world.MarketBuyCost(PlayerState.Wood);
            var woodSell2 = world.MarketSellCost(PlayerState.Wood);
            world.ProcessEconomy(0.5f);
            stoneDt = 0.5 * 0.025 * 1.76;
            Assert.Equal(50 + (stoneBuy2 - 50) * (1 - stoneDt), world.MarketBuyCost(PlayerState.Stone), 10);
            Assert.Equal(StoneSellDef + (stoneSell2 - StoneSellDef) * (1 - stoneDt), world.MarketSellCost(PlayerState.Stone), 10);
            Assert.Equal(woodBuy2 + (50 - woodBuy2) * woodDt, world.MarketBuyCost(PlayerState.Wood), 10);
            Assert.Equal(woodSell2 + (30 - woodSell2) * woodDt, world.MarketSellCost(PlayerState.Wood), 10);
        }

        [Fact]
        public void LargeDeltaIsClampedToPriceLimits()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Wood] = 1000;
            Assert.Equal(1200, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 1000));

            // A huge deltatime makes dt > 1 (Lerp also extrapolates the smoothed delta), so the script's re-checks and clamps fire.
            world.ProcessEconomy(4000f);

            Assert.Equal(40, world.MarketBuyCost(PlayerState.Food), 10);
            Assert.Equal(FoodSellDef * 1.3, world.MarketSellCost(PlayerState.Food), 10);
            Assert.Equal(60, world.MarketBuyCost(PlayerState.Wood), 10);
            Assert.Equal(40, world.MarketSellCost(PlayerState.Wood), 10);
            for (var r = PlayerState.Food; r <= PlayerState.Coal; r++)
            {
                Assert.InRange(world.MarketBuyCost(r), 0, 240);
                Assert.InRange(world.MarketSellCost(r), 0, 140);
            }
        }

        [Fact]
        public void RepeatedProcessEconomyCallsAreDeterministicAndConverge()
        {
            static World Setup(out double foodBuy, out double woodBuy)
            {
                var w = new World(7);
                w.Player(0).Res[PlayerState.Wood] = 500;
                w.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 500);
                foodBuy = w.MarketBuyCost(PlayerState.Food);
                woodBuy = w.MarketBuyCost(PlayerState.Wood);
                return w;
            }

            var a = Setup(out var foodBuy0, out var woodBuy0);
            var b = Setup(out _, out _);
            for (var t = 0; t < 64; t++)
            {
                var foodBuyBefore = a.MarketBuyCost(PlayerState.Food);
                a.ProcessEconomy(World.Dt);
                Assert.True(a.MarketBuyCost(PlayerState.Food) < foodBuyBefore && a.MarketBuyCost(PlayerState.Food) > 25);
                Assert.True(a.MarketBuyCost(PlayerState.Wood) > woodBuy0);
                Assert.True(a.MarketBuyCost(PlayerState.Wood) < 50);
                b.ProcessEconomy(World.Dt);
                for (var r = PlayerState.Food; r <= PlayerState.Coal; r++)
                {
                    Assert.Equal(BitConverter.DoubleToInt64Bits(a.MarketBuyCost(r)), BitConverter.DoubleToInt64Bits(b.MarketBuyCost(r)));
                    Assert.Equal(BitConverter.DoubleToInt64Bits(a.MarketSellCost(r)), BitConverter.DoubleToInt64Bits(b.MarketSellCost(r)));
                }
            }
            Assert.True(Math.Abs(a.MarketBuyCost(PlayerState.Food) - 25) < Math.Abs(foodBuy0 - 25));
            Assert.True(Math.Abs(a.MarketBuyCost(PlayerState.Wood) - 50) < Math.Abs(woodBuy0 - 50));
        }

        [Fact]
        public void SameOrInvalidResourcesAndNonPositiveAmountsAreRejected()
        {
            var world = new World(1);
            var pl = world.Player(0);
            pl.Res[PlayerState.Food] = 1000;
            pl.Res[PlayerState.Wood] = 1000;
            Assert.Equal(0, world.MarketTrade(0, PlayerState.Wood, PlayerState.Wood, 100));
            Assert.Equal(0, world.MarketTrade(0, 0, PlayerState.Food, 100));
            Assert.Equal(0, world.MarketTrade(0, PlayerState.Wood, 7, 100));
            Assert.Equal(0, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, 0));
            Assert.Equal(0, world.MarketTrade(0, PlayerState.Wood, PlayerState.Food, -5));
            Assert.Equal(1000, pl.Res[PlayerState.Food]);
            Assert.Equal(1000, pl.Res[PlayerState.Wood]);
            Assert.Equal(25, world.MarketBuyCost(PlayerState.Food), 10);
            Assert.Equal(30, world.MarketSellCost(PlayerState.Wood), 10);
        }
    }
}
