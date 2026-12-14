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
    /// The start screen (docs/ui/screens.md "Main menu", docs/ui/lobby.md): New Game starts with the last lobby choices, Skirmish Editor is the
    /// original's Custom Game lobby, Load Game lists the saves. Drawn with IMGUI over the original's main-menu picture.
    /// shortcut: no per-slot nation/team/colour (the sim plays one nation and has no teams).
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
        private static readonly Color[] Slot =
        {
            new Color(0.2f, 0.4f, 0.95f), new Color(0.95f, 0.2f, 0.15f), new Color(0.2f, 0.8f, 0.3f), new Color(0.95f, 0.85f, 0.2f),
            new Color(0.7f, 0.3f, 0.9f), new Color(0.2f, 0.85f, 0.85f), new Color(0.95f, 0.55f, 0.15f), new Color(0.85f, 0.85f, 0.85f),
        };

        private Page _page;
        private GameInstall? _install;
        private Texture2D? _art, _logo, _panel;
        private GUIStyle? _button, _label, _title, _small;
        private SkirmishOptions _options = new SkirmishOptions();
        private int[] _ai = new int[7];
        private string[] _terrains = Array.Empty<string>();
        private int _terrain, _season, _size = 1;
        private string _seed = "1";
        private bool _freshSeed = true;
        private string _installText = "";
        private string _message = "";
        private Vector2 _scroll;
        private string? _deleteAsk;

        private void Start()
        {
            Application.runInBackground = true;
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            var cam = new GameObject("Menu camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.06f, 0.05f);
            _install = GameShell.Install();
            _terrains = GeneratorData.TerrainTypeNames.Concat(new[] { "Random" }).ToArray();
            var (options, ai) = GameShell.LoadLobby();
            _options = options; _ai = ai;
            _seed = options.Seed.ToString();
            _terrain = Mathf.Max(0, Array.FindIndex(_terrains, t => t.Equals(options.Terrain, StringComparison.OrdinalIgnoreCase)));
            if (int.TryParse(options.Terrain, out var number)) _terrain = Mathf.Clamp(number, 0, _terrains.Length - 1);
            _season = options.Desert ? 2 : options.Winter ? 1 : 0;
            _size = Mathf.Max(0, Array.IndexOf(SizeTags, options.MapSize));
            if (_install != null) LoadArt(_install);
            // scripted runs: HUSSARS_MENU = lobby | load | start
            switch (Environment.GetEnvironmentVariable("HUSSARS_MENU"))
            {
                case "lobby": _page = Page.Lobby; break;
                case "load": _page = Page.Load; break;
                case "start": if (_install != null) StartGame(); break;
            }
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
                if (GameShell.SetInstall(_installText)) { _install = GameShell.Install(); if (_install != null) LoadArt(_install); _message = ""; }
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
            if (GUI.Button(new Rect(x, y, 300, 56), "New Game", _button)) { StartGame(); }
            y += 70;
            if (GUI.Button(new Rect(x, y, 300, 56), "Load Game", _button)) { _page = Page.Load; _scroll = Vector2.zero; }
            y += 70;
            if (GUI.Button(new Rect(x, y, 300, 56), "Skirmish Editor", _button)) _page = Page.Lobby;
            y += 70;
            if (GUI.Button(new Rect(x, y, 300, 56), "Quit", _button)) Quit();
            GUI.Label(new Rect(x, y + 80, 300, 70), "New Game starts with the last Skirmish Editor settings.", new GUIStyle(_small!) { wordWrap = true });
        }

        // ---- the lobby

        private void Selector(Rect r, string label, string[] items, ref int index)
        {
            GUI.Label(new Rect(r.x, r.y, 190, r.height), label, _label);
            if (GUI.Button(new Rect(r.x + 200, r.y, 34, r.height), "<", _button)) index = (index + items.Length - 1) % items.Length;
            GUI.Label(new Rect(r.x + 240, r.y, r.width - 280, r.height), items[Mathf.Clamp(index, 0, items.Length - 1)], new GUIStyle(_label!) { alignment = TextAnchor.MiddleCenter });
            if (GUI.Button(new Rect(r.xMax - 34, r.y, 34, r.height), ">", _button)) index = (index + 1) % items.Length;
        }

        private void LobbyPage(float w, float h)
        {
            var r = new Rect(w / 2 - 519, 60, 1038, 780);
            Panel(r);
            GUI.Label(new Rect(r.x, r.y + 12, r.width, 44), "Skirmish Editor", _title);

            // players (left): you, then up to seven computer players
            GUI.Label(new Rect(r.x + 30, r.y + 70, 120, 26), "Player", _small);
            GUI.Label(new Rect(r.x + 230, r.y + 70, 120, 26), "Nation", _small);
            GUI.Label(new Rect(r.x + 340, r.y + 70, 60, 26), "Team", _small);
            GUI.Label(new Rect(r.x + 400, r.y + 70, 60, 26), "Colour", _small);
            for (var i = 0; i < 8; i++)
            {
                var y = r.y + 100 + i * 52;
                var row = new Rect(r.x + 24, y, 480, 44);
                if (i == 0) GUI.Label(new Rect(row.x + 6, y, 200, 44), "Cossack (you)", _label);
                else
                {
                    if (GUI.Button(new Rect(row.x, y + 6, 28, 32), "<", _button)) _ai[i - 1] = (_ai[i - 1] + Ais.Length - 1) % Ais.Length;
                    GUI.Label(new Rect(row.x + 32, y, 130, 44), Ais[_ai[i - 1]], new GUIStyle(_label!) { alignment = TextAnchor.MiddleCenter });
                    if (GUI.Button(new Rect(row.x + 164, y + 6, 28, 32), ">", _button)) _ai[i - 1] = (_ai[i - 1] + 1) % Ais.Length;
                }
                var alive = i == 0 || _ai[i - 1] > 0;
                if (alive)
                {
                    GUI.Label(new Rect(row.x + 206, y, 110, 44), "England", _label);
                    GUI.Label(new Rect(row.x + 320, y, 50, 44), "-", _label);
                    var old = GUI.color; GUI.color = Slot[i];
                    GUI.DrawTexture(new Rect(row.x + 384, y + 10, 40, 24), Texture2D.whiteTexture);
                    GUI.color = old;
                }
            }
            GUI.Label(new Rect(r.x + 30, r.y + 524, 470, 60), "All players play England and fight each other for now: nations and teams are not wired into the simulation yet.", new GUIStyle(_small!) { wordWrap = true });

            // map settings (right)
            var sx = r.x + 540; var sw = r.width - 540 - 28; var sy = r.y + 70;
            var line = 46f;
            Selector(new Rect(sx, sy, sw, 36), "Season", Seasons, ref _season); sy += line;
            Selector(new Rect(sx, sy, sw, 36), "Map Shape", _terrains, ref _terrain); sy += line;
            var relief = _options.Relief; Selector(new Rect(sx, sy, sw, 36), "Terrain Type", Relief, ref relief); _options.Relief = relief; sy += line;
            var res = _options.Resources; Selector(new Rect(sx, sy, sw, 36), "Starting Resources", Resources, ref res); _options.Resources = res; sy += line;
            var mines = _options.Mines; Selector(new Rect(sx, sy, sw, 36), "Minerals", Minerals, ref mines); _options.Mines = mines; sy += line;
            Selector(new Rect(sx, sy, sw, 36), "Map Size", Sizes, ref _size); sy += line;
            GUI.Label(new Rect(sx, sy, 190, 36), "Map Seed", _label);
            _seed = GUI.TextField(new Rect(sx + 200, sy + 2, 130, 32), _seed, 9, new GUIStyle(GUI.skin.textField) { fontSize = 16 });
            if (GUI.Button(new Rect(sx + 340, sy, 110, 36), "Roll", _button)) _seed = new System.Random().Next(1, 1000000).ToString();
            _freshSeed = GUI.Toggle(new Rect(sx + 200, sy + 42, 300, 28), _freshSeed, " New random map every game", new GUIStyle(GUI.skin.toggle) { fontSize = 16, normal = { textColor = _label!.normal.textColor }, onNormal = { textColor = _label.normal.textColor }, hover = { textColor = Color.white }, onHover = { textColor = Color.white } });
            sy += 90;
            GUI.Label(new Rect(sx, sy, sw, 100), "Players: " + (1 + _ai.Count(a => a > 0)) + "   Speed keys in game: + and -   Esc or F10: game menu", new GUIStyle(_small!) { wordWrap = true });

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
            o.Players = 1 + _ai.Count(a => a > 0);
            // lobby tag t (Normal=1 .. Impossible=4) is internal difficulty t-1, as in the original's FillComboBoxAIs; slot 0 is the human
            o.Difficulty = new[] { 0 }.Concat(_ai.Where(a => a > 0).Select(a => a - 1)).ToArray();
            o.MapSize = SizeTags[_size];
            var season = _season == 3 ? rng.Next(3) : _season;
            o.Winter = season == 1; o.Desert = season == 2;
            return o;
        }

        /// <summary>The original gives every game a new random map key; unticked, the seed field decides.</summary>
        private void StartGame()
        {
            if (_freshSeed) _seed = new System.Random().Next(1, 1000000).ToString();
            var play = Collect();
            GameShell.SaveLobby(play, _ai);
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
            _scroll = GUI.BeginScrollView(new Rect(r.x + 20, r.y + 70, r.width - 40, r.height - 160), _scroll, new Rect(0, 0, r.width - 70, saves.Count * 74 + 4));
            for (var i = 0; i < saves.Count; i++)
            {
                var (path, save) = saves[i];
                var y = i * 74;
                GUI.Box(new Rect(0, y, r.width - 70, 68), "");
                GUI.Label(new Rect(14, y + 4, 420, 30), save.Name, _label);
                GUI.Label(new Rect(14, y + 34, 560, 28), $"{save.SavedAt:g}   {save.Minutes:0.0} min   {save.Options.Terrain}, {save.Options.Players} players, seed {save.Options.Seed}", _small);
                if (GUI.Button(new Rect(r.width - 330, y + 12, 130, 44), "Load", _button)) GameShell.Resume(save);
                if (_deleteAsk == path)
                {
                    if (GUI.Button(new Rect(r.width - 190, y + 12, 110, 44), "Sure?", _button)) { File.Delete(path); _deleteAsk = null; }
                }
                else if (GUI.Button(new Rect(r.width - 190, y + 12, 110, 44), "Delete", _button)) _deleteAsk = path;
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
