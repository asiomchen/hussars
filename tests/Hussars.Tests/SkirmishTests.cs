using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Needs the game's data to build a map and unit types; skipped without an install.</summary>
    public sealed class SkirmishFactAttribute : Xunit.FactAttribute
    {
        public SkirmishFactAttribute() { if (InstallLocator.Find(null) == null) Skip = "no Cossacks 3 install"; }
    }

    public sealed class SkirmishTests
    {
        private static readonly System.Collections.Generic.Dictionary<int, (GameData Data, Hussars.Sim.MapGen.GeneratedMap Map)> Cache = new System.Collections.Generic.Dictionary<int, (GameData, Hussars.Sim.MapGen.GeneratedMap)>();

        private static SkirmishSession New(int seed = 1)
        {
            var install = InstallLocator.Find(null)!;
            var options = new SkirmishOptions { Seed = seed, Difficulty = new[] { 0, (int)Hussars.AI.AiDifficulty.VeryHard } };   // the AI tests expect full production speed
            if (!Cache.TryGetValue(seed, out var cached))
            {
                var data = GameImporter.Import(install);
                var first = SkirmishSession.Create(install, data, options);
                Cache[seed] = cached = (data, first.Map);
                return first;
            }
            return SkirmishSession.Create(install, cached.Data, options, cached.Map);
        }

        [SkirmishFact]
        public void EachPlayerStartsWithPeasantsAndResources()
        {
            var game = New();
            for (var p = 0; p < 2; p++)
            {
                Assert.True(game.World.Units.Count(u => u.Player == p && u.Type.Usage == UnitType.UsagePeasant) >= 10);
                Assert.Equal(SkirmishSession.StartResources, game.World.Player(p).Res[PlayerState.Gold]);
            }
            Assert.Equal(SkirmishState.Playing, game.State);
        }

        /// <summary>The first valid placement for a type in rings around a point (houses and centres need free footprint cells).</summary>
        private static (float X, float Z) FindValidSpot(SkirmishSession game, UnitType type, float aroundX, float aroundZ, float from = 4)
        {
            for (var k = 0; k < 600; k++)
            {
                var angle = k * 2.4;
                var r = from + 0.8 * System.Math.Sqrt(k);
                float x = aroundX + (float)(r * System.Math.Cos(angle)), z = aroundZ + (float)(r * System.Math.Sin(angle));
                var check = game.CheckPlacement(type, x, z);
                if (check.Valid) return (check.X, check.Z);
            }
            throw new Xunit.Sdk.XunitException("no valid placement spot found near " + aroundX + "," + aroundZ);
        }

        [SkirmishFact]
        public void ABlockedSpotIsAdjustedToAFreeOneWithinATileAndElseStaysUnderTheCursor()
        {
            var game = New();
            var house = game.Types.Get("enghou");
            var (sx, sz) = game.Map.Starts[game.Human];
            var (px, pz) = FindValidSpot(game, house, sx, sz, 5);
            var edge = house.MaskCells(px, pz).OrderBy(c => c.X).ThenBy(c => c.Z).First();   // a unit on the leftmost cell blocks the spot
            var blocker = game.World.Spawn(game.Peasant, game.Human, edge.X, edge.Z);
            var adjusted = game.CheckPlacement(house, px, pz);
            Assert.True(adjusted.Valid, adjusted.Reason);
            Assert.NotEqual((px, pz), (adjusted.X, adjusted.Z));
            Assert.True(System.Math.Abs(adjusted.X - px) <= 1 && System.Math.Abs(adjusted.Z - pz) <= 1);
            game.World.Kill(blocker);

            // nothing fits (outside the map): invalid, and the position is the raw cursor, not a snapped spot
            var terrain = game.Map.Terrain;
            var lost = game.CheckPlacement(house, terrain.Width + 0.13f, 0.07f);
            Assert.False(lost.Valid);
            Assert.Equal(terrain.Width + 0.13f, lost.X, 3);
            Assert.Equal(0.07f, lost.Z, 3);
        }

        [SkirmishFact]
        public void TheHumanBuildsATownCentreAndTrainsFromIt()
        {
            var game = New();
            var mine = game.World.Units.Where(u => u.Player == game.Human).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];
            var (px, pz) = FindValidSpot(game, game.Centre, sx, sz, 6);
            var site = game.Build(game.Centre.Sid, px, pz, mine);
            Assert.NotNull(site);
            game.Advance(120);
            Assert.True(site!.Built);
            Assert.True(game.Train(site, game.Peasant.Sid));
            var before = game.World.Units.Count(u => u.Player == game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant);
            game.Advance(60);
            Assert.True(game.World.Units.Count(u => u.Player == game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant) > before);
        }

        [SkirmishFact]
        public void OrdersToForeignUnitsAreIgnoredAndMovesSpreadTheBlock()
        {
            var game = New();
            var foreign = game.World.Units.First(u => u.Player == 1);
            var (fx, fz) = (foreign.X, foreign.Z);
            game.Move(new[] { foreign }, fx + 20, fz);
            game.Advance(5);
            Assert.True(System.Math.Abs(foreign.X - (fx + 20)) > 10);   // the bot owns it; it did not walk where the human pointed
            var mine = game.World.Units.Where(u => u.Player == game.Human).Take(9).ToList();
            game.Move(mine, mine[0].X + 10, mine[0].Z);
            game.Advance(30);
            Assert.True(mine.Select(u => (System.Math.Round(u.X, 1), System.Math.Round(u.Z, 1))).Distinct().Count() > 1);
        }

        [SkirmishFact]
        public void ResigningLosesAndEliminatingTheOtherPlayerWins()
        {
            var lost = New();
            lost.Resign(lost.Human);
            Assert.Equal(SkirmishState.Lost, lost.State);
            var won = New();
            won.Resign(1);
            Assert.Equal(SkirmishState.Won, won.State);
            Assert.True(won.IsOut(1));
        }

        [SkirmishFact]
        public void TheRussianBotResearchesItsOwnFoodUpgradeAndThenTrainsSoldiers()
        {
            var install = InstallLocator.Find(null)!;
            var slots = new PlayerSlot[8];
            slots[0] = new PlayerSlot { Exists = true, Nation = "rus" };
            slots[1] = new PlayerSlot { Exists = true, Difficulty = (int)Hussars.AI.AiDifficulty.VeryHard, Nation = "rus" };
            for (var i = 2; i < 8; i++) slots[i] = new PlayerSlot { Exists = false, Nation = "eng" };
            var game = SkirmishSession.Create(install, GameImporter.Import(install), new SkirmishOptions { Seed = 1, Slots = slots });
            game.Speed = 4;
            game.Advance(120);   // eight game minutes
            Assert.Contains("rusmil.1", game.World.Player(1).UpgradesDone);   // the common upgrade prefix of Russia and Ukraine is rus, not eur
            Assert.Contains(game.World.Units, u => u.Player == 1 && !u.Dead && !u.Type.IsBuilding && u.Type.Usage != UnitType.UsagePeasant);
        }

        [SkirmishFact]
        public void TheBotPlaysAndTheGameIsDeterministic()
        {
            ulong Run()
            {
                var game = New(7);
                game.Speed = 4;
                game.Advance(120);   // eight game minutes
                Assert.Contains(game.World.Units, u => u.Player == 1 && u.Type.IsBuilding && u.Built);
                return game.World.Checksum();
            }
            Assert.Equal(Run(), Run());
        }

        [SkirmishFact]
        public void TheOriginalEconomyAiBuildsUpAndDoesNotStarve()
        {
            var game = New();
            game.Advance(10 * 60);
            var mine = game.World.Units.Where(u => u.Player == 1 && !u.Dead).ToList();
            Assert.True(mine.Count(u => u.Type.Usage == UnitType.UsagePeasant) >= 40);
            var missing = new[] { "engcen", "eurmil", "eurmar", "engbla", "engbar" }
                .Where(sid => !mine.Any(u => u.Type.Sid == sid && u.Built)).ToList();
            Assert.True(missing.Count == 0, "missing built: " + string.Join(",", missing) + "; built " + string.Join(",", mine.Where(u => u.Type.IsBuilding).Select(u => u.Type.Sid + (u.Built ? "" : "*"))) + "; res " + string.Join(" ", game.World.Player(1).Res.Skip(1)));
            Assert.False(game.World.Player(1).Famine);
        }

        [SkirmishFact]
        public void TheOriginalAiMinesAndTrainsSoldiers()
        {
            var game = New();
            game.Advance(15 * 60);
            var mine = game.World.Units.Where(u => u.Player == 1 && !u.Dead).ToList();
            Assert.Contains(mine, u => u.Type.Sid == "eurgol" && u.Built);
            var soldiers = mine.Count(u => !u.Type.IsBuilding && u.Type.Usage != UnitType.UsagePeasant);
            Assert.True(soldiers >= 20, "soldiers " + soldiers + "; built " + string.Join(",", mine.Where(u => u.Type.IsBuilding).Select(u => u.Type.Sid + (u.Built ? "" : "*"))) + "; gold gathered " + game.World.Player(1).Gathered[PlayerState.Gold]);
            Assert.True(game.World.Player(1).Gathered[PlayerState.Gold] > 0);
        }

        [SkirmishFact]
        public void BuildersStandOnDistinctPointsRoundTheFoundation()
        {
            var game = New();
            var world = game.World;
            var (sx, sz) = game.Map.Starts[game.Human];
            var peasants = world.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).Take(5).ToList();
            Assert.True(game.Types.Get("engbar").BuilderPoints.Length >= 8, "points " + game.Types.Get("engbar").BuilderPoints.Length);
            var site = game.Build("engbar", sx + 12, sz + 12, peasants);
            Assert.NotNull(site);
            for (var s = 0; s < 60 && site!.BuildProgress < 0.15f; s++) game.Advance(1);   // until they are at work, before it is done
            var standing = peasants.Where(u => u.BuildSite == site).ToList();
            Assert.True(standing.Count >= 4, "standing " + standing.Count + " of " + peasants.Count + " progress " + site!.BuildProgress);
            foreach (var p in standing)
            {
                var d = System.Math.Sqrt((p.X - site!.X) * (p.X - site.X) + (p.Z - site.Z) * (p.Z - site.Z));
                Assert.True(d > 0.8, $"a builder stands inside the building ({d:0.0})");
            }
            for (var i = 0; i < standing.Count; i++)
                for (var j = i + 1; j < standing.Count; j++)
                    Assert.True(System.Math.Abs(standing[i].X - standing[j].X) + System.Math.Abs(standing[i].Z - standing[j].Z) > 0.3);
            Assert.True(site!.BuildProgress > 0);
        }

        [SkirmishFact]
        public void UnitVisionIsImportedAndGivesTheMeasuredSightRadius()
        {
            var game = New();
            Assert.Equal(6, game.Types.Get("drummer").Vision);
            Assert.Equal(44f, game.Types.Get("drummer").VisionRadius, 3);
            Assert.Equal(1, game.Types.Get("pikeman").Vision);
            Assert.Equal(24f, game.Types.Get("pikeman").VisionRadius, 3);
            Assert.Equal(3, game.Types.Get("hussar").Vision);
            Assert.Equal(32f, game.Types.Get("hussar").VisionRadius, 3);
        }

        [SkirmishFact]
        public void PlacementSnapsToHalfTilesUsesTheMaskAndRejectsUnitsAndOutsideMap()
        {
            var game = New();
            var house = game.Types.Get("enghou");
            Assert.NotEmpty(house.Mask);
            Assert.NotEmpty(house.MaskCells(0, 0));
            var (sx, sz) = game.Map.Starts[game.Human];
            var (px, pz) = FindValidSpot(game, house, sx, sz, 5);
            var raw = game.CheckPlacement(house, px + 0.13f, pz - 0.11f);
            Assert.True(raw.Valid, raw.Reason);
            Assert.Equal(0.5f * (float)System.Math.Floor((px + 0.13f) * 2) + 0.25f, raw.X, 3);
            var site = game.Build(house.Sid, px, pz, System.Array.Empty<Unit>());
            Assert.NotNull(site);
            Assert.Equal(raw.X, site!.X, 3);

            // a placed building blocks a second one on the same footprint
            Assert.False(game.CheckPlacement(house, site.X, site.Z).Valid);

            // a unit standing on the candidate spot refuses it (the check is at the snapped spot: the adjusted one is another position)
            var (qx, qz) = FindValidSpot(game, house, sx, sz, 20);
            Assert.True(game.CheckPlacement(house, qx, qz).Valid);
            var blocker = game.World.Spawn(game.Peasant, game.Human, qx, qz);
            var around = game.CheckPlacement(house, qx, qz);
            Assert.False(around.Valid && around.X == qx && around.Z == qz);            game.World.Kill(blocker);
            Assert.True(game.CheckPlacement(house, qx, qz).Valid);

            var terrain = game.Map.Terrain;
            Assert.False(game.CheckPlacement(house, terrain.Width, 0).Valid);
            Assert.Contains("outside", game.CheckPlacement(house, terrain.Width, 0).Reason);
        }

        [Fact]
        public void OptionsKeepEachBotsDifficultyAndOldTextPlaysVeryHard()
        {
            var o = SkirmishOptions.Decode(new SkirmishOptions { Players = 3, Difficulty = new[] { 0, 1, 3 } }.Encode())!;
            Assert.Equal(new[] { 0, 1, 3 }, o.Difficulty);
            Assert.Equal(Hussars.AI.AiDifficulty.Normal, o.DifficultyOf(1));
            Assert.Equal(Hussars.AI.AiDifficulty.Easy, new SkirmishOptions().DifficultyOf(1));   // the lobby's fresh "Normal"
            var old = SkirmishOptions.Decode("1;Land;2;0;eng;0;0;5;3;0")!;
            Assert.Equal(Hussars.AI.AiDifficulty.VeryHard, old.DifficultyOf(1));
        }

        [SkirmishFact]
        public void AnOfficerFormsASquadOfNearbySoldiersAndItChangesFormationAndMovesAsABlock()
        {
            var game = New();
            var (sx, sz) = game.Map.Starts[game.Human];
            var officer = game.World.Spawn(game.Types.Get("officer"), game.Human, sx, sz);
            game.World.Spawn(game.Types.Get("drummer"), game.Human, sx + 1, sz);
            var pike = game.Types.Get("pikeman");
            for (var i = 0; i < 10; i++) game.World.Spawn(pike, game.Human, sx + 2 + i % 5, sz + 2 + i / 5);
            Assert.Contains("pikeman", game.SquadUnits(officer));
            Assert.Null(game.FormSquad(officer, "pikeman", 0, 0));   // LINE15 needs 15 soldiers within 24 tiles
            for (var i = 0; i < 6; i++) game.World.Spawn(pike, game.Human, sx - 2 - i, sz);
            var sq = game.FormSquad(officer, "pikeman", 0, 0);
            Assert.NotNull(sq);
            Assert.Equal("LINE15", sq!.Formation.Sid);
            Assert.Equal(17, sq.Members.Count);   // officer, drummer and the 15 nearest pikemen; one stays out
            Assert.Equal(1, game.World.Units.Count(u => u.Type.Sid == "pikeman" && u.Squad == null));

            game.SetFormation(sq.Members, 2);   // L: square
            Assert.Equal("KARE15", sq.Formation.Sid);
            game.Move(sq.Members.Take(1), sx, sz + 12);   // one member ordered moves the whole squad
            game.Advance(25);
            Assert.All(sq.Members, u => Assert.True(System.Math.Abs(u.X - sx) < 4 && System.Math.Abs(u.Z - (sz + 12)) < 4, $"{u.Type.Sid} at {u.X}, {u.Z}"));
            Assert.True(System.Math.Abs(sq.Facing - System.Math.PI / 2) < 0.3, $"facing {sq.Facing}");   // turned to face the way it went (+z)
        }

        [SkirmishFact]
        public void ArtilleryFormsFromNearbyGunsAndUsesItsOwnMasks()
        {
            var game = New();
            foreach (var sid in new[] { "cannon", "framegun", "mortar", "howitzer", "multicannon" })
            {
                var type = new UnitType { Sid = sid };
                for (var size = 0; size < SkirmishSession.ArtillerySizeCount(type); size++)
                    Assert.NotNull(game.ArtilleryFormationFor(type, size));
            }
            var (sx, sz) = game.Map.Starts[game.Human];
            var cannon = game.Types.Get("cannon");
            var first = game.World.Spawn(cannon, game.Human, sx, sz);
            game.World.Spawn(cannon, game.Human, sx + 2, sz);
            var squad = game.FormSquad(first, "cannon", 0, 0);
            Assert.NotNull(squad);
            Assert.Equal("LINE2PUS", squad!.Formation.Sid);
            Assert.Equal(2, squad.Members.Count);
            Assert.Null(squad.Officer);
            game.SetFormation(squad.Members, 1);
            Assert.Equal("LINE2PUS", squad.Formation.Sid);
            game.Disband(squad.Members.ToList());
            Assert.Null(first.Squad);
        }

        [SkirmishFact]
        public void CavalryFormsAndChangesFormationWithoutOfficers()
        {
            var game = New();
            var (sx, sz) = game.Map.Starts[game.Human];
            var type = game.Types.Get("reiter");
            foreach (var sid in new[] { "reiter", "dragoon" })
                for (var size = 0; size < 3; size++)
                {
                    var counts = Enumerable.Range(0, 3).Select(form => game.CavalryFormationFor(game.Types.Get(sid), form, size)).ToList();
                    Assert.All(counts, f => Assert.NotNull(f));
                    Assert.Single(counts.Select(f => SkirmishSession.SoldierSlots(f!)).Distinct());
                }
            var leader = game.World.Spawn(type, game.Human, sx, sz);
            var formation = game.CavalryFormationFor(type, 0, 0)!;
            var need = SkirmishSession.SoldierSlots(formation);
            for (var i = 1; i < need; i++) game.World.Spawn(type, game.Human, sx + 1 + i % 8, sz + 1 + i / 8);
            var squad = game.FormSquad(leader, "reiter", 0, 0);
            Assert.NotNull(squad);
            Assert.Equal(need, squad!.Members.Count);
            Assert.Null(squad.Officer);
            Assert.Null(squad.Drummer);
            Assert.All(squad.Members, u => Assert.Same(squad, u.Squad));
            game.SetFormation(squad.Members, 1);
            Assert.StartsWith("TRI", squad.Formation.Sid);
            Assert.Equal(need, SkirmishSession.SoldierSlots(squad.Formation));
            game.Disband(squad.Members.ToList());
            Assert.Null(leader.Squad);
        }

        [SkirmishFact]
        public void SquadsStandGroundFillDisbandAndBreakUpBelowAQuarter()
        {
            var game = New();
            var (sx, sz) = game.Map.Starts[game.Human];
            var officer = game.World.Spawn(game.Types.Get("officer"), game.Human, sx, sz);
            game.World.Spawn(game.Types.Get("drummer"), game.Human, sx + 1, sz);
            var pike = game.Types.Get("pikeman");
            for (var i = 0; i < 15; i++) game.World.Spawn(pike, game.Human, sx + 2 + i % 5, sz + 2 + i / 5);
            var sq = game.FormSquad(officer, "pikeman", 0, 0)!;

            var loose = game.World.Spawn(pike, game.Human, sx + 20, sz);
            game.StandGround(sq.Members.Concat(new[] { loose }), true);
            Assert.True(sq.StandGround);
            Assert.True(loose.StandGround);
            game.StandGround(sq.Members.Concat(new[] { loose }), false);
            Assert.False(sq.StandGround);
            Assert.False(loose.StandGround);
            game.World.Kill(loose);

            // two fall, two new pikemen come within 24 tiles, F fills the gaps
            var lost = sq.Members.Where(u => u.Type == pike).Take(2).ToList();
            foreach (var u in lost) game.World.Kill(u);
            Assert.Equal(15, sq.Members.Count);
            for (var i = 0; i < 3; i++) game.World.Spawn(pike, game.Human, sx - 3 - i, sz);
            game.Fill(sq.Members);
            Assert.Equal(17, sq.Members.Count);
            Assert.Equal(1, game.World.Units.Count(u => u.Type == pike && !u.Dead && u.Squad == null));

            game.Disband(sq.Members.Take(1));
            Assert.All(sq.Members.Concat(new[] { officer }), u => Assert.Null(u.Squad));

            // below 25 % of the soldiers it was formed with, a squad breaks up by itself
            var sq2 = game.FormSquad(officer, "pikeman", 0, 0)!;
            var soldiers = sq2.Members.Where(u => u != sq2.Officer && u != sq2.Drummer).ToList();
            foreach (var u in soldiers.Take(soldiers.Count - 4)) game.World.Kill(u);   // 4 of 15 left: still a squad
            Assert.NotNull(officer.Squad);
            game.World.Kill(soldiers[^1]);   // 3 of 15: below a quarter
            Assert.Null(officer.Squad);
        }

        [SkirmishFact]
        public void PeasantsSentIntoAMineStayInsideAfterALoad()
        {
            var game = New();
            var peasants = game.World.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];
            var mineType = game.Types.First(o => TypeCatalog.UsageOf(o) == 7 && o.Sid.EndsWith("gol", System.StringComparison.Ordinal));
            var spot = game.Map.Objects.OrderBy(o => (o.X - sx) * (o.X - sx) + (o.Z - sz) * (o.Z - sz))
                .Select(o => game.CheckPlacement(mineType, o.X, o.Z)).First(c => c.Valid);
            var site = game.Build(mineType.Sid, spot.X, spot.Z, peasants.Take(10));
            Assert.NotNull(site);
            game.Advance(240);
            Assert.True(site!.Built);
            game.Enter(peasants.Take(3), site);
            game.Advance(30);
            Assert.True(site.InsideCount > 0);

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hussars-mine-test.hsav");
            SkirmishSave.Of(game, "test").Write(path);
            var again = SkirmishSave.Read(path)!.Restore(InstallLocator.Find(null)!, Cache[1].Data, out var matches, game.Map);
            System.IO.File.Delete(path);
            Assert.True(matches);
            Assert.Equal(site.InsideCount, again.World.Units[site.Id].InsideCount);
        }

        [SkirmishFact]
        public void ASavedGameReplaysToTheSameState()
        {
            var game = New();
            var peasants = game.World.Units.Where(u => u.Player == 0 && u.Type.Usage == UnitType.UsagePeasant).Take(6).ToList();
            var tree = game.World.Resources.First(r => r.Type == PlayerState.Wood);
            game.Gather(peasants.Take(3), tree);
            game.Advance(5);
            var (x, z) = FindValidSpot(game, game.House, peasants[0].X, peasants[0].Z);
            var house = game.Build(game.House.Sid, x, z, peasants.Skip(3));
            Assert.NotNull(house);
            game.SetRally(new[] { house! }, x + 4, z);
            game.Move(peasants.Take(1), peasants[0].X + 6, peasants[0].Z);
            game.StandGround(peasants.Take(1), true);
            game.Advance(40);
            Assert.True(game.Log.Count >= 3);

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hussars-test.hsav");
            SkirmishSave.Of(game, "test").Write(path);
            var save = SkirmishSave.Read(path)!;
            Assert.Equal(game.World.Tick, save.Ticks);
            var again = save.Restore(InstallLocator.Find(null)!, Cache[1].Data, out var matches, game.Map);
            Assert.True(matches);
            Assert.Equal(game.World.Checksum(), again.World.Checksum());
            Assert.Equal(game.Log, again.Log);
            Assert.True(again.World.Units[house!.Id].HasRally);
            Assert.True(again.World.Units[peasants[0].Id].StandGround);
            System.IO.File.Delete(path);
        }

        /// <summary>A built enemy building after the bot has had three minutes, with the bot's other units cleared away.</summary>
        private static (SkirmishSession Game, Unit Building) EnemyBuilding()
        {
            var game = New();
            game.Advance(180);
            var building = game.World.Units.First(u => u.Player == 1 && u.Type.IsBuilding && u.Built);
            foreach (var u in game.World.Units.Where(u => u.Player == 1 && !u.Type.IsBuilding).ToList()) game.World.Kill(u);
            return (game, building);
        }

        [SkirmishFact]
        public void OnlyArtilleryDamagesABuildingAndAMortarShellsItFromItsRange()
        {
            foreach (var (sid, gap, shouldFall) in new[] { ("pikeman", 6f, false), ("musketeer", 12f, false), ("mortar", 30f, true), ("cannon", 25f, true) })
            {
                var (game, building) = EnemyBuilding();
                var type = game.Types.First(t => t.Sid == sid);
                var guns = Enumerable.Range(0, 3).Select(i => game.World.Spawn(type, game.Human, building.X - gap, building.Z + i * 1.5f)).ToList();
                foreach (var g in guns) game.World.Attack(g, building);
                for (var i = 0; i < 120 * World.TicksPerSecond; i++) game.World.Step();
                Assert.True(building.Dead == shouldFall, $"{sid}: dead={building.Dead}, hp {building.Hp}");
            }
        }

        [SkirmishFact]
        public void TheMarketBuildingIsImportedAndHumanTradesReplay()
        {
            var game = New();
            var marketType = game.Types.Get("eurmar");
            Assert.True(marketType.BMarket);
            Assert.False(game.Types.Get("enghou").BMarket);
            var peasants = game.World.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];
            var (mx, mz) = FindValidSpot(game, marketType, sx, sz, 6);
            var market = game.Build(marketType.Sid, mx, mz, peasants);
            Assert.NotNull(market);
            game.Advance(90);
            Assert.True(market!.Built);

            var pl = game.World.Player(game.Human);
            var woodBefore = pl.Res[PlayerState.Wood];
            var foodBefore = pl.Res[PlayerState.Food];
            var logBefore = game.Log.Count;
            Assert.Equal(120, game.Trade(market, PlayerState.Wood, PlayerState.Food, 100));   // floor(100 * 30 / 25)
            Assert.Equal(woodBefore - 100, pl.Res[PlayerState.Wood]);
            Assert.Equal(foodBefore + 120, pl.Res[PlayerState.Food]);
            Assert.True(game.Log.Count > logBefore);

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hussars-market-test.hsav");
            SkirmishSave.Of(game, "trade").Write(path);
            var again = SkirmishSave.Read(path)!.Restore(InstallLocator.Find(null)!, Cache[1].Data, out var matches, game.Map);
            System.IO.File.Delete(path);
            Assert.True(matches);
            Assert.Equal(game.World.Checksum(), again.World.Checksum());
            Assert.Equal(game.World.MarketBuyCost(PlayerState.Food), again.World.MarketBuyCost(PlayerState.Food), 10);
            Assert.Equal(game.World.MarketSellCost(PlayerState.Wood), again.World.MarketSellCost(PlayerState.Wood), 10);
            Assert.Equal(game.Log, again.Log);

            var foreign = again.World.Spawn(marketType, 1, sx + 10, sz);
            var logAfter = again.Log.Count;
            Assert.Equal(0, again.Trade(foreign, PlayerState.Wood, PlayerState.Food, 100));
            Assert.Equal(0, again.Trade(peasants[0], PlayerState.Wood, PlayerState.Food, 100));
            Assert.Equal(logAfter, again.Log.Count);
        }

        [SkirmishFact]
        public void CaptureFlagsAreImportedFromTheScripts()
        {
            var game = New();
            Assert.True(game.Types.Get("peaeng").BCapture);
            Assert.True(game.Types.Get("cannon").BCapture);
            Assert.True(game.Types.Get("cannon").BArtillery);
            Assert.True(game.Types.Get("engcen").BCapture);
            Assert.True(game.Types.Get("engcen").BSlowDeath);
            var pike = game.Types.Get("pikeman");
            Assert.False(pike.BCapture);
            Assert.True(pike.BCanCapture);
            Assert.True(pike.BProtector);
            Assert.False(game.Types.Get("eurtow").BCapture);
        }

        [SkirmishFact]
        public void TheTowerShootsWithItsImportedCannon()
        {
            var game = New();
            var (sx, sz) = game.Map.Starts[game.Human];
            var tower = game.World.Spawn(game.Types.Get("eurtow"), game.Human, sx, sz);
            game.World.Player(game.Human).Res[PlayerState.Iron] = 1000;
            game.World.Player(game.Human).Res[PlayerState.Coal] = 1000;
            var enemy = game.World.Spawn(game.Types.Get("pikeman"), 1, sx + 15, sz);
            for (var i = 0; i < 3 * World.TicksPerSecond; i++) game.World.Step();
            Assert.True(tower.Hits > 0, "the imported tower weapon did not fire");
            Assert.True(enemy.Dead || enemy.Hp < enemy.Type.MaxHp);
            Assert.True(game.World.Player(game.Human).Res[PlayerState.Iron] < 1000);
        }

        [SkirmishFact]
        public void APlayerWithNoUnitsIsOutEvenWithBuildingsAndOneWithAPeasantOrCentreStaysWhileUnderAHundred()
        {
            var (game, centre) = EnemyBuilding();
            var pikeman = game.World.Spawn(game.Types.First(t => t.Sid == "pikeman"), 1, centre.X, centre.Z + 6);
            game.Tick(); game.Advance(2);
            Assert.False(game.IsOut(1));   // one soldier, and the bot's finished centre
            foreach (var b in game.World.Units.Where(u => u.Player == 1 && (u.Type.Usage == 3 || u.Type.Usage == UnitType.UsagePeasant)).ToList()) game.World.Kill(b);   // the bot trained peasants meanwhile
            game.Advance(2);
            Assert.True(game.IsOut(1));    // no peasant and no centre left
            Assert.Equal(SkirmishState.Won, game.State);
            Assert.True(pikeman.Dead);     // an eliminated player's remaining units are killed
        }

        /// <summary>The panel places buttons at the country records' x,y cells (original: the town hall's peasant at column 0, its century upgrade in row 2).</summary>
        [SkirmishFact]
        public void ProduceAndUpgradeButtonsKeepTheirRecordCells()
        {
            var game = New();
            var nation = Hussars.AI.AiNation.FromScript(game.Types.NationData.Country, sid => game.Types.Has(sid) ? game.Types.Get(sid) : null);
            Assert.Equal((0, 0), nation.CellOf("engcen", "peaeng"));
            Assert.Equal((2, 0), nation.CellOf("engbar", "musketeer"));
            var up = game.World.Player(game.Human).Upgrades!.Get("engcen.1")!;
            Assert.Equal((2, 2), (up.X, up.Y));
        }
    }
}
