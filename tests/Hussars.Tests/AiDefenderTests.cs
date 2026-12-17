using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class AiDefenderTests
    {
        private static UnitType Unit(string sid, int usage = 0, bool healer = false) => new UnitType
        {
            Sid = sid, MaxHp = 100, Speed = 1.2f, Usage = usage,
            Weapons = healer ? new[] { new WeaponType { Kind = UnitType.KindHeal, RangeMax = 5 } } : Array.Empty<WeaponType>(),
        };

        private static UnitType Infantry(string sid = "pikeman", int usage = 20) => new UnitType
        {
            Sid = sid, MaxHp = 90, Speed = 1.2f, Usage = usage,
            Weapons = new[] { new WeaponType { Kind = UnitType.KindPike, Damage = 8, RangeMax = 1.875f, CycleTime = 0.5f } },
        };

        private static UnitType Building(string sid, bool capture = true) => new UnitType
        {
            Sid = sid, MaxHp = 5000, IsBuilding = true, Material = 2, NoHungry = true, Usage = 2, BCapture = capture,
        };

        private static AiNation Nation(params (UnitType Type, int Role)[] roles)
        {
            var bySid = roles.ToDictionary(r => r.Type.Sid, r => r.Type);
            return AiNation.FromScript(new Dictionary<string, object?>
            {
                ["members"] = roles.Select(r => (object?)r.Type.Sid).ToList(),
                ["membersairole"] = roles.Select(r => (object?)r.Role).ToList(),
            }, sid => bySid.TryGetValue(sid, out var t) ? t : null);
        }

        private static WarAi MakeWar(World world, AiNation nation, int seed = 0, int player = 0) =>
            new WarAi(world, player, (0, 0), nation, null, seed);

        [Fact]
        public void ClassificationRoutesLightDipFixedUsagesPriestAndSkipsOfficersAndDrummers()
        {
            var lightDip = Unit("lightdip", 20);
            var cannon = Unit("cannon", 10);
            var fastHorse = Unit("reithorse", UnitType.UsageFastHorse);
            var archer = Unit("archer", 30);
            var hardHorse = Unit("cuirassier", UnitType.UsageHardHorse);
            var shooter = Unit("shooter", 21);
            var priest = Unit("priest", 0, healer: true);
            var officer = Unit("officer", 0);
            var drummer = Unit("drummer", 0);
            var nation = Nation(
                (lightDip, AiRole.LightDip), (cannon, AiRole.None), (fastHorse, AiRole.None), (archer, AiRole.None),
                (hardHorse, AiRole.None), (shooter, AiRole.None), (priest, AiRole.None),
                (officer, AiRole.Officer17), (drummer, AiRole.Drummer17));
            var world = new World(1) { PeaceUntil = 1000 };   // keep the one-time aggressor raid out of the pure classification check
            var war = MakeWar(world, nation);
            foreach (var t in new[] { lightDip, cannon, fastHorse, archer, hardHorse, shooter, priest, officer, drummer })
                world.Spawn(t, 0, 10, 10);

            war.Think();
            Assert.Equal(1, war.DefenderCount);     // light_dip is always a defender
            Assert.Equal(6, war.AgressorCount);     // cannon, fast horse, archer, hard horse, shooter, priest
            Assert.Equal(0, war.FreeWarriorCount);
            Assert.Equal(0, war.GuardCount);
            Assert.Equal(0, war.ProtectedBuildingCount);
        }

        [Fact]
        public void HardHorseShooterGrenadierAndHorseShooterBecomeDefendersOnlyWhenGuardsAreWanted()
        {
            var centre = Building("engcen");
            var hardHorse = Unit("cuirassier", UnitType.UsageHardHorse);
            var shooter = Unit("shooter", 21);
            var grenadier = Unit("grenadier", 11);
            var horseShooter = Unit("horseshooter", UnitType.UsageHorseShooter);
            var nation = Nation(
                (centre, AiRole.Center), (hardHorse, AiRole.Cuirassier), (shooter, AiRole.UniqInf17),
                (grenadier, AiRole.Grenadier), (horseShooter, AiRole.UniqCav18));

            var noBuilding = new World(1);
            var noBuildingWar = MakeWar(noBuilding, nation);
            var unitsA = new[] { hardHorse, shooter, grenadier, horseShooter }
                .Select((t, i) => noBuilding.Spawn(t, 0, 2 + i, 2)).ToList();
            noBuildingWar.Think();
            Assert.Equal(0, noBuildingWar.DefenderCount);
            Assert.Equal(4, noBuildingWar.AgressorCount);

            var world = new World(1);
            var war = MakeWar(world, nation);
            var centreUnit = world.Spawn(centre, 0, 10, 10);
            war.Think();
            Assert.Equal(1, war.ProtectedBuildingCount);
            Assert.Equal(1, war.GuardsCount);   // the centre is undefended, so new guard types become defenders

            var units = new[] { hardHorse, shooter, grenadier, horseShooter }
                .Select((t, i) => world.Spawn(t, 0, 2 + i, 2)).ToList();
            war.Think();
            Assert.Equal(1, war.DefenderCount);   // centre priority 3 takes three, the fourth stays a defender
            Assert.Equal(0, war.AgressorCount);
            Assert.Equal(3, war.GuardCount);
            Assert.Equal(3, units.Count(u => u.IsGuarding && u.GuardedUnit == centreUnit));
        }

        [Fact]
        public void DefaultLandUnitSplitsDeterministicallyAcrossFreeWarriorsDefendersAndAggressors()
        {
            var pike = Infantry();
            var nation = Nation((pike, AiRole.Infantry17));

            static (int Free, int Def, int Agr, int Raid) Run(UnitType type, AiNation n)
            {
                var world = new World(1);
                var war = new WarAi(world, 0, (0, 0), n, null, 700);
                for (var i = 0; i < 6; i++) world.Spawn(type, 0, i, 0);
                war.Think();
                return (war.FreeWarriorCount, war.DefenderCount, war.AgressorCount, war.ArmyCount);
            }

            var first = Run(pike, nation);
            Assert.Equal(first, Run(pike, nation));   // determinism from the seed
            Assert.Equal(6, first.Free + first.Def + first.Agr);
            Assert.True(first.Free <= 20);
            Assert.True(first.Free > 0 && first.Def > 0 && first.Agr > 0);   // all three buckets are reachable
            Assert.Equal(0, first.Raid);
        }

        [Fact]
        public void ProtectedBuildingPrioritiesFollowTheOriginalTable()
        {
            var lightDip = Unit("lightdip", 20);
            var cases = new (string Sid, int Role, int Priority)[]
            {
                ("engcen", AiRole.Center, 3),
                ("engsmi", AiRole.Smith, 3),
                ("eurmil", AiRole.Mill, 2),
                ("eursto", AiRole.Store, 2),
                ("eurmar", AiRole.Market, 2),
                ("eurgol", AiRole.MineGold, 2),
                ("euriro", AiRole.MineIron, 2),
                ("eurcoa", AiRole.MineCoal, 2),
                ("engaca", AiRole.Academy, 1),
                ("engart", AiRole.ArtDepot, 1),
                ("enghou", AiRole.House, 1),
                ("unkbld", AiRole.None, 1),
            };
            foreach (var c in cases)
            {
                var building = Building(c.Sid);
                var nation = Nation((building, c.Role), (lightDip, AiRole.LightDip));
                var world = new World(1);
                var war = MakeWar(world, nation);
                var b = world.Spawn(building, 0, 10, 10);
                var defenders = Enumerable.Range(0, 3).Select(i => world.Spawn(lightDip, 0, i, 0)).ToList();
                war.Think();
                Assert.Equal(1, war.ProtectedBuildingCount);
                Assert.Equal(Math.Min(c.Priority, 3), war.GuardCount);
                Assert.Equal(Math.Min(c.Priority, 3), defenders.Count(u => u.IsGuarding && u.GuardedUnit == b));
            }

            // non-capturable buildings never enter the protected list
            var plain = Building("engcen", capture: false);
            var plainNation = Nation((plain, AiRole.Center), (lightDip, AiRole.LightDip));
            var plainWorld = new World(1);
            var plainWar = MakeWar(plainWorld, plainNation);
            plainWorld.Spawn(plain, 0, 10, 10);
            for (var i = 0; i < 3; i++) plainWorld.Spawn(lightDip, 0, i, 0);
            plainWar.Think();
            Assert.Equal(0, plainWar.ProtectedBuildingCount);
            Assert.Equal(0, plainWar.GuardCount);
            Assert.Equal(3, plainWar.DefenderCount);
        }

        [Fact]
        public void GuardAssignmentPrefersHighestPriorityScoreAndTracksPartialDefence()
        {
            var centre = Building("engcen");
            var mill = Building("eurmil");
            var house = Building("enghou");
            var lightDip = Unit("lightdip", 20);
            var nation = Nation((centre, AiRole.Center), (mill, AiRole.Mill), (house, AiRole.House), (lightDip, AiRole.LightDip));
            var world = new World(1);
            var war = MakeWar(world, nation);
            var centreUnit = world.Spawn(centre, 0, 10, 10);
            var millUnit = world.Spawn(mill, 0, 12, 10);
            var houseUnit = world.Spawn(house, 0, 14, 10);
            var defenders = new List<Unit>();
            Unit AddDefender()
            {
                var u = world.Spawn(lightDip, 0, defenders.Count, 0);
                defenders.Add(u);
                return u;
            }

            AddDefender();
            war.Think();
            Assert.Equal(1, war.GuardCount);
            Assert.Equal(1, defenders.Count(u => u.GuardedUnit == centreUnit));
            Assert.Equal(3, war.GuardsCount);   // counted before this pass's assignment: all three were undefended

            AddDefender();
            war.Think();   // centre: priority 3, 1 defender -> score 2*3-1=5 beats mill's 2*2=4
            Assert.Equal(2, war.GuardCount);
            Assert.Equal(2, defenders.Count(u => u.GuardedUnit == centreUnit));

            AddDefender();
            war.Think();   // centre: 4 == mill 4, tie goes to the first building in the protected list
            Assert.Equal(3, war.GuardCount);
            Assert.Equal(3, defenders.Count(u => u.GuardedUnit == centreUnit));

            AddDefender();
            war.Think();   // centre full: score 0; mill undefended score 4 (house 2)
            Assert.Equal(4, war.GuardCount);
            Assert.Equal(3, defenders.Count(u => u.GuardedUnit == centreUnit));
            Assert.Equal(1, defenders.Count(u => u.GuardedUnit == millUnit));
            Assert.Equal(0, war.DefenderCount);
            Assert.Equal(0, defenders.Count(u => u.GuardedUnit == houseUnit));
            Assert.Equal(2, war.GuardsCount);   // mill and house were undefended before this pass assigned the mill

            war.Think();   // all four defenders are guards already: no more of the initial pool, tank stays stable
            Assert.Equal(4, war.GuardCount);
            Assert.Equal(0, war.DefenderCount);
        }

        private static int SeedWithSixFreeWarriors(UnitType pike)
        {
            var nation = Nation((pike, AiRole.Infantry17));
            for (var seed = 0; seed < 10000; seed++)
            {
                var world = new World(1);
                var war = new WarAi(world, 0, (0, 0), nation, null, seed);
                for (var i = 0; i < 6; i++) world.Spawn(pike, 0, i, 0);
                war.Think();
                if (war.FreeWarriorCount == 6 && war.DefenderCount == 0 && war.AgressorCount == 0) return seed;
            }
            throw new InvalidOperationException("no seed with six free warriors found");
        }

        [Fact]
        public void FreeWarriorFallbackGuardsOnlyWhenMoreThanFiveExist()
        {
            var pike = Infantry();
            var centre = Building("engcen");
            var nation = Nation((pike, AiRole.Infantry17), (centre, AiRole.Center));
            var seed = SeedWithSixFreeWarriors(pike);

            var probeWorld = new World(1);
            var probe = new WarAi(probeWorld, 0, (0, 0), nation, null, seed);
            for (var i = 0; i < 6; i++) probeWorld.Spawn(pike, 0, i, 0);
            probe.Think();
            Assert.Equal(6, probe.FreeWarriorCount);
            Assert.Equal(0, probe.DefenderCount);
            Assert.Equal(0, probe.GuardCount);

            var world = new World(1);
            var war = new WarAi(world, 0, (0, 0), nation, null, seed);
            var centreUnit = world.Spawn(centre, 0, 10, 10);
            var units = Enumerable.Range(0, 6).Select(i => world.Spawn(pike, 0, i, 0)).ToList();
            war.Think();
            Assert.Equal(0, war.DefenderCount);
            Assert.Equal(3, war.GuardCount);      // centre priority 3, taken from the free-warrior fallback
            Assert.Equal(3, war.FreeWarriorCount);
            Assert.Equal(3, units.Count(u => u.IsGuarding && u.GuardedUnit == centreUnit));

            // five free warriors are not enough for the fallback
            var fiveWorld = new World(1);
            var fiveWar = new WarAi(fiveWorld, 0, (0, 0), nation, null, seed);
            var fiveCentre = fiveWorld.Spawn(centre, 0, 10, 10);
            for (var i = 0; i < 5; i++) fiveWorld.Spawn(pike, 0, i, 0);
            fiveWar.Think();
            Assert.Equal(0, fiveWar.GuardCount);
            Assert.Equal(5, fiveWar.FreeWarriorCount);
            Assert.Equal(0, fiveWorld.Units.Count(u => u.IsGuarding && u.GuardedUnit == fiveCentre));
        }

        [Fact]
        public void DeadGuardsAreRemovedAndReplacedAndDeadBuildingsReleaseThemBackToDefenders()
        {
            var centre = Building("engcen");
            var lightDip = Unit("lightdip", 20);
            var nation = Nation((centre, AiRole.Center), (lightDip, AiRole.LightDip));
            var world = new World(1);
            var war = MakeWar(world, nation);
            var centreUnit = world.Spawn(centre, 0, 10, 10);
            var first = world.Spawn(lightDip, 0, 0, 0);
            war.Think();
            Assert.True(first.IsGuarding);
            Assert.Same(centreUnit, first.GuardedUnit);
            Assert.Equal(1, war.GuardCount);
            Assert.Equal(0, war.DefenderCount);

            world.Kill(first);
            war.Think();
            Assert.Equal(0, war.GuardCount);
            Assert.Equal(0, war.DefenderCount);
            Assert.Equal(1, war.ProtectedBuildingCount);
            Assert.Equal(1, war.GuardsCount);

            var replacement = world.Spawn(lightDip, 0, 1, 0);
            war.Think();
            Assert.Equal(1, war.GuardCount);
            Assert.True(replacement.IsGuarding);
            Assert.Same(centreUnit, replacement.GuardedUnit);
            Assert.Equal(1, war.GuardsCount);   // the pass saw the centre undefended before assigning the replacement
            war.Think();
            Assert.Equal(0, war.GuardsCount);

            world.Kill(centreUnit);
            war.Think();
            Assert.Equal(0, war.ProtectedBuildingCount);
            Assert.Equal(0, war.GuardCount);
            Assert.Equal(1, war.DefenderCount);   // the guard returns to the defender pool

            // a new protected building takes that released defender
            var centre2 = world.Spawn(centre, 0, 20, 20);
            war.Think();
            Assert.Equal(1, war.ProtectedBuildingCount);
            Assert.Equal(1, war.GuardCount);
            Assert.True(replacement.IsGuarding);
            Assert.Same(centre2, replacement.GuardedUnit);
        }

        [Fact]
        public void ArmiesStillFormAndAttackWhileReservesArePromotedNearTheCentre()
        {
            var pike = Infantry();
            var nation = Nation((pike, AiRole.Infantry17));
            var world = new World(1);
            var war = MakeWar(world, nation);
            var enemy = world.Spawn(Infantry("enemy"), 1, 10, 0);
            var pikes = Enumerable.Range(0, 36).Select(i => world.Spawn(pike, 0, i % 6 * 0.2f, i / 6 * 0.2f)).ToList();

            war.Think();
            Assert.Equal(1, war.ArmyCount);
            Assert.Equal(0, war.FreeWarriorCount);
            Assert.Equal(0, war.DefenderCount);
            Assert.All(pikes, p => Assert.Same(enemy, p.Target));
        }

        [Fact]
        public void OneTimeFiveUnitAgressorRaidLeavesLeftoversAndFiresOnce()
        {
            var horse = Unit("reithorse", UnitType.UsageFastHorse);
            var nation = Nation((horse, AiRole.Reitar));
            var world = new World(1);
            var war = MakeWar(world, nation);
            var enemy = world.Spawn(Infantry("enemy"), 1, 5, 0);
            var first = Enumerable.Range(0, 4).Select(i => world.Spawn(horse, 0, i, 0)).ToList();

            war.Think();
            Assert.Equal(0, war.ArmyCount);       // 4 is below armyMinCount and below gc_ai_AgressorsCount
            Assert.Equal(4, war.AgressorCount);
            Assert.False(war.AgressorRaidSent);

            var fifth = world.Spawn(horse, 0, 4, 0);
            war.Think();
            Assert.True(war.AgressorRaidSent);
            Assert.Equal(1, war.ArmyCount);
            Assert.Equal(0, war.AgressorCount);
            Assert.All(first.Append(fifth), u => Assert.Same(enemy, u.Target));

            var extra = Enumerable.Range(0, 5).Select(i => world.Spawn(horse, 0, i, 2)).ToList();
            war.Think();
            Assert.Equal(1, war.ArmyCount);       // agressorsSent == 1: no second raid
            Assert.Equal(5, war.AgressorCount);
            Assert.All(extra, u => Assert.NotSame(enemy, u.Target));
        }
    }
}
