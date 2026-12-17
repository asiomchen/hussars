#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Sim;
using Hussars.Skirmish;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>The unit panel: production, upgrades, build list, market, squads and stats (docs/ui/unitpanel.md).</summary>
    public sealed partial class SkirmishInput
    {
        // ---- the unit panel, laid out like the original's (docs/ui/unitpanel.md) ----

        private static readonly Color Brown = new Color(1f, 225 / 255f, 185 / 255f, 1);
        private GUIStyle _name = null!, _num = null!, _numRight = null!, _tip = null!, _marketLabel = null!, _marketText = null!;
        private GUIStyle? _green, _order;
        private int _marketSell = 1, _marketBuy = 2, _marketAmount = 0;
        // market grid order (food, wood, stone, iron, coal, gold), number values and their cells (docs/ui/unitpanel.md)
        private static readonly int[] MarketResOrder = { 1, 2, 3, 5, 6, 4 };
        private static readonly int[] MarketNumValues = { 10, -10, 100, -100, 1000, -1000, 10000, -10000 };
        private static readonly (int X, int Y)[] MarketNumCells = { (3, 0), (2, 0), (3, 2), (2, 2), (6, 0), (5, 0), (6, 2), (5, 2) };

        private sealed class PanelButton
        {
            public string Text = "";
            public float Alpha = 1f;
            public float Orange;     // market selection mask
            public float Mask;
            public float Mask2;
            public System.Action? Click;
            public System.Func<bool, bool, bool, bool, string>? ClickMod;
            public UiIcons.Icon? Icon;
            public string Corner = "";
            public int CornerMode;   // 0 = old bottom-right brown count, 1 = green top-left queue count, 2 = green bottom-left order index
            public bool Infinity;
            public float Progress;
            public bool ShowProgress;
            public string Tip = "";
        }

        private void Rectangle(Rect r, Color c, float w = 2)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(new Rect(r.xMin, r.yMin, r.width, w), _white);
            GUI.DrawTexture(new Rect(r.xMin, r.yMax - w, r.width, w), _white);
            GUI.DrawTexture(new Rect(r.xMin, r.yMin, w, r.height), _white);
            GUI.DrawTexture(new Rect(r.xMax - w, r.yMin, w, r.height), _white);
            GUI.color = old;
        }

        private string Price(UnitType type)
        {
            var cost = _game.World.Cost(type, Human);
            var parts = new List<string>();
            for (var i = 1; i < cost.Length && i < ResourceLetters.Length; i++) if (cost[i] > 0) parts.Add(ResourceLetters[i] + cost[i]);
            return string.Join(" ", parts);
        }

        private string ResName(int i) => _game.Types.Text("gui", "restype." + i, ResourceLetters[i]);

        /// <summary>Price line of a tooltip: resource names white, values orange, or red when the player cannot pay (docs/ui/unitpanel.md).</summary>
        private string PriceLine(int[] cost, PlayerState pl)
        {
            var parts = new List<string>();
            for (var i = 1; i < cost.Length && i <= 6; i++)
                if (cost[i] > 0) parts.Add($"{ResName(i)}: <color=#{(pl.Res[i] >= cost[i] ? "FFAA00" : "FF0000")}>{cost[i]}</color>");
            return parts.Count > 0 ? "\n  " + string.Join("   ", parts) : "";
        }

        private string TimeLine(UnitType type)
        {
            // shortcut: the imported buildtime rounded (the original tooltip for buildings computes it from gc_buildtime_progressperhit and constants, docs/ui/text.md)
            var label = _game.Types.Text("gui", "unitpanel.hint.time", "Time");
            var seconds = type.IsBuilding ? Mathf.RoundToInt(type.BuildTime).ToString() : type.BuildTime.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return $"\n  {label}: <color=#FFAA00>{seconds}</color>";
        }

        /// <summary>Produce / build tooltip: name, hotkey-less price, time, description and missing prerequisites (shortcut: no build hotkey yet).</summary>
        private string ProduceTip(UnitType type, PlayerState pl, bool reqsOk, bool productionHint = false)
        {
            var tip = $"<size=15><color=#FFFFFF>{_game.Types.DisplayName(type.Sid)}</color></size>" + PriceLine(_game.World.Cost(type, Human), pl) + TimeLine(type);
            var desc = _game.Types.Description(type.Sid, type.Farm);
            if (desc.Length > 0) tip += $"\n   <color=#ACACAC>{desc}</color>";
            if (productionHint) tip += "\n<color=#ACACAC>Left: 1  Shift: 5  Ctrl: infinite  Ctrl+Alt: 100  Right-click: cancel</color>";
            if (!reqsOk) tip += "\n<color=#FF0000>Requires: " + string.Join(", ", _game.Types.RequirementsOf(type.Sid).Select(r => _game.Types.DisplayName(r))) + "</color>";
            return tip;
        }

        private string UpgradeTip(UpgradeType up, PlayerState pl, bool reqsOk)
        {
            var tip = $"<size=14><color=#FFFFFF>{_game.Types.UpgradeName(up.Id, up.Value)}</color></size>" + PriceLine(up.Price, pl);
            if (!reqsOk && up.Requires.Length > 0)
            {
                var names = new List<string>();
                foreach (var r in up.Requires)
                {
                    var reqUp = pl.Upgrades?.Get(r);
                    names.Add(reqUp != null ? _game.Types.UpgradeName(r, reqUp.Value) : _game.Types.DisplayName(r));
                }
                tip += "\n<color=#FF0000>Requires: " + string.Join(", ", names) + "</color>";
            }
            return tip;
        }

        private void Sprite(string name, Rect dest, float cropW = -1, float alpha = 1)
        {
            if (!_icons.TryGet(name, out var ic)) return;
            var uv = ic.Uv;
            if (cropW >= 0 && cropW < dest.width) { uv.width *= cropW / dest.width; dest.width = cropW; }
            var old = GUI.color;
            GUI.color = new Color(1, 1, 1, alpha);
            GUI.DrawTextureWithTexCoords(dest, ic.Texture, uv);
            GUI.color = old;
        }

        private void Text(Rect r, string text, GUIStyle style)
        {
            var old = style.normal.textColor;
            style.normal.textColor = Color.black;
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, style);
            style.normal.textColor = old;
            GUI.Label(r, text, style);
        }

        private bool RequirementsMet(string[] requirements)
        {
            var pl = _game.World.Player(Human);
            return requirements.All(r => _game.World.BuiltCount(Human, r) > 0 || pl.UpgradesDone.Contains(r));
        }

        private bool UpgradeRequirementsMet(Unit building, UpgradeType up)
        {
            if (up.Individual && up.Level != building.UpgLevel + 2) return false;
            var pl = _game.World.Player(Human);
            foreach (var req in up.Requires)
            {
                var reqUp = pl.Upgrades?.Get(req);
                if (reqUp != null) { if (!pl.UpgradesDone.Contains(req)) return false; }
                else if (_game.World.BuiltCount(Human, req) <= 0) return false;
            }
            return true;
        }

        private void NotEnoughResources(int[] cost, PlayerState pl)
        {
            var missing = new List<string>();
            for (var i = 1; i < cost.Length && i <= 6 && i < ResourceLetters.Length; i++)
                if (cost[i] > 0 && pl.Res[i] < cost[i]) missing.Add($"{ResName(i)}: {cost[i]}");
            var text = _game.Types.Text("gui", "log.notenoughres", "Insufficient resources: %s1%");
            Notify?.Invoke(text.Replace("%s1%", missing.Count > 0 ? string.Join(". ", missing) : ""));
        }

        /// <summary>The production icon action (left-click order with modifiers, right-click cancel); shared by the panel and HUSSARS_AUTO clickpanel.</summary>
        private string ProduceClick(Unit b, string sid, bool right, bool shift, bool ctrl, bool alt)
        {
            if (b.Dead || !b.Built) return "no building";
            if (right)
            {
                if (b.Queued(sid) <= 0 && b.InfiniteQueued(sid) <= 0) return "nothing";
                var cancelled = _game.CancelTrain(b, sid, ProductionAmount.CancelCount(shift, ctrl, alt));
                return cancelled > 0 ? "cancelled " + cancelled : "nothing";
            }
            if (!RequirementsMet(sid)) return "locked";
            var type = _game.Types.Get(sid);
            var pl = _game.World.Player(Human);
            var amount = ProductionAmount.FromModifiers(shift, ctrl, alt);
            var cost = _game.World.Cost(type, Human);
            var pay = pl.CanPay(cost);
            var got = _game.Train(b, sid, amount);
            if (amount < 0)
            {
                if (got > 0) return "infinite";
                if (!pay) { NotEnoughResources(cost, pl); return "notenoughres"; }
                return "refused";
            }
            if (got > 0)
            {
                if (got < amount)
                {
                    var rest = _game.World.Cost(type, Human);
                    if (!pl.CanPay(rest)) { NotEnoughResources(rest, pl); return $"queued {got} notenoughres"; }
                }
                return $"queued {got}";
            }
            if (!pay) { NotEnoughResources(cost, pl); return "notenoughres"; }
            return "queued 0";
        }

        /// <summary>The upgrade icon action (left-click research, right-click cancel); shared by the panel and HUSSARS_AUTO clickpanel.</summary>
        private string UpgradeClick(Unit b, string id, bool right, bool shift, bool ctrl, bool alt)
        {
            if (b.Dead || !b.Built) return "no building";
            if (right)
            {
                if (b.ResearchHead != id && b.ResearchQueued(id) <= 0) return "nothing";
                return _game.CancelResearch(b, id) ? "cancelled" : "nothing";
            }
            var pl = _game.World.Player(Human);
            var up = pl.Upgrades?.Get(id);
            if (up == null || !_game.World.CanResearch(b, id)) return "locked";
            if (!pl.CanPay(up.Price))
            {
                NotEnoughResources(up.Price, pl);
                return "notenoughres";
            }
            return _game.Research(b, id) ? "researching" : "refused";
        }

        /// <summary>
        /// Build-list icon click (peasant fixedproduce grid): requirements met and affordable arms placement; unmet requirements are
        /// locked; missing resources log gui|log.notenoughres (eventunitcontrol.inc 475-510). Shared by the panel and ScriptBuildClick.
        /// </summary>
        private string BuildClick(UnitType type)
        {
            if (!RequirementsMet(_game.Types.RequirementsOf(type.Sid))) return "locked";
            var pl = _game.World.Player(Human);
            var cost = _game.World.Cost(type, Human);
            if (!pl.CanPay(cost)) { NotEnoughResources(cost, pl); return "notenoughres"; }
            _placing = type;
            _scriptedGhost = null;
            return "armed " + type.Sid;
        }

        /// <summary>Scripted runs (HUSSARS_AUTO clickbuild): click a slot of the selected peasant type's fixedproduce build grid.</summary>
        public string ScriptBuildClick(string sid, bool shift = false)
        {
            if (_game == null) return "no game";
            if (_selected.Count == 0) return "no selection";
            var lead = _selected[0];
            if (_selected.Any(u => u.Dead || u.Type.Sid != lead.Type.Sid) || lead.Type.IsBuilding || lead.Type.Usage != UnitType.UsagePeasant) return "not peasant";
            var pl = _game.World.Player(Human);
            foreach (var slot in _game.Types.ProduceSlots(lead.Type.Sid))
            {
                if (slot.Sid != sid) continue;
                if (!_game.Types.Has(slot.Sid) || (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(slot.Sid))) return "not enabled";
                var type = _game.Types.Get(slot.Sid);
                if (!type.IsBuilding) return "not in panel";
                return BuildClick(type);
            }
            return "not in panel";
        }

        /// <summary>
        /// Mixed-selection type list click (eventunitcontrol.inc 115-220): plain filters the current selection to that type, Ctrl removes
        /// those units (a squad's officer and drummer count as the squad's soldier type). shortcut: Shift filters like a plain click; the
        /// original only marks shift-selection mode for the next map click.
        /// </summary>
        private string TypeListClick(string sid, bool right, bool ctrl)
        {
            if (right) return "nothing";
            if (ctrl)
            {
                _selected.RemoveAll(u => u.Type.Sid == sid || SelectionType(u) == sid);
                return "removed " + sid;
            }
            _selected.RemoveAll(u => u.Type.Sid != sid);
            return "filter " + sid;
        }

        private static int MarketResource(string name)
        {
            if (int.TryParse(name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= 6) return n;
            switch (name.ToLowerInvariant())
            {
                case "food": return 1;
                case "wood": return 2;
                case "stone": return 3;
                case "gold": return 4;
                case "iron": return 5;
                case "coal": return 6;
                default: return 0;
            }
        }

        private void MarketAmountClick(int delta, bool shift) =>
            _marketAmount = Mathf.Clamp(_marketAmount + (shift ? delta * 100 : delta), 0, 100000);

        private string MarketAcceptClick(Unit b)
        {
            if (_marketSell == _marketBuy) return "nothing";
            var sold = Mathf.Min(_marketAmount, _game.World.Player(Human).Res[_marketSell]);
            var got = _game.Trade(b, _marketSell, _marketBuy, _marketAmount);
            if (got <= 0) return "nothing";
            Notify?.Invoke($"Sold {sold} {ResName(_marketSell)} for {got} {ResName(_marketBuy)}");
            return "traded " + got;
        }

        private string ScriptMarketClick(Unit b, string action, bool shift)
        {
            var rest = action.Substring(7);   // after "market."
            var dot = rest.IndexOf('.');
            var verb = dot < 0 ? rest : rest.Substring(0, dot);
            var arg = dot < 0 ? "" : rest.Substring(dot + 1);
            switch (verb)
            {
                case "sell":
                    var sell = MarketResource(arg);
                    if (sell == 0) return "bad resource";
                    _marketSell = sell;
                    return "sell " + ResName(sell);
                case "buy":
                    var buy = MarketResource(arg);
                    if (buy == 0) return "bad resource";
                    _marketBuy = buy;
                    return "buy " + ResName(buy);
                case "add":
                    if (!int.TryParse(arg, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var delta) || delta == 0) return "bad amount";
                    MarketAmountClick(delta, shift);
                    return "amount " + _marketAmount;
                case "accept":
                    return MarketAcceptClick(b);
                case "clear":
                    _marketAmount = 0;
                    return "amount 0";
                default:
                    return "not in panel";
            }
        }

        /// <summary>
        /// Scripted runs (HUSSARS_AUTO clickpanel): the panel click action for a sid of the selected built building, with explicit modifiers.
        /// Markets take <c>market.sell.&lt;res&gt;</c>, <c>market.buy.&lt;res&gt;</c>, <c>market.add.&lt;delta&gt;</c> (with :shift for x100),
        /// <c>market.accept</c> and <c>market.clear</c>.
        /// </summary>
        public string ScriptPanelClick(string sid, bool shift, bool ctrl, bool alt, bool right = false)
        {
            if (_game == null) return "no game";
            var buildings = _selected.Where(u => !u.Dead && u.Type.IsBuilding).ToList();
            if (buildings.Count != 1 || buildings.Count != _selected.Count) return "not single building";
            var b = buildings[0];
            if (!b.Built) return "not in panel";
            if (sid.StartsWith("market.", StringComparison.Ordinal))
                return b.Type.BMarket ? (right ? "nothing" : ScriptMarketClick(b, sid, shift)) : "not in panel";
            if (b.Type.BMarket) return "not in panel";
            var pl = _game.World.Player(Human);
            foreach (var slot in _game.Types.ProduceSlots(b.Type.Sid))
            {
                if (slot.Sid != sid) continue;
                if (!_game.Types.Has(slot.Sid) || (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(slot.Sid))) return "not enabled";
                return ProduceClick(b, sid, right, shift, ctrl, alt);
            }
            if (pl.Upgrades != null)
                foreach (var up in _game.Types.UpgradesOf(b.Type.Sid))
                {
                    if (up.Id != sid) continue;
                    if (!pl.UpgradesEnabled.Contains(up.Id)) return "not in panel";
                    if (up.Individual ? up.Level != b.UpgLevel + 2 : pl.UpgradesDone.Contains(up.Id)) return "not in panel";
                    return UpgradeClick(b, up.Id, right, shift, ctrl, alt);
                }
            return "not in panel";
        }

        private void DrawPanel()
        {
            var buildings = _selected.Where(u => u.Type.IsBuilding).ToList();
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            if (_selected.Count == 0) { _panel = default; return; }
            _name ??= new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = Brown } };
            _num ??= new GUIStyle(_name) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
            _numRight ??= new GUIStyle(_name) { fontSize = 13, alignment = TextAnchor.LowerRight };
            _tip ??= new GUIStyle(_name) { fontSize = 12, wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft };
            _marketLabel ??= new GUIStyle(_name) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
            _marketText ??= new GUIStyle(_name) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            var pl = _game.World.Player(Human);

            // the first selected thing is shown; more than one type shows the list instead
            var types = _selected.GroupBy(u => u.Type.Sid).ToList();
            var single = types.Count == 1;
            var lead = _selected[0];
            var insideUnits = lead.Type.PeasantAbsorber > 0 ? _game.World.Units.Where(u => !u.Dead && u.Inside == lead).ToList() : new List<Unit>();
            var market = single && buildings.Count == 1 && mobile.Count == 0 && lead.Built && lead.Type.BMarket;
            float top = Screen.height - 142f;
            var controlLeft = 209f;

            // the control side: icons in three rows; without a cell of their own they fill by column. A button takes the cell its country record gives (original: x, y).
            var buttons = new List<PanelButton>();
            var cells = new Dictionary<int, (int X, int Y)>();
            void At(int x, int y) => cells[buttons.Count] = (x, y);
            void Add(string text, float alpha, bool dark, System.Action click, UiIcons.Icon? icon, string corner, float progress, string tip)
            {
                buttons.Add(new PanelButton { Text = text, Alpha = alpha, Mask = dark ? 0.75f : 0f, Click = click, Icon = icon, Corner = corner, Progress = progress, ShowProgress = progress > 0f, Tip = tip });
            }
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var squads = SelectedSquads();
            var officer = single && mobile.Count == 1 && lead.Squad == null && (SkirmishSession.IsOfficer(lead.Type) || SkirmishSession.IsCavalryLeader(lead.Type) || SkirmishSession.IsArtilleryLeader(lead.Type)) ? lead : null;
            var cavalry = officer != null && SkirmishSession.IsCavalryLeader(officer.Type);
            var artillery = officer != null && SkirmishSession.IsArtilleryLeader(officer.Type);
            if ((squads.Count > 0 && !SkirmishSession.IsArtilleryLeader(lead.Type)) || (officer != null && !artillery))
            {
                // line, column, square in the first column; the current one (the squad's, else the officer's preset) fully lit
                var current = squads.Count > 0 ? System.Array.FindIndex(SkirmishSession.FormationTypes, t => squads[0].Formation.Sid == t + squads[0].BaseCount) : _formType;
                if (squads.Count > 0 && SkirmishSession.IsCavalryLeader(lead.Type))
                    current = System.Array.FindIndex(new[] { "PRUS", "TRI", "SHER" }, t => squads[0].Formation.Sid.StartsWith(t));
                var names = new[] { ("lineformation", "squadformline", "Assume Rank Formation", "J"), ("columnformation", "squadformcolumn", "Assume Column Formation", "K"), ("squareformation", "squadformsquare", "Assume Square Formation", "L") };
                if (cavalry || (squads.Count > 0 && SkirmishSession.IsCavalryLeader(lead.Type)))
                    names = new[] { ("squareformation", "cavsquadformline", "Assume Line Formation", "J"), ("columnformation", "cavsquadformwedge", "Assume Wedge Formation", "K"), ("lineformation", "cavsquadformcolumn", "Assume Column Formation", "L") };
                for (var t = 0; t < 3; t++)
                {
                    var type = t;
                    var hint = _game.Types.Text("gui", "control.btn." + names[t].Item2, names[t].Item3) + " (" + names[t].Item4 + ")";
                    Add(hint, t == current ? 1 : 0.5f, false, () => ChooseFormation(type), ControlIcon(names[t].Item1), "", 0, "<color=#FFFFFF>" + hint + "</color>");
                }
            }
            if (squads.Count > 0)
            {
                // fill, disband, hold position, free (unitpanel.md "Squad and formation buttons"); the hold buttons are lit when on
                (string icon, string key, string fallback, float alpha, System.Action click)[] cmds =
                {
                    ("fillformation", "fillform", "Fill formation (F)", 1, () => _game.Fill(_selected)),
                    ("dismissformation", "squaddisband", "Disband Formation", 1, () => { _game.Disband(_selected); }),
                };
                foreach (var c in cmds)
                {
                    var hint = _game.Types.Text(c.key == "fillform" ? "misc" : "gui", "control.btn." + c.key, c.fallback);   // fill is only in the misc table
                    Add(hint, c.alpha, false, c.click, ControlIcon(c.icon), "", 0, "<color=#FFFFFF>" + hint + "</color>");
                }
            }
            if (mobile.Any(u => u.Type.Weapons.Count > 0 && u.Type.Usage != UnitType.UsagePeasant))   // peasants carry a weapon but the original gives them only the build grid
            {
                var standing = mobile.All(u => u.Squad != null ? u.Squad.StandGround : u.StandGround);
                Add("Hold Position (S)", standing ? 1 : 0.5f, false, () => _game.StandGround(_selected, true), ControlIcon("holdposition"), "", 0, "Hold Position (S)");
                Add("Cancel Hold Position (C)", standing ? 0.5f : 1, false, () => _game.StandGround(_selected, false), ControlIcon("freeposition"), "", 0, "Cancel Hold Position (C)");
            }
            if (officer != null)
            {
                var maxSize = artillery ? SkirmishSession.ArtillerySizeCount(officer.Type) - 1 : cavalry ? 2 : SkirmishSession.FormationSizes.Length - 1;
                _formSize = Mathf.Clamp(_formSize, 0, maxSize);
                var formation = artillery ? _game.ArtilleryFormationFor(officer.Type, _formSize) : cavalry ? _game.CavalryFormationFor(officer.Type, _formType, _formSize) : _game.FormationFor(_formType, _formSize);
                var size = formation == null ? 0 : SkirmishSession.SoldierSlots(formation);
                Add("-", _formSize > 0 ? 1 : 0.3f, false, () => _formSize = Mathf.Max(0, _formSize - 1), ControlIcon("decreaseformationsize"), "", 0,
                    "<color=#FFFFFF>" + _game.Types.Text("gui", "control.btn.officerdecreasesize", "Decrease formation size") + $"</color> ({size})");
                Add("+", _formSize < maxSize ? 1 : 0.3f, false, () => _formSize = Mathf.Min(maxSize, _formSize + 1), ControlIcon("increaseformationsize"), "", 0,
                    "<color=#FFFFFF>" + _game.Types.Text("gui", "control.btn.officerincreasesize", "Increase formation size") + $"</color> ({size})");
                var need = formation == null ? 0 : SkirmishSession.SoldierSlots(formation);
                var drummer = cavalry || artillery ? officer : _game.DrummerFor(officer);
                foreach (var sid in cavalry || artillery ? new[] { officer.Type.Sid }.AsEnumerable() : _game.SquadUnits(officer))
                {
                    var have = _game.SquadCandidates(officer, sid).Count;
                    var ok = drummer != null && formation != null && have >= need;
                    var s = sid;
                    var why = drummer == null ? _game.Types.Text("gui", "control.btn.createsquad.requiredrummer", "Needs a drummer nearby")
                        : have < need ? _game.Types.Text("gui", "control.btn.createsquad.requiremoreunits", "Needs more units nearby") + $" ({have}/{need})" : "";
                    Add(_game.Types.DisplayName(sid), ok ? 1 : 0.25f, false, () => { if (ok) FormSquadFrom(officer, s); }, _icons.Unit(sid, out var ic) ? ic : (UiIcons.Icon?)null,
                        $"{have}/{need}", 0, $"<color=#FFFFFF>{_game.Types.DisplayName(sid)}</color>" + (why.Length > 0 ? $"\n<color=#FF0000>{why}</color>" : ""));
                }
            }
            if (!single && types.Count > 1)   // one type: the portrait count says it all (original)
            {
                foreach (var g in types)
                {
                    var first = g.First();
                    var list = g.ToList();
                    var tipName = _game.Types.DisplayName(g.Key);
                    var key = g.Key;
                    buttons.Add(new PanelButton
                    {
                        Text = tipName,
                        Alpha = 1f,
                        Icon = UiIconOf(first, out var ic) ? ic : (UiIcons.Icon?)null,
                        Corner = list.Count.ToString(),
                        Tip = "<color=#FFFFFF>" + tipName + "</color>",
                        ClickMod = (right, shift, ctrl, alt) => TypeListClick(key, right, ctrl),
                    });
                }
            }
            else if (buildings.Count == 1 && mobile.Count == 0 && lead.Built)
            {
                var b = lead;
                if (b.Type.BMarket)
                {
                    // Market: sell grid columns 0-1 rows 0-2, buy grid columns 7-8, number buttons and accept/clear (showunitcontrol.inc 1031-1187).
                    var world = _game.World;
                    for (var i = 0; i < MarketResOrder.Length; i++)
                    {
                        var res = MarketResOrder[i];
                        var selected = _marketSell == res;
                        At(i / 3, i % 3);
                        buttons.Add(new PanelButton
                        {
                            Text = "Sell " + ResName(res),
                            Alpha = 1f,
                            Orange = selected ? 0.5f : 0f,
                            Icon = _icons.Resource(res, out var ic) ? ic : (UiIcons.Icon?)null,
                            Tip = $"<color=#FFFFFF>{ResName(res)}</color>\n<color=#ACACAC>Stock: {pl.Res[res]}</color>\n<color=#ACACAC>Sell price: {world.MarketSellCost(res).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}</color>",
                            Click = () => _marketSell = res,
                        });
                    }
                    for (var i = 0; i < MarketResOrder.Length; i++)
                    {
                        var res = MarketResOrder[i];
                        var selected = _marketBuy == res;
                        At(7 + i / 3, i % 3);
                        buttons.Add(new PanelButton
                        {
                            Text = "Buy " + ResName(res),
                            Alpha = 1f,
                            Orange = selected ? 0.5f : 0f,
                            Icon = _icons.Resource(res, out var ic) ? ic : (UiIcons.Icon?)null,
                            Tip = $"<color=#FFFFFF>{ResName(res)}</color>\n<color=#ACACAC>Stock: {pl.Res[res]}</color>\n<color=#ACACAC>Buy price: {world.MarketBuyCost(res).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}</color>",
                            Click = () => _marketBuy = res,
                        });
                    }
                    for (var i = 0; i < MarketNumValues.Length; i++)
                    {
                        var delta = MarketNumValues[i];
                        var label = delta > 0 ? $"+{delta}" : delta.ToString();
                        _icons.TryGet("icons.market.num." + label, out var numIcon);
                        var template = _game.Types.Text("gui", delta > 0 ? "control.btn.market.plusres" : "control.btn.market.minusres",
                            delta > 0 ? "+%amount% units of resource" : "-%amount% units of resource");
                        var hint = template.Replace("%amount%", Math.Abs(delta).ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (delta > 0 && !hint.StartsWith("+", StringComparison.Ordinal)) hint = "+" + hint;
                        if (delta < 0 && !hint.StartsWith("-", StringComparison.Ordinal)) hint = "-" + hint;
                        var cell = MarketNumCells[i];
                        At(cell.X, cell.Y);
                        buttons.Add(new PanelButton
                        {
                            Text = label,
                            Alpha = 1f,
                            Icon = numIcon.Texture != null ? numIcon : (UiIcons.Icon?)null,
                            Tip = $"<color=#FFFFFF>{hint}</color>\n<color=#ACACAC>Shift: ×100</color>",
                            ClickMod = (right, shift, ctrl, alt) => { if (right) return "nothing"; MarketAmountClick(delta, shift); return "amount " + _marketAmount; },
                        });
                    }
                    var canTrade = _marketSell != _marketBuy;
                    var got = canTrade ? world.MarketCalculateBuyAmount(_marketSell, _marketBuy, _marketAmount) : 0;
                    _icons.TryGet("icons.market.accept", out var acceptIcon);
                    _icons.TryGet("icons.market.clear", out var clearIcon);
                    var acceptHint = _game.Types.Text("gui", "control.btn.market.accept", "Exchange Resources");
                    var clearHint = _game.Types.Text("gui", "control.btn.market.clear", "Cancel the Deal");
                    At(4, 0);
                    buttons.Add(new PanelButton
                    {
                        Text = acceptHint,
                        Alpha = canTrade ? 1f : 0.3f,
                        Icon = acceptIcon.Texture != null ? acceptIcon : (UiIcons.Icon?)null,
                        Tip = $"<color=#FFFFFF>{acceptHint}</color>\n<color=#ACACAC>Sell {_marketAmount} {ResName(_marketSell)} -> {got} {ResName(_marketBuy)}</color>",
                        Click = () => MarketAcceptClick(b),
                    });
                    At(4, 2);
                    buttons.Add(new PanelButton
                    {
                        Text = clearHint,
                        Alpha = 1f,
                        Icon = clearIcon.Texture != null ? clearIcon : (UiIcons.Icon?)null,
                        Tip = $"<color=#FFFFFF>{clearHint}</color>",
                        Click = () => _marketAmount = 0,
                    });
                }
                else
                {
                    foreach (var slot in _game.Types.ProduceSlots(b.Type.Sid))
                    {
                        if (!_game.Types.Has(slot.Sid) || (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(slot.Sid))) continue;
                        var type = _game.Types.Get(slot.Sid);
                        var reqs = RequirementsMet(slot.Requirements);
                        var cost = _game.World.Cost(type, Human);
                        var pay = pl.CanPay(cost);
                        var sid = slot.Sid;
                        var queued = b.Queued(sid);
                        var infinite = b.InfiniteQueued(sid);
                        At(slot.X, slot.Y);
                        buttons.Add(new PanelButton
                        {
                            Text = $"{_game.Types.DisplayName(sid)}   {Price(type)}",
                            Alpha = pay ? 1f : 0.4f,
                            Mask = (!reqs || b.IsResearching) ? 0.75f : 0f,
                            Icon = _icons.Unit(sid, out var ic) ? ic : (UiIcons.Icon?)null,
                            Corner = infinite > 0 ? "" : queued > 0 ? queued.ToString() : "",
                            CornerMode = 1,
                            Infinity = infinite > 0,
                            Progress = b.TrainFractionOf(sid),
                            ShowProgress = b.TrainingHead == sid,
                            Tip = ProduceTip(type, pl, reqs, true),
                            ClickMod = (right, shift, ctrl, alt) => ProduceClick(b, sid, right, shift, ctrl, alt),
                        });
                    }
                    if (pl.Upgrades != null)
                        foreach (var up in _game.Types.UpgradesOf(b.Type.Sid))
                        {
                            if (!pl.UpgradesEnabled.Contains(up.Id)) continue;
                            if (up.Individual ? up.Level != b.UpgLevel + 2 : pl.UpgradesDone.Contains(up.Id)) continue;
                            var id = up.Id;
                            var reqsOk = UpgradeRequirementsMet(b, up);
                            var active = b.ResearchHead == id;
                            var pos = b.ResearchPosition(id);
                            var other = b.IsResearching && !active;
                            var pay = pl.CanPay(up.Price);
                            At(up.X, up.Y);
                            buttons.Add(new PanelButton
                            {
                                Text = $"{_game.Types.UpgradeName(id, up.Value)}   {PriceOf(up.Price)}",
                                Alpha = (!pay && reqsOk && !active) ? 0.2f : 1f,
                                Mask = other ? 0.75f : 0f,
                                Mask2 = !reqsOk ? (other ? 0.65f : 0.75f) : 0f,
                                Icon = _icons.Upgrade(id, out var ic) ? ic : (UiIcons.Icon?)null,
                                Corner = pos > 0 ? (pos + 1).ToString() : "",
                                CornerMode = 2,
                                Progress = active ? b.ResearchFraction : 0f,
                                ShowProgress = active,
                                Tip = UpgradeTip(up, pl, reqsOk),
                                ClickMod = (right, shift, ctrl, alt) => UpgradeClick(b, id, right, shift, ctrl, alt),
                            });
                        }
                    if (b.Type.Usage == 3)
                    {
                        // town hall: idle peasants at cell (2,0) and idle mines at (3,0) (showunitcontrol.inc 1744-1786); lit only when there are some. shortcut: no idle-mine count yet
                        var idle = IdlePeasants().Count;
                        var peasantHint = _game.Types.Text("gui", "control.btn.idlepeasants", "Select all idle peasants") + " (Ctrl+P)";
                        var mineHint = _game.Types.Text("gui", "control.btn.idlemines", "Select all idle mines");
                        At(2, 0);
                        Add(peasantHint, idle > 0 ? 1 : 0.3f, false, () => SelectIdlePeasants(), ControlIcon("idlepeasants"), idle > 0 ? idle.ToString() : "", 0, "<color=#FFFFFF>" + peasantHint + "</color>");
                        At(3, 0);
                        Add(mineHint, 0.3f, false, () => { }, ControlIcon("idlemines"), "", 0, "<color=#FFFFFF>" + mineHint + "</color>");
                    }
                    if (b.Type.PeasantAbsorber > 0)
                    {
                        // inside icons on the control side (showunitcontrol.inc 903-928); no mine-exit order in the sim yet, so clicks are no-ops
                        var i = 0;
                        foreach (var g in insideUnits.GroupBy(u => u.Type.Sid))
                        {
                            var name = _game.Types.DisplayName(g.Key);
                            At(i++, 0);
                            buttons.Add(new PanelButton
                            {
                                Text = name,
                                Alpha = 1f,
                                Icon = _icons.Unit(g.Key, out var ic) ? ic : (UiIcons.Icon?)null,
                                Corner = g.Count().ToString(),
                                Tip = "<color=#FFFFFF>" + name + "</color>",
                            });
                        }
                    }
                }
            }
            else if (peasants.Count > 0)
            {
                // peasant build list from the country's fixedproduce records in record (x, y) cells (country.script 2923-2951); the 6x3 cells are
                // the same as the original panel: row 0 house, mill, storehouse, mine, temple, port; row 1 market, barracks, ...; row 2 ...
                var plUnits = pl.EnabledUnits;
                foreach (var slot in _game.Types.ProduceSlots(lead.Type.Sid))
                {
                    if (!_game.Types.Has(slot.Sid) || (plUnits != null && !plUnits.Contains(slot.Sid))) continue;
                    var type = _game.Types.Get(slot.Sid);
                    if (!type.IsBuilding) continue;
                    var reqs = RequirementsMet(slot.Requirements);
                    var pay = pl.CanPay(_game.World.Cost(type, Human));
                    var t = type;
                    At(slot.X, slot.Y);
                    buttons.Add(new PanelButton
                    {
                        Text = $"{_game.Types.DisplayName(type.Sid)}   {Price(type)}",
                        Alpha = pay ? 1f : 0.4f,
                        Mask = !reqs ? 0.75f : 0f,
                        Icon = _icons.Building(type.Sid, out var ic) ? ic : (UiIcons.Icon?)null,
                        Tip = ProduceTip(type, pl, reqs),
                        Click = () => { BuildClick(t); },
                    });
                }
            }

            var maxColumns = Mathf.Min(Mathf.FloorToInt((Screen.width - 270 - 220 - 2) / 46f), 35);
            (int X, int Y) CellAt(int i) => cells.TryGetValue(i, out var c) ? c : (i / 3, i % 3);
            var maxX = -1;
            for (var i = 0; i < buttons.Count; i++) if (CellAt(i).X <= maxColumns) maxX = Mathf.Max(maxX, CellAt(i).X);

            // frame: params 209 x 142 at the bottom left; the control side is as wide as its rightmost button column needs, (columns + 1) x 46 + 11 (showunitcontrol.inc 1996-2011)
            var controlWidth = Mathf.Min((maxX + 1) * 46 + 11, 1663);
            var width = controlLeft + controlWidth + 11;
            // input-blocking rectangle: the panel plus (for one selected type) the name plate above it and 2 px for the button edge
            _panel = new Rect(0, top - 9, width + 2, 151);
            if (single) _panel = Rect.MinMaxRect(0, top - 48, Mathf.Max(width + 2, 364), top + 142);
            Sprite("unitpanel.leftbackground", new Rect(0, top, 209, 142));
            Sprite("unitpanel.rightbackground", new Rect(controlLeft, top, 1663, 142), controlWidth);
            Sprite("unitpanel.topframe", new Rect(0, top - 9, 1872, 15), width - 35);
            Sprite("unitpanel.bottomframe", new Rect(0, top + 136, 1872, 15), width - 35);
            Sprite("unitpanel.rightframe", new Rect(width - 36, top - 9, 35, 160));

            if (single)
            {
                Sprite("unitpanel.unitname.background", new Rect(-16, top - 48, 380, 39));
                GUI.Label(new Rect(-16 + 27, top - 48 + 6, 340, 24), $"{_game.Types.DisplayName(lead.Type.Sid)} - {_game.Types.DisplayName(_game.Types.Nation)}", _name);
                if (UiIconOf(lead, out var portrait)) UiIcons.Draw(new Rect(17, top + 10, 46, 46), portrait);
                if (_selected.Count > 1) Text(new Rect(19, top + 10, 44, 24), _selected.Count.ToString(), _num);
                if (lead.Type.MaxHp > 0)
                {
                    var frac = Mathf.Clamp01(lead.Hp / (float)lead.Type.MaxHp);
                    var perc = frac * 1.2f - 0.2f;
                    var colour = perc >= 0.66f ? new Color(Mathf.Lerp(1, 0, (perc - 0.5f) * 2), 1, 0) : new Color(1, Mathf.Lerp(0, 1, perc * 2), 0);
                    var old = GUI.color;
                    GUI.color = colour;
                    GUI.DrawTexture(new Rect(17, top + 10 + 46 - 10, Mathf.Clamp(Mathf.Round(frac * 46), 2, 46), 4), _white);
                    GUI.color = old;
                    GUI.Label(new Rect(17, top + 10 + 48, 46, 20), lead.Hp.ToString(), _num);
                }
                if (!lead.Type.IsBuilding || lead.Built) DrawStats(lead, top);
                else GUI.Label(new Rect(75, top + 14, 130, 24), $"Building {(int)(lead.BuildProgress * 100)}%", _name);
                if (lead.Type.PeasantAbsorber > 0)
                {
                    // mine info (showunitcontrol.inc 855-928): resource name, inside count and capacity, serif12 brown wrapped
                    var lines = new List<string>();
                    var sid = lead.Type.Sid;
                    var res = sid.EndsWith("gol", StringComparison.Ordinal) ? 4 : sid.EndsWith("iro", StringComparison.Ordinal) ? 5 : sid.EndsWith("coa", StringComparison.Ordinal) ? 6 : 0;
                    if (res > 0) lines.Add(ResName(res));
                    lines.Add(_game.Types.Text("gui", "unitpanel.info.inside", "Inside") + ": " + lead.InsideCount);
                    var cap = lead.AddAbsorber > 0 ? lead.Type.PeasantAbsorber + "+" + lead.AddAbsorber : lead.Type.PeasantAbsorber.ToString();
                    lines.Add(_game.Types.Text("gui", "unitpanel.info.maxinside", "Max. Inside") + ": " + cap);
                    GUI.Label(new Rect(8, top + 78, 200, 58), string.Join("\n", lines), _tip);
                }
            }
            if (market)
            {
                // Supply above the sell grid (column 0), Demand above the buy grid (column 7); amount and buy preview in the free middle row cells
                Text(new Rect(controlLeft + 12, top - 22, 100, 20), _game.Types.Text("gui", "control.market.offer", "Supply"), _marketLabel);
                Text(new Rect(controlLeft + 12 + 7 * 46, top - 22, 100, 20), _game.Types.Text("gui", "control.market.demand", "Demand"), _marketLabel);
                Text(new Rect(controlLeft + 12 + 2 * 46, top + 2 + 47, 92, 46), _marketAmount.ToString(), _marketText);
                if (_marketSell != _marketBuy)
                    Text(new Rect(controlLeft + 12 + 5 * 46, top + 2 + 47, 92, 46),
                        _game.World.MarketCalculateBuyAmount(_marketSell, _marketBuy, _marketAmount).ToString(), _marketText);
            }

            var tip = "";
            for (var i = 0; i < buttons.Count; i++)
            {
                var (cellX, cellY) = CellAt(i);
                if (cellX > maxColumns || cellY > 2) continue;
                var btn = buttons[i];
                if (btn.Text.Length == 0) continue;   // an empty build slot
                var r = new Rect(controlLeft + 12 + cellX * 46, top + 2 + cellY * 47, 46, 46);
                if (btn.Icon.HasValue) UiIcons.Draw(r, btn.Icon.Value, btn.Alpha);
                else Rectangle(r, Brown, 1);
                if (btn.Orange > 0) { var old = GUI.color; GUI.color = new Color(1f, 0.55f, 0.1f, btn.Orange); GUI.DrawTexture(r, _white); GUI.color = old; }
                if (btn.Mask > 0) { var old = GUI.color; GUI.color = new Color(0, 0, 0, btn.Mask); GUI.DrawTexture(r, _white); GUI.color = old; }
                if (btn.Mask2 > 0) { var old = GUI.color; GUI.color = new Color(0, 0, 0, btn.Mask2); GUI.DrawTexture(r, _white); GUI.color = old; }
                if (btn.Corner.Length > 0)
                {
                    if (btn.CornerMode == 1)
                    {
                        _green ??= new GUIStyle(_num) { fontSize = 14, alignment = TextAnchor.UpperLeft, normal = { textColor = Color.green } };
                        Text(new Rect(r.x + 2, r.y - 1, r.width - 4, 20), btn.Corner, _green);
                    }
                    else if (btn.CornerMode == 2)
                    {
                        _order ??= new GUIStyle(_num) { fontSize = 14, alignment = TextAnchor.LowerLeft, normal = { textColor = Color.green } };
                        Text(new Rect(r.x + 2, r.yMax - 21, r.width - 4, 20), btn.Corner, _order);
                    }
                    else Text(new Rect(r.x + 2, r.y, r.width - 4, r.height - 1), btn.Corner, _numRight);
                }
                if (btn.Infinity)
                {
                    if (_icons.TryGet("sign.infinity", out _)) Sprite("sign.infinity", new Rect(r.x + 1, r.y + 2, 20, 10));
                    else
                    {
                        _green ??= new GUIStyle(_num) { fontSize = 14, alignment = TextAnchor.UpperLeft, normal = { textColor = Color.green } };
                        Text(new Rect(r.x + 1, r.y - 1, r.width - 4, 20), "∞", _green);
                    }
                }
                if (btn.ShowProgress)
                {
                    Sprite("icons.progress.frame", new Rect(r.x + 2, r.yMax - 8, 42, 6));
                    Sprite("icons.progress.background", new Rect(r.x + 3, r.yMax - 7, 40, 4));
                    if (btn.Progress > 0) Sprite("icons.progress.meter", new Rect(r.x + 3, r.yMax - 7, 40, 4), Mathf.Clamp(40f * btn.Progress, 1f, 40f));
                }
                if (r.Contains(Event.current.mousePosition))
                {
                    tip = btn.Tip;
                    var ev = Event.current;
                    if (ev.type == EventType.MouseDown && (ev.button == 0 || ev.button == 1))
                    {
                        var right = ev.button == 1;
                        if (btn.ClickMod != null)
                        {
                            var shift = ev.shift || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                            var ctrl = ev.control || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                            var alt = ev.alt || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                            Audio?.PlayUi("btnclick");
                            btn.ClickMod(right, shift, ctrl, alt);
                            ev.Use();
                        }
                        else if (!right && btn.Click != null)
                        {
                            Audio?.PlayUi("btnclick");
                            btn.Click();
                            ev.Use();
                        }
                    }
                }
            }
            if (tip.Length > 0)
            {
                var m = Event.current.mousePosition;
                const float tipW = 330f;
                var tipH = _tip.CalcHeight(new GUIContent(tip), tipW - 16f) + 10f;
                var box = new Rect(Mathf.Clamp(m.x + 14, 0, Mathf.Max(0, Screen.width - tipW)), Mathf.Clamp(m.y - tipH - 6, 0, Mathf.Max(0, Screen.height - tipH)), tipW, tipH);
                var old = GUI.color;
                GUI.color = new Color(0.1f, 0.075f, 0.05f, 0.95f); GUI.DrawTexture(box, _white); GUI.color = old;
                Rectangle(box, new Color(0.45f, 0.36f, 0.24f), 1);
                GUI.Label(new Rect(box.x + 8, box.y + 5, box.width - 16, box.height - 10), tip, _tip);
            }
        }

        private bool UiIconOf(Unit u, out UiIcons.Icon icon) => u.Type.IsBuilding ? _icons.Building(u.Type.Sid, out icon) : _icons.Unit(u.Type.Sid, out icon);

        /// <summary>Weapons, shield and protection icons beside the portrait (docs/ui/unitpanel.md).</summary>
        private void DrawStats(Unit u, float top)
        {
            var shown = 0;
            foreach (var w in u.Type.Weapons)
            {
                if (shown >= 2 || w.Damage == 0) continue;
                var x = shown * 66 + 66 + 15;
                Sprite("icons.weapon." + w.Kind, new Rect(x, top + 12, 24, 24));
                GUI.Label(new Rect(x + 29, top + 12, 40, 24), w.Damage.ToString(), _num);
                shown++;
            }
            Sprite("icons.defence.0", new Rect(81, top + 41, 24, 24), -1, u.Type.Shield == 0 ? 0.125f : 1);
            if (u.Type.Shield != 0) GUI.Label(new Rect(110, top + 41, 40, 24), u.Type.Shield.ToString(), _num);
            var row = 0;
            for (var kind = 1; kind < u.Type.Protection.Length; kind++)
            {
                if (u.Type.Protection[kind] == 0) continue;
                var x = 15 + (row % 3) * 66 + 14;
                var y = top + 70 + (row / 3) * 29;
                Sprite("icons.defence." + kind, new Rect(x, y, 24, 24));
                GUI.Label(new Rect(x + 29, y, 40, 24), u.Type.Protection[kind].ToString(), _num);
                row++;
            }
        }

        private static string PriceOf(int[] price)
        {
            var parts = new List<string>();
            for (var i = 1; i < price.Length && i < ResourceLetters.Length; i++) if (price[i] > 0) parts.Add(ResourceLetters[i] + price[i]);
            return string.Join(" ", parts);
        }
    }
}
