using System.Collections.Generic;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class SimRandomTests
    {
        [Fact]
        public void NeighbouringSeedsPlayDifferentNumbers()
        {
            // with key * gamma as the start state, seed 2's stream was seed 1's stream one draw later
            var a = new SimRandom(1);
            var b = new SimRandom(2);
            var first = new HashSet<double>();
            for (var i = 0; i < 100; i++) first.Add(a.Next());
            for (var i = 0; i < 100; i++) Assert.DoesNotContain(b.Next(), first);
        }
    }
}
