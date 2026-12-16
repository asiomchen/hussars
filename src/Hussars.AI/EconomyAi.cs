using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>
    /// The land economy of the original AI, ported from <c>progresseconomicai.inc</c> (data/scripts/units/global.inc) and run once a second
    /// per player like <c>ProgressAI</c>. Done: the peasant job split (<c>_ai_GainResourcesByPeasants</c> with the wood-era shares of
    /// <c>_ai_ResourcesDistributionScript</c>), food from the fields round the mill (<c>_ai_SendFreePeasantsToGainFood</c>), and the
    /// build order of <c>_ai_BuildHouses</c> as a list of "have N of this role" ideas (<c>_ai_TryUnit</c>) that <c>_ai_ProcessIdeas</c>
    /// works through from the last to the first, at most 12 foundations at a time, with the per-nation food and wood/stone shares; tower production and
    /// per-tower upgrades; the main market trades. Not yet: unit upgrades, ports and the other nations' build-order branches.
    /// </summary>
    // shortcut: foundations go on a golden-angle spiral round the start (the original searches random spots near the centre by topology zone; towers use _ai_GetTowerPos on a line to an enemy start, not this spiral); crews are the nearest idle or wood/stone peasants, 4 per site; no storehouse placement near resources
    public sealed class EconomyAi
    {
        private const int MaxConstructionSites = 12;   // gc_ai_max_construction_sites
        private const int CrewSize = 4;

        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly AiNation _nation;
        private readonly IReadOnlyList<OreSpot> _ores;
        private readonly UnitType _peasant;
        private readonly Dictionary<string, int> _roleOfSid = new Dictionary<string, int>();
        private readonly List<(int Role, int Count)> _ideas = new List<(int, int)>();
        private readonly List<Unit> _sites = new List<Unit>();
        private readonly Dictionary<int, int> _count = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _inProgress = new Dictionary<int, int>();
        private int _next;
        private bool _woodEra;
        private readonly AiDifficulty _difficulty;
        private readonly string _cid;          // the nation's sid prefix (eng, ukr, alg); peasants are shared (peatur is Turkey's and Algeria's), centres are not
        private readonly int _startResources;  // lobby "Starting Resources", 0 = Normal (ai_st_res_normal), 3 = Millions
        private bool _tradeCoalOnce;           // gc_ai_flag_trade_coal_once: reset only at AI init

        public int Player => _player;

        public EconomyAi(World world, int player, (float X, float Z) start, AiNation nation, IReadOnlyList<OreSpot> ores, AiDifficulty difficulty = AiDifficulty.VeryHard, int startResources = 0)
        {
            _world = world; _player = player; _start = start; _nation = nation; _ores = ores; _difficulty = difficulty; _startResources = startResources;
            _peasant = nation.Role(AiRole.Peasant) ?? throw new ArgumentException("the nation has no peasant role");
            _cid = nation.Role(AiRole.Center)?.Sid.Substring(0, 3) ?? _peasant.Sid.Substring(3, 3);   // csid+'cen' (country.script)
            for (var role = 1; role <= 54; role++)
            {
                var t = nation.Role(role);
                if (t != null) _roleOfSid[t.Sid] = role;
            }
        }

        /// <summary>The number of peasants wanted on food (resbalance[food][0], an absolute count) from the peasant count: the wood-era table (Russia and Poland have their own), times 1.3 while the pikemen are not fully upgraded (unit upgrades are not ported, so always).</summary>
        public static int FoodShare(int peasants, string cid = "eng") => (int)Math.Round((cid == "rus" || cid == "pol"
            ? (peasants < 30 ? 16 : peasants < 45 ? 24 : peasants < 85 ? 31 : peasants < 120 ? 40 : 49)
            : (peasants < 30 ? 12 : peasants < 45 ? 21 : peasants < 85 ? 27 : peasants < 120 ? 36 : 45)) * 1.3, MidpointRounding.AwayFromZero);

        /// <summary>The wood era's wood share in percent (stone gets the rest), <c>_ai_ResourcesDistributionScript</c>.</summary>
        public static int WoodShare(string cid, int startResources, int barracks17) => cid switch
        {
            "ukr" => 80,
            "tur" or "alg" => startResources == 0 ? 50 : 75,
            "rus" => barracks17 >= 4 && startResources != 3 ? 60 : 75,
            _ => 60,
        };

        public void Think()
        {
            var pl = _world.Player(_player);
            Enumerate();
            _ideas.Clear();
            BuildHouses(pl);
            ProcessIdeas();
            CrewSites();
            MakeUpgrades();
            if (UpgradeDone("mil.1")) RequestUnitsProduction(pl);
            else if (Peasants().Count < 25 && TimeFromStart < 4) Produce(AiRole.Peasant, 1);   // the special boost for the start
            DoTrade(pl);
            GainResources(pl);
            FillMines();
            ProgressTowerUpgrades();
            RepairHouses();
        }

        // ---- _ai_EnumUnits: units per role, foundations included ----

        private void Enumerate()
        {
            _count.Clear(); _inProgress.Clear();
            _sites.RemoveAll(s => s.Dead || s.Built);
            foreach (var u in _world.Units)
            {
                if (u.Player != _player || u.Dead || !_roleOfSid.TryGetValue(u.Type.Sid, out var role)) continue;
                _count[role] = Count(role) + 1;
            }
            foreach (var s in _sites)
                if (_roleOfSid.TryGetValue(s.Type.Sid, out var role)) _inProgress[role] = _inProgress.GetValueOrDefault(role) + 1;
        }

        private int Count(int role) => _count.GetValueOrDefault(role);

        // ---- _ai_TryUnit ----

        /// <summary>An idea to build up to <paramref name="count"/> of a role: it needs the role to exist, the price in hand and the required buildings standing.</summary>
        private void Try(int role, int count)
        {
            var type = _nation.Role(role);
            if (type == null || count == 0 || !type.IsBuilding) return;
            if (!_world.Player(_player).CanPay(_world.Cost(type, _player))) return;
            foreach (var req in _nation.Requires(type.Sid))
                if (_world.BuiltCount(_player, req) <= 0) return;
            var busy = _inProgress.GetValueOrDefault(role);
            var open = role == AiRole.House ? busy < 3 : Count(role) + busy < count;
            if (open) _ideas.Add((role, count));
        }

        private int TimeFromStart => (int)(_world.Time / 60);   // _ai_GetTimeFromStart, in minutes

        // ---- _ai_BuildHouses (wood era, land map, the AI's own settings) ----

        private void BuildHouses(PlayerState pl)
        {
            var centres = Count(AiRole.Center);
            if (Count(AiRole.Mill) > 0) _woodEra = true;
            if (!_woodEra)
            {
                if (Count(AiRole.Mill) == 0) Try(AiRole.Mill, 1);
                Try(AiRole.Center, centres == 0 ? 1 : 2);
                return;
            }
            Try(AiRole.Mill, 1);
            Try(AiRole.Center, centres == 0 ? 1 : 2);
            Try(AiRole.Market, 1);
            Try(AiRole.Mill, 1);
            Try(AiRole.Smith, 1);
            var peas = Peasants();
            int onFood = peas.Count(u => u.GatheringType == PlayerState.Food), onWood = peas.Count(u => u.GatheringType == PlayerState.Wood), onStone = peas.Count(u => u.GatheringType == PlayerState.Stone);
            var canMine = BuildMines(onFood, onWood, onStone);
            if (onFood > 20 && centres >= 2 && canMine) { TryMine(AiRole.MineGold, 2); TryMine(AiRole.MineIron, 1); }
            if (Count(AiRole.Barracks17) >= 1 && canMine)
            {
                TryMine(AiRole.MineGold, 2);                       // the original's gold, iron and coal tests are always true
                TryMine(AiRole.MineIron, 1);
                if (Count(AiRole.MineIron) >= 1) TryMine(AiRole.MineCoal, 1); else TryMine(AiRole.MineIron, 1);
            }
            if (centres >= 3) Try(AiRole.Barracks17, 3);
            else if (centres >= 2) Try(AiRole.Barracks17, 2);
            else if (!pl.CanPay(_world.Cost(_nation.Role(AiRole.Center)!, _player))) Try(AiRole.Barracks17, 2);
            else Try(AiRole.Barracks17, 1);
            if (centres >= 2) Try(AiRole.Center, 5);
            if (centres >= 2) Try(AiRole.Barracks17, 8);   // _ai_BuildBarracks17 holds for the European nations
            if (Count(AiRole.Barracks18) >= 5) { Try(AiRole.Barracks17, 3); Try(AiRole.Center, 6); }
            if (Count(AiRole.Barracks17) >= 2 && centres >= 2) Try(AiRole.Academy, 1);
            if (Count(AiRole.Barracks17) >= 2 && centres >= 2 && Count(AiRole.Academy) > 0)
            {
                Try(AiRole.DipCenter, 1);
                var dip = _nation.Role(AiRole.DipCenter);
                if (Count(AiRole.DipCenter) > 0 || dip == null)
                {
                    Try(AiRole.Stable, 1);
                    Try(AiRole.Stable, 4);
                    Try(AiRole.ArtDepot, 2);
                    Try(AiRole.Temple, 1);
                }
            }
            var onWoodStone = Peasants().Count(u => u.GatheringType == PlayerState.Wood || u.GatheringType == PlayerState.Stone);
            var wantStores = Math.Min(25, onWoodStone / 25);
            if (wantStores > 0) { if (Count(AiRole.Store) < wantStores && _inProgress.GetValueOrDefault(AiRole.Store) == 0) Try(AiRole.Store, Count(AiRole.Store) + 1); }
            else Try(AiRole.Store, 1);
            if (TimeFromStart > 3 && centres > 0 && pl.Farm - pl.FarmUsed < 20) Try(AiRole.House, 400);
            if (centres >= 3 && canMine)
            {
                var stables = Count(AiRole.Stable) > 1;
                TryMine(AiRole.MineGold, stables ? 7 : 5); TryMine(AiRole.MineIron, stables ? 6 : 4); TryMine(AiRole.MineCoal, stables ? 6 : 4);
            }
            else if (Count(AiRole.Academy) > 0 && onWood + onStone > 25 && canMine) { TryMine(AiRole.MineGold, 3); TryMine(AiRole.MineIron, 3); TryMine(AiRole.MineCoal, 3); }
            if (Count(AiRole.ArtDepot) > 0) Try(AiRole.Mill, 2);
            if (pl.Famine) { Try(AiRole.Market, 1); Try(AiRole.Store, 1); }
            if (_difficulty > AiDifficulty.Easy && Count(AiRole.Academy) > 0)   // bprogressWar is always on in this port
            {
                var peasantCount = Peasants().Count;
                var want = peasantCount >= 50 && peasantCount <= 75 ? 1 : Math.Min(3, peasantCount / 75);
                if (want > 0) Try(AiRole.Tower, Math.Min(want, Count(AiRole.Tower) + 1));
            }
            var iron = pl.Res[PlayerState.Iron];
            var depots = Count(AiRole.ArtDepot);
            if (iron < 200000 && depots >= 7) Try(AiRole.ArtDepot, 8);
            else if (iron < 150000 && depots >= 6) Try(AiRole.ArtDepot, 7);
            else if (iron < 100000 && depots >= 5) Try(AiRole.ArtDepot, 6);
            else if (iron < 50000 && depots >= 4) Try(AiRole.ArtDepot, 5);
            else if (iron < 20000) Try(AiRole.ArtDepot, 4);
            else if (iron < 9000) Try(AiRole.ArtDepot, 3);
        }


        // ---- _ai_TryUnit for units and _ai_ProduceUnits ----

        /// <summary>Orders <paramref name="count"/> of a unit role at the buildings that train it, minus what is queued already; nothing unless the whole batch is affordable.</summary>
        private void Produce(int role, int count)
        {
            var type = _nation.Role(role);
            if (type == null || type.IsBuilding || count <= 0) return;
            var producerSid = _nation.ProducerOf(type.Sid);
            if (producerSid == null) return;
            foreach (var req in _nation.Requires(type.Sid))
                if (_world.BuiltCount(_player, req) <= 0) return;
            var pl = _world.Player(_player);
            var price = _world.Cost(type, _player);
            var batch = new int[price.Length];
            for (var i = 0; i < price.Length; i++) batch[i] = price[i] * count;
            if (!pl.CanPay(batch)) return;
            var producers = _world.Units.Where(u => u.Player == _player && !u.Dead && u.Built && u.Type.Sid == producerSid).ToList();
            if (producers.Count == 0) return;
            var inProduce = producers.Sum(p => p.Queued(type.Sid));
            count -= inProduce;
            if (count <= 0 || inProduce >= producers.Count) return;
            for (var k = 0; k < count; k++)
                if (!_world.Train(producers[k % producers.Count], type)) break;
        }

        /// <summary>_ai_RequestUnitsProduction for the 17th-century European nations: peasants, a priest, the infantry mix, reiters, artillery and officer/drummer demand. No upgrades, no mercenaries (the original's gold tests never hold).</summary>
        private void RequestUnitsProduction(PlayerState pl)
        {
            var centres = Count(AiRole.Center);
            if (Peasants().Count < 400) Produce(AiRole.Peasant, Math.Max(1, 1));
            if (Count(AiRole.Temple) > 0) Produce(AiRole.Priest, Count(AiRole.Priest) < 1 ? 1 : 0);
            var pikemen = Count(AiRole.Infantry17);
            var barCount = Count(AiRole.Barracks17) * 2;
            if (_cid == "ukr") Produce(AiRole.Musketeer17, barCount);   // Ukrainian infantry: serdiuks only (its musk17 unit upgrades and quickshot1 are not ported)
            else if (_cid == "alg")
            {
                // Algeria: its infantry17 (light infantry) and archers up to a third of the population; shortcut: land maps only (a fifth on water maps), and the uniq_inf17 strategy roll is not ported
                Produce(AiRole.Infantry17, barCount);
                if (Count(AiRole.Archer) < pl.FarmUsed / 3) Produce(AiRole.Archer, barCount);
            }
            else if (pikemen >= 36 * 4)
            {
                if (pikemen <= 36 * 7 + 120) { Produce(AiRole.Musketeer17, 1); Produce(AiRole.Infantry17, barCount); }
                else Produce(AiRole.Musketeer17, barCount);
            }
            else Produce(AiRole.Infantry17, barCount);
            Produce(AiRole.Reitar, Count(AiRole.Stable) * 2);

            var depots = Count(AiRole.ArtDepot);
            if (depots > 1)
            {
                // easy (lobby "Normal"): half the cannon, no howitzers or mortars (progresseconomicai.inc 2349-2358)
                var easy = _difficulty == AiDifficulty.Easy;
                var cannonWanted = Math.Clamp(depots * 6, 6, 30) / (easy ? 2 : 1);
                var howitzerWanted = easy ? 0 : Math.Clamp(depots * 2, 2, 8);
                var mortarWanted = easy ? 0 : Math.Clamp(depots * 8, 8, 40);
                if (Count(AiRole.Mortar) < mortarWanted) Produce(AiRole.Mortar, Math.Max(Math.Min(depots, mortarWanted - Count(AiRole.Mortar)), 0));
                if (Count(AiRole.Cannon) < cannonWanted) Produce(AiRole.Cannon, Math.Max(Math.Min(depots * 2, cannonWanted - Count(AiRole.Cannon)), 0));
                if (Count(AiRole.Howitzer) < howitzerWanted) Produce(AiRole.Howitzer, Math.Max(Math.Min(2, howitzerWanted - Count(AiRole.Howitzer)), 0));
            }

            // shortcut: the original's gold gate on officer production is not ported; running after the fighting units keeps officers from starving them
            if (_cid != "ukr" && Count(AiRole.Academy) > 0)
            {
                var pikemen17 = Count(AiRole.Infantry17);
                var want17 = pikemen17 / 36;
                if (want17 == 0 && pikemen17 > 28) want17 = 1;
                RequestOfficers(want17, AiRole.Drummer17, AiRole.Officer17);
                RequestOfficers(Count(AiRole.Pikeman18) / 36, AiRole.Drummer18, AiRole.Officer18);
            }
        }

        /// <summary>drummer then officer up to the demand (_ai_RequestUnitsProduction 2104-2135), only where the nation has both roles.</summary>
        private void RequestOfficers(int want, int drummerRole, int officerRole)
        {
            if (want <= 0 || _nation.Role(drummerRole) == null || _nation.Role(officerRole) == null) return;
            if (Count(drummerRole) < want) Produce(drummerRole, want - Count(drummerRole));
            if (Count(officerRole) < want) Produce(officerRole, want - Count(officerRole));
        }


        // ---- _ai_TryUpgrade / _ai_MakeUpgrades (the ungated economy upgrades) ----

        private string UpgradeId(string baseSid) => (baseSid.StartsWith("mil.", StringComparison.Ordinal) ? CommonName() : _cid) + baseSid;   // "@%com%mil.1" → eurmil.1, rusmil.1 or turmil.1; the rest take the nation's prefix (engcen → eng)

        /// <summary><c>_ai_GetCommonNationName</c>: the prefix of the upgrades shared by a group of nations (the mill's food140).</summary>
        private string CommonName() => _cid switch { "rus" or "ukr" => "rus", "tur" or "alg" => "tur", _ => "eur" };

        private bool UpgradeDone(string baseSid) => _world.Player(_player).UpgradesDone.Contains(UpgradeId(baseSid));

        private void TryUpgrade(string baseSid)
        {
            var id = UpgradeId(baseSid);
            var pl = _world.Player(_player);
            if (pl.Upgrades?.Get(id) == null || pl.UpgradesDone.Contains(id) || pl.UpgradesBusy.Contains(id)) return;
            var place = pl.Upgrades.Get(id)!.Place;
            foreach (var b in _world.Units)
                if (b.Player == _player && !b.Dead && b.Built && b.Type.Sid == place && _world.CanResearch(b, id)) { _world.Research(b, id); return; }
        }

        private void MakeUpgrades()
        {
            TryUpgrade("mil.1");
            var done140 = UpgradeDone("mil.1");
            if (Count(AiRole.Barracks17) >= 1 && done140) TryUpgrade("bla.1");
            if (Count(AiRole.Academy) > 0)
            {
                TryUpgrade("aca.1");
                TryUpgrade(UpgradeDone("aca.2") ? "aca.3" : "aca.2");
                if (_difficulty > AiDifficulty.Normal) TryUpgrade("aca.9");    // bricks1
                TryUpgrade("bla.2");    // bricks2
                if (_difficulty > AiDifficulty.Easy) TryUpgrade("aca.11");   // fort (the original also skips Ukraine; only England plays here)
                // not yet: the ones gated by unit upgrade levels (fields, wood, horse, stone, armour, artillery)
            }
        }

        // ---- _ai_ProgressTowersUpgrades: difficulty caps, and stone200 (aca.24) opens levels above 2 ----

        private void ProgressTowerUpgrades()
        {
            var type = _nation.Role(AiRole.Tower);
            var pl = _world.Player(_player);
            if (type == null || pl.Upgrades == null) return;
            // easy 2, normal 3, hard 4, veryhard/impossible 5 (progress towers_upgrade max level)
            var maxLevel = _difficulty switch
            {
                AiDifficulty.Easy => 2,
                AiDifficulty.Normal => 3,
                AiDifficulty.Hard => 4,
                _ => 5,
            };
            if (!UpgradeDone("aca.24")) maxLevel = Math.Min(maxLevel, 2);
            foreach (var tower in _world.Units)
            {
                if (tower.Player != _player || tower.Dead || !tower.Built || tower.Type.Sid != type.Sid || _world.Researching(tower)) continue;
                UpgradeType? next = null;
                foreach (var up in pl.Upgrades.All)
                    if (up.Individual && up.Place == tower.Type.Sid && up.Level <= maxLevel && _world.CanResearch(tower, up.Id) &&
                        (next == null || up.Level < next.Level)) next = up;
                if (next != null) _world.Research(tower, next.Id);
            }
        }

        // ---- _ai_DoTrade: the main market rules; the regional and >15 min blocks are noted as not yet ----

        // shortcut: no Europe pre-century/water trades, no Ukraine/Turkey/Algeria upgrade trades, no >15 min reserve-target 5k trades or stone200k weighted trade, no early-millions 10 min block; only startResources 0 and 1 get the one-time trade
        private void DoTrade(PlayerState pl)
        {
            if (_startResources == 3 && TimeFromStart < 30) return;   // millions waits 30 minutes
            if (!_world.Units.Any(u => u.Player == _player && !u.Dead && u.Built && u.Type.BMarket)) return;

            if (!_tradeCoalOnce && (_startResources == 0 || _startResources == 1))
            {
                var sold = 0;
                if (_startResources == 0)
                    sold = _world.MarketTrade(_player, PlayerState.Coal, PlayerState.Food, _cid == "ukr" ? 500 : 1000);
                else if (_cid == "ukr")
                    sold = _world.MarketTrade(_player, PlayerState.Gold, PlayerState.Wood, 2500);
                else
                {
                    sold += _world.MarketTrade(_player, PlayerState.Coal, PlayerState.Wood, 3000);
                    sold += _world.MarketTrade(_player, PlayerState.Coal, PlayerState.Stone, 1500);
                    if (_cid == "rus" || _cid == "alg") sold += _world.MarketTrade(_player, PlayerState.Gold, PlayerState.Food, 1500);
                }
                if (sold > 0) _tradeCoalOnce = true;
            }

            // reserve trades: sell only surplus above the reserve while gold is short
            if (_cid != "ukr" && pl.Res[PlayerState.Stone] > 220000 && pl.Res[PlayerState.Gold] < 100000)
                _world.MarketTrade(_player, PlayerState.Stone, PlayerState.Gold, 220000);
            if (pl.Res[PlayerState.Gold] < 50000)
            {
                if (pl.Res[PlayerState.Wood] > 300000) _world.MarketTrade(_player, PlayerState.Wood, PlayerState.Gold, 200000);
                if (pl.Res[PlayerState.Food] > 300000) _world.MarketTrade(_player, PlayerState.Food, PlayerState.Gold, 200000);
            }
            if (pl.Res[PlayerState.Food] < 5000)
            {
                if (pl.Res[PlayerState.Wood] > 0) _world.MarketTrade(_player, PlayerState.Wood, PlayerState.Food, 5000);
                if (pl.Res[PlayerState.Food] < 5000 && pl.Res[PlayerState.Stone] > 0)
                    _world.MarketTrade(_player, PlayerState.Stone, PlayerState.Food, 5000);
            }
            if (pl.Res[PlayerState.Food] < 100)
            {
                var bestRes = 0;
                var best = 0;
                for (var r = PlayerState.Wood; r <= PlayerState.Coal; r++)
                    if (pl.Res[r] > best) { best = pl.Res[r]; bestRes = r; }
                if (bestRes != 0) _world.MarketTrade(_player, bestRes, PlayerState.Food, best / 3);
            }
        }

        // ---- _ai_TryMine / _ai_FillMines ----

        private bool BuildMines(int onFood, int onWood, int onStone) => UpgradeDone("mil.1") && onFood > 11 && onWood + onStone > 0 && onWood > 0 && onStone > 0;

        private void TryMine(int role, int count)
        {
            var type = _nation.Role(role);
            if (type == null || !type.IsBuilding) return;
            var resType = role == AiRole.MineGold ? PlayerState.Gold : role == AiRole.MineIron ? PlayerState.Iron : PlayerState.Coal;
            if (Count(role) + _inProgress.GetValueOrDefault(role) >= count) return;
            if (!_world.Player(_player).CanPay(_world.Cost(type, _player))) return;
            foreach (var req in _nation.Requires(type.Sid))
                if (_world.BuiltCount(_player, req) <= 0) return;
            OreSpot? best = null;
            var bestD = float.MaxValue;
            foreach (var o in _ores)
            {
                if (o.Type != resType) continue;
                if (_world.Units.Any(b => b.Type.IsBuilding && !b.Dead && Math.Abs(b.X - o.X) < 3 && Math.Abs(b.Z - o.Z) < 3)) continue;   // taken
                var d = Dist(o.X, o.Z, _start.X, _start.Z);
                if (d < bestD) { bestD = d; best = o; }
            }
            if (best == null) return;
            var site = _world.Found(type, _player, best.X, best.Z);
            if (site != null) { _sites.Add(site); _inProgress[role] = _inProgress.GetValueOrDefault(role) + 1; }
        }

        private void FillMines()
        {
            var peasants = Peasants();
            var free = peasants.Where(u => u.Idle).ToList();
            foreach (var mine in _world.Units.Where(u => u.Player == _player && !u.Dead && u.Built && u.Type.Usage == 7 /* gc_obj_usage_mine */))
            {
                var missing = mine.Type.PeasantAbsorber + mine.AddAbsorber - peasants.Count(p => p.MineSite == mine) - mine.InsideCount;
                if (missing <= 0) continue;
                // shortcut: the original also takes wood and stone gatherers near the centre; here at least half of the peasants not on food stay on wood and stone, or the wood runs out and nothing more gets built
                var gatherers = peasants.Where(p => (p.GatheringType == PlayerState.Wood || p.GatheringType == PlayerState.Stone) && Dist(p.X, p.Z, _start.X, _start.Z) < 25).ToList();
                var inside = _world.Units.Where(m => m.Player == _player && !m.Dead && m.Type.Usage == 7).Sum(m => m.InsideCount);
                var keep = (peasants.Count(p => p.GatheringType == PlayerState.Wood || p.GatheringType == PlayerState.Stone) + peasants.Count(p => p.MineSite != null) + inside) * 3 / 5;   // the peasants inside mines count too: 60 % of the non-food peasants stay on wood and stone
                var spare = Math.Max(0, gatherers.Count - keep);
                var pool = free.Concat(gatherers.Take(spare)).Take(missing).ToList();
                foreach (var u in pool) { _world.Enter(u, mine); free.Remove(u); }
            }
        }

        // ---- _ai_RepairHouses: send nearby wood and stone peasants to crew damaged finished buildings ----

        private const float MaxRepairDist = 150;

        private void RepairHouses()
        {
            // shortcut: the original also requires the building on the player's island (_misc_IsCorrectIslandPosition) and skips essential units in the fallback; the sim has no island map or essential tag for the AI
            foreach (var b in _world.Units.Where(u => u.Player == _player && u.Type.IsBuilding && !u.Dead && u.Built && u.Hp < u.Type.MaxHp).ToList())
            {
                if (Dist(b.X, b.Z, _start.X, _start.Z) >= MaxRepairDist) continue;
                var peasants = Peasants();
                var crew = peasants.Count(p => p.BuildSite == b || p.RepairSite == b);
                // _unit_CalcBuilderPoints fills BuilderPoints when missing; an empty array means 0 points, and max(5, 0) still asks for 5
                var req = Math.Max(5, b.Type.BuilderPoints.Length / 3) - crew;
                if (req <= 0) continue;
                // no food peasants and no squad members are taken; the fallback round the centre searches the same pool
                var gatherers = peasants.Where(p => (p.GatheringType == PlayerState.Wood || p.GatheringType == PlayerState.Stone) && p.Squad == null).ToList();
                var picked = gatherers.Where(p => Dist(p.X, p.Z, b.X, b.Z) <= 25).Take(req).ToList();
                if (picked.Count == 0)
                    picked = gatherers.Where(p => Dist(p.X, p.Z, _start.X, _start.Z) <= 25).Take(req).ToList();
                foreach (var p in picked) _world.Repair(p, b);
            }
        }

        // ---- _ai_ProcessIdeas: from the last idea to the first, one new foundation per idea while a construction site is free ----

        private void ProcessIdeas()
        {
            for (var i = _ideas.Count - 1; i >= 0; i--)
            {
                if (_sites.Count >= MaxConstructionSites) break;
                var (role, count) = _ideas[i];
                var type = _nation.Role(role)!;
                // an idea can be a duplicate of one taken this second: ask again with the counts so far
                var busy = _inProgress.GetValueOrDefault(role);
                if (role == AiRole.House ? busy >= 3 : Count(role) + busy >= count) continue;
                var site = Place(type, role == AiRole.Center ? 0 : 1 + _next++ % 24);
                if (site != null) _inProgress[role] = busy + 1;
            }
        }

        private Unit? Place(UnitType type, int slot)
        {
            for (var k = slot; k < slot + 24; k++)
            {
                var angle = k * 2.4;
                var r = k == 0 ? 0 : 6 + 2 * Math.Sqrt(k);
                float x = _start.X + (float)(r * Math.Cos(angle)), z = _start.Z + (float)(r * Math.Sin(angle));
                if (_world.Grid != null && _world.Grid.Blocked(x, z)) continue;
                if (_world.Units.Any(b => b.Type.IsBuilding && !b.Dead && Math.Abs(b.X - x) < 4 && Math.Abs(b.Z - z) < 4)) continue;
                var site = _world.Found(type, _player, x, z);
                if (site != null) _sites.Add(site);
                return site;
            }
            return null;
        }

        // ---- _ai_CallPeasantsToBuildProject ----

        private void CrewSites()
        {
            var peasants = Peasants();
            foreach (var site in _sites)
            {
                var crew = peasants.Count(u => u.BuildSite == site);
                if (crew >= CrewSize) continue;
                var pool = peasants.Where(u => u.BuildSite == null && (u.Idle || u.GatheringType == PlayerState.Wood || u.GatheringType == PlayerState.Stone))
                    .OrderBy(u => (u.Idle ? 0 : 1000) + Dist(u.X, u.Z, site.X, site.Z));
                foreach (var u in pool.Take(CrewSize - crew)) _world.Build(u, site);
            }
        }

        // ---- _ai_GainResourcesByPeasants ----

        private List<Unit> Peasants() => _world.Units.Where(u => u.Player == _player && !u.Dead && u.Type.Sid == _peasant.Sid).ToList();

        private void GainResources(PlayerState pl)
        {
            var peasants = Peasants();
            int onFood = 0, onWood = 0, onStone = 0;
            foreach (var u in peasants)
            {
                if (u.GatheringType == PlayerState.Food) onFood++;
                else if (u.GatheringType == PlayerState.Wood) onWood++;
                else if (u.GatheringType == PlayerState.Stone) onStone++;
            }
            var free = peasants.Where(u => u.Idle).ToList();
            var requiredFood = FoodShare(peasants.Count, _cid) + pl.FarmUsed / 350 * 5;
            var mill = _world.Units.FirstOrDefault(u => u.Player == _player && !u.Dead && u.Built && u.Type.Usage == 1);
            if (mill != null && (onFood < requiredFood || pl.Famine))
            {
                var fields = _world.Resources.Where(r => r.IsField && r.Ripe && Dist(r.X, r.Z, mill.X, mill.Z) < 30).ToList();
                if (fields.Count > 0)
                {
                    var want = Math.Max(requiredFood - onFood, pl.Famine ? 1 : 0);
                    foreach (var u in free.Take(want)) _world.Gather(u, fields[(u.Id + onFood) % fields.Count]);
                    var sent = Math.Min(want, free.Count);
                    free = free.Skip(sent).ToList();
                    onFood += sent;
                    // critical: when still short of food, move wood and stone peasants over, keeping 4 on wood and stone
                    if (onFood < requiredFood || pl.Famine)
                    {
                        var movable = peasants.Where(u => u.GatheringType != 0 && u.GatheringType != PlayerState.Food).ToList();
                        var move = Math.Min(Math.Max(requiredFood - onFood, 0), Math.Max(movable.Count - 4, 0));
                        foreach (var u in movable.Take(move)) _world.Gather(u, fields[(u.Id + onFood) % fields.Count]);
                    }
                }
            }
            if (free.Count == 0) return;
            var woodShare = WoodShare(_cid, _startResources, Count(AiRole.Barracks17));
            var stoneShare = 100 - woodShare;
            var total = onWood + onStone + free.Count;
            var newWood = total * woodShare / 100;
            var newStone = total * stoneShare / 100;
            if (newWood > onWood) Send(free, Math.Min(newWood - onWood, 10), PlayerState.Wood);
            if (newStone > onStone) Send(free, Math.Min(newStone - onStone, 10), PlayerState.Stone);
            if (free.Count > 0) Send(free, Math.Min(free.Count, 2), PlayerState.Wood);
        }

        private void Send(List<Unit> free, int count, int type)
        {
            var node = Nearest(type);
            if (node == null) return;
            foreach (var u in free.Take(count)) _world.Gather(u, node);
            free.RemoveRange(0, Math.Min(count, free.Count));
        }

        private static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        private ResourceNode? Nearest(int type)
        {
            ResourceNode? best = null;
            var bestD = float.MaxValue;
            foreach (var r in _world.Resources)
            {
                if (r.Gone || r.Type != type || r.IsField) continue;
                float dx = r.X - _start.X, dz = r.Z - _start.Z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }
    }
}
