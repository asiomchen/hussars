using System;
using System.Globalization;
using System.Linq;
using Hussars.Headless.ParityRun;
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
            var setup = new BattleSetup();
            string? folder = null;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--a": setup.Sides[0] = (int.Parse(Next()), Next()); break;
                    case "--b": setup.Sides[1] = (int.Parse(Next()), Next()); break;
                    case "--nation": setup.Nation = Next(); break;
                    case "--seed": setup.Seed = int.Parse(Next()); break;
                    case "--gap": setup.Gap = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--minutes": setup.Minutes = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--fa": setup.Formations[0] = Next(); break;
                    case "--fb": setup.Formations[1] = Next(); break;
                    case "--stand": setup.Stand[Next() == "a" ? 0 : 1] = true; break;
                    default: folder = args[i]; break;
                }
            }

            var install = findInstall(folder);
            var data = GameImporter.Import(install);
            var run = BattleRunner.Run(data, install, setup);
            var world = run.World;
            var sides = setup.Sides;
            var types = run.Types;

            Console.WriteLine($"Battle {sides[0].Count} {types[0].Sid} vs {sides[1].Count} {types[1].Sid} ({setup.Nation}), gap {setup.Gap} tiles, seed {setup.Seed}");
            foreach (var type in types)
            {
                var weapons = type.Weapons.Select(weapon =>
                {
                    var description = $"kind {weapon.Kind} proj {weapon.ProjectileId} dmg {weapon.Damage} range {weapon.RangeMin:0.#}-{weapon.RangeMax:0.#} pause {weapon.Pause:0.###}s";
                    return type.Water ? description : $"{description} prepare {weapon.PrepareTime:0.###}s cycle {weapon.CycleTime:0.###}s";
                });
                Console.WriteLine($"  {type.Sid,-12} hp {type.MaxHp}, speed {type.Speed:0.##} tiles/s, turn {type.TurnRate:0.#}°/s, weapons {string.Join("; ", weapons)}");
            }
            foreach (var q in run.Squads.Where(q => q != null))
                Console.WriteLine($"  side {(char)('A' + q!.Player)} squad {q.Formation.Sid}: damage +{q.Formation.BonusDamage} shield +{q.Formation.BonusShield} (hold +{q.Formation.BonusDamageHold}/+{q.Formation.BonusShieldHold}), hold mode {(q.HoldMode ? "on" : "off")}");
            Console.WriteLine($"  ended at {world.Time:0.0} game-seconds ({run.Duration:0.0} s of fighting), {run.Why} ({world.Tick} ticks, {run.Elapsed.TotalMilliseconds:0} ms)");
            for (var p = 0; p < 2; p++)
            {
                var mine = world.Units.Where(u => u.Player == p).ToList();
                var alive = mine.Where(u => !u.Dead).ToList();
                Console.WriteLine($"  side {(char)('A' + p)}: {alive.Count}/{mine.Count} alive, hp left {alive.Sum(u => u.Hp)}, hits {mine.Sum(u => u.Hits)}, kills {mine.Sum(u => u.Kills)}");
            }
            Console.WriteLine($"  checksum {world.Checksum():x16}");
            return 0;
        }

        internal static UnitType Type(GameData data, string nation, string sid) => BattleRunner.Type(data, nation, sid);
    }
}
