# Materials (`data/materials/**/*.mat`) and DDS textures

**Status:** reverse-engineered (P2). Materials are read with `tools/research/structtext.py`; the DDS census below came from reading the DDS headers of every `.dds` under `data`.

## Material files (confirmed)

- `data/materials/materials.lib` lists five libraries as sections `{MaterialLibraryInterfaceName, MaterialLibraryInterfaceFileName}`: `buildings`, `units`, `pfx`, `env`, `misc`, each pointing at `data/materials/<lib>/<lib>.mat`. Which library applies to an actor comes from `actors.lib` (see `actor.md`).
- A `.mat` is struct text (`structtext.md`): one anonymous section per material, inheriting `{refurl=.\data\materials\ref\ref<kind>.mat}` (`refunit`, `refbuilding`, `refbuildingnormal`, `refnormal`, `refnormalmap`, `refmipmap`, `refpfx`, `refcubemap`, `refbase`, `refmountainnormal`). Key paths all start with `Material.`.
- 855 materials in the five libraries (buildings about 474, env 183, units 121, pfx 68, misc 8); every one names an existing `.dds` (836 distinct textures; some materials share one).

| Key | Values seen | Meaning | Confidence |
|---|---|---|---|
| `Material.Name` | name used by `DefaultMaterialName` | lookup key | confirmed |
| `Material.Texture.image` | `.\data\materials\<cat>\...\<name>.dds` | the colour texture | confirmed |
| `Material.BlendingMode` | `bmOpaque` 596, `bmAlphaTest50` 193, `bmAdditive` 62, `bmTransparency` 3 | blend mode (alpha test at 0.5 is probably for foliage, additive for effects) | likely |
| `Material.FaceCulling` | `fcCull` 645, `fcNoCull` 210 | back-face culling on/off | likely |
| `Material.Texture.textureformat` | `tfRGBA` (base) or `tfDefault` | engine upload hint | unknown |
| `Material.Texture.texturewrap` | `twBoth` everywhere | probably repeat on both axes | likely |
| `Material.Front/BackProperties.Ambient/Diffuse/Emission/Specular.{Red,Green,Blue,Alpha}`, `Shininess` | base: ambient 0.25, diffuse 0.78125 | fixed-function lighting colours | likely |
| `Material.Shader` | `[nil]` everywhere | the shader is chosen by the actor's `ShaderID`, not the material | likely |
| `Material.Texture2Name` | empty everywhere | unused | confirmed |

One data typo: a `BlendingMode` value reads `w bmAlphaTest50` (stray `w`).

Other places that name textures: `data/terrain` (581 `.dds`, referenced from terrain libs; not traced here), `data/brushes`, `data/pfx`, `data/env`. `data/hud` holds no `.dds`: 119 `.bmp` plus `.lib/.cfg/.mat` files. The cubemap (`data/materials/cubemap/cubemap_c00..c05.bmp`) is six 128x128 24-bit BMP faces, not DDS. Normal-map and specular helper textures (`normalmapnull.dds`, `normalmapspec.dds` in `materials/misc`) are referenced by the `refnormalmap.mat` materials; how they bind to a mesh is unknown.

## DDS census (confirmed)

All 1,469 `.dds` files under `data` have a valid `DDS ` header. Pixel formats (FourCC), using the 124-byte legacy header; no `DX10` extended headers anywhere:

| Folder under `data` | files | DXT1 | DXT3 | DXT5 |
|---|---|---|---|---|
| materials | 844 | 60 | 6 | 778 |
| terrain | 581 | 112 | 0 | 469 |
| pfx | 18 | 6 | 0 | 12 |
| env | 13 | 1 | 0 | 12 |
| brushes | 13 | 0 | 0 | 13 |
| hud | 0 | | | |
| **total** | **1,469** | **179** | **6** | **1,284** |

- No BC7, BC5/ATI2, uncompressed (RGB/RGBA), float or cubemap DDS.
- The 6 DXT3 files are the pine textures `materials/env/pine{1,2,3}.dds` and `pinesmall{1,2,3}.dds` (512x512).
- Dimensions: DXT5 mostly 1024x1024 (512 files) and 2048x2048 (484), then 512x512 (149), 128x128 (72); DXT1 mostly 1024x1024 (116). Building and ship atlases are 2048x2048.
- Mipmaps are stored (mip count 10 to 13 for almost all; 639 files have 11); the only file with a mip count of 0 is `env/skydome/textures/menu.dds` (512x2048, DXT1).
- The DDS header is the standard layout (magic, size 124, height at offset 12, width at 16, mip count at 28, pixel format flags at 80, FourCC at 84). All formats are block-compressed (4x4 blocks), so they map directly to BC1/BC2/BC3 in Unity/GL.
- Meaning of the alpha channel in DXT5 (opacity vs. packed data such as team colour or specular) is unknown; `BlendingMode` decides the use for materials. Rendered opaque, the Austrian town centre's roofs show grey-blue panels, which suggests a nation-colour mask there (to check in P3).
