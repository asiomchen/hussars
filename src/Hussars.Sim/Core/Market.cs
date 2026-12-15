using System;

namespace Hussars.Sim
{
    public sealed partial class World
    {
        // _res_InitEconomy: gEconomy[1..6] buy/sell min, default and max (gc_resource_type_food..coal)
        private const double MarketExp = 0.00002;   // gc_economy_exp
        private const double FoodSellDef = 18.24095 * 0.8333;
        private const double StoneSellDef = 19.29725 * 1.08306;

        private readonly double[] _marketBuyMin = { 0, 20, 40, 40, 140, 100, 100 };
        private readonly double[] _marketBuy = { 0, 25, 50, 50, 190, 140, 140 };
        private readonly double[] _marketBuyMax = { 0, 40, 60, 60, 240, 180, 180 };
        private readonly double[] _marketSellMin = { 0, FoodSellDef * 0.7, 20, StoneSellDef * 0.75, 80, 40, 40 };
        private readonly double[] _marketSell = { 0, FoodSellDef, 30, StoneSellDef, 110, 60, 60 };
        private readonly double[] _marketSellMax = { 0, FoodSellDef * 1.3, 40, StoneSellDef * 1.25, 140, 80, 80 };

        public double MarketBuyCost(int res) => _marketBuy[res];
        public double MarketSellCost(int res) => _marketSell[res];

        /// <summary><c>_res_MarketCalculateBuyAmount</c>: floor(amount * sellcost[sell] / buycost[buy]).</summary>
        public int MarketCalculateBuyAmount(int sellRes, int buyRes, int amount)
        {
            if (sellRes < 1 || sellRes >= PlayerState.Count || buyRes < 1 || buyRes >= PlayerState.Count) return 0;
            return (int)Math.Floor(amount * _marketSell[sellRes] / _marketBuy[buyRes]);
        }

        /// <summary>
        /// <c>_res_MarketTradeResources</c>: sells up to the stock, adds the bought resource, records the trade stats and moves
        /// both prices of each traded resource toward their limits. Returns the amount bought.
        /// </summary>
        public int MarketTrade(int player, int sellRes, int buyRes, int amount)
        {
            if (sellRes < 1 || sellRes >= PlayerState.Count || buyRes < 1 || buyRes >= PlayerState.Count || sellRes == buyRes || amount <= 0) return 0;
            var pl = Player(player);
            var sellAmount = Math.Min(amount, pl.Res[sellRes]);
            if (sellAmount <= 0) return 0;
            var buyAmount = MarketCalculateBuyAmount(sellRes, buyRes, sellAmount);
            pl.Res[buyRes] += buyAmount;
            pl.Res[sellRes] -= sellAmount;
            pl.MarketBought[buyRes] += buyAmount;
            pl.MarketSold[sellRes] += sellAmount;

            var weight = buyAmount * MarketExp;
            _marketBuy[buyRes] = (_marketBuy[buyRes] + _marketBuyMax[buyRes] * weight) / (1 + weight);
            _marketSell[buyRes] = (_marketSell[buyRes] + _marketSellMax[buyRes] * weight) / (1 + weight);
            weight = sellAmount * MarketExp;
            _marketBuy[sellRes] = (_marketBuy[sellRes] + _marketBuyMin[sellRes] * weight) / (1 + weight);
            _marketSell[sellRes] = (_marketSell[sellRes] + _marketSellMin[sellRes] * weight) / (1 + weight);
            return buyAmount;
        }

        // shortcut: _res_ProcessEconomy price drift toward defaults is not run per tick because its engine-side caller and
        // frequency are unknown; prices only move on trades until measured.
    }
}
