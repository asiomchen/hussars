#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hussars.Game;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// The in-game overlay, laid out like the original's: resource bar at the top centre, population at the top left, a menu button at
    /// the top right, the selection panel at the bottom left, and match time above the minimap. Uses the original HUD art and bitmap
    /// fonts when the install has them (docs/ui/hud.md, docs/ui/text.md) and falls back to flat IMGUI boxes and the default font.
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
        // resource bar / population text colour: (255 * 0.921875 * 0.94, 255 * 0.75 * 0.98, 255 * 0.59375 * 0.98) (showresourcepanel.inc)
        private static readonly Color Warm = new Color(0.921875f * 0.94f, 0.75f * 0.98f, 0.59375f * 0.98f);
        private static readonly Color DarkGrey = new Color(112 / 255f, 112 / 255f, 112 / 255f);
        private static readonly Color Red = new Color(1, 0, 0);
        private static readonly Color DeltaUp = new Color32(140, 214, 122, 255);
        private static readonly Color DeltaDown = new Color32(255, 90, 74, 255);
        // resource text boxes, centres relative to the resource panel middle in the bar's order (showresourcepanel.inc)
        private static readonly float[] ResourceBoxCentres = { -321, -159, 3, 164, 326, 488 };
        private GUIStyle _text = null!;
        private GUIStyle _small = null!;
        private HudArt? _art;
        private bool _artTried, _menuPressed;

        /// <summary>docs/ui/hud.md: dpiscale is 1 below 2520 px viewer width, viewer / 1260 below 1260. shortcut: DPI scaling above 2520 px is not reproduced.</summary>
        private static float HudScale(out float viewWidth, out float xoff)
        {
            var sc = Screen.width < 1260 ? Screen.width / 1260f : 1f;
            viewWidth = Screen.width / sc;
            xoff = Screen.width < 1280 ? Mathf.Round(-45 * sc) : Screen.width < 1440 ? -100 : 0;
            return sc;
        }

        private static float RoundPx(float v) => Mathf.Floor(v + 0.5f);

        private static Rect MenuRect(float sc, float viewWidth) =>
            new Rect(RoundPx((viewWidth - 204 - 1) * sc), RoundPx(1 * sc), RoundPx(204 * sc), RoundPx(41 * sc));

        /// <summary>
        /// Hit rectangles of the top HUD in IMGUI pixels (origin top-left), for input blocking (docs/ui/hud.md): the Game Menu button,
        /// the resource bar (union of the textured bar and the flat fallback), and the top-left population/idle column.
        /// </summary>
        public static Rect MenuButtonRect()
        {
            var sc = HudScale(out var viewWidth, out _);
            return MenuRect(sc, viewWidth);
        }

        /// <summary>Top-centre resource bar area (texture 1159x58 at y=-7, unioned with the flat fallback bar), top-left origin.</summary>
        public static Rect ResourceBarRect()
        {
            var sc = HudScale(out var viewWidth, out var xoff);
            var s = Screen.height / 1080f;
            var artX = RoundPx((viewWidth * 0.5f - 579.5f + xoff) * sc);
            var artTop = RoundPx(-7 * sc);
            var art = Rect.MinMaxRect(artX, Mathf.Max(0, artTop), artX + RoundPx(1159 * sc), Mathf.Max(0, artTop + RoundPx(58 * sc)));
            var flat = new Rect(Screen.width / 2f - 540 * s, 0, 1080 * s, 32 * s);
            return Rect.MinMaxRect(Mathf.Min(art.xMin, flat.xMin), Mathf.Min(art.yMin, flat.yMin), Mathf.Max(art.xMax, flat.xMax), Mathf.Max(art.yMax, flat.yMax));
        }

        /// <summary>Top-left population counter block (nofarm icon + text; unioned with the flat fallback box); the idle button at (3,64) is separate.</summary>
        public static Rect PopulationRect()
        {
            var sc = HudScale(out _, out _);
            var s = Screen.height / 1080f;
            var art = new Rect(0, 0, RoundPx(300 * sc), RoundPx(58 * sc));
            var flat = new Rect(8 * s, 8 * s, 190 * s, 30 * s);
            return Rect.MinMaxRect(Mathf.Min(art.xMin, flat.xMin), Mathf.Min(art.yMin, flat.yMin), Mathf.Max(art.xMax, flat.xMax), Mathf.Max(art.yMax, flat.yMax));
        }

        private void EnsureArt()
        {
            if (_artTried) return;
            _artTried = true;
            try
            {
                var install = GameShell.Install();
                if (install != null) _art = HudArt.Load(install);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Hussars] HUD art not loaded: " + e.Message);
                _art = null;
            }
        }

        private void OnGUI()
        {
            var ev = Event.current;
            var sc = HudScale(out var viewWidth, out var xoff);
            var menuRect = MenuRect(sc, viewWidth);
            if (ev.type == EventType.MouseDown && ev.button == 0) _menuPressed = menuRect.Contains(ev.mousePosition);
            else if (ev.type == EventType.MouseUp && ev.button == 0)
            {
                var clicked = _menuPressed && menuRect.Contains(ev.mousePosition);
                _menuPressed = false;
                if (clicked)
                {
                    MenuClicked?.Invoke();
                    ev.Use();
                }
            }
            if (ev.type != EventType.Repaint) return;

            EnsureArt();
            var s = Screen.height / 1080f;
            _text ??= new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.93f, 0.9f, 0.82f) } };
            _small ??= new GUIStyle(_text) { alignment = TextAnchor.MiddleRight };
            _text.fontSize = Mathf.RoundToInt(15 * s);
            _small.fontSize = Mathf.RoundToInt(14 * s);

            DrawResourceBar(s, sc, viewWidth, xoff);
            DrawPopulation(s, sc);
            DrawMenuButton(menuRect, sc);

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

        private void DrawResourceBar(float s, float sc, float viewWidth, float xoff)
        {
            var art = _art;
            if (art != null && art.Bar is { } barIcon)
            {
                var bar = new Rect(RoundPx((viewWidth * 0.5f - 579.5f + xoff) * sc), RoundPx(-7 * sc), RoundPx(1159 * sc), RoundPx(58 * sc));
                UiIcons.Draw(bar, barIcon);
                var font = art.Serif13;
                for (var i = 0; i < Resources.Length; i++)
                {
                    var boxLeft = RoundPx((viewWidth * 0.5f + ResourceBoxCentres[i] + xoff - 81) * sc);
                    var value = Resources[i] > 99999999 ? "9999999+" : Resources[i].ToString(CultureInfo.InvariantCulture);
                    if (font != null)
                    {
                        var lineTop = RoundPx((-11 + (58 - font.CharHeight) / 2) * sc);
                        var x = boxLeft;
                        x = DrawSpan(font, x, lineTop, sc, value, Warm);
                        // shortcut: no "-upkeep" term after the gold, iron and coal workers (hud.md "Income / upkeep")
                        if (Workers != null) x = DrawSpan(font, x, lineTop, sc, "  (" + Workers[i].ToString(CultureInfo.InvariantCulture) + ")", DarkGrey);
                        // Net income per game minute (gathering and mines minus upkeep), as sampled by SkirmishGame.UpdateHud.
                        if (IncomeDelta != null)
                        {
                            var d = IncomeDelta[i];
                            var colour = d > 0 ? DeltaUp : d < 0 ? DeltaDown : DarkGrey;
                            DrawSpan(font, x, lineTop, sc, "  " + (d > 0 ? "+" : "") + d.ToString(CultureInfo.InvariantCulture) + "/m", colour);
                        }
                    }
                    else
                    {
                        var workers = Workers == null ? "" : $"  <color=#707070>({Workers[i]})</color>";
                        var delta = "";
                        if (IncomeDelta != null)
                        {
                            var d = IncomeDelta[i];
                            var colour = d > 0 ? "#8CD67A" : d < 0 ? "#FF5A4A" : "#707070";
                            delta = $"  <size={Mathf.Max(9, Mathf.RoundToInt(11 * s))}><color={colour}>{(d > 0 ? "+" : "")}{d}/m</color></size>";
                        }
                        GUI.Label(new Rect(boxLeft, RoundPx(-11 * sc), RoundPx(162 * sc), RoundPx(58 * sc)), value + workers + delta, _text);
                    }
                }
                return;
            }

            // Fallback when the install's art is missing: the flat bar.
            var flat = new Rect(Screen.width / 2f - 540 * s, 0, 1080 * s, 32 * s);
            Box(flat);
            var cell = flat.width / Resources.Length;
            for (var i = 0; i < Resources.Length; i++)
            {
                var x = flat.x + i * cell;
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
                GUI.Label(new Rect(x + 40 * s, 0, cell - 44 * s, flat.height), Resources[i] + workers + delta, _text);
            }
        }

        private static float DrawSpan(HudArt.BitmapFont font, float x, float top, float scale, string text, Color colour)
        {
            HudArt.Draw(font, x, top, text, colour, scale);
            return x + HudArt.Width(font, text, scale);
        }

        private void DrawPopulation(float s, float sc)
        {
            var art = _art;
            var atCap = Population >= PopulationCap;
            var text = (atCap ? $"<color=#FF0000>{Population}</color>" : Population.ToString(CultureInfo.InvariantCulture)) + " out of " + PopulationCap.ToString(CultureInfo.InvariantCulture);
            if (art != null && art.NoFarm is { } farmIcon)
            {
                // shortcut: the original fades the icon in and out over 0.85 s at the cap; approximated with an alpha pulse.
                var alpha = atCap ? 0.4f + 0.6f * (0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * (2f * Mathf.PI / 0.85f))) : 1f;
                UiIcons.Draw(new Rect(0, RoundPx(8 * sc), RoundPx(53 * sc), RoundPx(52 * sc)), farmIcon, alpha);
                var font = art.Sans12;
                if (font != null)
                {
                    var top = RoundPx((5 + (58 - font.CharHeight) / 2) * sc);
                    var x = RoundPx(64 * sc);
                    if (atCap)
                    {
                        x = DrawSpan(font, x, top, sc, Population.ToString(CultureInfo.InvariantCulture), Red);
                        DrawSpan(font, x, top, sc, " out of " + PopulationCap.ToString(CultureInfo.InvariantCulture), Warm);
                    }
                    else DrawSpan(font, x, top, sc, Population.ToString(CultureInfo.InvariantCulture) + " out of " + PopulationCap.ToString(CultureInfo.InvariantCulture), Warm);
                }
                else GUI.Label(new Rect(RoundPx(64 * sc), RoundPx(5 * sc), RoundPx(270 * sc), RoundPx(58 * sc)), text, _text);
                return;
            }

            // Fallback, top left: the flat box.
            var pop = new Rect(8 * s, 8 * s, 190 * s, 30 * s);
            Box(pop);
            Fill(new Rect(pop.x + 8 * s, pop.y + 6 * s, 18 * s, 18 * s), PlayerColour);
            GUI.Label(new Rect(pop.x + 34 * s, pop.y, pop.width - 36 * s, pop.height), text, _text);
        }

        private void DrawMenuButton(Rect menu, float sc)
        {
            var art = _art;
            var hover = menu.Contains(Event.current.mousePosition);
            var pressed = _menuPressed && hover;
            if (art != null && art.MenuNormal is { } normal)
            {
                var icon = pressed ? art.MenuPressed ?? normal : hover ? art.MenuHover ?? normal : normal;
                UiIcons.Draw(menu, icon);
                var font = art.Serif13;
                if (font != null)
                {
                    const string label = "Game Menu";
                    var w = HudArt.Width(font, label, sc);
                    // text box at button + 4, button width, middle/middle (showresourcepanel.inc)
                    var cx = menu.x + (4 + 102) * sc;
                    var top = RoundPx(menu.y + ((41 - font.CharHeight) / 2) * sc);
                    HudArt.Draw(font, RoundPx(cx - w * 0.5f), top, label, Warm, sc);
                }
                else GUI.Label(menu, "Game Menu", new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, fontSize = _text.fontSize });
                return;
            }

            // Fallback, top right: the flat box.
            Box(menu);
            GUI.Label(menu, "Game Menu", new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, fontSize = _text.fontSize });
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
