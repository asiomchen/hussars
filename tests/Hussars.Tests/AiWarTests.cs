using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiWarTests
    {
        private static int[] Price(int food = 0, int wood = 0, int stone = 0, int gold = 0, int iron = 0, int coal = 0) =>
            new[] { 0, food, wood, stone, gold, iron, coal };

        private static UnitType PeasantType() => new UnitType
        {
            Sid = "peaeng", MaxHp = 50, Speed = 1.2f, Usage = UnitType.UsagePeasant,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 20, RangeMax = 1.219f } },
        };

        private static UnitType Infantry(string sid = "pikeman") => new UnitType
        {
            Sid = sid, MaxHp = 90, Speed = 1.2f, Usage = 20,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 8, RangeMax = 1.875f, CycleTime = 0.5f } },
        };

        private static UnitType Gun(string sid = "cannon") => new UnitType
        {
            Sid = sid, MaxHp = 200, Speed = 0.5f, Usage = 10, BArtillery = true, Mmask = 34,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindBullet, Damage = 100, RangeMax = 15, Pause = 2, CycleTime = 0.5f } },
        };

        private static UnitType Building(string sid, int usage) => new UnitType
        {
            Sid = sid, MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, Usage = usage,
        };

        private static AiNation Nation(params (UnitType? Type, int Role)[] roles)
        {
            var bySid = roles.Where(r => r.Type != null).ToDictionary(r => r.Type!.Sid, r => r.Type!);
            return AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = roles.Where(r => r.Type != null).Select(r => (object?)r.Type!.Sid).ToList(),
                ["membersairole"] = roles.Select(r => (object?)r.Role).ToList(),
            }, sid => bySid.TryGetValue(sid, out var t) ? t : null);
        }

        private static AiNation InfantryNation(UnitType pike, UnitType? officer = null, UnitType? drummer = null, UnitType? officer18 = null, UnitType? drummer18 = null, UnitType? pike18 = null)
        {
            var list = new List<(UnitType?, int)> { (pike, AiRole.Infantry17) };
            if (officer != null) list.Add((officer, AiRole.Officer17));
            if (drummer != null) list.Add((drummer, AiRole.Drummer17));
            if (pike18 != null) list.Add((pike18, AiRole.Pikeman18));
            if (officer18 != null) list.Add((officer18, AiRole.Officer18));
            if (drummer18 != null) list.Add((drummer18, AiRole.Drummer18));
            return Nation(list.ToArray());
        }

        private static readonly Formation TestFormation = Formation.FromRows("KARE4", new[] { "**", "OO" }, 2, 2, 7, 7);

        private static (World World, EconomyAi Ai, Unit Barracks) OfficerEconomy(int food, int gold, int iron, int pikes17 = 40, int pikes18 = 0)
        {
            var peasant = PeasantType();
            var barracks = Building("engbar", 24);
            var academy = Building("engaca", 4);
            var pike = Infantry("pikeman"); pike.Price = Price(food: 25, gold: 3, iron: 20);
            var officer = Infantry("officer"); officer.Price = Price(food: 50, gold: 150, iron: 30);
            var drummer = Infantry("drummer"); drummer.Price = Price(food: 60, gold: 20);
            var pike18 = Infantry("pikeman18"); pike18.Price = Price(food: 30, gold: 2);
            var officer18 = Infantry("officer18"); officer18.Price = Price(food: 50, gold: 200, iron: 10);
            var drummer18 = Infantry("drummer18"); drummer18.Price = Price(food: 60, gold: 20);
            var types = new[] { peasant, barracks, academy, pike, officer, drummer, pike18, officer18, drummer18 }.ToDictionary(t => t.Sid);
            object[] builds =
            {
                new Dictionary<string, object?> { ["id"] = "pikeman", ["x"] = 0L, ["y"] = 0L },
                new Dictionary<string, object?> { ["id"] = "officer", ["x"] = 5L, ["y"] = 0L },
                new Dictionary<string, object?> { ["id"] = "drummer", ["x"] = 4L, ["y"] = 0L },
                new Dictionary<string, object?> { ["id"] = "pikeman18", ["x"] = 0L, ["y"] = 0L },
                new Dictionary<string, object?> { ["id"] = "officer18", ["x"] = 5L, ["y"] = 0L },
                new Dictionary<string, object?> { ["id"] = "drummer18", ["x"] = 4L, ["y"] = 0L },
            };
            object[] requires = { "engaca" };
            var access = new[] { "officer", "drummer", "officer18", "drummer18" }
                .Select(id => (object?)new Dictionary<string, object?> { ["id"] = id, ["req"] = requires.ToList() }).ToList();
            var nation = AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = types.Keys.Select(s => (object?)s).ToList(),
                ["membersairole"] = new List<object?>
                {
                    AiRole.Peasant, AiRole.Barracks17, AiRole.Academy, AiRole.Infantry17, AiRole.Officer17, AiRole.Drummer17,
                    AiRole.Pikeman18, AiRole.Officer18, AiRole.Drummer18,
                },
                ["fixedproduce"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["id"] = "engbar", ["build"] = builds.ToList() },
                },
                ["accesscontrol"] = access,
            }, sid => types.TryGetValue(sid, out var t) ? t : null);
            var world = new World(1);
            var pl = world.Player(1);
            pl.UpgradesDone.Add("eurmil.1");
            pl.Res[PlayerState.Food] = food;
            pl.Res[PlayerState.Gold] = gold;
            pl.Res[PlayerState.Iron] = iron;
            var bar = world.Spawn(barracks, 1, 0, 0);
            world.Spawn(academy, 1, 10, 0);
            for (var i = 0; i < pikes17; i++) world.Spawn(pike, 1, 2 + i % 10 * 0.2f, 2 + i / 10 * 0.2f);
            for (var i = 0; i < pikes18; i++) world.Spawn(pike18, 1, 2 + i % 10 * 0.2f, 6 + i / 10 * 0.2f);
            var ai = new EconomyAi(world, 1, (0, 0), nation, Array.Empty<OreSpot>());
            return (world, ai, bar);
        }

        [Fact]
        public void AiRequestsDrummerThenOfficerAnd18cFromAcademy()
        {
            var (_, ai, barracks) = OfficerEconomy(1000, 1000, 1000, pikes17: 40);
            ai.Think();
            Assert.Equal(1, barracks.Queued("drummer"));
            Assert.Equal(1, barracks.Queued("officer"));
            Assert.Equal(2, barracks.Queued("pikeman"));

            var (_, ai18, barracks18) = OfficerEconomy(1000, 1000, 1000, pikes17: 0, pikes18: 36);
            ai18.Think();
            Assert.Equal(1, barracks18.Queued("drummer18"));
            Assert.Equal(1, barracks18.Queued("officer18"));
        }

        [Fact]
        public void OfficerDemandDoesNotStarveTheInfantry()
        {
            var (_, ai, barracks) = OfficerEconomy(200, 10, 100, pikes17: 40);
            ai.Think();
            Assert.Equal(2, barracks.Queued("pikeman"));
            Assert.Equal(0, barracks.Queued("drummer"));
            Assert.Equal(0, barracks.Queued("officer"));
        }

        [Fact]
        public void ArmyRefillsAfterLossesBelowMinimumAndUpToMaximum()
        {
            var world = new World(1);
            var pike = Infantry();
            var war = new WarAi(world, 0, (0, 0), Nation((pike, AiRole.Infantry17)));
            var enemy = world.Spawn(Infantry("enemy"), 1, 10, 0);
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();

            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.All(pikes, p => Assert.Same(enemy, p.Target));

            foreach (var p in pikes.Take(20)) world.Kill(p);   // 16 left, below the 36 minimum
            var replacements = Enumerable.Range(0, 5).Select(i => world.Spawn(pike, 0, i * 0.2f, 0)).ToList();
            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.All(pikes.Skip(20).Concat(replacements), p => Assert.Same(enemy, p.Target));

            var more = Enumerable.Range(0, 270).Select(i => world.Spawn(pike, 0, 1 + i % 10 * 0.2f, 1 + i / 10 * 0.2f)).ToList();
            war.Think();
            var alive = pikes.Skip(20).Concat(replacements).Concat(more).Where(p => !p.Dead).ToList();
            Assert.Equal(1, war.ArmyCount);
            Assert.Equal(256, alive.Count(p => p.Target == enemy));   // armyMaxCount
            Assert.Equal(35, alive.Count(p => p.Target == null));
        }

        [Fact]
        public void ArtilleryWaitsForAnInfantryEscortAndRefillsIt()
        {
            var world = new World(1);
            var pike = Infantry();
            var cannon = Gun();
            var war = new WarAi(world, 0, (0, 0), Nation((pike, AiRole.Infantry17), (cannon, AiRole.Cannon)));
            var enemy = world.Spawn(Infantry("enemy"), 1, 5, 0);
            var gun = world.Spawn(cannon, 0, 0, 0);

            war.Think();
            Assert.Equal(0, war.ArmyCount);
            Assert.Null(gun.Target);

            var escorts = Enumerable.Range(0, 8).Select(i => world.Spawn(pike, 0, i * 0.2f, 1)).ToList();
            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.Same(enemy, gun.Target);
            Assert.All(escorts, p => Assert.Same(enemy, p.Target));

            foreach (var p in escorts) world.Kill(p);
            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.Null(gun.Target);   // the gun holds when its screen is gone

            var relief = Enumerable.Range(0, 8).Select(i => world.Spawn(pike, 0, i * 0.2f, 1)).ToList();
            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.Same(enemy, gun.Target);
            Assert.All(relief, p => Assert.Same(enemy, p.Target));
        }

        [Fact]
        public void ArmyTargetsFinishedCentresAndPeasantsBeforeOtherEnemies()
        {
            var world = new World(2);
            var pike = Infantry();
            var war = new WarAi(world, 0, (0, 0), Nation((pike, AiRole.Infantry17)));
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();
            var house = world.Spawn(Building("enghou", 2), 1, 2, 0);
            var soldier = world.Spawn(Infantry("enemy"), 1, 3, 0);
            var centre = world.Spawn(Building("enrcen", 3), 1, 8, 0);
            var peasant = world.Spawn(PeasantType(), 1, 6, 0);

            war.Think();
            var target = pikes[0].Target;
            Assert.True(target == centre || target == peasant);
            Assert.NotSame(house, target);
            Assert.NotSame(soldier, target);

            // no centre or peasant left: nearest of the other enemy unit/building wins
            world.Kill(centre);
            world.Kill(peasant);
            war.Think();
            Assert.Same(house, pikes[0].Target);
        }

        [Fact]
        public void ArmyTargetsFinishedCentreWhenOnlyPeasantIsFarther()
        {
            var world = new World(2);
            var pike = Infantry();
            var war = new WarAi(world, 0, (0, 0), Nation((pike, AiRole.Infantry17)));
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();
            var centre = world.Spawn(Building("enrcen", 3), 1, 5, 0);
            var peasant = world.Spawn(PeasantType(), 1, 12, 0);
            war.Think();
            Assert.Same(centre, pikes[0].Target);
        }

        [Fact]
        public void OfficerAndDrummerFormASquadThatJoinsTheArmy()
        {
            var world = new World(1);
            var pike = Infantry();
            var officer = Infantry("officer");
            var drummer = Infantry("drummer");
            var formations = new Dictionary<string, Formation>(StringComparer.OrdinalIgnoreCase) { [TestFormation.Sid] = TestFormation };
            var war = new WarAi(world, 0, (0, 0), InfantryNation(pike, officer, drummer), formations);
            var enemy = world.Spawn(Infantry("enemy"), 1, 5, 0);
            var off = world.Spawn(officer, 0, 0, 0);
            var drum = world.Spawn(drummer, 0, 1, 0);
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();

            war.Think();
            var squad = Assert.Single(world.Squads);
            Assert.Same(off, squad.Officer);
            Assert.Same(drum, squad.Drummer);
            Assert.Equal(2, squad.BaseCount);
            Assert.Equal(4, squad.Members.Count);
            Assert.Equal(1, war.ArmyCount);
            Assert.All(squad.Members, m => Assert.Same(enemy, m.Target));
            Assert.All(pikes.Where(p => p.Squad == null), p => Assert.Same(enemy, p.Target));
        }

        [Fact]
        public void WithoutAFormationTableOfficersDoNotFormSquadsAndArmiesStayPlain()
        {
            var world = new World(1);
            var pike = Infantry();
            var officer = Infantry("officer");
            var drummer = Infantry("drummer");
            var war = new WarAi(world, 0, (0, 0), InfantryNation(pike, officer, drummer));
            var enemy = world.Spawn(Infantry("enemy"), 1, 5, 0);
            var off = world.Spawn(officer, 0, 0, 0);
            var drum = world.Spawn(drummer, 0, 1, 0);
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();

            war.Think();
            Assert.Empty(world.Squads);
            Assert.Null(off.Squad);
            Assert.Null(drum.Squad);
            Assert.Equal(1, war.ArmyCount);
            Assert.All(pikes, p => Assert.Same(enemy, p.Target));
        }
    }
}
