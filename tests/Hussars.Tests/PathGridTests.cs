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
    }
}
