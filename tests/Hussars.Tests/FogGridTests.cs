using System.Collections.Generic;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class FogGridTests
    {
        [Fact]
        public void BuildFullUsesExactRoundedEuclideanStrength()
        {
            var fog = new FogGrid(21, 21);
            fog.BuildFull(new[] { new FogSource(0f, 0f, 5f) });   // centred at cell (10, 10)
            Assert.Equal(5, fog.Strength(10, 10));
            Assert.Equal(4, fog.Strength(11, 11));   // sqrt(2) rounds to 1
            Assert.Equal(2, fog.Strength(12, 12));   // sqrt(8) rounds to 3
            Assert.Equal(1, fog.Strength(14, 10));   // distance 4 < 5, visible
            Assert.Equal(0, fog.Strength(15, 10));   // distance 5, not visible
            Assert.Equal(1, fog.Strength(13, 13));   // sqrt(18) = 4.24 rounds to 4
            Assert.Equal(1, fog.Strength(11, 14));   // sqrt(17) = 4.12 rounds to 4 (Manhattan would be 5)
            Assert.Equal(1, fog.Strength(12, 14));   // sqrt(20) = 4.47 rounds to 4
            Assert.Equal(1, fog.Strength(14, 12));   // same on the X axis side
            Assert.Equal(0, fog.Strength(14, 13));   // sqrt(25) = 5, strength 0
            Assert.True(fog.IsVisible(13, 13));
            Assert.False(fog.IsVisible(14, 13));
        }

        [Fact]
        public void RadiusOneRevealsOnlyTheSourceCell()
        {
            var fog = new FogGrid(5, 5);
            fog.BuildFull(new[] { new FogSource(0f, 0f, 1f) });
            Assert.True(fog.IsVisible(2, 2));
            Assert.False(fog.IsVisible(3, 2));   // distance 1 rounds to 1, strength 0
            Assert.False(fog.IsVisible(2, 3));
            Assert.False(fog.IsVisible(1, 2));
        }

        [Fact]
        public void CenteredMappingAndOutOfRangeReturnZero()
        {
            var fog = new FogGrid(20, 10);
            Assert.Equal(0, fog.CellX(-10f));
            Assert.Equal(19, fog.CellX(9.99f));
            Assert.Equal(20, fog.CellX(10f));
            Assert.Equal(0, fog.CellZ(-5f));
            Assert.Equal(9, fog.CellZ(4.99f));
            Assert.Equal(10, fog.CellZ(5f));

            fog.BuildFull(new[] { new FogSource(0f, 0f, 2f) });   // cell (10, 5)
            Assert.Equal(2, fog.StrengthAt(0f, 0f));
            Assert.True(fog.IsVisibleAt(0f, 0f));
            Assert.Equal(1, fog.StrengthAt(1f, 0f));
            Assert.Equal(0, fog.StrengthAt(2f, 0f));
            Assert.Equal(0, fog.StrengthAt(10f, 0f));
            Assert.Equal(0, fog.StrengthAt(-10.01f, 0f));
            Assert.Equal(0, fog.StrengthAt(0f, 5f));
            Assert.Equal(0, fog.StrengthAt(0f, -5.01f));
            Assert.False(fog.IsVisibleAt(10f, 0f));
        }

        [Fact]
        public void OutOfMapSourceNeverSeeds()
        {
            var fog = new FogGrid(10, 10);
            fog.BuildFull(new[] { new FogSource(-100f, 0f, 5f), new FogSource(0f, 100f, 5f) });
            for (var i = 0; i < fog.Committed.Length; i++) Assert.Equal(0, fog.Committed[i]);
        }

        [Fact]
        public void MultipleSourcesTakeMaximumStrength()
        {
            var fog = new FogGrid(21, 21);
            fog.BuildFull(new[]
            {
                new FogSource(0f, 0f, 5f),    // cell (10, 10)
                new FogSource(2f, 0f, 4f),    // cell (12, 10)
            });
            Assert.Equal(5, fog.Strength(10, 10));   // A 5 vs B 2
            Assert.Equal(4, fog.Strength(11, 10));   // A 4 vs B 3
            Assert.Equal(4, fog.Strength(12, 10));   // A 3 vs B 4
        }

        [Fact]
        public void ZeroRadiusSourcesNeverSeed()
        {
            var fog = new FogGrid(21, 21);
            fog.BuildFull(new[]
            {
                new FogSource(0f, 0f, 0f),
                new FogSource(1f, 1f, 0.5f),
                new FogSource(2f, 2f, -3f),
            });
            for (var i = 0; i < fog.Committed.Length; i++) Assert.Equal(0, fog.Committed[i]);
            Assert.False(fog.IsVisibleAt(0f, 0f));
            Assert.False(fog.IsVisibleAt(1f, 1f));
        }

        [Fact]
        public void CommittedGridLagsOneCycleAndHasNoMemory()
        {
            var fog = new FogGrid(21, 21);
            var source = new[] { new FogSource(0f, 0f, 3f) };
            var none = new List<FogSource>();

            fog.Advance(source);   // commits empty grid, computes the new cycle
            Assert.False(fog.IsVisibleAt(0f, 0f));
            fog.Advance(source);   // commits the source cycle
            Assert.True(fog.IsVisibleAt(0f, 0f));
            Assert.Equal(3, fog.Strength(10, 10));

            fog.Advance(none);     // commits the source cycle again, computes empty
            Assert.True(fog.IsVisibleAt(0f, 0f));
            fog.Advance(none);     // commits empty: cells reset, no explored memory
            Assert.False(fog.IsVisibleAt(0f, 0f));
            Assert.Equal(0, fog.Strength(10, 10));
        }

        [Fact]
        public void FadeLerpsBetweenClearAndFog()
        {
            var fog = new FogGrid(5, 5);
            var source = new[] { new FogSource(0f, 0f, 1f) };   // cell (2, 2)
            var none = new List<FogSource>();
            const int centre = 2 * 5 + 2;

            fog.BuildFull(source);
            Assert.Equal(0f, fog.Fog[centre]);
            Assert.Equal(1f, fog.Fog[0]);

            fog.Advance(none);
            fog.Advance(none);   // commits empty committed grid
            Assert.Equal(0f, fog.Fog[centre]);
            Assert.True(fog.UpdateFade(10f, 1f));   // timestamps the clear -> fog transition
            Assert.Equal(0f, fog.Fog[centre], 5);
            fog.UpdateFade(10.25f, 1f);
            Assert.Equal(0.25f, fog.Fog[centre], 4);
            fog.UpdateFade(10.5f, 1f);
            Assert.Equal(0.5f, fog.Fog[centre], 4);
            fog.UpdateFade(12f, 1f);                // frac clamps at 1
            Assert.Equal(1f, fog.Fog[centre], 5);

            fog.Advance(source);
            fog.Advance(source);   // commits visible again
            fog.UpdateFade(20f, 1f);   // starts fog -> clear
            Assert.Equal(1f, fog.Fog[centre], 5);
            fog.UpdateFade(20.5f, 1f);
            Assert.Equal(0.5f, fog.Fog[centre], 4);
            fog.UpdateFade(22f, 1f);
            Assert.Equal(0f, fog.Fog[centre], 5);

            fog.Advance(none);
            fog.Advance(none);
            fog.UpdateFade(30f, 2f);       // LerpFactor 2: full fade takes 0.5 s
            fog.UpdateFade(30.25f, 2f);
            Assert.Equal(0.5f, fog.Fog[centre], 4);
            fog.UpdateFade(30.5f, 2f);
            Assert.Equal(1f, fog.Fog[centre], 5);
        }

        [Fact]
        public void SeparateGridsAreIsolatedPerPlayer()
        {
            var playerA = new FogGrid(21, 21);
            var playerB = new FogGrid(21, 21);
            playerA.BuildFull(new[] { new FogSource(0f, 0f, 3f) });
            playerB.BuildFull(new[] { new FogSource(5f, 5f, 2f) });

            Assert.True(playerA.IsVisibleAt(0f, 0f));
            Assert.False(playerB.IsVisibleAt(0f, 0f));
            Assert.True(playerB.IsVisibleAt(5f, 5f));
            Assert.False(playerA.IsVisibleAt(5f, 5f));
        }
    }
}
