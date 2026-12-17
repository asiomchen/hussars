using System;
using System.Collections.Generic;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class PathGridTests
    {
        private static PathGrid Maze()
        {
            var rng = new Random(7);
            var blocked = new bool[80 * 80];
            for (var i = 0; i < blocked.Length; i++) blocked[i] = rng.NextDouble() < 0.28;
            return new PathGrid(80, 80, blocked);
        }

        private static List<int> Walk(PathGrid grid, Func<int[]> field, int from)
        {
            var path = new List<int> { from };
            for (var cell = from; path.Count < 400;)
            {
                var next = grid.NextCell(field(), cell);
                if (next < 0) break;
                path.Add(next);
                cell = next;
            }
            return path;
        }

        [Fact]
        public void AFieldSettledOnlyAsFarAsAWalkerNeedsGivesTheSamePathAsTheWholeMap()
        {
            var partial = Maze();
            var whole = Maze();
            var goal = partial.CellOf(0.25f, 0.25f);
            var full = whole.Field(goal);
            var checkedAny = 0;
            for (var cell = 0; cell < 80 * 80; cell += 97)
            {
                if (full[cell] == PathGrid.Unreachable || cell == goal) continue;
                var wanted = Walk(whole, () => full, cell);
                var got = Walk(partial, () => partial.Field(goal, cell), cell);
                Assert.Equal(wanted, got);
                checkedAny++;
            }
            Assert.True(checkedAny > 10);
        }

        [Fact]
        public void AddingAndRemovingBlocksRefCountsAndInvalidatesCachedFields()
        {
            var grid = new PathGrid(20, 20, new bool[400]);
            int from = grid.CellOf(-2, 0), goal = grid.CellOf(2, 0);
            var first = grid.NextCell(grid.Field(goal, from), from);
            Assert.True(first >= 0);
            var (fx, fz) = grid.CentreOf(first);
            grid.AddBlock(first);
            Assert.True(grid.Blocked(fx, fz));
            var second = grid.NextCell(grid.Field(goal, from), from);
            Assert.NotEqual(first, second);
            if (second >= 0) { var (sx, sz) = grid.CentreOf(second); Assert.False(grid.Blocked(sx, sz)); }

            grid.AddBlock(first);
            grid.RemoveBlock(first);
            Assert.True(grid.Blocked(fx, fz));   // the second obstacle still holds the cell
            grid.RemoveBlock(first);
            Assert.False(grid.Blocked(fx, fz));
            Assert.Equal(first, grid.NextCell(grid.Field(goal, from), from));
        }

        [Fact]
        public void NextCellNeverChoosesABlockedCellEvenWhenItIsTheGoal()
        {
            var grid = new PathGrid(10, 10, new bool[100]);
            var goal = grid.CellOf(0, 0);
            grid.AddBlock(goal);
            Assert.True(grid.Blocked(goal));
            var field = grid.Field(goal);
            for (var cell = 0; cell < 10 * 10; cell++)
            {
                var next = grid.NextCell(field, cell);
                Assert.NotEqual(goal, next);
                if (next >= 0) Assert.False(grid.Blocked(next));
            }
        }

        [Fact]
        public void CellOfMatchesTheEngineCenteredHalfTileMapping()
        {
            // engine collision lookup: cell = floor(coord * 2) + trunc(gridDim / 2) on each axis
            var grid = new PathGrid(60, 40, new bool[2400]);
            var points = new (float X, float Z, int Cx, int Cz)[]
            {
                (0, 0, 30, 20),
                (0.25f, 0.25f, 30, 20),
                (0.49f, -0.01f, 30, 19),
                (0.5f, 0, 31, 20),
                (-0.25f, -0.25f, 29, 19),
                (-0.5f, -0.5f, 29, 19),
                (-1.0f, 2.75f, 28, 25),
                (14.75f, 9.75f, 59, 39),
                (-15.25f, -10.25f, -1, -1),
                (15f, 10f, 60, 40),
            };
            foreach (var p in points)
            {
                var cx = (int)Math.Floor(p.X * 2) + grid.Width / 2;
                var cz = (int)Math.Floor(p.Z * 2) + grid.Height / 2;
                Assert.Equal(p.Cx, cx);
                Assert.Equal(p.Cz, cz);
                Assert.Equal(cx < 0 || cz < 0 || cx >= grid.Width || cz >= grid.Height ? -1 : cz * grid.Width + cx, grid.CellOf(p.X, p.Z));
            }
        }

        [Fact]
        public void ComponentsAndLandReachabilitySeparateIslandsAndRefreshWhenAWallOpens()
        {
            var grid = new PathGrid(40, 20, new bool[40 * 20]);
            for (var z = 0; z < 20; z++) grid.AddBlock(20 + z * 40);   // a blocked band between x = 0 and the right half
            int left = grid.CellOf(-5, 0), right = grid.CellOf(5, 0), freeRight = grid.CellOf(4, 0);
            Assert.NotEqual(0, grid.ComponentOf(left, 0));
            Assert.NotEqual(0, grid.ComponentOf(freeRight, 0));
            Assert.False(grid.SameComponent(left, freeRight, 0));
            var world = new World(1, grid);
            Assert.True(world.LandReachableFor(0, -5, 0, -2, 0));
            Assert.False(world.LandReachableFor(0, -5, 0, 5, 0));
            grid.AddBlock(right);   // a blocked goal (building): only cells on its own island are reachable
            Assert.False(world.LandReachableFor(0, -5, 0, 5, 0));
            Assert.True(world.LandReachableFor(0, 2, 0, 5, 0));
            int gap = 20 + 10 * 40;
            grid.RemoveBlock(gap);   // one gap in the band joins the regions, including the blocked target
            Assert.True(grid.SameComponent(left, freeRight, 0));
            Assert.True(world.LandReachableFor(0, -5, 0, 5, 0));
            grid.AddGate(gap, 1);   // open only to side 1: blocks side 0, passes its owner
            Assert.False(grid.SameComponent(left, freeRight, 0));
            Assert.True(grid.SameComponent(left, freeRight, 1));
        }

        [Fact]
        public void PathProbeTagThresholdsMatchTheEngine()
        {
            // land: gc_top_PathPriority 70, ctpoGreater -> passes iff tag < 70
            foreach (var tag in new[] { 0, 10 })
                Assert.True(PathGrid.PassesLandPath(tag), $"land should pass tag {tag}");
            foreach (var tag in new[] { 70, PathGrid.CollisionTagBuilding, PathGrid.CollisionTagStretchland, PathGrid.CollisionTagWater,
                         PathGrid.CollisionTagWall, PathGrid.CollisionTagTerrain, PathGrid.CollisionTagLandBorder, PathGrid.CollisionTagWaterBorder })
                Assert.False(PathGrid.PassesLandPath(tag), $"land should block tag {tag}");
            // water path: ctpoEqual with 87
            Assert.True(PathGrid.PassesWaterPath(PathGrid.CollisionTagWater));
            foreach (var tag in new[] { 0, 10, 80, 101, 110 })
                Assert.False(PathGrid.PassesWaterPath(tag), $"water should reject tag {tag}");
            // topology zone build uses 90: buildings 80 and water 87 pass it, walls 95 and terrain 101 break it
            Assert.True(PathGrid.PassesTopology(PathGrid.CollisionTagBuilding));
            Assert.True(PathGrid.PassesTopology(PathGrid.CollisionTagWater));
            Assert.False(PathGrid.PassesTopology(PathGrid.CollisionTagWall));
            Assert.False(PathGrid.PassesTopology(PathGrid.CollisionTagTerrain));
        }

        [Fact]
        public void MapCollisionTagsMapToEngineValuesAndWaterIsExactTag87()
        {
            Assert.Equal(PathGrid.CollisionTagLand, PathGrid.CollisionTagOfMapCollision(0));
            Assert.Equal(PathGrid.CollisionTagTerrain, PathGrid.CollisionTagOfMapCollision(1));
            Assert.Equal(PathGrid.CollisionTagWater, PathGrid.CollisionTagOfMapCollision(PathGrid.TagWater));

            var tags = new byte[16];
            tags[0] = 0; tags[1] = 1; tags[2] = PathGrid.TagWater; tags[3] = 0;
            var grid = PathGrid.FromCollision(2, 2, tags);
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(0));
            Assert.Equal(PathGrid.CollisionTagTerrain, grid.CollisionTagAt(1));
            Assert.Equal(PathGrid.CollisionTagWater, grid.CollisionTagAt(2));
            Assert.False(grid.Blocked(0));
            Assert.True(grid.Blocked(1));
            Assert.True(grid.Blocked(2));
            Assert.False(grid.ForWater(0).Blocked(2));   // row 0, cell 2 is water with clearance 0 (neighbours out of grid count as land!)
        }

        [Fact]
        public void DynamicBlocksCarryCollisionTagsAndRefCountOverlaps()
        {
            var grid = new PathGrid(20, 20, new bool[400]);
            var cell = grid.CellOf(0, 0);
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(cell));

            grid.AddBlock(cell, PathGrid.CollisionTagBuilding);
            Assert.Equal(PathGrid.CollisionTagBuilding, grid.CollisionTagAt(cell));
            Assert.False(PathGrid.PassesLandPath(grid.CollisionTagAt(cell)));
            grid.AddBlock(cell, PathGrid.CollisionTagBuilding);
            grid.RemoveBlock(cell, PathGrid.CollisionTagBuilding);
            Assert.True(grid.Blocked(cell));
            Assert.Equal(PathGrid.CollisionTagBuilding, grid.CollisionTagAt(cell));
            grid.RemoveBlock(cell, PathGrid.CollisionTagBuilding);
            Assert.False(grid.Blocked(cell));
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(cell));

            grid.AddBlock(cell, PathGrid.CollisionTagBuilding);
            grid.AddBlock(cell, PathGrid.CollisionTagWall);
            Assert.Equal(PathGrid.CollisionTagWall, grid.CollisionTagAt(cell));
            grid.RemoveBlock(cell, PathGrid.CollisionTagWall);
            Assert.Equal(PathGrid.CollisionTagBuilding, grid.CollisionTagAt(cell));
            grid.RemoveBlock(cell, PathGrid.CollisionTagBuilding);

            // a local block with no tag (the sim's tree/stone approximation) blocks cells but writes no engine collision tag
            grid.AddBlock(cell);
            Assert.True(grid.Blocked(cell));
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(cell));
            Assert.True(PathGrid.PassesLandPath(grid.CollisionTagAt(cell)));
            grid.RemoveBlock(cell);
            Assert.False(grid.Blocked(cell));
        }

        [Fact]
        public void ManyDistinctGoalsStayCachedInsteadOfDroppingTheWholeCache()
        {
            var grid = new PathGrid(80, 80, new bool[6400]);
            var goals = new List<int>();
            for (var i = 0; i < 100; i++) goals.Add((i * 17 + 3) % 6400);   // 100 > the old 64-field clear-all threshold
            var fields = new int[goals.Count][];
            for (var i = 0; i < goals.Count; i++) fields[i] = grid.Field(goals[i]);
            for (var i = 0; i < goals.Count; i++) Assert.Same(fields[i], grid.Field(goals[i]));
        }

        [Fact]
        public void ABlockChangeFarFromASettledRegionKeepsTheCachedField()
        {
            var grid = new PathGrid(100, 100, new bool[10000]);
            int goal = grid.CellOf(-20, -20), from = grid.CellOf(-19.5f, -19.5f);
            var field = grid.Field(goal, from);
            var next = grid.NextCell(field, from);
            Assert.True(next >= 0);
            grid.AddBlock(grid.CellOf(40, 40));
            Assert.Same(field, grid.Field(goal, from));
            Assert.Equal(next, grid.NextCell(field, from));
        }

        [Fact]
        public void DynamicBlockChangesInvalidateOnlyAffectedFieldsAndStayExact()
        {
            const int Width = 30, Height = 30;
            var rng = new Random(11);
            var baseBlocked = new bool[Width * Height];
            for (var i = 0; i < baseBlocked.Length; i++) baseBlocked[i] = rng.NextDouble() < 0.15;
            var grid = new PathGrid(Width, Height, baseBlocked);
            var dyn = new int[Width * Height];
            for (var step = 0; step < 120; step++)
            {
                var cell = rng.Next(Width * Height);
                if (rng.Next(2) == 0) { grid.AddBlock(cell); dyn[cell]++; }
                else if (dyn[cell] > 0) { grid.RemoveBlock(cell); dyn[cell]--; }
                for (var k = 0; k < 4; k++) grid.Field(rng.Next(Width * Height), rng.Next(Width * Height));
                var fresh = new PathGrid(Width, Height, (bool[])baseBlocked.Clone());
                for (var i = 0; i < dyn.Length; i++)
                    for (var n = 0; n < dyn[i]; n++) fresh.AddBlock(i);
                for (var k = 0; k < 3; k++)
                {
                    var goal = rng.Next(Width * Height);
                    Assert.Equal(fresh.Field(goal), grid.Field(goal));
                }
            }
        }
    }
}
