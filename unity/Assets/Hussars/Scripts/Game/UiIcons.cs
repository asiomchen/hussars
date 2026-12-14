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
            public Icon(Texture2D texture, Rect uv) { Texture = texture; Uv = uv; }
            public Texture2D Texture { get; }
            /// <summary>Texture coordinates for <see cref="GUI.DrawTextureWithTexCoords"/> (origin bottom left).</summary>
            public Rect Uv { get; }
        }

        private readonly Dictionary<string, Icon> _icons = new Dictionary<string, Icon>();

        public static UiIcons Load(GameInstall install)
        {
            var result = new UiIcons();
            var hud = Path.Combine(install.DataDir, "hud");
            var textures = new Dictionary<string, Texture2D>();
            var text = File.ReadAllText(Path.Combine(hud, "hud.mat"));
            foreach (Match m in Regex.Matches(text, @"Material\.Name = (icons\.[^\r\n]+)\r?\n\s*Material\.LibTextureName = (\w+)\r?\n\s*Material\.TextureCoord\.ImageW = (\d+)\r?\n\s*Material\.TextureCoord\.ImageH = (\d+)\r?\n\s*Material\.TextureCoord\.CoordX = (\d+)\r?\n\s*Material\.TextureCoord\.CoordY = (\d+)\r?\n\s*Material\.TextureCoord\.CoordW = (\d+)\r?\n\s*Material\.TextureCoord\.CoordH = (\d+)"))
            {
                var atlas = m.Groups[2].Value;
                if (!textures.TryGetValue(atlas, out var tex))
                {
                    var path = Path.Combine(hud, "textures", "ui", atlas + ".bmp");
                    if (!File.Exists(path)) continue;
                    tex = Make(ImageReader.Read(path));
                    textures[atlas] = tex;
                }
                int I(int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
                float iw = I(3), ih = I(4);
                var (x, y, w, h) = (I(5), I(6), I(7), I(8));
                result._icons[m.Groups[1].Value] = new Icon(tex, new Rect(x / iw, 1 - (y + h) / ih, w / iw, h / ih));
            }
            return result;
        }

        private static Texture2D Make(RgbaImage image)
        {
            var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var flipped = new byte[image.Pixels.Length];
            var row = image.Width * 4;
            for (var y = 0; y < image.Height; y++)
            {
                System.Buffer.BlockCopy(image.Pixels, (image.Height - 1 - y) * row, flipped, y * row, row);
                for (var x = 3; x < row; x += 4) flipped[y * row + x] = 255;
            }
            tex.LoadRawTextureData(flipped);
            tex.Apply();
            return tex;
        }

        public bool TryGet(string name, out Icon icon) => _icons.TryGetValue(name, out icon);

        /// <summary>A building's icon: engcen and eurmil both drop their three-letter prefix; eurtow and the like keep it.</summary>
        public bool Building(string sid, out Icon icon) =>
            TryGet("icons.bld." + sid, out icon) || (sid.Length > 3 && TryGet("icons.bld." + sid.Substring(3), out icon));

        public bool Unit(string sid, out Icon icon) => TryGet("icons.unit." + sid, out icon);

        public bool Upgrade(string id, out Icon icon) =>
            id.Length > 3 && (TryGet("icons.upg.%nat%" + id.Substring(3), out icon) || TryGet("icons.upg.%com%" + id.Substring(3), out icon)) || TryGet("icons.upg." + id, out icon);

        public bool Resource(int type, out Icon icon) => TryGet("icons.res." + type, out icon);

        public static void Draw(Rect r, Icon icon, bool enabled = true)
        {
            var old = GUI.color;
            GUI.color = enabled ? Color.white : new Color(0.45f, 0.45f, 0.45f, 1);
            GUI.DrawTextureWithTexCoords(r, icon.Texture, icon.Uv);
            GUI.color = old;
        }
    }
}
