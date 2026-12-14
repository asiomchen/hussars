using System;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless.ParityRun
{
    /// <summary>The economy scenarios (gathering, mines, building, training, prices, upkeep) on the real game data. Used by <c>economy</c> and <c>parity-run</c>.</summary>
    public static class EconomyScenarios
    {
        public static UnitType Type(GameData data, string nation, string sid) => BattleRunner.Type(data, nation, sid);

        public static UnitType Peasant(GameData data, string nation)
        {
            var n = Nation(data, nation);
            return Type(data, nation, n.Objects.First(o => !o.IsBuilding && Convert.ToInt32(o.Prop["usage"]) == 23).Sid);   // gc_obj_usage_peasant
        }

        /// <summary>The first building of a gc_obj_usage_*: 1 mill, 4 storehouse, 7 mine.</summary>
        public static UnitType? BuildingByUsage(GameData data, string nation, int usage) =>
            Nation(data, nation).Objects.Where(o => o.IsBuilding && Convert.ToInt32(o.Prop["usage"]) == usage).Select(o => Type(data, nation, o.Sid)).FirstOrDefault();

        public static string ResourceName(int res) => res == PlayerState.Food ? "food" : res == PlayerState.Wood ? "wood" : res == PlayerState.Stone ? "stone" : "gold";

        public static int ResourceByName(string name) => name.ToLowerInvariant() switch
        {
            "food" => PlayerState.Food, "wood" => PlayerState.Wood, "stone" => PlayerState.Stone,
            "gold" => PlayerState.Gold, "iron" => PlayerState.Iron, "coal" => PlayerState.Coal,
            _ => throw new ArgumentException($"unknown resource '{name}'"),
        };

        /// <summary>Gives a player the nation's upgrades from the script records (research, effects, unit unlocks); types are looked up and kept per call.</summary>
        public static UpgradeTable GiveUpgrades(World world, GameData data, string nation, int player)
        {
            var n = Nation(data, nation);
            var table = UpgradeTable.FromScript(n.Country);
            var types = new System.Collections.Generic.Dictionary<string, UnitType?>();
            UnitType? Find(string sid)
            {
                if (types.TryGetValue(sid, out var t)) return t;
                try { t = n.Objects.Any(o => o.Sid == sid) ? Type(data, nation, sid) : null; } catch (ArgumentException) { t = null; }
                return types[sid] = t;
            }
            world.SetUpgrades(player, table, Find);
            return table;
        }

        /// <summary>Peasants gather <paramref name="res"/> from a node <paramref name="dist"/> tiles from the storehouse; food comes from the fields of a mill at the middle, ordered once they have ripened (the original's run starts the peasants at 95 s).</summary>
        public static int Gathered(GameData data, string nation, int res, int peasants, float dist, float minutes, int seed)
        {
            var peasant = Peasant(data, nation);
            var store = BuildingByUsage(data, nation, res == PlayerState.Food ? 1 : 4) ?? throw new ArgumentException("no storehouse type");
            var world = new World(seed);
            var mill = world.Spawn(store, 0, 0, 0);
            world.Player(0).Res[PlayerState.Food] = 1_000_000;   // upkeep never starves them
            ResourceNode node;
            if (res == PlayerState.Food)
            {
                world.SeedFields(mill);
                world.Run(95 * World.TicksPerSecond);
                // the peasants stand 5 tiles left of the mill, ten wide and 0.6 apart, and start on the field nearest them
                node = world.Resources.Where(r => r.IsField && r.Ripe).OrderBy(r => (r.X + 5) * (r.X + 5) + r.Z * r.Z).First();
                for (var i = 0; i < peasants; i++) world.Gather(world.Spawn(peasant, 0, -(5 + i / 10 * 0.6f), (i % 10 - 4.5f) * 0.6f), node);
            }
            else
            {
                node = world.AddResource(res, dist, 0, int.MaxValue);
                for (var i = 0; i < peasants; i++) world.Gather(world.Spawn(peasant, 0, dist - 1, (i - peasants / 2f) * 0.4f), node);
            }
            var before = world.Player(0).Gathered[res];
            world.Run((int)(minutes * 60 * World.TicksPerSecond));
            return world.Player(0).Gathered[res] - before;
        }

        /// <summary>Gold taken by the first mine of the nation with <paramref name="inside"/> peasants working in it.</summary>
        public static int MineIncome(GameData data, string nation, int inside, float minutes, int seed, string mineSid = "")
        {
            var peasant = Peasant(data, nation);
            var mine = mineSid != "" ? Type(data, nation, mineSid) : BuildingByUsage(data, nation, 7) ?? throw new ArgumentException("no mine type");
            var world = new World(seed);
            var m = world.Spawn(mine, 0, 0, 0);
            // the original's runs start the peasants like ParitySetup does: ten wide, 0.6 apart, 5 tiles from the mine
            for (var i = 0; i < inside; i++) world.Enter(world.Spawn(peasant, 0, -(5 + i / 10 * 0.6f), (i % 10 - 4.5f) * 0.6f), m);
            world.Run((int)(minutes * 60 * World.TicksPerSecond));
            return world.Player(0).Gathered.Sum();
        }

        /// <summary>Game-seconds from the first hammer hit to the finished building when <paramref name="count"/> peasants build it, or -1 after three hours.</summary>
        public static double BuildSeconds(GameData data, string nation, UnitType building, int count, int seed)
        {
            var peasant = Peasant(data, nation);
            var world = new World(seed);
            Array.Fill(world.Player(0).Res, 1_000_000);
            var site = world.Found(building, 0, 0, 0)!;
            // the original's runs start the peasants like ParitySetup does: ten wide, 0.6 apart, 3 tiles from the site
            for (var i = 0; i < count; i++) world.Build(world.Spawn(peasant, 0, -(3 + i / 10 * 0.6f), (i % 10 - 4.5f) * 0.6f), site);
            var limit = 3 * 3600 * World.TicksPerSecond;
            var startHp = site.Hp;
            var firstHit = -1.0;   // the original's rows count from the first hammer hit to the finished building
            while (!site.Built && world.Tick < limit)
            {
                world.Step();
                if (firstHit < 0 && site.Hp > startHp) firstHit = world.Time;
            }
            return site.Built ? world.Time - firstHit : -1;
        }

        /// <summary>Game-seconds from ordering one unit at a finished building until it stands on the map (living places free).</summary>
        public static double TrainSeconds(GameData data, string nation, UnitType unit, string producerSid, int seed)
        {
            var world = new World(seed);
            Array.Fill(world.Player(0).Res, 1_000_000);
            var producer = world.Spawn(Type(data, nation, producerSid), 0, 0, 0);
            world.Player(0).Farm = 1000;
            var before = world.Units.Count;
            if (!world.Train(producer, unit)) return -1;
            var limit = 3600 * World.TicksPerSecond;
            while (world.Units.Count == before && world.Tick < limit) world.Step();
            return world.Units.Count > before ? world.Time : -1;
        }

        /// <summary>
        /// An academy upgrade ordered at a built academy of the player (the u_* rows): the value it changes (<paramref name="probe"/>:
        /// <c>eff:wood</c>, <c>damage:SID:SLOT</c>, <c>shield:SID</c>, <c>speed:SID</c> as the script's step interval factor, <c>fieldlife</c>) and the seconds of research.
        /// </summary>
        public static (double Value, double Seconds) Upgraded(GameData data, string nation, string upgradeId, string probe, int seed)
        {
            var world = new World(seed);
            var table = GiveUpgrades(world, data, nation, 0);
            var place = upgradeId.Substring(0, upgradeId.IndexOf('.'));
            var academy = world.Spawn(Type(data, nation, place), 0, 0, 0);
            foreach (var req in table.Get(upgradeId)!.Requires.Where(r => table.Get(r) == null)) world.Spawn(Type(data, nation, req), 0, 10, 0);   // the original's order does not check them, ours does
            for (var r = 1; r < PlayerState.Count; r++) world.Player(0).Res[r] = 1_000_000;
            var parts = probe.Split(':');
            UnitType Of(string sid) => world.TypeFor(Type(data, nation, sid), 0);
            var baseSpeed = parts[0] == "speed" ? Of(parts[1]).Speed : 0;
            if (!world.Research(academy, upgradeId)) throw new InvalidOperationException($"{upgradeId} can't be researched at once");
            var ticks = 0;
            while (!world.Player(0).UpgradesDone.Contains(upgradeId) && ticks < 120 * World.TicksPerSecond) { world.Run(1); ticks++; }
            double value;
            switch (parts[0])
            {
                case "eff": value = world.Player(0).ResEfficiency[ResourceByName(parts[1])]; break;
                case "damage": value = Of(parts[1]).Weapons.First(w => w.Slot == int.Parse(parts[2])).Damage; break;
                case "shield": value = Of(parts[1]).Shield; break;
                case "speed": value = baseSpeed / Of(parts[1]).Speed; break;
                case "fieldlife": value = world.Player(0).FieldLife; break;
                default: throw new ArgumentException($"unknown probe '{probe}'");
            }
            return (value, ticks / (double)World.TicksPerSecond);
        }

        /// <summary>What ordering the next unit costs when the player already has <paramref name="have"/> of that type (price by gc_resource_type_*).</summary>
        public static int[] Price(GameData data, string nation, UnitType unit, int have, int seed)
        {
            var world = new World(seed);
            for (var i = 0; i < have; i++) world.Spawn(unit, 0, i % 20, i / 20);
            return world.Cost(unit, 0);
        }

        /// <summary>Food used by <paramref name="count"/> units standing idle for <paramref name="minutes"/> (the player starts with plenty).</summary>
        public static int FoodUsed(GameData data, string nation, UnitType unit, int count, float minutes, int seed)
        {
            var world = new World(seed);
            for (var i = 0; i < count; i++) world.Spawn(unit, 0, i % 20 * 0.6f, i / 20 * 0.6f);
            world.Player(0).Res[PlayerState.Food] = 1_000_000;
            world.Run((int)(minutes * 60 * World.TicksPerSecond));
            return 1_000_000 - world.Player(0).Res[PlayerState.Food];
        }

        /// <summary>Units that die of hunger in <paramref name="minutes"/> when the player has no food.</summary>
        public static int FamineDeaths(GameData data, string nation, UnitType unit, int count, float minutes, int seed)
        {
            var world = new World(seed);
            for (var i = 0; i < count; i++) world.Spawn(unit, 0, i % 20 * 0.6f, i / 20 * 0.6f);
            world.Run((int)(minutes * 60 * World.TicksPerSecond));
            return world.Units.Count(u => u.Dead);
        }

        private static NationData Nation(GameData data, string nation) =>
            data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}'");
    }
}
