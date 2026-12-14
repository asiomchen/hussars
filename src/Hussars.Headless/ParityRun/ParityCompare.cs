using System;
using System.Collections.Generic;
using System.Linq;

namespace Hussars.Headless.ParityRun
{
    /// <summary>Mean, spread and range of a list of values.</summary>
    public readonly struct Spread
    {
        public Spread(IReadOnlyCollection<double> values)
        {
            N = values.Count;
            if (N == 0) { Mean = Min = Max = Sd = double.NaN; return; }
            var mean = values.Average();
            Mean = mean;
            Min = values.Min();
            Max = values.Max();
            Sd = N > 1 ? Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (N - 1)) : 0;
        }

        public int N { get; }
        public double Mean { get; }
        public double Min { get; }
        public double Max { get; }
        public double Sd { get; }
    }

    /// <summary>How close ours must be to the original, per area (PLAN P6, "Tolerances").</summary>
    public readonly struct Tolerance
    {
        public Tolerance(bool range, double relative, double absolute) { Range = range; Relative = relative; Absolute = absolute; }

        /// <summary>True: our mean must fall inside the original's [min, max], widened. False: within a fraction of the original's mean.</summary>
        public bool Range { get; }
        public double Relative { get; }
        /// <summary>The smallest difference that always passes, for values near zero.</summary>
        public double Absolute { get; }

        /// <summary>
        /// Single-unit timings 5%; combat and naval fights 10% around the original's range (a count within 1, a time within 1 s);
        /// economy rates and times 5% (gathering by ten peasants: the original's range widened by 10%); map statistics 15%.
        /// </summary>
        public static Tolerance For(string area, string kind, string measure)
        {
            switch (area)
            {
                case "combat":
                case "naval":
                    if (kind == "battle" || kind == "volley")
                        return new Tolerance(true, 0.10, measure.StartsWith("alive") ? 1 : measure.StartsWith("hp") ? 50 : measure.StartsWith("kills") ? 0.5 : 1);
                    return new Tolerance(false, 0.05, 0.05);
                case "economy":
                    // ten peasants wandering between fields and trees vary from run to run: inside the original's range, widened by 10%
                    if (kind == "gather") return new Tolerance(true, 0.10, 0.5);
                    return new Tolerance(false, 0.05, 0.5);
                case "maps": return new Tolerance(false, 0.15, 0.01);
                default: return new Tolerance(false, 0.05, 0.02);   // timing
            }
        }

        /// <summary>The accepted interval for our mean, given the original's runs.</summary>
        public (double Low, double High) Accepted(Spread original)
        {
            if (Range)
            {
                var low = original.Min - Math.Max(Math.Abs(original.Min) * Relative, Absolute);
                var high = original.Max + Math.Max(Math.Abs(original.Max) * Relative, Absolute);
                return (low, high);
            }
            var width = Math.Max(Math.Abs(original.Mean) * Relative, Absolute);
            // the original varies between runs too: anything inside what it measured is accepted as well
            if (original.N > 1) return (Math.Min(original.Mean - width, original.Min), Math.Max(original.Mean + width, original.Max));
            return (original.Mean - width, original.Mean + width);
        }
    }

    /// <summary>Ours against the original for one measure of one scenario.</summary>
    public sealed class MeasureComparison
    {
        public MeasureComparison(string measure, Spread ours, Spread original, Tolerance tolerance)
        {
            Measure = measure; Ours = ours; Original = original; Tolerance = tolerance;
            (Low, High) = tolerance.Accepted(original);
            // a range check on a noisy measure (a cannon volley kills 0 to 11 men a shot) also allows two standard errors of our own mean,
            // since the mean of a few seeds wanders by that much; tight measures have a standard error near zero and are unaffected
            if (tolerance.Range && ours.N > 1 && !double.IsNaN(ours.Sd))
            {
                var margin = 2 * ours.Sd / Math.Sqrt(ours.N);
                Low -= margin; High += margin;
            }
            Within = !double.IsNaN(ours.Mean) && ours.Mean >= Low - 1e-9 && ours.Mean <= High + 1e-9;
        }

        public string Measure { get; }
        public Spread Ours { get; }
        public Spread Original { get; }
        public Tolerance Tolerance { get; }
        public double Low { get; private set; }
        public double High { get; private set; }
        public bool Within { get; }
    }

    public sealed class ScenarioComparison
    {
        public ScenarioComparison(ParityScenario scenario, IReadOnlyList<MeasureComparison> measures, string? skipped)
        {
            Scenario = scenario; Measures = measures; Skipped = skipped;
        }

        public ParityScenario Scenario { get; }
        public IReadOnlyList<MeasureComparison> Measures { get; }
        /// <summary>Why nothing was compared (no runs of the original yet, a manual scenario), or null.</summary>
        public string? Skipped { get; }
        public bool Passed => Skipped == null && Measures.All(m => m.Within);
    }

    public static class ParityCompare
    {
        /// <summary>
        /// Plays our side of every scenario that has at least one run of the original, over <paramref name="seeds"/> seeds, and
        /// compares each measure the original reports. Scenarios without runs, and manual ones, are returned as skipped.
        /// </summary>
        public static List<ScenarioComparison> Compare(IEnumerable<ParityScenario> scenarios, ParityContext context, int seeds, Action<string>? progress = null)
        {
            var result = new List<ScenarioComparison>();
            foreach (var s in scenarios)
            {
                if (s.Kind == "manual") { result.Add(new ScenarioComparison(s, Array.Empty<MeasureComparison>(), "manual: measured by hand, not simulated")); continue; }
                if (s.Runs.Count == 0) { result.Add(new ScenarioComparison(s, Array.Empty<MeasureComparison>(), "no run of the original yet")); continue; }
                progress?.Invoke(s.ToString());
                var ours = ParityScenarios.RunOurs(context, s, seeds);
                var measures = new List<MeasureComparison>();
                foreach (var name in s.Runs.SelectMany(r => r.Keys).Distinct())
                {
                    var theirs = new Spread(s.Runs.Where(r => r.ContainsKey(name)).Select(r => r[name]).ToList());
                    var mine = ours.TryGetValue(name, out var list) ? new Spread(list) : new Spread(Array.Empty<double>());
                    measures.Add(Compare(s, name, mine, theirs));
                }
                result.Add(new ScenarioComparison(s, measures, null));
            }
            return result;
        }

        public static MeasureComparison Compare(ParityScenario s, string measure, Spread ours, Spread original) =>
            new MeasureComparison(measure, ours, original, Tolerance.For(s.Area, s.Kind, measure));

        public static string Format(IEnumerable<ScenarioComparison> results)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var r in results)
            {
                if (r.Skipped != null) { sb.AppendLine($"  skip  {r.Scenario,-40} {r.Skipped}"); continue; }
                sb.AppendLine($"  {(r.Passed ? "ok  " : "FAIL")}  {r.Scenario}");
                foreach (var m in r.Measures)
                    sb.AppendLine($"        {m.Measure,-14} ours {m.Ours.Mean,9:0.###} (sd {m.Ours.Sd:0.###}, {m.Ours.Min:0.###}..{m.Ours.Max:0.###})   original {m.Original.Mean,9:0.###} (sd {m.Original.Sd:0.###}, {m.Original.Min:0.###}..{m.Original.Max:0.###}, n {m.Original.N})   accepted {m.Low:0.###}..{m.High:0.###}  {(m.Within ? "" : "OUT")}");
            }
            return sb.ToString();
        }
    }
}
