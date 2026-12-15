using System;

namespace Hussars.Sim
{
    public sealed partial class World
    {
        // _res_InitEconomy: gEconomy[1..6] buy/sell min, default and max (gc_resource_type_food..coal)
        private const double MarketExp = 0.00002;   // gc_economy_exp
        private const double FoodSellDef = 18.24095 * 0.8333;
        private const double StoneSellDef = 19.29725 * 1.08306;

        private static readonly double[] MarketBuyDefault = { 0, 25, 50, 50, 190, 140, 140 };
        private static readonly double[] MarketSellDefault = { 0, FoodSellDef, 30, StoneSellDef, 110, 60, 60 };
        private readonly double[] _marketBuyMin = { 0, 20, 40, 40, 140, 100, 100 };
        private readonly double[] _marketBuy = (double[])MarketBuyDefault.Clone();
        private readonly double[] _marketBuyMax = { 0, 40, 60, 60, 240, 180, 180 };
        private readonly double[] _marketSellMin = { 0, FoodSellDef * 0.7, 20, StoneSellDef * 0.75, 80, 40, 40 };
        private readonly double[] _marketSell = (double[])MarketSellDefault.Clone();
        private readonly double[] _marketSellMax = { 0, FoodSellDef * 1.3, 40, StoneSellDef * 1.25, 140, 80, 80 };

        // _res_InitEconomy / _res_CalcDeltaResources state: gflt_res_dlt, garr_res_dlt[], garr_res_trg[].
        private double _marketResDeltaAccum;
        private readonly int[] _marketResDelta = new int[PlayerState.Count];
        private readonly int[] _marketResTarget = new int[PlayerState.Count];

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

        /// <summary>
        /// <c>_res_ProcessEconomy(deltatime)</c>: updates the smoothed resource deltas from all players' real stocks, then relaxes
        /// every price toward its default, clamped to min/max. Called once per progress pass in the original (game-time delta);
        /// the fixed-step sim calls it once per tick with <see cref="Dt"/>.
        /// </summary>
        public void ProcessEconomy(float deltaSeconds)
        {
            _marketResDeltaAccum += deltaSeconds;
            // The script's ">0{1}" is a comment: for any positive progress delta the accumulated timer is always reset here.
            if (_marketResDeltaAccum > 0)
            {
                _marketResDeltaAccum = 0;
                for (var i = 0; i < PlayerState.Count; i++)
                {
                    var sum = 0;
                    foreach (var pl in _players) sum += pl.Res[i];   // sim Res already holds real stocks, not the script's ~stored form
                    var target = ClampInt(sum - _marketResTarget[i], 1, 1000);
                    var smoothed = _marketResDelta[i] + (target - _marketResDelta[i]) * deltaSeconds;
                    _marketResDelta[i] = (int)Math.Round(smoothed);   // Delphi round is banker's rounding, same as Math.Round
                    _marketResTarget[i] = sum;
                }
            }

            for (var i = 1; i < PlayerState.Count; i++)
            {
                var dt = deltaSeconds * 0.025 * Math.Max(1.0, _marketResDelta[i] * 0.01);
                var buy = _marketBuy[i];
                var buyDef = MarketBuyDefault[i];
                var sell = _marketSell[i];
                var sellDef = MarketSellDefault[i];
                if (_marketBuy[i] > buyDef)
                {
                    buy -= (buy - buyDef) * dt;
                    _marketBuy[i] = Clamp(buy, _marketBuyMin[i], _marketBuyMax[i]);
                }
                if (_marketSell[i] > sellDef)
                {
                    sell -= (sell - sellDef) * dt;
                    _marketSell[i] = Clamp(sell, _marketSellMin[i], _marketSellMax[i]);
                }
                if (_marketBuy[i] < buyDef)
                {
                    buy += (buyDef - buy) * dt;
                    _marketBuy[i] = Clamp(buy, _marketBuyMin[i], _marketBuyMax[i]);
                }
                if (_marketSell[i] < sellDef)
                {
                    sell += (sellDef - sell) * dt;
                    _marketSell[i] = Clamp(sell, _marketSellMin[i], _marketSellMax[i]);
                }
            }
        }

        private static int ClampInt(int val, int min, int max) => val < min ? min : val > max ? max : val;
    }
}
