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
| `Material.BlendingMode` | `bmOpaque` 596, `bmAlphaTest50` 193, `bmAdditive` 62, `bmTransparency` 3 | blend mode (alpha test at 0.5 = foliage cutout, additive = effects; unit/building `bmOpaque` alpha is a player-colour mask, see below) | likely |
| `Material.FaceCulling` | `fcCull` 645, `fcNoCull` 210 | back-face culling on/off | likely |
| `Material.Texture.textureformat` | `tfRGBA` (base) or `tfDefault` | `tfRGBA` switches player-colour tinting on (see below) | confirmed (correlation) |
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

## Alpha channel and player colour (confirmed from the shipped shaders and scripts)

**Tool:** `tools/research/ddsview.py` writes the RGB, alpha and an alpha-tinted composite PNG of a DXT1/3/5 file.

**What the alpha channel is.** In unit and building textures the DXT5 alpha is a binary player-colour mask, not opacity (confirmed). Texels with alpha 255 are painted neutral grey or white in the RGB; texels with alpha 0 are normal colours. Checked on the Austrian town centre (`auscen`: the red stripe band and the banner cylinders, about 1 percent of texels), the Austrian musketeer (coat, cuffs, buttons) and the hussar (dolman and pelisse). Edges are antialiased, so a few mid values exist. Across the 576 unit and building textures the mask covers about 0.6 percent of texels (median) for buildings and 16 percent (median, up to 53) for units.

**Shaders (`data/shaders`, readable GLSL 1.x, referenced from `shaders.lib`/`shaders.ref`).** The engine has per-shader-ID vertex and fragment sources under `data/shaders/obj`; the number in the file name (`...id7.vert`) is the `ShaderID` used by actors (`actor.md`). Two fragment programs take a uniform called `custColor` (a vec4, set per object at run time, not static): the building program (ID 7) and the unit program (ID 8, which every skinned unit variant, IDs 16 to 22 and 26 to 28, reuses with a different bone-count vertex shader). Both do the same thing in the colour step: the texture colour is blended towards texture times `custColor.rgb`, with the blend weight equal to texture alpha times `custColor.a`. The result then goes through the fixed-function lighting (ambient + diffuse + specular from the legacy GL light), a shadow-map factor, and fog. Nothing else reads alpha: the output alpha is the material's diffuse alpha. Other programs: the tree/foliage shaders (ID 6) and the effects shader (ID 29 to 31) use texture alpha as opacity (output alpha = texture alpha times material alpha). Shader IDs 9 to 15 and 23 to 25 ("IM", `ShaderIDIM`) output flat white and are probably an object-id/outline pass. The `tone/` programs are screen post-processing (tone mapping, blur, depth of field, SSAO, FXAA); `water/` is the water surface.

**Formula (confirmed):**

```
rgb = lerp(tex.rgb, tex.rgb * playerColor.rgb, tex.a * playerColor.a)     // playerColor.a is 0 or 1
```

i.e. a multiply tint, not a replace: the grey texels in the mask take on the player colour at roughly their own brightness. `bmOpaque` is the blending mode of all these materials; the output is opaque.

**What gates it (confirmed correlation, enum value likely).** The script helper that applies a player colour to an object and all its children writes `custColor = (r, g, b, a)` where `a` is 1 only if the object's material has texture format value 2, and otherwise leaves it unset (zero, likely); it skips the object when the colour index is out of range. Value 2 is `tfRGBA` (the base `ref*.mat` setting): every unit/building/misc material that has `tfRGBA` has a mask-style alpha (443 of 452 buildings, 116 of 118 units; the rest are 0-alpha textures), and every `tfDefault` one is DXT1 (no alpha) or non-mask (the neutral `mis*` buildings, props). So: materials with `textureformat = tfRGBA` get tinted, `tfDefault` do not (the DXT1 texture would otherwise read as alpha 1 in GL and be tinted all over).

**Where the colour comes from (colour table: likely; mechanism: confirmed).** A player has a colour index (`gMap.players[i].color`, range 0 to `gc_MaxColorCount` = 13; `gc_MaxKeyColorCount` = 24 slots exist). At start and on load the scripts call a native `GetKeyColorByPlayerIndex` into `gKeyColor[i] = (r, g, b)` (floats, not in the data files; an editor test script that re-implements it multiplies 8 base colours by a brightness factor of 1.0 to 1.2). The apply helper is called when units and buildings are created, loaded, change owner or finish construction. The HUD swatches `icons.keycolor.N` (`data/hud/hud.mat` into `hud/textures/primitives.bmp`, N = colour index + 1) agree with the editor script, so they are a usable table, in 0 to 255 sRGB:

| index | rgb | index | rgb | index | rgb |
|---|---|---|---|---|---|
| 0 | 206 8 7 | 5 | 36 180 18 | 10 | 140 190 80 |
| 1 | 31 101 203 | 6 | 164 255 255 | 11 | 140 100 80 |
| 2 | 58 255 160 | 7 | 255 80 140 | 12 | 144 68 7 |
| 3 | 146 61 216 | 8 | 255 235 0 | 13..15 | 48 48 48, 255 255 255, 16 16 16 (not player colours) |
| 4 | 255 106 6 | 9 | 0 153 167 | | |

The mapping from nation to colour index is a game-setup choice (lobby / scenario), not a property of the nation or of the texture.

**Alpha meaning by BlendingMode.**

| BlendingMode | alpha is | Evidence |
|---|---|---|
| `bmOpaque` + `tfRGBA` (buildings 452, units 118, misc 2 materials) | player-colour mask, no transparency | shader ID 7/8; images |
| `bmOpaque` + `tfDefault` (DXT1, a few neutral buildings and props) | nothing (no alpha) | DXT1 |
| `bmAlphaTest50` (193: trees, bushes, foliage, stumps; mostly `env`) | opacity, cut off at 0.5 | tree shader multiplies texture alpha into output alpha; pine textures are DXT3 |
| `bmTransparency` (3) | smooth opacity | likely |
| `bmAdditive` (62, all `pfx`) | smooth intensity (gradient alpha) | likely, no mask |

The two `bmAlphaTest50` building materials and a few misc entries carry mask-like alpha but no player-colour shader (unlinked or neutral); treat them as cutouts.

**On the grey-blue roofs.** Only the stripe band and banner pieces of `auscen` are masked; the teal/grey-blue roof and dome pieces have alpha 0, so they are plain albedo. If a viewer draws them grey, check sRGB (the textures are gamma-encoded colour) and that the winter material (`auscenw`) is not the one in use, rather than blaming the mask.

## In Unity

- `Hussars/Actor` (`unity/Assets/Hussars/Shaders/HussarsActor.shader`) applies the player-colour formula above, and alpha cutout for `bmAlphaTest50`. The catalog flags each material: `MaterialRef.PlayerColorMask`, `AlphaTest` and `DoubleSided`.
- DXT3 (the 6 pine textures) has no Unity format. `DdsReader.DecodeDxt3` decodes it to RGBA32 with the same row order as the raw DXT upload.
- The project has URP installed but no pipeline asset assigned, so the shader's built-in-pipeline SubShader is the one that draws for now. Choosing the pipeline is a P3 decision.

## Open questions

- Ship sails (`units/attach/<ship>_sail.osm`): their prop names the ship's material, but their UVs don't land on the sail cloth in that atlas in any orientation (at most 28% of corners on bright cloth). The game probably sets a different texture for them, perhaps from a script. Unresolved.

- The exact native key-colour table and brightness factors (the engine, not data). HUD swatches are an approximation.
- Whether `custColor.a` is also 0 for neutral/unowned objects (player index out of range skips the call, leaving the uniform at its default, probably 0).
- Enum value of `tfRGBA` was inferred from the perfect correlation, not read from a definition.
- The shader-ID 9 to 15 / 23 to 25 "IM" variants: purpose assumed (picking/outline).
- 7 `tfRGBA` buildings have no mask at the sampled mip (maybe all-zero by design, e.g. no team-coloured parts).
