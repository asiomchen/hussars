using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Hussars.Headless.ParityRun
{
    /// <summary>One scenario of a parity CSV: its settings, and one measured row per run of the original game.</summary>
    public sealed class ParityScenario
    {
        public ParityScenario(string area, string id, string kind, IReadOnlyDictionary<string, string> settings)
        {
            Area = area; Id = id; Kind = kind; Settings = settings;
        }

        public string Area { get; }
        public string Id { get; }
        public string Kind { get; }
        public IReadOnlyDictionary<string, string> Settings { get; }
        /// <summary>Measured values of the original, one dictionary per run that has at least one value. Empty until measured.</summary>
        public List<Dictionary<string, double>> Runs { get; } = new List<Dictionary<string, double>>();

        public string Text(string key, string fallback = "") => Settings.TryGetValue(key, out var v) ? v : fallback;

        public double Num(string key, double fallback = 0) =>
            Settings.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        public int Int(string key, int fallback = 0) => (int)Math.Round(Num(key, fallback));

        public override string ToString() => $"{Area}/{Id}";
    }

    /// <summary>
    /// Reads <c>tests/parity/*.csv</c>. Columns: <c>scenario, kind, settings, run, notes</c> and then one column per measured
    /// value. <c>settings</c> is <c>key=value;key=value</c>. A row with at least one number in a measure column is one run of
    /// the original; rows without numbers are the empty template the person at the Windows PC fills in. Lines starting with
    /// <c>#</c> are comments.
    /// </summary>
    public static class ParityFiles
    {
        public static readonly string[] Areas = { "timing", "combat", "naval", "economy", "maps" };
        private static readonly string[] FixedColumns = { "scenario", "kind", "settings", "run", "notes" };

        /// <summary>The <c>tests/parity</c> folder, found from the working directory or the program's folder upwards; null if not found.</summary>
        public static string? FindDirectory()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    var candidate = Path.Combine(dir.FullName, "tests", "parity");
                    if (Directory.Exists(candidate)) return candidate;
                }
            return null;
        }

        public static string PathOf(string directory, string area) => Path.Combine(directory, area + ".csv");

        public static List<ParityScenario> Load(string directory, string area)
        {
            var path = PathOf(directory, area);
            return File.Exists(path) ? Parse(area, File.ReadAllText(path)) : new List<ParityScenario>();
        }

        public static List<ParityScenario> Parse(string area, string text)
        {
            var rows = Csv.Parse(text);
            var scenarios = new List<ParityScenario>();
            if (rows.Count == 0) return scenarios;
            var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
            int Col(string name) => Array.IndexOf(header, name);
            int idCol = Col("scenario"), kindCol = Col("kind"), settingsCol = Col("settings");
            if (idCol < 0 || kindCol < 0 || settingsCol < 0) throw new InvalidDataException($"{area}.csv: needs the columns scenario, kind and settings");
            var measureCols = Enumerable.Range(0, header.Length).Where(i => !FixedColumns.Contains(header[i]) && header[i] != "").ToArray();
            var byId = new Dictionary<string, ParityScenario>();
            for (var r = 1; r < rows.Count; r++)
            {
                var row = rows[r];
                string Cell(int i) => i >= 0 && i < row.Length ? row[i].Trim() : "";
                var id = Cell(idCol);
                if (id == "") continue;
                if (!byId.TryGetValue(id, out var scenario))
                {
                    scenario = new ParityScenario(area, id, Cell(kindCol), ParseSettings(Cell(settingsCol)));
                    byId[id] = scenario;
                    scenarios.Add(scenario);
                }
                var run = new Dictionary<string, double>();
                foreach (var c in measureCols)
                {
                    var cell = Cell(c);
                    if (cell == "") continue;
                    if (!double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                        throw new InvalidDataException($"{area}.csv line {r + 1}: '{cell}' in column {header[c]} is not a number");
                    run[header[c]] = v;
                }
                if (run.Count > 0) scenario.Runs.Add(run);
            }
            return scenarios;
        }

        public static Dictionary<string, string> ParseSettings(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq > 0) d[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }
            return d;
        }
    }

    /// <summary>A small CSV reader and writer: commas, double quotes, CRLF or LF, <c>#</c> comment lines.</summary>
    public static class Csv
    {
        public static List<string[]> Parse(string text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            var any = false;
            void EndRow()
            {
                row.Add(cell.ToString());
                cell.Clear();
                if (row.Count > 1 || row[0].Trim().Length > 0)
                    if (!(row[0].TrimStart().StartsWith("#", StringComparison.Ordinal) && !any)) rows.Add(row.ToArray());
                row.Clear();
                any = false;
            }
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else cell.Append(c);
                    continue;
                }
                switch (c)
                {
                    case '"': quoted = true; any = true; break;
                    case ',': row.Add(cell.ToString()); cell.Clear(); break;
                    case '\r': break;
                    case '\n': EndRow(); break;
                    default: cell.Append(c); break;
                }
            }
            if (cell.Length > 0 || row.Count > 0) EndRow();
            // a comment line is one whose first cell starts with '#': dropped above unless it was quoted
            return rows;
        }

        public static string Escape(string value) =>
            value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
