using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hussars.Formats;

namespace Hussars.Sim
{
    /// <summary>
    /// A formation from <c>data/game/var/formations.cfg</c> (<c>_init_InitializeFormations</c>): its bonuses and its mask,
    /// rows of characters where <c>*</c> is a soldier's slot and <c>O</c> one for the officer or the drummer.
    /// </summary>
    public sealed class Formation
    {
        public string Sid { get; set; } = "";
        public int BonusDamage { get; set; }
        public int BonusShield { get; set; }
        public int BonusDamageHold { get; set; }
        public int BonusShieldHold { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool[,] Mask { get; set; } = new bool[0, 0];
        public bool[,] OfficerMask { get; set; } = new bool[0, 0];

        public static Formation FromRows(string sid, IReadOnlyList<string> rows, int damage = 0, int shield = 0, int damageHold = 0, int shieldHold = 0)
        {
            var width = 0;
            foreach (var r in rows) width = Math.Max(width, r.Length);
            var f = new Formation
            {
                Sid = sid, BonusDamage = damage, BonusShield = shield, BonusDamageHold = damageHold, BonusShieldHold = shieldHold,
                Width = width, Height = rows.Count, Mask = new bool[rows.Count, width], OfficerMask = new bool[rows.Count, width],
            };
            for (var i = 0; i < rows.Count; i++)
                for (var j = 0; j < rows[i].Length; j++)
                {
                    f.Mask[i, j] = rows[i][j] == '*';
                    f.OfficerMask[i, j] = rows[i][j] == 'O';
                }
            return f;
        }

        /// <param name="root">The game root (the folder containing <c>data</c>).</param>
        public static Dictionary<string, Formation> Load(string root, List<string>? problems = null)
        {
            var result = new Dictionary<string, Formation>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in new StructText(root, problems).Sections(@".\data\game\var\formations.cfg"))
            {
                if (s.Name != "formations") continue;
                for (var i = 0; s.Get($"[{i}].id") is string id; i++)
                {
                    var rows = new List<string>();
                    for (var k = 0; s.Get($"[{i}].mask[{k}]") is string row; k++) rows.Add(row);
                    int Int(string key) => int.TryParse(s.Get($"[{i}].{key}"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
                    result[id] = FromRows(id, rows, Int("bonusdamage"), Int("bonusshield"), Int("bonusdamagehold"), Int("bonusshieldhold"));
                }
            }
            return result;
        }
    }

    /// <summary>A squad (TSquad): an officer, a drummer and soldiers holding the slots of a formation.</summary>
    public sealed class Squad
    {
        internal Squad(int player, Formation formation) { Player = player; Formation = formation; }
        public int Player { get; }
        public Formation Formation { get; internal set; }
        public Unit? Officer { get; internal set; }
        public Unit? Drummer { get; internal set; }
        /// <summary>Soldiers the squad was formed with, without officer and drummer (fBaseCount).</summary>
        public int BaseCount { get; internal set; }
        public Unit?[,] Grid { get; internal set; } = new Unit?[0, 0];
        public List<Unit> Members { get; } = new List<Unit>();
        /// <summary>The stand-ground order (fStandGround). Only a standing squad builds up to hold mode.</summary>
        public bool StandGround { get; set; }
        /// <summary>After 37.5 s standing its ground the squad takes the formation's hold bonuses (fHoldMode).</summary>
        public bool HoldMode { get; internal set; }
        internal float HoldProgress;
        public float X { get; internal set; }
        public float Z { get; internal set; }
        /// <summary>Facing in radians, as <see cref="Unit.Facing"/>.</summary>
        public float Facing { get; internal set; }

        public int AddDamage => HoldMode ? Formation.BonusDamageHold : Formation.BonusDamage;
        public int AddShield => HoldMode ? Formation.BonusShieldHold : Formation.BonusShield;
    }

    public sealed partial class World
    {
        private const float HoldModeTime = 150 * 8 * Dt;   // gc_squad_holdmode_time: 37.5 s
        private readonly List<Squad> _squads = new List<Squad>();

        public IReadOnlyList<Squad> Squads => _squads;

        /// <summary>
        /// <c>_player_CreateSquad</c> + <c>_player_SetSquadFormation</c>: slots are filled from the last mask row up, left to
        /// right, skipping the officer and drummer, who take the <c>O</c> cells. The squad stands at its members' centre,
        /// facing <paramref name="facing"/>, and its members walk to their slots.
        /// </summary>
        public Squad FormSquad(Formation formation, Unit? officer, Unit? drummer, IReadOnlyList<Unit> soldiers, float facing)
        {
            var player = officer?.Player ?? soldiers[0].Player;
            var sq = new Squad(player, formation) { Facing = facing, Officer = officer, Drummer = drummer, BaseCount = soldiers.Count };
            if (officer != null) sq.Members.Add(officer);
            if (drummer != null) sq.Members.Add(drummer);
            sq.Members.AddRange(soldiers);
            Fill(sq, soldiers);
            float cx = 0, cz = 0;
            foreach (var u in sq.Members) { cx += u.X; cz += u.Z; u.Squad = sq; }
            _squads.Add(sq);
            MoveSquad(sq, cx / sq.Members.Count, cz / sq.Members.Count, facing);
            return sq;
        }

        /// <summary><c>_player_SetSquadFormation</c> on a standing squad: the same members refill the new mask and walk to their slots where it stands.</summary>
        public void SetSquadFormation(Squad sq, Formation formation)
        {
            sq.Formation = formation;
            Fill(sq, sq.Members.Where(u => !u.Dead && u != sq.Officer && u != sq.Drummer).ToList());
            MoveSquad(sq, sq.X, sq.Z, sq.Facing);
        }

        private static void Fill(Squad sq, IReadOnlyList<Unit> soldiers)
        {
            var formation = sq.Formation;
            sq.Grid = new Unit?[formation.Height, formation.Width];
            int ind = 0;
            bool needOfficer = sq.Officer != null && !sq.Officer.Dead, needDrummer = sq.Drummer != null && !sq.Drummer.Dead;
            for (var i = formation.Height - 1; i >= 0; i--)
                for (var j = 0; j < formation.Width; j++)
                {
                    if (ind >= soldiers.Count && !needOfficer && !needDrummer) return;
                    if (ind < soldiers.Count && formation.Mask[i, j]) sq.Grid[i, j] = soldiers[ind++];
                    if (formation.OfficerMask[i, j])
                    {
                        if (needOfficer) { sq.Grid[i, j] = sq.Officer; needOfficer = false; }
                        else if (needDrummer) { sq.Grid[i, j] = sq.Drummer; needDrummer = false; }
                    }
                }
            // shortcut: soldiers beyond the formation's slots stay in the squad without a slot; the script never makes such a squad
        }

        /// <summary>Every member walks to its slot around (x, z) with the squad facing <paramref name="facing"/>; ends hold mode (WriteMove).</summary>
        public void MoveSquad(Squad sq, float x, float z, float facing, bool attack = false)
        {
            sq.X = x; sq.Z = z; sq.Facing = facing;
            sq.HoldMode = false; sq.HoldProgress = 0;
            for (var i = 0; i < sq.Formation.Height; i++)
                for (var j = 0; j < sq.Formation.Width; j++)
                {
                    var u = sq.Grid[i, j];
                    if (u == null || u.Dead) continue;
                    var (sx, sz) = SlotPosition(sq, i, j);
                    Order(u, sx, sz, attack);
                }
        }

        /// <summary>
        /// A mask cell is 4 × 0.8 × the largest member radius wide (<c>_group_Initialize</c>: 0.6 tiles for infantry).
        /// </summary>
        public static (float X, float Z) SlotPosition(Squad sq, int row, int col)
        {
            // shortcut: row 0 of the mask is taken as the front rank; the engine's group grid (GroupGameObjectsGrid*) isn't public, check in P6
            var radius = 0f;
            foreach (var u in sq.Members) radius = Math.Max(radius, u.Type.Radius);
            var cell = radius * 0.8f * 4;
            float right = (col - (sq.Formation.Width - 1) / 2f) * cell, back = (row - (sq.Formation.Height - 1) / 2f) * cell;
            float fx = (float)Math.Cos(sq.Facing), fz = (float)Math.Sin(sq.Facing);
            // forward (fx, fz), right of it (fz, -fx)
            return (sq.X + right * fz - back * fx, sq.Z - right * fx - back * fz);
        }

        /// <summary>progress.inc: a standing squad with hold bonuses goes into hold mode after <see cref="HoldModeTime"/>.</summary>
        private void StepSquads()
        {
            foreach (var sq in _squads)
            {
                if (!sq.StandGround || sq.HoldMode) continue;
                var f = sq.Formation;
                if (!((f.BonusDamageHold > 0 || f.BonusShieldHold > 0) && (f.BonusDamageHold != f.BonusDamage || f.BonusShieldHold != f.BonusShield))) continue;
                var moving = false;   // fMoveCount
                foreach (var u in sq.Members) if (!u.Dead && (u.Walking || u.HasGoal)) { moving = true; break; }
                if (moving) continue;
                sq.HoldProgress += Dt / HoldModeTime;
                if (sq.HoldProgress < 1 - 1e-5f) continue;
                sq.HoldProgress = 0;
                sq.HoldMode = true;
            }
        }

        private void LeaveSquad(Unit u)
        {
            var sq = u.Squad;
            if (sq == null) return;
            u.Squad = null;
            sq.Members.Remove(u);
            for (var i = 0; i < sq.Formation.Height; i++)
                for (var j = 0; j < sq.Formation.Width; j++)
                    if (sq.Grid[i, j] == u) sq.Grid[i, j] = null;
            // CheckSquadsDisband (progress.inc 5-35): below gc_player_SquadDismissPercent = 25 % of the soldiers it was formed with, the squad breaks up.
            // shortcut: no regrouping (_squad_RebuildGrid closes gaps); checked when a member leaves rather than on the script's timer
            if (sq.Members.Count == 0 || sq.Members.Count(m => m != sq.Officer && m != sq.Drummer) < sq.BaseCount * 0.25f) DisbandSquad(sq);
        }

        /// <summary><c>_misc_DisbandSquad</c>: the members stay where they are as single units.</summary>
        public void DisbandSquad(Squad sq)
        {
            foreach (var m in sq.Members) m.Squad = null;
            sq.Members.Clear();
            sq.Grid = new Unit?[sq.Formation.Height, sq.Formation.Width];
            _squads.Remove(sq);
        }

        /// <summary><c>_player_FillSquad</c>: these units join the squad and every soldier takes a slot of its formation again.</summary>
        public void FillSquad(Squad sq, IEnumerable<Unit> soldiers)
        {
            foreach (var u in soldiers)
                if (u.Squad == null && !u.Dead) { u.Squad = sq; sq.Members.Add(u); }
            SetSquadFormation(sq, sq.Formation);
        }
    }
}
