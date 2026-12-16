using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    public sealed class EndGameTests
    {
        private static UnitType Soldier(string sid, int score, int hp = 100) => new UnitType
        {
            Sid = sid, MaxHp = hp, Score = score, Protection = new int[10], Material = 1,
        };

        private static UnitType Attacker(int score) => new UnitType
        {
            Sid = "attacker", MaxHp = 100, Score = score, Protection = new int[10], Material = 1, Speed = 1.2f,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 1000, RangeMax = 2, RangeMin = 0, CycleTime = 0.1f } },
        };

        [Fact]
        public void SpawnAddsScoreAndProducedAndSamplesEveryFiveGameSeconds()
        {
            var w = new World(1);
            w.Spawn(Soldier("pike", 10), 0, 0, 0);
            var pl = w.Player(0);
            Assert.Equal(10, pl.Score);
            Assert.Equal(1, pl.Produced["pike"]);

            w.Step();   // game time 0
            Assert.Single(pl.PopulationSamples);
            Assert.Equal(1, pl.PopulationSamples[0]);
            Assert.Equal(10, pl.ScoreSamples[0]);

            w.Run(5 * World.TicksPerSecond - 1);
            Assert.Single(pl.ScoreSamples);
            w.Step();   // game time 5 s
            Assert.Equal(2, pl.ScoreSamples.Count);
            Assert.Equal(10, pl.ScoreSamples[1]);
            Assert.Equal(1, pl.PopulationSamples[1]);
        }

        [Fact]
        public void KillingAnEnemyAddsTwiceItsScoreAndLossIsClampedAtZero()
        {
            var w = new World(1);
            var attacker = w.Spawn(Attacker(5), 0, 0, 0);
            var victim = w.Spawn(Soldier("pike", 20), 1, 1, 0);
            w.Attack(attacker, victim);
            w.Run(World.TicksPerSecond);
            Assert.True(victim.Dead);
            Assert.Equal(5 + 2 * 20, w.Player(0).Score);
            Assert.Equal(0, w.Player(1).Score);   // 20 - 2*20 = -20, clamped to 0
            Assert.Equal(1, w.Player(1).Lost["pike"]);
            Assert.False(w.Player(1).Produced.ContainsKey("attacker"));
        }

        [Fact]
        public void CapturingAddsFiveTimesTheScoreAndIsNeitherProducedNorLost()
        {
            var w = new World(1);
            var capturer = new UnitType { Sid = "capturer", MaxHp = 100, Score = 7, Speed = 1.2f, Material = 1, BCanCapture = true };
            var gunType = new UnitType { Sid = "cannon", MaxHp = 9000, Score = 30, Mmask = 32, Material = 5, Protection = new int[10], BCapture = true, BArtillery = true };
            w.Spawn(capturer, 0, 3.5f, 0);
            var gun = w.Spawn(gunType, 1, 0, 0);
            w.Run(3 * World.TicksPerSecond);
            Assert.Equal(0, gun.Player);
            Assert.Equal(7 + 5 * 30, w.Player(0).Score);
            Assert.Equal(0, w.Player(1).Score);   // 30 - 5*30 clamped to 0
            Assert.Equal(1, w.Player(0).Produced["capturer"]);
            Assert.False(w.Player(0).Produced.ContainsKey("cannon"));
            Assert.Equal(1, w.Player(1).Produced["cannon"]);
            Assert.False(w.Player(1).Lost.ContainsKey("cannon"));
        }

        [Fact]
        public void SpendingIsRecordedByPurpose()
        {
            var w = new World(1);
            var pl = w.Player(0);
            Array.Fill(pl.Res, 1000);
            var house = new UnitType { Sid = "house", MaxHp = 100, IsBuilding = true, Farm = 10, NoHungry = true, Price = new[] { 0, 0, 10, 0, 0, 0, 0 } };
            Assert.NotNull(w.Found(house, 0, 0, 0));
            Assert.Equal(10, pl.SpentOnBuildings[PlayerState.Wood]);

            var built = w.Spawn(house, 0, 10, 0);
            var soldier = new UnitType { Sid = "soldier", MaxHp = 50, Price = new[] { 0, 5, 3, 0, 0, 0, 0 } };
            Assert.True(w.Train(built, soldier));
            Assert.Equal(5, pl.SpentOnUnits[PlayerState.Food]);
            Assert.Equal(3, pl.SpentOnUnits[PlayerState.Wood]);
        }

        [Fact]
        public void ResearchCompletionRecordsGameTimeAndRestartClearsIt()
        {
            var table = UpgradeTable.FromScript(new Dictionary<string, object?>
            {
                ["upgrade"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = "engaca.1", ["itype"] = UpgradeType.Shield, ["value"] = 1, ["level"] = 1, ["time"] = 2, ["enabled"] = true,
                        ["bindividual"] = false, ["price"] = new List<object?>(new object?[7]),
                        ["iarrparam1"] = new List<object?>(), ["sarrparam2"] = new List<object?>(),
                    },
                },
                ["upgradelinks"] = new List<object?>(), ["accesscontrol"] = new List<object?>(), ["enabled"] = new List<object?>(),
            });
            var w = new World(1);
            w.SetUpgrades(0, table, _ => null);
            var academy = w.Spawn(new UnitType { Sid = "engaca", MaxHp = 10, IsBuilding = true, NoHungry = true }, 0, 0, 0);
            Assert.True(w.Research(academy, "engaca.1"));
            var ticks = 0;
            while (!w.Player(0).UpgradesDone.Contains("engaca.1") && ticks++ < 5 * World.TicksPerSecond) w.Step();
            Assert.True(ticks < 5 * World.TicksPerSecond);
            Assert.True(w.Time > 0);
            Assert.Equal(w.Time, w.Player(0).UpgradesDoneTime["engaca.1"]);
            Assert.NotEqual(0f, w.Player(0).UpgradesDoneTime["engaca.1"]);

            w.SetUpgrades(0, table, _ => null);
            Assert.Empty(w.Player(0).UpgradesDoneTime);
        }

        [Fact]
        public void ChartSamplesCoverEveryPlayerFromTimeZero()
        {
            var w = new World(2);
            w.Spawn(Soldier("pike", 10), 0, 0, 0);
            w.Spawn(Soldier("pike", 10), 1, 1, 0);
            w.Step();   // game time 0: first sample of both players
            w.Run(5 * World.TicksPerSecond - 1);
            w.Step();   // game time 5 s: second sample
            for (var p = 0; p < 2; p++)
            {
                var pl = w.Player(p);
                Assert.Equal(new[] { 1, 1 }, pl.PopulationSamples);
                Assert.Equal(new[] { 10, 10 }, pl.ScoreSamples);
            }
        }

        private static readonly Lazy<(GameInstall Install, GameData Data, Hussars.Sim.MapGen.GeneratedMap Map)> Game =
            new Lazy<(GameInstall, GameData, Hussars.Sim.MapGen.GeneratedMap)>(() =>
            {
                var install = InstallLocator.Find(null)!;
                var data = GameImporter.Import(install);
                var first = SkirmishSession.Create(install, data, Options());
                return (install, data, first.Map);
            });

        private static SkirmishOptions Options() => new SkirmishOptions { Seed = 1, Difficulty = new[] { 0, (int)Hussars.AI.AiDifficulty.VeryHard } };

        private static SkirmishSession New()
        {
            var g = Game.Value;
            return SkirmishSession.Create(g.Install, g.Data, Options(), g.Map);
        }

        [SkirmishFact]
        public void WinnerIsThePlayerNotOutAfterTheGameEnds()
        {
            var game = New();
            game.Resign(1);
            Assert.Equal(SkirmishState.Won, game.State);
            Assert.True(game.IsWinner(game.Human));
            Assert.False(game.IsWinner(1));

            var lost = New();
            lost.Resign(lost.Human);
            Assert.Equal(SkirmishState.Lost, lost.State);
            Assert.False(lost.IsWinner(lost.Human));
            Assert.True(lost.IsWinner(1));
        }

        [SkirmishFact]
        public void ImportedTypesCarryTheScriptScore()
        {
            var data = Game.Value.Data;
            var nation = data.Nations.First(n => n.Sid == "eng");
            var obj = nation.Objects.First(o => o.Prop.TryGetValue("score", out var v) && Convert.ToInt32(v) > 0);
            var type = UnitType.FromScript(obj.Sid, obj.Base, obj.Prop, 0, null, null);
            Assert.Equal(Convert.ToInt32(obj.Prop["score"]), type.Score);
            Assert.True(type.Score > 0);
        }
    }
}
