using System;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless
{
    /// <summary><c>hussars-headless economy</c>: the P6 economy scenarios (gathering rates, build and train times) on the real game data.</summary>
    internal static class EconomyCommand
    {
        public const string Usage =
            "  hussars-headless economy [--nation eng] [--peasants 10] [--dist 6] [--minutes 5] [game-folder]\n";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            string nation = "eng";
            int peasants = 10;
            float dist = 6, minutes = 5;
            string? folder = null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--nation": nation = Next(); break;
                    case "--peasants": peasants = int.Parse(Next()); break;
                    case "--dist": dist = float.Parse(Next(), inv); break;
                    case "--minutes": minutes = float.Parse(Next(), inv); break;
                    default: folder = args[i]; break;
                }
            }

            var data = GameImporter.Import(findInstall(folder));
            var n = data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}'");
            UnitType T(string sid) => BattleCommand.Type(data, nation, sid);
            var peasant = T(n.Objects.First(o => !o.IsBuilding && Convert.ToInt32(o.Prop["usage"]) == 23).Sid);   // gc_obj_usage_peasant
            UnitType? Usage(int usage, Func<UnitType, bool>? also = null) =>
                n.Objects.Where(o => o.IsBuilding && Convert.ToInt32(o.Prop["usage"]) == usage).Select(o => T(o.Sid)).FirstOrDefault(t => also?.Invoke(t) ?? true);
            var ticks = (int)(minutes * 60 * World.TicksPerSecond);

            Console.WriteLine($"Economy ({nation}), {peasant.Sid}: speed {peasant.Speed:0.##} tiles/s, work loops food {peasant.WorkTime[1]:0.###}s wood {peasant.WorkTime[2]:0.###}s stone {peasant.WorkTime[3]:0.###}s, construct {peasant.ConstructTime:0.###}s");
            Console.WriteLine($"Gathering, {peasants} peasants, storehouse {dist} tiles from the resource, {minutes} min:");
            foreach (var (res, name, store) in new[] { (PlayerState.Food, "food", Usage(1)), (PlayerState.Wood, "wood", Usage(4)), (PlayerState.Stone, "stone", Usage(4)) })
            {
                if (store == null) { Console.WriteLine($"  {name}: no storehouse type"); continue; }
                var world = new World(1);
                world.Spawn(store, 0, 0, 0);
                var node = world.AddResource(res, dist, 0, int.MaxValue);
                for (var i = 0; i < peasants; i++) world.Gather(world.Spawn(peasant, 0, dist - 1, (i - peasants / 2f) * 0.4f), node);
                world.Player(0).Res[PlayerState.Food] = 1_000_000;   // upkeep never starves them
                var before = world.Player(0).Gathered[res];
                world.Run(ticks);
                var got = world.Player(0).Gathered[res] - before;
                Console.WriteLine($"  {name,-5} {got,6} in {minutes} min, {got / minutes:0.#}/min, {got / minutes / peasants:0.##}/min a peasant (via {store.Sid})");
            }
            var mine = Usage(7);
            if (mine != null)
            {
                var world = new World(1);
                var m = world.Spawn(mine, 0, 0, 0);
                for (var i = 0; i < mine.PeasantAbsorber; i++) world.Enter(world.Spawn(peasant, 0, 1, 0), m);
                world.Run(ticks);
                var res = Array.FindIndex(mine.Produce, v => v > 0);
                var got = world.Player(0).Gathered.Sum();
                Console.WriteLine($"  {mine.Sid} with {mine.PeasantAbsorber} inside: {got} resource {res} in {minutes} min, {got / minutes:0.#}/min");
            }

            Console.WriteLine("Build times (1 and N peasants):");
            foreach (var b in n.Objects.Where(o => o.IsBuilding).Select(o => T(o.Sid)).Where(t => t.BuildTime > 0).Take(12))
            {
                string Time(int count)
                {
                    var world = new World(1);
                    Array.Fill(world.Player(0).Res, 1_000_000);
                    var site = world.Found(b, 0, 0, 0)!;
                    for (var i = 0; i < count; i++) world.Build(world.Spawn(peasant, 0, 1, (i - count / 2f) * 0.3f), site);
                    var limit = 3 * 3600 * World.TicksPerSecond;
                    while (!site.Built && world.Tick < limit) world.Step();
                    return site.Built ? $"{world.Time:0.0}s" : "over 3 h";
                }
                Console.WriteLine($"  {b.Sid,-8} buildtime {b.BuildTime,8:0.##}  1: {Time(1),9}  {peasants}: {Time(peasants),9}");
            }
            Console.WriteLine("Train times (buildtime, s) and prices (food wood stone gold iron coal):");
            foreach (var t in n.Objects.Where(o => !o.IsBuilding).Select(o => T(o.Sid)).Where(t => t.BuildTime > 0).Take(15))
                Console.WriteLine($"  {t.Sid,-14} {t.BuildTime,7:0.##}  {string.Join(" ", Enumerable.Range(1, 6).Select(i => i < t.Price.Length ? t.Price[i] : 0))}");
            return 0;
        }
    }
}
