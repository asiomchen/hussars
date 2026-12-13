using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless.ParityRun
{
    /// <summary>Two blocks of units meet in an open field (<c>hussars-headless battle</c> and the combat and naval parity scenarios).</summary>
    public sealed class BattleSetup
    {
        public (int Count, string Sid)[] Sides { get; set; } = { (100, "pikeman"), (100, "musketeer") };
        public string Nation { get; set; } = "eng";
        public int Seed { get; set; } = 1;
        public float Gap { get; set; } = 20;
        public float Minutes { get; set; } = 5;
        /// <summary>Formation sid per side (LINE120), or null for a plain block.</summary>
        public string?[] Formations { get; } = new string?[2];
        public bool[] Stand { get; } = new bool[2];
    }

    public sealed class BattleRun
    {
        public World World { get; internal set; } = null!;
        public UnitType[] Types { get; internal set; } = null!;
        public Squad?[] Squads { get; internal set; } = null!;
        public int StartTick { get; internal set; }
        public int LimitTick { get; internal set; }
        public TimeSpan Elapsed { get; internal set; }

        public int Alive(int side) => World.Units.Count(u => u.Player == side && !u.Dead);
        public int HpLeft(int side) => World.Units.Where(u => u.Player == side && !u.Dead).Sum(u => u.Hp);
        /// <summary>Seconds of fighting: from the attack order to the end.</summary>
        public double Duration => (World.Tick - StartTick) * World.Dt;
        public string Why => Alive(0) == 0 || Alive(1) == 0 ? "one side gone" : World.Tick >= LimitTick ? "time limit" : "no damage for 30 s";
    }

    public static class BattleRunner
    {
        public static BattleRun Run(GameData data, GameInstall install, BattleSetup s, IReadOnlyDictionary<string, Formation>? formationTable = null,
            Action<BattleRun>? sample = null)
        {
            var types = s.Sides.Select(side => Type(data, s.Nation, side.Sid)).ToArray();
            var world = new World(s.Seed) { Projectiles = ProjectileType.FromScript(data.Weapons) };
            var squads = new Squad?[2];
            var forms = s.Formations.Any(f => f != null) ? formationTable ?? Formation.Load(install.Root) : null;
            for (var p = 0; p < 2; p++)
            {
                var dir = p == 0 ? -1 : 1;
                var facing = p == 0 ? 0 : (float)Math.PI;
                var men = new List<Unit>();
                for (var i = 0; i < s.Sides[p].Count; i++)   // 10 wide, 0.6 tiles apart, facing the other side
                    men.Add(world.Spawn(types[p], p, dir * (s.Gap / 2 + i / 10 * 0.6f), (i % 10 - 4.5f) * 0.6f, facing));
                if (s.Formations[p] is string f)
                {
                    if (!forms!.TryGetValue(f, out var form)) throw new ArgumentException($"no formation '{f}'");
                    UnitType Flag(string flag) => Type(data, s.Nation, data.Nations.First(x => x.Sid == s.Nation).Objects.First(o => o.Prop.TryGetValue(flag, out var v) && v is true).Sid);
                    var officer = world.Spawn(Flag("bofficer"), p, dir * s.Gap / 2, 0, facing);
                    var drummer = world.Spawn(Flag("bdrummer"), p, dir * s.Gap / 2, 0, facing);
                    squads[p] = world.FormSquad(form, officer, drummer, men, facing);
                    world.MoveSquad(squads[p]!, dir * s.Gap / 2, 0, facing);
                    squads[p]!.StandGround = s.Stand[p];
                }
            }
            // a squad walks into its slots first; a standing one then waits out the hold-mode time (37.5 s standing)
            if (squads.Any(q => q != null)) world.Run(10 * World.TicksPerSecond);
            while (squads.Any(q => q != null && q.StandGround && !q.HoldMode) && world.Time < 120) world.Step();
            for (var p = 0; p < 2; p++)
            {
                if (s.Stand[p]) continue;
                var target = p == 0 ? s.Gap : -s.Gap;
                if (squads[p] is Squad q) world.MoveSquad(q, target, 0, q.Facing, attack: true);
                else foreach (var u in world.Units.Where(u => u.Player == p)) world.Order(u, target, 0, attack: true);
            }
            var run = new BattleRun { World = world, Types = types, Squads = squads, StartTick = world.Tick };
            // a field battle, not an economy: both sides start rich so shot costs (iron, coal) never stop the guns
            for (var p = 0; p < 2; p++) Array.Fill(world.Player(p).Res, 1_000_000);
            sample?.Invoke(run);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            run.LimitTick = (int)(s.Minutes * 60 * World.TicksPerSecond);
            // stop when one side is gone, or nobody has lost hit points for 30 s (guns can't be attacked by pikemen: they are captured)
            int Hp() => world.Units.Sum(u => Math.Max(0, u.Hp));
            int lastHp = Hp(), lastChange = world.Tick;
            while (world.Tick < run.LimitTick && run.Alive(0) > 0 && run.Alive(1) > 0 && world.Tick - lastChange < 30 * World.TicksPerSecond)
            {
                world.Step();
                sample?.Invoke(run);
                if (world.Tick % World.TicksPerSecond != 0) continue;
                var hp = Hp();
                if (hp != lastHp) { lastHp = hp; lastChange = world.Tick; }
            }
            run.Elapsed = sw.Elapsed;
            return run;
        }

        public static UnitType Type(GameData data, string nation, string sid)
        {
            var n = data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}' ({string.Join(", ", data.Nations.Select(x => x.Sid))})");
            var o = n.Objects.FirstOrDefault(x => x.Sid == sid) ?? throw new ArgumentException($"{nation} has no unit or building '{sid}'");
            data.Cycles.TryGetValue(o.Motion?.AclFile ?? "", out var cycles);
            // shortcut: the clip table is looked up by unit sid, then acl lib name; the real link goes through the actor (ActorCatalog)
            if (!data.Animations.TryGetValue(sid, out var clips)) data.Animations.TryGetValue(o.Motion?.AclLib ?? "", out clips);
            return UnitType.FromScript(sid, o.Base, o.Prop, o.Motion?.WalkUnitsPerSecond ?? 0, cycles, clips);
        }
    }
}
