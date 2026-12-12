# Game scripts → units, nations, upgrades

**Status:** imported (P1). Code: `src/Hussars.Formats/Script/`, `src/Hussars.Importer/GameImporter.cs`.

In Cossacks 3, unit stats, nation rosters, production, prerequisites and upgrades aren't data files. They are **code**: DWScript (a Pascal dialect) procedures in `data/scripts/lib/*.script` that fill records when a game starts. So Hussars doesn't re-type numbers or pattern-match the text. It runs those procedures in a small interpreter and reads the records they leave behind. Whatever the game would compute (nested cases, expressions like `350 div 2`, flags set at startup), we compute the same way.

## Files

| File | What it holds |
|---|---|
| `data/scripts/dmscript.global` | 3 sections: **constants** (`gc_name = expr;`), **registers** (struct types `T : struct.begin field = Type[dim] ... struct.end` and global variables `name = Type[dim]`, no semicolons), and framework paths (ignored). Windows-1251. |
| `data/scripts/dmscript.source` | `Code` block: one init statement per `[*] = ;stmt` line (e.g. `gbool_use_nomeleeminradius := True`). `Files` block: the `.script` files in load order. |
| `data/scripts/lib/*.script` | Classes (`type T = class ... end;`), `global` variables, routines, and a few top-level statements. |

## What the importer runs

1. Load `dmscript.global`, then every file listed in `dmscript.source` in order, then the `Code` lines.
2. `_country_InitAll`: fills `gCountry[0..23]` (TCountry): members, AI roles, `fixedproduce` (what each producer can make, with button positions), `accesscontrol` (prerequisites), `upgrade` (all upgrades with cost, time, type, value and parameters), `upgradeplace`, `officers` and more.
3. `_weapon_Init`: fills `gWeapons` (the projectile registry units refer to by `weaponsid`).
4. For every nation and every non-empty member: `_unit_InitBase(objbase, objprop, cid, id)` on fresh `TObjBase`/`TObjProp` records.

The records are stored as they are (field names and units from the script) in `GameData`:
- times are in **game-seconds** (`gc_frames_to_time` = 1/32 s per frame); building build times also include `gc_buildtime_modifier`;
- distances are in **tiles** (`gc_pixels_to_tile` = 53.33 px);
- arrays are indexed by the script's constants (`price[gc_resource_type_food = 1]`, `protection[gc_obj_weapon_kind_pike = 1]`, ...); trailing empty entries are dropped.

Movement speed isn't here. `TObjBase.speed` is only a multiplier (1, changed by upgrades), and the per-unit speed lines in the script are commented out. Actual speed comes from the animation cycles (`data/animations/acl/*.acl`, `TrackPointMoveStep`). The importer reads it into `ObjectData.Motion` (`acl.md`, "Import").

## The DWScript subset

Enough to parse **all 28 lib scripts with zero errors** (1,209 routines) and run the routines above:

- classes and records with fields, consts, methods and a constructor; `type` inside routines; `global` and `var` declarations, also inline in blocks with `= init`.
- statements: `begin/end`, `if/else`, `case` (strings, lists, ranges, `else`), `for to/downto`, `while`, `repeat/until`, `try/except/finally`, `exit`, `break`, `continue`, labelled loops (`for [MAIN]i := ...` + `break(MAIN)`), `:=` and `+= -= *= /=`.
- expressions with Pascal precedence (`a = b or c` is `a = (b or c)`), short-circuit `and`/`or`, `div mod shl shr xor not in is as`, assignment inside an expression (`(Result := f(x)) <> 0`), typecasts `TObj(p)`.
- nested routines see their parent's locals; `var`/`out` parameters write back; functions return through `Result` or their own name.

Two leniencies the game's own compiler has: a **missing comma between arguments** (`..., 1 1300, ...` in `country.script`) and a **missing `;` after a class field** at line end. Without them, one upgrade table and one class wouldn't load.

Semantics that matter:
- **Classes are value records.** Assignment copies them (the scripts reset records with `x := empty`), except into `Pointer` variables. Fields and array elements are created on first use, so huge global grids cost nothing.
- Integers are 64-bit `long`, floats `double`; values are converted to the declared field or variable type on store.
- `Char` is a character code (the scripts compare `Char` to `0`).
- `TIntegerList`/`TPtrList` (raw-memory lists in `classes.script`) are replaced by native lists with the same method names.
- Engine functions are reimplemented only as needed (`Natives.cs`): string helpers (1-based like Pascal), maths, `GetDelimiterString*`, logging. Calling any other engine function raises an error naming it.

## Checked against the Cossacks 3 Almanac (P1 exit)

`hussars-headless parity <almanac data.json>` imports the game and compares every unit with the almanac's `data.json` (field by field, in the almanac's frames and pixels). Result for Steam build 3154226, which is the game version the almanac was extracted from (same file sizes):

**714 / 714 units match.** The remaining differences are all places where the almanac misreads the script. Each was checked against the source; the import follows the script, which is what the game runs:

| Count | Field | Why the almanac differs |
|---:|---|---|
| 105 | speed | Retuned in the `.acl` (83 values: cannon, framegun, howitzer, multicannon, ferry, chaika, swordsmansco): the almanac reads the commented-out `gc_obj_speed_*` design value. Also `tatar` (1; no speed line in its script block; its `.acl` walks at the hard-horse step) and the static `unitbox` (21; no `.acl`). The other 609 units' speeds now match: almanac `speed` = our `.acl` walk step / 0.0009375. |
| 299 | weapon minimum range | `dmscript.source` turns on `gbool_use_nomeleeminradius`, which zeroes minimum ranges below `gc_unit_meleeattackradius` (3.5 tiles). The almanac ignores it. |
| 59 | costpercent, consume, weaponsid | The almanac reads commented-out assignments (howitzer cost, dragoon gold upkeep, mortar projectile). |
| 39 | aiforce | Set in an `else` branch without `begin/end`, which the almanac's text walker skips. |
| 17 | prot_cannister | Multicannon armour is a direct `protection[]` assignment, not the helper call. |
| 16 | several | Per-nation overrides are picked by the **last three letters of the unit id**, not by the country (Spain's plain `pikeman`, Scotland's mercenaries keep base stats). The almanac applies the country's override. |
| 3 | food, gold, vision | `drummer18` is handled before the per-nation case, so the Russian drummer override never applies to it. |
| 1 | attack pause | `350 div 2` = 175; the almanac reads 75. |

The tool keeps these in an explicit table (`src/Hussars.Headless/Parity.cs`). A difference not in the table fails the check.

Not compared (not in the almanac): the `field` and `lightcavalry` members every nation has, and the Tatar and Lithuanian nations (`tat`, `lit`), which the importer reads like the others. `mis` is the mission-only pseudo-nation.

## Fingerprint

`GameImporter.Fingerprint(install)` is a SHA-256 over the relative path and bytes of every file the importer reads (scripts, locale `.txt`, `.aaf`). The Steam build id from `appmanifest_333420.acf` is recorded too, for display. A changed fingerprint means the cache is out of date (`hussars-headless info` says so).
