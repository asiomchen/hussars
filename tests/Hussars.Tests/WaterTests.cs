using System;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class WaterTests
    {
        // a 20 x 20 tile sea (40 x 40 half tiles), an island in the middle and a land strip along z = 15..20 with a 1-tile channel
        private static PathGrid Sea()
        {
            var tags = new byte[40 * 40];
            for (var cz = 0; cz < 40; cz++)
                for (var cx = 0; cx < 40; cx++)
                {
                    var island = cx >= 16 && cx < 24 && cz >= 10 && cz < 30;
                    var strip = cz >= 34 && !(cx >= 19 && cx < 21);
                    tags[cz * 40 + cx] = island || strip ? (byte)0 : PathGrid.TagWater;   // 0: open land
                }
            return PathGrid.FromCollision(20, 20, tags);
        }

        private static UnitType Ship(float radius = 0.5f) => new UnitType { Sid = "yacht", MaxHp = 100, Speed = 1.5f, Radius = radius, Water = true, TurnRate = 90 };

        [Fact]
        public void WaterGridLeavesRoomForTheHull()
        {
            var grid = Sea();
            Assert.True(grid.Blocked(-6, 0));                 // water blocks men
            Assert.False(grid.Blocked(0, 0));                 // the island doesn't
            Assert.True(grid.ForWater(0).Blocked(0, 0));      // but blocks ships
            Assert.False(grid.ForWater(0).Blocked(0, 8.2f));  // the channel, 1 tile wide, takes a small boat
            Assert.True(grid.ForWater(1).Blocked(0, 8.2f));   // not a hull of radius half a tile
            Assert.False(grid.ForWater(2).Blocked(-6, 0));    // open sea
            Assert.True(grid.ForWater(1).Blocked(-9.9f, 0));  // the map edge counts as land
        }

        [Fact]
        public void ShipSailsAroundTheIslandAndLandUnitsStayAshore()
        {
            var world = new World(1, Sea());
            var ship = world.Spawn(Ship(), 0, -6, 0);
            world.Order(ship, 6, 0);
            var landed = false;
            for (var t = 0; t < 40 * World.TicksPerSecond; t++)
            {
                world.Step();
                landed |= world.Grid!.ForWater(1).Blocked(ship.X, ship.Z);
            }
            Assert.False(landed);
            Assert.Equal(6, ship.X, 3);   // arrived and stopped
            Assert.Equal(0, ship.Z, 3);
            var man = world.Spawn(new UnitType { Sid = "pikeman", MaxHp = 1, Speed = 1.2f }, 0, 5, 9);   // on the strip
            world.Order(man, 5, 5);
            world.Run(10 * World.TicksPerSecond);
            Assert.True(man.Z >= 7);   // stops at the shore
        }

        [Fact]
        public void ShipTurnsBeforeItMakesWay()
        {
            var world = new World(1);
            var ship = world.Spawn(Ship(), 0, 0, 0);   // bow along +x
            world.Order(ship, -10, 0);
            world.Run(World.TicksPerSecond);           // 90 deg/s: still more than 45 deg off after 1 s
            Assert.Equal(0, ship.X, 3);
            world.Run(2 * World.TicksPerSecond);
            Assert.True(ship.X < -0.5f);
        }

        [Fact]
        public void FlankGunsTurnBroadside()
        {
            var world = new World(1);
            var gun = new WeaponType { Slot = 0, Kind = 7, Damage = 10, RangeMax = 10, Pause = 5, CycleTime = 0.5f };
            var frigate = world.Spawn(new UnitType { Sid = "frigate", MaxHp = 100, SearchRadius = 10, Water = true, ShotFlanks = true, TurnRate = 45, Weapons = new[] { gun } }, 0, 0, 0, 0.3f);
            world.Spawn(new UnitType { Sid = "dummy", MaxHp = 100000 }, 1, 0, 5);   // straight to port (+z)
            world.Run(5 * World.TicksPerSecond);
            Assert.Equal(1, frigate.Hits);
            Assert.InRange(Math.Abs(Math.IEEERemainder(frigate.Facing, 2 * Math.PI)), 0, 0.09);   // turned back to 0: target abeam
        }

        [Fact]
        public void ShipsFireOnOrderAndReloadWithoutWaitingForTheAttackClip()
        {
            var world = new World(1);
            var gun = new WeaponType { Kind = 7, Damage = 10, RangeMax = 10, Pause = 2, PrepareTime = 3, CycleTime = 11 };
            var ship = Ship();
            ship.Weapons = new[] { gun };
            var attacker = world.Spawn(ship, 0, 0, 0);
            var target = world.Spawn(new UnitType { MaxHp = 1000 }, 1, 5, 0);
            world.Attack(attacker, target);

            world.Step();
            Assert.Equal(1, attacker.Hits);
            world.Run(2 * World.TicksPerSecond);   // the pause is 2 s plus 0.05 s for a ship
            Assert.Equal(1, attacker.Hits);
            world.Run(2);
            Assert.Equal(2, attacker.Hits);
        }
    }
}
