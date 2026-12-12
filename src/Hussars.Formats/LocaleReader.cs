using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Hussars.Formats
{
    /// <summary>
    /// Reads one language folder of data/locale (e.g. "en"). table.lib lists the tables (id and .lng path);
    /// each .lng has a text twin (.txt) with entries of the form:
    /// <code>
    /// \t@key
    /// first line
    /// second line
    /// </code>
    /// "%include(table;key)%" is resolved; other %placeholders% are left for the UI.
    /// </summary>
    public static class LocaleReader
    {
        /// <summary>Returns table id -> key -> text.</summary>
        public static Dictionary<string, Dictionary<string, string>> ReadLanguage(string languageDir, List<string>? problems = null)
        {
            var tables = new Dictionary<string, Dictionary<string, string>>();
            var lib = Path.Combine(languageDir, "table.lib");
            if (!File.Exists(lib)) return tables;

            foreach (Match m in Regex.Matches(GameEncoding.ReadText(lib), @"id\s*=\s*(\S+)\s+filename\s*=\s*(\S+)"))
            {
                var id = m.Groups[1].Value;
                var name = Path.GetFileNameWithoutExtension(m.Groups[2].Value.Replace('\\', '/'));
                var txt = Path.Combine(languageDir, name + ".txt");
                if (!File.Exists(txt))
                {
                    // table.lib lists some tables the game doesn't ship; only a lone binary .lng is worth reporting
                    if (File.Exists(Path.Combine(languageDir, name + ".lng")))
                        problems?.Add($"locale: {txt} missing (only the binary .lng is present)");
                    continue;
                }
                tables[id] = ParseEntries(GameEncoding.ReadText(txt));
            }

            foreach (var table in tables.Values)
                foreach (var key in new List<string>(table.Keys))
                    table[key] = Resolve(tables, table[key], 0);
            return tables;
        }

        public static Dictionary<string, string> ParseEntries(string text)
        {
            var entries = new Dictionary<string, string>();
            string? key = null;
            var value = new StringBuilder();
            void Flush()
            {
                if (key != null) entries[key] = value.ToString().TrimEnd('\n'); // blank lines before the next key aren't text
            }
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.StartsWith("\t@"))
                {
                    Flush();
                    key = line.Substring(2).Trim();
                    value.Clear();
                    continue;
                }
                if (key == null) continue;
                if (value.Length > 0) value.Append('\n');
                value.Append(line);
            }
            Flush();
            return entries;
        }

        private static readonly Regex Include = new Regex(@"%include\(([^;()]+);([^()]+)\)%");

        private static string Resolve(Dictionary<string, Dictionary<string, string>> tables, string text, int depth)
        {
            if (depth > 8 || text.IndexOf("%include(", System.StringComparison.Ordinal) < 0) return text;
            return Include.Replace(text, m =>
                tables.TryGetValue(m.Groups[1].Value, out var t) && t.TryGetValue(m.Groups[2].Value, out var v)
                    ? Resolve(tables, v, depth + 1)
                    : m.Value);
        }
    }
}
