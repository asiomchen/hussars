#nullable enable
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
using Hussars.Formats;
using Hussars.Sim;
using Hussars.Skirmish;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// The player's hands in a skirmish (PLAN R1): click or drag a box to select your units and buildings; right-click to order: the ground is a move
    /// (Ctrl: attack-move), an enemy is an attack, a tree, stone or field is gathering, an unfinished building of yours is help with building, a mine of
    /// yours is going in. With peasants selected the panel lists the buildings to place; with a building selected it lists what it trains and researches.
    /// S stops, Space pauses, + and - change the speed, Esc cancels placing. Everything goes through <see cref="SkirmishSession"/>'s commands.
    /// </summary>
    public sealed class SkirmishInput : MonoBehaviour
    {
        private const float UnitRadius = 20, BuildingRadius = 48, DragThreshold = 6;
        private static readonly int[] BuildRoles =
        {
            AiRole.House, AiRole.Mill, AiRole.Center, AiRole.Store, AiRole.Barracks17, AiRole.Smith, AiRole.Market, AiRole.Academy,
            AiRole.Stable, AiRole.ArtDepot, AiRole.DipCenter, AiRole.Temple, AiRole.Tower,
        };
        private static readonly string[] ResourceLetters = { "", "F", "W", "S", "G", "I", "C" };

        private SkirmishSession _game = null!;
        private Camera _camera = null!;
        private AiNation _nation = null!;
        private MapTerrain _map = null!;
        private readonly List<Unit> _selected = new List<Unit>();
        private Vector2 _dragStart;
        private bool _dragging;
        private UnitType? _placing;
        private Rect _panel;
        private Texture2D _white = null!;
        private GUIStyle _label = null!, _button = null!;

        public IReadOnlyList<Unit> Selected => _selected;
        /// <summary>The building being placed and where the cursor is on the ground (the game draws the ghost).</summary>
        public UnitType? Placing => _placing;
        public bool GhostValid { get; private set; }
        /// <summary>True while the cursor is over the map (the snapped ghost is at <see cref="GhostAt"/>, valid or not).</summary>
        public bool GhostOnMap { get; private set; }
        public string GhostReason { get; private set; } = "";
        public Vector2 GhostAt { get; private set; }
        private PlacementCheck _ghostCheck;

        private UiIcons _icons = null!;

        public void Init(SkirmishSession game, Camera camera, UiIcons icons)
        {
            _game = game; _camera = camera; _map = game.Map.Terrain; _icons = icons;
            _nation = AiNation.FromScript(game.Types.NationData.Country, sid => game.Types.Has(sid) ? game.Types.Get(sid) : null);
            _white = Texture2D.whiteTexture;
        }

        private int Human => _game.Human;

        // ---- picking ----

        private Vector2 ScreenOf(Unit u)
        {
            var p = _camera.WorldToScreenPoint(new Vector3(u.X, _map.HeightAt(u.X, u.Z) + (u.Type.IsBuilding ? 3 : 1), u.Z));
            return p.z > 0 ? new Vector2(p.x, p.y) : new Vector2(-9999, -9999);
        }

        private Unit? Pick(Vector2 pixel, System.Func<Unit, bool> test)
        {
            Unit? best = null;
            var bestD = float.MaxValue;
            foreach (var u in _game.World.Units)
            {
                if (u.Dead || !test(u)) continue;
                var d = Vector2.Distance(ScreenOf(u), pixel);
                var reach = u.Type.IsBuilding ? BuildingRadius : UnitRadius;
                if (d < reach && d / reach < bestD) { best = u; bestD = d / reach; }
            }
            return best;
        }

        private bool Ground(Vector2 pixel, out float x, out float z)
        {
            var ray = _camera.ScreenPointToRay(pixel);
            x = z = 0;
            if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
            float h = 0;
            Vector3 p = default;
            for (var i = 0; i < 4; i++)
            {
                var t = (h - ray.origin.y) / ray.direction.y;
                if (t < 0) return false;
                p = ray.origin + ray.direction * t;
                h = _map.HeightAt(p.x, p.z);
            }
            x = p.x; z = p.z;
            return Mathf.Abs(x) < _map.Width / 2f && Mathf.Abs(z) < _map.Height / 2f;
        }

        // ---- every frame ----

        private void Update()
        {
            _selected.RemoveAll(u => u.Dead);
            var mouse = (Vector2)Input.mousePosition;
            var overPanel = _panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
            var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

            if (Input.GetKeyDown(KeyCode.Escape)) _placing = null;
            if (_placing != null && !overPanel && Ground(mouse, out var gx0, out var gz0))
            {
                _ghostCheck = _game.CheckPlacement(_placing, gx0, gz0);
                GhostAt = new Vector2(_ghostCheck.X, _ghostCheck.Z);
                GhostOnMap = true;
                GhostValid = _ghostCheck.Valid;
                GhostReason = _ghostCheck.Reason;
            }
            else { GhostOnMap = false; GhostValid = false; GhostReason = ""; }
            if (Input.GetKeyDown(KeyCode.Space)) _game.Paused = !_game.Paused;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) _game.Speed = Mathf.Min(16, _game.Speed * 2);
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) _game.Speed = Mathf.Max(0.25f, _game.Speed / 2);
            if (Input.GetKeyDown(KeyCode.S) && !alt) _game.Stop(_selected);

            if (Input.GetMouseButtonDown(0) && !alt && !overPanel)
            {
                if (_placing != null) { PlaceAt(mouse, shift); return; }
                _dragStart = mouse; _dragging = true;
            }
            if (_dragging && Input.GetMouseButtonUp(0))
            {
                _dragging = false;
                if ((mouse - _dragStart).magnitude < DragThreshold) Click(mouse, shift);
                else Box(Rect.MinMaxRect(Mathf.Min(_dragStart.x, mouse.x), Mathf.Min(_dragStart.y, mouse.y), Mathf.Max(_dragStart.x, mouse.x), Mathf.Max(_dragStart.y, mouse.y)), shift);
            }
            if (Input.GetMouseButtonDown(1) && !overPanel)
            {
                if (_placing != null) _placing = null;
                else Order(mouse, ctrl);
            }
        }

        private void Click(Vector2 pixel, bool add)
        {
            if (!add) _selected.Clear();
            var hit = Pick(pixel, u => u.Player == Human && !u.Type.IsBuilding) ?? Pick(pixel, u => u.Player == Human && u.Type.IsBuilding);
            if (hit != null && !_selected.Contains(hit)) _selected.Add(hit);
        }

        private void Box(Rect rect, bool add)
        {
            var inside = _game.World.Units.Where(u => !u.Dead && u.Player == Human && !u.Type.IsBuilding && rect.Contains(ScreenOf(u))).ToList();
            if (inside.Count == 0) return;
            if (!add) _selected.Clear();
            foreach (var u in inside) if (!_selected.Contains(u)) _selected.Add(u);
        }

        // ---- orders ----

        private void Order(Vector2 pixel, bool attackMove)
        {
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            if (mobile.Count == 0) return;
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var enemy = Pick(pixel, u => u.Player != Human && u.Player >= 0);
            if (enemy != null) { _game.Attack(mobile, enemy); return; }
            var own = Pick(pixel, u => u.Player == Human && u.Type.IsBuilding);
            if (own != null && peasants.Count > 0)
            {
                if (!own.Built) { _game.Help(peasants, own); return; }
                if (own.Type.Usage == 7) { foreach (var u in peasants) _game.World.Enter(u, own); return; }   // gc_obj_usage_mine
            }
            if (!Ground(pixel, out var x, out var z)) return;
            if (peasants.Count > 0)
            {
                ResourceNode? node = null;
                var best = 3f * 3f;
                foreach (var r in _game.World.Resources)
                {
                    if (r.Gone) continue;
                    float dx = r.X - x, dz = r.Z - z, d = dx * dx + dz * dz;
                    if (d < best) { best = d; node = r; }
                }
                if (node != null)
                {
                    _game.Gather(peasants, node);
                    var rest = mobile.Except(peasants).ToList();
                    if (rest.Count > 0) _game.Move(rest, x, z, attackMove);
                    return;
                }
            }
            _game.Move(mobile, x, z, attackMove);
        }

        private void PlaceAt(Vector2 pixel, bool keep)
        {
            if (_placing == null || !Ground(pixel, out var x, out var z)) return;
            var check = _game.CheckPlacement(_placing, x, z);
            if (!check.Valid) return;
            var peasants = _selected.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var site = _game.Build(_placing.Sid, check.X, check.Z, peasants);
            if (site != null && !keep) _placing = null;
        }

        // ---- drawing and the panel ----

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

        // The original marks a selection with a white circle on the ground (selectionproperty in objects/ref/refunit.prop and refbuilding.prop:
        // SelectionOption stoCircle, SelectionSize 0.5 for units and 1 for buildings with SelectionAutoScale, SelectionTerrainCollide, SelectionWidth 0.1,
        // colour white), nothing else. shortcut: units get a ring of radius 0.5; buildings one just outside their builder points (the footprint outline).
        private Material? _lineMaterial;

        /// <summary>
        /// The building's footprint mask cells projected on the terrain: translucent green when the placement is valid,
        /// red when invalid, with a brighter cell outline (docs/behavior/buildings.md "Collision footprint and mask").
        /// </summary>
        private void DrawFootprint(UnitType type, Vector2 at, bool valid)
        {
            _lineMaterial ??= Shader.Find("Hidden/Internal-Colored") is Shader lineShader ? new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave } : null;
            if (_lineMaterial == null) return;
            var cells = type.MaskCells(at.x, at.y);
            if (cells.Length == 0) cells = new[] { (at.x, at.y) };
            var fill = valid ? new Color(0.25f, 1f, 0.3f, 0.32f) : new Color(1f, 0.2f, 0.15f, 0.38f);
            var edge = valid ? new Color(0.45f, 1f, 0.4f, 0.9f) : new Color(1f, 0.35f, 0.25f, 0.95f);
            _lineMaterial.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            const float half = 0.25f;
            foreach (var (cx, cz) in cells)
            {
                var p00 = ScreenPoint(cx - half, cz - half); var p10 = ScreenPoint(cx + half, cz - half);
                var p11 = ScreenPoint(cx + half, cz + half); var p01 = ScreenPoint(cx - half, cz + half);
                if (p00.z <= 0 || p10.z <= 0 || p11.z <= 0 || p01.z <= 0) continue;
                GL.Begin(GL.QUADS);
                GL.Color(fill);
                GL.Vertex3(p00.x, p00.y, 0); GL.Vertex3(p10.x, p10.y, 0); GL.Vertex3(p11.x, p11.y, 0); GL.Vertex3(p01.x, p01.y, 0);
                GL.End();
                GL.Begin(GL.LINES);
                GL.Color(edge);
                GL.Vertex3(p00.x, p00.y, 0); GL.Vertex3(p10.x, p10.y, 0);
                GL.Vertex3(p10.x, p10.y, 0); GL.Vertex3(p11.x, p11.y, 0);
                GL.Vertex3(p11.x, p11.y, 0); GL.Vertex3(p01.x, p01.y, 0);
                GL.Vertex3(p01.x, p01.y, 0); GL.Vertex3(p00.x, p00.y, 0);
                GL.End();
            }
            GL.PopMatrix();
            Vector3 ScreenPoint(float x, float z) => _camera.WorldToScreenPoint(new Vector3(x, _map.HeightAt(x, z) + 0.08f, z));
        }

        private void DrawRings()
        {
            _lineMaterial ??= Shader.Find("Hidden/Internal-Colored") is Shader lineShader ? new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave } : null;
            if (_lineMaterial == null || _selected.Count == 0) return;
            _lineMaterial.SetPass(0);   // Internal-Colored blends by default
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            GL.Begin(GL.LINES);
            const int segments = 28;
            foreach (var u in _selected)
            {
                var radius = 0.5f;
                GL.Color(new Color(1, 1, 1, u.Type.IsBuilding ? 0.7f : 0.4f));   // soft: the original ring is thin against the ground
                if (u.Type.IsBuilding)
                {
                    radius = 3f;
                    foreach (var p in u.Type.BuilderPoints) radius = Mathf.Max(radius, Mathf.Sqrt(p.X * p.X + p.Z * p.Z) + 0.4f);
                }
                Vector3 previous = default;
                for (var i = 0; i <= segments; i++)
                {
                    var a = i * Mathf.PI * 2 / segments;
                    float x = u.X + Mathf.Cos(a) * radius, z = u.Z + Mathf.Sin(a) * radius;
                    var s = _camera.WorldToScreenPoint(new Vector3(x, _map.HeightAt(x, z) + 0.05f, z));
                    if (i > 0 && s.z > 0 && previous.z > 0)
                    {
                        GL.Vertex3(previous.x, previous.y, 0); GL.Vertex3(s.x, s.y, 0);
                    }
                    previous = s;
                }
            }
            GL.End();
            GL.PopMatrix();
        }

        private void OnGUI()
        {
            if (_game == null) return;
            _label ??= new GUIStyle(GUI.skin.label) { fontSize = 14, normal = { textColor = Color.white } };
            _button ??= new GUIStyle(GUI.skin.button) { fontSize = 12, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            var h = Screen.height;
            if (Event.current.type == EventType.Repaint)
            {
                DrawRings();
                if (_placing != null && GhostOnMap) DrawFootprint(_placing, GhostAt, GhostValid);
                if (_dragging)
                {
                    var m = (Vector2)Input.mousePosition;
                    if ((m - _dragStart).magnitude >= DragThreshold)
                        Rectangle(Rect.MinMaxRect(Mathf.Min(_dragStart.x, m.x), h - Mathf.Max(_dragStart.y, m.y), Mathf.Max(_dragStart.x, m.x), h - Mathf.Min(_dragStart.y, m.y)), new Color(0.3f, 1, 0.3f, 0.9f));
                }
                if (_placing != null)
                {
                    var m = Input.mousePosition;
                    var hint = GhostOnMap && !GhostValid
                        ? $"{GhostReason} - Esc cancels"
                        : "click to place, Esc cancels (Shift keeps placing)";
                    GUI.Label(new Rect(m.x + 16, h - m.y - 8, 460, 24), $"{_game.Types.DisplayName(_placing.Sid)}: {hint}", _label);
                }
            }
            DrawPanel();
        }

        // ---- the unit panel, laid out like the original's (docs/ui/unitpanel.md) ----

        private static readonly Color Brown = new Color(1f, 225 / 255f, 185 / 255f, 1);
        private GUIStyle _name = null!, _num = null!, _numRight = null!, _tip = null!;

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
        private string ProduceTip(UnitType type, PlayerState pl, bool reqsOk)
        {
            var tip = $"<size=15><color=#FFFFFF>{_game.Types.DisplayName(type.Sid)}</color></size>" + PriceLine(_game.World.Cost(type, Human), pl) + TimeLine(type);
            var desc = _game.Types.Description(type.Sid, type.Farm);
            if (desc.Length > 0) tip += $"\n   <color=#ACACAC>{desc}</color>";
            if (!reqsOk) tip += "\n<color=#FF0000>Requires: " + string.Join(", ", _nation.Requires(type.Sid).Select(r => _game.Types.DisplayName(r))) + "</color>";
            return tip;
        }

        private string UpgradeTip(UpgradeType up, PlayerState pl)
        {
            var tip = $"<size=14><color=#FFFFFF>{_game.Types.UpgradeName(up.Id, up.Value)}</color></size>" + PriceLine(up.Price, pl);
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

        private void DrawPanel()
        {
            var buildings = _selected.Where(u => u.Type.IsBuilding).ToList();
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            if (_selected.Count == 0) { _panel = default; return; }
            _name ??= new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = Brown } };
            _num ??= new GUIStyle(_name) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
            _numRight ??= new GUIStyle(_name) { fontSize = 13, alignment = TextAnchor.LowerRight };
            _tip ??= new GUIStyle(_name) { fontSize = 12, wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft };
            var pl = _game.World.Player(Human);

            // frame: params 209 x 142 at the bottom left, the control side to its right up to the minimap's width
            float width = Screen.width - 289, top = Screen.height - 142f;
            _panel = new Rect(0, top - 9, width, 151);
            var controlLeft = 209f;
            var controlWidth = width - 209 - 35;
            Sprite("unitpanel.leftbackground", new Rect(0, top, 209, 142));
            Sprite("unitpanel.rightbackground", new Rect(controlLeft, top, 1663, 142), controlWidth);
            Sprite("unitpanel.topframe", new Rect(0, top - 9, 1872, 15), width - 35);
            Sprite("unitpanel.bottomframe", new Rect(0, top + 136, 1872, 15), width - 35);
            Sprite("unitpanel.rightframe", new Rect(width - 35, top - 9, 35, 160));

            // the first selected thing is shown; more than one type shows the list instead
            var types = _selected.GroupBy(u => u.Type.Sid).ToList();
            var single = types.Count == 1;
            var lead = _selected[0];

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
            }

            // the control side: icons in three rows, filled by column
            var buttons = new List<(string Text, float Alpha, bool Dark, System.Action Click, UiIcons.Icon? Icon, string Corner, float Progress, string Tip)>();
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            if (!single)
            {
                foreach (var g in types)
                {
                    var first = g.First();
                    var list = g.ToList();
                    var tipName = _game.Types.DisplayName(g.Key);
                    buttons.Add((tipName, 1, false, () => { _selected.RemoveAll(u => u.Type.Sid != first.Type.Sid); }, UiIconOf(first, out var ic) ? ic : (UiIcons.Icon?)null, list.Count.ToString(), 0, "<color=#FFFFFF>" + tipName + "</color>"));
                }
            }
            else if (buildings.Count == 1 && mobile.Count == 0 && lead.Built)
            {
                var b = lead;
                foreach (var sid in _nation.Produces(b.Type.Sid).OrderBy(s => s))
                {
                    if (!_game.Types.Has(sid) || (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(sid))) continue;
                    var type = _game.Types.Get(sid);
                    var reqs = _nation.Requires(sid).All(r => _game.World.BuiltCount(Human, r) > 0);
                    var pay = pl.CanPay(_game.World.Cost(type, Human));
                    var s = sid;
                    var queued = b.Queued(sid);
                    var head = b.Training && b.Queued().First().Sid == sid;
                    buttons.Add(($"{_game.Types.DisplayName(sid)}   {Price(type)}", pay ? 1 : 0.4f, !reqs, () => _game.Train(b, s), _icons.Unit(sid, out var ic) ? ic : (UiIcons.Icon?)null, queued > 0 ? queued.ToString() : "", head ? b.TrainFraction : 0, ProduceTip(type, pl, reqs)));
                }
                if (pl.Upgrades != null)
                    foreach (var up in pl.Upgrades.All.Where(u => u.Place == b.Type.Sid).OrderBy(u => u.Id))
                    {
                        if (!_game.World.CanResearch(b, up.Id)) continue;
                        var id = up.Id;
                        buttons.Add(($"{_game.Types.UpgradeName(id, up.Value)}   {PriceOf(up.Price)}", pl.CanPay(up.Price) ? 1 : 0.4f, false, () => _game.Research(b, id), _icons.Upgrade(id, out var ic) ? ic : (UiIcons.Icon?)null, "", 0, UpgradeTip(up, pl)));
                    }
            }
            else if (peasants.Count > 0)
            {
                foreach (var role in BuildRoles)
                {
                    var type = _nation.Role(role);
                    if (type == null || !type.IsBuilding) continue;
                    var reqs = _nation.Requires(type.Sid).All(r => _game.World.BuiltCount(Human, r) > 0);
                    var pay = pl.CanPay(_game.World.Cost(type, Human));
                    var t = type;
                    buttons.Add(($"{_game.Types.DisplayName(type.Sid)}   {Price(type)}", pay ? 1 : 0.4f, !reqs, () => _placing = t, _icons.Building(type.Sid, out var ic) ? ic : (UiIcons.Icon?)null, "", 0, ProduceTip(type, pl, reqs)));
                }
            }

            var maxColumns = Mathf.Min(Mathf.FloorToInt((Screen.width - 270 - 220 - 2) / 46f), 35);
            var tip = "";
            for (var i = 0; i < buttons.Count && i / 3 < maxColumns; i++)
            {
                var (text, alpha, dark, click, icon, corner, progress, _) = buttons[i];
                var r = new Rect(controlLeft + 12 + (i / 3) * 46, top + 2 + (i % 3) * 47, 46, 46);
                if (icon.HasValue) UiIcons.Draw(r, icon.Value, alpha);
                else Rectangle(r, Brown, 1);
                if (dark) { var old = GUI.color; GUI.color = new Color(0, 0, 0, 0.75f); GUI.DrawTexture(r, _white); GUI.color = old; }
                if (corner.Length > 0) Text(new Rect(r.x + 2, r.y, r.width - 4, r.height - 1), corner, _numRight);
                if (progress > 0)
                {
                    Sprite("icons.progress.frame", new Rect(r.x + 2, r.yMax - 8, 42, 6));
                    Sprite("icons.progress.background", new Rect(r.x + 3, r.yMax - 7, 40, 4));
                    Sprite("icons.progress.meter", new Rect(r.x + 3, r.yMax - 7, 40, 4), 40 * progress);
                }
                if (r.Contains(Event.current.mousePosition))
                {
                    tip = buttons[i].Tip;
                    if (Event.current.type == EventType.MouseDown && Event.current.button == 0) { click(); Event.current.Use(); }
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
