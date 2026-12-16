using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiScheduleTests
    {
        private static ProgressAi NewAi(int player, int seed = 1)
        {
            var peasant = new UnitType { Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant };
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = new List<object?> { "peaeng" },
                ["membersairole"] = new List<object?> { AiRole.Peasant },
            }, sid => sid == "peaeng" ? peasant : null);
            return new ProgressAi(new World(seed), player, (0, 0), nation, Array.Empty<OreSpot>());
        }

        [Fact]
        public void ScheduleMatchesTheOriginalIntervalAndPlayerStagger()
        {
            Assert.Equal(2.4f, ProgressAi.ThinkInterval, 3);
            Assert.Equal(0.25f, ProgressAi.PlayerStagger, 3);
            Assert.Equal(2.4f, ProgressAi.FirstThinkTime(0), 3);
            Assert.Equal(2.65f, ProgressAi.FirstThinkTime(1), 3);
            Assert.Equal(4.15f, ProgressAi.FirstThinkTime(7), 3);
            var ai = NewAi(2);
            Assert.Equal(2.9f, ai.NextThink, 3);
        }

        [Fact]
        public void ThinkIfDueWaitsForItsOffsetThenRunsOncePerDueTime()
        {
            var ai = NewAi(1);
            ai.Think();   // direct calls keep working and do not consume a scheduled tick
            Assert.False(ai.ThinkIfDue(0));
            Assert.False(ai.ThinkIfDue(2.625f));   // tick 84, just before 2.65
            Assert.True(ai.ThinkIfDue(2.65625f));  // tick 85, first due tick
            Assert.False(ai.ThinkIfDue(2.65625f));
            Assert.Equal(5.05f, ai.NextThink, 3);
            Assert.False(ai.ThinkIfDue(5.03125f)); // tick 161
            Assert.True(ai.ThinkIfDue(5.0625f));   // tick 162
            Assert.False(ai.ThinkIfDue(5.0625f));
            Assert.Equal(7.45f, ai.NextThink, 3);
        }

        [Fact]
        public void PlayersThinkOnSeparateCadencesAndRepeatDeterministically()
        {
            static List<int> Run(ProgressAi ai)
            {
                var ticks = new List<int>();
                for (var tick = 1; tick <= 60 * World.TicksPerSecond; tick++)
                    if (ai.ThinkIfDue(tick / (float)World.TicksPerSecond)) ticks.Add(tick);
                return ticks;
            }

            var first = NewAi(1);
            var second = NewAi(2);
            var ticks1 = Run(first);
            var ticks2 = Run(second);
            Assert.Equal(ticks1, Run(NewAi(1)));   // a fresh replay gives the same due ticks
            Assert.True(ticks1.Count > 0 && ticks2.Count > 0);
            Assert.Equal((int)Math.Ceiling(2.65 * World.TicksPerSecond), ticks1[0]);
            Assert.Equal(ticks1[0] + 8, ticks2[0]);   // 0.25 s stagger = 8 ticks
            Assert.Empty(ticks1.Intersect(ticks2));
            for (var i = 1; i < ticks1.Count; i++)
            {
                var gap = (ticks1[i] - ticks1[i - 1]) / (float)World.TicksPerSecond;
                Assert.InRange(gap, ProgressAi.ThinkInterval - World.Dt, ProgressAi.ThinkInterval + World.Dt);
            }
        }
    }
}
