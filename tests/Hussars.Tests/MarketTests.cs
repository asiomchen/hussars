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
