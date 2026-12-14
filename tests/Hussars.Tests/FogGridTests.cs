using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class FogGridTests
    {
        [Fact]
        public void RevealMarksCircleVisible()
        {
            var fog = new FogGrid(20, 20);
            fog.Reveal(10, 10, 3);
            Assert.Equal(FogGrid.Visible, fog.Cells[10 * 20 + 10]);
            Assert.Equal(FogGrid.Visible, fog.Cells[10 * 20 + 12]);
            Assert.Equal(FogGrid.Unexplored, fog.Cells[10 * 20 + 14]);
            Assert.Equal(FogGrid.Unexplored, fog.Cells[0]);
        }

        [Fact]
        public void BeginFrameRemembersWhatWasSeen()
        {
            var fog = new FogGrid(20, 20);
            fog.Reveal(5, 5, 2);
            fog.BeginFrame();
            Assert.Equal(FogGrid.Explored, fog.Cells[5 * 20 + 5]);
            fog.Reveal(15, 15, 2);
            Assert.Equal(FogGrid.Explored, fog.Cells[5 * 20 + 5]);
            Assert.Equal(FogGrid.Visible, fog.Cells[15 * 20 + 15]);
            Assert.False(fog.IsVisible(5, 5));   // remembered is not current sight
            Assert.True(fog.IsVisible(15, 15));
            Assert.False(fog.IsVisible(-1, 0));
            Assert.False(fog.IsVisible(20, 0));
        }

        [Fact]
        public void RevealOffTheEdgeIsClamped()
        {
            var fog = new FogGrid(8, 8);
            fog.Reveal(-1, 9, 4);
            fog.Reveal(100, 100, 4);
            Assert.Equal(FogGrid.Visible, fog.Cells[7 * 8 + 0]);
            Assert.Equal(FogGrid.Unexplored, fog.Cells[0]);
        }
    }
}
