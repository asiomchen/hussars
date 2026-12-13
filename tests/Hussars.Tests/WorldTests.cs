using System.Collections.Generic;
using System.Linq;
using Hussars.Formats;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class WorldTests
    {
        // pikeman as _unit_InitBase leaves it (eng, Steam build 3154226), cut to the fields the simulation reads
        private static UnitType Pikeman() => UnitType.FromScript("pikeman",
            new Dictionary<string, object?>
            {
                ["maxhp"] = 90L, ["shield"] = 0L, ["speed"] = 1L,
                ["protection"] = new List<object?> { 0L, 3L, 2L, 4L, 210L, 6L, 0L, 40L },
                ["weapon"] = new List<object?> { new Dictionary<string, object?> { ["damage"] = 8L, ["radiusmax"] = 1.875, ["pause"] = 0L } },
            },
            new Dictionary<string, object?>
            {
                ["radius"] = 0.1875, ["searchradius"] = 13.125, ["minattackradius"] = 0.65625, ["usage"] = 20L, ["material"] = 1L,
                ["cankill"] = new List<object?> { false, true },
                ["weapon"] = new List<object?> { new Dictionary<string, object?> { ["enabled"] = true, ["radiusmin"] = 0L, ["kind"] = 1L, ["detectradiusmax"] = 1875.0 } },
            },
            1.2,
            new List<AclCycle>
            {
                new AclCycle { Name = "attack0", From = "idle", Items = { new AclItem { Action = "actAnimation", AnimationName = "prepare0" } } },
                new AclCycle { Name = "attack0", From = "attack0", Items = { new AclItem { Action = "actExecuteState" }, new AclItem { Action = "actAnimation", AnimationName = "attack0" } } },
            },
            new List<AnimationClip> { new AnimationClip("attack0", 32, 46, ""), new AnimationClip("prepare0", 135, 144, "") });

        private static UnitType Musketeer() => new UnitType
        {
            Sid = "musketeer", MaxHp = 70, Speed = 1.2f, SearchRadius = 15, MinAttackRadius = 7.5f,
            Weapons = new[] { new WeaponType { Slot = 1, Kind = UnitType.KindBullet, Damage = 12, RangeMin = 7.5f, RangeMax = 15, Pause = 4.6875f, PrepareTime = 0.84375f, CycleTime = 0.8125f } },
        };

        private static UnitType Dummy() => new UnitType { Sid = "dummy", MaxHp = 100000, Protection = new int[10] };

        [Fact]
        public void FromScriptReadsStatsAndAttackTiming()
        {
            var t = Pikeman();
            Assert.Equal(90, t.MaxHp);
            Assert.Equal(3, t.Protection[UnitType.KindPike]);
            Assert.Equal(1.2f, t.Speed);
            Assert.True(t.Kills(1));
            var w = Assert.Single(t.Weapons);
            Assert.Equal((UnitType.KindPike, 8, 1.875f), (w.Kind, w.Damage, w.RangeMax));
            Assert.Equal(15 / 32f, w.CycleTime);    // attack0 clip, frames 32..46
            Assert.Equal(10 / 32f, w.PrepareTime);  // prepare0 clip, frames 135..144
        }

        [Fact]
        public void DamageSubtractsArmourAndIsAtLeastOne()
        {
            var world = new World(1);
            var pike = world.Spawn(Pikeman(), 0, 0, 0);
            var other = world.Spawn(Pikeman(), 1, 1, 0);
            Assert.Equal(8 - 3, World.Damage(pike, other, pike.Type.Weapons[0], new SimRandom(1)));
            var armoured = world.Spawn(new UnitType { MaxHp = 10, Shield = 20 }, 1, 2, 0);
            Assert.Equal(1, World.Damage(pike, armoured, pike.Type.Weapons[0], new SimRandom(1)));
        }

        [Fact]
        public void BulletsHeadShotAboutOneInTwenty()
        {
            var world = new World(1);
            var musket = world.Spawn(Musketeer(), 0, 0, 0);
            var target = world.Spawn(Pikeman(), 1, 10, 0);
            var rng = new SimRandom(7);
            var damage = Enumerable.Range(0, 10000).Select(_ => World.Damage(musket, target, musket.Type.Weapons[0], rng)).ToList();
            Assert.All(damage, d => Assert.True(d == 12 - 4 || d > 12 - 4));
            Assert.InRange(damage.Count(d => d > 8), 400, 600);
        }

        [Fact]
        public void MeleeHitsOncePerAttackCycle()
        {
            var world = new World(1);
            var pike = world.Spawn(Pikeman(), 0, 0, 0);
            world.Spawn(Dummy(), 1, 1, 0);
            world.Run(10 * World.TicksPerSecond);
            // the first hit after the prepare clip (10 frames, plus up to 0.15 s until the first search), then one per 15-frame attack loop
            Assert.InRange(pike.Hits, 20, 21);
        }

        [Fact]
        public void MusketFiresOncePerReloadPause()
        {
            var world = new World(1);
            var musket = world.Spawn(Musketeer(), 0, 0, 0);
            world.Spawn(Dummy(), 1, 10, 0);
            world.Run(20 * World.TicksPerSecond);
            Assert.Equal(1 + (int)((20 - 0.15 - 0.84375) / 4.6875), musket.Hits);
        }

        [Fact]
        public void SameSeedReplaysIdentically()
        {
            ulong Battle(int seed)
            {
                var world = new World(seed);
                for (var i = 0; i < 50; i++)
                {
                    world.Spawn(Pikeman(), 0, -10 - i / 10 * 0.6f, (i % 10) * 0.6f);
                    world.Spawn(Musketeer(), 1, 10 + i / 10 * 0.6f, (i % 10) * 0.6f);
                }
                foreach (var u in world.Units) world.Order(u, u.Player == 0 ? 20 : -20, 0, attack: true);
                world.Run(60 * World.TicksPerSecond);
                Assert.Contains(world.Units, u => u.Dead);
                return world.Checksum();
            }
            Assert.Equal(Battle(3), Battle(3));
        }

        [Fact]
        public void UnitPathsThroughTheGapInAWall()
        {
            // 20 x 20 tiles = 40 x 40 half-tile cells; a wall along x = 0 with a gap near the top
            const int n = 40;
            var blocked = new bool[n * n];
            for (var cz = 0; cz < n; cz++)
                if (cz < 34) blocked[cz * n + n / 2] = true;
            var world = new World(1, new PathGrid(n, n, blocked));
            var u = world.Spawn(new UnitType { Sid = "walker", MaxHp = 1, Speed = 1.2f }, 0, -5, -5);
            world.Order(u, 5, -5);
            for (var t = 0; t < 60 * World.TicksPerSecond; t++)
            {
                world.Step();
                Assert.False(world.Grid!.Blocked(u.X, u.Z));
            }
            Assert.Equal((5f, -5f), (u.X, u.Z));
        }
    }
}
