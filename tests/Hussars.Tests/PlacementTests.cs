using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Building footprint geometry and wood clearing (docs/behavior/buildings.md), no game install needed.</summary>
    public sealed class PlacementTests
    {
        [Fact]
        public void MaskCellsUseTheScriptsOddAndEvenMappings()
        {
            var odd = new UnitType { Mask = new[] { "111", "111", "111" } };
            var cells = odd.MaskCells(0.25f, 0.25f);
            Assert.Equal(9, cells.Length);
            Assert.Equal(-0.25f, cells.Min(c => c.X), 3);
            Assert.Equal(0.75f, cells.Max(c => c.X), 3);
            Assert.Equal(0, cells.Sum(c => c.X) / cells.Length - 0.25f, 3);

            // 4 cells wide at a half-tile centre (+0.25), script formula (j - w/2)/2: -0.75, -0.25, 0.25, 0.75 -> centred on 0
            var even = new UnitType { Mask = new[] { "1111" } };
            var row = even.MaskCells(0.25f, 0.25f);
            Assert.Equal(new[] { -0.75f, -0.25f, 0.25f, 0.75f }, row.Select(c => c.X).ToArray());
            Assert.All(row, c => Assert.Equal(0.25f, c.Z, 3));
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
