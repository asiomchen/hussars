using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;

namespace Hussars.Sim.MapGen
{
    /// <summary>The lobby settings the random map generator reads (<c>gMap.settings.gen</c>). Values past the last option mean random.</summary>
    public sealed class MapGenSettings
    {
        public int Seed { get; set; } = 1;
        /// <summary>0 Land, 1 Mediterranean, 2 Peninsulas, 3 Islands, 4 Continents, 5 Continent, 6 Coastal, 7 Lakes, 8 Rivers; 9+ random.</summary>
        public int TerrainType { get; set; } = 9;
        /// <summary>0 normal (320), 1 large (480), 2 huge (640), 3 tiny (256).</summary>
        public int MapSize { get; set; }
        public int Players { get; set; } = 2;
        /// <summary>0..4; 5+ random.</summary>
        public int Relief { get; set; } = 5;
        /// <summary>Mine density 0..2; 3+ random.</summary>
        public int Mines { get; set; } = 3;
        public bool Winter { get; set; }
        /// <summary>The desert season (gen.season = 3): desert_* pattern groups, lakes, half the forests, then <c>_misc_SetDesert</c>.</summary>
        public bool Desert { get; set; }
        /// <summary>Peasant unit type per player (index = player). Null or a missing entry places no peasants for that player.</summary>
        public IReadOnlyList<string?>? PeasantTypes { get; set; }
        /// <summary>Lobby Allies: same-team players start at adjacent points when true.</summary>
        public bool AlliesNearby { get; set; }
        /// <summary>Resolved friendly team id per player (index = player), for <see cref="AlliesNearby"/>.</summary>
        public IReadOnlyList<int>? Teams { get; set; }

        public static int MapWidth(int mapSize) => mapSize switch { 1 => 480, 2 => 640, 3 => 256, _ => 320 };
    }

    public sealed class GeneratedMap
    {
        internal GeneratedMap(MapTerrain terrain, List<MapObject> objects, List<(float X, float Z)> starts,
            string mask, int terrainType, int relief, int mines, int patterns)
        {
            Terrain = terrain; Objects = objects; Starts = starts; Mask = mask; TerrainType = terrainType; Relief = relief; Mines = mines;
            PatternCount = patterns;
        }

        public MapTerrain Terrain { get; }
        /// <summary>Tiles under the game's water fields (2x2-tile blocks), index z * Width + x from the map's lower-left corner. Water draws only here.</summary>
        public bool[] WaterTiles { get; internal set; } = Array.Empty<bool>();
        /// <summary>Half-tile collision (water, steep slopes), index cz * 2w + cx with cx = floor((x + w/2) * 2); non-zero blocks. See <see cref="Hussars.Sim.PathGrid.FromCollision"/>.</summary>
        public byte[] Collision { get; internal set; } = Array.Empty<byte>();
        public IReadOnlyList<MapObject> Objects { get; }
        /// <summary>Start point per player, world coordinates.</summary>
        public IReadOnlyList<(float X, float Z)> Starts { get; }
        public string Mask { get; }
        public int TerrainType { get; }
        public int Relief { get; }
        public int Mines { get; }
        public int PatternCount { get; }
        /// <summary>One line per generation step (pattern group: placed/needed, modifiers), for tuning against the original.</summary>
        public List<string> Log { get; } = new List<string>();
    }

    /// <summary>
    /// Port of the game's random map scripts: <c>DoGenerate</c>, <c>GenerateMap</c>, <c>TextureMap</c> and
    /// <c>LoadTextureTerrainFromBitmap</c> in <c>data/scripts/common.inc</c>, with the pattern helpers of <c>lib/misc.script</c>.
    /// Engine built-ins the scripts call (pattern standing, collision drawing, RNG) are reimplemented; see docs/formats/mapgen.md.
    /// </summary>
    public sealed class MapGenerator
    {
        private const double WaterHeight = -1.1;     // GenerateMap cWaterHeight
        private const double TexWaterHeight = -0.25; // TextureMap cWaterHeight
        private const double WaterShoreHeight = -0.1;
        private const byte TagTerrain = 1, TagWater = 2;

        private readonly GeneratorData _data;
        private readonly MapGenSettings _s;
        private readonly SimRandom _rng;
        // The script's builtin `random` uses global Delphi RandSeed, seeded at runtime by Randomize (QPC) and not
        // recoverable from randkey1. Mapgen is deterministic by pinning it from settings.Seed instead.
        private readonly DelphiRandom _delphiRng;
        private readonly int _w, _h, _hw, _hh;
        private readonly double[] _height;   // corners, (z + hh) * (w + 1) + (x + hw)
        private readonly byte[] _tile;       // corner tile IDs, same index
        private readonly bool[] _mask;       // gPatternMask, per tile, y * w + x
        private readonly byte[] _collision;  // half tiles, (2w) x (2h)
        private readonly double[] _maskB, _maskR;
        private readonly bool[] _water;
        private readonly bool[] _waterTiles;      // gMapMask.water, from the first read (start points are not water)
        private readonly List<MapObject> _objects = new List<MapObject>();
        private readonly Dictionary<string, List<(string Pattern, double Freq)>> _groups = new Dictionary<string, List<(string, double)>>();
        private readonly Dictionary<string, double> _freqSum = new Dictionary<string, double>();
        private readonly (double X, double Y)[] _startPos = new (double, double)[8];
        private readonly (double X, double Z)[] _playerStart;
        private int _patterns;
        private readonly List<string> _log = new List<string>();

        private MapGenerator(GeneratorData data, MapGenSettings settings)
        {
            if (settings.Players < 1 || settings.Players > 8) throw new ArgumentOutOfRangeException(nameof(settings), "1 to 8 players");
            _data = data;
            _s = settings;
            _rng = new SimRandom();
            _rng.SetRandomExtKey64(0, settings.Seed); // randkey0 = 0, randkey1 = seed
            _delphiRng = new DelphiRandom(unchecked((uint)settings.Seed));
            _w = _h = MapGenSettings.MapWidth(settings.MapSize);
            _hw = _w / 2; _hh = _h / 2;
            _height = new double[(_w + 1) * (_h + 1)];
            _tile = new byte[_height.Length];
            _mask = new bool[_w * _h];
            _collision = new byte[4 * _w * _h];
            _maskB = new double[_w * _h];
            _maskR = new double[_w * _h];
            _water = new bool[_w * _h];
            _waterTiles = new bool[_w * _h];
            _playerStart = new (double, double)[settings.Players];
            foreach (var g in data.Groups)
                if (!_groups.ContainsKey(g.Name)) // _misc_SelectPatternListParser takes the first group of a name
                {
                    _groups[g.Name] = g.Patterns.ToList();
                    _freqSum[g.Name] = g.Patterns.Sum(p => p.Freq);
                }
        }

        public static GeneratedMap Generate(GeneratorData data, MapGenSettings settings) => new MapGenerator(data, settings).Run();

        // ---- DoGenerate -------------------------------------------------------------------------------------------

        private GeneratedMap Run()
        {
            const int forestsType = 0; // DoGenerate draws floor(RandomExt*3) and then forces 0
            _rng.Next();
            SetupTiledPatterns(_s.Desert ? "desert_tiles" : "tiles");
            _rng.Reset();

            var terrainType = _s.TerrainType;
            if (terrainType > _data.TerrainTypes.Count - 1) terrainType = (int)Math.Floor(_rng.Next() * _data.TerrainTypes.Count);
            var maskPath = GenerateTerrain(terrainType);

            for (var y = 0; y < _h; y++)
                for (var x = 0; x < _w; x++)
                    if (!_mask[y * _w + x] && H(x - _hw, y - _hh) < WaterShoreHeight) _mask[y * _w + x] = true;

            var mines = _s.Mines > 2 ? (int)Math.Floor(_rng.Next() * 3) : _s.Mines;
            if (_s.Desert) SetDesert();
            var spCount = _found;
            FillMaskBorder(3);
            RandomStartingPoints(spCount, mines);
            _rng.Reset();

            var relief = _s.Relief > 4 ? (int)Math.Floor(_rng.Next() * 5) : _s.Relief;
            var (plt, mnt, hil) = relief switch
            {
                0 => (0.000010, 0.000020, 0.000075),
                1 => (0.000020, 0.000002, 0.000125),
                2 => (0.000075, 0.000075, 0.000030),
                3 => (0.000055, 0.000120, 0.000050),
                _ => (0.000090, 0.000035, 0.000035),
            };
            double frsBig = 0.0009, frsMid = 0.0009, frsSmall = 0.00054, stn1 = 0.00016, stn2 = 0.00012;
            var (probSmall, probMid, probLarge, probHuge) = FreePatternMaskModifier();
            _log.Add($"occupied after terrain and start points: {_mask.Count(m => m) * 100.0 / _mask.Length:0.0}%, water/shore {Enumerable.Range(0, _w * _h).Count(i => H(i % _w - _hw, i / _w - _hh) < WaterShoreHeight) * 100.0 / _mask.Length:0.0}%, collision {_collision.Count(c => c != 0) * 100.0 / _collision.Length:0.0}%");
            _log.Add($"free mask modifier: small {probSmall:0.###} mid {probMid:0.###} large {probLarge:0.###} huge {probHuge:0.###}");
            if (_w != 640 || _h != 640)
            {
                var modifier = 640.0 / ((_w + _h) / 2.0);
                probSmall *= modifier; probMid *= modifier; probLarge *= modifier; probHuge *= modifier;
            }
            const double plain = 0.0001 / 2;
            var plnSmall = plain * 6 * probSmall;
            var plnMid = plain * 2 * probMid;
            var plnLarge = plain * probLarge;
            var plnHuge = plain * probHuge;
            double swampBig = plain * probLarge, swampMedium = plain * 2 * probMid, swampSmall = plain * 6 * probSmall;
            mnt *= probLarge; plt *= probLarge; hil *= probLarge;

            if (_s.Desert)
            {
                SetupPatternsByType("desert_mountains", mnt);
                SetupPatternsByType("desert_plateau_big", plt / 3);
                SetupPatternsByType("desert_plain_big", plnHuge);
                SetupPatternsByType("desert_plateau", plt / 3);
                SetupPatternsByType("desert_plateau_small", plt / 3);
            }
            else
            {
                SetupPatternsByType("mountains", mnt);
                SetupPatternsByType("plateau_big", plt / 3);
                SetupPatternsByType("plain_huge", plnHuge);
                SetupPatternsByType("ravine_big", plt / 1.5);
                SetupPatternsByType("plateau", plt / 3);
                SetupPatternsByType("plateau_small", plt / 3);
                SetupPatternsByType("hills_dark", hil / 2);
                SetupPatternsByType("hills_light", hil / 2);
            }
            for (var i = 0; i < spCount; i++) SetupMines(_startPos[i].X, _startPos[i].Y, 1, 0, mines, spCount);
            _rng.Reset();

            frsBig *= probSmall; frsMid *= probMid; frsSmall *= probLarge; stn1 *= probSmall; stn2 *= probSmall;
            if (_s.Desert) { frsBig /= 2; frsMid /= 2; frsSmall /= 2; }
            if (_s.Desert)
            {
                SetupPatternsByType("desert_forests_big", frsBig / 4);
                SetupPatternsByType("desert_forests_medium", frsBig / 4);
                SetupPatternsByType("desert_stones", stn1);
                SetupPatternsByType("desert_lake", plain * 35);
                SetupPatternsByType("desert_plain_big", plnLarge);
                SetupPatternsByType("desert_plain_medium", plnMid);
                SetupPatternsByType("desert_forests_big", frsMid / 6);
                SetupPatternsByType("desert_forests_medium", frsMid / 6);
                SetupPatternsByType("desert_forests_unique", frsMid / 6);
                SetupPatternsByType("desert_stones", stn2);
                SetupPatternsByType("desert_plain_big", plnLarge);
                SetupPatternsByType("desert_plain_medium", plnMid);
                SetupPatternsByType("desert_forests_small", frsSmall / 2);
                SetupPatternsByType("desert_plain_small", plnSmall);
                SetupPatternsByType("desert_forests_big", frsBig / 8);
                SetupPatternsByType("desert_forests_medium", frsBig / 8);
            }
            else
            {
                if (forestsType == 0)
                {
                    SetupPatternsByType("forests_pinefir_big", frsBig / 8);
                    SetupPatternsByType("forests_spruce_big", frsBig / 8);
                    SetupPatternsByType("forests_pine_big", frsBig / 8);
                    SetupPatternsByType("forests_pine_big_2", frsBig / 8);
                    SetupPatternsByType("stones", stn1);
                    SetupPatternsByType("plain_big", plnLarge);
                    SetupPatternsByType("plain_medium", plnMid);
                    SetupPatternsByType("forests_spruce_medium", frsMid / 6);
                    SetupPatternsByType("forests_pinefir_medium", frsMid / 6);
                    SetupPatternsByType("forests_pine_medium", frsMid / 6);
                    SetupPatternsByType("stones", stn2);
                    SetupPatternsByType("plain_big", plnLarge);
                    SetupPatternsByType("plain_medium", plnMid);
                    SetupPatternsByType("forests_pinefir_small", frsSmall / 4);
                    SetupPatternsByType("forests_pine_small", frsSmall / 4);
                }
                SetupPatternsByType("swamp_big", swampBig);
                SetupPatternsByType("swamp_medium", swampMedium);
                SetupPatternsByType("swamp_small", swampSmall);
                // lake_big and lake_small have frequency 0 outside the desert
                SetupPatternsByType("plain_small", plnSmall);
            }
            _rng.Reset();

            for (var i = 0; i < _s.Players; i++)
                if (_s.PeasantTypes != null && i < _s.PeasantTypes.Count && _s.PeasantTypes[i] is string peasant)
                    CreateStartPointPeasants(i, peasant);
            _rng.Reset();

            if (_s.Winter) _objects.RemoveAll(o => o.Type.IndexOf("leaftree", StringComparison.OrdinalIgnoreCase) >= 0);
            return Finish(maskPath, terrainType, relief, mines);
        }

        private int _found; // start points read from the mask

        private GeneratedMap Finish(string maskPath, int terrainType, int relief, int mines)
        {
            var heights = new float[(_w + 1) * (_h + 1)];
            for (var z = 0; z <= _h; z++)
                for (var x = 0; x <= _w; x++)
                    heights[x * (_h + 1) + _h - z] = (float)_height[z * (_w + 1) + x];
            var cells = new byte[37 * _w * _h];
            var one = BitConverter.GetBytes(1f);
            for (var x = 0; x < _w; x++)
                for (var z = 0; z < _h; z++)
                {
                    var o = (x * _h + z) * 37;
                    cells[o] = _tile[z * (_w + 1) + x];
                    cells[o + 1] = _tile[(z + 1) * (_w + 1) + x];
                    cells[o + 2] = _tile[z * (_w + 1) + x + 1];
                    cells[o + 3] = _tile[(z + 1) * (_w + 1) + x + 1];
                    for (var k = 0; k < 4; k++) Buffer.BlockCopy(one, 0, cells, o + 8 + 4 * k, 4);
                }
            var terrain = new MapTerrain(_w, _h, heights, cells);
            var objects = new List<MapObject>(_objects.Count);
            foreach (var o in _objects)
            {
                if (Math.Abs(o.X) >= _hw || Math.Abs(o.Z) >= _hh) continue; // _misc_RemoveEnvObjectsOutsideOfMap
                var placed = new MapObject(o.Category, o.Type, o.Owner, o.X, terrain.HeightAt(o.X, o.Z), o.Z)
                {
                    ScaleX = o.ScaleX, ScaleY = o.ScaleY, ScaleZ = o.ScaleZ, RotationY = o.RotationY, RotationW = o.RotationW,
                };
                objects.Add(placed);
            }
            var starts = _playerStart.Select(p => ((float)p.X, (float)p.Z)).ToList();
            var map = new GeneratedMap(terrain, objects, starts, maskPath, terrainType, relief, mines, _patterns);
            map.WaterTiles = _waterTiles;
            map.Collision = _collision;
            map.Log.AddRange(_log);
            return map;
        }

        // ---- GenerateMap (random map branch) ----------------------------------------------------------------------

        private string GenerateTerrain(int terrainType)
        {
            var files = _data.MaskFiles(terrainType);
            if (files.Count == 0) throw new FileNotFoundException($"no terrain masks for type {terrainType} ({_data.TerrainTypes[terrainType]})");
            // the first "Npl*" set with N >= players
            List<string> candidates = new List<string>();
            for (var n = _s.Players; n < 12 && candidates.Count == 0; n++)
                candidates = files.Where(f => Path.GetFileName(f).StartsWith(n + "pl", StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0) throw new FileNotFoundException($"no terrain mask for {_s.Players} players in {_data.TerrainTypes[terrainType]}");
            var pick = (int)Math.Floor(_rng.Next() * candidates.Count);
            _rng.Reset(); // SetRandomExtKey64(randkey0, randkey1) = (0, seed)
            // Two shipped 8pl masks mark only 7 start points; the original would leave a player without one. Take the next mask instead.
            string path;
            RgbaImage bitmap;
            for (var k = 0; ; k++)
            {
                if (k == candidates.Count) throw new InvalidDataException($"no mask in {_data.TerrainTypes[terrainType]} has {_s.Players} start points");
                path = candidates[(pick + k) % candidates.Count];
                bitmap = ImageReader.Read(path);
                var white = 0;
                for (var i = 0; i < bitmap.Pixels.Length; i += 4)
                    if (bitmap.Pixels[i] == 255 && bitmap.Pixels[i + 1] == 255 && bitmap.Pixels[i + 2] == 255) white++;
                if (white >= _s.Players) break;
            }

            Array.Clear(_mask, 0, _mask.Length);
            var raw = new List<(int X, int Y)>();
            void Pixel(int x, int y, int bx, int by)
            {
                double fr = bitmap.R(bx, by) / 255.0, fg = bitmap.G(bx, by) / 255.0, fb = bitmap.B(bx, by) / 255.0;
                if (fr == 1 && fg == 1 && fb == 1) // a start point
                {
                    if (raw.Count < 8 && !raw.Contains((bx, by))) raw.Add((bx, by));
                    fr = fg = fb = 0;
                }
                // R (relief) and G (forest) are 0 in every shipped random mask; plateau/hill/ravine heights come from patterns
                _maskR[y * _w + x] = fr;
                _maskB[y * _w + x] = fb;
                _water[y * _w + x] = fb == 1;
                int ir = (int)Math.Floor(fr * 255), ig = (int)Math.Floor(fg * 255), ib = (int)Math.Floor(fb * 255);
                _mask[y * _w + x] = !(ir == 0 && ig == 0 && ib == 0 || ir == 255 && ig == 255 && ib == 255);
            }
            if (bitmap.Width > _w)
                for (var by = 0; by < bitmap.Height; by++)
                    for (var bx = 0; bx < bitmap.Width; bx++)
                        Pixel((int)Math.Floor((double)bx / bitmap.Width * _w), (int)Math.Floor((double)by / bitmap.Height * _h), bx, by);
            else
                for (var y = 0; y < _h; y++)
                    for (var x = 0; x < _w; x++)
                        Pixel(x, y, (int)Math.Floor((double)x / _w * bitmap.Width), (int)Math.Floor((double)y / _h * bitmap.Height));
            _found = raw.Count;
            for (var i = 0; i < raw.Count; i++)
                _startPos[i] = (-_hw + (double)raw[i].X / bitmap.Width * _w, -_hh + (double)raw[i].Y / bitmap.Height * _h);

            // trgbitmap = srcbitmap: r and b again, now with start points as white (r = b = 1)
            for (var y = 0; y < _h; y++)
                for (var x = 0; x < _w; x++)
                {
                    int bx = (int)Math.Floor((double)x / _w * bitmap.Width), by = (int)Math.Floor((double)y / _h * bitmap.Height);
                    _maskR[y * _w + x] = bitmap.R(bx, by) / 255.0;
                    _maskB[y * _w + x] = bitmap.B(bx, by) / 255.0;
                }

            // cLoadHeightDataFromTexture
            for (var y = 0; y <= _h; y++)
                for (var x = 0; x <= _w; x++)
                {
                    var i = Math.Min(y, _h - 1) * _w + Math.Min(x, _w - 1);
                    double fr = _maskR[i], fb = _maskB[i];
                    if (fr == 1 && fb == 1) continue; // starting point
                    SetH(x - _hw, y - _hh, WaterHeight * (fb * (1 + fr * 3.5)));
                }

            // cSmoothAllMapHeight
            for (var y = 0; y < _h; y++)
                for (var x = 0; x < _w; x++)
                    SmoothCustom(x - _hw, y - _hh, 1, 4, 0.5, 0.01, 100);
            for (var pass = 0; pass < 3; pass++)
                for (var y = 0; y <= _h; y++)
                    for (var x = 0; x <= _w; x++)
                        if (NearWater(Math.Min(x, _w - 1), Math.Min(y, _h - 1), 2))
                            SmoothCustom(x - _hw, y - _hh, 1, 0.35, 0.5, -100, -0.01);

            PlaceWater();
            TextureMap();
            LoadTextureTerrainFromBitmap();
            return path;
        }

        /// <summary>cPlaceWater: a 2x2-tile water field wherever its (inclusive, 3x3-pixel) block of the mask has blue that is not a start point.</summary>
        private void PlaceWater()
        {
            for (var fy = 0; fy < _h / 2; fy++)
                for (var fx = 0; fx < _w / 2; fx++)
                {
                    var wet = false;
                    for (var y = fy * 2; y <= Math.Min((fy + 1) * 2, _h - 1) && !wet; y++)
                        for (var x = fx * 2; x <= Math.Min((fx + 1) * 2, _w - 1); x++)
                            if (_maskB[y * _w + x] > 0 && (_maskR[y * _w + x] < 1 || _maskB[y * _w + x] < 1)) { wet = true; break; }
                    if (!wet) continue;
                    for (var y = fy * 2; y < fy * 2 + 2; y++)
                        for (var x = fx * 2; x < fx * 2 + 2; x++) _waterTiles[y * _w + x] = true;
                }
        }

        private bool NearWater(int x, int y, int rad)
        {
            for (var ny = Math.Max(0, y - rad); ny <= Math.Min(_w - 1, y + rad); ny++)
                for (var nx = Math.Max(0, x - rad); nx <= Math.Min(_w - 1, x + rad); nx++)
                    if (_water[ny * _w + nx]) return true;
            return false;
        }

        private void SmoothCustom(int x, int y, int times, double power, double lerp, double minH, double maxH)
        {
            if (power == 0) return;
            for (var i = 0; i < times; i++)
            {
                if (!(x > -_hw && x < _hw && y > -_hh && y < _hh)) continue;
                double lt = H(x - 1, y - 1), rt = H(x + 1, y - 1), lb = H(x - 1, y + 1), rb = H(x + 1, y + 1), h = H(x, y);
                if ((h != lt || h != rt || h != lb || h != rb) && h >= minH && h <= maxH)
                {
                    var res = h + (((lt + rt) / 2 + (lb + rb) / 2) / 2 - h) / power;
                    SetH(x, y, h + (res - h) * lerp);
                }
            }
        }

        // ---- TextureMap -------------------------------------------------------------------------------------------

        private void TextureMap()
        {
            // cUpdateCollision: water and steep slopes block half tiles
            for (var y = 0; y <= _h; y++)
                for (var x = 0; x <= _w; x++)
                {
                    var i = Math.Min(y, _h - 1) * _w + Math.Min(x, _w - 1);
                    int rx = x - _hw, ry = y - _hh;
                    var height = H(rx, ry);
                    var water = _maskB[i] > 0 && height < TexWaterHeight;
                    double lh = H(rx - 1, ry), rh = H(rx + 1, ry), th = H(rx, ry - 1), bh = H(rx, ry + 1), rbh = H(rx + 1, ry + 1);
                    if (water) DrawAround(rx, ry, -0.5, TagWater);
                    if (Math.Abs(height - lh) > 0.5 || Math.Abs(height - rh) > 0.5 || Math.Abs(height - bh) > 0.5 || Math.Abs(height - th) > 0.5)
                        DrawAround(rx, ry, -0.5, TagTerrain);
                    if (Math.Abs(bh - rh) > 0.55 || Math.Abs(height - rbh) > 0.55) DrawAround(rx, ry, 0.5, TagTerrain);
                }
            FillCollisionGaps(forward: true);
            FillCollisionGaps(forward: false);

            // cPlaceForest: the pattern mask becomes the collision; the G channel is empty in random masks, so no forest here
            Array.Clear(_mask, 0, _mask.Length);
            for (var y = 0; y <= (_h - 1) * 2; y++)
                for (var x = 0; x <= (_w - 1) * 2; x++)
                    if (_collision[y * 2 * _w + x] != 0) _mask[(y / 2) * _w + x / 2] = true;

            // cTextureTerrain: shore sand and cliff rock by slope direction
            for (var y = 0; y <= _h; y++)
                for (var x = 0; x <= _w; x++)
                {
                    int rx = x - _hw, ry = y - _hh;
                    var height = H(rx, ry);
                    double lh = H(Math.Max(-_hw, rx - 1), ry), rh = H(Math.Min(_hw, rx + 1), ry);
                    double th = H(rx, Math.Max(-_hh, ry - 1)), bh = H(rx, Math.Min(_hh, ry + 1));
                    double dirX = lh - rh, dirY = th - bh;
                    var len = Math.Sqrt(dirX * dirX + dirY * dirY);
                    if (len <= 0.01) continue;
                    dirX /= len; dirY /= len;
                    var angle = Math.Acos(Math.Max(-1, Math.Min(1, dirX))) * 180 / Math.PI;
                    if (dirY < 0) angle = -angle;
                    var i = Math.Min(y, _h - 1) * _w + Math.Min(x, _w - 1);
                    var water = _maskB[i] > 0 && height < TexWaterHeight;
                    var shore = _maskB[i] > 0 && !water && height < WaterShoreHeight;
                    string? tile = null;
                    if (water || shore)
                    {
                        angle += 180;
                        // bins of 45 degrees from R: R, RB, B, LB, L, LT, T, else RT
                        var bin = angle < -22.5 ? 7 : Math.Min(7, (int)Math.Floor((angle + 22.5) / 45));
                        tile = bin switch { 0 => "sandsea6", 1 => "sandsea6", 2 => "sandsea1", 3 => "sandsea5", 4 => "sandsea6", 5 => "sandsea6", 6 => "sandsea1", _ => "sandsea5" };
                    }
                    else if (x == _w || y == _h || CollisionAt(rx, ry) > 0)
                    {
                        if (angle >= 22.5 && angle <= 67.5) tile = "rock4";        // RB
                        else if (angle >= 120 && angle <= 170) tile = "rock7";     // LB
                        else if (angle >= -45 && angle <= 45) tile = "rock4";      // R
                        else if (angle >= 45 && angle <= 135) tile = "rock1";      // B
                        else if (angle >= -135 && angle <= -45) tile = "rock4";    // T
                        else tile = "rock3";                                       // L
                        if (Math.Abs(height) > 2.7) tile = "rock8";
                        else if (Math.Abs(height) > 2.4) tile = "rock4";
                        else if (Math.Abs(height) < 0.1) tile = null;
                    }
                    if (tile != null) SetTile(x, y, tile);
                }
            // cPlaceRoads needs mask alpha, which 24-bit random masks do not have
        }

        /// <summary>The four calls MapDrawCollision(x,z), (x+d,z+d), (x+d,z), (x,z+d) with radius 1: one half tile each.</summary>
        private void DrawAround(double x, double z, double d, byte tag)
        {
            DrawCollision(x, z, tag); DrawCollision(x + d, z + d, tag); DrawCollision(x + d, z, tag); DrawCollision(x, z + d, tag);
        }

        private void DrawCollision(double x, double z, byte tag)
        {
            int cx = (int)Math.Floor((x + _hw) * 2), cz = (int)Math.Floor((z + _hh) * 2);
            if (cx >= 0 && cz >= 0 && cx < 2 * _w && cz < 2 * _h) _collision[cz * 2 * _w + cx] = tag;
        }

        private byte CollisionAt(double x, double z)
        {
            int cx = (int)Math.Floor((x + _hw) * 2), cz = (int)Math.Floor((z + _hh) * 2);
            return cx >= 0 && cz >= 0 && cx < 2 * _w && cz < 2 * _h ? _collision[cz * 2 * _w + cx] : (byte)0;
        }

        private void FillCollisionGaps(bool forward)
        {
            int n = 2 * _w, m = 2 * _h;
            for (var yi = 0; yi < m; yi++)
                for (var xi = 0; xi < n; xi++)
                {
                    int y = forward ? yi : m - 1 - yi, x = forward ? xi : n - 1 - xi;
                    if (_collision[y * n + x] != 0) continue;
                    var count = (x > 0 && _collision[y * n + x - 1] != 0 ? 1 : 0) + (x < n - 1 && _collision[y * n + x + 1] != 0 ? 1 : 0)
                              + (y > 0 && _collision[(y - 1) * n + x] != 0 ? 1 : 0) + (y < m - 1 && _collision[(y + 1) * n + x] != 0 ? 1 : 0);
                    if (count >= 3) _collision[y * n + x] = TagTerrain;
                }
        }

        private void LoadTextureTerrainFromBitmap()
        {
            var low = _data.LowGround; var high = _data.HighGround;
            for (var y = 0; y <= Math.Min(_h, low.Height); y++)
                for (var x = 0; x <= Math.Min(_w, low.Width); x++)
                {
                    var bitmap = H(x - _hw, y - _hh) < 0.1 ? low : high;
                    var tex = bitmap.R(Math.Min(x, bitmap.Width - 1), Math.Min(y, bitmap.Height - 1)) / 2;
                    if (_tile[y * (_w + 1) + x] == 0 && tex < _data.TileCount) _tile[y * (_w + 1) + x] = (byte)tex;
                }
        }

        // ---- start points, mines, resources -----------------------------------------------------------------------

        private void FillMaskBorder(int r)
        {
            for (var y = 0; y < _h; y++)
                for (var x = 0; x < _w; x++)
                    if (x < r || x > _w - r || y < r || y > _h - r) _mask[y * _w + x] = true;
        }

        private void FillMaskEllipse(double cx, double cy, double rx, double ry)
        {
            for (var i = -(int)Math.Round(ry); i <= (int)Math.Floor(ry * 2) - 1; i++)
                for (var j = -(int)Math.Round(rx); j <= (int)Math.Floor(rx * 2) - 1; j++)
                {
                    if (j * j / (rx * rx) + i * i / (ry * ry) > 1) continue;
                    int ix = (int)Math.Floor(cx + _hw + j), iy = (int)Math.Floor(cy + _hh + i);
                    if (ix >= 0 && ix < _w && iy >= 0 && iy < _h) _mask[iy * _w + ix] = true;
                }
        }

        /// <summary>
        /// The script's version 61+ start point branch: every player draws a free point at random, except with
        /// <see cref="MapGenSettings.AlliesNearby"/> and teams where a player joins an already placed teammate at the nearest free point.
        /// </summary>
        private void RandomStartingPoints(int plCount, int mines)
        {
            var remaining = Enumerable.Range(0, plCount).ToList();
            var teams = _s.AlliesNearby ? _s.Teams : null;
            for (var i = 0; i < _s.Players; i++)
            {
                if (remaining.Count == 0) throw new InvalidDataException($"terrain mask has {plCount} start points for {_s.Players} players");
                _rng.Reset();
                for (var j = 0; j <= i + 8; j++) _rng.Next();
                var roll = _rng.Next();
                var index = (int)Math.Floor(roll * remaining.Count);
                // Only the lobby's shared teams 1..4 cluster; unique pseudo-teams (1000+) and 0 are FFA and keep the old draw.
                var team = teams != null && i < teams.Count && teams[i] >= 1 && teams[i] <= 4 ? teams[i] : 0;
                if (team > 0)
                {
                    var best = double.MaxValue;
                    var joined = false;
                    for (var p = 0; p < i && p < teams!.Count; p++)
                    {
                        if (teams[p] != team) continue;
                        joined = true;
                        for (var k = 0; k < remaining.Count; k++)
                        {
                            var q = _startPos[remaining[k]];
                            double dx = q.X - _playerStart[p].X, dy = q.Y - _playerStart[p].Z;
                            var d = dx * dx + dy * dy;
                            if (d < best) { best = d; index = k; }
                        }
                    }
                    if (!joined)
                    {
                        // first player of a new team: pick among the free points farthest from already placed teams
                        var separate = double.MinValue;
                        var pick = index;
                        for (var k = 0; k < remaining.Count; k++)
                        {
                            var q = _startPos[remaining[k]];
                            var nearest = double.MaxValue;
                            for (var p = 0; p < i && p < teams!.Count; p++)
                            {
                                if (teams[p] == team) continue;
                                double dx = q.X - _playerStart[p].X, dy = q.Y - _playerStart[p].Z;
                                nearest = Math.Min(nearest, dx * dx + dy * dy);
                            }
                            if (nearest > separate + 1e-9 || (Math.Abs(nearest - separate) <= 1e-9 && k == index)) { separate = nearest; pick = k; }
                        }
                        if (i > 0) index = pick;   // with no other team yet, keep the normal random pick
                    }
                }
                var point = remaining[index];
                remaining.RemoveAt(index);
                var (px, py) = _startPos[point];
                FillMaskEllipse(px, py + 2, 5, 7);
                SetupMines(px, py, 0, 1, mines, plCount);
                SetupStartingResources(px, py);
                _playerStart[i] = (px, py);
            }
        }

        private void SetupMines(double pointX, double pointY, int minRound, int maxRound, int density, int spCount)
        {
            var rounds = density switch { 0 => 3, 1 => 4, _ => 5 };
            if (maxRound > 0 && rounds > maxRound) rounds = maxRound;
            var tiny = _s.MapSize > 2;
            for (var i = minRound; i < rounds; i++)
            {
                double dst = 0; // declared inside the round loop in the script, so a round without a case value keeps 0
                foreach (var kind in _s.Desert ? new[] { "desert_mng", "desert_mni", "desert_mnc" } : new[] { "mng", "mni", "mnc" })
                {
                    for (var k = 0; k < 256; k++)
                    {
                        var name = PickPattern(kind);
                        double? d = tiny
                            ? i switch { 0 => 14 + _rng.Next() * 8, 1 => 32 + _rng.Next() * 10, 2 => 70 + _rng.Next() * 12, 3 => 22 + _rng.Next() * 16, _ => (double?)null }
                            : spCount <= 4
                                ? i switch { 0 => 14 + _rng.Next() * 8, 1 => 32 + _rng.Next() * 10, 2 => dst, 3 => 70 + _rng.Next() * 12, 4 => 22 + _rng.Next() * 16, _ => (double?)null }
                                : i switch { 0 => 14 + _rng.Next() * 6, 1 => 23 + _rng.Next() * 10, 2 => 39 + _rng.Next() * 9, 3 => 33 + _rng.Next() * 9, _ => (double?)null };
                        if (d == null) continue;
                        dst = d.Value;
                        double nx = pointX, ny = pointY;
                        if (i == 2 && spCount <= 4 && tiny)
                        {
                            nx = pointX <= 0 ? -_hw + 24 : _hw - 24;
                            ny = pointY <= 0 ? -_hh + 24 : _hh - 24;
                        }
                        var (px, pz) = Rotate(dst, _rng.Next() * 360);
                        if (name != null && CheckStandPatternExt(name, Math.Round(nx + px), Math.Round(ny + pz)))
                        {
                            IncreaseFreq(kind, name);
                            break;
                        }
                    }
                }
            }
        }

        private void SetupStartingResources(double px, double py)
        {
            void Ring(string group, double minDist, double spread)
            {
                var name = PickPattern(group);
                if (name == null) return;
                for (var i = 0; i < 128; i++)
                {
                    var angle = _rng.Next() * 360;
                    for (var j = 0; j < 3; j++)
                    {
                        var (dx, dz) = Rotate(minDist + _rng.Next() * spread + (i + j) * 0.5, angle);
                        if (CheckStandPatternExt(name, Math.Round(px + dx), Math.Round(py + dz)))
                        {
                            IncreaseFreq(group, name);
                            return;
                        }
                    }
                }
            }
            string Forest() => _s.Desert ? ((int)Math.Floor(_rng.Next() * 2) == 0 ? "desert_forests_medium" : "desert_forests_big") : (int)Math.Floor(_rng.Next() * 7) switch
            {
                1 => "forests_spruce_medium", 2 => "forests_pine_medium", 3 => "forests_pinefir_big", 4 => "forests_spruce_big",
                5 => "forests_pine_big", 6 => "forests_pine_big_2", _ => "forests_pinefir_medium",
            };
            // generator version 77+: the desert takes desert_forests_big and desert_stones here (desert_stoneforests before)
            Ring(_s.Desert ? "desert_forests_big" : "stoneforests", Math.Min(5, 7), 3);
            FillMaskEllipse(px, py + 2, 12, 15);
            Ring(_s.Desert ? "desert_stones" : "stones", Math.Min(12, 15), 3);
            for (var n = 0; n < 2; n++) Ring(Forest(), Math.Min(12, 15), 3);
            Ring(_s.Desert ? "desert_stones" : "stones", Math.Min(12, 15) + 4, 2);
            Ring(Forest(), Math.Min(12, 15) + 4, 2);
            FillMaskEllipse(px, py + 2, 22, 18);
        }

        private void CreateStartPointPeasants(int player, string peasant)
        {
            const int count = 18;
            const double unitR = 0.75;
            var (sx, sz) = _playerStart[player];
            for (var i = 0; i < count; i++)
            {
                var px = sx + (i / 3) * unitR + (0.5 - _rng.Next()) * 0.25 - (count / 3) * unitR / 2;
                var pz = sz + (i % 3) * unitR + (0.5 - _rng.Next()) * 0.25 - (count % 3) * unitR / 2;
                _objects.Add(new MapObject("units", peasant, "player" + player, (float)px, 0, (float)pz) { RotationY = 1, RotationW = 0 });
            }
        }

        /// <summary>VectorRotateY of (d, 0, 0) by degrees: the script's polar offset.</summary>
        private static (double X, double Z) Rotate(double d, double degrees)
        {
            var a = degrees * Math.PI / 180;
            return (d * Math.Cos(a), -d * Math.Sin(a));
        }

        // ---- pattern groups ---------------------------------------------------------------------------------------

        private string? PickPattern(string group)
        {
            if (!_groups.TryGetValue(group, out var list)) return null;
            var r = _rng.Next() * _freqSum[group];
            foreach (var (pattern, freq) in list)
            {
                if (r < freq) return pattern;
                r -= freq;
            }
            return null;
        }

        private void IncreaseFreq(string group, string name)
        {
            var list = _groups[group];
            var i = list.FindIndex(p => p.Pattern == name);
            if (i < 0) return;
            var old = list[i].Freq;
            var next = Math.Max(0.0001, old * 0.2);
            list[i] = (name, next);
            _freqSum[group] += next - old;
        }

        private void SetupTiledPatterns(string group)
        {
            const int size = 25;
            for (var y = 0; y <= _h / size; y++)
                for (var x = 0; x <= _w / size; x++)
                {
                    var name = PickPattern(group);
                    if (name == null) continue;
                    CheckStandPattern(name, Math.Round((double)(x * size + size / 2 - _hw - 1)), Math.Round((double)(y * size + size / 2 - _hh - 1)), true);
                    IncreaseFreq(group, name);
                }
        }

        private void SetupPatternsByType(string group, double freq)
        {
            if (!_groups.ContainsKey(group)) return;
            var sizeFactor = 320.0 * 320 / (_w * _h);
            if (sizeFactor < 1) sizeFactor *= 0.65;
            var needed = (int)Math.Floor(_w * _h * freq);
            if (needed == 0 && freq > 0) needed = (int)Math.Round(_w * _h * freq);
            var tries = (int)Math.Floor(256 * sizeFactor);
            var placed = 0;
            for (var i = 0; i < needed; i++)
            {
                var name = PickPattern(group);
                if (name == null) continue;
                for (var j = 0; j < tries; j++)
                {
                    var x = Math.Floor(-_hw + _rng.Next() * _w);
                    var y = Math.Floor(-_hh + _rng.Next() * _h);
                    if (CheckStandPatternExt(name, x, y)) { IncreaseFreq(group, name); placed++; break; }
                }
            }
            _log.Add($"{group}: {placed}/{needed}");
        }

        /// <summary>_misc_GetFreePatternMaskModifier: how many free squares of four sizes fit, relative to the original's tuning.</summary>
        private (double Small, double Mid, double Large, double Huge) FreePatternMaskModifier()
        {
            double Count(int size)
            {
                var result = 0;
                var mask = new bool[_mask.Length];
                for (var t = 0; t < 4; t++)
                {
                    Array.Copy(_mask, mask, mask.Length);
                    for (var j = 0; j < 32000; j++)
                    {
                        var x = (int)Math.Floor(_rng.Next() * (_w - size));
                        var y = (int)Math.Floor(_rng.Next() * (_h - size));
                        var busy = false;
                        for (var iy = y; iy < y + size && !busy; iy++)
                            for (var ix = x; ix < x + size; ix++)
                                if (mask[iy * _w + ix]) { busy = true; break; }
                        if (busy) continue;
                        result++;
                        for (var iy = y; iy < y + size; iy++)
                            for (var ix = x; ix < x + size; ix++) mask[iy * _w + ix] = true;
                    }
                }
                return Math.Floor(result / 4.0);
            }
            return (Count(12) / 340, Count(16) / 182, Count(24) / 74, Count(29) / 55);
        }

        // ---- standing patterns (_misc_CheckStandPattern, angle 0) --------------------------------------------------

        private bool CheckStandPatternExt(string name, double x, double z) =>
            CheckStandPattern(name, x, z, false) && CheckStandPattern(name, x, z, true);

        private bool CheckStandPattern(string name, double standX, double standZ, bool doStand)
        {
            var p = _data.Patterns.Get(name);
            if (p == null) return false;
            if (doStand) StandPattern(p, standX, standZ);
            int mw = p.Width, mh = p.Height;
            var x = standX + p.OffsetX;
            var z = standZ + p.OffsetZ;
            var minX = (int)Math.Floor(x - (mw - 1) / 2);
            var minY = (int)Math.Floor(z - (mh - 1) / 2);
            bool Occupies(int row, int col) { var v = p.MaskValue(row, col); return v && p.MaskStand || !v && p.InverseMaskStand; }
            if (!doStand)
            {
                // the script's coarse test first (every 4th cell, including one past the last row and column)
                const int step = 4;
                int optW = mw / step, optH = mh / step;
                for (var i = 0; i <= optH; i++)
                    for (var j = 0; j <= optW; j++)
                    {
                        var fi = i == optH ? Math.Min(i * step, mh) : i * step;
                        var fj = j == optW ? Math.Min(j * step, mw) : j * step;
                        if (Occupies(fi, fj) && Blocked(minX + _hw + fj, minY + _hh + fi)) return false;
                    }
            }
            for (var i = 0; i < mh - 1; i++)
                for (var j = 0; j < mw - 1; j++)
                {
                    if (!Occupies(i, j)) continue;
                    int indI = minY + i + _hh, indJ = minX + j + _hw;
                    if (doStand)
                    {
                        if (indI >= 0 && indI < _h && indJ >= 0 && indJ < _w) _mask[indI * _w + indJ] = true;
                    }
                    else if (Blocked(indJ, indI)) return false;
                }
            return true;
        }

        private bool Blocked(int x, int y) => x < 0 || y < 0 || x >= _w || y >= _h || _mask[y * _w + x];

        /// <summary>
        /// Engine StandPatternWithAngle, reconstructed: add the scaled heights, write non-zero corner tiles, place the objects.
        /// The pattern's corner (row, col) lands on world corner (minX + col, minY + row), the same grid its mask uses.
        /// </summary>
        private void StandPattern(Pattern p, double standX, double standZ)
        {
            _patterns++;
            var x = standX + p.OffsetX;
            var z = standZ + p.OffsetZ;
            var minX = (int)Math.Floor(x - (p.Width - 1) / 2);
            var minY = (int)Math.Floor(z - (p.Height - 1) / 2);
            if (p.HeightFieldStand)
            {
                for (var row = 0; row < p.Height; row++)
                    for (var col = 0; col < p.Width; col++)
                    {
                        int wx = minX + col, wz = minY + row;
                        if (wx < -_hw || wx > _hw || wz < -_hh || wz > _hh) continue;
                        var v = p.Heights[row * p.Width + col] * p.HeightFieldScale + p.HeightFieldOffset;
                        // shortcut: HeightFieldReplaceForWater is ignored (patterns never stand on the masked water); revisit with lakes
                        SetH(wx, wz, p.HeightFieldReplace ? v : H(wx, wz) + v);
                    }
                if (p.HeightFieldSmooth && p.HeightFieldSmoothRadius > 0)
                {
                    // shortcut: one relaxation pass over the stamped area; the engine's smoothing radius/offset semantics are unknown
                    var r = p.HeightFieldSmoothRadius;
                    for (var wz = minY - r; wz <= minY + p.Height + r; wz++)
                        for (var wx = minX - r; wx <= minX + p.Width + r; wx++)
                            SmoothCustom(wx, wz, 1, p.HeightFieldSmoothFactor, 1, -100, 100);
                }
            }
            foreach (var w in p.Waters) AddLakeField(x + w.X, z + w.Z, w.Width, w.Height, w.Y);
            if (p.TilesStand)
                for (var row = 0; row < p.Height - 1; row++)
                    for (var col = 0; col < p.Width - 1; col++)
                    {
                        var o = (row * (p.Width - 1) + col) * Pattern.CellBytes;
                        int cx = minX + col + _hw, cz = minY + row + _hh;
                        // same corner order as a saved map cell: (x,z) (x,z+1) (x+1,z) (x+1,z+1)
                        SetTileId(cx, cz, p.Cells[o]);
                        SetTileId(cx, cz + 1, p.Cells[o + 1]);
                        SetTileId(cx + 1, cz, p.Cells[o + 2]);
                        SetTileId(cx + 1, cz + 1, p.Cells[o + 3]);
                    }
            if (p.GameObjectsStand)
                foreach (var o in p.Objects)
                {
                    var yaw = -Math.Atan2(o.UpZ, o.UpX);
                    var scale = (float)(o.Scale * p.ObjectsScale);
                    _objects.Add(new MapObject(o.Race, o.BaseName, "env", (float)(x + o.X), 0, (float)(z + o.Z))
                    {
                        ScaleX = scale, ScaleY = scale, ScaleZ = scale,
                        RotationY = (float)Math.Sin(yaw / 2), RotationW = (float)Math.Cos(yaw / 2),
                    });
                }
        }

        /// <summary>
        /// A lake pattern's water field: its tiles draw water, and those whose ground lies below the surface block as water.
        /// </summary>
        private void AddLakeField(double cx, double cz, int width, int height, double surface)
        {
            // shortcut: the field is taken as centred on its Position and wet where the tile's mean corner height is under
            // its surface; the engine's water-field placement isn't public, compare desert lakes in P6
            int tx0 = (int)Math.Floor(cx - width / 2.0) + _hw, tz0 = (int)Math.Floor(cz - height / 2.0) + _hh;
            for (var tz = tz0; tz < tz0 + height; tz++)
                for (var tx = tx0; tx < tx0 + width; tx++)
                {
                    if (tx < 0 || tz < 0 || tx >= _w || tz >= _h) continue;
                    _waterTiles[tz * _w + tx] = true;
                    int x = tx - _hw, z = tz - _hh;
                    var mean = (H(x, z) + H(x + 1, z) + H(x, z + 1) + H(x + 1, z + 1)) / 4;
                    if (mean >= surface) continue;
                    for (var dz = 0; dz < 2; dz++)
                        for (var dx = 0; dx < 2; dx++) _collision[(2 * tz + dz) * 2 * _w + 2 * tx + dx] = TagWater;
                }
        }

        // ---- grids ------------------------------------------------------------------------------------------------

        private double H(int x, int z)
        {
            x = Math.Max(-_hw, Math.Min(_hw, x));
            z = Math.Max(-_hh, Math.Min(_hh, z));
            return _height[(z + _hh) * (_w + 1) + x + _hw];
        }

        private void SetH(int x, int z, double v)
        {
            if (x < -_hw || x > _hw || z < -_hh || z > _hh) return;
            _height[(z + _hh) * (_w + 1) + x + _hw] = v;
        }

        /// <summary><c>_misc_SetDesert(False, False)</c>: summer tiles to their desert counterparts, by tile block name.</summary>
        private void SetDesert()
        {
            var names = new string[_data.TileCount];
            foreach (var kv in _data.Tiles) if (kv.Value < names.Length && names[kv.Value] == null) names[kv.Value] = kv.Key;
            var count = 0;
            for (var y = 0; y <= _h; y++)
                for (var x = 0; x <= _w; x++)
                {
                    var i = y * (_w + 1) + x;
                    var old = _tile[i] < names.Length ? names[_tile[i]] : null;
                    if (old == null) continue;
                    var h = H(x - _hw, y - _hh);
                    var name = old == "rock8" && h < 2.9 && h > 0.1 && (h > 1.8 || h < 1) ? "desert2"
                        : DesertTiles.TryGetValue(old, out var n) ? n : null;
                    if (name != null && _data.Tiles.TryGetValue(name, out var id) && id > 0 && id < 256) { _tile[i] = (byte)id; count++; }
                }
            _log.Add($"desert: {count} tiles changed");
        }

        private static readonly Dictionary<string, string> DesertTiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["grass1"] = "sandsea5", ["grass3"] = "test22", ["grass5"] = "test22", ["grass7"] = "desert6", ["grass8"] = "desert6",
            ["ground1"] = "test16", ["test2"] = "ground1", ["test1"] = "ground1", ["test3"] = "ground1",
            ["grass2"] = "desert11", ["test7"] = "desert11", ["test8"] = "desert11",
            ["grass_ground1"] = "desert11", ["grass_ground2"] = "sandsea5", ["grass_ground3"] = "desert11",
            ["rock1"] = "desert2", ["rock3"] = "sandrock6", ["rock4"] = "sandrock6", ["rock5"] = "test22", ["rock7"] = "desert4",
            ["rock8"] = "test22", ["rock9"] = "test23", ["test0"] = "sandsea5",
            ["test4"] = "sandsea5", ["test6"] = "sandsea6", ["test9"] = "desert6", ["test12"] = "sandsea5", ["test13"] = "sandsea6", ["test14"] = "desert11",
            ["sandrock2"] = "sandsea6", ["sandrock3"] = "sandsea5", ["sandrock4"] = "sandsea5",
            ["grass10"] = "sandsea1", ["test11"] = "sandsea1", ["grass6"] = "sandsea1", ["grass9"] = "sandsea1", ["test5"] = "sandsea1",
            ["alpha0a"] = "alpha0c",
        };

        private void SetTile(int cx, int cz, string name)
        {
            if (_data.Tiles.TryGetValue(name, out var id)) SetTileId(cx, cz, (byte)id);
        }

        private void SetTileId(int cx, int cz, byte id)
        {
            if (id == 0 || id >= _data.TileCount || cx < 0 || cz < 0 || cx > _w || cz > _h) return;
            _tile[cz * (_w + 1) + cx] = id;
        }
    }
}
