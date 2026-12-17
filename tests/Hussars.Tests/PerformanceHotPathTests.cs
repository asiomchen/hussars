using System.Collections.Generic;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    public sealed class PerformanceHotPathTests
    {
        [Fact]
        public void GateLayersRefreshComponentsOnlyWhenPassabilityChanges()
        {
            var grid = new PathGrid(20, 20, new bool[400]);
            int cell = grid.CellOf(0, 0);
            grid.AddGate(cell, 1);
            Assert.True(grid.BlockedFor(cell, 0));
            Assert.False(grid.BlockedFor(cell, 1));
            Assert.True(grid.BlockedFor(cell, 2));
            int comp = grid.ComponentOf(cell, 1);
            Assert.NotEqual(0, comp);
            grid.AddGate(cell, 1, PathGrid.CollisionTagBuilding);   // same side, another tag: passability unchanged
            Assert.Equal(comp, grid.ComponentOf(cell, 1));
            Assert.True(grid.BlockedFor(cell, 2));
            grid.AddGate(cell, 0);   // closed to everyone, including the owner side
            Assert.True(grid.BlockedFor(cell, 1));
            Assert.Equal(0, grid.ComponentOf(cell, 1));
            grid.RemoveGate(cell, 0);
            Assert.False(grid.BlockedFor(cell, 1));
            Assert.True(grid.BlockedFor(cell, 2));
            grid.RemoveGate(cell, 1, PathGrid.CollisionTagBuilding);
            Assert.False(grid.BlockedFor(cell, 1));   // the original side-1 layer still holds
            grid.RemoveGate(cell, 1);
            Assert.False(grid.BlockedFor(cell, 2));   // no layers: open to everyone
        }

        [Fact]
        public void EvictedFieldsAreRecycledWithoutStaleCosts()
        {
            var blocked = new bool[80 * 80];
            var grid = new PathGrid(80, 80, blocked);
            var fresh = new PathGrid(80, 80, (bool[])blocked.Clone());
            var goals = new List<int>();
            for (var i = 0; i < 200; i++) goals.Add((i * 17 + 3) % (80 * 80));
            for (var i = 0; i < goals.Count; i++) grid.Field(goals[i]);   // more than the cache holds: evictions recycle searches
            for (var i = 0; i < goals.Count; i += 13)
                Assert.Equal(fresh.Field(goals[i]), grid.Field(goals[i]));
        }

        [Fact]
        public void PathBlockedForUsesRegionsAndTreatsBlockedGoalsAsReachableFromAFreeStart()
        {
            var grid = new PathGrid(40, 20, new bool[40 * 20]);
            for (var z = 0; z < 20; z++) grid.AddBlock(20 + z * 40);
            var world = new World(1, grid);
            var wall = new UnitType { Sid = "w", MaxHp = 100, IsBuilding = true, BWall = true, Material = 2, NoHungry = true, Mask = new[] { "1" } };
            world.Spawn(wall, 1, 8, 8);
            Assert.True(world.PathBlockedFor(0, -5, 0, 5, 0));
            Assert.False(world.PathBlockedFor(0, -5, 0, -2, 0));
            int right = grid.CellOf(5, 0);
            grid.AddBlock(right);   // a blocked goal (building): the nearest open cell in the start region is the start itself
            Assert.False(world.PathBlockedFor(0, -5, 0, 5, 0));
            int left = grid.CellOf(-5, 0);
            grid.AddBlock(left);
            Assert.True(world.PathBlockedFor(0, -5, 0, -2, 0));   // blocked start has no land path
        }

        [SkirmishFact]
        public void AdvanceRealtimeClampsHitchesAndDiscardsExcessBacklog()
        {
            var install = InstallLocator.Find(null)!;
            var data = GameImporter.Import(install);
            var game = SkirmishSession.Create(install, data, new SkirmishOptions { Seed = 1, Players = 2 });
            game.Speed = 1;
            Assert.Equal(3, game.AdvanceRealtime(10f));   // clamped to 0.1 s = 3.2 ticks
            Assert.Equal(3, game.World.Tick);
            Assert.Equal(0, game.AdvanceRealtime(0f));
            game.Speed = 16;
            var ticks = game.AdvanceRealtime(10f);
            Assert.Equal(SkirmishSession.MaxRealtimeTicks, ticks);
            Assert.Equal(3 + ticks, game.World.Tick);
            Assert.Equal(0, game.AdvanceRealtime(0f));   // excess backlog was discarded, not carried over
        }
    }
}
