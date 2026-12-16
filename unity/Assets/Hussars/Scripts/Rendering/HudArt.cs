#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Hussars.Game;
using Hussars.Importer;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Original HUD art for <see cref="Hud"/>: the resource bar, houses icon and Game Menu button from the install's UI atlases
    /// (<c>hud.mat</c>), and the original 8-bit bitmap fonts (<c>data/hud/textures/font/1251</c>, glyph rectangles and advances
    /// from <c>data/hud/ref/1251/reffont*.lib</c>). Every piece is optional; a missing file leaves it null so <see cref="Hud"/> keeps
    /// its flat-colour fallback.
    /// </summary>
    internal sealed class HudArt
    {
        internal struct Glyph
        {
            public bool Present;
            public int Width, OffsX, OffsY, PixelW, PixelH;
            public float X, Y, Z, W;
            public Rect Uv;
        }

        internal sealed class BitmapFont
        {
            public Texture2D Texture = null!;
            public int CharHeight = 18;
            public readonly Glyph[] Glyphs = new Glyph[256];
        }

        public UiIcons.Icon? Bar;
        public UiIcons.Icon? NoFarm;
        public UiIcons.Icon? MenuNormal, MenuHover, MenuPressed;
        public BitmapFont? Serif13, Sans12;

        public static HudArt? Load(GameInstall install)
        {
            try
            {
                var art = new HudArt();
                try
                {
                    var icons = UiIcons.Load(install);
                    if (icons.TryGet("resourcepanel.background", out var bar)) art.Bar = bar;
                    if (icons.TryGet("icons.nofarm", out var farm)) art.NoFarm = farm;
                    if (icons.TryGet("btn.menu.normal", out var normal)) art.MenuNormal = normal;
                    art.MenuHover = icons.TryGet("btn.menu.hover", out var hover) ? hover : art.MenuNormal;
                    art.MenuPressed = icons.TryGet("btn.menu.pressed", out var pressed) ? pressed : art.MenuNormal;
                }
                catch (Exception e) { Debug.LogWarning("[Hussars] HUD atlas not loaded: " + e.Message); }
                // shortcut: the install's font.lib selects font1251.lib for the English build; other codepage folders are not selected at runtime.
                var refDir = Path.Combine(install.DataDir, "hud", "ref", "1251");
                var fontDir = Path.Combine(install.DataDir, "hud", "textures", "font", "1251");
                art.Serif13 = LoadFont(Path.Combine(refDir, "reffontserif.lib"), Path.Combine(fontDir, "font.serif.13.bmp"), "serif13");
                art.Sans12 = LoadFont(Path.Combine(refDir, "reffontsans.lib"), Path.Combine(fontDir, "font.sans.12.bmp"), "sans12");
                return art;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Hussars] HUD art not loaded: " + e.Message);
                return null;
            }
        }

        private static BitmapFont? LoadFont(string libPath, string atlasPath, string section)
        {
            try
            {
                if (!File.Exists(libPath) || !File.Exists(atlasPath)) return null;
                var font = new BitmapFont();
                var inSection = false;
                var cur = -1;
                foreach (var raw in File.ReadLines(libPath))
                {
                    var line = raw.Trim();
                    if (!inSection)
                    {
                        if (line.StartsWith(section + " : section.begin", StringComparison.Ordinal)) inSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, "^[A-Za-z0-9]+ : section\\.begin")) break;
                    if (line.StartsWith("CharHeight =", StringComparison.Ordinal))
                    {
                        if (float.TryParse(line.Substring("CharHeight =".Length).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ch)) font.CharHeight = (int)ch;
                        continue;
                    }
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        var close = line.IndexOf(']');
                        cur = close > 1 && int.TryParse(line.Substring(1, close - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < 256 ? index : -1;
                        if (cur >= 0) font.Glyphs[cur] = new Glyph { Present = true };
                        continue;
                    }
                    if (cur < 0) continue;
                    var eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    var key = line.Substring(0, eq).Trim();
                    if (!float.TryParse(line.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) continue;
                    ref var g = ref font.Glyphs[cur];
                    switch (key)
                    {
                        case "Width": g.Width = (int)value; break;
                        case "OffsX": g.OffsX = (int)value; break;
                        case "OffsY": g.OffsY = (int)value; break;
                        case "PixelW": g.PixelW = (int)value; break;
                        case "PixelH": g.PixelH = (int)value; break;
                        case "X": g.X = value; break;
                        case "Y": g.Y = value; break;
                        case "Z": g.Z = value; break;
                        case "W": g.W = value; break;
                    }
                }
                if (!inSection) return null;
                for (var i = 0; i < font.Glyphs.Length; i++)
                {
                    ref var g = ref font.Glyphs[i];
                    if (!g.Present || g.PixelW <= 0 || g.PixelH <= 0) continue;
                    // Rect stores U0, Vtop, U1, Vbottom; Unity textures are sampled with V up.
                    g.Uv = new Rect(g.X, g.W, g.Z - g.X, g.Y - g.W);
                }
                var texture = LoadGrayBitmap(atlasPath);
                if (texture == null) return null;
                font.Texture = texture;
                return font;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Hussars] HUD font not loaded (" + section + "): " + e.Message);
                return null;
            }
        }

        /// <summary>8-bit grayscale BMP (256-colour ramp; the glyph intensity is the alpha) as a white RGBA32 texture.</summary>
        private static Texture2D? LoadGrayBitmap(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 54 || bytes[0] != 'B' || bytes[1] != 'M') return null;
            var offset = BitConverter.ToInt32(bytes, 10);
            var width = BitConverter.ToInt32(bytes, 18);
            var rawHeight = BitConverter.ToInt32(bytes, 22);
            int bpp = BitConverter.ToUInt16(bytes, 28), compression = BitConverter.ToInt32(bytes, 30);
            if (bpp != 8 || compression != 0 || width <= 0 || rawHeight == 0) return null;
            var height = Math.Abs(rawHeight);
            var stride = (width + 3) & ~3;
            if (offset < 0 || (long)offset + (long)stride * height > bytes.Length) return null;
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                // positive BMP height stores the bottom row first, which is also Unity's texture row 0
                var srcRow = rawHeight > 0 ? y : height - 1 - y;
                var src = offset + srcRow * stride;
                for (var x = 0; x < width; x++)
                {
                    var idx = bytes[src + x];
                    var o = (y * width + x) * 4;
                    var pal = 54 + idx * 4;
                    pixels[o] = 255;
                    pixels[o + 1] = 255;
                    pixels[o + 2] = 255;
                    pixels[o + 3] = pal + 2 < bytes.Length ? bytes[pal + 2] : idx;
                }
            }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            tex.LoadRawTextureData(pixels);
            tex.Apply();
            return tex;
        }

        /// <summary>Glyph table index: ASCII as is, the shipped atlas is cp1251 for the rest.</summary>
        private static int GlyphIndex(char c)
        {
            if (c < 256) return c;
            if (c == 'Ё') return 0xA8;
            if (c == 'ё') return 0xB8;
            if (c >= 'А' && c <= 'я') return c - 'А' + 0xC0;
            if (c == '•') return 149;
            return '?';
        }

        public static float Width(BitmapFont font, string text, float scale)
        {
            float w = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var g = font.Glyphs[GlyphIndex(text[i])];
                if (g.Present) w += g.Width * scale;
            }
            return w;
        }

        /// <summary>Draws one line with the glyph cell top at <paramref name="top"/> (pen left edge) and a black shadow offset (1,1).</summary>
        public static void Draw(BitmapFont font, float x, float top, string text, Color color, float scale, bool shadow = true)
        {
            var offset = Mathf.Max(1f, Mathf.Round(scale));
            if (shadow) DrawPass(font, x + offset, top + offset, text, new Color(0, 0, 0, color.a), scale);
            DrawPass(font, x, top, text, color, scale);
        }

        private static void DrawPass(BitmapFont font, float x, float top, string text, Color color, float scale)
        {
            var saved = GUI.color;
            GUI.color = color;
            var pen = x;
            for (var i = 0; i < text.Length; i++)
            {
                var g = font.Glyphs[GlyphIndex(text[i])];
                if (!g.Present) continue;
                if (g.PixelW > 0 && g.PixelH > 0 && text[i] != ' ')
                {
                    var dst = new Rect(Mathf.Round(pen - g.OffsX * scale), Mathf.Round(top + g.OffsY * scale), Mathf.Round(g.PixelW * scale), Mathf.Round(g.PixelH * scale));
                    GUI.DrawTextureWithTexCoords(dst, font.Texture, g.Uv);
                }
                pen += g.Width * scale;
            }
            GUI.color = saved;
        }
    }
}
