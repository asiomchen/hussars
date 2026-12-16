using System;
using System.IO;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    public sealed class LauncherTests
    {
        [Fact]
        public void OptionsV2RoundTripsSlotsNationsTeamsRulesAndOldTextStillDecodes()
        {
            var slots = new PlayerSlot[8];
            slots[0] = new PlayerSlot { Exists = true, Nation = "rus", Team = 1, Colour = 3 };
            slots[1] = new PlayerSlot { Exists = true, Difficulty = 2, Nation = "eng", Team = 1, Colour = 5 };
            slots[2] = new PlayerSlot { Exists = true, Difficulty = 3, Nation = SkirmishOptions.RandomNation, Team = 2, Colour = 0 };
            for (var i = 3; i < 8; i++) slots[i] = new PlayerSlot { Exists = false, Nation = "eng" };
            var o = new SkirmishOptions
            {
                Seed = 123, Terrain = "Islands", MapSize = 2, Relief = 4, Mines = 2, Resources = 3, Winter = true,
                Slots = slots,
                Rules = new SkirmishRules { PeaceMinutes = 20, Cannons = 2, Capture = 3, PopulationLimit = 1000, GameSpeed = 0, AlliesNearby = 1, MarketDip = 2 },
            };
            var d = SkirmishOptions.Decode(o.Encode())!;
            Assert.Equal(3, d.EffectiveSlots().Length);
            Assert.Equal("rus", d.Slots[0].Nation);
            Assert.Equal(1, d.Slots[0].Team);
            Assert.Equal(3, d.Slots[0].Colour);
            Assert.Equal(2, d.Slots[1].Difficulty);
            Assert.Equal(SkirmishOptions.RandomNation, d.Slots[2].Nation);
            Assert.Equal(2, d.Slots[2].Team);
            Assert.False(d.Slots[3].Exists);
            Assert.Equal(20, d.Rules.PeaceMinutes);
            Assert.Equal(2, d.Rules.Cannons);
            Assert.Equal(3, d.Rules.Capture);
            Assert.Equal(1000, d.Rules.PopulationLimit);
            Assert.Equal(0, d.Rules.GameSpeed);
            Assert.Equal(1, d.Rules.AlliesNearby);
            Assert.Equal(2, d.Rules.MarketDip);
            Assert.True(d.Winter);
            Assert.Equal("Islands", d.Terrain);

            // ten-field legacy text: still readable, old default FFA/all-England path
            var old = SkirmishOptions.Decode("5;Land;2;0;eng;0;0;5;3;0")!;
            Assert.Equal(2, old.EffectiveSlots().Length);
            Assert.Equal(Hussars.AI.AiDifficulty.VeryHard, old.DifficultyOf(1));
            Assert.Equal(0, old.Rules.Capture);
            Assert.Equal(1, old.Rules.GameSpeed);
            Assert.Null(SkirmishOptions.Decode("garbage"));
        }

        [Fact]
        public void SaveFilesFromBeforeV2StillReadAndV2RoundTrips()
        {
            var dir = Path.Combine(Path.GetTempPath(), "hussars-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var oldPath = Path.Combine(dir, "old.hsav");
                File.WriteAllLines(oldPath, new[]
                {
                    "hussars-save 1", "name=old", "saved=2026-12-01T10:00:00.0000000", "options=7;Land;2;0;eng;0;0;5;3;0",
                    "ticks=64", "checksum=42", "orders", "1|X||",
                });
                var old = SkirmishSave.Read(oldPath)!;
                Assert.Equal("old", old.Name);
                Assert.Equal(64, old.Ticks);
                Assert.Equal(2, old.Options.EffectiveSlots().Length);
                Assert.Equal("eng", old.Options.EffectiveSlots()[1].Nation);

                var o = new SkirmishOptions { Seed = 7, Slots = new[] { new PlayerSlot { Exists = true, Nation = "rus", Team = 1, Colour = 2 }, new PlayerSlot { Exists = true, Difficulty = 1, Nation = "eng", Team = 2, Colour = 4 } } };
                var save = new SkirmishSave { Name = "new", SavedAt = DateTime.Now, Options = o, Ticks = 10, Checksum = 99, Orders = { "1|X||" } };
                var path = Path.Combine(dir, "new.hsav");
                save.Write(path);
                var read = SkirmishSave.Read(path)!;
                Assert.Equal("rus", read.Options.Slots[0].Nation);
                Assert.Equal(2, read.Options.Slots[1].Team);
                Assert.Equal(1, read.Options.Slots[1].Difficulty);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void AlliesDoNotAttackEachOtherAndPeaceBlocksOrdersUntilItEnds()
        {
            var world = new World(1);
            world.SetTeams(new[] { 1, 1, 2 });
            Assert.True(world.AreAllies(0, 1));
            Assert.False(world.AreAllies(0, 2));
            Assert.True(world.AreAllies(0, 0));

            var fighter = new UnitType { Sid = "soldier", MaxHp = 100, Speed = 1, SearchRadius = 20 };
            fighter.Weapons = new[] { new WeaponType { RangeMax = 20, Damage = 10, Kind = UnitType.KindPike } };
            var a = world.Spawn(fighter, 0, 0, 0);
            var ally = world.Spawn(fighter, 1, 2, 0);
            var enemy = world.Spawn(fighter, 2, 4, 0);
            world.Attack(a, ally);
            Assert.Null(a.Target);
            world.Attack(a, enemy);
            Assert.Same(enemy, a.Target);

            world.Attack(a, enemy);
            world.PeaceUntil = world.Time + 10;
            world.Step();
            Assert.Null(a.Target);   // peace clears hostile targets
            world.Attack(a, enemy);
            Assert.Null(a.Target);   // and refuses new attack orders
            world.Run(10 * World.TicksPerSecond + 2);
            world.Attack(a, enemy);
            Assert.Same(enemy, a.Target);
        }

        [Fact]
        public void FieldsStayOffNeighbouringBuildings()
        {
            const int n = 200;
            var world = new World(1, new PathGrid(n, n, new bool[n * n]));
            var mask = new[] { "1111", "1111", "1111", "1111" };
            var house = world.Spawn(new UnitType { Sid = "house", IsBuilding = true, Mask = mask }, 0, 4f, 0f, 0);
            var mill = world.Spawn(new UnitType { Sid = "mill", IsBuilding = true, Usage = 1, MaxHp = 100, Mask = mask }, 0, 0, 0, 0);
            var seeded = world.SeedFields(mill);
            Assert.InRange(seeded, 1, 44);
            foreach (var f in world.Resources.Where(r => r.IsField))
                foreach (var b in new[] { house, mill })
                    foreach (var (cx, cz) in b.Type.MaskCells(b.X, b.Z))
                        Assert.True(System.Math.Abs(f.X - cx) + System.Math.Abs(f.Z - cz) > 0.5f, "field centre on a building cell");
            Assert.Equal(seeded, world.SeedFields(mill) + seeded);   // a second sowing finds every spot taken
        }

        [Fact]
        public void MillSeedsFieldsThatGrowToRipe()
        {
            var world = new World(1);
            var mill = world.Spawn(new UnitType { Sid = "mill", IsBuilding = true, Usage = 1, MaxHp = 100, NoHungry = true }, 0, 0, 0);
            Assert.Equal(45, world.SeedFields(mill));
            var field = world.Resources.First(r => r.IsField);
            Assert.Equal(1, field.Stage);
            Assert.False(field.Ripe);
            world.Run((int)(88 * World.TicksPerSecond));
            Assert.True(field.Ripe);
            Assert.Equal(0, field.Stage);
        }

        [Fact]
        public void PopulationLimitCapsTraining()
        {
            var world = new World(1);
            var barracks = world.Spawn(new UnitType { Sid = "barracks", IsBuilding = true, MaxHp = 1000, NoHungry = true, Farm = 10 }, 0, 0, 0);
            world.Player(0).Farm = 10;
            world.Spawn(new UnitType { Sid = "man", MaxHp = 10 }, 0, 5, 5);
            var type = new UnitType { Sid = "man2", MaxHp = 10 };
            world.Player(0).UnitLimit = 1;
            Assert.False(world.Train(barracks, type));
            world.Player(0).UnitLimit = 0;
            Assert.True(world.Train(barracks, type));
        }

        private static (GameInstall Install, GameData Data, Hussars.Sim.MapGen.GeneratedMap Map) Fixture()
        {
            var install = InstallLocator.Find(null) ?? throw new InvalidOperationException("no Cossacks 3 install");
            var data = GameImporter.Import(install);
            var options = new SkirmishOptions { Seed = 11, Slots = new[] { new PlayerSlot { Exists = true, Nation = "eng", Team = 1, Colour = 0 }, new PlayerSlot { Exists = true, Nation = "rus", Team = 1, Colour = 1 }, new PlayerSlot { Exists = true, Nation = "eng", Team = 2, Colour = 2 } } };
            var map = SkirmishSession.Create(install, data, options).Map;
            return (install, data, map);
        }

        [SkirmishFact]
        public void MixedNationsTeamsAndRandomResolutionWorkInASession()
        {
            var (install, data, map) = Fixture();
            var options = new SkirmishOptions
            {
                Seed = 11,
                Slots = new[]
                {
                    new PlayerSlot { Exists = true, Nation = "eng", Team = 1, Colour = 0 },
                    new PlayerSlot { Exists = true, Difficulty = 1, Nation = "rus", Team = 1, Colour = 1 },
                    new PlayerSlot { Exists = true, Difficulty = 2, Nation = "eng", Team = 2, Colour = 2 },
                },
            };
            var game = SkirmishSession.Create(install, data, options, map);
            Assert.Equal(new[] { "eng", "rus", "eng" }, game.Nations);
            Assert.Equal("eng", game.Types.Nation);
            Assert.Equal("rus", game.TypesFor(1).Nation);
            Assert.Equal(1, game.Teams[0]);
            Assert.Equal(1, game.Teams[1]);
            Assert.Equal(2, game.Teams[2]);
            Assert.True(game.World.AreAllies(0, 1));
            Assert.False(game.World.AreAllies(0, 2));
            var rusPeasant = game.World.Units.First(u => u.Player == 1 && u.Type.Usage == UnitType.UsagePeasant);
            var engPeasant = game.World.Units.First(u => u.Player == 0 && u.Type.Usage == UnitType.UsagePeasant);
            Assert.Equal("pearus", rusPeasant.Type.Sid);
            Assert.NotEqual(rusPeasant.Type.Sid, engPeasant.Type.Sid);
            rusPeasant = game.World.Units.First(u => u.Player == 1 && u.Type.Usage == UnitType.UsagePeasant);

            // a human cannot order an attack on an ally, and eliminating the enemy team wins both allies
            var enemyPeasant = game.World.Units.First(u => u.Player == 2);
            game.Attack(game.World.Units.Where(u => u.Player == 0), game.World.Units.First(u => u.Player == 1));
            Assert.DoesNotContain(game.World.Units.Where(u => u.Player == 0), u => u.Target != null && u.Target.Player == 1);
            game.Resign(2);
            Assert.Equal(SkirmishState.Won, game.State);

            var lost = SkirmishSession.Create(install, data, options, map);
            lost.Resign(0);
            Assert.Equal(SkirmishState.Lost, lost.State);

            var notYet = SkirmishSession.Create(install, data, options, map);
            notYet.Resign(1);   // ally out, enemy still alive
            Assert.Equal(SkirmishState.Playing, notYet.State);

            var random = new SkirmishOptions
            {
                Seed = 11,
                Slots = new[]
                {
                    new PlayerSlot { Exists = true, Nation = SkirmishOptions.RandomNation, Colour = 0 },
                    new PlayerSlot { Exists = true, Nation = SkirmishOptions.RandomNation, Colour = 1 },
                },
            };
            var r1 = SkirmishSession.Create(install, data, random, map);
            var r2 = SkirmishSession.Create(install, data, random, map);
            Assert.Equal(r1.Nations, r2.Nations);
            var playable = SkirmishOptions.PlayableNations(data).Select(n => n.Sid).ToHashSet();
            Assert.All(r1.Nations, n => Assert.Contains(n, playable));
            Assert.DoesNotContain("mis", playable);

            var speed = new SkirmishOptions { Seed = 11, Slots = options.Slots, Rules = new SkirmishRules { GameSpeed = 0, PopulationLimit = 500 } };
            var slow = SkirmishSession.Create(install, data, speed, map);
            Assert.Equal(0.7f, slow.Speed, 3);
            Assert.Equal(500, slow.World.Player(1).UnitLimit);

            // mixed nations and teams survive a save/restore round-trip
            var savedGame = SkirmishSession.Create(install, data, options, map);
            savedGame.Advance(2);
            var save = SkirmishSave.Of(savedGame, "mixed");
            var dir = Path.Combine(Path.GetTempPath(), "hussars-launcher-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "mixed.hsav");
                save.Write(path);
                var read = SkirmishSave.Read(path)!;
                var restored = read.Restore(install, data, out var matches, map);
                Assert.True(matches);
                Assert.Equal(savedGame.World.Tick, restored.World.Tick);
                Assert.Equal(new[] { "eng", "rus", "eng" }, restored.Nations);
                Assert.Equal(1, restored.Teams[0]);
                Assert.Equal(1, restored.Teams[1]);
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
