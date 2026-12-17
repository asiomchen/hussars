using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.AI;
using Hussars.Formats;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Mine placement resolution (common eurgol icon vs explicit types), envRad=0 clearance and replay (docs/behavior/buildings.md).</summary>
    public sealed class MinePlacementTests
    {
        private sealed class InstallCache
        {
            public GameInstall Install = null!;
            public GameData Data = null!;
            public SkirmishOptions Options = null!;
            public Hussars.Sim.MapGen.GeneratedMap Map = null!;
            public SkirmishSession New() => SkirmishSession.Create(Install, Data, Options, Map);
        }

        private static readonly Lazy<InstallCache> Shared = new Lazy<InstallCache>(() =>
        {
            var install = InstallLocator.Find(null)!;
            var data = GameImporter.Import(install);
            var options = new SkirmishOptions { Seed = 1, Difficulty = new[] { 0, (int)AiDifficulty.Easy } };
            var game = SkirmishSession.Create(install, data, options);
            return new InstallCache { Install = install, Data = data, Options = options, Map = game.Map };
        });

        private static bool IsOre(string type, string ore) =>
            type.Equals(ore, StringComparison.OrdinalIgnoreCase) || type.Equals(ore + "s", StringComparison.OrdinalIgnoreCase);

        private static MapObject FindValidDeposit(SkirmishSession game, string ore)
        {
            var mineIcon = game.Types.Get("eurgol");
            foreach (var o in game.Map.Objects)
                if (IsOre(o.Type, ore) && game.CheckPlacement(mineIcon, o.X, o.Z).Valid) return o;
            throw new Xunit.Sdk.XunitException($"no valid {ore} deposit on seed 1");
        }

        [SkirmishFact]
        public void TheCommonMineIconResolvesTheNearestOreTypeAndBuildsThatMine()
        {
            foreach (var (ore, expectedSid) in new[] { ("minegold", "eurgol"), ("mineiron", "euriro"), ("minecoal", "eurcoa") })
            {
                var game = Shared.Value.New();
                var deposit = FindValidDeposit(game, ore);
                var icon = game.Types.Get("eurgol");
                var check = game.CheckPlacement(icon, deposit.X + 0.6f, deposit.Z - 0.4f);
                Assert.True(check.Valid, check.Reason);
                Assert.NotNull(check.PlacedType);
                Assert.Equal(expectedSid, check.PlacedType!.Sid);
                Assert.Equal(deposit.X, check.X, 3);
                Assert.Equal(deposit.Z, check.Z, 3);
                var snap = game.SnapPlacement(icon, deposit.X + 0.6f, deposit.Z - 0.4f);
                Assert.Equal(deposit.X, snap.X, 3);
                Assert.Equal(deposit.Z, snap.Z, 3);

                var peasants = game.World.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
                var site = game.Build("eurgol", deposit.X, deposit.Z, peasants);
                Assert.NotNull(site);
                Assert.Equal(expectedSid, site!.Type.Sid);
                Assert.Equal(deposit.X, site.X, 3);
                Assert.Equal(deposit.Z, site.Z, 3);
            }
        }

        [SkirmishFact]
        public void ExplicitMineRequestsMatchOnlyTheirOwnOreAndReplayWithTheResolvedType()
        {
            var game = Shared.Value.New();
            var gold = FindValidDeposit(game, "minegold");
            var iron = FindValidDeposit(game, "mineiron");
            var coal = FindValidDeposit(game, "minecoal");
            var ironMine = game.Types.Get("euriro");
            var coalMine = game.Types.Get("eurcoa");

            var explicitIron = game.CheckPlacement(ironMine, iron.X, iron.Z);
            Assert.True(explicitIron.Valid, explicitIron.Reason);
            Assert.Equal("euriro", explicitIron.PlacedType!.Sid);
            var explicitCoal = game.CheckPlacement(coalMine, coal.X, coal.Z);
            Assert.True(explicitCoal.Valid, explicitCoal.Reason);
            Assert.Equal("eurcoa", explicitCoal.PlacedType!.Sid);

            var ironAtGold = game.CheckPlacement(ironMine, gold.X, gold.Z);
            Assert.False(ironAtGold.Valid);
            Assert.Contains("needs a mine deposit", ironAtGold.Reason);
            var coalAtGold = game.CheckPlacement(coalMine, gold.X, gold.Z);
            Assert.False(coalAtGold.Valid);
            Assert.Contains("needs a mine deposit", coalAtGold.Reason);

            var peasants = game.World.Units.Where(u => u.Player == game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var builtIron = game.Build("euriro", iron.X, iron.Z, peasants);
            Assert.NotNull(builtIron);
            Assert.Equal("euriro", builtIron!.Type.Sid);
            var builtCoal = game.Build("eurcoa", coal.X, coal.Z, peasants);
            Assert.NotNull(builtCoal);
            Assert.Equal("eurcoa", builtCoal!.Type.Sid);

            // an order recorded with the shared icon replays from the same coordinates to the same deposit type
            var replayGame = Shared.Value.New();
            var replayPeasants = replayGame.World.Units.Where(u => u.Player == replayGame.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var resolved = replayGame.Build("eurgol", iron.X, iron.Z, replayPeasants);
            Assert.NotNull(resolved);
            Assert.Equal("euriro", resolved!.Type.Sid);
            var path = Path.Combine(Path.GetTempPath(), "hussars-mine-resolve-test.hsav");
            SkirmishSave.Of(replayGame, "mine").Write(path);
            var again = SkirmishSave.Read(path)!.Restore(Shared.Value.Install, Shared.Value.Data, out var matches, Shared.Value.Map);
            File.Delete(path);
            Assert.True(matches);
            Assert.Equal(replayGame.World.Checksum(), again.World.Checksum());
            Assert.Equal(replayGame.Log, again.Log);
            Assert.Contains(again.World.Units, u => u.Player == again.Human && u.Type.Sid == "euriro" && u.X == resolved.X && u.Z == resolved.Z);
        }

        [SkirmishFact]
        public void NoDepositWithinOnePointFiveOfTheRawCursorIsRejectedBeforeGridSnapping()
        {
            var game = Shared.Value.New();
            var ores = OreSpots.From(game.Map.Objects.Select(o => (o.Type, o.X, o.Z)));
            float rawX = 0, rawZ = 0;
            var found = false;
            foreach (var o in ores)
            {
                for (var k = 0; k < 72 && !found; k++)
                {
                    var a = k * Math.PI / 36;
                    for (var r = 1.51f; r <= 1.8f && !found; r += 0.01f)
                    {
                        var x = o.X + r * (float)Math.Cos(a);
                        var z = o.Z + r * (float)Math.Sin(a);
                        if (ores.Any(p => (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z) <= 2.25f)) continue;
                        var sx = (float)Math.Floor(x * 2) * 0.5f + 0.25f;
                        var sz = (float)Math.Floor(z * 2) * 0.5f + 0.25f;
                        if (!ores.Any(p => (p.X - sx) * (p.X - sx) + (p.Z - sz) * (p.Z - sz) <= 2.25f)) continue;
                        rawX = x; rawZ = z; found = true;
                    }
                }
                if (found) break;
            }
            Assert.True(found, "no raw cursor point just outside 1.5 whose grid snap falls within 1.5 of a deposit");
            var check = game.CheckPlacement(game.Types.Get("eurgol"), rawX, rawZ);
            Assert.False(check.Valid);
            Assert.Equal("needs a mine deposit", check.Reason);
            Assert.Null(check.PlacedType);
        }

        [SkirmishFact]
        public void MineClearanceUsesTheEnvRadZeroStoneRadius()
        {
            var game = Shared.Value.New();
            var deposit = FindValidDeposit(game, "minegold");
            var icon = game.Types.Get("eurgol");
            var check = game.CheckPlacement(icon, deposit.X, deposit.Z);
            Assert.True(check.Valid, check.Reason);
            var cells = check.PlacedType!.MaskCells(check.X, check.Z);
            var edge = cells.OrderByDescending(c => c.X).ThenByDescending(c => c.Z).First();

            // 0.6 from the outer mask cell: normal buildings reject stone within 0.95, a mine (envRad 0) rejects only within 0.45
            game.World.AddResource(PlayerState.Stone, edge.X + 0.6f, edge.Z, 10000000);
            var near = game.CheckPlacement(icon, deposit.X, deposit.Z);
            Assert.True(near.Valid, near.Reason);

            var blockedGame = Shared.Value.New();
            var blockedDeposit = FindValidDeposit(blockedGame, "minegold");
            var blockedCheck = blockedGame.CheckPlacement(icon, blockedDeposit.X, blockedDeposit.Z);
            Assert.True(blockedCheck.Valid, blockedCheck.Reason);
            var blockedCells = blockedCheck.PlacedType!.MaskCells(blockedCheck.X, blockedCheck.Z);
            var blockedEdge = blockedCells.OrderByDescending(c => c.X).ThenByDescending(c => c.Z).First();
            blockedGame.World.AddResource(PlayerState.Stone, blockedEdge.X + 0.2f, blockedEdge.Z, 10000000);
            var blocked = blockedGame.CheckPlacement(icon, blockedDeposit.X, blockedDeposit.Z);
            Assert.False(blocked.Valid);
            Assert.Equal("too close to stone", blocked.Reason);
        }
    }
}
