using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless
{
    /// <summary><c>hussars-headless battle</c>: two blocks of units meet in an open field; prints who is left. The P5 parity scenarios.</summary>
    internal static class BattleCommand
    {
        public const string Usage =
            "  hussars-headless battle [--a 100 pikeman] [--b 100 musketeer] [--nation eng] [--seed N] [--gap 20] [--minutes 5]\n" +
            "      [--fa LINE120] [--fb KARE120] [--stand b] [game-folder]   squads in a formation (with officer and drummer); a standing side gets 40 s to reach hold mode\n";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            var sides = new[] { (Count: 100, Sid: "pikeman"), (Count: 100, Sid: "musketeer") };
            string nation = "eng";
            int seed = 1;
            float gap = 20, minutes = 5;
            string? folder = null;
            var formations = new string?[2];
            var stand = new bool[2];
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--a": sides[0] = (int.Parse(Next()), Next()); break;
                    case "--b": sides[1] = (int.Parse(Next()), Next()); break;
                    case "--nation": nation = Next(); break;
                    case "--seed": seed = int.Parse(Next()); break;
                    case "--gap": gap = float.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--minutes": minutes = float.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--fa": formations[0] = Next(); break;
                    case "--fb": formations[1] = Next(); break;
                    case "--stand": stand[Next() == "a" ? 0 : 1] = true; break;
                    default: folder = args[i]; break;
                }
            }

            var install = findInstall(folder);
            var data = GameImporter.Import(install);
            var types = sides.Select(s => Type(data, nation, s.Sid)).ToArray();
            var world = new World(seed) { Projectiles = ProjectileType.FromScript(data.Weapons) };
            var squads = new Squad?[2];
            var forms = formations.Any(f => f != null) ? Formation.Load(install.Root) : null;
            for (var p = 0; p < 2; p++)
            {
                var dir = p == 0 ? -1 : 1;
                var facing = p == 0 ? 0 : (float)Math.PI;
                var men = new List<Unit>();
                for (var i = 0; i < sides[p].Count; i++)   // 10 wide, 0.6 tiles apart, facing the other side
                    men.Add(world.Spawn(types[p], p, dir * (gap / 2 + i / 10 * 0.6f), (i % 10 - 4.5f) * 0.6f, facing));
                if (formations[p] is string f)
                {
                    if (!forms!.TryGetValue(f, out var form)) throw new ArgumentException($"no formation '{f}'");
                    UnitType Flag(string flag) => Type(data, nation, data.Nations.First(x => x.Sid == nation).Objects.First(o => o.Prop.TryGetValue(flag, out var v) && v is true).Sid);
                    var officer = world.Spawn(Flag("bofficer"), p, dir * gap / 2, 0, facing);
                    var drummer = world.Spawn(Flag("bdrummer"), p, dir * gap / 2, 0, facing);
                    squads[p] = world.FormSquad(form, officer, drummer, men, facing);
                    world.MoveSquad(squads[p]!, dir * gap / 2, 0, facing);
                    squads[p]!.StandGround = stand[p];
                }
            }
            // a squad walks into its slots first; a standing one then waits out the hold-mode time (37.5 s standing)
            if (squads.Any(q => q != null)) world.Run(10 * World.TicksPerSecond);
            while (squads.Any(q => q != null && q.StandGround && !q.HoldMode) && world.Time < 120) world.Step();
            for (var p = 0; p < 2; p++)
            {
                if (stand[p]) continue;
                var target = p == 0 ? gap : -gap;
                if (squads[p] is Squad q) world.MoveSquad(q, target, 0, q.Facing, attack: true);
                else foreach (var u in world.Units.Where(u => u.Player == p)) world.Order(u, target, 0, attack: true);
            }
            var start = world.Tick;
            // a field battle, not an economy: both sides start rich so shot costs (iron, coal) never stop the guns
            for (var p = 0; p < 2; p++) Array.Fill(world.Player(p).Res, 1_000_000);

            var sw = Stopwatch.StartNew();
            var limit = (int)(minutes * 60 * World.TicksPerSecond);
            int Alive(int p) => world.Units.Count(u => u.Player == p && !u.Dead);
            // stop when one side is gone, or nobody has lost hit points for 30 s (guns can't be attacked by pikemen: they are captured)
            int Hp() => world.Units.Sum(u => Math.Max(0, u.Hp));
            int lastHp = Hp(), lastChange = world.Tick;
            while (world.Tick < limit && Alive(0) > 0 && Alive(1) > 0 && world.Tick - lastChange < 30 * World.TicksPerSecond)
            {
                world.Step();
                if (world.Tick % World.TicksPerSecond != 0) continue;
                var hp = Hp();
                if (hp != lastHp) { lastHp = hp; lastChange = world.Tick; }
            }

            Console.WriteLine($"Battle {sides[0].Count} {types[0].Sid} vs {sides[1].Count} {types[1].Sid} ({nation}), gap {gap} tiles, seed {seed}");
            foreach (var (t, w) in types.Select((t, p) => (t, p)))
                Console.WriteLine($"  {t.Sid,-12} hp {t.MaxHp}, speed {t.Speed:0.##} tiles/s, weapons {string.Join("; ", t.Weapons.Select(x => $"kind {x.Kind} proj {x.ProjectileId} dmg {x.Damage} range {x.RangeMin:0.#}-{x.RangeMax:0.#} pause {x.Pause:0.###}s prepare {x.PrepareTime:0.###}s cycle {x.CycleTime:0.###}s"))}");
            var why = Alive(0) == 0 || Alive(1) == 0 ? "one side gone" : world.Tick >= limit ? "time limit" : "no damage for 30 s";
            foreach (var q in squads.Where(q => q != null))
                Console.WriteLine($"  side {(char)('A' + q!.Player)} squad {q.Formation.Sid}: damage +{q.Formation.BonusDamage} shield +{q.Formation.BonusShield} (hold +{q.Formation.BonusDamageHold}/+{q.Formation.BonusShieldHold}), hold mode {(q.HoldMode ? "on" : "off")}");
            Console.WriteLine($"  ended at {world.Time:0.0} game-seconds ({(world.Tick - start) * World.Dt:0.0} s of fighting), {why} ({world.Tick} ticks, {sw.Elapsed.TotalMilliseconds:0} ms)");
            for (var p = 0; p < 2; p++)
            {
                var mine = world.Units.Where(u => u.Player == p).ToList();
                var alive = mine.Where(u => !u.Dead).ToList();
                Console.WriteLine($"  side {(char)('A' + p)}: {alive.Count}/{mine.Count} alive, hp left {alive.Sum(u => u.Hp)}, hits {mine.Sum(u => u.Hits)}, kills {mine.Sum(u => u.Kills)}");
            }
            Console.WriteLine($"  checksum {world.Checksum():x16}");
            return 0;
        }

        internal static UnitType Type(GameData data, string nation, string sid)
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
