using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Hussars.Importer;

namespace Hussars.Skirmish
{
    /// <summary>
    /// A saved game: the lobby options, how many ticks were played and every order the human gave with its tick. The simulation is
    /// deterministic (docs/sim.md), so loading generates the same map and replays the orders (about 3 s for 14 game minutes).
    /// shortcut: replay instead of a state dump, so a save made by a build with different sim rules does not load; the checksum catches that.
    /// </summary>
    public sealed class SkirmishSave
    {
        public const string Magic = "hussars-save 1";
        public string Name { get; set; } = "";
        public DateTime SavedAt { get; set; }
        public SkirmishOptions Options { get; set; } = new SkirmishOptions();
        public int Ticks { get; set; }
        public ulong Checksum { get; set; }
        public List<string> Orders { get; set; } = new List<string>();

        public float Minutes => Ticks / (float)Hussars.Sim.World.TicksPerSecond / 60;

        public static SkirmishSave Of(SkirmishSession game, string name) => new SkirmishSave
        {
            Name = name, SavedAt = DateTime.Now, Options = game.Options, Ticks = game.World.Tick, Checksum = game.World.Checksum(), Orders = game.Log.ToList(),
        };

        public void Write(string path)
        {
            var o = Options;
            var inv = CultureInfo.InvariantCulture;
            var lines = new List<string>
            {
                Magic, "name=" + Name.Replace('\n', ' '), "saved=" + SavedAt.ToString("o", inv),
                "options=" + o.Encode(),
                "ticks=" + Ticks, "checksum=" + Checksum.ToString(inv), "orders",
            };
            lines.AddRange(Orders);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllLines(path, lines);
        }

        /// <summary>Null when the file is not a save of this version.</summary>
        public static SkirmishSave? Read(string path)
        {
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length < 7 || lines[0] != Magic) return null;
                string Value(string key) => lines.First(l => l.StartsWith(key + "=", StringComparison.Ordinal)).Substring(key.Length + 1);
                var inv = CultureInfo.InvariantCulture;
                return new SkirmishSave
                {
                    Name = Value("name"),
                    SavedAt = DateTime.Parse(Value("saved"), inv, DateTimeStyles.RoundtripKind),
                    Options = SkirmishOptions.Decode(Value("options")) ?? throw new FormatException("options"),
                    Ticks = int.Parse(Value("ticks"), inv),
                    Checksum = ulong.Parse(Value("checksum"), inv),
                    Orders = lines.Skip(Array.IndexOf(lines, "orders") + 1).Where(l => l.Length > 0).ToList(),
                };
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is InvalidOperationException || e is IndexOutOfRangeException) { return null; }
        }

        /// <summary>Plays the save back to its tick. <paramref name="matches"/> is false when the replay ended in a different state (a save from other rules).</summary>
        public SkirmishSession Restore(GameInstall install, GameData data, out bool matches, Hussars.Sim.MapGen.GeneratedMap? map = null)
        {
            var game = SkirmishSession.Create(install, data, Options, map);
            var next = 0;
            while (game.World.Tick < Ticks)
            {
                while (next < Orders.Count && game.ApplyOrder(Orders[next], game.World.Tick)) next++;
                game.Tick();
            }
            while (next < Orders.Count && game.ApplyOrder(Orders[next], game.World.Tick)) next++;   // orders given after the last tick
            matches = game.World.Checksum() == Checksum;
            return game;
        }
    }
}
