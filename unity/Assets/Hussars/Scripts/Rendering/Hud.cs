#nullable enable
using System.Collections.Generic;
using System.Linq;
using Hussars.Game;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// The in-game overlay, laid out like the original's: resource bar at the top centre, population at the top left, a menu button at
    /// the top right, the selection panel at the bottom left, and match time above the minimap. Drawn with IMGUI and flat colours;
    /// the original's art (<c>data/hud/textures/ui/*.bmp</c>) is atlases whose layout is not mapped yet.
    /// The numbers are placeholders until the simulation exists: only the unit count and the selection come from the scene.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        // Wood, food, stone, gold, iron, coal: the order of the original's bar.
        public readonly int[] Resources = { 5000, 5000, 5000, 5000, 5000, 5000 };
        public int PopulationCap = 450;
        public UnitSelection Selection = null!;
        /// <summary>Resource icons from the original atlas, by resource type (1 food ... 6 coal); null draws flat colours.</summary>
        public System.Func<int, UiIcons.Icon?>? ResourceIcon;
        /// <summary>Called when the top-right Game Menu button is clicked.</summary>
        public System.Action? MenuClicked;
        public Color PlayerColour = new Color(0.9f, 0.5f, 0.2f);
        public int Population;
        /// <summary>Peasants gathering each resource, in the bar's order (counter.workersonres); null hides the counts.</summary>
        public int[]? Workers;
        /// <summary>Net income per game minute, in the bar's order; null hides the deltas.</summary>
        public int[]? IncomeDelta;
        /// <summary>Match time from the simulation; null falls back to the time since the scene loaded.</summary>
        public float? GameSeconds;
        private readonly List<(string Text, float Until)> _log = new List<(string, float)>();

        /// <summary><c>_misc_ShowLogMessage</c>: a line in the event log at the bottom left. shortcut: each line shows 8 s, at most 5; the original's timing is engine-side.</summary>
        public void Log(string text)
        {
            _log.Add((text, Time.unscaledTime + 8));
            if (_log.Count > 5) _log.RemoveAt(0);
        }
        private static readonly int[] ResourceTypes = { 2, 1, 3, 4, 5, 6 };   // the bar's order: wood, food, stone, gold, iron, coal
        private static readonly Color[] ResourceColours =
        {
            new Color(0.75f, 0.55f, 0.3f), new Color(0.85f, 0.35f, 0.3f), new Color(0.7f, 0.7f, 0.72f),
            new Color(0.95f, 0.78f, 0.2f), new Color(0.45f, 0.55f, 0.7f), new Color(0.25f, 0.25f, 0.27f),
        };
        private static readonly Color Panel = new Color(0.1f, 0.075f, 0.05f, 0.88f);
        private static readonly Color Edge = new Color(0.45f, 0.36f, 0.24f, 1);
        private GUIStyle _text = null!;
        private GUIStyle _small = null!;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var s = Screen.height / 1080f;
            _text ??= new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.93f, 0.9f, 0.82f) } };
            _small ??= new GUIStyle(_text) { alignment = TextAnchor.MiddleRight };
            _text.fontSize = Mathf.RoundToInt(15 * s);
            _small.fontSize = Mathf.RoundToInt(14 * s);

            // Resource bar.
            var bar = new Rect(Screen.width / 2f - 540 * s, 0, 1080 * s, 32 * s);
            Box(bar);
            var cell = bar.width / Resources.Length;
            for (var i = 0; i < Resources.Length; i++)
            {
                var x = bar.x + i * cell;
                var icon = ResourceIcon?.Invoke(ResourceTypes[i]);
                if (icon.HasValue) UiIcons.Draw(new Rect(x + 8 * s, 2 * s, 28 * s, 28 * s), icon.Value);
                else Fill(new Rect(x + 14 * s, 7 * s, 18 * s, 18 * s), ResourceColours[i]);
                // shortcut: no "-upkeep" term after the gold, iron and coal workers (hud.md "Income / upkeep")
                var workers = Workers == null ? "" : $"  <color=#707070>({Workers[i]})</color>";
                // Net income per game minute (gathering and mines minus upkeep), as sampled by SkirmishGame.UpdateHud.
                var delta = "";
                if (IncomeDelta != null)
                {
                    var d = IncomeDelta[i];
                    var colour = d > 0 ? "#8CD67A" : d < 0 ? "#FF5A4A" : "#707070";
                    delta = $"  <size={Mathf.Max(9, Mathf.RoundToInt(11 * s))}><color={colour}>{(d > 0 ? "+" : "")}{d}/m</color></size>";
                }
                GUI.Label(new Rect(x + 40 * s, 0, cell - 44 * s, bar.height), Resources[i] + workers + delta, _text);
            }

            // Population, top left.
            var pop = new Rect(8 * s, 8 * s, 190 * s, 30 * s);
            Box(pop);
            Fill(new Rect(pop.x + 8 * s, pop.y + 6 * s, 18 * s, 18 * s), PlayerColour);
            GUI.Label(new Rect(pop.x + 34 * s, pop.y, pop.width - 36 * s, pop.height), $"{(Population >= PopulationCap ? $"<color=#FF0000>{Population}</color>" : Population.ToString())} out of {PopulationCap}", _text);

            // Menu button, top right.
            var menu = new Rect(Screen.width - 190 * s, 0, 180 * s, 32 * s);
            Box(menu);
            GUI.Label(menu, "Game Menu", new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, fontSize = _text.fontSize });
            if (GUI.Button(menu, GUIContent.none, GUIStyle.none)) MenuClicked?.Invoke();

            // Match time, above the minimap.
            var map = Minimap.ScreenRect;
            var time = Mathf.FloorToInt(GameSeconds ?? Time.timeSinceLevelLoad);
            GUI.Label(new Rect(map.x - 120, Screen.height - map.yMax - 28 * s, map.width + 120, 24 * s), $"Game time {time / 60}:{time % 60:00}", _small);

            // event log, bottom left above the unit panel, newest at the bottom
            _log.RemoveAll(l => l.Until < Time.unscaledTime);
            for (var i = 0; i < _log.Count; i++)
                GUI.Label(new Rect(8 * s, Screen.height - (151 + 34 + 22 * (_log.Count - 1 - i)) * s, 900 * s, 22 * s), _log[i].Text, _text);

            DrawSelectionPanel(s);
        }

        private void DrawSelectionPanel(float s)
        {
            if (Selection == null || Selection.Selected.Count == 0) return;
            var rows = Selection.Selected.GroupBy(i => Selection.Types[i]).OrderByDescending(g => g.Count()).Take(6).ToList();
            var panel = new Rect(0, Screen.height - (40 + 24 * rows.Count) * s - 8 * s, 330 * s, (40 + 24 * rows.Count) * s);
            Box(panel);
            GUI.Label(new Rect(panel.x + 12 * s, panel.y + 4 * s, panel.width - 24 * s, 28 * s), $"{Selection.Selected.Count} selected", _text);
            for (var r = 0; r < rows.Count; r++)
            {
                var y = panel.y + (34 + 24 * r) * s;
                GUI.Label(new Rect(panel.x + 12 * s, y, 60 * s, 24 * s), rows[r].Count().ToString(), _text);
                GUI.Label(new Rect(panel.x + 72 * s, y, panel.width - 84 * s, 24 * s), rows[r].Key, _text);
            }
        }

        private static void Box(Rect r)
        {
            Fill(r, Edge);
            Fill(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), Panel);
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
