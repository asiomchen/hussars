namespace Hussars.AI
{
    /// <summary>One computer player, run once a second like the original's <c>ProgressAI</c>: the economy, then the war.</summary>
    public sealed class ProgressAi
    {
        private readonly EconomyAi _economy;
        private readonly WarAi _war;

        public ProgressAi(Hussars.Sim.World world, int player, (float X, float Z) start, AiNation nation, System.Collections.Generic.IReadOnlyList<OreSpot> ores)
        {
            Player = player;
            _economy = new EconomyAi(world, player, start, nation, ores);
            _war = new WarAi(world, player, start, nation);
        }

        public int Player { get; }
        public int ArmyCount => _war.ArmyCount;
        public int SoldierCount => _war.SoldierCount;

        public void Think() { _economy.Think(); _war.Think(); }
    }
}
