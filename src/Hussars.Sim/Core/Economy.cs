using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>A player's stock and rate counters (TPlayer.res, farm, counter.resincome / resconsume).</summary>
    public sealed class PlayerState
    {
        public const int Food = 1, Wood = 2, Stone = 3, Gold = 4, Iron = 5, Coal = 6, Count = 7;   // gc_resource_type_*

        public int[] Res { get; } = new int[Count];
        /// <summary>Living places from built houses and centres (TPlayer.farm), and units using them.</summary>
        public int Farm { get; set; }
        public int FarmUsed { get; internal set; }
        /// <summary>Mine output per second is Income * 32 / 250; upkeep per second is Consume * 32 / 20000.</summary>
        public int[] Income { get; } = new int[Count];
        public int[] Consume { get; } = new int[Count];
        /// <summary>Everything gathered and mined (stat.restotal).</summary>
        public int[] Gathered { get; } = new int[Count];
        /// <summary>Market trade totals (stat.resbuy / stat.ressell).</summary>
        public int[] MarketBought { get; } = new int[Count];
        public int[] MarketSold { get; } = new int[Count];
        /// <summary>Running score (counter.scores) and the population/score samples taken every 5 game seconds (stat.population / stat.scores).</summary>
        public int Score { get; internal set; }
        public List<int> PopulationSamples { get; } = new List<int>();
        public List<int> ScoreSamples { get; } = new List<int>();
        /// <summary>Resources spent, by purpose (stat.resonunits, resonbuildings, resonupgrades, resonmines, resonlife).</summary>
        public int[] SpentOnUnits { get; } = new int[Count];
        public int[] SpentOnBuildings { get; } = new int[Count];
        public int[] SpentOnUpgrades { get; } = new int[Count];
        public int[] SpentOnMines { get; } = new int[Count];
        public int[] SpentOnUpkeep { get; } = new int[Count];
        /// <summary>Objects produced (stat.produced) and lost (stat.killed), by unit sid.</summary>
        public Dictionary<string, int> Produced { get; } = new Dictionary<string, int>();
        public Dictionary<string, int> Lost { get; } = new Dictionary<string, int>();
        /// <summary>Field life upgrade in percent (gPlayer.fieldlife): 100 halves what each hit takes from a field.</summary>
        public int FieldLife { get; set; }
        /// <summary>Percent of a peasant's load that reaches the stock, by resource (gPlayer.resefficiency for the player's country); upgrades raise it.</summary>
        public int[] ResEfficiency { get; } = { 100, 100, 100, 100, 100, 100, 100 };
        /// <summary>The player's country upgrades, and which are done, open to research or under way (null: no upgrades in this game).</summary>
        public UpgradeTable? Upgrades { get; internal set; }
        public HashSet<string> UpgradesDone { get; } = new HashSet<string>();
        /// <summary>Game time each completed upgrade finished (TCountryUpgrade timedone), by upgrade id; missing = no timestamp.</summary>
        public Dictionary<string, float> UpgradesDoneTime { get; } = new Dictionary<string, float>();
        public HashSet<string> UpgradesEnabled { get; } = new HashSet<string>();
        public HashSet<string> UpgradesBusy { get; } = new HashSet<string>();
        /// <summary>Units the player may train (country enabled list plus enableunit upgrades); null: everything.</summary>
        public HashSet<string>? EnabledUnits { get; internal set; }
        public bool Geology { get; internal set; }
        public bool Balloon { get; internal set; }
        internal Func<string, UnitType?>? TypeBySid;
        /// <summary>This player's changed copies of unit types, by sid (objbase after upgrades).</summary>
        internal readonly Dictionary<string, UnitType> Types = new Dictionary<string, UnitType>();
        public bool Famine { get; internal set; }
        public bool Rebellion { get; internal set; }
        /// <summary>Training speed of a computer player by difficulty (doprogressorders.inc 224-229: 0.3, 0.5, 0.75, 1, 1.25); humans stay at 1.</summary>
        public float ProductionFactor { get; set; } = 1;
        /// <summary>True for a computer player (TPlayer.bai); the capture die rolls and new-owner peasant rule use it.</summary>
        public bool IsAi { get; set; }
        /// <summary>Population cap from the lobby's Limit of population; 0 = unlimited.</summary>
        public int UnitLimit { get; set; }
        /// <summary>Internal difficulty 0..4 (gc_player_difficulty_*); capture treats below 3 (VeryHard) as easy.</summary>
        public int Difficulty { get; set; } = 4;
        internal readonly int[] IncomeRem = new int[Count], ConsumeRem = new int[Count];

        public bool CanPay(int[] cost)
        {
            for (var i = 0; i < Math.Min(cost.Length, Count); i++) if (Res[i] < cost[i]) return false;
            return true;
        }

        /// <summary>Takes the cost, never below 0 (the script clamps weapon costs the same way).</summary>
        public void Pay(int[] cost)
        {
            for (var i = 0; i < Math.Min(cost.Length, Count); i++) Res[i] = Math.Max(0, Res[i] - cost[i]);
        }
    }

    /// <summary>A tree, stone or field (env.inc TRes): <see cref="Hp"/> is how many hits are left.</summary>
    public sealed class ResourceNode
    {
        internal ResourceNode(int type, float x, float z, int hp) { Type = type; X = x; Z = z; Hp = hp; }
        public int Type { get; }
        public float X { get; }
        public float Z { get; }
        public int Hp { get; internal set; }
        /// <summary>A sown field (env nothing.inc): grows, then can be worked, then rests after its hit points run out. Ordinary nodes are always ripe.</summary>
        public bool IsField { get; internal set; }
        /// <summary>For a field: false while it grows or rests (peasants skip it).</summary>
        public bool Ripe { get; internal set; } = true;
        /// <summary>Field visual stage: 1..4 growing, 0 ripe, 5/6 damaged, 7 stubble/resting (env/ontagstates.inc).</summary>
        public int Stage { get; internal set; }
        internal bool Blocks;        // this node currently holds a dynamic block on its half-tile cell
        internal bool Resting;       // hit points ran out: it comes back as a seedling after the rest time
        internal float ChangedAt;    // timetransormlast: game time of its last stage change
        public bool Gone => IsField ? !Ripe : Hp <= 0;
    }

    /// <summary>
    /// One building production order (<c>gc_obj_order_type_produce</c>): a finite remaining count or -1 infinite
    /// (<c>gc_obj_order_produce_infinite</c>), a progress 0..1 (only the head order advances) and the owned count snapshotted
    /// when it was ordered (<c>TOrderInfo.restype</c>, used for the cost-percent refund modifier).
    /// </summary>
    public sealed class ProductionOrder
    {
        public const int Infinite = -1;
        public UnitType Type { get; internal set; } = null!;
        public string Sid => Type.Sid;
        /// <summary>Remaining finite units, or <see cref="Infinite"/> (-1) for endless production.</summary>
        public int Amount { get; internal set; }
        public bool IsInfinite => Amount < 0;
        /// <summary>Head progress 0..1; orders behind the head never advance.</summary>
        public float Progress { get; internal set; }
        /// <summary>Owned count of this sid when the order was placed (the script's restype for costpercent refunds).</summary>
        public int OwnedAtOrder { get; internal set; }
    }

    internal enum Job { None, Gather, Build, Mine, Repair }

    /// <summary>
    /// The economy, from the unit and player scripts: <c>OnAclAnimationReachedWork</c> and <c>_unit_TryExtractResource</c>
    /// (a hit per work loop, back to the storehouse after 22 food / 14 wood / 20 stone hits with 45 / 28 / 40),
    /// <c>OnAclAnimationReachedConstruct</c> (0.359375 / buildtime of progress per hammer loop), <c>DoProgressOrders</c>
    /// (training takes buildtime seconds), <c>_player_ProcessResourceIncome</c> / <c>Consume</c> (mines and upkeep)
    /// and <c>_unit_ApplyWeaponCost</c>.
    /// </summary>
    public sealed partial class World
    {
        private const float ProgressPerHit = 10 * Dt * 1.15f;   // gc_buildtime_progressperhit
        private const int RepairPerHit = 20;                    // gc_gameplay_repairhp
        private const float ResSearchRadius = 6;                // gc_obj_res_searchradius
        private const int FoodPerUnit = 30;                     // gc_obj_foodperunit
        // shortcut: building footprints and their resource and exit points (gCustomObjPoints) are not imported; peasants
        // work and drop off within this of the centre and trained units appear this far in +z, until footprints exist
        private const float BuildingReach = 1.5f;
        private const float BuilderArrive = 0.5f;

        private bool AtSite(Unit v, Unit b)
        {
            var points = b.Type.BuilderPoints;
            if (points.Length == 0 || v.BuildSlot < 0 || v.BuildSlot >= points.Length) return WithinBuildingReach(v, b, BuildingReach);
            return AtPoint(v, b.X + points[v.BuildSlot].X, b.Z + points[v.BuildSlot].Z, BuilderArrive);
        }

        /// <summary>Within <paramref name="radius"/> of the building's centre or, with a footprint, of any of its cells.</summary>
        private bool WithinBuildingReach(Unit u, Unit b, float radius)
        {
            if (Dist2(u, b.X, b.Z) <= radius * radius) return true;
            if (GridFor(u) == null) return false;
            foreach (var (cx, cz) in b.Type.MaskCells(b.X, b.Z))
                if (Dist2(u, cx, cz) <= radius * radius) return true;
            return false;
        }

        /// <summary>Within <paramref name="radius"/> of a point; a point inside a blocked cell may be reached from the next cell.</summary>
        private bool AtPoint(Unit u, float x, float z, float radius)
        {
            if (Dist2(u, x, z) <= radius * radius) return true;
            var grid = GridFor(u);
            if (grid == null) return false;
            int cell = grid.CellOf(x, z);
            var side = u.Type.Water ? 0 : SideOf(u.Player);
            if (cell < 0 || !grid.BlockedFor(cell, side)) return false;
            // shortcut: a builder point inside a footprint cell can only be stood next to; allow one half-tile cell of slack
            var (cx, cz) = grid.CentreOf(cell);
            var reach = radius + PathGrid.CellSize;
            return Dist2(u, cx, cz) <= reach * reach;
        }
        /// <summary>Builders on one site: each swing takes this much longer per other builder in reach, and a peasant's first swing starts this much later per builder already there. Fitted to ten peasants on a house, barracks and mill: the original's swings come every 0.46 s instead of 0.4375 s once ten are hammering, and it takes about 2 s after the first hit until all of them are.</summary>
        private const float CrowdSwing = 0.0025f, CrowdArrival = 0.2f;

        private readonly List<PlayerState> _players = new List<PlayerState>();
        private readonly List<ResourceNode> _resources = new List<ResourceNode>();

        public IReadOnlyList<ResourceNode> Resources => _resources;

        public PlayerState Player(int p)
        {
            while (_players.Count <= p) _players.Add(new PlayerState());
            return _players[p];
        }

        public ResourceNode AddResource(int type, float x, float z, int hp)
        {
            var r = new ResourceNode(type, x, z, hp);
            _resources.Add(r);
            // trees and stones block their half-tile cell; fields (food, sown later) do not
            if (Grid != null && !r.IsField && r.Hp > 0 && (type == PlayerState.Wood || type == PlayerState.Stone))
            {
                Grid.AddBlock(Grid.CellOf(x, z));
                r.Blocks = true;
            }
            return r;
        }

        private void UnblockResource(ResourceNode r)
        {
            if (!r.Blocks) return;
            r.Blocks = false;
            Grid?.RemoveBlock(Grid.CellOf(r.X, r.Z));
        }

        /// <summary>
        /// <c>_player_ConstructBuildingList</c>: wood and decor inside the footprint cells are removed when a building is placed
        /// (|tree - cell centre| &lt; 0.75 on both axes); stone, food and ore stay (docs/behavior/buildings.md).
        /// </summary>
        public int ClearWood(UnitType type, float x, float z)
        {
            var cells = type.MaskCells(x, z);
            if (cells.Length == 0) return 0;
            var cleared = 0;
            foreach (var r in _resources)
            {
                if (r.Type != PlayerState.Wood || r.IsField || r.Gone) continue;
                foreach (var (cx, cz) in cells)
                    if (System.Math.Abs(r.X - cx) < 0.75f && System.Math.Abs(r.Z - cz) < 0.75f) { r.Hp = 0; UnblockResource(r); cleared++; break; }
            }
            return cleared;
        }

        /// <summary>
        /// env.inc Initial: which map objects are resources, by base name. Trees (and palms, dry and broken trees) are wood,
        /// stones and rocks (not sea ones) are stone; everything else is decoration (0).
        /// </summary>
        public static int ResourceTypeOf(string basename)
        {
            bool Has(string s) => basename.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            // shortcut: mine deposits (minegold, mineiron, minecoal) are skipped until mines can be built on them in P7
            if ((Has("stones") || Has("rocks")) && !Has("sea")) return PlayerState.Stone;
            if (Has("broken") || Has("leaftree") || Has("spruce") || Has("fir") || Has("burch") || Has("pine") || Has("oak") || Has("drytree")) return PlayerState.Wood;
            if ((Has("palm") && !Has("palmsmall")) || Has("desert")) return PlayerState.Wood;
            return 0;
        }

        /// <summary>Adds the trees and stones of a map with the hit points env.inc Initial rolls for them; returns how many.</summary>
        public int AddMapResources(IEnumerable<Hussars.Formats.MapObject> objects)
        {
            var n = 0;
            foreach (var o in objects)
            {
                var type = ResourceTypeOf(o.Type);
                if (type == 0) continue;
                var hp = 10000000;   // stone never runs out
                if (type == PlayerState.Wood)
                {
                    var rnd = _random.NextFloat();
                    hp = rnd > 0.8 ? (int)Math.Floor(8000 * (1 + _random.NextFloat()))
                        : rnd > 0.65 ? (int)Math.Floor(125 * (1 + _random.NextFloat() * 4))
                        : rnd < 0.2 ? 10
                        : (int)Math.Floor(10 + rnd * (0.5 + _random.NextFloat() * 0.5) * 100);
                }
                AddResource(type, o.X, o.Z, hp);
                n++;
            }
            return n;
        }

        /// <summary>Lays a building's foundation and charges its price; null when the player can't pay.</summary>
        public Unit? Found(UnitType type, int player, float x, float z)
        {
            var pl = Player(player);
            if (!RuleAllows(type)) return null;
            var cost = Cost(type, player);
            if (!pl.CanPay(cost)) return null;
            pl.Pay(cost);
            AddSpent(pl.SpentOnBuildings, cost);
            var b = new Unit(_units.Count, TypeFor(type, player), player, x, z, (float)_rng.Next()) { Built = false, Hp = 1 };
            _units.Add(b);
            StampBuilding(b);
            return b;
        }

        public void Gather(Unit u, ResourceNode node) { ClearJob(u); u.Job = Job.Gather; u.Node = node; u.JobX = node.X; u.JobZ = node.Z; }
        public void Build(Unit u, Unit site) { ClearJob(u); u.Job = Job.Build; u.Site = site; }
        public void Enter(Unit u, Unit mine) { ClearJob(u); u.Job = Job.Mine; u.Site = mine; }
        /// <summary>_unit_OrderBuild with bRepair: a peasant at a builder point of a finished, damaged building adds 20 hp per hammer hit until full; no script cost.</summary>
        public void Repair(Unit u, Unit building)
        {
            if (building.Dead || !building.Built || building.Hp >= building.Type.MaxHp || u.Type.Usage != UnitType.UsagePeasant) return;
            ClearJob(u); u.Job = Job.Repair; u.Site = building;
        }

        /// <summary>Orders one unit from a built building and charges it now; false when the player can't pay.</summary>
        public bool Train(Unit building, UnitType type) => Train(building, type, 1) > 0;

        /// <summary>
        /// <c>_unit_ProduceUnit</c>/<c>_unit_OrderProduce</c>: orders up to <paramref name="amount"/> units (or endless when
        /// <paramref name="amount"/> is negative, <see cref="ProductionOrder.Infinite"/> = -1) from a built building. Each finite unit
        /// checks the lobby/enabled/population gates, is charged now with the current owned-count costpercent and returns how many were
        /// queued (partial affordability stops at the first unit the player cannot pay). Endless needs to afford one unit now, charges
        /// nothing at ordering and pays per unit when each one starts; returns 1 when the endless order was placed/converted.
        /// </summary>
        public int Train(Unit building, UnitType type, int amount)
        {
            if (amount == 0) return 0;
            if (amount < 0) return TryOrderInfinite(building, type) ? 1 : 0;
            var queued = 0;
            for (var i = 0; i < amount; i++)
            {
                if (!TryOrderFinite(building, type)) break;
                queued++;
            }
            return queued;
        }

        private bool TrainGates(Unit building, UnitType type, out PlayerState pl)
        {
            pl = Player(building.Player);
            if (!building.Built || building.Dead) return false;
            if (!RuleAllows(type)) return false;
            if (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(type.Sid)) return false;   // not yet unlocked by an enableunit upgrade
            if (pl.UnitLimit > 0 && pl.FarmUsed >= Math.Min(pl.Farm, pl.UnitLimit)) return false;
            return true;
        }

        private bool TryOrderFinite(Unit building, UnitType type)
        {
            if (!TrainGates(building, type, out var pl)) return false;
            // _unit_ProduceUnit skips a building that already holds an endless order for this sid
            if (building.Produce != null)
                foreach (var o in building.Produce)
                    if (o.Sid == type.Sid && o.Amount < 0) return false;
            var cost = Cost(type, building.Player);
            if (!pl.CanPay(cost)) return false;
            pl.Pay(cost);
            AddSpent(pl.SpentOnUnits, cost);
            var resolved = TypeFor(type, building.Player);
            var owned = OwnedCount(resolved, building.Player);
            ProductionOrder? target = null;
            if (building.Produce != null)
                for (var i = building.Produce.Count - 1; i >= 0; i--)
                {
                    var o = building.Produce[i];
                    if (o.Sid != type.Sid) continue;
                    // _unit_OrderProduce merges only when costpercent is fixed or the owned count equals restype
                    if (resolved.CostPercent == 100 || resolved.CostPercent == 0 || o.OwnedAtOrder == owned) { target = o; break; }
                }
            if (target != null) target.Amount++;
            else
            {
                building.Produce ??= new List<ProductionOrder>();
                building.Produce.Add(new ProductionOrder { Type = type, Amount = 1, OwnedAtOrder = owned });
            }
            return true;
        }

        private bool TryOrderInfinite(Unit building, UnitType type)
        {
            if (!TrainGates(building, type, out var pl)) return false;
            if (building.Produce != null)
                foreach (var o in building.Produce)
                    if (o.Sid == type.Sid && o.Amount < 0) return false;
            // _unit_ProduceUnit still requires one unit's cost to be affordable before ordering endless production
            var cost = Cost(type, building.Player);
            if (!pl.CanPay(cost)) return false;
            ProductionOrder? finite = null;
            if (building.Produce != null)
                for (var i = building.Produce.Count - 1; i >= 0; i--)
                    if (building.Produce[i].Sid == type.Sid && building.Produce[i].Amount > 0) { finite = building.Produce[i]; break; }
            if (finite != null)
            {
                // _unit_OrderProduce -> _unit_CancelUnitProduction(..., bConvertToInfinite): refund every unit not yet started
                // (the started head unit keeps its cost and progress), then turn the order endless
                var refundUnits = finite.Amount - (finite.Progress > 0 ? 1 : 0);
                if (refundUnits > 0)
                {
                    var refund = RefundCost(type, building.Player, finite.OwnedAtOrder);
                    for (var k = 0; k < refundUnits; k++) RefundUnits(pl, refund);
                }
                finite.Amount = ProductionOrder.Infinite;
                return true;
            }
            building.Produce ??= new List<ProductionOrder>();
            building.Produce.Add(new ProductionOrder { Type = type, Amount = ProductionOrder.Infinite, OwnedAtOrder = OwnedCount(TypeFor(type, building.Player), building.Player) });
            return true;
        }

        /// <summary>
        /// Right-click cancel (<c>_unit_CancelUnitProduction</c> for one building): cancels up to <paramref name="count"/> units of
        /// <paramref name="type"/>. Finite orders are cancelled first (one unit at a time; the last unit resets progress and removes
        /// the order), then an endless order (removing it entirely; it refunds the started unit only when progress &gt; 0).
        /// Refunds use the owned count stored at ordering. script quirk: the script adds the refund to stat.resonunits too.
        /// shortcut: multiple orders of one sid only arise after a costpercent owned-count change; they cancel newest first rather than
        /// decrementing every matching order per script iteration; merge them when costpercent orders matter.
        /// </summary>
        public int CancelTrain(Unit building, UnitType type, int count = 1)
        {
            if (building.Dead || building.Produce == null || building.Produce.Count == 0 || count == 0) return 0;
            var remaining = Math.Abs(count);
            var cancelled = 0;
            var pl = Player(building.Player);
            while (remaining > 0)
            {
                var order = FindOrder(building, type.Sid, finite: true);
                if (order == null) break;
                RefundUnits(pl, RefundCost(type, building.Player, order.OwnedAtOrder));
                order.Amount--;
                if (order.Amount <= 0)
                {
                    order.Amount = 0;
                    order.Progress = 0;
                    building.Produce.Remove(order);
                }
                cancelled++;
                remaining--;
            }
            while (remaining > 0)
            {
                var order = FindOrder(building, type.Sid, finite: false);
                if (order == null) break;
                if (order.Progress > 0) RefundUnits(pl, RefundCost(type, building.Player, order.OwnedAtOrder));
                building.Produce.Remove(order);
                cancelled++;
                remaining--;
            }
            if (building.Produce.Count == 0) building.Produce = null;
            return cancelled;
        }

        /// <summary>
        /// Right-click cancel of a queued or in-progress research order (<c>_unit_MakeUpgrade</c> bState=false ->
        /// <c>_unit_CancelUpgradePerform</c>): removes the order, clears the busy flag, refunds the full price and subtracts it from
        /// the spent stat. The next queued upgrade becomes the head and restarts with the research start delay.
        /// </summary>
        public bool CancelResearch(Unit building, string upgradeId)
        {
            if (building.Dead || building.Research == null || building.Research.Count == 0) return false;
            var list = new List<UpgradeType>(building.Research);
            var index = list.FindLastIndex(up => up.Id == upgradeId);
            if (index < 0) return false;
            var up = list[index];
            list.RemoveAt(index);
            building.Research.Clear();
            foreach (var item in list) building.Research.Enqueue(item);
            var pl = Player(building.Player);
            if (!up.Individual) pl.UpgradesBusy.Remove(up.Id);
            var stat = up.Kind == UpgradeType.SingleInsideMine ? pl.SpentOnMines : pl.SpentOnUpgrades;
            for (var i = 0; i < Math.Min(up.Price.Length, PlayerState.Count); i++)
            {
                if (up.Price[i] == 0) continue;
                pl.Res[i] += up.Price[i];
                stat[i] -= up.Price[i];
            }
            if (index == 0)
            {
                building.ResearchProgress = 0;
                building.ResearchWait = building.Research.Count > 0 ? ResearchStartDelay : 0;
            }
            if (building.Research.Count == 0) building.Research = null;
            return true;
        }

        private static ProductionOrder? FindOrder(Unit building, string sid, bool finite)
        {
            if (building.Produce == null) return null;
            for (var i = building.Produce.Count - 1; i >= 0; i--)
            {
                var o = building.Produce[i];
                if (o.Sid != sid) continue;
                if (finite ? o.Amount > 0 : o.Amount < 0) return o;
            }
            return null;
        }

        private int[] RefundCost(UnitType type, int player, int ownedAtOrder)
        {
            // _unit_CancelUnitProduction: floor(price * pow(costpercent/100, restype)); cannon mode scales like Cost
            var resolved = TypeFor(type, player);
            var mult = 1.0;
            if (resolved.CostPercent != 100 && resolved.CostPercent != 0)
                mult = Math.Min(20000, Math.Pow(resolved.CostPercent / 100, ownedAtOrder));
            var cannon = CannonMode == 2 && IsArtillery(resolved);
            var cost = new int[PlayerState.Count];
            for (var i = 0; i < Math.Min(resolved.Price.Length, cost.Length); i++) cost[i] = (int)Math.Floor(resolved.Price[i] * mult * (cannon ? 10 : 1));
            return cost;
        }

        /// <summary>Adds a cancellation refund and updates the spent stat as the script does (production adds, research subtracts).</summary>
        private static void RefundUnits(PlayerState pl, int[] refund)
        {
            for (var i = 0; i < Math.Min(refund.Length, PlayerState.Count); i++)
            {
                if (refund[i] == 0) continue;
                pl.Res[i] += refund[i];
                pl.SpentOnUnits[i] += refund[i];   // script _unit_CancelUnitProduction 5971-5976 adds the refund to stat.resonunits
            }
        }

        private int OwnedCount(UnitType resolvedType, int player)
        {
            var count = 0;
            foreach (var v in _units) if (v.Player == player && SameType(v.Type, resolvedType) && !v.Dead) count++;
            return count;
        }

        private static void AddSpent(int[] spent, int[] cost)
        {
            for (var i = 0; i < Math.Min(spent.Length, cost.Length); i++) spent[i] += cost[i];
        }

        /// <summary><c>_unit_GetCostByID</c>: the price times costpercent/100 to the power of how many the player has.</summary>
        public int[] Cost(UnitType type, int player)
        {
            type = TypeFor(type, player);
            var mult = 1.0;
            if (type.CostPercent != 100 && type.CostPercent != 0)
                mult = Math.Min(20000, Math.Pow(type.CostPercent / 100, OwnedCount(type, player)));
            var cannon = CannonMode == 2 && IsArtillery(type);
            var cost = new int[PlayerState.Count];
            for (var i = 0; i < Math.Min(type.Price.Length, cost.Length); i++) cost[i] = (int)Math.Floor(type.Price[i] * mult * (cannon ? 10 : 1));
            return cost;
        }

        /// <summary>Lobby Cannons and Market/Dip restrictions (docs/ui/lobby.md).</summary>
        private bool RuleAllows(UnitType type) =>
            !(CannonMode == 1 && IsCannonOrTower(type))
            && !((MarketMode == 1 || MarketMode == 3) && type.Usage == 32)   // gc_obj_usage_dipcenter
            && !((MarketMode == 2 || MarketMode == 3) && type.BMarket);

        private static bool IsArtillery(UnitType type) => type.BArtillery || type.Usage == 9 || type.Usage == 10 || type.Usage == 18;
        private static bool IsCannonOrTower(UnitType type) => IsArtillery(type) || (type.IsBuilding && (type.Weapons.Count > 0 || type.BWall));

        private void ClearJob(Unit u)
        {
            u.Job = Job.None; u.Node = null; u.Site = null; u.WorkLeft = 0; u.BuildSlot = -1; u.HasGoal = false;
            u.Target = null; u.Phase = Phase.None;
        }

        /// <summary>The counters a living unit or a finished building adds (unit.script _unit_AddObjToPlayer); -1 takes them back.</summary>
        private void Register(Unit u, int sign, bool captured = false)
        {
            var pl = Player(u.Player);
            if (sign > 0)
            {
                pl.Score += (captured ? 5 : 1) * u.Type.Score;
                if (!captured) Count(pl.Produced, u.Type.Sid);
            }
            else
            {
                var mult = captured ? 5 : pl.Rebellion && u.Type.Mercenary ? 3 : 2;
                pl.Score = Math.Max(0, pl.Score - mult * u.Type.Score);   // clamped to >= 0 per loss
                if (!captured) Count(pl.Lost, u.Type.Sid);
            }
            for (var i = 0; i < Math.Min(u.Type.Consume.Length, PlayerState.Count); i++) pl.Consume[i] += sign * u.Type.Consume[i];
            if (u.Type.IsBuilding) { pl.Farm += sign * u.Type.Farm; return; }
            pl.FarmUsed += sign;
            if (!u.Type.NoHungry) pl.Consume[PlayerState.Food] += sign * FoodPerUnit;
        }

        private static void Count(Dictionary<string, int> table, string sid)
        {
            table.TryGetValue(sid, out var n);
            table[sid] = n + 1;
        }

        private void MineIncome(Unit mine, int sign)
        {
            var pl = Player(mine.Player);
            for (var i = 0; i < Math.Min(mine.Type.Produce.Length, PlayerState.Count); i++) pl.Income[i] += sign * mine.Type.Produce[i];
        }

        /// <summary>Removes a unit at once, as if it had died (resigning, scripted removal).</summary>
        public void Kill(Unit u)
        {
            if (u.Dead) return;
            u.Hp = 0; u.Target = null;
            Died(u);
        }

        private void Died(Unit u)
        {
            // _unit_DestroyObj: units inside a dying transport die with it (_unit_DoUnitsGoOutside(..., bDead=true))
            if (Naval.IsTransport(u.Type) && u.InsideCount > 0)
                foreach (var v in _units)
                    if (v != u && !v.Dead && v.Inside == u) { v.Hp = 0; v.Target = null; Died(v); }
            UnstampBuilding(u);
            if (!u.Type.IsBuilding || u.Built) Register(u, -1);
            // shortcut: peasants inside a mine that dies are not let out (they stay counted); fix with sieges in P7
            if (u.Inside != null)
            {
                if (!Naval.IsTransport(u.Inside.Type)) MineIncome(u.Inside, -1);
                u.Inside.InsideCount--;
                u.Inside = null;
            }
            ReleaseResearch(u);   // shortcut: the price of research a lost building had queued is not given back (unchecked in the original)
            ClearJob(u);
            LeaveSquad(u);
        }

        /// <summary><c>_player_ProcessResourceIncome</c> and <c>_player_ProcessResourceConsume</c> with deltatime = one tick.</summary>
        private void StepEconomy()
        {
            // shortcut: the script runs this once per player progress (interval not public) and keeps floor(bank*100) between
            // runs; per tick the truncation loses a little more, measure in P6
            foreach (var pl in _players)
                for (var i = 0; i < PlayerState.Count; i++)
                {
                    if (pl.Income[i] > 0)
                    {
                        const float speed = 256 / 1.024f;
                        var bank = (pl.IncomeRem[i] / 100f + pl.Income[i] * TicksPerSecond * Dt) / speed;
                        var value = (int)Math.Floor(bank);
                        pl.Res[i] += value; pl.Gathered[i] += value;
                        pl.IncomeRem[i] = (int)Math.Floor((bank - value) * speed * 100);
                    }
                    if (pl.Consume[i] > 0)
                    {
                        const float speed = 20000;
                        var bank = (pl.ConsumeRem[i] / 100f + pl.Consume[i] * TicksPerSecond * Dt) / speed;
                        var value = (int)Math.Floor(bank);
                        if (value != 0)
                        {
                            var starve = pl.Res[i] < value;
                            var before = pl.Res[i];
                            pl.Res[i] = Math.Max(0, pl.Res[i] - value);
                            pl.SpentOnUpkeep[i] += before - pl.Res[i];
                            if (i == PlayerState.Food) pl.Famine = starve;
                            if (i == PlayerState.Gold) pl.Rebellion = starve && pl.Consume[i] > pl.Income[i];
                        }
                        pl.ConsumeRem[i] = (int)Math.Floor((bank - value) * speed * 100);
                    }
                }
            foreach (var pl in _players)
            {
                if (pl.Rebellion && (pl.Res[PlayerState.Gold] >= 2 || pl.Consume[PlayerState.Gold] <= 0)) pl.Rebellion = false;
                if (pl.Famine && (pl.Res[PlayerState.Food] > 0 || pl.Consume[PlayerState.Food] <= 0)) pl.Famine = false;
            }
        }

        /// <summary>
        /// _unit_BuildingTryAttack: a built armed building (the tower) searches for an enemy every 0.3 to 0.45 s and fires its weapon when the
        /// target is inside its range and it can pay the shot. It turns at once and skips the facing/ray/friendly-blast checks (shortcut).
        /// </summary>
        private void StepDefend(Unit b)
        {
            if (b.Type.Weapons.Count == 0) return;
            if (b.AttackDelay > 0) b.AttackDelay = Math.Max(0, b.AttackDelay - Dt);
            if (Time >= b.NextSearch)
            {
                b.NextSearch = Time + 0.3f + b.UniqRnd * 0.15f;
                b.Target = FindEnemy(b);
            }
            var t = b.Target;
            if (t == null) return;
            if (t.Dead || AreAllies(b.Player, t.Player) || IsPeace) { b.Target = null; return; }
            float dx = t.X - b.X, dz = t.Z - b.Z, dist = (float)Math.Sqrt(dx * dx + dz * dz);
            var w = PickWeapon(b.Type, dist, t.Type.Mmask);
            if (w == null || dist < w.RangeMin || dist >= w.RangeMax || b.AttackDelay > 0 || !Player(b.Player).CanPay(w.Cost)) return;
            b.Weapon = w;
            Hit(b, t, dist);
        }

        /// <summary>
        /// Building Nothing → DoProgressOrders: the head production order advances while a living place is free; towers shoot on their own.
        /// Finite orders were paid at ordering. An endless order (<c>gc_obj_order_produce_infinite</c>) is paid for one unit when its
        /// progress starts from 0 (so it stalls at 0 when the player cannot pay and resumes when they can); completing a unit of an
        /// endless order resets progress and moves that order to the back of the list (<c>doprogressorders.inc</c> 295-313).
        /// shortcut: the script's bEnoughResInfinite block at food &gt;= 500 for food-priced units (doprogressorders.inc 199-200) is
        /// omitted as an apparent inversion; revisit if parity tests show endless food-costing units stall above 500 food.
        /// </summary>
        private void StepBuilding(Unit b)
        {
            if (b.Type.BCapture && CheckCapture(b)) return;
            if (!b.Built) return;
            StepDefend(b);
            StepResearch(b);
            if (b.Produce == null || b.Produce.Count == 0) return;
            var pl = Player(b.Player);
            var cap = pl.Farm;
            if (pl.UnitLimit > 0) cap = Math.Min(cap, pl.UnitLimit);
            if (pl.FarmUsed >= cap) return;   // bFarmOk (with the lobby's population limit)
            var order = b.Produce[0];
            var type = TypeFor(order.Type, b.Player);   // train times and prices follow the player's upgrades
            if (order.Amount < 0 && order.Progress == 0)
            {
                // bStart: an endless order buys the unit it is about to start; cannot pay -> stay at progress 0 until it can
                var cost = Cost(type, b.Player);
                if (!pl.CanPay(cost)) return;
                pl.Pay(cost);
                AddSpent(pl.SpentOnUnits, cost);
            }
            order.Progress += type.BuildTime > 0 ? Dt / type.BuildTime * pl.ProductionFactor : 1;
            if (order.Progress < 1 - 1e-5f) return;   // float steps of Dt / buildtime fall just short of 1
            if (type.Water)
            {
                // DoProgressOrders port branch: the ship appears at _misc_GetPortResourcePoint on water (never on the land exit spot)
                // shortcut: no ship dummy under construction and no GetPortPlaceIsFree move-away order for blocking ships; a finished ship
                // waits at 100% until a free water cell near the dock opens instead of stalling production from its first tick
                if (Grid == null)
                {
                    CompleteOrder(b);
                    var far = Spawn(type, b.Player, b.X + 2, b.Z, 0);
                    if (b.HasRally) SendToRally(far, b);
                    return;
                }
                if (!TryPortSpawn(b, type, out var sx, out var sz)) { order.Progress = 1; return; }
                CompleteOrder(b);
                var ship = Spawn(type, b.Player, sx, sz, (float)Math.Atan2(sz - b.Z, sx - b.X));
                if (b.HasRally) SendToRally(ship, b);
                return;
            }
            CompleteOrder(b);
            var (ex, ez) = FreeSpot(Grid, b.X, b.Z + BuildingReach, SideOf(b.Player));
            var u = Spawn(type, b.Player, ex, ez, (float)(Math.PI / 2));
            if (b.HasRally) SendToRally(u, b);
        }

        /// <summary>One finished unit: progress resets, finite amounts count down (order removed at 0), endless orders move to the back.</summary>
        private static void CompleteOrder(Unit b)
        {
            var list = b.Produce!;
            var order = list[0];
            order.Progress = 0;
            if (order.Amount < 0)
            {
                if (list.Count > 1) { list.RemoveAt(0); list.Add(order); }
                return;
            }
            order.Amount--;
            if (order.Amount <= 0) list.RemoveAt(0);
            if (list.Count == 0) b.Produce = null;
        }

        /// <summary><c>_unit_SetRallyPoint</c>: set where this building's new units go (blocked ground is not refused for buildings).</summary>
        public void SetRally(Unit building, float x, float z)
        {
            building.HasRally = true; building.RallyX = x; building.RallyZ = z;
        }

        /// <summary><c>_unit_GetBuildingExitData</c>: a new peasant gathers a resource within 1.5 tiles of the rally point, then 2.25; anything else
        /// walks to the point. shortcut: no FindBestPosition spread of a crowded rally point (rallytmpx/y), the units bunch on it.</summary>
        private void SendToRally(Unit u, Unit b)
        {
            if (u.Type.Usage == UnitType.UsagePeasant)
                foreach (var radius in new[] { 1.5f, 2.25f })
                {
                    ResourceNode? best = null;
                    var bestD = radius * radius;
                    foreach (var r in _resources)
                    {
                        if (r.Gone) continue;
                        float dx = r.X - b.RallyX, dz = r.Z - b.RallyZ, d = dx * dx + dz * dz;
                        if (d <= bestD) { bestD = d; best = r; }
                    }
                    if (best != null) { Gather(u, best); return; }
                }
            Order(u, b.RallyX, b.RallyZ);
        }

        private void Work(Unit u)
        {
            switch (u.Job)
            {
                case Job.Gather: GatherStep(u); break;
                case Job.Build:
                case Job.Repair: BuildStep(u); break;
                case Job.Mine: MineStep(u); break;
            }
        }

        private static int HitsNeeded(int type) =>   // _res_GetHitsNeeded
            type == PlayerState.Food ? 22 : type == PlayerState.Wood ? 14 : type == PlayerState.Stone ? 20 : 10;

        private static int Portion(int type) =>      // _unit_GetPeasantResPortion
            type == PlayerState.Food ? 45 : type == PlayerState.Wood ? 28 : type == PlayerState.Stone ? 40 : 20;

        private static float ExtractRadius(int type) =>   // gc_obj_extract_*_radiusmax: 80, 40, 50 pixels
            (type == PlayerState.Food ? 80 : type == PlayerState.Stone ? 50 : 40) * 0.75f / 40;

        /// <summary><c>_unit_TryExtractResource</c>: work the node until the load is full, carry it to the nearest storehouse, go back.</summary>
        private void GatherStep(Unit u)
        {
            if (u.ResAmount >= HitsNeeded(u.ResType))
            {
                u.WorkLeft = 0;
                if (u.Site == null || u.Site.Dead || !Stores(u.Site, u.ResType)) u.Site = NearestStore(u);
                if (u.Site == null) { ClearJob(u); return; }   // gc_result_trystorehouse_notavailable
                if (!WithinBuildingReach(u, u.Site, BuildingReach)) { MoveTo(u, u.Site.X, u.Site.Z); return; }
                var pl = Player(u.Player);
                var amount = Portion(u.ResType) * pl.ResEfficiency[u.ResType] / 100;   // _unit_GetPeasantAddResToPlayerAmountByIndex: resefficiency starts at 100, upgrades raise it
                pl.Res[u.ResType] += amount; pl.Gathered[u.ResType] += amount;
                u.ResType = 0; u.ResAmount = 0;
                return;
            }
            if (u.Node == null || u.Node.Gone)
            {
                u.Node = NearestResource(u.JobX, u.JobZ, u.Node?.Type ?? u.ResType);
                if (u.Node == null) { ClearJob(u); return; }
            }
            var r = ExtractRadius(u.Node.Type);
            if (Dist2(u, u.Node.X, u.Node.Z) > r * r) { u.WorkLeft = 0; MoveTo(u, u.Node.X, u.Node.Z); return; }
            u.HasGoal = false;
            // shortcut: like a hammer swing, a work swing takes one frame more than its clip, and a little more per other peasant at the same node (CrowdSwing); fitted to ten peasants on wood and stone, whose trips took 0.7 and 1.4 s longer than the clips alone
            if (u.WorkLeft <= 0)
            {
                var others = 0;
                foreach (var v in _units) if (v != u && v.Job == Job.Gather && v.Node == u.Node && !v.Dead && Dist2(v, u.Node.X, u.Node.Z) <= r * r) others++;
                u.WorkLeft = u.Type.WorkTime[u.Node.Type] + Dt + CrowdSwing * others;
            }
            if ((u.WorkLeft -= Dt) > 0) return;
            // OnAclAnimationReachedWork, at the end of each work loop
            if (u.Node.IsField) u.Node.Hp -= FieldHitLoss(Player(u.Player));
            else if (u.Node.Type != PlayerState.Food)
            {
                u.Node.Hp--;
                if (u.Node.Hp <= 0) UnblockResource(u.Node);
            }
            u.ResType = u.Node.Type;
            u.ResAmount++;
        }

        private void BuildStep(Unit u)
        {
            var b = u.Site;
            var repair = u.Job == Job.Repair;
            if (b == null || b.Dead || (repair ? !b.Built || b.Hp >= b.Type.MaxHp : b.Built)) { ClearJob(u); return; }
            var points = b.Type.BuilderPoints;
            if (points.Length == 0)
            {
                if (!WithinBuildingReach(u, b, BuildingReach)) { u.WorkLeft = 0; MoveTo(u, b.X, b.Z); return; }
            }
            else
            {
                // _unit_OrderBuild: each builder takes the nearest builder point nobody else has; with none free it gets no order
                if (u.BuildSlot < 0 || u.BuildSlot >= points.Length)
                {
                    var taken = new bool[points.Length];
                    foreach (var v in _units) if (v != u && (v.Job == Job.Build || v.Job == Job.Repair) && v.Site == b && !v.Dead && v.BuildSlot >= 0 && v.BuildSlot < points.Length) taken[v.BuildSlot] = true;
                    var best = -1;
                    var bestD = float.MaxValue;
                    for (var i = 0; i < points.Length; i++)
                    {
                        if (taken[i]) continue;
                        float dx = b.X + points[i].X - u.X, dz = b.Z + points[i].Z - u.Z, d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = i; }
                    }
                    if (best < 0) { ClearJob(u); return; }
                    u.BuildSlot = best;
                }
                float px = b.X + points[u.BuildSlot].X, pz = b.Z + points[u.BuildSlot].Z;
                if (!AtPoint(u, px, pz, BuilderArrive)) { u.WorkLeft = 0; MoveTo(u, px, pz); return; }
                u.Facing = (float)Math.Atan2(b.Z - u.Z, b.X - u.X);   // shortcut: the original faces the work along the building; here the centre
            }
            u.HasGoal = false;
            // shortcut: the original swings every 14 frames (0.4375 s measured on a house with one peasant), the construct clip has 13; one extra frame per swing
            if (u.WorkLeft <= 0)
            {
                var others = 0;
                foreach (var v in _units) if (v != u && (v.Job == Job.Build || v.Job == Job.Repair) && v.Site == b && !v.Dead && AtSite(v, b)) others++;
                u.WorkLeft = u.Type.ConstructTime + Dt + CrowdSwing * others;
                if (u.SwungAt != b) { u.SwungAt = b; u.WorkLeft += CrowdArrival * others; }
            }
            if ((u.WorkLeft -= Dt) > 0) return;
            // OnAclAnimationReachedConstruct
            if (repair)
            {
                b.Hp = Math.Min(b.Type.MaxHp, b.Hp + RepairPerHit);
                if (b.Hp >= b.Type.MaxHp) ClearJob(u);
                return;
            }
            var delta = b.Type.BuildTime > 0 ? ProgressPerHit / b.Type.BuildTime : 1;
            b.Progress += delta;
            b.Hp = Math.Min(b.Type.MaxHp, b.Hp + (int)Math.Round(b.Type.MaxHp * delta, MidpointRounding.AwayFromZero));
            if (b.Progress < 1) return;
            b.Built = true;
            b.Hp = b.Type.MaxHp;   // building.inc/ontagstates.inc essential_none: built buildings finish at full hp
            if (b.Type.BGate) RestampGate(b);   // a finished gate opens to its owner's side; an unfinished one blocks everyone
            Register(b, +1);
            if (b.Type.Usage == 1) SeedFields(b);   // gc_obj_usage_mill: the built-state script sows its fields
        }

        // env nothing.inc: a sown field grows for 4 * 21.875 s, holds gc_FieldMaxHP, rests 21.875 s once its hit points are below 0, then grows again
        private const float FieldGrowTime = 4 * 21.875f, FieldRestTime = 21.875f, FieldRestartTime = 31.25f;
        private const int FieldMaxHp = 25000;
        private readonly List<ResourceNode> _fields = new List<ResourceNode>();

        /// <summary>A hit on a field takes <c>max(1, floor(100 / (1 + fieldlife / 100)))</c> hit points; fieldlife is an upgrade that starts at 0.</summary>
        private static int FieldHitLoss(PlayerState pl) => Math.Max(1, (int)Math.Floor(100 / (1 + pl.FieldLife / 100.0)));

        /// <summary>
        /// <c>_unit_DoSeedWheat</c>: a 7 x 7 grid of fields 1.6981 apart, turned 45 degrees, stands around the mill; the ones too near its
        /// body are left out (45 of 49 on open ground in the original, four of them within 1.9 tiles of the middle). A spot is also left out
        /// when its 5 x 5 block of half-tile cells, turned 45 degrees, touches anything blocked on the grid (other buildings, trees, cliffs,
        /// water, the map edge) or when another field is within <c>rad / 3</c> of it.
        /// </summary>
        public int SeedFields(Unit mill)
        {
            // shortcut: a mill without a stamped footprint (no mask imported, or no grid) falls back to spots closer than 1.9 tiles to the middle standing in for it
            const float size = 1.6981f, size2 = 2.4016f, inner = 1.9f, fieldGap = size * 0.9f;
            var grid = Grid;
            var blockTest = grid != null && mill.Stamped;
            float px = (float)Math.Floor((mill.X + size) / size2) * size2, pz = (float)Math.Floor((mill.Z + size * 0.5f) / size2) * size2;
            float c = (float)Math.Cos(Math.PI / 4), s = (float)Math.Sin(Math.PI / 4);
            var n = 0;
            for (var i = 0; i < 49; i++)
            {
                float x = -(6.5f * size / 2) + i % 7 * size, z = -(6.5f * size / 2) + i / 7 * size;
                float wx = px + x * c + z * s, wz = pz - x * s + z * c;
                if (!blockTest && (wx - mill.X) * (wx - mill.X) + (wz - mill.Z) * (wz - mill.Z) < inner * inner) continue;
                if (grid != null && BlockUnderField(grid, wx, wz)) continue;
                if (FieldNear(wx, wz, fieldGap)) continue;   // food within rad / 3 (rad = size * 0.9 * 3) of a spot rejects it
                var f = AddResource(PlayerState.Food, wx, wz, 0);
                f.IsField = true; f.Ripe = false; f.Stage = 1; f.ChangedAt = Time;
                _fields.Add(f);
                n++;
            }
            return n;
        }

        /// <summary>The 25 cell centres of a field's 5 x 5 block (gc_collision_size 0.5, turned 45 degrees) against the grid; outside the map counts as blocked.</summary>
        private static bool BlockUnderField(PathGrid grid, float x, float z)
        {
            const float c = 0.70710678f;
            for (var j = 0; j < 25; j++)
            {
                float dx = (-2 + j / 5) * PathGrid.CellSize, dz = (-2 + j % 5) * PathGrid.CellSize;
                if (grid.Blocked(x + dx * c + dz * c, z - dx * c + dz * c)) return true;
            }
            return false;
        }

        private bool FieldNear(float x, float z, float gap)
        {
            foreach (var f in _fields)
            {
                float dx = f.X - x, dz = f.Z - z;
                if (dx * dx + dz * dz < gap * gap) return true;
            }
            return false;
        }

        /// <summary>The field states of env nothing.inc, once a tick.</summary>
        private void StepFields()
        {
            var now = Time;
            foreach (var f in _fields)
            {
                if (f.Resting)
                {
                    f.Stage = 7;
                    if (now - f.ChangedAt > FieldRestTime) { f.Resting = false; f.Ripe = false; f.Stage = 1; f.ChangedAt = now; }
                }
                else if (!f.Ripe)
                {
                    if (now - f.ChangedAt > FieldGrowTime) { f.Ripe = true; f.Hp = FieldMaxHp; f.Stage = 0; f.ChangedAt = now; }
                    else f.Stage = 1 + Math.Min(3, (int)((now - f.ChangedAt) / FieldGrowTime * 4));
                }
                else if (f.Hp < 0) { f.Ripe = false; f.Resting = true; f.Stage = 7; f.ChangedAt = now; }
                else
                {
                    f.Stage = f.Hp < 5000 ? 6 : f.Hp < 13000 ? 5 : 0;
                    if (f.Hp < FieldMaxHp && f.Hp >= 13000 && now - f.ChangedAt > FieldRestartTime)
                    {
                        f.Hp = Math.Min(f.Hp + (int)Math.Floor(FieldMaxHp * _random.NextFloat() * 0.1), FieldMaxHp);
                        f.ChangedAt = now;
                    }
                }
            }
        }

        private void MineStep(Unit u)
        {
            var m = u.Site;
            if (m == null || m.Dead || !m.Built || m.InsideCount >= m.Type.PeasantAbsorber + m.AddAbsorber) { ClearJob(u); return; }
            if (!WithinBuildingReach(u, m, BuildingReach)) { MoveTo(u, m.X, m.Z); return; }
            u.HasGoal = false;
            u.Inside = m;
            m.InsideCount++;
            MineIncome(m, +1);   // _unit_AddInside
            u.Job = Job.None;
        }

        private void MoveTo(Unit u, float x, float z)
        {
            // shortcut: a node or building on a blocked cell can't be pathed to; the walk ends next to it once footprints exist
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true;
            WalkToGoal(u);
        }

        private static bool Stores(Unit b, int type) =>
            b.Type.IsBuilding && b.Built && type < b.Type.ResourceBase.Length && b.Type.ResourceBase[type];

        /// <summary><c>_unit_GetNearestStorehouse</c>.</summary>
        private Unit? NearestStore(Unit u)
        {
            Unit? best = null;
            var bestD = float.MaxValue;
            foreach (var b in _units)
            {
                if (b.Player != u.Player || b.Dead || !Stores(b, u.ResType)) continue;
                var d = Dist2(u, b.X, b.Z);
                if (d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        /// <summary><c>_unit_SearchResourceInRadius</c> without its random wait: the nearest node of the type near the order point.</summary>
        private ResourceNode? NearestResource(float x, float z, int type)
        {
            ResourceNode? best = null;
            var bestD = ResSearchRadius * ResSearchRadius;
            foreach (var r in _resources)
            {
                if (r.Gone || r.Type != type) continue;
                float dx = r.X - x, dz = r.Z - z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        private static float Dist2(Unit u, float x, float z) { float dx = x - u.X, dz = z - u.Z; return dx * dx + dz * dz; }
    }
}
