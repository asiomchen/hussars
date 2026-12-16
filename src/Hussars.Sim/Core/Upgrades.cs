using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Hussars.Sim
{
    /// <summary>One upgrade of a country (<c>TCountryUpgrade</c>, set by <c>_country_AddUpgrade</c>), typed.</summary>
    public sealed class UpgradeType
    {
        // gc_upg_type_*
        public const int None = 0, LifePerc = 1, Damage = 2, DamagePerc = 3, Protection = 4, Shield = 5, EnableUnit = 6,
            EffectFood = 7, EffectFoodPerc = 8, EffectWood = 9, EffectWoodPerc = 10, EffectStone = 11, EffectStonePerc = 12,
            PricePerc = 13, BuildTimePerc = 14, AttPausePerc = 15, AttRangePerc = 16, AttDispersionPerc = 17, Healing = 18,
            FishingPerc = 19, Geology = 20, Balloon = 21, SpeedPerc = 22, FieldLifePerc = 23,
            SingleInside = 24, SingleInsideMine = 25, SingleAttPausePerc = 26, SingleBuildGate = 27;

        /// <summary>The upgrade id: the building it is researched in, then a number or a unit and numbers (<c>engaca.9</c>, <c>engbar.pikeman.2.1</c>).</summary>
        public string Id { get; internal set; } = "";
        /// <summary>The building sid before the first dot.</summary>
        public string Place => Id.Contains('.') ? Id.Substring(0, Id.IndexOf('.')) : Id;
        public int Level { get; internal set; }
        /// <summary>The control-grid cell (column, row) of its button in the building's panel.</summary>
        public int X { get; internal set; }
        public int Y { get; internal set; }
        public int Kind { get; internal set; }
        public double Value { get; internal set; }
        /// <summary>Weapon kinds (iarrparam1) for damage, protection and attack pause.</summary>
        public int[] Kinds { get; internal set; } = Array.Empty<int>();
        /// <summary>Unit sids the upgrade changes (the first slots of sarrparam2).</summary>
        public string[] Sids { get; internal set; } = Array.Empty<string>();
        /// <summary>For a price upgrade: percent change per resource (the last slots of sarrparam2), by gc_resource_type_*.</summary>
        public int[] PricePercent { get; internal set; } = new int[PlayerState.Count];
        public int[] Price { get; internal set; } = new int[PlayerState.Count];
        /// <summary>Seconds to research.</summary>
        public float Time { get; internal set; }
        /// <summary>Open to research at the start (the links open the next ones).</summary>
        public bool Enabled { get; internal set; }
        /// <summary>Done building by building (a gold mine's, a tower's), not once for the player (bindividual).</summary>
        public bool Individual { get; internal set; }
        /// <summary>Buildings (built) or upgrades (done) the player needs first (the access control list).</summary>
        public string[] Requires { get; internal set; } = Array.Empty<string>();
    }

    /// <summary>A country's upgrade list, links and unit unlocks, read from what the importer stores in <c>Nation.Country</c>.</summary>
    public sealed class UpgradeTable
    {
        /// <summary>gc_upgrade_maxarrparam2count and gc_ResCount: a price upgrade keeps its six percentages in the last slots of sarrparam2.</summary>
        private const int Param2Count = 20;

        private readonly Dictionary<string, UpgradeType> _byId = new Dictionary<string, UpgradeType>();
        private readonly List<(string From, string To)> _links = new List<(string, string)>();

        public IReadOnlyCollection<UpgradeType> All => _byId.Values;
        public IReadOnlyList<(string From, string To)> Links => _links;
        /// <summary>The country's unit list at the start (what the barracks and the town centre may train).</summary>
        public IReadOnlyList<string> EnabledUnits { get; private set; } = Array.Empty<string>();

        public UpgradeType? Get(string id) => _byId.TryGetValue(id, out var u) ? u : null;

        /// <summary>Reads <c>upgrade</c>, <c>upgradelinks</c>, <c>accesscontrol</c> and <c>enabled</c> of a nation's country record.</summary>
        public static UpgradeTable FromScript(IDictionary<string, object?> country)
        {
            var table = new UpgradeTable();
            var requires = new Dictionary<string, string[]>();
            foreach (var o in List(country, "accesscontrol"))
                if (o is IDictionary<string, object?> a && a.TryGetValue("id", out var id) && id is string sid)
                    requires[sid] = List(a, "req").Cast<object?>().OfType<string>().Where(s => s.Length > 0).ToArray();
            foreach (var o in List(country, "upgrade"))
            {
                if (!(o is IDictionary<string, object?> d) || !(d.TryGetValue("id", out var idv) && idv is string id) || id.Length == 0) continue;
                var kind = (int)Num(d, "itype");
                if (kind == UpgradeType.None) continue;
                var sarr = List(d, "sarrparam2").Cast<object?>().Select(x => x as string ?? "").ToList();
                var up = new UpgradeType
                {
                    Id = id, Level = (int)Num(d, "level"), X = (int)Num(d, "x"), Y = (int)Num(d, "y"), Kind = kind, Value = Num(d, "value"),
                    Kinds = List(d, "iarrparam1").Cast<object?>().Select(x => (int)Convert.ToDouble(x ?? 0)).Where(k => k != 0).ToArray(),
                    Time = (float)Num(d, "time"),
                    Enabled = d.TryGetValue("enabled", out var en) && en is bool eb && eb,
                    Individual = d.TryGetValue("bindividual", out var bi) && bi is bool ib && ib,
                    Requires = requires.TryGetValue(id, out var rq) ? rq : Array.Empty<string>(),
                };
                var price = List(d, "price").Cast<object?>().Select(x => (int)Convert.ToDouble(x ?? 0)).ToArray();
                for (var i = 0; i < Math.Min(price.Length, up.Price.Length); i++) up.Price[i] = price[i];
                if (kind == UpgradeType.PricePerc)
                {
                    // sarrparam2[0 .. 12] are unit sids; the next six hold the percentage for food .. coal (_player_ApplyUpgrade, gc_upg_type_priceperc)
                    up.Sids = sarr.Take(Param2Count - PlayerState.Count).Where(s => s.Length > 0).ToArray();
                    for (var j = 1; j < PlayerState.Count; j++)
                    {
                        var at = Param2Count - PlayerState.Count - 1 + j;
                        if (at < sarr.Count && int.TryParse(sarr[at], out var pct)) up.PricePercent[j] = pct;
                    }
                }
                else up.Sids = sarr.Where(s => s.Length > 0).ToArray();
                table._byId[id] = up;
            }
            foreach (var o in List(country, "upgradelinks"))
            {
                if (!(o is IList l) || l.Count < 2 || !(l[0] is string a) || !(l[1] is string b) || a.Length == 0 || b.Length == 0) continue;
                table._links.Add((a, b));
            }
            table.EnabledUnits = List(country, "enabled").Cast<object?>().OfType<string>().Where(s => s.Length > 0).ToArray();
            return table;
        }

        private static IList List(IDictionary<string, object?> d, string key) => d.TryGetValue(key, out var v) && v is IList l ? l : new List<object?>();

        private static double Num(IDictionary<string, object?> d, string key) =>
            d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is bool) ? Convert.ToDouble(v) : 0;
    }

    /// <summary>Research and its effects, from <c>_unit_OrderUpgrade</c>, <c>_misc_UnitProgressOrderPerformUpgrade</c> and <c>_player_ApplyUpgrade</c>.</summary>
    public sealed partial class World
    {
        /// <summary>
        /// Gives a player a country's upgrades: the ones the records open at the start, and the units it may train.
        /// <paramref name="typeBySid"/> finds a unit or building type of the player's nation (shared, never changed: upgrades work on copies).
        /// </summary>
        public void SetUpgrades(int player, UpgradeTable table, Func<string, UnitType?> typeBySid)
        {
            var pl = Player(player);
            pl.Upgrades = table; pl.TypeBySid = typeBySid;
            pl.UpgradesDone.Clear(); pl.UpgradesDoneTime.Clear(); pl.UpgradesBusy.Clear(); pl.UpgradesEnabled.Clear();
            foreach (var u in table.All) if (u.Enabled) pl.UpgradesEnabled.Add(u.Id);
            pl.EnabledUnits = new HashSet<string>(table.EnabledUnits);
        }

        /// <summary>This player's version of a type: the shared one until an upgrade has changed it.</summary>
        public UnitType TypeFor(UnitType type, int player) =>
            type.Sid.Length > 0 && player >= 0 && player < _players.Count && _players[player].Types.TryGetValue(type.Sid, out var own) ? own : type;

        private static bool SameType(UnitType a, UnitType b) => ReferenceEquals(a, b) || (a.Sid.Length > 0 && a.Sid == b.Sid);

        /// <summary>How many finished buildings of a sid the player has (counter.built).</summary>
        public int BuiltCount(int player, string sid) => _units.Count(u => u.Player == player && !u.Dead && u.Built && u.Type.IsBuilding && u.Type.Sid == sid);

        /// <summary>
        /// <c>_player_CheckAccessControlRequirements</c> and <c>WriteUpgrade</c> for a researchable upgrade: open, not done or under way,
        /// the building it belongs to, its prerequisites met. Prices are checked by <see cref="Research"/>.
        /// </summary>
        public bool CanResearch(Unit building, string upgradeId)
        {
            var pl = Player(building.Player);
            var up = pl.Upgrades?.Get(upgradeId);
            if (up == null || !building.Built || building.Dead || building.Type.Sid != up.Place) return false;
            if (!pl.UpgradesEnabled.Contains(up.Id) || pl.UpgradesDone.Contains(up.Id)) return false;
            if (up.Individual) { if (up.Level != building.UpgLevel + 2) return false; }
            else if (pl.UpgradesBusy.Contains(up.Id)) return false;
            foreach (var req in up.Requires)
            {
                if (pl.Upgrades!.Get(req) != null) { if (!pl.UpgradesDone.Contains(req)) return false; }
                else if (BuiltCount(building.Player, req) <= 0) return false;
            }
            return true;
        }

        /// <summary>Orders an upgrade at a building and charges it now; false when it can't be ordered or the player can't pay.</summary>
        public bool Research(Unit building, string upgradeId)
        {
            if (!CanResearch(building, upgradeId)) return false;
            var pl = Player(building.Player);
            var up = pl.Upgrades!.Get(upgradeId)!;
            if (!pl.CanPay(up.Price)) return false;
            pl.Pay(up.Price);
            AddSpent(up.Kind == UpgradeType.SingleInsideMine ? pl.SpentOnMines : pl.SpentOnUpgrades, up.Price);
            building.Research ??= new Queue<UpgradeType>();
            if (building.Research.Count == 0) building.ResearchWait = ResearchStartDelay;
            building.Research.Enqueue(up);
            if (!up.Individual) pl.UpgradesBusy.Add(up.Id);
            return true;
        }

        /// <summary>Whether the building has research queued.</summary>
        public bool Researching(Unit building) => building.Research != null && building.Research.Count > 0;

        /// <summary>
        /// The head of a building's research queue: progress grows by the time passed over the upgrade's time (<c>delta = deltatime / upgrade.time</c>).
        /// shortcut: the original keeps training and research in one order list, one order at a time; a building here does both at once.
        /// </summary>
        private void StepResearch(Unit b)
        {
            if (b.Research == null || b.Research.Count == 0) return;
            if (b.ResearchWait > 0) { b.ResearchWait -= Dt; return; }
            var up = b.Research.Peek();
            b.ResearchProgress += up.Time > 0 ? Dt / up.Time : 1;
            if (b.ResearchProgress < 1 - 1e-5f) return;   // float steps of Dt / time fall just short of 1
            b.ResearchProgress = 0;
            b.Research.Dequeue();
            b.ResearchWait = ResearchStartDelay;
            ApplyUpgrade(b.Player, up, b);
        }

        /// <summary>Researches and applies an upgrade now, without time or price (scripted starts, tests).</summary>
        public void GrantUpgrade(int player, string upgradeId, Unit? building = null)
        {
            var up = Player(player).Upgrades?.Get(upgradeId) ?? throw new ArgumentException($"no upgrade '{upgradeId}'");
            ApplyUpgrade(player, up, building);
        }

        /// <summary>shortcut: measured research takes 16.8 s (15 runs, 16.6 to 17.0) for an upgrade whose record says 15.625 s. Not found in the scripts; modelled as a wait before progress starts (fitted).</summary>
        public const float ResearchStartDelay = 1.15f;
        private const float MoveStepIntervalMs = 25, TurnStepIntervalMs = 50;   // refunit.prop moveproperty and rotateproperty

        private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        /// <summary>The player's own copy of a unit type, made the first time an upgrade changes it; units of that type already on the map switch to it.</summary>
        private UnitType? Mutable(int player, string sid)
        {
            var pl = Player(player);
            if (pl.Types.TryGetValue(sid, out var own)) return own;
            var shared = pl.TypeBySid?.Invoke(sid);
            if (shared == null) return null;
            own = shared.Fork();
            pl.Types[sid] = own;
            foreach (var u in _units) if (u.Player == player && u.Type.Sid == sid) u.Type = own;
            return own;
        }

        /// <summary><c>_player_ApplyUpgrade</c>, for the upgrade kinds the simulation has something to change.</summary>
        private void ApplyUpgrade(int player, UpgradeType up, Unit? building)
        {
            var pl = Player(player);
            var v = up.Value;
            // shortcut: individual building upgrades (mine/tower levels) have no timeline entry; only player upgrades get timedone
            if (!up.Individual)
            {
                pl.UpgradesDone.Add(up.Id); pl.UpgradesBusy.Remove(up.Id);
                pl.UpgradesDoneTime[up.Id] = Time;
            }
            IEnumerable<UnitType> Types() => up.Sids.Select(s => Mutable(player, s)).Where(t => t != null)!;
            switch (up.Kind)
            {
                case UpgradeType.LifePerc:
                    foreach (var t in Types())
                    {
                        var old = t.MaxHp;
                        foreach (var u in _units) if (u.Player == player && !u.Dead && u.Type == t) u.Hp = Round((u.Hp / (double)old) * (1 + v / 100) * old);
                        t.MaxHp = Round(old * (1 + v / 100));
                    }
                    break;
                case UpgradeType.Damage:
                    foreach (var t in Types()) foreach (var w in t.Weapons.Where(w => up.Kinds.Contains(w.Kind)))
                    { w.DamageStatic += Round(v); w.Damage = (int)Math.Floor((w.DamageInit + w.DamageStatic) * (1 + w.DamagePercent / 100.0)); }
                    break;
                case UpgradeType.DamagePerc:
                    foreach (var t in Types()) foreach (var w in t.Weapons.Where(w => up.Kinds.Contains(w.Kind)))
                    { w.DamagePercent += Round(v); w.Damage = (int)Math.Floor((w.DamageInit + w.DamageStatic) * (1 + w.DamagePercent / 100.0)); }
                    break;
                case UpgradeType.Protection:
                    foreach (var t in Types()) foreach (var k in up.Kinds) if (k >= 0 && k < t.Protection.Length) t.Protection[k] += Round(v);
                    break;
                case UpgradeType.Shield:
                    foreach (var t in Types()) t.Shield += Round(v);
                    break;
                case UpgradeType.EnableUnit:
                    pl.EnabledUnits ??= new HashSet<string>();
                    foreach (var s in up.Sids) pl.EnabledUnits.Add(s);
                    break;
                case UpgradeType.EffectFood: pl.ResEfficiency[PlayerState.Food] += Round(v); break;
                case UpgradeType.EffectFoodPerc: pl.ResEfficiency[PlayerState.Food] = Round(pl.ResEfficiency[PlayerState.Food] + v); break;
                case UpgradeType.EffectWood: pl.ResEfficiency[PlayerState.Wood] += Round(v); break;
                case UpgradeType.EffectWoodPerc: pl.ResEfficiency[PlayerState.Wood] = Round(pl.ResEfficiency[PlayerState.Wood] + v); break;
                case UpgradeType.EffectStone: pl.ResEfficiency[PlayerState.Stone] += Round(v); break;
                case UpgradeType.EffectStonePerc: pl.ResEfficiency[PlayerState.Stone] = Round(pl.ResEfficiency[PlayerState.Stone] + v); break;
                case UpgradeType.PricePerc:
                    foreach (var t in Types())
                        for (var j = 1; j < Math.Min(t.Price.Length, PlayerState.Count); j++) t.Price[j] = Round(t.Price[j] * (1 + up.PricePercent[j] / 100.0));
                    break;
                case UpgradeType.BuildTimePerc:
                    foreach (var t in Types()) t.BuildTime = (float)(t.BuildTime * (1 + v / (100.0 * 100000)));
                    break;
                case UpgradeType.AttPausePerc:
                    if (up.Kinds.Length > 0)
                        foreach (var t in Types()) foreach (var w in t.Weapons.Where(w => w.Kind == up.Kinds[0])) w.Pause = (float)(w.Pause * (1 + v / 100));
                    break;
                case UpgradeType.AttRangePerc:
                    foreach (var t in Types()) foreach (var w in t.Weapons) w.RangeMax = (float)(w.RangeMax * (1 + v / 100));
                    break;
                case UpgradeType.AttDispersionPerc:
                    foreach (var t in Types()) foreach (var w in t.Weapons) w.Dispersion = (float)(w.Dispersion * (1 + v / 100));
                    break;
                case UpgradeType.Healing:
                    foreach (var t in Types())
                        foreach (var u in _units)
                            if (u.Player == player && !u.Dead && u.Type == t && u.Hp < t.MaxHp) u.Hp = Math.Min(t.MaxHp, Round(u.Hp + t.MaxHp * (v / 100)));
                    break;
                case UpgradeType.Geology: pl.Geology = true; break;
                case UpgradeType.Balloon: pl.Balloon = true; break;
                case UpgradeType.SpeedPerc:
                    // the script scales the engine's integer step intervals (move 25 ms, turn 50 ms, refunit.prop) by floor(interval * factor): speed rises by old / new interval
                    foreach (var t in Types())
                    {
                        float Interval(float basis, float factor) => factor == 1 ? basis : (float)Math.Floor(basis * factor);
                        var factor = 1f / (t.SpeedFactor * (1f + (float)v / 100f));
                        t.Speed *= Interval(MoveStepIntervalMs, t.SpeedFactor) / Interval(MoveStepIntervalMs, factor);
                        t.TurnRate *= Interval(TurnStepIntervalMs, t.SpeedFactor) / Interval(TurnStepIntervalMs, factor);
                        t.SpeedFactor = factor;
                    }
                    break;
                case UpgradeType.FieldLifePerc: pl.FieldLife = Round(pl.FieldLife + v); break;
                case UpgradeType.SingleInsideMine:
                    if (building != null) { building.UpgLevel++; building.AddAbsorber += Round(v); }
                    break;
                case UpgradeType.SingleInside:        // ferries carry more; no ferries yet
                case UpgradeType.SingleAttPausePerc:  // towers shoot faster; buildings don't shoot yet
                case UpgradeType.SingleBuildGate:     // gates; no walls yet
                    if (building != null) building.UpgLevel++;
                    break;
                // fishing (no fishing boats yet) changes nothing here
            }
            // links: finishing an upgrade opens the next one in its chain (and re-opens itself when it links to itself)
            foreach (var (from, to) in pl.Upgrades!.Links)
                if (from == up.Id)
                {
                    pl.UpgradesEnabled.Add(to); pl.UpgradesDone.Remove(to);
                    if (to != up.Id) pl.UpgradesDoneTime.Remove(to);
                }
        }

        /// <summary>Gives back the research a destroyed building had queued.</summary>
        private void ReleaseResearch(Unit b)
        {
            if (b.Research == null) return;
            var pl = Player(b.Player);
            foreach (var up in b.Research) pl.UpgradesBusy.Remove(up.Id);
            b.Research.Clear();
        }
    }
}
