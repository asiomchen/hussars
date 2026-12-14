using System;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless
{
    /// <summary><c>hussars-headless upgrades</c>: a nation's upgrade table as the simulation reads it, to check against the script (<c>_country_AddUpgrade</c>).</summary>
    internal static class UpgradesCommand
    {
        public const string Usage = "  hussars-headless upgrades [--nation eng] [--place engaca] [game-folder]   the nation's upgrades: id, kind, value, units, price, seconds, prerequisites\n";

        private static readonly string[] Kinds =
        {
            "none", "life%", "damage", "damage%", "protection", "shield", "enableunit", "food", "food%", "wood", "wood%", "stone", "stone%",
            "price%", "buildtime%", "attpause%", "attrange%", "attdispersion%", "healing", "fishing%", "geology", "balloon", "speed%", "fieldlife%",
            "inside", "insidemine", "attpause (one)", "gate",
        };

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            string nation = "eng", place = "";
            string? folder = null;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--nation": nation = Next(); break;
                    case "--place": place = Next(); break;
                    default: folder = args[i]; break;
                }
            }
            var data = GameImporter.Import(findInstall(folder));
            var n = data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}'");
            var table = UpgradeTable.FromScript(n.Country);
            var rows = table.All.Where(u => place == "" || u.Place == place).OrderBy(u => u.Place).ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
            Console.WriteLine($"{nation}: {table.All.Count} upgrades, {table.Links.Count} links, {table.EnabledUnits.Count} units open at the start; {rows.Count} shown");
            var names = new[] { "", "food", "wood", "stone", "gold", "iron", "coal" };
            foreach (var u in rows)
            {
                var price = string.Join(" ", Enumerable.Range(1, 6).Where(j => u.Price[j] != 0).Select(j => $"{u.Price[j]} {names[j]}"));
                var kind = u.Kind < Kinds.Length ? Kinds[u.Kind] : "kind " + u.Kind;
                var what = u.Kind == UpgradeType.PricePerc ? string.Join(" ", Enumerable.Range(1, 6).Where(j => u.PricePercent[j] != 0).Select(j => $"{u.PricePercent[j]}% {names[j]}")) : u.Value.ToString("0.###");
                Console.WriteLine($"  {u.Id,-26} {kind,-14} {what,-14} {(u.Kinds.Length > 0 ? "kinds " + string.Join(",", u.Kinds) + "  " : "")}{(u.Sids.Length > 0 ? string.Join(",", u.Sids.Take(4)) + (u.Sids.Length > 4 ? ",+" + (u.Sids.Length - 4) : "") : "")}  [{price}] {u.Time:0.###}s{(u.Enabled ? "" : " (locked)")}{(u.Individual ? " (one building)" : "")}{(u.Requires.Length > 0 ? " needs " + string.Join(",", u.Requires) : "")}");
            }
            return 0;
        }
    }
}
