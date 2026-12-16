#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hussars.Sim;
using Hussars.Skirmish;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// The end-of-game overlay (docs/ui/endgame.md): the original victory/defeat paper box with its Esc/Backspace flow and the three-page
    /// Statistics screen (0 Population and upgrades, 1 Score Dynamics, 2 Statistics tables).
    /// shortcut: upgrade markers are labelled cells with a hover tooltip instead of atlas icons (UiIcons is private to SkirmishGame);
    /// no replay or save-replay buttons; produced/lost lists scroll instead of showing eleven rows.
    /// </summary>
    public sealed class EndGameScreen
    {
        private const int PageCount = 3;
        private static readonly int[] ResourceOrder = { PlayerState.Wood, PlayerState.Food, PlayerState.Stone, PlayerState.Gold, PlayerState.Iron, PlayerState.Coal };
        private static readonly string[] ResourceNames = { "Wood", "Food", "Stone", "Gold", "Iron", "Coal" };
        private static readonly string[] CategoryNames = { "Units", "Fleet", "Artillery", "Buildings" };
        private static readonly Color Ink = new Color(0.196f, 0.098f, 0f);   // 0x321900
        private static readonly Color Paper = new Color(0.84f, 0.78f, 0.64f);
        private static readonly Color PaperDark = new Color(0.77f, 0.71f, 0.57f);
        private static readonly Color PaperLine = new Color(0.42f, 0.33f, 0.20f);

        public int SelectedPlayer { get; private set; }
        public int Page { get; private set; }
        private Vector2 _prodScroll, _lostScroll;

        public void Open(int player)
        {
            SelectedPlayer = player;
            // scripted screenshots: HUSSARS_END_PAGE=0|1|2 opens that statistics page first (default 0)
            Page = int.TryParse(Environment.GetEnvironmentVariable("HUSSARS_END_PAGE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var page)
                && page >= 0 && page < PageCount ? page : 0;
            _prodScroll = _lostScroll = Vector2.zero;
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void Window(Rect r)
        {
            Fill(r, PaperLine);
            Fill(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), Paper);
            Fill(new Rect(r.x + 4, r.y + 4, r.width - 8, 2), new Color(PaperLine.r, PaperLine.g, PaperLine.b, 0.5f));
        }

        private static GUIStyle Label(int size, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool rich = false) =>
            new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = anchor, richText = rich, wordWrap = false,
                normal = { textColor = Ink },
            };

        private static GUIStyle Button(int size) =>
            new GUIStyle(GUI.skin.button) { fontSize = size, fontStyle = FontStyle.Bold, normal = { textColor = Ink }, hover = { textColor = Ink }, active = { textColor = Ink } };

        private static string Group(int v) => v.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
        private static string Cell(int v) => v == 0 ? "" : Group(v);

        private static string NationOf(SkirmishSession game, int player)
        {
            var types = game.TypesFor(player);
            return types.DisplayName(types.Nation);
        }

        private static string NameOf(SkirmishSession game, int player) =>
            NationOf(game, player) + (player == game.Human ? " (You)" : " (AI)");

        private static int CategoryOf(UnitType type) =>
            type.IsBuilding ? 3 : type.Water ? 1 : type.BArtillery ? 2 : 0;

        private static void BeginScreen(float scale, out float width, out float height)
        {
            width = Screen.width / scale;
            height = 900f;
        }

        public void DrawDialog(SkirmishSession game, Action onStatistics, Action onClose)
        {
            var scale = Screen.height / 900f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            BeginScreen(scale, out var w, out var h);
            try
            {
                Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, 0.65f));
                var lost = game.State == SkirmishState.Lost;
                var fallback = lost ? "DEFEAT! Press ESC to exit.\nor BACKSPACE to close this message." : "VICTORY! Press ESC to exit.\nor BACKSPACE to close this message.";
                var text = game.Types.Text("gui", lost ? "text.endgame.lose" : "text.engame.win", fallback);
                var style = Label(21, anchor: TextAnchor.MiddleCenter);
                var measured = style.CalcSize(new GUIContent(text));
                var width = Mathf.Clamp(Mathf.Max(measured.x + 76, 320), 260, w - 40);
                var height = Mathf.Max(140, measured.y + 44);
                var box = new Rect((w - width) * 0.5f, (h - height) * 0.5f, width, height);
                Window(box);
                GUI.Label(box, text, style);
                var close = new Rect(box.xMax - 34, box.y + 8, 26, 24);
                if (GUI.Button(close, "X", Button(14))) onStatistics();
            }
            finally { GUI.matrix = old; }
        }

        public void DrawStatistics(SkirmishSession game, Action onBack, Action onExit)
        {
            var scale = Screen.height / 900f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            BeginScreen(scale, out var w, out var h);
            try
            {
                Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, 0.65f));
                var boxWidth = Mathf.Min(1238f, w - 24);
                var boxHeight = Mathf.Min(750f, h - 24);
                var box = new Rect((w - boxWidth) * 0.5f, (h - boxHeight) * 0.5f, boxWidth, boxHeight);
                Window(box);
                var pageTitle = PageTitle(game, Page);
                var heading = Page == 2 ? pageTitle : "Statistics - " + pageTitle;
                GUI.Label(new Rect(box.x, box.y + 10, box.width, 34), heading, Label(26, true, TextAnchor.MiddleCenter));

                var winners = Enumerable.Range(0, game.Players).Where(game.IsWinner).Select(p => NationOf(game, p)).ToList();
                var subtitle = game.State == SkirmishState.Playing ? "Game in progress"
                    : winners.Count > 0 ? "Winner: " + string.Join(", ", winners) : "Game over";
                GUI.Label(new Rect(box.x, box.y + 43, box.width, 24), subtitle, Label(15, true, TextAnchor.MiddleCenter));
                Fill(new Rect(box.x + 16, box.y + 70, box.width - 32, 1), PaperLine);

                SelectedPlayer = Mathf.Clamp(SelectedPlayer, 0, Mathf.Max(0, game.Players - 1));
                if (Page == 2) DrawTablesPage(game, box);
                else DrawGraphPage(game, box, Page);

                var button = Button(17);
                var by = box.yMax - 54;
                var nav = Button(15);
                if (GUI.Button(new Rect(box.x + 20, by, 80, 40), "Prev", nav)) Page = (Page + PageCount - 1) % PageCount;
                GUI.Label(new Rect(box.x + 106, by, 92, 40), $"{Page + 1} / {PageCount}", Label(15, true, TextAnchor.MiddleCenter));
                if (GUI.Button(new Rect(box.x + 204, by, 80, 40), "Next", nav)) Page = (Page + 1) % PageCount;
                if (GUI.Button(new Rect(box.x + box.width * 0.5f - 230, by, 220, 40), "Back to game", button)) onBack();
                if (GUI.Button(new Rect(box.x + box.width * 0.5f + 10, by, 220, 40), "Exit to Menu", button)) onExit();
            }
            finally { GUI.matrix = old; }
        }

        private void DrawTablesPage(SkirmishSession game, Rect box)
        {
            var left = new Rect(box.x + 14, box.y + 78, 300, box.height - 78 - 68);
            Fill(left, PaperLine);
            Fill(new Rect(left.x + 2, left.y + 2, left.width - 4, left.height - 4), PaperDark);
            GUI.Label(new Rect(left.x + 10, left.y + 4, left.width - 20, 24), "Players", Label(16, true));

            var rowH = 47;
            for (var p = 0; p < game.Players; p++)
            {
                var row = new Rect(left.x + 8, left.y + 30 + p * rowH, left.width - 16, rowH - 4);
                var selected = p == SelectedPlayer;
                Fill(row, selected ? new Color(0.92f, 0.87f, 0.73f) : new Color(0.71f, 0.65f, 0.52f));
                Fill(new Rect(row.x, row.y, 3, row.height), selected ? Ink : PaperLine);
                if (GUI.Button(row, GUIContent.none, GUIStyle.none) && !selected)
                {
                    SelectedPlayer = p;
                    _prodScroll = _lostScroll = Vector2.zero;
                }
                var colourIndex = p < game.Colours.Length ? game.Colours[p] : p;
                var pc = PlayerColour(colourIndex);
                Fill(new Rect(row.x + 9, row.y + 10, 14, 14), PaperLine);
                Fill(new Rect(row.x + 10, row.y + 11, 12, 12), pc);
                var pl = game.World.Player(p);
                var tag = game.IsWinner(p) ? "  WINNER" : game.IsOut(p) && game.State != SkirmishState.Playing ? "  Out" : "";
                GUI.Label(new Rect(row.x + 32, row.y + 3, row.width - 36, 20), NameOf(game, p) + tag, Label(14, true));
                GUI.Label(new Rect(row.x + 32, row.y + 22, row.width - 36, 18), $"Score {Group(pl.Score)}   Pop {pl.FarmUsed}", Label(12));
            }

            var right = new Rect(box.x + 328, box.y + 78, box.width - 342, box.height - 78 - 68);
            var sp = SelectedPlayer;
            var stat = game.World.Player(sp);
            GUI.Label(new Rect(right.x, right.y, right.width, 24),
                $"{NameOf(game, sp)}   Score {Group(stat.Score)}   Population {stat.FarmUsed}", Label(16, true));
            DrawEconomy(right, stat, right.y + 30);

            var listY = right.y + 30 + (11 + 1) * 25 + 10;
            var listH = right.yMax - listY;
            var listW = (right.width - 10) * 0.5f;
            DrawList(game, sp, stat.Produced, "Units produced", new Rect(right.x, listY, listW, listH), ref _prodScroll);
            DrawList(game, sp, stat.Lost, "Units lost", new Rect(right.x + listW + 10, listY, listW, listH), ref _lostScroll);
        }

        private static string PageTitle(SkirmishSession game, int page) => page == 0
            ? game.Types.Text("misc", "endgamestatistics.population", "Population and upgrades")
            : page == 1 ? game.Types.Text("misc", "endgamestatistics.scores", "Score Dynamics") : "Statistics";

        private static Color PlayerColourOf(SkirmishSession game, int player) =>
            PlayerColour(player < game.Colours.Length ? game.Colours[player] : player);

        private static void DrawGraphPage(SkirmishSession game, Rect box, int page)
        {
            var content = new Rect(box.x + 20, box.y + 82, box.width - 40, box.height - 82 - 62);
            var chartH = Mathf.Clamp(content.height * 0.5f, 180, 320);
            var chart = new Rect(content.x, content.y, content.width, chartH);
            DrawGraph(game, chart, page == 1);
            var band = new Rect(content.x, chart.yMax + 12, content.width, Mathf.Max(0, content.yMax - chart.yMax - 12));
            DrawUpgradeBand(game, band);
        }

        private static void DrawGraph(SkirmishSession game, Rect area, bool scores)
        {
            Fill(area, PaperLine);
            Fill(new Rect(area.x + 1, area.y + 1, area.width - 2, area.height - 2), PaperDark);
            var plot = new Rect(area.x + 56, area.y + 14, area.width - 56 - 16, area.height - 14 - 22);
            var maxValue = 1;
            var maxSamples = 0;
            for (var p = 0; p < game.Players; p++)
            {
                var samples = scores ? game.World.Player(p).ScoreSamples : game.World.Player(p).PopulationSamples;
                maxSamples = Mathf.Max(maxSamples, samples.Count);
                for (var i = 0; i < samples.Count; i++) if (samples[i] > maxValue) maxValue = samples[i];
            }
            var gridStyle = Label(11, false, TextAnchor.MiddleRight);
            for (var step = 0; step <= 7; step++)
            {
                var y = plot.yMax - plot.height * step / 7f;
                Fill(new Rect(plot.x, y, plot.width, 1), new Color(PaperLine.r, PaperLine.g, PaperLine.b, step == 0 || step == 7 ? 0.55f : 0.28f));
                // original score page draws y labels as value / 100 (bpseudofloat); the grid itself is maxvalue / 7 steps
                var raw = (int)Math.Round(maxValue * step / 7f);
                var label = scores ? (raw / 100).ToString(CultureInfo.InvariantCulture) : raw.ToString(CultureInfo.InvariantCulture);
                GUI.Label(new Rect(area.x + 4, y - 8, 48, 16), label, gridStyle);
            }
            if (maxSamples <= 0) return;
            var denom = Mathf.Max(1, maxSamples - 1);
            for (var p = 0; p < game.Players; p++)
            {
                var samples = scores ? game.World.Player(p).ScoreSamples : game.World.Player(p).PopulationSamples;
                if (samples.Count == 0) continue;
                var colour = PlayerColourOf(game, p);
                if (samples.Count == 1)
                {
                    var y = plot.yMax - Mathf.Clamp01(samples[0] / (float)maxValue) * plot.height;
                    Fill(new Rect(plot.x - 2, y - 2, 4, 4), colour);
                    continue;
                }
                for (var i = 1; i < samples.Count; i++)
                {
                    var x0 = plot.xMin + plot.width * (i - 1) / denom;
                    var x1 = plot.xMin + plot.width * i / denom;
                    var y0 = plot.yMax - Mathf.Clamp01(samples[i - 1] / (float)maxValue) * plot.height;
                    var y1 = plot.yMax - Mathf.Clamp01(samples[i] / (float)maxValue) * plot.height;
                    DrawLine(new Vector2(x0, y0), new Vector2(x1, y1), colour);
                }
            }
        }

        private static void DrawLine(Vector2 a, Vector2 b, Color colour, float thickness = 2f)
        {
            var dx = b.x - a.x;
            var dy = b.y - a.y;
            var length = Mathf.Sqrt(dx * dx + dy * dy);
            if (length <= 0.01f) return;
            var oldMatrix = GUI.matrix;
            var oldColor = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, a);
            GUI.color = colour;
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, length, thickness), Texture2D.whiteTexture);
            GUI.color = oldColor;
            GUI.matrix = oldMatrix;
        }

        private static void DrawUpgradeBand(SkirmishSession game, Rect area)
        {
            if (game.Players <= 0 || area.height <= 0) return;
            var gameTime = game.World.Time;
            var rowH = Mathf.Min(52f, area.height / game.Players);
            var cellSize = Mathf.Clamp(rowH - 6, 16, 46);
            string? hoverName = null;
            var hoverRect = default(Rect);
            for (var p = 0; p < game.Players; p++)
            {
                var row = new Rect(area.x, area.y + p * rowH, area.width, rowH);
                if (p > 0) Fill(new Rect(row.x, row.y, row.width, 1), new Color(PaperLine.r, PaperLine.g, PaperLine.b, 0.25f));
                Fill(new Rect(row.x, row.y + row.height * 0.5f - 7, 14, 14), PaperLine);
                Fill(new Rect(row.x + 1, row.y + row.height * 0.5f - 6, 12, 12), PlayerColourOf(game, p));
                GUI.Label(new Rect(row.x + 20, row.y, 150, row.height), NameOf(game, p), Label(12, true));
                var bandX = row.x + 176;
                var bandW = Mathf.Max(20, row.width - 176);
                Fill(new Rect(bandX, row.y + row.height * 0.5f, bandW, 1), new Color(PaperLine.r, PaperLine.g, PaperLine.b, 0.35f));
                if (gameTime <= 0) continue;
                var pl = game.World.Player(p);
                var cat = game.TypesFor(p);
                var ups = new List<(float Time, string Name, string Id)>();
                foreach (var kv in pl.UpgradesDoneTime)
                {
                    if (kv.Value <= 0) continue;
                    var up = pl.Upgrades?.Get(kv.Key);
                    if (up == null || up.Level > 2) continue;
                    if (up.Kind == UpgradeType.Damage || up.Kind == UpgradeType.Protection) continue;
                    ups.Add((kv.Value, cat.UpgradeName(up.Id, up.Value), up.Id));
                }
                ups.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : string.CompareOrdinal(a.Id, b.Id));
                var textStyle = Label(cellSize >= 30 ? 11 : 9, true, TextAnchor.MiddleCenter);
                foreach (var up in ups)
                {
                    var t = Mathf.Clamp01(up.Time / gameTime);
                    var cell = new Rect(bandX + Mathf.Round((bandW - cellSize) * t), row.y + (row.height - cellSize) * 0.5f, cellSize, cellSize);
                    Fill(cell, PaperLine);
                    Fill(new Rect(cell.x + 1, cell.y + 1, cell.width - 2, cell.height - 2), new Color(0.91f, 0.86f, 0.72f));
                    GUI.Label(cell, MarkerLabel(up.Name, up.Id), textStyle);
                    if (cell.Contains(Event.current.mousePosition)) { hoverName = up.Name; hoverRect = cell; }
                }
            }
            if (hoverName == null) return;
            var measure = Label(12).CalcSize(new GUIContent(hoverName));
            var width = Mathf.Clamp(measure.x + 16, 40, 260);
            var tip = new Rect(Mathf.Clamp(hoverRect.x + hoverRect.width * 0.5f - width * 0.5f, area.x, area.xMax - width), Mathf.Max(area.y, hoverRect.y - 24), width, 22);
            Fill(new Rect(tip.x - 1, tip.y - 1, tip.width + 2, tip.height + 2), PaperLine);
            Fill(tip, new Color(0.94f, 0.90f, 0.79f));
            GUI.Label(tip, hoverName, Label(12, false, TextAnchor.MiddleCenter));
        }

        private static string MarkerLabel(string name, string id)
        {
            var letters = new System.Text.StringBuilder();
            var start = true;
            foreach (var ch in name)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    if (start) { letters.Append(char.ToUpperInvariant(ch)); start = false; }
                }
                else start = true;
                if (letters.Length >= 2) break;
            }
            if (letters.Length == 0)
            {
                var tail = id.Contains('.') ? id.Substring(id.LastIndexOf('.') + 1) : id;
                foreach (var ch in tail)
                    if (char.IsLetterOrDigit(ch))
                    {
                        letters.Append(char.ToUpperInvariant(ch));
                        if (letters.Length >= 2) break;
                    }
            }
            return letters.Length == 0 ? "?" : letters.ToString();
        }

        private static Color PlayerColour(int index)
        {
            // gKeyColor table (docs/formats/materials.md), same as SkirmishGame.PlayerColours.
            switch (((index % 12) + 12) % 12)
            {
                case 0: return new Color(206 / 255f, 8 / 255f, 7 / 255f);
                case 1: return new Color(31 / 255f, 101 / 255f, 203 / 255f);
                case 2: return new Color(58 / 255f, 255 / 255f, 160 / 255f);
                case 3: return new Color(146 / 255f, 61 / 255f, 216 / 255f);
                case 4: return new Color(255 / 255f, 106 / 255f, 6 / 255f);
                case 5: return new Color(36 / 255f, 180 / 255f, 18 / 255f);
                case 6: return new Color(164 / 255f, 255 / 255f, 255 / 255f);
                case 7: return new Color(255 / 255f, 80 / 255f, 140 / 255f);
                case 8: return new Color(255 / 255f, 235 / 255f, 0);
                case 9: return new Color(0, 153 / 255f, 167 / 255f);
                case 10: return new Color(140 / 255f, 190 / 255f, 80 / 255f);
                default: return new Color(140 / 255f, 100 / 255f, 80 / 255f);
            }
        }

        private static void DrawEconomy(Rect right, PlayerState stat, float y)
        {
            const float labelW = 205;
            var colW = (right.width - labelW) / ResourceOrder.Length;
            var header = Label(14, true);
            GUI.Label(new Rect(right.x, y, labelW, 25), "Resource", header);
            for (var c = 0; c < ResourceOrder.Length; c++)
                GUI.Label(new Rect(right.x + labelW + c * colW, y, colW, 25), ResourceNames[c], Label(14, true, TextAnchor.MiddleCenter));
            y += 25;

            var totalSpent = new int[PlayerState.Count];
            for (var i = 0; i < totalSpent.Length; i++)
                totalSpent[i] = stat.SpentOnUnits[i] + stat.SpentOnBuildings[i] + stat.SpentOnUpgrades[i] + stat.SpentOnMines[i] + stat.SpentOnUpkeep[i];
            var rows = new (string Label, int[] Values)[]
            {
                ("Total gathered", stat.Gathered),
                ("Spent on units", stat.SpentOnUnits),
                ("Spent on buildings", stat.SpentOnBuildings),
                ("Spent on upgrades", stat.SpentOnUpgrades),
                ("Spent on mines", stat.SpentOnMines),
                ("Spent on upkeep", stat.SpentOnUpkeep),
                ("Total spent", totalSpent),
                ("Bought on market", stat.MarketBought),
                ("Sold on market", stat.MarketSold),
            };
            for (var r = 0; r < rows.Length; r++)
            {
                var row = new Rect(right.x, y, right.width, 25);
                if ((r & 1) == 0) Fill(row, new Color(PaperDark.r, PaperDark.g, PaperDark.b, 0.5f));
                var bold = rows[r].Label == "Total spent";
                GUI.Label(new Rect(right.x + 6, y, labelW - 6, 25), rows[r].Label, Label(14, bold));
                for (var c = 0; c < ResourceOrder.Length; c++)
                    GUI.Label(new Rect(right.x + labelW + c * colW, y, colW, 25), Cell(rows[r].Values[ResourceOrder[c]]), Label(14, bold, TextAnchor.MiddleCenter));
                y += 25;
            }
        }

        private static void DrawList(SkirmishSession game, int player, Dictionary<string, int> counts, string title, Rect area, ref Vector2 scroll)
        {
            GUI.Label(new Rect(area.x, area.y, area.width, 22), title, Label(15, true));
            var view = new Rect(area.x, area.y + 24, area.width, Mathf.Max(20, area.height - 24));
            Fill(view, PaperLine);
            Fill(new Rect(view.x + 1, view.y + 1, view.width - 2, view.height - 2), PaperDark);

            var cat = game.TypesFor(player);
            var items = new List<(string Name, int Category, int Count)>();
            foreach (var kv in counts)
            {
                if (kv.Value <= 0) continue;
                var name = kv.Key;
                var category = 0;
                if (cat.Has(kv.Key))
                {
                    var type = cat.Get(kv.Key);
                    name = cat.DisplayName(kv.Key);
                    category = CategoryOf(type);
                }
                items.Add((name, category, kv.Value));
            }
            var contentH = 12f;
            var heights = new int[CategoryNames.Length];
            for (var c = 0; c < heights.Length; c++) heights[c] = items.Count(i => i.Category == c);
            for (var c = 0; c < heights.Length; c++) if (heights[c] > 0) contentH += 24 + heights[c] * 20;
            contentH += 6;

            scroll = GUI.BeginScrollView(view, scroll, new Rect(0, 0, view.width - 18, Mathf.Max(contentH, view.height - 2)));
            var textStyle = Label(13);
            var countStyle = Label(13, false, TextAnchor.MiddleRight);
            var headStyle = Label(13, true);
            var y = 6f;
            for (var c = 0; c < CategoryNames.Length; c++)
            {
                var group = items.Where(i => i.Category == c).OrderBy(i => i.Name, StringComparer.Ordinal).ToList();
                if (group.Count == 0) continue;
                GUI.Label(new Rect(8, y, view.width - 26, 22), CategoryNames[c], headStyle);
                y += 24;
                foreach (var item in group)
                {
                    GUI.Label(new Rect(16, y, view.width - 76, 20), item.Name, textStyle);
                    GUI.Label(new Rect(view.width - 62, y, 38, 20), Group(item.Count), countStyle);
                    y += 20;
                }
            }
            GUI.EndScrollView();
        }
    }
}
