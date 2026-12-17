#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.AI;
using Hussars.Formats;
using Hussars.Game.Cameras;
using Hussars.Game.Rendering;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// The player's hands in a skirmish (PLAN R1): click or drag a box to select your units and buildings; right-click to order: the ground is a move
    /// (Ctrl or armed A: attack-move), an enemy is an attack, a tree, stone or field is gathering, an unfinished or damaged building of yours is help with building or repair, a mine of
    /// yours is going in; with only buildings selected it sets their rally point. Shift while ordering queues the order behind the current one.
    /// A arms attack-move, R attack-ground (attack point), G guard (click a friendly unit), P patrol (click the ground); RMB cancels the mode and Esc clears modes and placing.
    /// With peasants selected the panel lists the buildings to place; with a building selected it lists what it trains and researches.
    /// S stands ground, C cancels it, Ctrl+S stops, Pause / Ctrl+Shift+P pauses, Space centres on the selection, + and - change the speed,
    /// 0-9 are control groups (Ctrl sets, Shift adds), Ctrl+P or ` (or the button under the population) selects the idle peasants. A lone officer's panel forms a squad of nearby soldiers (with a drummer); J, K and L set line, column and square; clicking a squad member selects the squad and squads move as a block. Everything goes through <see cref="SkirmishSession"/>'s commands.
    /// </summary>
    public sealed partial class SkirmishInput : MonoBehaviour
    {
        private const float UnitRadius = 20, BuildingRadius = 48, DragThreshold = 6;
        private static readonly string[] ResourceLetters = { "", "F", "W", "S", "G", "I", "C" };

        private SkirmishSession _game = null!;
        private Camera _camera = null!;
        private AiNation _nation = null!;
        private MapTerrain _map = null!;
        private readonly List<Unit> _selected = new List<Unit>();
        private Vector2 _dragStart;
        private bool _dragging;
        private UnitType? _placing;
        private enum InputMode { None, AttackMove, AttackGround, Guard, Patrol }
        private InputMode _mode;
        /// <summary>True while an order mode is armed (A attack-move, R attack-ground, G guard, P patrol).</summary>
        public bool HasOrderMode => _mode != InputMode.None;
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
        private Vector2? _scriptedGhost;

        /// <summary>Scripted runs (HUSSARS_AUTO ghost=wall|gate): arms placement with the ghost fixed at a valid map spot, ignoring the real mouse.</summary>
        public void ScriptGhost(UnitType type, float x, float z)
        {
            _placing = type;
            _scriptedGhost = new Vector2(x, z);
        }

        /// <summary>Opening the game menu or the end screen cancels building placement and armed order modes (onshortcut.inc 904-926).</summary>
        public void CancelInput()
        {
            _placing = null;
            _scriptedGhost = null;
            _mode = InputMode.None;
            _dragging = false;
        }

        private UiIcons _icons = null!;

        public SkirmishAudio? Audio;
        /// <summary>Event-log sink wired to <see cref="Rendering.Hud.Log"/>; panel failures (not enough resources) go here.</summary>
        public System.Action<string>? Notify;

        private readonly Dictionary<string, Texture2D> _cursorTextures = new Dictionary<string, Texture2D>();
        private string _cursorName = "";

        public void Init(SkirmishSession game, Camera camera, UiIcons icons, GameInstall install)
        {
            _game = game; _camera = camera; _map = game.Map.Terrain; _icons = icons;
            _nation = AiNation.FromScript(game.Types.NationData.Country, sid => game.Types.Has(sid) ? game.Types.Get(sid) : null);
            _white = Texture2D.whiteTexture;
            LoadCursors(install);
        }

        private void OnDisable()
        {
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            _cursorName = "crDefault";
        }

        /// <summary>Original cursors (data/cursors/cursors.lib + textures/bmp): axe for wood, pickaxe for stone among them.</summary>
        private void LoadCursors(GameInstall install)
        {
            var dir = Path.Combine(install.DataDir, "cursors", "textures", "bmp");
            void Load(string cursor, string file)
            {
                try
                {
                    var path = Path.Combine(dir, file + ".bmp");
                    if (!File.Exists(path)) return;
                    var image = ImageReader.Read(path);
                    var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                    var flipped = new byte[image.Pixels.Length];
                    var row = image.Width * 4;
                    for (var y = 0; y < image.Height; y++)
                    {
                        Buffer.BlockCopy(image.Pixels, (image.Height - 1 - y) * row, flipped, y * row, row);
                        if (!image.HasAlpha) for (var x = 3; x < row; x += 4) flipped[y * row + x] = 255;
                    }
                    tex.LoadRawTextureData(flipped); tex.Apply();
                    _cursorTextures[cursor] = tex;
                }
                catch (Exception e) { Debug.LogWarning("[Hussars] cursor not loaded: " + e.Message); }
            }
            Load("crDefault", "default");
            Load("crAttack", "attack");
            Load("crGainFood", "gainfood");
            Load("crGainWood", "gainwood");
            Load("crGainStone", "gainstone");
            Load("crConstruct", "construct");
            Load("crGoInside", "gotomine");
        }

        private static Vector2 CursorHotspot(string cursor)
        {
            switch (cursor)
            {
                case "crAttack": return new Vector2(2, 3);
                case "crGainWood": return new Vector2(2, 1);
                case "crGainFood":
                case "crGainStone":
                case "crConstruct":
                case "crGoInside": return new Vector2(1, 1);
                default: return Vector2.zero;
            }
        }

        /// <summary>docs/ui/input.md / doupdatecursor.inc: resource under selected peasants shows the axe/pickaxe, enemies attack, own work sites construct.</summary>
        private void UpdateCursor(Vector2 mouse, bool overPanel)
        {
            if (overPanel || _dragging) { SetCursor("crDefault"); return; }
            if (_placing != null) { SetCursor(GhostOnMap && !GhostValid ? "crDefault" : "crConstruct"); return; }
            if (_mode == InputMode.AttackMove || _mode == InputMode.AttackGround) { SetCursor("crAttack"); return; }
            if (_mode != InputMode.None) { SetCursor("crDefault"); return; }
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            if (peasants.Count > 0 && Ground(mouse, out var gx, out var gz))
            {
                ResourceNode? best = null;
                var bestD = 3f * 3f;
                foreach (var r in _game.World.Resources)
                {
                    if (r.Gone) continue;
                    float dx = r.X - gx, dz = r.Z - gz, d = dx * dx + dz * dz;
                    if (d >= bestD) continue;
                    if (r.Type == PlayerState.Wood || r.Type == PlayerState.Stone || (r.Type == PlayerState.Food && r.Ripe)) { best = r; bestD = d; }
                }
                if (best != null)
                {
                    SetCursor(best.Type == PlayerState.Wood ? "crGainWood" : best.Type == PlayerState.Stone ? "crGainStone" : "crGainFood");
                    return;
                }
            }
            if (mobile.Any(u => u.Type.Weapons.Count > 0) && Pick(mouse, u => u.Player >= 0 && !_game.World.AreAllies(u.Player, Human)) != null)
            {
                SetCursor("crAttack");
                return;
            }
            if (peasants.Count > 0)
            {
                var own = Pick(mouse, u => u.Player == Human && u.Type.IsBuilding);
                if (own != null)
                {
                    if (!own.Built || own.Hp < own.Type.MaxHp) { SetCursor("crConstruct"); return; }
                    if (own.Type.Usage == 7) { SetCursor("crGoInside"); return; }
                }
            }
            SetCursor("crDefault");
        }

        private void SetCursor(string cursor)
        {
            if (cursor == _cursorName) return;
            _cursorName = cursor;
            if (cursor == "crDefault" || !_cursorTextures.TryGetValue(cursor, out var texture))
                Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            else
                Cursor.SetCursor(texture, CursorHotspot(cursor), CursorMode.Auto);
        }

        /// <summary>Scripted runs (HUSSARS_AUTO): select all own units/buildings of a sid.</summary>
        public void SelectType(string sid)
        {
            _selected.Clear();
            _selected.AddRange(_game.World.Units.Where(u => u.Player == Human && !u.Dead && u.Inside == null && u.Type.Sid == sid));
            if (_selected.Count > 0) Audio?.PlayAck(_selected[0].Type);
        }

        /// <summary>Scripted runs (HUSSARS_AUTO selectall): the Ctrl+click / double-click select-all-of-type action for a sid; logs the resulting selection size.</summary>
        public string ScriptSelectAllOfType(string sid, bool shift)
        {
            Unit? hit = null;
            foreach (var u in _game.World.Units)
            {
                if (u.Player != Human || u.Dead || u.Inside != null) continue;
                if (u.Squad == null && u.Type.Sid == sid) { hit = u; break; }
                if (hit == null && SelectionType(u) == sid) hit = u;
            }
            if (hit == null) return "no " + sid;
            SelectAllOfType(hit, shift);
            return $"{_selected.Count} selected ({string.Join(",", _selected.GroupBy(u => SelectionType(u)).Select(g => g.Key + ":" + g.Count()))})";
        }

        /// <summary>
        /// Scripted runs (HUSSARS_AUTO rally=dx,dz / rallyworld=x,z): the right-click rally action for the current building-only selection.
        /// Returns a one-line result for the auto log.
        /// </summary>
        public string ScriptRally(float x, float z)
        {
            if (_game == null) return "no game";
            if (_selected.Count == 0) return "no selection";
            if (_selected.Any(u => !u.Type.IsBuilding)) return "units selected";
            var rally = _selected.Where(CanRally).ToList();
            if (rally.Count == 0) return "no rally building selected";
            _game.SetRally(rally, x, z);
            return $"{rally.Count} buildings at {x:0.0},{z:0.0} [{string.Join(",", rally.Select(b => b.Type.Sid))}]";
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
                if (u.Dead || u.Inside != null || !test(u)) continue;
                if (u.Type.IsBuilding && BuildingScreenRect(u) is Rect box)
                {
                    // the whole building on screen picks it; nearer its centre wins between overlapping ones
                    if (!box.Contains(pixel)) continue;
                    var e = Vector2.Distance(box.center, pixel) / (0.5f * box.size.magnitude);
                    if (e < bestD) { best = u; bestD = e; }
                    continue;
                }
                var d = Vector2.Distance(ScreenOf(u), pixel);
                var reach = u.Type.IsBuilding ? BuildingRadius : UnitRadius;
                if (d < reach && d / reach < bestD) { best = u; bestD = d / reach; }
            }
            return best;
        }

        /// <summary>The screen rectangle of a building: its footprint (from the builder outline) and a box above it.
        /// shortcut: box height is 2.5 footprint radii, not the model's bounds; use the visual's render bounds if tall towers miss.</summary>
        private Rect? BuildingScreenRect(Unit u)
        {
            var points = u.Type.BuilderPoints;
            if (points.Length == 0) return null;
            var r = 0f;
            foreach (var (px, pz) in points) r = Mathf.Max(r, Mathf.Sqrt(px * px + pz * pz));
            var y = _map.HeightAt(u.X, u.Z);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (var i = 0; i < 8; i++)
            {
                var p = _camera.WorldToScreenPoint(new Vector3(u.X + ((i & 1) == 0 ? -r : r), y + ((i & 2) == 0 ? 0 : 2.5f * r), u.Z + ((i & 4) == 0 ? -r : r)));
                if (p.z <= 0) return null;
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
            }
            return Rect.MinMaxRect(minX, minY, maxX, maxY);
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
            DrawWorldRings();
            var mouse = (Vector2)Input.mousePosition;   // bottom-left origin
            // HUD rects (Hud, _panel, IdleRect) are IMGUI top-left pixels; the minimap works in bottom-left pixels like the mouse
            var top = new Vector2(mouse.x, Screen.height - mouse.y);
            var overIdle = IdleRect.Contains(top);
            var overPanel = overIdle || _panel.Contains(top);
            var overHud = overPanel || Minimap.Contains(mouse)
                || Hud.ResourceBarRect().Contains(top) || Hud.MenuButtonRect().Contains(top) || Hud.PopulationRect().Contains(top);
            var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

            if (Input.GetKeyDown(KeyCode.Escape)) { _placing = null; _mode = InputMode.None; }
            if (_placing == null) _scriptedGhost = null;
            if (_placing != null && _scriptedGhost is Vector2 sg)
            {
                _ghostCheck = _game.CheckPlacement(_placing, sg.x, sg.y);
                GhostAt = new Vector2(_ghostCheck.X, _ghostCheck.Z);
                GhostOnMap = true;
                GhostValid = _ghostCheck.Valid;
                GhostReason = _ghostCheck.Reason;
            }
            else if (_placing != null && !overHud && Ground(mouse, out var gx0, out var gz0))
            {
                _ghostCheck = _game.CheckPlacement(_placing, gx0, gz0);
                GhostAt = new Vector2(_ghostCheck.X, _ghostCheck.Z);
                GhostOnMap = true;
                GhostValid = _ghostCheck.Valid;
                GhostReason = _ghostCheck.Reason;
            }
            else { GhostOnMap = false; GhostValid = false; GhostReason = ""; }
            // the original: Pause / Ctrl+Shift+P toggles pause, Space centres on the selection (docs/ui/input.md)
            if (Input.GetKeyDown(KeyCode.Pause) || (ctrl && shift && Input.GetKeyDown(KeyCode.P))) _game.Paused = !_game.Paused;
            if (Input.GetKeyDown(KeyCode.Space) && _selected.Count > 0)
            {
                var rig = GetComponent<RtsCameraController>();
                if (rig != null) CentreOn(rig, _selected);
            }
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) _game.Speed = Mathf.Min(16, _game.Speed * 2);
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) _game.Speed = Mathf.Max(0.25f, _game.Speed / 2);
            // the original: S stand ground, C cancel it, Ctrl+S stop, F fill squad (docs/ui/input.md)
            if (Input.GetKeyDown(KeyCode.S) && !alt)
            {
                if (ctrl) _game.Stop(_selected);
                else _game.StandGround(_selected, true);
            }
            if (!ctrl && !alt && Input.GetKeyDown(KeyCode.C)) _game.StandGround(_selected, false);
            if (!ctrl && !alt && Input.GetKeyDown(KeyCode.F)) _game.Fill(_selected);
            ControlGroups(ctrl, shift);
            if (!ctrl && Input.GetKeyDown(KeyCode.J)) ChooseFormation(0);
            if (!ctrl && Input.GetKeyDown(KeyCode.K)) ChooseFormation(1);
            if (!ctrl && Input.GetKeyDown(KeyCode.L)) ChooseFormation(2);
            if ((ctrl && !shift && Input.GetKeyDown(KeyCode.P)) || (!ctrl && Input.GetKeyDown(KeyCode.BackQuote)) || (overIdle && Input.GetMouseButtonDown(0))) SelectIdlePeasants();
            if (!ctrl && !alt)
            {
                // order modes: A attack-move, R attack-ground (attack point), P patrol, G guard; G again cancels guard
                // shortcut: plain keys on any selection; no panel-mode gating or bartprepare check for R (any projectile unit fires at the point, others attack-move)
                if (Input.GetKeyDown(KeyCode.A)) _mode = _mode == InputMode.AttackMove ? InputMode.None : InputMode.AttackMove;
                else if (Input.GetKeyDown(KeyCode.R)) _mode = _mode == InputMode.AttackGround ? InputMode.None : InputMode.AttackGround;
                else if (Input.GetKeyDown(KeyCode.P)) _mode = _mode == InputMode.Patrol ? InputMode.None : InputMode.Patrol;
                else if (Input.GetKeyDown(KeyCode.G))
                {
                    if (_mode == InputMode.Guard) _mode = InputMode.None;
                    else if (_selected.Any(u => u.IsGuarding)) { _mode = InputMode.None; _game.Stop(_selected); }
                    else if (_selected.Any(u => !u.Type.IsBuilding)) _mode = InputMode.Guard;
                }
            }

            if (Input.GetMouseButtonDown(0) && !alt && !overHud)
            {
                if (_placing != null) { PlaceAt(mouse, shift); return; }
                if (_mode == InputMode.AttackMove) _mode = InputMode.None;   // original: LMB down clears attack mode
                _dragStart = mouse; _dragging = true;
            }
            if (_dragging && Input.GetMouseButtonUp(0))
            {
                _dragging = false;
                if ((mouse - _dragStart).magnitude < DragThreshold)
                {
                    if (!overHud)
                    {
                        if (_mode != InputMode.None) ModeClick(mouse, shift);
                        else Click(mouse, shift, ctrl);
                    }
                }
                else
                {
                    Box(Rect.MinMaxRect(Mathf.Min(_dragStart.x, mouse.x), Mathf.Min(_dragStart.y, mouse.y), Mathf.Max(_dragStart.x, mouse.x), Mathf.Max(_dragStart.y, mouse.y)), shift);
                    _mode = InputMode.None;
                }
            }
            if (Input.GetMouseButtonDown(1) && !overHud)
            {
                if (_placing != null) _placing = null;
                else if (_mode == InputMode.Guard || _mode == InputMode.Patrol || _mode == InputMode.AttackGround) _mode = InputMode.None;   // original RMB cancels these modes
                else
                {
                    var attackMove = ctrl || _mode == InputMode.AttackMove;
                    if (_mode == InputMode.AttackMove) _mode = InputMode.None;
                    Order(mouse, attackMove, shift);
                }
            }
            UpdateCursor(mouse, overHud);
        }

        private float _lastClickAt = -10f;
        private Vector2 _lastClickPos;
        private Unit? _lastClickUnit;

        /// <summary>
        /// The type a unit counts as in selection rules: a squad's officer and drummer resolve to the squad's soldier type
        /// (_unit_GetUnitForSelectionByType / _unit_SelectSquadUnit).
        /// </summary>
        private static string SelectionType(Unit u)
        {
            var sq = u.Squad;
            if (sq != null && (u == sq.Officer || u == sq.Drummer))
            {
                var soldier = sq.Members.FirstOrDefault(m => !m.Dead && m != sq.Officer && m != sq.Drummer);
                if (soldier != null) return soldier.Type.Sid;
            }
            return u.Type.Sid;
        }

        /// <summary>
        /// _misc_SelectAllUnitsOfType(cid, id, True, False, Shift, squadSel): every own object of that type on the map (units and
        /// buildings; officers/drummers count as their squad's soldiers, squads are included whole). Shift keeps the selection and adds.
        /// </summary>
        private void SelectAllOfType(Unit hit, bool shift)
        {
            var sid = SelectionType(hit);
            var found = new List<Unit>();
            var squads = new HashSet<Squad>();
            foreach (var u in _game.World.Units)
            {
                if (u.Player != Human || u.Dead || u.Inside != null) continue;
                var sq = u.Squad;
                if (sq != null)
                {
                    if (squads.Add(sq) && sq.Members.Any(m => !m.Dead && m.Inside == null && SelectionType(m) == sid))
                        foreach (var m in sq.Members)
                            if (!m.Dead && m.Inside == null) found.Add(m);
                }
                else if (u.Type.Sid == sid) found.Add(u);
            }
            if (!shift) _selected.Clear();
            foreach (var u in found) if (!_selected.Contains(u)) _selected.Add(u);
            if (found.Count > 0) Audio?.PlayAck(hit.Type);
        }

        private void Click(Vector2 pixel, bool add, bool ctrl)
        {
            var hit = Pick(pixel, u => u.Player == Human && !u.Type.IsBuilding) ?? Pick(pixel, u => u.Player == Human && u.Type.IsBuilding);
            var now = Time.unscaledTime;
            // GUI double click on the same object within 0.35 s and 8 px (engine double-click window is not in the scripts)
            var dbl = hit != null && hit == _lastClickUnit && now - _lastClickAt <= 0.35f && (pixel - _lastClickPos).magnitude <= 8f;
            _lastClickAt = now; _lastClickPos = pixel; _lastClickUnit = hit;
            if (hit != null && (ctrl || dbl)) { SelectAllOfType(hit, add); return; }
            if (hit == null)
            {
                // empty ground clears unless Shift/Ctrl keeps the selection (onmousedown.inc 346-357)
                if (!add && !ctrl) _selected.Clear();
                return;
            }
            if (!add) _selected.Clear();
            // a squad member selects its whole squad (TSquad.fSelected)
            foreach (var u in hit.Squad?.Members ?? new List<Unit> { hit })
                if (!u.Dead && !_selected.Contains(u)) _selected.Add(u);
            Audio?.PlayAck(hit.Type);
        }

        // ---- squads and formations (docs/ui/input.md "Formations", docs/ui/unitpanel.md "Squad and formation buttons") ----

        // gint_gui_officer_selectedformation: the formation type and size the next squad is formed in.
        // shortcut: starts at line, 15 soldiers; the original's starting preset is not read yet
        private int _formType, _formSize;

        private List<Squad> SelectedSquads() => _selected.Where(u => u.Squad != null).Select(u => u.Squad!).Distinct().ToList();

        /// <summary>J / K / L (squad|rank, column, square): selected squads change formation; with none, it presets the officer's next squad.</summary>
        private void ChooseFormation(int type)
        {
            if (SelectedSquads().Count > 0) _game.SetFormation(_selected, type);
            else _formType = type;
        }

        private void FormSquadFrom(Unit officer, string sid)
        {
            var sq = _game.FormSquad(officer, sid, _formType, _formSize);
            if (sq == null) return;
            _selected.Clear();
            _selected.AddRange(sq.Members);
        }

        private UiIcons.Icon? ControlIcon(string name) => _icons.TryGet("icons.control." + name, out var ic) ? ic : (UiIcons.Icon?)null;

        private void Box(Rect rect, bool add)
        {
            var inside = _game.World.Units.Where(u => !u.Dead && u.Player == Human && !u.Type.IsBuilding && rect.Contains(ScreenOf(u))).ToList();
            if (inside.Count == 0) return;
            if (!add) _selected.Clear();
            foreach (var u in inside) if (!_selected.Contains(u)) _selected.Add(u);
            Audio?.PlayAck(inside[0].Type);
        }

        // ---- control groups (docs/ui/input.md "Control groups", onshortcut.inc 668-806) ----

        private readonly List<Unit>[] _groups = Enumerable.Range(0, 10).Select(_ => new List<Unit>()).ToArray();
        private int _lastGroup = -1;
        private float _lastGroupTime;

        /// <summary>1..9, 0 select a group (pressed twice quickly: the camera centres on it); Ctrl+N makes the selection the group (replace,
        /// so Ctrl+N with nothing selected empties it); Shift+N adds the selection. Groups may hold buildings.</summary>
        private void ControlGroups(bool ctrl, bool shift)
        {
            for (var n = 0; n < 10; n++)
            {
                if (!Input.GetKeyDown(KeyCode.Alpha0 + n)) continue;
                var group = _groups[n];
                group.RemoveAll(u => u.Dead);
                if (ctrl) { group.Clear(); group.AddRange(_selected); }
                else if (shift) group.AddRange(_selected.Where(u => !group.Contains(u)));
                else
                {
                    _selected.Clear();
                    _selected.AddRange(group);
                    if (group.Count > 0) Audio?.PlayAck(group[0].Type);
                    // shortcut: "double" is two presses within 0.4 s; the original uses the system double-click time
                    var rig = GetComponent<RtsCameraController>();
                    if (n == _lastGroup && Time.unscaledTime - _lastGroupTime < 0.4f && group.Count > 0 && rig != null) CentreOn(rig, group);
                    _lastGroup = n; _lastGroupTime = Time.unscaledTime;
                }
            }
        }

        /// <summary>Scripted runs: centre the camera on the current selection (the Space action).</summary>
        public void CenterOnSelection()
        {
            var rig = GetComponent<RtsCameraController>();
            if (rig != null && _selected.Count > 0) CentreOn(rig, _selected);
        }

        /// <summary>Scripted runs: centre the camera on a world point (HUSSARS_AUTO center).</summary>
        public void CenterOnPoint(float x, float z)
        {
            var rig = GetComponent<RtsCameraController>();
            if (rig == null) return;
            var model = rig.Model;
            model.X = model.TargetX = Mathf.Clamp(x, model.S.MinX, model.S.MaxX);
            model.Z = model.TargetZ = Mathf.Clamp(z, model.S.MinZ, model.S.MaxZ);
        }

        private static void CentreOn(RtsCameraController rig, List<Unit> units)
        {
            var model = rig.Model;
            model.X = model.TargetX = Mathf.Clamp(units.Average(u => u.X), model.S.MinX, model.S.MaxX);
            model.Z = model.TargetZ = Mathf.Clamp(units.Average(u => u.Z), model.S.MinZ, model.S.MaxZ);
        }

        // ---- idle peasants (input.md: Ctrl+P, alt `; hud.md "Idle peasants / idle mines") ----

        /// <summary>The idle-peasant button under the population counter: icons.control.idlepeasants 46x46 at (3, 64).</summary>
        private static readonly Rect IdleRect = new Rect(3, 64, 46, 46);

        private List<Unit> IdlePeasants() => _game.World.Units.Where(u => u.Player == Human && !u.Dead && u.Idle && u.Type.Usage == UnitType.UsagePeasant).ToList();

        /// <summary>select|idlepeasants: the selection becomes every idle peasant ("Select all idle peasants").</summary>
        private void SelectIdlePeasants()
        {
            var idle = IdlePeasants();
            if (idle.Count == 0) return;
            _selected.Clear();
            _selected.AddRange(idle);
            Audio?.PlayAck(idle[0].Type);
        }

        private void DrawIdleButton()
        {
            var count = IdlePeasants().Count;
            Sprite("icons.control.idlepeasants", IdleRect, -1, count > 0 ? 1 : 0.4f);
            _idleCount ??= new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, normal = { textColor = Brown } };
            if (count > 0) Text(new Rect(IdleRect.x + 3, IdleRect.y, 40, 20), count.ToString(), _idleCount);
            var m = Input.mousePosition;
            if (IdleRect.Contains(new Vector2(m.x, Screen.height - m.y)))
                Text(new Rect(IdleRect.xMax + 6, IdleRect.y + 12, 400, 22), _game.Types.Text("gui", "control.btn.idlepeasants", "Select all idle peasants") + " (Ctrl+P)", _label);
        }

        private GUIStyle? _idleCount;

        /// <summary>CanSetRallyPointByObjBase (unit.script 583-591): mines (peasantabsorber &gt; 0), and buildings other than the mill that have a fixedproduce record. No built check in the script.</summary>
        private bool CanRally(Unit u) =>
            u.Type.IsBuilding && !u.Dead && u.Player == Human && (u.Type.PeasantAbsorber > 0 || (u.Type.Usage != 1 && _nation.Produces(u.Type.Sid).Any()));   // 1: gc_obj_usage_mill

        /// <summary><c>_player_CheckAccessControlRequirements</c>: required buildings stand and required upgrades (e.g. frigate/battleship unlocks) are done.</summary>
        private bool RequirementsMet(string sid)
        {
            var pl = _game.World.Player(Human);
            return _game.Types.RequirementsOf(sid).All(r => _game.World.BuiltCount(Human, r) > 0 || pl.UpgradesDone.Contains(r));
        }

        // ---- orders ----

        /// <summary>Right-click with only buildings selected: rally-capable ones get the point (SelectedUnitsSetRallyPoint / bcansetrally).</summary>
        private bool RallySelected(float x, float z)
        {
            var rally = _selected.Where(CanRally).ToList();
            if (rally.Count == 0) return false;
            _game.SetRally(rally, x, z);
            return true;
        }

        /// <summary>Units of a mixed selection that cannot take a target order walk to the clicked ground (same as gather).</summary>
        private void MoveRest(List<Unit> rest, Vector2 pixel, bool attackMove, bool queue)
        {
            if (rest.Count == 0 || !Ground(pixel, out var x, out var z)) return;
            _game.Move(rest, x, z, attackMove, queue);
            Marker(x, z, attackMove);
        }

        private void Order(Vector2 pixel, bool attackMove, bool queue)
        {
            var mobile = _selected.Where(u => !u.Type.IsBuilding).ToList();
            if (mobile.Count == 0)
            {
                // only buildings selected: the right-click sets the rally point of those that can have one (input.md "Right-click")
                if (Ground(pixel, out var rx, out var rz)) RallySelected(rx, rz);
                return;
            }
            var peasants = mobile.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var enemy = Pick(pixel, u => u.Player >= 0 && !_game.World.AreAllies(u.Player, Human));
            if (enemy != null) { _game.Attack(mobile, enemy, queue); Audio?.PlayAck(mobile[0].Type); Marker(enemy.X, enemy.Z, true); return; }
            var own = Pick(pixel, u => u.Player == Human && u.Type.IsBuilding);
            if (own != null && peasants.Count > 0)
            {
                // own unfinished building: help build; built damaged: repair (Help routes to World.OrderBuild/OrderRepair)
                if (!own.Built || own.Hp < own.Type.MaxHp)
                {
                    _game.Help(peasants, own, queue);
                    Audio?.PlayAck(peasants[0].Type);
                    MoveRest(mobile.Except(peasants).ToList(), pixel, attackMove, queue);
                    return;
                }
                if (own.Type.Usage == 7)   // gc_obj_usage_mine
                {
                    _game.Enter(peasants, own, queue);
                    Audio?.PlayAck(peasants[0].Type);
                    MoveRest(mobile.Except(peasants).ToList(), pixel, attackMove, queue);
                    return;
                }
            }
            // ferries: right-click a friendly transport with land units selected to board; with no room/range, walk them to its shore
            var land = mobile.Where(u => !u.Type.Water && u.Player == Human && !u.Dead).ToList();
            var ownFerry = Pick(pixel, u => u.Player == Human && !u.Dead && Naval.IsTransport(u.Type));
            if (ownFerry != null && land.Count > 0)
            {
                var boarded = _game.World.BoardUnits(ownFerry, land);
                if (boarded > 0)
                {
                    if (_game.World.FindLandingSpot(ownFerry, out var lx, out var lz)) Marker(lx, lz, false);
                    Audio?.PlayAck(land[0].Type);
                    return;
                }
                if (_game.World.FindLandingSpot(ownFerry, out var sx, out var sz))
                {
                    _game.Move(land, sx, sz, false, queue);
                    Audio?.PlayAck(land[0].Type);
                    Marker(sx, sz, false);
                    return;
                }
            }
            if (!Ground(pixel, out var x, out var z)) return;
            // ferries: right-click a shore with a loaded transport selected to unload there
            var ferries = mobile.Where(u => u.Player == Human && !u.Dead && Naval.IsTransport(u.Type)).ToList();
            if (ferries.Count > 0)
            {
                var unloaded = false;
                foreach (var ferry in ferries) if (_game.World.Unload(ferry, x, z)) unloaded = true;
                if (unloaded)
                {
                    Audio?.PlayAck(ferries[0].Type);
                    Marker(x, z, false);
                    return;
                }
            }
            if (peasants.Count > 0)
            {
                ResourceNode? node = null;
                var best = 3f * 3f;
                foreach (var r in _game.World.Resources)
                {
                    if (r.Gone) continue;
                    // original: food only from a ripened field (TRes.brised); an unripe field is not a gather target
                    if (r.Type == PlayerState.Food && !r.Ripe) continue;
                    float dx = r.X - x, dz = r.Z - z, d = dx * dx + dz * dz;
                    if (d < best) { best = d; node = r; }
                }
                if (node != null)
                {
                    _game.Gather(peasants, node, queue);
                    Audio?.PlayAck(peasants[0].Type);
                    var rest = mobile.Except(peasants).ToList();
                    if (rest.Count > 0) { _game.Move(rest, x, z, attackMove, queue); Marker(x, z, attackMove); }
                    return;
                }
            }
            _game.Move(mobile, x, z, attackMove, queue);
            Audio?.PlayAck(mobile[0].Type);
            Marker(x, z, attackMove);
        }

        /// <summary>Click of an armed order mode (guard on a friendly unit, patrol or attack-ground on the ground); the mode turns off.</summary>
        private void ModeClick(Vector2 pixel, bool queue)
        {
            var mode = _mode;
            _mode = InputMode.None;
            var mobile = _selected.Where(u => !u.Type.IsBuilding && u.Player == Human && !u.Dead).ToList();
            if (mobile.Count == 0) return;
            if (mode == InputMode.Guard)
            {
                var target = Pick(pixel, u => u.Player >= 0 && _game.World.AreAllies(u.Player, Human) && !u.Type.IsBuilding);
                if (target == null) return;
                _game.Guard(mobile, target, queue);
                Audio?.PlayAck(mobile[0].Type);
                Marker(target.X, target.Z, false);
                return;
            }
            if (!Ground(pixel, out var x, out var z)) return;
            if (mode == InputMode.Patrol) { _game.Patrol(mobile, x, z, queue); Audio?.PlayAck(mobile[0].Type); Marker(x, z, false); }
            else if (mode == InputMode.AttackGround) { _game.AttackGround(mobile, x, z, queue); Audio?.PlayAck(mobile[0].Type); Marker(x, z, true); }
        }

        private readonly List<(float X, float Z, bool Attack, float Start)> _markers = new List<(float, float, bool, float)>();
        private const float MarkerSeconds = 0.8f;

        /// <summary>An order marker on the ground at (x, z): move = yellow-green ring with a cross, attack = red ring with an X. Fades over <see cref="MarkerSeconds"/>.</summary>
        public void Marker(float x, float z, bool attack)
        {
            _markers.Add((x, z, attack, Time.unscaledTime));
            if (_markers.Count > 16) _markers.RemoveAt(0);
        }

        private void PlaceAt(Vector2 pixel, bool keep)
        {
            if (_placing == null || !Ground(pixel, out var x, out var z)) return;
            var check = _game.CheckPlacement(_placing, x, z);
            if (!check.Valid) return;   // OnGUI shows GhostReason at the cursor
            var type = check.PlacedType ?? _placing;   // eurgol resolves to the nearest deposit's mine type (eurgol/euriro/eurcoa)
            var pl = _game.World.Player(Human);
            var cost = _game.World.Cost(type, Human);
            if (!pl.CanPay(cost)) { NotEnoughResources(cost, pl); return; }
            var peasants = _selected.Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var site = _game.Build(type.Sid, check.X, check.Z, peasants);
            if (site != null) Audio?.PlayAck(peasants.Count > 0 ? peasants[0].Type : site.Type);
            if (site != null && !keep) _placing = null;
        }

        // ---- drawing and the panel ----


        // The original marks a selection with a white circle on the ground (selectionproperty in objects/ref/refunit.prop and refbuilding.prop:
        // SelectionOption stoCircle, SelectionSize 0.5 for units and 1 for buildings with SelectionAutoScale, SelectionTerrainCollide, SelectionWidth 0.1,
        // colour white), nothing else. shortcut: units get a ring of radius 0.5; buildings one that holds their footprint mask.
        private Material? _lineMaterial;


        // Selection rings as flat bands on the terrain, depth-tested like the original's (SelectionWidth 0.1, TerrainCollide): units and buildings
        // hide the far part of the ring, which gives the open arcs seen in play (2026-12-15).
        private Material? _ringMaterial;
        private Mesh? _ringMesh;
        private readonly List<Vector3> _ringVertices = new List<Vector3>();
        private readonly List<Color> _ringColors = new List<Color>();
        private readonly List<int> _ringTriangles = new List<int>();

        private void DrawWorldRings()
        {
            if (_selected.Count == 0 || _map == null) return;
            if (_ringMaterial == null)
            {
                if (Shader.Find("Hidden/Internal-Colored") is not Shader shader) return;
                _ringMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3000 };
                _ringMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _ringMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _ringMaterial.SetInt("_Cull", 0);
                _ringMaterial.SetInt("_ZWrite", 0);
                _ringMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                _ringMesh = new Mesh { name = "selection rings", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            }
            _ringVertices.Clear(); _ringColors.Clear(); _ringTriangles.Clear();
            const int segments = 28;
            foreach (var u in _selected)
            {
                // small, under the feet: rings of a selected block never overlap in the original (reference-play-2026-12-16 frames 05, 07)
                var radius = u.Type.Radius + 0.12f;
                var color = new Color(1, 0.85f, 0.1f, 0.95f);   // yellow in play (seen 2026-12-15), although refunit.prop says white
                if (u.Type.IsBuilding)
                {
                    radius = 1.5f;
                    // the circle that holds the footprint: the farthest mask cell (a cell is 0.5 tiles) from the centre; without a mask, outside the builder points
                    foreach (var (cx, cz) in u.Type.MaskCells(u.X, u.Z)) radius = Mathf.Max(radius, Mathf.Sqrt((cx - u.X) * (cx - u.X) + (cz - u.Z) * (cz - u.Z)) + 0.25f);
                    if (u.Type.Mask.Length == 0) foreach (var p in u.Type.BuilderPoints) radius = Mathf.Max(radius, Mathf.Sqrt(p.X * p.X + p.Z * p.Z) + 0.4f);
                    color.a = 0.85f;
                }
                // SelectionWidth 0.1: a solid core 0.04 wide with a soft fade of 0.03 each side, so the edge is smooth, not a hard line
                // a building gets a wide soft band instead, closer to the original's yellow glow on the ground (reference-play-2026-12-15 frame 07)
                float core = u.Type.IsBuilding ? 0.05f : 0.02f, fade = u.Type.IsBuilding ? 0.35f : 0.03f;
                var clear = new Color(color.r, color.g, color.b, 0);
                var radii = new[] { radius - core - fade, radius - core, radius + core, radius + core + fade };
                var first = _ringVertices.Count;
                for (var i = 0; i < segments; i++)
                {
                    var a = i * Mathf.PI * 2 / segments;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    for (var j = 0; j < 4; j++)
                    {
                        float x = u.X + c * radii[j], z = u.Z + s * radii[j];
                        _ringVertices.Add(new Vector3(x, _map.HeightAt(x, z) + 0.06f, z));
                        _ringColors.Add(j == 0 || j == 3 ? clear : color);
                    }
                    var k = first + i * 4; var next = first + (i + 1) % segments * 4;
                    for (var j = 0; j < 3; j++) _ringTriangles.AddRange(new[] { k + j, k + j + 1, next + j, next + j, k + j + 1, next + j + 1 });
                }
            }
            _ringMesh!.Clear();
            _ringMesh.SetVertices(_ringVertices);
            _ringMesh.SetColors(_ringColors);
            _ringMesh.SetTriangles(_ringTriangles, 0);
            _ringMesh.RecalculateBounds();
            Graphics.DrawMesh(_ringMesh, Matrix4x4.identity, _ringMaterial, 0);
        }

        private void DrawRings()
        {
            _lineMaterial ??= Shader.Find("Hidden/Internal-Colored") is Shader lineShader ? new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave } : null;
            if (_lineMaterial == null || _selected.Count == 0) return;
            _lineMaterial.SetPass(0);   // Internal-Colored blends by default
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);   // GUI space: origin top-left, so screen points need y flipped (h - y)
            var flip = Screen.height;
            GL.Begin(GL.LINES);
            // rally points of the selected buildings: a red cross on the ground, as the original draws it (showrallypoints.inc).
            // shortcut: two GL lines; the original's marker is a model, not looked up yet
            GL.Color(new Color(0.9f, 0.1f, 0.1f, 0.9f));
            foreach (var b in _selected)
            {
                if (!b.HasRally) continue;
                foreach (var (dx, dz) in new[] { (0.45f, 0.45f), (0.45f, -0.45f) })
                {
                    var a = _camera.WorldToScreenPoint(new Vector3(b.RallyX - dx, _map.HeightAt(b.RallyX - dx, b.RallyZ - dz) + 0.05f, b.RallyZ - dz));
                    var c = _camera.WorldToScreenPoint(new Vector3(b.RallyX + dx, _map.HeightAt(b.RallyX + dx, b.RallyZ + dz) + 0.05f, b.RallyZ + dz));
                    if (a.z <= 0 || c.z <= 0) continue;
                    for (var w = -1; w <= 1; w++) { GL.Vertex3(a.x + w, flip - a.y, 0); GL.Vertex3(c.x + w, flip - c.y, 0); }   // three px thick
                }
            }
            GL.End();
            GL.PopMatrix();
        }

        /// <summary>Short-lived move and attack markers projected on the ground; drawn with GL lines like the rally crosses above.</summary>
        private void DrawMarkers()
        {
            if (_markers.Count == 0) return;
            _lineMaterial ??= Shader.Find("Hidden/Internal-Colored") is Shader lineShader ? new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave } : null;
            if (_lineMaterial == null) return;
            var now = Time.unscaledTime;
            _markers.RemoveAll(m => now - m.Start >= MarkerSeconds);
            if (_markers.Count == 0) return;
            _lineMaterial.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            var flip = Screen.height;
            void Line(float x1, float z1, float x2, float z2)
            {
                var a = _camera.WorldToScreenPoint(new Vector3(x1, _map.HeightAt(x1, z1) + 0.06f, z1));
                var b = _camera.WorldToScreenPoint(new Vector3(x2, _map.HeightAt(x2, z2) + 0.06f, z2));
                if (a.z <= 0 || b.z <= 0) return;
                for (var w = -1; w <= 1; w++) { GL.Vertex3(a.x + w, flip - a.y, 0); GL.Vertex3(b.x + w, flip - b.y, 0); }
            }
            GL.Begin(GL.LINES);
            foreach (var m in _markers)
            {
                var t = Mathf.Clamp01((now - m.Start) / MarkerSeconds);
                GL.Color(m.Attack ? new Color(1f, 0.15f, 0.1f, 1f - t) : new Color(0.65f, 1f, 0.2f, 1f - t));
                var radius = m.Attack ? 0.75f : 0.7f;
                const int segments = 24;
                for (var i = 0; i < segments; i++)
                {
                    var a = i * Mathf.PI * 2 / segments;
                    var b = (i + 1) * Mathf.PI * 2 / segments;
                    Line(m.X + Mathf.Cos(a) * radius, m.Z + Mathf.Sin(a) * radius, m.X + Mathf.Cos(b) * radius, m.Z + Mathf.Sin(b) * radius);
                }
                if (m.Attack)
                {
                    var d = radius * 0.7f;
                    Line(m.X - d, m.Z - d, m.X + d, m.Z + d);
                    Line(m.X - d, m.Z + d, m.X + d, m.Z - d);
                }
                else
                {
                    const float d = 0.22f;
                    Line(m.X - d, m.Z, m.X + d, m.Z);
                    Line(m.X, m.Z - d, m.X, m.Z + d);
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
                DrawMarkers();
                DrawIdleButton();
                if (_dragging)
                {
                    var m = (Vector2)Input.mousePosition;
                    if ((m - _dragStart).magnitude >= DragThreshold)
                        Rectangle(Rect.MinMaxRect(Mathf.Min(_dragStart.x, m.x), h - Mathf.Max(_dragStart.y, m.y), Mathf.Max(_dragStart.x, m.x), h - Mathf.Min(_dragStart.y, m.y)), new Color(0.3f, 1, 0.3f, 0.9f));
                }
                // the original shows the ghost and nothing else; the reason a spot is refused is our addition
                if (_placing != null && GhostOnMap && !GhostValid)
                {
                    var m = Input.mousePosition;
                    GUI.Label(new Rect(m.x + 16, h - m.y - 8, 460, 24), GhostReason, _label);
                }
            }
            DrawPanel();
        }

    }
}
