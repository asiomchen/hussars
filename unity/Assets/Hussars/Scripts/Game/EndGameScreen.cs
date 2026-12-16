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
    /// The end-of-game overlay (docs/ui/endgame.md): the original victory/defeat paper box with its Esc/Backspace flow and a compact
    /// one-page Statistics screen (players list, economy table and produced/lost lists).
    /// shortcut: one statistics page instead of the original's three (population and score graphs and the upgrade timeline are not
    /// drawn); no replay or save-replay buttons; produced/lost lists scroll instead of showing eleven rows.
    /// </summary>
    public sealed class EndGameScreen
    {
        private static readonly int[] ResourceOrder = { PlayerState.Wood, PlayerState.Food, PlayerState.Stone, PlayerState.Gold, PlayerState.Iron, PlayerState.Coal };
        private static readonly string[] ResourceNames = { "Wood", "Food", "Stone", "Gold", "Iron", "Coal" };
        private static readonly string[] CategoryNames = { "Units", "Fleet", "Artillery", "Buildings" };
        private static readonly Color Ink = new Color(0.196f, 0.098f, 0f);   // 0x321900
        private static readonly Color Paper = new Color(0.84f, 0.78f, 0.64f);
        private static readonly Color PaperDark = new Color(0.77f, 0.71f, 0.57f);
        private static readonly Color PaperLine = new Color(0.42f, 0.33f, 0.20f);

        public int SelectedPlayer { get; private set; }
        private Vector2 _prodScroll, _lostScroll;

        public void Open(int player)
        {
            SelectedPlayer = player;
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
                GUI.Label(new Rect(box.x, box.y + 10, box.width, 34), "Statistics", Label(26, true, TextAnchor.MiddleCenter));

                var winners = Enumerable.Range(0, game.Players).Where(game.IsWinner).Select(p => NationOf(game, p)).ToList();
                var subtitle = game.State == SkirmishState.Playing ? "Game in progress"
                    : winners.Count > 0 ? "Winner: " + string.Join(", ", winners) : "Game over";
                GUI.Label(new Rect(box.x, box.y + 43, box.width, 24), subtitle, Label(15, true, TextAnchor.MiddleCenter));
                Fill(new Rect(box.x + 16, box.y + 70, box.width - 32, 1), PaperLine);

                SelectedPlayer = Mathf.Clamp(SelectedPlayer, 0, Mathf.Max(0, game.Players - 1));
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

                var button = Button(17);
                var by = box.yMax - 54;
                if (GUI.Button(new Rect(box.x + box.width * 0.5f - 230, by, 220, 40), "Back to game", button)) onBack();
                if (GUI.Button(new Rect(box.x + box.width * 0.5f + 10, by, 220, 40), "Exit to Menu", button)) onExit();
            }
            finally { GUI.matrix = old; }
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
