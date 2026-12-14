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
    }
}
