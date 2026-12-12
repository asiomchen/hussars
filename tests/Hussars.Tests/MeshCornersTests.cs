using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    public sealed class MeshCornersTests
    {
        [Fact]
        public void SplitsPositionsWithSeveralUvsAndSharesTheRest()
        {
            // two triangles share edge 1-2; position 2 has a UV seam (uv 2 vs uv 3)
            var c = MeshCorners.Build(new[] { 0, 1, 2, 2, 1, 3 }, new[] { 0, 1, 2, 3, 1, 4 });
            Assert.Equal(new[] { 0, 1, 2, 2, 3 }, c.PositionOf);
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, c.UvOf);
            Assert.Equal(new[] { 0, 1, 2, 3, 1, 4 }, c.Indices);
        }
    }
}
