using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Hussars.Formats;
using Hussars.Sim;

namespace Hussars.Headless.ParityRun
{
    internal sealed class ReplayCapture
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { IncludeFields = true };
        private readonly List<ReplayFrame> _frames = new List<ReplayFrame>();

        public void Sample(BattleRun run)
        {
            // Eight render samples per game second. The simulation still runs at its normal tick rate.
            if ((run.World.Tick - run.StartTick) % (World.TicksPerSecond / 8) == 0)
                AddFrame(run);
        }

        public void Write(string path, string scenario, BattleSetup setup, BattleRun run)
        {
            if (_frames.Count == 0 || _frames[_frames.Count - 1].time != (float)run.Duration)
                AddFrame(run);

            var replay = new BattleReplay
            {
                scenario = scenario, nation = setup.Nation, seed = setup.Seed,
                units = run.World.Units.Select(unit => new ReplayUnit { sid = unit.Type.Sid, side = unit.Player }).ToArray(),
                frames = _frames.ToArray(),
            };
            using var output = File.Create(path);
            JsonSerializer.Serialize(output, replay, JsonOptions);
        }

        private void AddFrame(BattleRun run)
        {
            var poses = run.World.Units.Select(unit => new ReplayPose
            {
                x = unit.X, z = unit.Z, facing = unit.Facing, hp = unit.Hp, walking = unit.Walking,
            }).ToArray();
            _frames.Add(new ReplayFrame { time = (float)run.Duration, poses = poses });
        }
    }
}
