#nullable enable
using System;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Sim.MapGen;
using Hussars.Skirmish;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// The start screen (docs/ui/screens.md "Main menu", docs/ui/lobby.md): New Game opens the Custom Game lobby with the last choices,
    /// Load Game lists the saves. Drawn with IMGUI over the original's main-menu picture.
    /// </summary>
    public sealed class MainMenu : MonoBehaviour
    {
        private enum Page { Main, Lobby, Load }

        private static readonly string[] Relief = { "Plain", "Low Mountains", "High Mountains", "Highlands", "Plateaus", "Random" };
        private static readonly string[] Minerals = { "Poor", "Medium", "Rich", "Random" };
        private static readonly string[] Resources = { "Normal (1000)", "Rich (4000)", "Thousands (5000)", "Millions" };
        private static readonly string[] Sizes = { "Tiny", "Normal", "Large (2x)", "Huge (4x)" };
        private static readonly int[] SizeTags = { 3, 0, 1, 2 };   // MapSize: lobby tag of each size (docs/ui/lobby.md)
        private static readonly string[] Seasons = { "Summer", "Winter", "Desert", "Random" };
        private static readonly string[] Ais = { "None", "Normal", "Hard", "Very Hard", "Impossible" };

        private static readonly string[] Speeds = { "Normal", "Fast", "Very Fast" };
        private static readonly int[] PopLimits = { 0, 500, 750, 1000, 1500, 2200, 3000, 5000, 8000 };
        private static readonly string[] PopLabels = { "Without limitation", "500", "750", "1000", "1500", "2200", "3000", "5000", "8000" };
        private static readonly int[] PeaceMinutesList = { 0, 10, 15, 20, 30, 45, 60, 90, 120, 180, 240 };
        private static readonly string[] PeaceLabels = { "No Peace", "10 min", "15 min", "20 min", "30 min", "45 min", "60 min", "90 min", "120 min", "180 min", "240 min" };
        private static readonly string[] Captures = { "Default", "No Capturing Peasants", "No Capturing Peasants or Centres", "Artillery Only" };
        private static readonly string[] CannonsList = { "Default", "No Cannons, Towers and Walls", "Expensive Cannons" };
        private static readonly string[] AlliesList = { "Default", "Nearby" };

        // Fallback names for the load list and if the import cannot be read; EnsureNations replaces them with the install's playable nations.
        private static readonly string[] NationSidsFallback =
        {
            "aus", "fra", "eng", "spa", "rus", "ukr", "pol", "swe", "pru", "ven", "tur", "alg", "net", "den", "por", "pie", "sax", "bav", "hun", "swi", "sco",
        };
        private static readonly string[] NationNamesFallback =
        {
            "Austria", "France", "England", "Spain", "Russia", "Ukraine", "Poland", "Sweden", "Prussia", "Venice", "Turkey", "Algeria",
            "Netherlands", "Denmark", "Portugal", "Piedmont", "Saxony", "Bavaria", "Hungary", "Switzerland", "Scotland",
        };

        // Same gKeyColor table as SkirmishGame.PlayerColours (docs/formats/materials.md).
        private static readonly Color32[] Slot =
        {
            new Color32(206, 8, 7, 255), new Color32(31, 101, 203, 255), new Color32(58, 255, 160, 255), new Color32(146, 61, 216, 255),
            new Color32(255, 106, 6, 255), new Color32(36, 180, 18, 255), new Color32(164, 255, 255, 255), new Color32(255, 80, 140, 255),
            new Color32(255, 235, 0, 255), new Color32(0, 153, 167, 255), new Color32(140, 190, 80, 255), new Color32(140, 100, 80, 255),
        };

        private Page _page;
        private GameInstall? _install;
        private Texture2D? _art, _logo, _panel;
        private GUIStyle? _button, _label, _title, _small;
        private SkirmishOptions _options = new SkirmishOptions();
        private PlayerSlot[] _slots = new PlayerSlot[8];
        private string[] _terrains = Array.Empty<string>();
        private int _terrain, _season, _size = 1;
        private string _seed = "1";
        private bool _freshSeed = true;
        private int _gameSpeed = 1, _popLimitIndex, _peaceIndex, _capture, _cannons, _allies;
        private string _installText = "";
        private string _message = "";
        private Vector2 _scroll, _rulesScroll;
        private string? _deleteAsk;

        private bool _nationsLoaded;
        private string[] _nationSids = new[] { SkirmishOptions.RandomNation }.Concat(NationSidsFallback).ToArray();
        private string[] _nationNames = new[] { "Random" }.Concat(NationNamesFallback).ToArray();

        private void Start()
        {
            Application.runInBackground = true;
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            var cam = new GameObject("Menu camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.06f, 0.05f);
            _install = GameShell.Install();
            _terrains = GeneratorData.TerrainTypeNames.Concat(new[] { "Random" }).ToArray();

            var options = GameShell.LoadLobby();
            var fresh = (options.Slots == null || options.Slots.Length == 0) && (options.Difficulty == null || options.Difficulty.Length == 0);
            if (fresh)
            {
                // docs/ui/lobby.md fresh profile: you + one Normal AI, Plain, Poor, Land, Normal size, Thousands (5000), Summer, Fast.
                options.Relief = 0; options.Mines = 0; options.Resources = 2; options.Terrain = "Land"; options.MapSize = 0;
                options.Nation = "eng"; options.Winter = false; options.Desert = false;
                options.Rules = new SkirmishRules();
                _slots = DefaultSlots();
                if (options.Seed <= 0) options.Seed = new System.Random().Next(1, 1000000);
            }
            else
            {
                _slots = LoadSlots(options);
            }
            if (options.Rules == null) options.Rules = new SkirmishRules();
            options.Slots = _slots;
            _options = options;

            _seed = options.Seed.ToString();
            _terrain = Mathf.Max(0, Array.FindIndex(_terrains, t => t.Equals(options.Terrain, StringComparison.OrdinalIgnoreCase)));
            if (int.TryParse(options.Terrain, out var number)) _terrain = Mathf.Clamp(number, 0, _terrains.Length - 1);
            _season = options.Desert ? 2 : options.Winter ? 1 : 0;
            var size = Array.IndexOf(SizeTags, options.MapSize);
            _size = size >= 0 ? size : 1;

            var rules = options.Rules;
            _gameSpeed = Mathf.Clamp(rules.GameSpeed, 0, Speeds.Length - 1);
            _popLimitIndex = Mathf.Max(0, Array.IndexOf(PopLimits, rules.PopulationLimit));
            _peaceIndex = Mathf.Max(0, Array.IndexOf(PeaceMinutesList, rules.PeaceMinutes));
            _capture = Mathf.Clamp(rules.Capture, 0, Captures.Length - 1);
            _cannons = Mathf.Clamp(rules.Cannons, 0, CannonsList.Length - 1);
            _allies = Mathf.Clamp(rules.AlliesNearby, 0, AlliesList.Length - 1);

            if (_install != null) LoadArt(_install);
            // scripted runs: HUSSARS_MENU = lobby | load | start
            switch (Environment.GetEnvironmentVariable("HUSSARS_MENU"))
            {
                case "lobby": _page = Page.Lobby; break;
                case "load": _page = Page.Load; break;
                case "start": if (_install != null) StartGame(); break;
            }
        }

        private static PlayerSlot[] DefaultSlots()
        {
            var slots = new PlayerSlot[8];
            for (var i = 0; i < 8; i++)
                slots[i] = new PlayerSlot { Exists = i < 2, Difficulty = 0, Nation = "eng", Team = 0, Colour = i };
            return slots;
        }

        private static PlayerSlot[] LoadSlots(SkirmishOptions options)
        {
            var slots = new PlayerSlot[8];
            for (var i = 0; i < 8; i++)
                slots[i] = new PlayerSlot { Exists = i == 0, Difficulty = 0, Nation = "eng", Team = 0, Colour = i };
            if (options.Slots != null && options.Slots.Length > 0)
            {
                for (var i = 0; i < 8 && i < options.Slots.Length; i++)
                {
                    var src = options.Slots[i];
                    if (src == null) continue;
                    slots[i].Exists = i == 0 || src.Exists;
                    slots[i].Difficulty = Mathf.Clamp(src.Difficulty, 0, 3);
                    slots[i].Nation = string.IsNullOrEmpty(src.Nation) ? "eng" : src.Nation;
                    slots[i].Team = Mathf.Clamp(src.Team, 0, 4);
                    slots[i].Colour = Mathf.Clamp(src.Colour, 0, 11);
                }
                return slots;
            }
            // Lobby saved before the slot contract: one nation for all, difficulties per compacted player.
            slots[0].Nation = string.IsNullOrEmpty(options.Nation) ? "eng" : options.Nation;
            var players = Mathf.Clamp(options.Players, 1, 8);
            for (var i = 1; i < players; i++)
            {
                slots[i].Exists = true;
                slots[i].Difficulty = options.Difficulty != null && i < options.Difficulty.Length ? Mathf.Clamp(options.Difficulty[i], 0, 3) : 0;
                slots[i].Nation = slots[0].Nation;
            }
            return slots;
        }

        private void LoadArt(GameInstall install)
        {
            var ui = Path.Combine(install.DataDir, "hud", "textures", "ui");
            try
            {
                var art = Path.Combine(ui, "mainmenu_art.bmp");
                if (File.Exists(art)) _art = Make(ImageReader.Read(art));
                var logo = Path.Combine(ui, "logo_small.bmp");
                if (File.Exists(logo)) _logo = Make(ImageReader.Read(logo));
            }
            catch (Exception e) { Debug.LogWarning("[Hussars] menu art not loaded: " + e.Message); }
        }

        private static Texture2D Make(RgbaImage image)
        {
            var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var flipped = new byte[image.Pixels.Length];
            var row = image.Width * 4;
            for (var y = 0; y < image.Height; y++)
            {
                Buffer.BlockCopy(image.Pixels, (image.Height - 1 - y) * row, flipped, y * row, row);
                if (!image.HasAlpha) for (var x = 3; x < row; x += 4) flipped[y * row + x] = 255;
            }
            tex.LoadRawTextureData(flipped);
            tex.Apply();
            return tex;
        }

        private void Styles()
        {
            if (_button != null) return;
            var paper = new Color(1f, 0.86f, 0.67f);   // the original's button text colour (255, 220, 170)
            _panel = new Texture2D(1, 1); _panel.SetPixel(0, 0, new Color(0.09f, 0.07f, 0.05f, 0.88f)); _panel.Apply();
            _button = new GUIStyle(GUI.skin.button) { fontSize = 20, fontStyle = FontStyle.Bold, normal = { textColor = paper }, hover = { textColor = Color.white }, alignment = TextAnchor.MiddleCenter };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 16, normal = { textColor = paper }, alignment = TextAnchor.MiddleLeft };
            _title = new GUIStyle(_label) { fontSize = 28, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _small = new GUIStyle(_label) { fontSize = 13, normal = { textColor = new Color(paper.r, paper.g, paper.b, 0.7f) } };
        }

        private void OnGUI()
        {
            Styles();
            var scale = Screen.height / 900f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            var w = Screen.width / scale; var h = 900f;
            if (_art != null) GUI.DrawTexture(new Rect(0, 0, w, h), _art, ScaleMode.ScaleAndCrop);
            GUI.Label(new Rect(w - 360, h - 28, 350, 22), $"{EngineInfo.Name} {EngineInfo.Version}", _small);
            if (_install == null) { NoInstall(w, h); return; }
            switch (_page)
            {
                case Page.Main: MainPage(w, h); break;
                case Page.Lobby: LobbyPage(w, h); break;
                case Page.Load: LoadPage(w, h); break;
            }
        }

        private void Panel(Rect r) => GUI.DrawTexture(r, _panel!);

        private void NoInstall(float w, float h)
        {
            var r = new Rect(w / 2 - 330, h / 2 - 130, 660, 260);
            Panel(r);
            GUI.Label(new Rect(r.x + 20, r.y + 14, r.width - 40, 40), "Cossacks 3 not found", _title);
            GUI.Label(new Rect(r.x + 24, r.y + 62, r.width - 48, 70), "Hussars reads the maps, models and rules from your own copy of the game. Type the folder that holds the \"data\" folder (the Steam library's steamapps\\common\\Cossacks 3).", new GUIStyle(_label!) { wordWrap = true, alignment = TextAnchor.UpperLeft });
            _installText = GUI.TextField(new Rect(r.x + 24, r.y + 140, r.width - 48, 30), _installText, new GUIStyle(GUI.skin.textField) { fontSize = 16 });
            if (GUI.Button(new Rect(r.x + 24, r.y + 190, 180, 44), "Use this folder", _button))
            {
                if (GameShell.SetInstall(_installText))
                {
                    _install = GameShell.Install();
                    if (_install != null) LoadArt(_install);
                    _nationsLoaded = false;
                    _message = "";
                }
                else _message = "That folder has no data\\scripts\\dmscript.global.";
            }
            if (GUI.Button(new Rect(r.xMax - 204, r.y + 190, 180, 44), "Quit", _button)) Quit();
            GUI.Label(new Rect(r.x + 220, r.y + 190, 220, 44), _message, _small);
        }

        private void MainPage(float w, float h)
        {
            var x = w * 0.78f - 150;
            var r = new Rect(x - 30, 60, 360, 640);
            Panel(r);
            if (_logo != null) GUI.DrawTexture(new Rect(x, 80, 300, 300 * _logo.height / _logo.width), _logo, ScaleMode.ScaleToFit);
            else GUI.Label(new Rect(x, 90, 300, 50), "Hussars", _title);
            var y = 330f;
            if (GUI.Button(new Rect(x, y, 300, 56), "New Game", _button)) { _page = Page.Lobby; _scroll = Vector2.zero; _rulesScroll = Vector2.zero; }
            y += 70;
            if (GUI.Button(new Rect(x, y, 300, 56), "Load Game", _button)) { _page = Page.Load; _scroll = Vector2.zero; _deleteAsk = null; }
            y += 70;
            if (GUI.Button(new Rect(x, y, 300, 56), "Quit", _button)) Quit();
            GUI.Label(new Rect(x, y + 80, 300, 70), "New Game opens the Custom Game lobby. Load Game continues a saved skirmish.", new GUIStyle(_small!) { wordWrap = true });
        }

        // ---- the lobby

        private void EnsureNations()
        {
            if (_nationsLoaded) return;
            _nationsLoaded = true;
            if (_install == null) return;
            try
            {
                var data = GameImporter.Import(_install);
                var playable = SkirmishOptions.PlayableNations(data);
                if (playable.Count == 0) return;
                _nationSids = new[] { SkirmishOptions.RandomNation }.Concat(playable.Select(n => n.Sid)).ToArray();
                _nationNames = new[] { "Random" }.Concat(playable.Select(n => string.IsNullOrEmpty(n.Name) ? n.Sid : n.Name!)).ToArray();
            }
            catch (Exception e) { Debug.LogWarning("[Hussars] playable nations not loaded: " + e.Message); }
        }

        private int NationIndex(string? nation)
        {
            if (!string.IsNullOrEmpty(nation))
                for (var i = 1; i < _nationSids.Length; i++)
                    if (_nationSids[i].Equals(nation, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        private string NationLabel(string? nation) => _nationNames[NationIndex(nation)];

        private void CycleNation(int row, int delta)
        {
            var index = NationIndex(_slots[row].Nation);
            index = (index + delta + _nationSids.Length) % _nationSids.Length;
            _slots[row].Nation = index == 0 ? SkirmishOptions.RandomNation : _nationSids[index];
        }

        private static int DifficultyTag(PlayerSlot slot) => !slot.Exists ? 0 : Mathf.Clamp(slot.Difficulty, 0, 3) + 1;

        private void CycleDifficulty(int row, int delta)
        {
            var slot = _slots[row];
            var tag = (DifficultyTag(slot) + delta + Ais.Length) % Ais.Length;
            if (tag == 0)
            {
                slot.Exists = false;
                slot.Difficulty = 0;
                return;
            }
            var was = slot.Exists;
            slot.Exists = true;
            slot.Difficulty = tag - 1;
            if (!was) { slot.Nation = "eng"; slot.Team = 0; slot.Colour = row; }
        }

        private void CycleColour(int row, int delta)
        {
            var slot = _slots[row];
            var used = new bool[Slot.Length];
            for (var i = 0; i < 8; i++)
                if (i != row && _slots[i].Exists) used[Mathf.Clamp(_slots[i].Colour, 0, Slot.Length - 1)] = true;
            var colour = Mathf.Clamp(slot.Colour, 0, Slot.Length - 1);
            for (var n = 0; n < Slot.Length; n++)
            {
                colour = (colour + (delta < 0 ? Slot.Length - 1 : 1)) % Slot.Length;
                if (!used[colour]) break;
            }
            slot.Colour = colour;
        }

        private void Selector(Rect r, string label, string[] items, ref int index)
        {
            GUI.Label(new Rect(r.x, r.y, 190, r.height), label, _label);
            if (GUI.Button(new Rect(r.x + 200, r.y, 34, r.height), "<", _button)) index = (index + items.Length - 1) % items.Length;
            GUI.Label(new Rect(r.x + 240, r.y, r.width - 280, r.height), items[Mathf.Clamp(index, 0, items.Length - 1)], new GUIStyle(_label!) { alignment = TextAnchor.MiddleCenter });
            if (GUI.Button(new Rect(r.xMax - 34, r.y, 34, r.height), ">", _button)) index = (index + 1) % items.Length;
        }

        private void RowSelector(Rect r, string label, string[] items, ref int index)
        {
            GUI.Label(new Rect(r.x, r.y, 174, r.height), label, _label);
            if (GUI.Button(new Rect(r.x + 178, r.y, 30, r.height), "<", _button)) index = (index + items.Length - 1) % items.Length;
            GUI.Label(new Rect(r.x + 212, r.y, r.width - 244, r.height), items[Mathf.Clamp(index, 0, items.Length - 1)], new GUIStyle(_label!) { alignment = TextAnchor.MiddleCenter, fontSize = 14 });
            if (GUI.Button(new Rect(r.xMax - 30, r.y, 30, r.height), ">", _button)) index = (index + 1) % items.Length;
        }

        private void Stepper(Rect r, string text, Action prev, Action next)
        {
            if (GUI.Button(new Rect(r.x, r.y, 24, r.height), "<", _button)) prev();
            GUI.Label(new Rect(r.x + 26, r.y, r.width - 52, r.height), text, new GUIStyle(_label!) { alignment = TextAnchor.MiddleCenter, fontSize = 14 });
            if (GUI.Button(new Rect(r.xMax - 24, r.y, 24, r.height), ">", _button)) next();
        }

        private static bool MouseIn(Rect r)
        {
            var scale = GUI.matrix.m00;
            if (scale <= 0f) scale = 1f;
            var m = Input.mousePosition;
            return r.Contains(new Vector2(m.x / scale, (Screen.height - m.y) / scale));
        }

        private void ColourSwatch(Rect r, int row)
        {
            var slot = _slots[row];
            var colour = Mathf.Clamp(slot.Colour, 0, Slot.Length - 1);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 1 && MouseIn(r))
            {
                CycleColour(row, -1);
                Event.current.Use();
            }
            if (GUI.Button(r, "", GUIStyle.none)) CycleColour(row, 1);
            if (Event.current.type == EventType.Repaint)
            {
                var old = GUI.color;
                GUI.color = Slot[colour];
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = old;
            }
        }

        private void DisabledRow(Rect r, string label, string value)
        {
            GUI.Label(new Rect(r.x, r.y, 174, 30), label, _label);
            var old = GUI.enabled;
            GUI.enabled = false;
            GUI.Button(new Rect(r.x + 178, r.y, r.width - 178, 30), value, _button);
            GUI.enabled = old;
            GUI.Label(new Rect(r.x + 180, r.y + 28, r.width - 180, 18), "(not available yet)", _small);
        }

        private void LobbyPage(float w, float h)
        {
            EnsureNations();
            var r = new Rect(w / 2 - 519, 60, 1038, 780);
            Panel(r);
            GUI.Label(new Rect(r.x, r.y + 12, r.width, 44), "Custom Game", _title);

            // players (left): you, then seven computer player rows
            var rx = r.x + 22f;
            var headerY = r.y + 68f;
            GUI.Label(new Rect(rx, headerY, 154, 22), "Player", _small);
            GUI.Label(new Rect(rx + 158, headerY, 146, 22), "Nation", _small);
            GUI.Label(new Rect(rx + 308, headerY, 78, 22), "Team", _small);
            GUI.Label(new Rect(rx + 394, headerY, 44, 22), "Colour", _small);
            for (var i = 0; i < 8; i++)
            {
                var slot = _slots[i];
                var rowY = r.y + 96 + i * 48;
                var cellY = rowY + 3;
                if (i == 0)
                {
                    GUI.Label(new Rect(rx, rowY, 154, 40), "Cossack (you)", _label);
                }
                else
                {
                    var index = i;
                    Stepper(new Rect(rx, cellY, 152, 34), Ais[DifficultyTag(slot)], () => CycleDifficulty(index, -1), () => CycleDifficulty(index, 1));
                }
                if (!slot.Exists) continue;
                var nationRow = i;
                Stepper(new Rect(rx + 158, cellY, 146, 34), NationLabel(slot.Nation), () => CycleNation(nationRow, -1), () => CycleNation(nationRow, 1));
                var teamRow = i;
                Stepper(new Rect(rx + 308, cellY, 78, 34), slot.Team > 0 ? slot.Team.ToString() : "-", () =>
                {
                    var s = _slots[teamRow];
                    s.Team = (s.Team + 4) % 5;
                }, () =>
                {
                    var s = _slots[teamRow];
                    s.Team = (s.Team + 1) % 5;
                });
                ColourSwatch(new Rect(rx + 394, cellY + 4, 44, 26), i);
            }
            var count = _slots.Count(s => s.Exists);
            GUI.Label(new Rect(rx, r.y + 490, 440, 70), $"{count} players. Click a colour to cycle forward through free colours, right-click to cycle back. Speed keys in game: + and -; Esc or F10: game menu.", new GUIStyle(_small!) { wordWrap = true });

            // map settings (right)
            var sx = r.x + 470f; var sw = r.width - 470f - 24f; var sy = r.y + 66f;
            var line = 40f;
            Selector(new Rect(sx, sy, sw, 34), "Season", Seasons, ref _season); sy += line;
            Selector(new Rect(sx, sy, sw, 34), "Map Shape", _terrains, ref _terrain); sy += line;
            var relief = _options.Relief; Selector(new Rect(sx, sy, sw, 34), "Terrain Type", Relief, ref relief); _options.Relief = relief; sy += line;
            var res = _options.Resources; Selector(new Rect(sx, sy, sw, 34), "Starting Resources", Resources, ref res); _options.Resources = res; sy += line;
            var mines = _options.Mines; Selector(new Rect(sx, sy, sw, 34), "Minerals", Minerals, ref mines); _options.Mines = mines; sy += line;
            Selector(new Rect(sx, sy, sw, 34), "Map Size", Sizes, ref _size); sy += line;
            GUI.Label(new Rect(sx, sy, 190, 34), "Map Seed", _label);
            _seed = GUI.TextField(new Rect(sx + 200, sy + 2, 130, 30), _seed, 9, new GUIStyle(GUI.skin.textField) { fontSize = 16 });
            if (GUI.Button(new Rect(sx + 340, sy, 110, 34), "Roll", _button)) _seed = new System.Random().Next(1, 1000000).ToString();
            _freshSeed = GUI.Toggle(new Rect(sx + 200, sy + 38, 320, 26), _freshSeed, " New random map every game", new GUIStyle(GUI.skin.toggle) { fontSize = 16, normal = { textColor = _label!.normal.textColor }, onNormal = { textColor = _label.normal.textColor }, hover = { textColor = Color.white }, onHover = { textColor = Color.white } });
            sy += 72f;

            GUI.Label(new Rect(sx, sy, sw, 20), "Additional Options", _small);
            sy += 22f;
            var view = new Rect(sx, sy, sw, r.yMax - 76f - 10f - sy);
            var rowW = view.width - 20f;
            const float contentH = 6 * 40f + 5 * 48f + 8f;
            _rulesScroll = GUI.BeginScrollView(view, _rulesScroll, new Rect(0, 0, rowW, contentH));
            var y = 0f;
            RowSelector(new Rect(0, y, rowW, 34), "Game Speed", Speeds, ref _gameSpeed); y += 40f;
            RowSelector(new Rect(0, y, rowW, 34), "Population Limit", PopLabels, ref _popLimitIndex); y += 40f;
            RowSelector(new Rect(0, y, rowW, 34), "Peace Time", PeaceLabels, ref _peaceIndex); y += 40f;
            RowSelector(new Rect(0, y, rowW, 34), "Capture", Captures, ref _capture); y += 40f;
            RowSelector(new Rect(0, y, rowW, 34), "Cannons", CannonsList, ref _cannons); y += 40f;
            RowSelector(new Rect(0, y, rowW, 34), "Allies", AlliesList, ref _allies); y += 40f;
            DisabledRow(new Rect(0, y, rowW, 48), "Start Options", "Default"); y += 48f;
            DisabledRow(new Rect(0, y, rowW, 48), "Balloon", "Default"); y += 48f;
            DisabledRow(new Rect(0, y, rowW, 48), "18th Century", "Default"); y += 48f;
            DisabledRow(new Rect(0, y, rowW, 48), "Market/Dip", "Default"); y += 48f;
            DisabledRow(new Rect(0, y, rowW, 48), "Adviser", "Default");
            GUI.EndScrollView();

            if (GUI.Button(new Rect(r.x + 24, r.yMax - 76, 220, 52), "Main Menu", _button)) _page = Page.Main;
            if (GUI.Button(new Rect(r.xMax - 244, r.yMax - 76, 220, 52), "Start Game", _button)) StartGame();
        }

        private SkirmishOptions Collect()
        {
            if (!int.TryParse(_seed, out var seed) || seed <= 0) seed = new System.Random().Next(1, 1000000);
            var rng = new System.Random(seed);
            var o = _options;
            o.Seed = seed;
            o.Terrain = _terrain >= GeneratorData.TerrainTypeNames.Length ? GeneratorData.TerrainTypeNames[rng.Next(GeneratorData.TerrainTypeNames.Length)] : _terrains[_terrain];
            var rows = new PlayerSlot[8];
            for (var i = 0; i < 8; i++)
            {
                var s = _slots[i];
                rows[i] = new PlayerSlot
                {
                    Exists = i == 0 || s.Exists,
                    Difficulty = Mathf.Clamp(s.Difficulty, 0, 3),
                    Nation = string.IsNullOrEmpty(s.Nation) ? "eng" : s.Nation,
                    Team = Mathf.Clamp(s.Team, 0, 4),
                    Colour = Mathf.Clamp(s.Colour, 0, 11),
                };
            }
            o.Slots = rows;
            var active = rows.Where(s => s.Exists).ToArray();
            o.Players = active.Length;
            // lobby tag t (Normal=1 .. Impossible=4) is internal difficulty t-1, as in the original's FillComboBoxAIs; slot 0 is the human
            o.Difficulty = active.Select((s, i) => i == 0 ? 0 : s.Difficulty).ToArray();
            o.Nation = rows[0].Nation;
            o.MapSize = SizeTags[_size];
            var season = _season == 3 ? rng.Next(3) : _season;
            o.Winter = season == 1; o.Desert = season == 2;

            var rules = o.Rules ?? new SkirmishRules();
            rules.GameSpeed = Mathf.Clamp(_gameSpeed, 0, Speeds.Length - 1);
            rules.PopulationLimit = PopLimits[Mathf.Clamp(_popLimitIndex, 0, PopLimits.Length - 1)];
            rules.PeaceMinutes = PeaceMinutesList[Mathf.Clamp(_peaceIndex, 0, PeaceMinutesList.Length - 1)];
            rules.Capture = Mathf.Clamp(_capture, 0, Captures.Length - 1);
            rules.Cannons = Mathf.Clamp(_cannons, 0, CannonsList.Length - 1);
            rules.AlliesNearby = Mathf.Clamp(_allies, 0, AlliesList.Length - 1);
            // Disabled lobby rows keep their original defaults.
            rules.StartUnits = 0;
            rules.Balloon = 0;
            rules.Century18 = 0;
            rules.MarketDip = 0;
            rules.Adviser = 1;
            o.Rules = rules;
            return o;
        }

        /// <summary>The original gives every game a new random map key; unticked, the seed field decides.</summary>
        private void StartGame()
        {
            if (_freshSeed) _seed = new System.Random().Next(1, 1000000).ToString();
            var play = Collect();
            GameShell.SaveLobby(play);
            GameShell.Play(play);
        }
        // ---- saved games

        private void LoadPage(float w, float h)
        {
            var r = new Rect(w / 2 - 400, 80, 800, 740);
            Panel(r);
            GUI.Label(new Rect(r.x, r.y + 12, r.width, 44), "Load Game", _title);
            var saves = GameShell.Saves();
            if (saves.Count == 0) GUI.Label(new Rect(r.x + 30, r.y + 90, r.width - 60, 40), "No saved games yet. Press Esc or F10 in a game and choose Save Game.", _label);
            const float rowH = 98f;
            _scroll = GUI.BeginScrollView(new Rect(r.x + 20, r.y + 70, r.width - 40, r.height - 160), _scroll, new Rect(0, 0, r.width - 70, saves.Count * rowH + 4));
            for (var i = 0; i < saves.Count; i++)
            {
                var (path, save) = saves[i];
                var y = i * rowH;
                var options = save.Options;
                var slots = options.EffectiveSlots();
                GUI.Box(new Rect(0, y, r.width - 70, rowH - 6), "");
                GUI.Label(new Rect(14, y + 4, 430, 26), save.Name, _label);
                GUI.Label(new Rect(14, y + 30, 430, 20), $"{save.SavedAt:g}   {save.Minutes:0.0} min", _small);
                GUI.Label(new Rect(14, y + 48, 430, 20), $"{options.Terrain}, {slots.Length} players, seed {options.Seed}", _small);
                var nations = string.Join("  ", slots.Select((s, p) => (p == 0 ? "You " : "AI ") + NationLabel(s.Nation) + (s.Team > 0 ? " (T" + s.Team + ")" : "")));
                GUI.Label(new Rect(14, y + 66, 430, 20), nations, _small);
                if (GUI.Button(new Rect(r.width - 330, y + 22, 130, 44), "Load", _button)) GameShell.Resume(save);
                if (_deleteAsk == path)
                {
                    if (GUI.Button(new Rect(r.width - 190, y + 22, 110, 44), "Sure?", _button)) { GameShell.DeleteSave(path); _deleteAsk = null; }
                }
                else if (GUI.Button(new Rect(r.width - 190, y + 22, 110, 44), "Delete", _button)) _deleteAsk = path;
            }
            GUI.EndScrollView();
            if (GUI.Button(new Rect(r.x + 24, r.yMax - 76, 220, 52), "Main Menu", _button)) _page = Page.Main;
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
