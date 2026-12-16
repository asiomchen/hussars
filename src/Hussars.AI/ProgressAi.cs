namespace Hussars.AI
{
    /// <summary>One computer player, run once a second like the original's <c>ProgressAI</c>: the economy, then the war.</summary>
    public sealed class ProgressAi
    {
        /// <summary>Training speed by internal difficulty (building.inc/doprogressorders.inc 224-229).</summary>
        public static readonly float[] ProductionFactors = { 0.3f, 0.5f, 0.75f, 1f, 1.25f };

        private readonly EconomyAi _economy;
        private readonly WarAi _war;

        /// <param name="difficulty">The original's internal level; the lobby's Normal..Impossible are Easy..VeryHard (docs/ai.md "Difficulty levels").</param>
        public ProgressAi(Hussars.Sim.World world, int player, (float X, float Z) start, AiNation nation, System.Collections.Generic.IReadOnlyList<OreSpot> ores,
            AiDifficulty difficulty = AiDifficulty.VeryHard, int startResources = 0, System.Collections.Generic.IReadOnlyDictionary<string, Hussars.Sim.Formation>? formations = null)
        {
            Player = player;
            Difficulty = difficulty;
            var pl = world.Player(player);
            pl.ProductionFactor = ProductionFactors[(int)difficulty];
            pl.IsAi = true;
            pl.Difficulty = (int)difficulty;
            _economy = new EconomyAi(world, player, start, nation, ores, difficulty, startResources);
            _war = new WarAi(world, player, start, nation, formations);
        }

        public int Player { get; }
        public AiDifficulty Difficulty { get; }
        public int ArmyCount => _war.ArmyCount;
        public int SoldierCount => _war.SoldierCount;

        public void Think() { _economy.Think(); _war.Think(); }
    }
}
