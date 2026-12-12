using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class EngineInfoTests
    {
        [Fact]
        public void TickRateMatchesOriginalAnimationTiming()
        {
            Assert.Equal(32, EngineInfo.TicksPerSecond);
        }

        [Fact]
        public void TitleContainsVersionAndPhase()
        {
            Assert.Contains(EngineInfo.Version, EngineInfo.Title);
            Assert.Contains(EngineInfo.Phase, EngineInfo.Title);
        }

        [Fact]
        public void FiveDifficultyLevels()
        {
            Assert.Equal(5, System.Enum.GetValues(typeof(AiDifficulty)).Length);
        }
    }
}
