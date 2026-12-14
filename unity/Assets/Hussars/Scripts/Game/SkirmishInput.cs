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
        public Vector2 GhostAt { get; private set; }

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
            GhostValid = _placing != null && !overPanel && Ground(mouse, out var gx0, out var gz0) && (GhostAt = new Vector2(gx0, gz0)) == GhostAt;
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
            var peasants = _selected.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var site = _game.Build(_placing.Sid, x, z, peasants);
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

        private void OnGUI()
        {
            if (_game == null) return;
            _label ??= new GUIStyle(GUI.skin.label) { fontSize = 14, normal = { textColor = Color.white } };
            _button ??= new GUIStyle(GUI.skin.button) { fontSize = 12, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            var h = Screen.height;
            if (Event.current.type == EventType.Repaint)
            {
                foreach (var u in _selected)
                {
                    var p = ScreenOf(u);
                    var r = u.Type.IsBuilding ? new Rect(p.x - 42, h - p.y - 36, 84, 60) : new Rect(p.x - 12, h - p.y - 4, 24, 36);
                    Rectangle(r, new Color(0.4f, 1, 0.4f, 0.95f), 1.5f);
                }
                if (_dragging)
                {
                    var m = (Vector2)Input.mousePosition;
                    if ((m - _dragStart).magnitude >= DragThreshold)
                        Rectangle(Rect.MinMaxRect(Mathf.Min(_dragStart.x, m.x), h - Mathf.Max(_dragStart.y, m.y), Mathf.Max(_dragStart.x, m.x), h - Mathf.Min(_dragStart.y, m.y)), new Color(0.3f, 1, 0.3f, 0.9f));
                }
                if (_placing != null)
                {
                    var m = Input.mousePosition;
                    GUI.Label(new Rect(m.x + 16, h - m.y - 8, 400, 24), $"{_placing.Sid}: click to place, Esc cancels (Shift keeps placing)", _label);
                    if (Ground(m, out var gx, out var gz))
                    {
                        var s = _camera.WorldToScreenPoint(new Vector3(gx, _map.HeightAt(gx, gz), gz));
                        var blocked = _game.World.Grid != null && _game.World.Grid.Blocked(gx, gz);
                        Rectangle(new Rect(s.x - 30, h - s.y - 20, 60, 40), blocked ? Color.red : Color.green, 2);
                    }
                }
            }
            DrawPanel();
        }

        private void DrawPanel()
        {
            var w = 560f;
            var rows = new List<System.Action<Rect>>();
            string title = "";
            var buildings = _selected.Where(u => u.Type.IsBuilding).ToList();
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var pl = _game.World.Player(Human);
            var buttons = new List<(string Text, bool Enabled, System.Action Click, UiIcons.Icon? Icon)>();

            if (buildings.Count == 1 && mobile.Count == 0)
            {
                var b = buildings[0];
                title = b.Built ? $"{b.Type.Sid}{(b.Training ? "  (training)" : "")}" : $"{b.Type.Sid}: under construction";
                if (b.Built)
                {
                    foreach (var sid in _nation.Produces(b.Type.Sid).OrderBy(s => s))
                    {
                        if (!_game.Types.Has(sid) || (pl.EnabledUnits != null && !pl.EnabledUnits.Contains(sid))) continue;
                        var type = _game.Types.Get(sid);
                        var ok = pl.CanPay(_game.World.Cost(type, Human)) && _nation.Requires(sid).All(r => _game.World.BuiltCount(Human, r) > 0);
                        var s = sid;
                        buttons.Add(($"{sid}\n{Price(type)}", ok, () => _game.Train(b, s), _icons.Unit(sid, out var ic) ? ic : (UiIcons.Icon?)null));
                    }
                    if (pl.Upgrades != null)
                        foreach (var up in pl.Upgrades.All.Where(u => u.Place == b.Type.Sid).OrderBy(u => u.Id))
                        {
                            if (!_game.World.CanResearch(b, up.Id)) continue;
                            var ok = pl.CanPay(up.Price);
                            var id = up.Id;
                            buttons.Add(($"Research {id}\n{PriceOf(up.Price)}", ok, () => _game.Research(b, id), _icons.Upgrade(id, out var ic) ? ic : (UiIcons.Icon?)null));
                        }
                }
            }
            else if (peasants.Count > 0)
            {
                title = $"{mobile.Count} selected: build";
                foreach (var role in BuildRoles)
                {
                    var type = _nation.Role(role);
                    if (type == null || !type.IsBuilding) continue;
                    var ok = pl.CanPay(_game.World.Cost(type, Human)) && _nation.Requires(type.Sid).All(r => _game.World.BuiltCount(Human, r) > 0);
                    var t = type;
                    buttons.Add(($"{type.Sid}\n{Price(type)}", ok, () => _placing = t, _icons.Building(type.Sid, out var ic) ? ic : (UiIcons.Icon?)null));
                }
            }
            else if (_selected.Count > 0)
            {
                title = $"{_selected.Count} selected: " + string.Join(", ", _selected.GroupBy(u => u.Type.Sid).Select(g => $"{g.Count()} {g.Key}"));
            }

            if (title.Length == 0) { _panel = default; return; }
            const float bw = 56, bh = 56;
            var cols = 8;
            var lines = (buttons.Count + cols - 1) / cols;
            var height = 34 + lines * (bh + 3) + 8;
            _panel = new Rect(8, Screen.height - height - 8, w, height);
            var old = GUI.color;
            GUI.color = new Color(0.1f, 0.075f, 0.05f, 0.9f);
            GUI.DrawTexture(_panel, _white);
            GUI.color = old;
            Rectangle(_panel, new Color(0.45f, 0.36f, 0.24f), 2);
            GUI.Label(new Rect(_panel.x + 10, _panel.y + 4, _panel.width - 20, 26), title, _label);
            var tip = "";
            for (var i = 0; i < buttons.Count; i++)
            {
                var r = new Rect(_panel.x + 8 + (i % cols) * (bw + 4), _panel.y + 32 + (i / cols) * (bh + 3), bw, bh);
                var (text, enabled, click, icon) = buttons[i];
                if (icon.HasValue)
                {
                    UiIcons.Draw(r, icon.Value, enabled);
                    Rectangle(r, enabled ? new Color(0.45f, 0.36f, 0.24f) : new Color(0.25f, 0.2f, 0.15f), 1);
                    if (enabled && GUI.Button(r, GUIContent.none, GUIStyle.none)) click();
                }
                else
                {
                    var was = GUI.enabled;
                    GUI.enabled = enabled;
                    if (GUI.Button(r, text, _button)) click();
                    GUI.enabled = was;
                }
                if (r.Contains(Event.current.mousePosition)) tip = text.Replace("\n", "   ");
            }
            if (tip.Length > 0)
            {
                GUI.color = new Color(0.1f, 0.075f, 0.05f, 1); GUI.DrawTexture(new Rect(_panel.x + 4, _panel.y + 4, _panel.width - 8, 26), _white); GUI.color = Color.white;
                GUI.Label(new Rect(_panel.x + 10, _panel.y + 4, _panel.width - 20, 26), tip, _label);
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
