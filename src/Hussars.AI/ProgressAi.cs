namespace Hussars.AI
{
    /// <summary>One computer player, run every 2.4 game seconds with a per-player stagger like the original's <c>ProgressAI</c>: the economy, then the war.</summary>
    public sealed class ProgressAi
    {
        /// <summary>Training speed by internal difficulty (building.inc/doprogressorders.inc 224-229).</summary>
        public static readonly float[] ProductionFactors = { 0.3f, 0.5f, 0.75f, 1f, 1.25f };

        /// <summary><c>gc_global_TimeProgressAI = 0.03*16*5 = 2.4</c> game seconds (dmscript.global:1486, docs/ai.md).</summary>
        public const float ThinkInterval = 2.4f;
        /// <summary>Per-player offset added to each player's initial think time (player.script:140).</summary>
        public const float PlayerStagger = 0.25f;

        private readonly EconomyAi _economy;
        private readonly WarAi _war;
        private int _thinks;

        /// <summary>The first think time for a 0-based player id: <c>id*0.25 + 2.4</c> game seconds, so nobody thinks at t=0.</summary>
        public static float FirstThinkTime(int player) => ThinkInterval + player * PlayerStagger;

        /// <summary>Game time of the next due think.</summary>
        public float NextThink { get; private set; }

        /// <param name="difficulty">The original's internal level; the lobby's Normal..Impossible are Easy..VeryHard (docs/ai.md "Difficulty levels").</param>
        public ProgressAi(Hussars.Sim.World world, int player, (float X, float Z) start, AiNation nation, System.Collections.Generic.IReadOnlyList<OreSpot> ores,
            AiDifficulty difficulty = AiDifficulty.VeryHard, int startResources = 0, System.Collections.Generic.IReadOnlyDictionary<string, Hussars.Sim.Formation>? formations = null,
            bool waterMap = false, int seed = 0)
        {
            Player = player;
            Difficulty = difficulty;
            NextThink = FirstThinkTime(player);
            var pl = world.Player(player);
            pl.ProductionFactor = ProductionFactors[(int)difficulty];
            pl.IsAi = true;
            pl.Difficulty = (int)difficulty;
            _economy = new EconomyAi(world, player, start, nation, ores, difficulty, startResources, waterMap, seed);
            _war = new WarAi(world, player, start, nation, formations, seed);
        }

        public int Player { get; }
        public AiDifficulty Difficulty { get; }
        public int ArmyCount => _war.ArmyCount;
        public int SoldierCount => _war.SoldierCount;

        public void Think() { _economy.Think(); _war.Think(); }

        /// <summary>Runs <see cref="Think"/> when <paramref name="gameTime"/> reaches <see cref="NextThink"/>; true when it ran. Callers tick every game tick.</summary>
        // shortcut: the 0.25 s stagger keeps 0..7 players' due times distinct, so the original's skip-simultaneous-trigger rule has no collisions to skip; add a shared skip gate if player count or stagger changes
        public bool ThinkIfDue(float gameTime)
        {
            if (gameTime + 1e-4f < NextThink) return false;
            _thinks++;
            NextThink = (float)(FirstThinkTime(Player) + ThinkInterval * (double)_thinks);
            Think();
            return true;
        }
    }
}
