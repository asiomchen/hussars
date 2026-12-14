using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class BuilderOutlineTests
    {
        [Fact]
        public void ASquareBlockGetsOnePointPerUnitOfOutline()
        {
            // 4 x 4 cells = 2 x 2 units: the outline is 8 units long
            var points = BuilderOutline.FromMask(new[] { "1111", "1111", "1111", "1111" });
            Assert.Equal(8, points.Length);
            Assert.All(points, p => Assert.True(System.Math.Abs(System.Math.Abs(p.X) - 1) < 1e-4 || System.Math.Abs(System.Math.Abs(p.Z) - 1) < 1e-4, "on the outline"));
            Assert.Equal(8, points.Distinct().Count());
        }

        [Fact]
        public void AnEmptyMaskHasNoPointsAndTheCountIsCapped()
        {
            Assert.Empty(BuilderOutline.FromMask(new[] { "000", "000" }));
            var big = Enumerable.Repeat(new string('1', 40), 40).ToArray();
            Assert.Equal(BuilderOutline.MaxCount, BuilderOutline.FromMask(big).Length);
        }
    }
}
