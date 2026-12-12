namespace Hussars.Sim
{
    /// <summary>Basic facts about the engine build.</summary>
    public static class EngineInfo
    {
        public const string Name = "Hussars Engine";
        public const string Version = "0.0.1";
        public const string Phase = "P0";

        /// <summary>
        /// Simulation ticks per game-second. Matches the original's animation
        /// timing (32 frames = 1 game-second).
        /// </summary>
        public const int TicksPerSecond = 32;

        public static string Title => $"{Name} {Version} · {Phase}";
    }
}
