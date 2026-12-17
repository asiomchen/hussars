#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Hussars.Formats;
using Hussars.Importer;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// The original's icon atlases (<c>data/hud/textures/ui/icons.bmp</c>, <c>iconsunits.bmp</c>), mapped by <c>data/hud/hud.mat</c>: every icon is a
    /// material named <c>icons.bld.cen</c>, <c>icons.unit.peaeng</c>, <c>icons.upg.%nat%aca.1</c>, <c>icons.res.1</c> ... with a pixel rectangle (46x46)
    /// in one of the two atlases, measured from the top left. Buildings are looked up by their sid without the nation prefix, units by their sid,
    /// upgrades by the id with <c>%nat%</c> or <c>%com%</c> in place of the prefix.
    /// </summary>
    public sealed class UiIcons
    {
        public readonly struct Icon
        {
            public Icon(Texture2D texture, Rect uv, int width = 46, int height = 46) { Texture = texture; Uv = uv; Width = width; Height = height; }
            public int Width { get; }
            public int Height { get; }
            public Texture2D Texture { get; }
            /// <summary>Texture coordinates for <see cref="GUI.DrawTextureWithTexCoords"/> (origin bottom left).</summary>
            public Rect Uv { get; }
        }

        private sealed class Entry { public string Atlas = ""; public int W = 2048, H = 2048, X, Y, CW, CH; }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly Dictionary<string, Texture2D?> _textures = new Dictionary<string, Texture2D?>();
        private string _uiDir = "";

        public static UiIcons Load(GameInstall install)
        {
            var result = new UiIcons { _uiDir = Path.Combine(install.DataDir, "hud", "textures", "ui") };
            Entry? e = null;
            string? name = null;
            foreach (var raw in File.ReadLines(Path.Combine(install.DataDir, "hud", "hud.mat")))
            {
                var line = raw.Trim();
                if (line.StartsWith("//", System.StringComparison.Ordinal)) continue;
                if (line.StartsWith("section.begin", System.StringComparison.Ordinal)) { e = new Entry(); name = null; continue; }
                var eq = line.IndexOf('=');
                if (eq < 0 || e == null) continue;
                var key = line.Substring(0, eq).Trim();
                var value = line.Substring(eq + 1).Trim();
                int Int() => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
                switch (key)
                {
                    case "Material.Name": name = value; break;
                    case "Material.LibTextureName": e.Atlas = value; break;
                    case "Material.TextureCoord.ImageW": e.W = Int(); break;
                    case "Material.TextureCoord.ImageH": e.H = Int(); break;
                    case "Material.TextureCoord.CoordX": e.X = Int(); break;
                    case "Material.TextureCoord.CoordY": e.Y = Int(); break;
                    case "Material.TextureCoord.CoordW": e.CW = Int(); break;
                    case "Material.TextureCoord.CoordH":
                        e.CH = Int();
                        if (name != null && e.Atlas.Length > 0 && e.CW > 0) result._entries[name] = e;
                        break;
                }
            }
            return result;
        }

        private Texture2D? TextureOf(string atlas)
        {
            if (_textures.TryGetValue(atlas, out var t)) return t;
            var path = Path.Combine(_uiDir, atlas + ".bmp");
            t = File.Exists(path) ? Make(ImageReader.Read(path)) : null;
            _textures[atlas] = t;
            return t;
        }

        public bool TryGet(string name, out Icon icon)
        {
            icon = default;
            if (!_entries.TryGetValue(name, out var e)) return false;
            var tex = TextureOf(e.Atlas);
            if (tex == null) return false;
            // the atlas file may be smaller than the size the entry names (tex03 is 2048 x 512): the rectangle is in pixels of the file
            float iw = tex.width, ih = tex.height;
            icon = new Icon(tex, new Rect(e.X / iw, 1 - (e.Y + e.CH) / ih, e.CW / iw, e.CH / ih), e.CW, e.CH);
            return true;
        }

        private static Texture2D Make(RgbaImage image)
        {
            var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var flipped = new byte[image.Pixels.Length];
            var row = image.Width * 4;
            for (var y = 0; y < image.Height; y++)
            {
                System.Buffer.BlockCopy(image.Pixels, (image.Height - 1 - y) * row, flipped, y * row, row);
                if (!image.HasAlpha) for (var x = 3; x < row; x += 4) flipped[y * row + x] = 255;   // tex03 and icons carry real alpha; iconsunits is 24 bit
            }
            tex.LoadRawTextureData(flipped);
            tex.Apply();
            return tex;
        }


        /// <summary>A building's icon: engcen and eurmil both drop their three-letter prefix; eurtow and the like keep it.</summary>
        public bool Building(string sid, out Icon icon) =>
            TryGet("icons.bld." + sid, out icon) || (sid.Length > 3 && TryGet("icons.bld." + sid.Substring(3), out icon));

        public bool Unit(string sid, out Icon icon) => TryGet("icons.unit." + sid, out icon);

        public bool Upgrade(string id, out Icon icon)
        {
            if (id.Length <= 3) return TryGet("icons.upg." + id, out icon);
            var tail = id.Substring(3);
            var num = tail.Substring(0, tail.Length - 1) + "%num%";
            var last4 = id.Substring(id.Length - 4);
            // _misc_GetUpgradeIconNameBySID: %num% variants first, then the plain names
            return TryGet("icons.upg." + id + "%num%", out icon)
                || TryGet("icons.upg.%nat%" + num, out icon)
                || TryGet("icons.upg.%com%" + num, out icon)
                || TryGet("icons.upg.%member%" + last4 + "%num%", out icon)
                || TryGet("icons.upg." + id, out icon)
                || TryGet("icons.upg.%nat%" + tail, out icon)
                || TryGet("icons.upg.%com%" + tail, out icon)
                || TryGet("icons.upg.%member%" + last4, out icon);
        }

        public bool Resource(int type, out Icon icon) => TryGet("icons.res." + type, out icon);

        public static void Draw(Rect r, Icon icon, bool enabled = true) => Draw(r, icon, enabled ? 1f : 0.4f);

        public static void Draw(Rect r, Icon icon, float alpha)
        {
            var old = GUI.color;
            GUI.color = new Color(1, 1, 1, alpha);
            GUI.DrawTextureWithTexCoords(r, icon.Texture, icon.Uv);
            GUI.color = old;
        }
    }
}
