using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class EconomyAiTests
    {
        private static UnitType PeasantType() => new UnitType
        {
            Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant,
            WorkTime = new[] { 0, 22 / 32f, 18 / 32f, 18 / 32f, 0, 0, 0 }, ConstructTime = 13 / 32f,
        };

        private static UnitType BuildingType(int builderPoints) => new UnitType
        {
            Sid = "enghou", MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, Usage = 17,
            BuilderPoints = Enumerable.Range(0, builderPoints)
                .Select(i => { var a = i * 2 * Math.PI / builderPoints; return ((float)(2 * Math.Cos(a)), (float)(2 * Math.Sin(a))); }).ToArray(),
        };

        private static (World World, EconomyAi Ai) NewAi((float X, float Z) start)
        {
            var peasant = PeasantType();
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = new List<object?> { "peaeng" },
                ["membersairole"] = new List<object?> { AiRole.Peasant },
            }, sid => sid == "peaeng" ? peasant : null);
            var world = new World(1);
            return (world, new EconomyAi(world, 1, start, nation, Array.Empty<OreSpot>()));
        }

        private static void Damage(World world, Unit building)
        {
            var attacker = world.Spawn(new UnitType
            {
                Sid = "sapper", MaxHp = 100, Material = 1, CanKill = new[] { false, true, true }, SearchRadius = 3,
                Weapons = new[] { new WeaponType { Slot = 0, Kind = UnitType.KindPike, Damage = 100, RangeMax = 3, Pause = 100, CycleTime = 100 } },
            }, 0, building.X + 1, building.Z);
            world.Attack(attacker, building);
            world.Run(2 * World.TicksPerSecond);
            world.Kill(attacker);
            Assert.True(building.Hp < building.Type.MaxHp);
        }

        [Fact]
        public void AiRepairSendsNearbyWoodAndStoneGatherersToDamagedFinishedBuildings()
        {
            var (world, ai) = NewAi((0, 0));
            var house = world.Spawn(BuildingType(9), 1, 10, 0);   // 9 builder points -> max(5, 9/3) = 5 repairers
            var far = world.Spawn(BuildingType(9), 1, 200, 0);    // beyond max_repair_dist = 150 from the centre
            Damage(world, house);
            Damage(world, far);
            var existing = Enumerable.Range(0, 2).Select(i => world.Spawn(PeasantType(), 1, 11 + i, 1)).ToList();
            foreach (var p in existing) world.Repair(p, house);

            var tree = world.AddResource(PlayerState.Wood, 12, 2, 100);
            var stone = world.AddResource(PlayerState.Stone, 12, -2, 100);
            var food = world.AddResource(PlayerState.Food, 12, 4, 100);
            var gatherers = new List<Unit>();
            for (var i = 0; i < 3; i++) { var p = world.Spawn(PeasantType(), 1, 10 + i, 2); world.Gather(p, tree); gatherers.Add(p); }
            var stoner = world.Spawn(PeasantType(), 1, 10, -2); world.Gather(stoner, stone); gatherers.Add(stoner);
            var foodPeasant = world.Spawn(PeasantType(), 1, 10, 4); world.Gather(foodPeasant, food);

            ai.Think();

            var crew = world.Units.Where(u => u.Player == 1 && (u.BuildSite == house || u.RepairSite == house)).ToList();
            Assert.Equal(5, crew.Count);   // 2 already there + 3 added
            Assert.Equal(3, gatherers.Count(p => p.RepairSite == house));
            Assert.Single(gatherers, p => p.RepairSite == null && (p.GatheringType == PlayerState.Wood || p.GatheringType == PlayerState.Stone));   // the fourth keeps gathering
            Assert.Equal(PlayerState.Food, foodPeasant.GatheringType);   // food peasants are not taken
            Assert.DoesNotContain(world.Units, u => u.RepairSite == far || u.BuildSite == far);
        }

        [Fact]
        public void AiRepairFallsBackToGatherersNearTheCentreWhenNoneAreNearTheBuilding()
        {
            var (world, ai) = NewAi((0, 0));
            var house = world.Spawn(BuildingType(6), 1, 50, 0);   // 50 tiles from the centre: no gatherer within 25 of it
            Damage(world, house);
            var tree = world.AddResource(PlayerState.Wood, 6, 0, 100);
            var gatherer = world.Spawn(PeasantType(), 1, 5, 0);
            world.Gather(gatherer, tree);

            ai.Think();

            Assert.Same(house, gatherer.RepairSite);
        }
    }
}
