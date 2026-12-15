using System.Linq;
using Hussars.Sim;
using Xunit;

namespace Hussars.Tests
{
    public sealed class SquadTests
    {
        // a cut-down KARE: 8 slots around two officer cells, bonuses as formations.cfg gives the KARE and LINE squads
        private static Formation Kare() => Formation.FromRows("KARE8", new[] { "***", "*O*", "*O*", "*.*" }, 2, 2, 7, 7);

        private static UnitType Soldier() => new UnitType { Sid = "pikeman", MaxHp = 1000, Speed = 1.2f, Protection = new int[10] };

        [Fact]
        public void IndividualStandGroundLimitsPursuitAndMoveCancelsIt()
        {
            var world = new World(1);
            var fighter = Soldier();
            fighter.SearchRadius = 10;
            fighter.Weapons = new[] { new WeaponType { RangeMax = 2, Damage = 1, Kind = UnitType.KindPike } };
            var unit = world.Spawn(fighter, 0, 0, 0);
            var enemy = world.Spawn(Soldier(), 1, 5, 0);
            world.SetStandGround(unit, true);
            world.Run(64);
            Assert.Equal(0, unit.X, 3);
            Assert.Null(unit.Target);
            world.SetStandGround(unit, false);
            world.Run(64);
            Assert.True(unit.X > 0);
            world.SetStandGround(unit, true);
            world.Order(unit, -5, 0);
            Assert.False(unit.StandGround);
            world.SetStandGround(unit, true);
            world.Attack(unit, enemy);
            Assert.False(unit.StandGround);
        }

        [Fact]
        public void SlotsFillFromTheLastRowAndOfficersTakeTheOCells()
        {
            var world = new World(1);
            var officer = world.Spawn(Soldier(), 0, 0, 0);
            var drummer = world.Spawn(Soldier(), 0, 0, 0);
            var men = Enumerable.Range(0, 5).Select(i => world.Spawn(Soldier(), 0, i * 0.5f, 3)).ToList();
            var sq = world.FormSquad(Kare(), officer, drummer, men, 0);
            Assert.Same(men[0], sq.Grid[3, 0]);
            Assert.Same(men[1], sq.Grid[3, 2]);
            Assert.Same(drummer, sq.Grid[1, 1]);   // the last row up: officer first, at row 2
            Assert.Same(officer, sq.Grid[2, 1]);
            Assert.Same(men[2], sq.Grid[2, 0]);
            Assert.Null(sq.Grid[0, 0]);
            Assert.All(sq.Members, u => Assert.Same(sq, u.Squad));
            world.Run(10 * World.TicksPerSecond);
            // facing +x, row 0 is the front rank; a cell is 4 * 0.8 * 0.1875 = 0.6 tiles
            var (fx, _) = World.SlotPosition(sq, 0, 1);
            var (bx, bz) = World.SlotPosition(sq, 3, 0);
            Assert.Equal(sq.X + 0.9f, fx, 3);
            Assert.Equal(sq.X - 0.9f, bx, 3);
            Assert.Equal(sq.Z + 0.6f, bz, 3);   // column 0 is on the left, +z when facing +x
            Assert.Equal(bx, men[0].X, 3);
            Assert.Equal(bz, men[0].Z, 3);
        }

        [Fact]
        public void SquadBonusesAddDamageAndShield()
        {
            var world = new World(1);
            var a = world.Spawn(Soldier(), 0, 0, 0);
            var b = world.Spawn(Soldier(), 1, 1, 0);
            var rng = new DelphiRandom(1);
            Assert.Equal(8, World.Damage(a, b, 8, UnitType.KindPike, rng));
            var sa = world.FormSquad(Kare(), null, null, new[] { a }, 0);
            Assert.Equal(10, World.Damage(a, b, 8, UnitType.KindPike, rng));
            Assert.Equal(8, World.Damage(a, b, 8, UnitType.KindFireArrow, rng));   // fire arrows get no squad damage
            world.FormSquad(Kare(), null, null, new[] { b }, 0);
            Assert.Equal(8, World.Damage(a, b, 8, UnitType.KindPike, rng));
            sa.StandGround = true;
            world.Run((int)(37.5f * World.TicksPerSecond) + 20 * World.TicksPerSecond);
            Assert.True(sa.HoldMode);
            Assert.Equal(13, World.Damage(a, b, 8, UnitType.KindPike, rng));   // 8 + 7 - 2
        }

        [Fact]
        public void HoldModeNeedsStandGroundAndEndsOnAMove()
        {
            var world = new World(1);
            var sq = world.FormSquad(Kare(), null, null, new[] { world.Spawn(Soldier(), 0, 0, 0) }, 0);
            world.Run(60 * World.TicksPerSecond);
            Assert.False(sq.HoldMode);
            sq.StandGround = true;
            world.Run((int)(37.5f * World.TicksPerSecond) - 1);
            Assert.False(sq.HoldMode);
            world.Run(1);
            Assert.True(sq.HoldMode);
            world.MoveSquad(sq, 5, 0, 0);
            Assert.False(sq.HoldMode);
        }
    }
}
