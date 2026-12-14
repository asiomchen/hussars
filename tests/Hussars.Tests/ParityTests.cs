using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Headless.ParityRun;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>
    /// Runs our side of the scenarios in <c>tests/parity/*.csv</c> against the numbers measured in the original game (PLAN P6).
    /// Skipped while a CSV has no runs, and when there is no Cossacks 3 install (CI has none).
    /// </summary>
    public sealed class ParityAgainstOriginalTests
    {
        private static readonly Lazy<ParityContext> Context = new Lazy<ParityContext>(() =>
        {
            var install = InstallLocator.Find(null)!;
            return new ParityContext(install, GameImporter.Import(install));
        });

        private const int Seeds = 3;   // parity-run uses 10; three keep the test quick

        private static void Check(string area)
        {
            var scenarios = ParityFiles.Load(ParityFiles.FindDirectory()!, area).Where(s => s.Runs.Count > 0 && s.Kind != "manual").ToList();
            var results = ParityCompare.Compare(scenarios, Context.Value, Seeds);
            var failed = results.Where(r => !r.Passed).ToList();
            Assert.True(failed.Count == 0, "Outside tolerance (hussars-headless parity-run --area " + area + "):\n" + ParityCompare.Format(failed));
        }

        [ParityFact("timing")] public void SingleUnitTimings() => Check("timing");
        [ParityFact("combat")] public void LandCombat() => Check("combat");
        [ParityFact("naval")] public void ShipCombatAndSailing() => Check("naval");
        [ParityFact("economy")] public void EconomyRatesAndTimes() => Check("economy");
        [ParityFact("maps")] public void MapStatistics() => Check("maps");
    }

    /// <summary>A fact that is skipped until the area's CSV has a measured run and a game install is present.</summary>
    public sealed class ParityFactAttribute : Xunit.FactAttribute
    {
        public ParityFactAttribute(string area)
        {
            var dir = ParityFiles.FindDirectory();
            if (dir == null) { Skip = "tests/parity not found"; return; }
            if (!ParityFiles.Load(dir, area).Any(s => s.Runs.Count > 0 && s.Kind != "manual"))
            {
                Skip = $"tests/parity/{area}.csv has no runs of the original yet";
                return;
            }
            if (InstallLocator.Find(null) == null) Skip = "no Cossacks 3 install (set " + InstallLocator.EnvironmentVariable + ")";
        }
    }

    /// <summary>The parity harness itself, on made-up numbers: no game needed.</summary>
    public sealed class ParityHarnessTests
    {
        [Fact]
        public void CsvReadsQuotesCommentsAndBlankLines()
        {
            var rows = Csv.Parse("# a comment, with, commas\nname,value\n\n\"a, b\",\"say \"\"hi\"\"\"\r\nc,\n");
            Assert.Equal(3, rows.Count);
            Assert.Equal(new[] { "a, b", "say \"hi\"" }, rows[1]);
            Assert.Equal(new[] { "c", "" }, rows[2]);
        }

        [Fact]
        public void ScenarioRowsWithNumbersAreRunsAndEmptyOnesAreTemplate()
        {
            var text = "# header\nscenario,kind,settings,run,notes,duration_s,alive_a\n" +
                       "c1,battle,a=100 pikeman;b=100 musketeer;gap=20,1,first,23.5,90\n" +
                       "c1,battle,a=100 pikeman;b=100 musketeer;gap=20,2,,25,88\n" +
                       "c1,battle,a=100 pikeman;b=100 musketeer;gap=20,3,,,\n" +
                       "c2,walk,unit=pikeman,1,,,\n";
            var scenarios = ParityFiles.Parse("combat", text);
            Assert.Equal(2, scenarios.Count);
            Assert.Equal(2, scenarios[0].Runs.Count);
            Assert.Equal(23.5, scenarios[0].Runs[0]["duration_s"]);
            Assert.Equal("100 pikeman", scenarios[0].Text("a"));
            Assert.Equal(20, scenarios[0].Num("gap"));
            Assert.Empty(scenarios[1].Runs);
        }

        [Fact]
        public void ANonNumberInAMeasureColumnIsAnError()
        {
            Assert.Throws<InvalidDataException>(() => ParityFiles.Parse("timing", "scenario,kind,settings,run,notes,seconds\nw,walk,unit=x,1,,fast\n"));
        }

        [Fact]
        public void CommittedCsvsParseAndNameKnownKinds()
        {
            var dir = ParityFiles.FindDirectory();
            Assert.NotNull(dir);
            foreach (var area in ParityFiles.Areas)
            {
                var scenarios = ParityFiles.Load(dir!, area);
                Assert.NotEmpty(scenarios);
                Assert.All(scenarios, s => Assert.Contains(s.Kind, ParityScenarios.Kinds));
                Assert.Equal(scenarios.Count, scenarios.Select(s => s.Id).Distinct().Count());
            }
        }

        [Theory]
        [InlineData(0.25, 1)]
        [InlineData(0.75, 0)]
        public void ShipChannelReportsWhetherTheHullPassed(double radius, int passes)
        {
            var boat = new ObjectData
            {
                Sid = "testboat",
                Base = { ["maxhp"] = 100 },
                Prop = { ["media"] = 1, ["radius"] = radius },
                Motion = new MotionData { WalkUnitsPerSecond = 2 },
            };
            var data = new GameData { Nations = { new NationData { Sid = "eng", Objects = { boat } } } };
            var context = new ParityContext(new GameInstall("", InstallSource.Manual), data);
            var scenario = new ParityScenario("naval", "test_channel", "shipchannel",
                new Dictionary<string, string> { ["unit"] = boat.Sid });

            Assert.Equal((double)passes, ParityScenarios.RunOne(context, scenario, 1)["passes"]);
        }

        [Fact]
        public void RangeToleranceWidensTheOriginalsRangeByTenPercent()
        {
            var original = new Spread(new[] { 80.0, 90.0, 100.0 });
            var tolerance = Tolerance.For("combat", "battle", "duration_s");
            var (low, high) = tolerance.Accepted(original);
            Assert.Equal(72, low, 6);
            Assert.Equal(110, high, 6);
            Assert.True(new MeasureComparison("duration_s", new Spread(new[] { 109.0 }), original, tolerance).Within);
            Assert.False(new MeasureComparison("duration_s", new Spread(new[] { 111.0 }), original, tolerance).Within);
        }

        [Fact]
        public void RangeToleranceAlsoAllowsTwoStandardErrorsOfOurOwnNoisyMean()
        {
            var original = new Spread(new[] { 2.75, 2.8, 3.3 });   // accepted 2.25..3.83 on its own
            var tolerance = Tolerance.For("combat", "volley", "kills_per_shot");
            Assert.False(new MeasureComparison("kills_per_shot", new Spread(new[] { 4.2, 4.2, 4.2 }), original, tolerance).Within);   // steady: no slack
            Assert.True(new MeasureComparison("kills_per_shot", new Spread(new[] { 1.0, 5.4, 6.0 }), original, tolerance).Within);   // mean 4.13, se 1.6
        }
        [Fact]
        public void CountsGetAnAbsoluteSlackNearZero()
        {
            var original = new Spread(new[] { 0.0, 0.0, 0.0 });
            var tolerance = Tolerance.For("combat", "battle", "alive_a");
            Assert.True(new MeasureComparison("alive_a", new Spread(new[] { 1.0 }), original, tolerance).Within);
            Assert.False(new MeasureComparison("alive_a", new Spread(new[] { 2.0 }), original, tolerance).Within);
        }

        [Theory]
        [InlineData("timing", "walk", 100, 104.9, true)]
        [InlineData("timing", "walk", 100, 105.1, false)]
        [InlineData("economy", "gather", 1000, 951, true)]
        [InlineData("economy", "gather", 1000, 899, false)]   // one original run: its range is a point, widened by 10%
        [InlineData("economy", "build", 1000, 951, true)]
        [InlineData("economy", "build", 1000, 949, false)]
        [InlineData("maps", "map", 0.4, 0.45, true)]
        [InlineData("maps", "map", 0.4, 0.47, false)]
        public void RelativeTolerancesAreFiveFivePercentAndFifteen(string area, string kind, double original, double ours, bool within)
        {
            var scenario = new ParityScenario(area, "x", kind, new Dictionary<string, string>());
            var m = ParityCompare.Compare(scenario, "m", new Spread(new[] { ours }), new Spread(new[] { original }));
            Assert.Equal(within, m.Within);
        }

        [Fact]
        public void SpreadOfOneValueHasNoDeviation()
        {
            var s = new Spread(new[] { 4.0 });
            Assert.Equal(0, s.Sd);
            Assert.Equal(4, s.Mean);
            Assert.True(double.IsNaN(new Spread(Array.Empty<double>()).Mean));
        }

        [Fact]
        public void MapStatsMeasureWaterTreesMinesAndStartSpacing()
        {
            // a 4x4 tile map: 25 corners, the left column of five under water
            var heights = new float[25];
            for (var x = 0; x < 5; x++)
                for (var z = 0; z < 5; z++) heights[x * 5 + z] = x == 0 ? -1 : 1;
            var terrain = new MapTerrain(4, 4, heights, new byte[4 * 4 * 37]);
            var objects = new List<MapObject>
            {
                new MapObject("landscape", "pine1", "", 1, 0, 1), new MapObject("landscape", "pine2", "", 0, 0, 0),
                new MapObject("landscape", "stones1", "", 0, 0, 1), new MapObject("landscape", "minegold", "", 3, 0, 4),
                new MapObject("units", "peaeng", "0", 0, 0, 0), new MapObject("units", "peaeng", "1", 6, 0, 8),
            };
            var starts = MapStats.StartsFromUnits(objects);
            var stats = MapStats.Compute(terrain, objects, starts);
            Assert.Equal(5 / 25.0, stats["water_share"], 6);
            Assert.Equal(2 / 16.0 * 100, stats["trees_per_100"], 6);
            Assert.Equal(1 / 16.0 * 100, stats["stones_per_100"], 6);
            Assert.Equal(1, stats["mines"]);
            Assert.Equal(10, stats["start_spacing"], 6);
            Assert.Equal((Math.Sqrt(9 + 16) + Math.Sqrt(9 + 16)) / 2, stats["mine_dist"], 6);
            Assert.Equal(0.8, stats["height_sd"], 6);
        }
    }
}
