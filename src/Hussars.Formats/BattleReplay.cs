using System;

namespace Hussars.Formats
{
    /// <summary>Render samples from a headless battle. The file contains simulation data and actor IDs.</summary>
    [Serializable]
    public sealed class BattleReplay
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        public string scenario = "";
        public string nation = "";
        public int seed;
        public ReplayUnit[] units = Array.Empty<ReplayUnit>();
        public ReplayFrame[] frames = Array.Empty<ReplayFrame>();
    }

    [Serializable]
    public struct ReplayUnit
    {
        public string sid;
        public int side;
    }

    [Serializable]
    public sealed class ReplayFrame
    {
        public float time;
        public ReplayPose[] poses = Array.Empty<ReplayPose>();
    }

    [Serializable]
    public struct ReplayPose
    {
        public float x, z, facing;
        public int hp;
        public bool walking;
    }
}
