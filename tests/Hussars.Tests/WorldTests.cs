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
                ["bcancapture"] = true, ["bprotector"] = true,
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

        private static UnitType Gun() => new UnitType { Sid = "cannon", MaxHp = 9000, Mmask = 32, Material = 5, Protection = new int[10], BCapture = true, BArtillery = true };

        [Fact]
        public void EnemySoldierWithinFourTilesCapturesAGun()
        {
            var w = new World(1);
            var gun = w.Spawn(Gun(), 0, 0, 0);
            var pike = w.Spawn(Pikeman(), 1, 3.5f, 0);
            w.Run(3 * World.TicksPerSecond);   // the gun checks every 0.5 s
            Assert.Equal(1, gun.Player);
            Assert.False(gun.Dead);
            Assert.Equal(1, pike.Player);
        }

        [Fact]
        public void AGunWithItsOwnSoldierNearbyIsNotCaptured()
        {
            var w = new World(1);
            var gun = w.Spawn(Gun(), 0, 0, 0);
            w.Spawn(Pikeman(), 0, -3, 0);   // a protector within 8 tiles
            w.Spawn(Pikeman(), 1, 3.5f, 0);
            w.Run(3 * World.TicksPerSecond);
            Assert.Equal(0, gun.Player);
        }

        [Fact]
        public void AGunOutOfCaptureRangeStaysPut()
        {
            var w = new World(1);
            var gun = w.Spawn(Gun(), 0, 0, 0);
            w.Spawn(Dummy(), 1, 5, 0);   // too far (and not a soldier that walks)
            w.Run(3 * World.TicksPerSecond);
            Assert.Equal(0, gun.Player);
        }

        private static UnitType Capturer() => new UnitType { Sid = "capturer", MaxHp = 100, Speed = 1.2f, Material = 1, BCanCapture = true };

        [Fact]
        public void AnOrderedCapturerWalksUpToATownCentreAndTakesItWithItsFarm()
        {
            var w = new World(1);
            var soldier = w.Spawn(Capturer(), 0, 10, 0);
            var centre = w.Spawn(new UnitType { Sid = "engcen", MaxHp = 4000, IsBuilding = true, Material = 2, Farm = 100, BCapture = true, BSlowDeath = true }, 1, 0, 0);
            Assert.Equal(100, w.Player(1).Farm);
            w.Attack(soldier, centre);
            w.Run(12 * World.TicksPerSecond);
            Assert.Equal(0, centre.Player);
            Assert.Equal(100, w.Player(0).Farm);
            Assert.Equal(0, w.Player(1).Farm);

            var w2 = new World(1);
            var pike = w2.Spawn(Capturer(), 0, 3.5f, 0);
            var guarded = w2.Spawn(new UnitType { Sid = "engcen", MaxHp = 4000, IsBuilding = true, Material = 2, Farm = 100, BCapture = true }, 1, 0, 0);
            w2.Spawn(Pikeman().Unarmed(), 1, -3, 0);   // a protector inside 8 tiles
            w2.Run(4 * World.TicksPerSecond);
            Assert.Equal(1, guarded.Player);
        }

        [Fact]
        public void APeasantChangesOwnerOrDiesWhenAnAiTakesItOnVeryHard()
        {
            var peasantType = new UnitType { Sid = "peasant", MaxHp = 50, Material = 1, Usage = UnitType.UsagePeasant, BCapture = true };
            var w = new World(1);
            w.Spawn(Capturer(), 0, 3.5f, 0);
            var peasant = w.Spawn(peasantType, 1, 0, 0);
            w.Run(3 * World.TicksPerSecond);
            Assert.Equal(0, peasant.Player);
            Assert.False(peasant.Dead);
            Assert.Equal(2, w.Player(0).FarmUsed);   // capturer and the captured peasant
            Assert.Equal(0, w.Player(1).FarmUsed);

            var ai = new World(1);
            ai.Player(1).IsAi = true;
            ai.Player(1).Difficulty = 3;   // Very Hard: bEasy is below 3
            ai.Spawn(Capturer(), 0, 3.5f, 0);
            var victim = ai.Spawn(peasantType, 1, 0, 0);
            ai.Run(3 * World.TicksPerSecond);
            Assert.True(victim.Dead);
        }

        [Fact]
        public void CapturingAMineTakesItsPeasantsAndIncome()
        {
            var w = new World(1);
            var peasantType = new UnitType { Sid = "peasant", MaxHp = 50, Speed = 1.2f, Material = 1, Usage = UnitType.UsagePeasant, BCapture = true };
            var mine = w.Spawn(new UnitType { Sid = "eurgol", MaxHp = 2500, IsBuilding = true, Material = 2, Usage = 7, PeasantAbsorber = 5, BCapture = true, Produce = new[] { 0, 0, 0, 0, 13 } }, 1, 0, 0);
            var miner = w.Spawn(peasantType, 1, 1, 0);
            w.Enter(miner, mine);
            w.Run(3 * World.TicksPerSecond);
            Assert.Equal(mine, miner.Inside);
            Assert.Equal(13, w.Player(1).Income[PlayerState.Gold]);
            w.Spawn(Capturer(), 0, 3.5f, 0);
            w.Run(4 * World.TicksPerSecond);
            Assert.Equal(0, mine.Player);
            Assert.Equal(0, miner.Player);
            Assert.Equal(13, w.Player(0).Income[PlayerState.Gold]);
            Assert.Equal(0, w.Player(1).Income[PlayerState.Gold]);
        }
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
            Assert.Equal(15 / 32f / UnitType.AttackIntervalFactor, w.CycleTime);    // attack0 clip, frames 32..46, played at 0.8 speed while attacking
            Assert.Equal(10 / 32f / UnitType.AttackIntervalFactor, w.PrepareTime);  // prepare0 clip, frames 135..144
        }

        [Fact]
        public void DamageSubtractsArmourAndIsAtLeastOne()
        {
            var world = new World(1);
            var pike = world.Spawn(Pikeman(), 0, 0, 0);
            var other = world.Spawn(Pikeman(), 1, 1, 0);
            Assert.Equal(8 - 3, World.Damage(pike, other, 8, UnitType.KindPike, new DelphiRandom(1)));
            var armoured = world.Spawn(new UnitType { MaxHp = 10, Shield = 20 }, 1, 2, 0);
            Assert.Equal(1, World.Damage(pike, armoured, 8, UnitType.KindPike, new DelphiRandom(1)));
        }

        [Fact]
        public void BulletsHeadShotAboutOneInTwenty()
        {
            var world = new World(1);
            var musket = world.Spawn(Musketeer(), 0, 0, 0);
            var target = world.Spawn(Pikeman(), 1, 10, 0);
            var rng = new DelphiRandom(7);
            var damage = Enumerable.Range(0, 10000).Select(_ => World.Damage(musket, target, 12, UnitType.KindBullet, rng)).ToList();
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
            // the first hit after the prepare clip (10 frames at 25.6 per second, plus up to 0.15 s until the first search), then one per 15-frame attack loop (0.586 s)
            Assert.InRange(pike.Hits, 16, 18);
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

        // a cut-down registry in the script's shape: an arrow, a cannon launcher with its ball, and the ball's shrapnel
        private static Dictionary<int, ProjectileType> Registry() => ProjectileType.FromScript(new List<IDictionary<string, object?>>
        {
            new Dictionary<string, object?> { ["id"] = 20L, ["sid"] = "STRELA", ["damage"] = 25L, ["radius"] = 0.375, ["gravity"] = 2L, ["propagation"] = 3L, ["speed"] = 25L, ["time"] = -1L, ["buseownerdamage"] = true },
            new Dictionary<string, object?> { ["id"] = 26L, ["sid"] = "PPOINTT", ["propagation"] = 1L, ["time"] = 0L, ["syncweaponslist"] = new List<object?> { 9L } },
            new Dictionary<string, object?>
            {
                ["id"] = 9L, ["sid"] = "NUCL2P", ["damage"] = 340L, ["radius"] = 0.65625, ["gravity"] = 2L, ["propagation"] = 5L, ["angle"] = 10L, ["time"] = -1L,
                ["customexplosions"] = new List<object?> { null, null, null, null, new Dictionary<string, object?> { ["mincount"] = 1L, ["maxcount"] = 1L, ["list"] = new List<object?> { 50L } } },
            },
            new Dictionary<string, object?>
            {
                ["id"] = 50L, ["sid"] = "PUEXP", ["damage"] = 900L, ["radius"] = 0.1875, ["propagation"] = 1L, ["time"] = 0L,
                ["childs"] = new Dictionary<string, object?> { ["mincount"] = 20L, ["maxcount"] = 40L, ["list"] = new List<object?> { 24L } },
            },
            new Dictionary<string, object?> { ["id"] = 24L, ["sid"] = "POINTOTVZRIV", ["damage"] = 100L, ["radius"] = 0.28125, ["gravity"] = 3L, ["propagation"] = 7L, ["speed"] = 3L, ["time"] = -1L },
        });

        [Fact]
        public void RegistryReadsTheScriptRecords()
        {
            var r = Registry();
            Assert.Equal(15f, r[20].SpeedTilesPerSecond, 2);   // 25 px/frame -> 15 tiles/s
            Assert.Equal(11.5f, r[20].Gravity);                // flying arrows fall faster
            Assert.Equal(new[] { 9 }, r[26].Sync);
            Assert.Equal((20, 40), (r[50].Children.Min, r[50].Children.Max));
            Assert.Equal(new[] { 50 }, r[9].CustomExplosions[4].List);
        }

        [Fact]
        public void ArrowFliesThenHitsWhatIsNearWhereItLands()
        {
            var world = new World(1) { Projectiles = Registry() };
            var archer = world.Spawn(new UnitType { MaxHp = 20, SearchRadius = 13, Weapons = new[] { new WeaponType { Kind = UnitType.KindArrow, Damage = 25, RangeMin = 6, RangeMax = 13, Pause = 2.5f, CycleTime = 0.875f, ProjectileId = 20 } } }, 0, 0, 0);
            var target = world.Spawn(Dummy(), 1, 10, 0);
            while (archer.Hits == 0) world.Step();
            Assert.Equal(target.Type.MaxHp, target.Hp);   // in the air for 10 / 15 s
            Assert.Equal(1, world.ProjectilesInFlight);
            world.Run(World.TicksPerSecond);
            Assert.Equal(target.Type.MaxHp - 25, target.Hp);
            Assert.Equal(0, world.ProjectilesInFlight);
        }

        private static UnitType Archer() => new UnitType
        {
            Sid = "archerdip", MaxHp = 20, SearchRadius = 13, Kmask = 2,
            Weapons = new[]
            {
                new WeaponType { Slot = 0, Kind = UnitType.KindArrow, Damage = 25, RangeMin = 6, RangeMax = 13, Pause = 2.5f, CycleTime = 0.875f, ProjectileId = 20 },
                // the fire arrow is for buildings, wood and walls only
                new WeaponType { Slot = 1, Kind = UnitType.KindFireArrow, Damage = 1000, RangeMin = 5, RangeMax = 14, Pause = 0.78f, CycleTime = 0.875f, ProjectileId = 20, AttMask = 1 << 3 },
            },
        };

        [Fact]
        public void ArchersNeverShootMenWithTheFireArrow()
        {
            var world = new World(1) { Projectiles = Registry() };
            var archer = world.Spawn(Archer(), 0, 0, 0);
            var men = world.Spawn(Dummy(), 1, 5.7f, 0);   // inside the fire arrow's range (5-14) but under the arrow's minimum (6)
            world.Run(30 * World.TicksPerSecond);   // too close for the arrow and no fire arrow for men: it holds its fire
            Assert.Equal(0, archer.Hits);
            Assert.Equal(men.Type.MaxHp, men.Hp);
        }

        [Fact]
        public void AnArrowHurtsOneManEvenInACrowd()
        {
            var world = new World(1) { Projectiles = Registry() };
            var archer = world.Spawn(new UnitType { MaxHp = 20, SearchRadius = 13, Weapons = new[] { new WeaponType { Kind = UnitType.KindArrow, Damage = 25, RangeMin = 6, RangeMax = 13, Pause = 100, CycleTime = 0.875f, ProjectileId = 20 } } }, 0, 0, 0);
            var crowd = new List<Unit>();
            for (var i = 0; i < 9; i++) crowd.Add(world.Spawn(Dummy(), 1, 10 + (i % 3) * 0.1f, (i / 3) * 0.1f));   // packed inside one arrow radius
            while (archer.Hits == 0) world.Step();
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(1, crowd.Count(u => u.Hp < u.Type.MaxHp));
        }
        [Fact]
        public void CannonBallExplodesAndThrowsShrapnelAtFriendAndFoe()
        {
            var world = new World(2) { Projectiles = Registry() };
            var cannon = world.Spawn(new UnitType { MaxHp = 9000, SearchRadius = 40, Material = 5, Weapons = new[] { new WeaponType { Kind = 7, Damage = 1800, RangeMin = 10, RangeMax = 40, Pause = 11, CycleTime = 1, ProjectileId = 26 } } }, 0, 0, 0);
            var block = new List<Unit>();
            for (var i = 0; i < 25; i++) block.Add(world.Spawn(new UnitType { MaxHp = 90, Protection = new int[10] }, 1, 20 + i % 5 * 0.4f, (i / 5 - 2) * 0.4f));
            world.Run(3 * World.TicksPerSecond);   // one shot: fly about 1 s, then the shrapnel lands within 0.64 s
            Assert.Equal(1, cannon.Hits);
            Assert.Equal(0, world.ProjectilesInFlight);
            Assert.InRange(block.Count(u => u.Dead), 2, 25);
            Assert.True(cannon.Kills > 0);
        }

        // the eng peasant's clips: workwood 18 frames, construct 13 frames
        private static UnitType Peasant() => new UnitType
        {
            Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Material = 1, Usage = UnitType.UsagePeasant,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f, BuildTime = 0.5f,
        };

        private static UnitType MaskedHouse() => new UnitType
        {
            Sid = "enghou", MaxHp = 500, IsBuilding = true, Material = 2, NoHungry = true, BuildTime = 0.5f,
            Mask = new[] { "111", "111", "111" },
        };

        [Fact]
        public void UnitsCannotCrossABuildingFootprintAndWalkAroundIt()
        {
            const int n = 60;
            var grid = new PathGrid(n, n, new bool[n * n]);
            var world = new World(1, grid);
            var wall = new UnitType
            {
                Sid = "longhouse", MaxHp = 1000, IsBuilding = true, Material = 2, NoHungry = true,
                Mask = new[] { "1", "1", "1", "1", "1" },
            };
            world.Spawn(wall, 0, 0, 0);
            Assert.True(grid.Blocked(0, 0));
            Assert.False(grid.Blocked(3, 0));
            var walker = world.Spawn(new UnitType { Sid = "walker", MaxHp = 1, Speed = 1.2f }, 0, -3, 0);
            world.Order(walker, 3, 0);
            var away = 0f;
            for (var t = 0; t < 60 * World.TicksPerSecond && !walker.Idle; t++)
            {
                world.Step();
                Assert.False(grid.Blocked(walker.X, walker.Z));
                away = System.Math.Max(away, System.Math.Abs(walker.Z));
            }
            Assert.True(walker.Idle);
            Assert.Equal(3f, walker.X, 3);
            Assert.Equal(0f, walker.Z, 3);
            Assert.True(away > 1.25f, $"went only {away} off the line");

            // an order onto the blocked cell stops on a free cell beside it instead of getting stuck
            var blocked = world.Spawn(new UnitType { Sid = "walker2", MaxHp = 1, Speed = 1.2f }, 0, -3, 0);
            world.Order(blocked, 0, 0);
            world.Run(15 * World.TicksPerSecond);
            Assert.True(blocked.Idle);
            Assert.False(grid.Blocked(blocked.X, blocked.Z));
        }

        [Fact]
        public void ABuildingBlocksItsFootprintThroughItsDeathTimerEvenBesideATree()
        {
            var grid = new PathGrid(60, 60, new bool[3600]);
            var world = new World(1, grid);
            var tree = world.AddResource(PlayerState.Wood, 0, 0, 100);
            var house = world.Spawn(MaskedHouse(), 0, 0, 0);
            Assert.True(grid.Blocked(0, 0));
            Assert.True(grid.Blocked(0.75f, 0.75f));   // footprint cell away from the tree
            Assert.Equal(PathGrid.CollisionTagBuilding, grid.CollisionTagAt(0.75f, 0.75f));
            world.Kill(house);
            world.Kill(house);                         // a second kill must not release the footprint twice
            Assert.True(house.Dead);
            // the dead building still exists and keeps its footprint stamped through the 30 s + 30 s death stages
            Assert.True(grid.Blocked(0.75f, 0.75f));
            Assert.Equal(PathGrid.CollisionTagBuilding, grid.CollisionTagAt(0.75f, 0.75f));
            world.Run(60 * World.TicksPerSecond - 1);
            Assert.True(grid.Blocked(0.75f, 0.75f));
            world.Run(1);
            Assert.False(grid.Blocked(0.75f, 0.75f));  // OnDestroy equivalent after the timers
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(0.75f, 0.75f));
            Assert.True(grid.Blocked(0, 0));           // the tree still blocks its own cell locally
            Assert.Equal(PathGrid.CollisionTagLand, grid.CollisionTagAt(0, 0));   // ... but writes no collision tag
            world.ClearWood(new UnitType { Mask = new[] { "1" } }, 0, 0);
            Assert.True(tree.Gone);
            Assert.False(grid.Blocked(0, 0));

            // two overlapping footprints share their cells by refcount and both hold until their timers expire
            var g2 = new PathGrid(60, 60, new bool[3600]);
            var w2 = new World(1, g2);
            var a = w2.Spawn(MaskedHouse(), 0, 0, 0);
            var b = w2.Spawn(MaskedHouse(), 0, 0, 0);
            w2.Kill(a);
            Assert.True(g2.Blocked(0, 0));
            w2.Kill(b);
            w2.Run(60 * World.TicksPerSecond - 1);
            Assert.True(g2.Blocked(0, 0));
            w2.Run(1);
            Assert.False(g2.Blocked(0, 0));
        }

        [Fact]
        public void DeadBuildingFootprintStillBlocksPathingUntilTheDeathTimerExpires()
        {
            var grid = new PathGrid(20, 20, new bool[400]);
            var world = new World(1, grid);
            var house = world.Spawn(MaskedHouse(), 0, 0, 0);
            world.Kill(house);
            int from = grid.CellOf(-1.25f, 0.25f), goal = grid.CellOf(1.25f, 0.25f);
            var around = grid.Field(goal, from)[from];
            Assert.True(around > 5 * 5, $"expected a detour, cost {around}");   // 5 straight cells would cost 25
            world.Run(60 * World.TicksPerSecond);
            Assert.Equal(25, grid.Field(goal, from)[from]);   // after expiry the cached field was dropped and the straight line is open
        }

        [Fact]
        public void BuildingDeathFootprintLifetimeUsesConstructionAndMineRules()
        {
            var grid = new PathGrid(60, 60, new bool[3600]);
            var world = new World(1, grid);

            // destroyed while under construction: 30 s (skips _death1, no mine doubling)
            var site = world.Found(MaskedHouse(), 0, 10, 0)!;
            Assert.False(site.Built);
            Assert.True(grid.Blocked(10, 0));
            world.Kill(site);
            world.Run(30 * World.TicksPerSecond - 1);
            Assert.True(grid.Blocked(10, 0));
            world.Run(1);
            Assert.False(grid.Blocked(10, 0));

            // finished mine: 60 s + 60 s
            var mineType = MaskedHouse();
            mineType.Sid = "eurgol";
            mineType.Usage = 7;   // gc_obj_usage_mine
            var mine = world.Spawn(mineType, 0, -10, 0);
            world.Kill(mine);
            world.Run(120 * World.TicksPerSecond - 1);
            Assert.True(grid.Blocked(-10, 0));
            world.Run(1);
            Assert.False(grid.Blocked(-10, 0));

            // under-construction mine still uses the raw 30 s DeathStage2 delay
            var mineSiteType = MaskedHouse();
            mineSiteType.Usage = 7;
            var mineSite = world.Found(mineSiteType, 0, 0, 10)!;
            world.Kill(mineSite);
            world.Run(30 * World.TicksPerSecond - 1);
            Assert.True(grid.Blocked(0, 10));
            world.Run(1);
            Assert.False(grid.Blocked(0, 10));
        }

        [Fact]
        public void TreeCellBlocksMovementAndChoppingRemovesTheBlock()
        {
            var grid = new PathGrid(40, 40, new bool[1600]);
            var world = new World(1, grid);
            var tree = world.AddResource(PlayerState.Wood, 2, 0, 1);
            Assert.True(grid.Blocked(2, 0));
            var peasant = world.Spawn(Peasant(), 0, 0, 0);
            world.Gather(peasant, tree);
            for (var t = 0; t < 10 * World.TicksPerSecond && !tree.Gone; t++)
            {
                world.Step();
                Assert.False(grid.Blocked(peasant.X, peasant.Z));
            }
            Assert.True(tree.Gone);
            Assert.False(grid.Blocked(2, 0));
        }

        [Fact]
        public void PeasantGathersABlockedTreeAndDropsOffAtABlockedStorehouse()
        {
            var grid = new PathGrid(60, 60, new bool[3600]);
            var world = new World(1, grid);
            var storeType = new UnitType
            {
                Sid = "eursto", MaxHp = 10000, IsBuilding = true, Material = 2, NoHungry = true,
                ResourceBase = new[] { false, false, true }, Mask = new[] { "111", "111", "111" },
            };
            var store = world.Spawn(storeType, 0, -5, 0);
            var tree = world.AddResource(PlayerState.Wood, 4, 0, 100);
            Assert.True(grid.Blocked(-5, 0));
            Assert.True(grid.Blocked(4, 0));
            var peasant = world.Spawn(Peasant(), 0, -3, 0);
            world.Gather(peasant, tree);
            for (var t = 0; t < 60 * World.TicksPerSecond && world.Player(0).Res[PlayerState.Wood] == 0; t++)
            {
                world.Step();
                Assert.False(grid.Blocked(peasant.X, peasant.Z));
            }
            Assert.Equal(28, world.Player(0).Res[PlayerState.Wood]);
            Assert.True(tree.Hp < 100);
            Assert.True(grid.Blocked(store.X, store.Z));
        }

        [Fact]
        public void PeasantBuildsAndRepairsABlockedBuildingFromAdjacentCells()
        {
            var grid = new PathGrid(60, 60, new bool[3600]);
            var world = new World(1, grid);
            var house = MaskedHouse();
            house.BuilderPoints = BuilderOutline.FromMask(house.Mask);   // real buildings build from outline points, some inside the footprint
            var site = world.Found(house, 0, 0, 0)!;
            Assert.True(grid.Blocked(0, 0));
            var peasant = world.Spawn(Peasant(), 0, 3, 0);
            world.Build(peasant, site);
            for (var t = 0; t < 20 * World.TicksPerSecond && !site.Built; t++)
            {
                world.Step();
                Assert.False(grid.Blocked(peasant.X, peasant.Z));
            }
            Assert.True(site.Built);

            var attacker = world.Spawn(new UnitType
            {
                Sid = "burglar", MaxHp = 100, Material = 1, CanKill = new[] { false, true, true }, SearchRadius = 5,
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindPike, Damage = 100, RangeMax = 5, Pause = 100, CycleTime = 100 } },
            }, 1, 3.5f, 0);
            world.Attack(attacker, site);
            for (var t = 0; t < 2 * World.TicksPerSecond && site.Hp >= site.Type.MaxHp; t++) world.Step();
            world.Kill(attacker);
            Assert.True(site.Hp < site.Type.MaxHp);
            world.Repair(peasant, site);
            for (var t = 0; t < 30 * World.TicksPerSecond && site.Hp < site.Type.MaxHp; t++)
            {
                world.Step();
                Assert.False(grid.Blocked(peasant.X, peasant.Z));
            }
            Assert.Equal(site.Type.MaxHp, site.Hp);
        }

        [Fact]
        public void TrainedUnitSpawnsOnAFreeCellWhenTheExitIsInsideTheFootprint()
        {
            var grid = new PathGrid(60, 60, new bool[3600]);
            var world = new World(1, grid);
            var barracks = world.Spawn(new UnitType
            {
                Sid = "barracks", MaxHp = 1000, IsBuilding = true, Material = 2, NoHungry = true,
                Mask = new[] { "1", "1", "1", "1", "1", "1", "1" },
            }, 0, 0, 0);
            Assert.True(grid.Blocked(0, 1.5f));
            world.Player(0).Farm = 10;
            Assert.True(world.Train(barracks, new UnitType { Sid = "soldier", MaxHp = 10, Speed = 1.2f, BuildTime = 0.1f }));
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(2, world.Units.Count);
            var unit = world.Units[1];
            Assert.False(grid.Blocked(unit.X, unit.Z));
            Assert.True(System.Math.Abs(unit.X) < 4 && System.Math.Abs(unit.Z) < 4);
        }
    }
}
