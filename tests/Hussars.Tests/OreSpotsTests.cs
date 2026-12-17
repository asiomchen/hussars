using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class OreSpotsTests
    {
        [Fact]
        public void OreSpotsMatchSummerAndPluralDesertDepositNames()
        {
            var objects = new (string Type, float X, float Z)[]
            {
                ("minegold", 1, 2), ("mineiron", 3, 4), ("minecoal", 5, 6),
                ("minegolds", -1, -2), ("mineirons", -3, -4), ("minecoals", -5, -6),
                ("bushes", 9, 9), ("tree", 8, 8),
            };
            var spots = OreSpots.From(objects);
            Assert.Equal(2, spots.Count(s => s.Type == PlayerState.Gold));
            Assert.Equal(2, spots.Count(s => s.Type == PlayerState.Iron));
            Assert.Equal(2, spots.Count(s => s.Type == PlayerState.Coal));
            Assert.Equal(6, spots.Count);
        }
    }
}
