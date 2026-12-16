using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class SimRandomTests
    {
        private const ulong RandomExtMultiplier = 64525UL;
        private const ulong RandomExtIncrement = 1013904223UL;

        private static ulong InverseMod2Pow64(ulong odd)
        {
            var x = 1UL;
            for (var i = 0; i < 6; i++) x = unchecked(x * (2UL - odd * x));
            return x;
        }

        // The state the engine update leaves after one draw is the carry-less low 64-bit product's remainder; choose
        // the previous state so the next draw lands on `target` and exercises the float32 conversion directly.
        private static SimRandom BeforeState(long target)
        {
            var inverse = InverseMod2Pow64(RandomExtMultiplier);
            var previous = unchecked((ulong)target - RandomExtIncrement) * inverse;
            var rng = new SimRandom();
            rng.SetRandomExtKey64(unchecked((int)(previous >> 32)), unchecked((int)previous));
            return rng;
        }

        [Fact]
        public void LobbyChoicesSpreadOverNearbySeeds()
        {
            // the raw LCG gives seeds 1..3 first draws within 0.0001 of each other, so random nations all came out the same
            Assert.True(Math.Abs(new SimRandom(1).Next() - new SimRandom(3).Next()) < 0.0001);
            var draws = Enumerable.Range(-50, 2000).Select(s => SimRandom.ForChoices(s).Next()).ToList();
            Assert.All(draws, d => Assert.InRange(d, 0.0, 1.0));
            var picks = Enumerable.Range(1, 24).Select(s => (int)(SimRandom.ForChoices(s).Next() * 22)).ToList();
            Assert.True(picks.Distinct().Count() >= 10, string.Join(",", picks));
            Assert.Equal(SimRandom.ForChoices(5).Next(), SimRandom.ForChoices(5).Next());
            Assert.NotEqual(SimRandom.ForChoices(5).Next(), SimRandom.ForChoices(5, 17).Next());
        }

        [Fact]
        public void KeyTenMatchesEngineFirstDraws()
        {
            var rng = new SimRandom(10);
            var states = new uint[] { 0x3C78CBE1u, 0x3742C9CCu, 0xC97802BBu };
            var values = new[] { 0.236218214f, 0.215862855f, 0.7869875f };
            for (var i = 0; i < states.Length; i++)
            {
                Assert.Equal((double)values[i], rng.Next());
                var (key0, key1) = rng.GetRandomExtKey64();
                Assert.Equal(0, key0);
                Assert.Equal(states[i], unchecked((uint)key1));
            }
        }

        [Fact]
        public void Float32RoundingMatchesEngineEdges()
        {
            // states 0xFFFFFF80..0xFFFFFFFF round to 1.0f, and 0x7FFFFFFF/0x80000000 round to 0.5f
            for (ulong state = 0xFFFFFF80UL; state <= 0xFFFFFFFFUL; state++)
                Assert.Equal((double)1.0f, BeforeState((long)state).Next());
            Assert.Equal((double)0.5f, BeforeState(0x7FFFFFFFL).Next());
            Assert.Equal((double)0.5f, BeforeState(0x80000000L).Next());
        }

        [Fact]
        public void NegativeKeySignExtends()
        {
            var rng = new SimRandom(-100000);
            Assert.Equal((double)-0.26627177f, rng.Next());
            Assert.Equal((-1, unchecked((int)0xBBD59D3F)), rng.GetRandomExtKey64());
        }

        [Fact]
        public void NegativeKeySignExtendsFromInitialState()
        {
            var rng = new SimRandom();
            rng.SetRandomKey(-100000);
            Assert.Equal((-1, -100000), rng.GetRandomExtKey64());
            rng.Reset();
            Assert.Equal((-1, -100000), rng.GetRandomExtKey64());
            Assert.Equal((double)-0.26627177f, rng.Next());
        }

        [Fact]
        public void DefaultGameStateIsAb2a51()
        {
            var rng = new SimRandom();
            Assert.Equal((0, 0xab2a51), rng.GetRandomExtKey64());
            Assert.Equal(new SimRandom(0xab2a51).Next(), rng.Next());
        }

        [Fact]
        public void ResetRestoresOriginalSeed()
        {
            var rng = new SimRandom(10);
            var first = rng.Next();
            var second = rng.Next();
            rng.Reset();
            Assert.Equal(first, rng.Next());
            Assert.Equal(second, rng.Next());

            rng.SetRandomExtKey64(0, 10);
            var again = rng.Next();
            rng.Reset();
            Assert.Equal(again, rng.Next());
        }

        [Fact]
        public void SplitAndJoinPreserveKeyOrder()
        {
            var rng = new SimRandom();
            rng.SetRandomExtKey64(0x12345678, unchecked((int)0x9ABCDEF0));
            Assert.Equal((0x12345678, unchecked((int)0x9ABCDEF0)), rng.GetRandomExtKey64());
            Assert.Equal(unchecked((int)0x9ABCDEF0), rng.GetRandomKey());

            // Map key1 is the low dword, key0 = 0.
            var a = new SimRandom(10);
            var b = new SimRandom();
            b.SetRandomExtKey64(0, 10);
            Assert.Equal(a.Next(), b.Next());
            Assert.Equal(a.Next(), b.Next());

            // A non-zero high dword (bit 63 set here) changes the sign of the first draw.
            var lowStream = new SimRandom();
            lowStream.SetRandomExtKey64(0, 10);
            var high = new SimRandom();
            high.SetRandomExtKey64(unchecked((int)0x80000000), 10);
            Assert.Equal((unchecked((int)0x80000000), 10), high.GetRandomExtKey64());
            high.Reset();
            Assert.Equal((unchecked((int)0x80000000), 10), high.GetRandomExtKey64());
            Assert.Equal((double)0.236218214f, lowStream.Next());
            Assert.True(high.Next() < 0);
        }

        [Fact]
        public void NeighbouringSeedsPlayDifferentNumbers()
        {
            var a = new SimRandom(1);
            var b = new SimRandom(2);
            var first = new HashSet<double>();
            for (var i = 0; i < 100; i++) first.Add(a.Next());
            for (var i = 0; i < 100; i++) Assert.DoesNotContain(b.Next(), first);
        }

        [Fact]
        public void DelphiRandomMatchesSystemRandom()
        {
            var rng = new DelphiRandom(0);
            Assert.Equal(0u, rng.RandSeed);
            Assert.Equal(1.0 / 4294967296.0, rng.NextDouble());
            Assert.Equal(1u, rng.RandSeed);
            Assert.Equal((float)(0x08088406u * (1.0 / 4294967296.0)), rng.NextFloat());
            Assert.Equal(0x08088406u, rng.RandSeed);

            var range = new DelphiRandom(0);
            Assert.Equal(0, range.Next(0x7fffffff));
            Assert.Equal(1u, range.RandSeed);
            Assert.Equal((int)(((ulong)0x7fffffffu * 0x08088406u) >> 32), range.Next(0x7fffffff));
            Assert.Equal(0x08088406u, range.RandSeed);
        }

        [Fact]
        public void GenerateMapRandKeyIsDeterministicAndBounded()
        {
            var rng = new DelphiRandom(0);
            var (key0, key1) = rng.GenerateMapRandKey();
            Assert.Equal(0, key0);
            Assert.Equal(0, key1);
            Assert.Equal(1u, rng.RandSeed);

            Assert.Equal(new DelphiRandom(0).GenerateMapRandKey(), new DelphiRandom(0).GenerateMapRandKey());
            var one = new DelphiRandom(0);
            var other = new DelphiRandom(0);
            for (var i = 0; i < 64; i++)
            {
                var draw = one.GenerateMapRandKey();
                Assert.Equal(draw, other.GenerateMapRandKey());
                Assert.Equal(0, draw.Key0);
                Assert.InRange(draw.Key1, 0, 0x7ffffffe);
            }
        }
    }
}
