using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class EconomyTests
    {
        // the eng peasant's clips: workwood 18 frames, construct 13 frames
        private static UnitType Peasant() => new UnitType
        {
            Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Price = new[] { 0, 100 }, BuildTime = 12.5f,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f,
        };

        private static UnitType Storehouse() => new UnitType
        {
            Sid = "eursto", MaxHp = 10000, IsBuilding = true, Material = 2, NoHungry = true,
            ResourceBase = new[] { false, false, true, true },
        };

        [Fact]
        public void PeasantCarries28WoodAfter14WorkLoops()
        {
            var world = new World(1);
            var peasant = world.Spawn(Peasant(), 0, 0, 0);
            world.Spawn(Storehouse(), 0, -1, 0);
            world.Gather(peasant, world.AddResource(PlayerState.Wood, 0.5f, 0, 100));
            world.Run(14 * 19);   // a work swing is the 18-frame clip plus one frame: the 14th hit lands on tick 266, the load is dropped the tick after
            Assert.Equal(0, world.Player(0).Res[PlayerState.Wood]);
            Assert.Equal(14, peasant.ResAmount);
            world.Run(1);
            Assert.Equal(28, world.Player(0).Res[PlayerState.Wood]);
            Assert.Equal(86, world.Resources[0].Hp);
        }

        [Fact]
        public void OnePeasantBuildsAHouseIn87HammerHits()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Wood] = 100;
            world.Player(0).Res[PlayerState.Stone] = 100;
            var house = new UnitType { Sid = "enghou", MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, Farm = 25, BuildTime = 31.25f, Price = new[] { 0, 0, 100, 100 } };
            var site = world.Found(house, 0, 1, 0)!;
            Assert.Null(world.Found(house, 0, 3, 0));   // the price is gone
            world.Build(world.Spawn(Peasant(), 0, 0, 0), site);
            world.Run(87 * 14 - 1);   // 0.359375 / 31.25 of progress per hit: 86.96 hits, one swing every 14 ticks (0.4375 s, as measured on the original)
            Assert.False(site.Built);
            world.Run(1);
            Assert.True(site.Built);
            Assert.Equal(25, world.Player(0).Farm);
            Assert.Equal(5000, site.Hp);
        }

        [Fact]
        public void AFinishedBuildingEndsAtFullHpEvenWhenPerHitRoundingFallsShort()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Wood] = 1000;
            world.Player(0).Res[PlayerState.Stone] = 1000;
            var centre = new UnitType { Sid = "engcen", MaxHp = 4030, IsBuilding = true, Material = 2, NoHungry = true, BuildTime = 156.25f, Price = new[] { 0, 0, 100, 100 } };
            var site = world.Found(centre, 0, 1, 0)!;
            world.Build(world.Spawn(Peasant(), 0, 0, 0), site);
            world.Run(436 * 14);
            Assert.True(site.Built);
            Assert.Equal(4030, site.Hp);   // 435 hits of round(4030 * 0.359375 / 156.25) = 9 would stop at 3916 without the finished-hp rule
        }

        [Fact]
        public void TrainingTakesBuildTimeAndNeedsALivingPlace()
        {
            var world = new World(1);
            var centre = world.Spawn(new UnitType { Sid = "engcen", MaxHp = 4030, IsBuilding = true, Material = 2, NoHungry = true }, 0, 0, 0);
            world.Player(0).Res[PlayerState.Food] = 150;
            Assert.True(world.Train(centre, Peasant()));
            Assert.False(world.Train(centre, Peasant()));   // 50 food left
            world.Run(13 * World.TicksPerSecond);
            Assert.Single(world.Units);   // no living place, no peasant
            world.Player(0).Farm = 10;
            world.Run((int)(12.5f * World.TicksPerSecond) - 1);
            Assert.Single(world.Units);
            world.Run(1);
            Assert.Equal(2, world.Units.Count);
            Assert.Equal(1, world.Player(0).FarmUsed);
        }

        [Fact]
        public void AnAiProductionFactorStretchesTrainingTime()
        {
            var world = new World(1);
            var centre = world.Spawn(new UnitType { Sid = "engcen", MaxHp = 4030, IsBuilding = true, Material = 2, NoHungry = true }, 0, 0, 0);
            world.Player(0).Res[PlayerState.Food] = 150;
            world.Player(0).Farm = 10;
            world.Player(0).ProductionFactor = 0.5f;   // internal difficulty 1, the lobby's "Hard"
            Assert.True(world.Train(centre, Peasant()));
            world.Run(13 * World.TicksPerSecond);   // 12.5 s at full speed
            Assert.Single(world.Units);
            world.Run(13 * World.TicksPerSecond);
            Assert.Equal(2, world.Units.Count);
        }

        [Fact]
        public void TrainedUnitsWalkToTheRallyPointAndPeasantsGatherNearIt()
        {
            var world = new World(1);
            var centre = world.Spawn(new UnitType { Sid = "engcen", MaxHp = 4030, IsBuilding = true, Material = 2, NoHungry = true }, 0, 0, 0);
            world.Player(0).Res[PlayerState.Food] = 1000;
            world.Player(0).Farm = 10;
            world.SetRally(centre, 6, 0);
            Assert.True(world.Train(centre, Peasant()));   // no peasant usage: walks like a soldier
            world.Run(20 * World.TicksPerSecond);
            var walker = world.Units[1];
            Assert.True(System.Math.Abs(walker.X - 6) < 1 && System.Math.Abs(walker.Z) < 1, $"at {walker.X}, {walker.Z}");

            world.AddResource(PlayerState.Wood, -5, 2, 100);   // 2 tiles from the next rally point: found by the second, 2.25-tile search
            world.SetRally(centre, -5, 0);
            var peasant = Peasant();
            peasant.Usage = UnitType.UsagePeasant;
            Assert.True(world.Train(centre, peasant));
            world.Run(13 * World.TicksPerSecond);
            Assert.Equal(PlayerState.Wood, world.Units[2].GatheringType);
        }

        [Fact]
        public void MineAndUpkeepRatesFollowTheBankFormulas()
        {
            var world = new World(1);
            var mine = world.Spawn(new UnitType { Sid = "eurgol", MaxHp = 2500, IsBuilding = true, Material = 2, NoHungry = true, PeasantAbsorber = 5, Produce = new[] { 0, 0, 0, 0, 13 } }, 0, 0, 0);
            for (var i = 0; i < 6; i++) world.Enter(world.Spawn(Peasant(), 0, 0.5f, 0), mine);
            world.Player(0).Res[PlayerState.Food] = 1000;
            world.Run(10 * World.TicksPerSecond);
            Assert.Equal(5, mine.InsideCount);   // the sixth doesn't fit
            Assert.InRange(world.Player(0).Res[PlayerState.Gold], 82, 83);   // 5 * 13 * 32 / 250 = 8.32 a second
            Assert.InRange(1000 - world.Player(0).Res[PlayerState.Food], 2, 3);    // 6 * 30 * 32 / 20000 = 0.288 a second
        }

        [Theory]
        [InlineData("pine1", PlayerState.Wood)]
        [InlineData("leaftree3", PlayerState.Wood)]
        [InlineData("palm2", PlayerState.Wood)]
        [InlineData("palmsmall1", 0)]
        [InlineData("stones4", PlayerState.Stone)]
        [InlineData("searocks1", 0)]
        [InlineData("fern", 0)]
        public void MapObjectsBecomeResourcesByName(string basename, int type) => Assert.Equal(type, World.ResourceTypeOf(basename));

        [Fact]
        public void AFinishedMillGetsFields()
        {
            var world = new World(1);
            var mill = new UnitType { Sid = "eurmil", MaxHp = 20000, IsBuilding = true, Material = 2, NoHungry = true, Usage = 1, BuildTime = 1, ResourceBase = new[] { false, true } };
            world.Build(world.Spawn(Peasant(), 0, 0, 0), world.Found(mill, 0, 1, 0)!);
            world.Run(10 * World.TicksPerSecond);
            Assert.Equal(45, world.Resources.Count(r => r.Type == PlayerState.Food));   // 49 spots, four too near the mill's body
            Assert.All(world.Resources, r => Assert.False(r.Ripe));
        }

        [Fact]
        public void AFieldRipensWearsOutRestsAndGrowsAgain()
        {
            var world = new World(1);
            var mill = new UnitType { Sid = "eurmil", MaxHp = 20000, IsBuilding = true, Material = 2, NoHungry = true, Usage = 1, ResourceBase = new[] { false, true } };
            world.SeedFields(world.Spawn(mill, 0, 0, 0));
            world.Player(0).Res[PlayerState.Food] = 1_000_000;
            var field = world.Resources.OrderBy(r => r.X * r.X + r.Z * r.Z).First();
            world.Run(80 * World.TicksPerSecond);
            Assert.False(field.Ripe);
            world.Run(10 * World.TicksPerSecond);   // 87.5 s
            Assert.True(field.Ripe);
            Assert.Equal(25000, field.Hp);
            world.Gather(world.Spawn(Peasant(), 0, field.X, field.Z), field);
            var rested = -1.0;
            for (var t = 0; t < 600 && rested < 0; t++)
            {
                world.Run(World.TicksPerSecond);
                if (!field.Ripe) rested = world.Time;
            }
            Assert.True(rested > 0, "251 hits of 100 take it below 0");
            Assert.True(rested < 90 + 251 * 1.0, "a hit a second or less");
            world.Run(22 * World.TicksPerSecond);   // rested 21.875 s, now growing again
            Assert.False(field.Ripe);
            world.Run(90 * World.TicksPerSecond);
            Assert.True(field.Ripe);
        }

        [Fact]
        public void PeasantRepairsADamagedFinishedBuildingAt20HpPerHit()
        {
            var world = new World(1);
            var house = world.Spawn(new UnitType { Sid = "enghou", MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true }, 0, 0, 0);
            // a single hammer-like hit from an enemy leaves it damaged
            var attacker = world.Spawn(new UnitType
            {
                Sid = "burglar", MaxHp = 100, Material = 1, CanKill = new[] { false, true, true }, SearchRadius = 3,
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindPike, Damage = 100, RangeMax = 3, Pause = 100, CycleTime = 100 } },
            }, 1, 1, 0);
            world.Attack(attacker, house);
            world.Run(2 * World.TicksPerSecond);
            world.Kill(attacker);
            Assert.True(house.Hp < house.Type.MaxHp);
            var before = house.Hp;
            var peasantType = Peasant();
            peasantType.Usage = UnitType.UsagePeasant;
            var peasant = world.Spawn(peasantType, 0, 4, 0);
            world.Repair(peasant, house);
            for (var t = 0; t < 20 * World.TicksPerSecond && house.Hp == before; t++) world.Step();
            Assert.Equal(before + 20, house.Hp);
            world.Run(20 * World.TicksPerSecond);
            Assert.Equal(house.Type.MaxHp, house.Hp);
            Assert.True(peasant.Idle);   // the order ends when the building is full
            Assert.All(new[] { PlayerState.Wood, PlayerState.Stone, PlayerState.Gold }, r => Assert.Equal(0, world.Player(0).Res[r]));
        }

        [Fact]
        public void ATowerShootsAnEnemyInRangeAndPaysItsShotCost()
        {
            var world = new World(1);
            world.Player(0).Res[PlayerState.Iron] = 100;
            world.Player(0).Res[PlayerState.Coal] = 100;
            var tower = world.Spawn(new UnitType
            {
                Sid = "eurtow", MaxHp = 20000, IsBuilding = true, Material = 2, NoHungry = true, Kmask = 2, SearchRadius = 26.25f, MinAttackRadius = 10.3125f,
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindBullet, Damage = 1000, RangeMin = 10.3125f, RangeMax = 28.125f, Pause = 12.5f, Cost = new[] { 0, 0, 0, 0, 0, 10, 30 } } },
            }, 0, 0, 0);
            var target = world.Spawn(new UnitType { Sid = "pikeman", MaxHp = 100000 }, 1, 15, 0);
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(1, tower.Hits);
            Assert.True(target.Hp < target.Type.MaxHp);
            Assert.Equal(90, world.Player(0).Res[PlayerState.Iron]);
            Assert.Equal(70, world.Player(0).Res[PlayerState.Coal]);
        }

        [Fact]
        public void APriestHealsAWoundedFriendAndIgnoresEnemies()
        {
            var world = new World(1);
            var priest = world.Spawn(new UnitType
            {
                Sid = "priest", MaxHp = 100, Material = 1, SearchRadius = 7.5f, CanKill = new[] { false, true },
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindHeal, Damage = 20, RangeMax = 7.5f, CycleTime = 0.5f } },
            }, 0, 0, 0);
            var friend = world.Spawn(new UnitType { Sid = "pikeman", MaxHp = 100, Material = 1 }, 0, 5, 0);
            var attacker = world.Spawn(new UnitType
            {
                Sid = "burglar", MaxHp = 100, Material = 1, CanKill = new[] { false, true }, SearchRadius = 3,
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindPike, Damage = 30, RangeMax = 3, Pause = 100, CycleTime = 100 } },
            }, 1, 6, 0);
            world.Attack(attacker, friend);
            for (var t = 0; t < World.TicksPerSecond && friend.Hp == friend.Type.MaxHp; t++) world.Step();
            world.Kill(attacker);
            Assert.True(friend.Hp < friend.Type.MaxHp);
            world.Run(10 * World.TicksPerSecond);
            Assert.Equal(friend.Type.MaxHp, friend.Hp);
            var enemy = world.Spawn(new UnitType { Sid = "dummy", MaxHp = 1000, Material = 1 }, 1, 4, 0);
            world.Run(3 * World.TicksPerSecond);
            Assert.Equal(enemy.Type.MaxHp, enemy.Hp);
            Assert.Null(priest.Target);
        }

        [Fact]
        public void MusketNeedsIronAndCoalForEachShot()
        {
            var world = new World(1);
            var musket = world.Spawn(new UnitType
            {
                Sid = "musketeer", MaxHp = 70, SearchRadius = 15, MinAttackRadius = 7.5f,
                Weapons = new[] { new WeaponType { Slot = 1, Kind = UnitType.KindBullet, Damage = 12, RangeMin = 7.5f, RangeMax = 15, Pause = 4.6875f, CycleTime = 0.8125f, Cost = new[] { 0, 0, 0, 0, 0, 2, 4 } } },
            }, 0, 0, 0);
            world.Spawn(new UnitType { Sid = "dummy", MaxHp = 100000 }, 1, 10, 0);
            world.Run(10 * World.TicksPerSecond);
            Assert.Equal(0, musket.Hits);
            world.Player(0).Res[PlayerState.Iron] = 3;
            world.Player(0).Res[PlayerState.Coal] = 100;
            world.Run(20 * World.TicksPerSecond);
            Assert.Equal(1, musket.Hits);   // 1 iron left
            Assert.Equal(1, world.Player(0).Res[PlayerState.Iron]);
        }
    }
}
