using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    public sealed class OrderTests
    {
        private static UnitType Soldier(float speed = 2f, int damage = 20, float range = 2f, float search = 8f) => new UnitType
        {
            Sid = "soldier", MaxHp = 200, Speed = speed, Radius = 0.1875f, SearchRadius = search, Protection = new int[10],
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = damage, RangeMin = 0, RangeMax = range, Pause = 0, CycleTime = 0.25f } },
        };

        private static UnitType Unarmed(float speed = 0, int maxHp = 100) => new UnitType
        {
            Sid = "dummy", MaxHp = maxHp, Speed = speed, Radius = 0.1875f, SearchRadius = 0, Protection = new int[10],
        };

        private static UnitType Gunner() => new UnitType
        {
            Sid = "gunner", MaxHp = 200, Speed = 2, Radius = 0.1875f, SearchRadius = 8, Protection = new int[10],
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 15, RangeMin = 0, RangeMax = 6, Pause = 1f, ProjectileId = 7 } },
        };

        private static World WithTestProjectile()
        {
            var world = new World(1);
            world.Projectiles = new Dictionary<int, ProjectileType>
            {
                [7] = new ProjectileType { Id = 7, Sid = "testball", Propagation = ProjectileType.Fly, Speed = 16.667f, GravityCode = 1, Radius = 2f, Damage = 30, Time = -1 },
            };
            return world;
        }

        [Fact]
        public void QueuedMovesRunInOrderAndANewOrderReplacesTheQueue()
        {
            var world = new World(1);
            var unit = world.Spawn(Soldier(), 0, 0, 0);
            world.OrderMove(unit, 3, 0, false, false);
            world.OrderMove(unit, 6, 0, false, true);
            Assert.Equal(1, unit.PendingOrders);
            world.Run(4 * World.TicksPerSecond);
            Assert.InRange(unit.X, 5.5f, 6.1f);
            Assert.Equal(0, unit.PendingOrders);
            Assert.True(unit.Idle);

            var replaced = world.Spawn(Soldier(), 0, 0, 5);
            world.OrderMove(replaced, 3, 5, false, false);
            world.OrderMove(replaced, 6, 5, false, true);
            world.OrderMove(replaced, -2, 5, false, false);
            Assert.Equal(0, replaced.PendingOrders);
            world.Run(4 * World.TicksPerSecond);
            Assert.InRange(replaced.X, -2.2f, -1.6f);
        }

        [Fact]
        public void QueuedAttackAndGatherRunAfterTheCurrentOrder()
        {
            var world = new World(1);
            var attacker = world.Spawn(Soldier(), 0, 0, 0);
            var enemy = world.Spawn(Unarmed(), 1, 1.5f, 0);
            world.OrderAttack(attacker, enemy, false);
            world.OrderMove(attacker, 10, 0, false, true);
            Assert.Equal(1, attacker.PendingOrders);
            world.Run(6 * World.TicksPerSecond);
            Assert.True(enemy.Dead);
            Assert.InRange(attacker.X, 9.5f, 10.2f);
            Assert.Equal(0, attacker.PendingOrders);

            var peasantType = new UnitType { Sid = "peasant", MaxHp = 50, Speed = 2, Radius = 0.1875f, Usage = UnitType.UsagePeasant, Protection = new int[10], WorkTime = new[] { 10f, 10f, 10f, 10f, 10f, 10f, 10f } };
            var peasant = world.Spawn(peasantType, 0, 0, 5);
            var tree = world.AddResource(PlayerState.Wood, 2, 5, 1000);
            world.OrderMove(peasant, 1, 5, false, false);
            world.OrderGather(peasant, tree, true);
            Assert.Equal(1, peasant.PendingOrders);
            world.Run(2 * World.TicksPerSecond);
            Assert.Equal(PlayerState.Wood, peasant.GatheringType);
        }

        [Fact]
        public void GuardFollowsEngagesAndStops()
        {
            var world = new World(1);
            var guarded = world.Spawn(Unarmed(speed: 2, maxHp: 500), 0, 0, 0);
            var guard = world.Spawn(Soldier(), 0, 8, 0);
            world.OrderGuard(guard, guarded, false);
            Assert.True(guard.IsGuarding);
            Assert.Same(guarded, guard.GuardedUnit);
            world.Run(3 * World.TicksPerSecond);
            Assert.True(guard.X < 3.2f, "guard X " + guard.X);
            Assert.InRange(System.Math.Abs(guard.X - guarded.X), 0.5f, 2.6f);

            var enemy = world.Spawn(Unarmed(maxHp: 80), 1, 1.5f, 0);
            world.Run(3 * World.TicksPerSecond);
            Assert.True(enemy.Dead);

            world.Stop(guard);
            Assert.False(guard.IsGuarding);
            Assert.True(guard.Idle);
            var gx = guard.X;
            world.Order(guarded, -12, 0);
            world.Run(5 * World.TicksPerSecond);
            Assert.True(guarded.X < -8);
            Assert.InRange(guard.X, gx - 0.2f, gx + 0.2f);

            world.OrderGuard(guard, guarded, false);
            world.Kill(guarded);
            world.Run(1);
            Assert.False(guard.IsGuarding);
        }

        [Fact]
        public void PatrolWalksToTheTargetAndBackAndANewOrderEndsIt()
        {
            var world = new World(1);
            var unit = world.Spawn(Soldier(), 0, 0, 0);
            world.OrderPatrol(unit, 4, 0, false);
            Assert.True(unit.IsPatrolling);
            for (var i = 0; i < 3 * World.TicksPerSecond && unit.X < 3.9f; i++) world.Step();
            Assert.InRange(unit.X, 3.7f, 4.2f);
            var minAfter = unit.X;
            for (var i = 0; i < 4 * World.TicksPerSecond; i++) { world.Step(); minAfter = System.Math.Min(minAfter, unit.X); }
            Assert.True(minAfter < 0.5f, "patrol did not return: " + minAfter);
            Assert.True(unit.IsPatrolling);

            world.Order(unit, 0, 5);
            Assert.False(unit.IsPatrolling);
            world.Run(4 * World.TicksPerSecond);
            Assert.InRange(unit.X, -0.2f, 0.2f);
            Assert.InRange(unit.Z, 4.5f, 5.3f);
        }

        [Fact]
        public void AttackGroundStopsInRangeFiresAtThePointAndEngagesOnTheWay()
        {
            var world = WithTestProjectile();
            var gunner = world.Spawn(Gunner(), 0, 0, 0);
            var bystander = world.Spawn(new UnitType { Sid = "bystander", MaxHp = 100, Mmask = 4, Protection = new int[10] }, 1, 10.3f, 0);
            world.OrderAttackGround(gunner, 10, 0, false);
            Assert.True(gunner.IsAttackGroundOrder);
            world.Run(4 * World.TicksPerSecond);
            Assert.True(bystander.Hp < 100, "ground shot did not hit the unit near the point: " + bystander.Hp);
            Assert.True(gunner.Hits > 0);
            Assert.True(gunner.X < 9, "gunner walked into the point: " + gunner.X);
            Assert.True(gunner.IsAttackGroundOrder);

            // an enemy on the way is fought first; the attack-ground order resumes afterwards
            var engaged = WithTestProjectile();
            var second = engaged.Spawn(Gunner(), 0, 0, 0);
            var enemy = engaged.Spawn(Unarmed(maxHp: 20), 1, 4, 0);
            engaged.OrderAttackGround(second, 10, 0, false);
            engaged.Run(5 * World.TicksPerSecond);
            Assert.True(enemy.Dead);
            Assert.True(second.X > 3f, "gunner did not continue after the fight: " + second.X);
        }

        [Fact]
        public void StopClearsGoalQueueAndTarget()
        {
            var world = new World(1);
            var unit = world.Spawn(Soldier(), 0, 0, 0);
            world.OrderMove(unit, 10, 0, false, false);
            world.OrderMove(unit, 20, 0, false, true);
            world.Run(World.TicksPerSecond);
            Assert.Equal(1, unit.PendingOrders);
            world.Stop(unit);
            Assert.True(unit.Idle);
            Assert.Equal(0, unit.PendingOrders);
            var x = unit.X;
            world.Run(2 * World.TicksPerSecond);
            Assert.InRange(unit.X, x - 0.1f, x + 0.1f);

            var attacker = world.Spawn(Soldier(), 0, 0, 5);
            var enemy = world.Spawn(Unarmed(), 1, 3, 5);
            world.Attack(attacker, enemy);
            Assert.Same(enemy, attacker.Target);
            world.Stop(attacker);
            Assert.Null(attacker.Target);
            Assert.True(attacker.Idle);
        }

        [SkirmishFact]
        public void QueuedOrdersAndNewModesReplayFromTheSaveLog()
        {
            var install = InstallLocator.Find(null)!;
            var options = new SkirmishOptions { Seed = 1, Difficulty = new[] { 0, (int)Hussars.AI.AiDifficulty.VeryHard } };
            var data = GameImporter.Import(install);
            var game = SkirmishSession.Create(install, data, options);
            var peasants = game.World.Units.Where(u => u.Player == game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant).ToList();
            var (sx, sz) = game.Map.Starts[game.Human];
            game.Move(new[] { peasants[0] }, sx + 6, sz);
            game.Move(new[] { peasants[0] }, sx + 12, sz, false, true);
            game.Patrol(new[] { peasants[1] }, sx, sz + 6);
            game.Move(new[] { peasants[2] }, sx + 4, sz);
            game.Guard(new[] { peasants[2], peasants[3], peasants[4] }, peasants[0]);
            game.AttackGround(new[] { peasants[5] }, sx + 8, sz + 2);
            game.Stop(new[] { peasants[6] });
            game.Advance(5);
            Assert.True(game.Log.Count >= 7);
            Assert.True(game.World.Units[peasants[1].Id].IsPatrolling);

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hussars-orders-test.hsav");
            SkirmishSave.Of(game, "orders").Write(path);
            var save = SkirmishSave.Read(path)!;
            var again = save.Restore(install, data, out var matches, game.Map);
            System.IO.File.Delete(path);
            Assert.True(matches);
            Assert.Equal(game.World.Checksum(), again.World.Checksum());
            Assert.Equal(game.Log, again.Log);
        }
    }
}
