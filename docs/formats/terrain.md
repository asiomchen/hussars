# Terrain tile library (`data/terrain`)

**Status:** seasonal tile IDs, materials, and DDS references are mapped. `tools/research/terrain.py --scan` checked 1,236 references in the local install with 0 missing tile references and 4 warnings for shipped decal references.

## Tile lookup

For season `Summer` or `Winter`, tile ID `i` resolves through:

`tiles/terrain.presets` → `Blocks[i].TileBlock` → `tiles/tiles.mat` material with the same `Material.Name` → `Material.Texture.image` → a DDS under `data/terrain/tiles/textures/`.

Both seasonal sets have 124 tile blocks. A saved map's four corner IDs are looked up in the chosen set. `battle1.map` uses 14 summer IDs; 54.9% of its cells have mixed corner IDs, so rendering one material per cell produces conspicuous seams. `bonmis1.map` uses 43 IDs and 73.6% mixed cells. The terrain renderer samples four textures and blends them bilinearly across each cell.

The tile DDS files are DXT1 diffuse textures. Most are 1024×1024, with two 256×256 files. The Unity renderer loads the 256-pixel mip from each used texture into a DXT1 texture array, retaining its smaller mips. This keeps the first test light enough to run with thousands of animated units. Texture UV randomization and the meaning of the varying fifth cell byte still need comparison with original-game output.

Other terrain data includes decals (`decals.lib` and `decals.mat`). The shipped `cliffs` and `covers` library and material files are empty. Water and shoreline treatment are not decoded yet.

**Texture scale (our choice).** The game's tile material maps each texture once per tile with an alpha blend mask. Doing that here put every texture's low-frequency blotches on a tile lattice (visible stripes), so the landscape shader samples the textures in world space, one repeat per 8 tiles (`_TileSpan` in `HussarsTerrainBlend.shader`), at 512 px (source mip 1). The four corner textures are still blended bilinearly per tile. Byte 4 of each saved cell is uniformly random over 0..255 in `bonmis1.map` and `battle1.map` (a per-tile seed); it is not used. The game's real scale is unknown.
