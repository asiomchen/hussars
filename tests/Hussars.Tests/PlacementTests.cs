using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Building footprint geometry and wood clearing (docs/behavior/buildings.md), no game install needed.</summary>
    public sealed class PlacementTests
    {
        [Fact]
        public void MaskCellsUseTheEngineStampingFormulaForOddAndEvenSizes()
        {
            var odd = new UnitType { Mask = new[] { "111", "111", "111" } };
            var cells = odd.MaskCells(0.25f, 0.25f);
            Assert.Equal(9, cells.Length);
            Assert.Equal(-0.25f, cells.Min(c => c.X), 3);
            Assert.Equal(0.75f, cells.Max(c => c.X), 3);
            Assert.Equal(0, cells.Sum(c => c.X) / cells.Length - 0.25f, 3);

            // engine formula gridX = c0x + (j - floor(W/2)), gridZ = c0y + (i - floor(H/2)); even width spans
            // c0-(W/2)..c0+(W/2-1), biased 0.5 cell toward -X/-Z (formula (j - w/2)/2 at the snapped anchor)
            var even = new UnitType { Mask = new[] { "1111" } };
            var row = even.MaskCells(0.25f, 0.25f);
            Assert.Equal(new[] { -0.75f, -0.25f, 0.25f, 0.75f }, row.Select(c => c.X).ToArray());
            Assert.All(row, c => Assert.Equal(0.25f, c.Z, 3));
            Assert.Equal(-0.25f, row.Average(c => c.X) - 0.25f, 3);   // footprint centre is half a cell left of the anchor
        }

        [Theory]
        [InlineData(14, 13)]   // engcen
        [InlineData(10, 7)]    // enghou
        public void MaskCellsMatchTheEngineFormulaForEngcenAndEnghouSizes(int w, int h)
        {
            var rows = Enumerable.Range(0, h).Select(_ => new string('1', w)).ToArray();
            var type = new UnitType { Mask = rows };
            var grid = new PathGrid(80, 80, new bool[6400]);
            const float x = 0.25f, z = 0.25f;
            int c0x = (int)Math.Floor(x * 2) + grid.Width / 2;
            int c0z = (int)Math.Floor(z * 2) + grid.Height / 2;

            var expected = new HashSet<int>();
            for (var i = 0; i < h; i++)
                for (var j = 0; j < w; j++)
                    expected.Add((c0z + i - h / 2) * grid.Width + c0x + j - w / 2);

            var cells = type.MaskCells(x, z);
            Assert.Equal(w * h, cells.Length);
            Assert.Equal(expected, new HashSet<int>(cells.Select(c => grid.CellOf(c.X, c.Z))));

            Assert.Equal(x + (0 - w / 2) * 0.5f, cells.Min(c => c.X), 3);
            Assert.Equal(x + (w - 1 - w / 2) * 0.5f, cells.Max(c => c.X), 3);
            Assert.Equal(z + (0 - h / 2) * 0.5f, cells.Min(c => c.Z), 3);
            Assert.Equal(z + (h - 1 - h / 2) * 0.5f, cells.Max(c => c.Z), 3);
            // even spans are half a cell toward -X/-Z from the anchor; odd spans are centred on it
            Assert.Equal(w % 2 == 0 ? -0.5f : 0f, ((cells.Min(c => c.X) + cells.Max(c => c.X)) / 2 - x) / 0.5f, 3);
            Assert.Equal(h % 2 == 0 ? -0.5f : 0f, ((cells.Min(c => c.Z) + cells.Max(c => c.Z)) / 2 - z) / 0.5f, 3);
        }

        [Fact]
        public void SparseMaskCellsStillFollowTheEngineFormula()
        {
            var type = new UnitType { Mask = new[] { "1010", "0101", "1111" } };
            var grid = new PathGrid(40, 40, new bool[1600]);
            var cells = type.MaskCells(0.25f, 0.25f);
            Assert.Equal(8, cells.Length);
            var c0x = grid.Width / 2;   // floor(0.25 * 2) + 40 / 2
            var c0z = grid.Height / 2;
            var actual = new HashSet<int>(cells.Select(c => grid.CellOf(c.X, c.Z)));
            Assert.Equal(new HashSet<int>
            {
                (c0z - 1) * grid.Width + c0x - 2, (c0z - 1) * grid.Width + c0x,
                c0z * grid.Width + c0x - 1, c0z * grid.Width + c0x + 1,
                (c0z + 1) * grid.Width + c0x - 2, (c0z + 1) * grid.Width + c0x - 1,
                (c0z + 1) * grid.Width + c0x, (c0z + 1) * grid.Width + c0x + 1,
            }, actual);
        }

        [Fact]
        public void ClearWoodRemovesOnlyWoodInsideFootprintCells()
        {
            var world = new World(1);
            var footprint = new UnitType { Mask = new[] { "11", "11" } };   // 1 x 1 tile
            var inside = world.AddResource(PlayerState.Wood, 0.25f, 0.25f, 1000);
            var outside = world.AddResource(PlayerState.Wood, 3f, 3f, 1000);
            var stone = world.AddResource(PlayerState.Stone, 0.25f, 0.25f, 1000);
            var cleared = world.ClearWood(footprint, 0.25f, 0.25f);
            Assert.Equal(1, cleared);
            Assert.True(inside.Gone);
            Assert.False(outside.Gone);
            Assert.False(stone.Gone);
        }
    }
}
