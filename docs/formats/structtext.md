# Struct text (`.actor`, `.lib`, `.prop`, `.objects`, `.mat`, `.acl`)

**Status:** reverse-engineered (P2). Parser and resolver: `tools/research/structtext.py`. Parses all 2,392 `.actor/.lib/.prop/.objects/.mat/.acl` files under `data` (13,948 sections) without errors. The same syntax appears in `data/scripts` (`dmscript.global`, see `scripts.md`) and `data/animations/acl` (see `aaf.md`).

The format is a serialised object tree (it looks like a component-property dump of the original engine's editor). Everything is plain text; all values are strings and their types are implied by the field.

## Grammar (confirmed)

- ASCII, CRLF line endings, no BOM. Each statement is one line; indentation is cosmetic.
- Blank lines are ignored. A line whose first non-blank characters are `//` is a comment. There are no trailing comments, no quoting and no escape characters: a value is everything after the first `=`, trimmed. Values never contain `;` or `//` in the shipped files.
- Statements:

```
{refurl=...; refkey=...}                 file header (first line of every .prop, optional)
section.begin [{attrs}]                  anonymous section
NAME : section.begin [{attrs}]           named section
   key = value                           assignment; key is a dotted path, any segment may carry [n] or [*]
   NAME : struct.begin [{attrs}]         nested block; its keys are relative to NAME
   struct.end
section.end
```

- `{attrs}` is `name=value` pairs separated by `;`. Only `refurl` and `refkey` occur.
- Key paths: dotted segments (`ActorList.Items[0].LODList.Items[0].MeshObjects.LoadFromFile`). `[n]` is an array index. `[*]` means "append a new element". As a bare block name, `[0] : struct.begin` and `[*] = value` are used inside a block that is itself an array.
- A block is exactly equivalent to prefixing the path onto each key inside it: `A : struct.begin / B = 1 / struct.end` equals `A.B = 1`. Structs, arrays and flat paths can be mixed freely.
- A file is a list of sections. Library files (`actors.lib`, `objects.lib`, `*.mat`, `.objects`) are lists of anonymous sections, one per entry; reference files (`ref/*.actor`, `refactors.lib`, `objects/ref/*.prop`) hold named sections that other files point at.
- Paths in values use `\` and start `.\data\...`, relative to the game root (the folder that contains `data`).

## Inheritance (confirmed unless noted)

`refurl` names a file, `refkey` picks something inside it. A section or block with `{refurl=F; refkey=K}` starts as a copy of the target and then applies its own statements on top (later assignments overwrite earlier ones at the same flat path). Chains nest (`archer.actor` -> `refunit.actor` -> `refobj.actor`).

`refkey` forms:
- `name`: the named section `name` of file F (`refkey=buildings` in `refactors.lib`, `refkey=mainproperty` in a `.prop`).
- `.path`: path inside F's single anonymous section (`.ActorList.Items[0]` in actors).
- `name.path`: path inside the named section (`materialproperty.Mesh[0]`).
- No `refurl` on a block: F is the current file (`[1] : struct.begin {refkey=autochildrenproperty.Mesh[0].Children[0]}`).

At section level the base is the whole target section. On a `struct.begin` block the base is the target subtree, copied under the block's path. `Items[*] : struct.begin {refurl=...; refkey=.ActorList.Items[0]}` therefore means "add a new array element cloned from the template element, then override Name and the mesh file".

An explicit index works the same way (`ActorList.Items[1] : struct.begin {...}` in tree actors).

`[*]` takes the next free index under its parent in the state built so far (including inherited elements). So a section that inherits `Mesh[0]` and then writes `Mesh[*]` gets `Mesh[1]`.

Merge, not replace: overriding one leaf leaves the siblings from the base alone.

## Open points

- A `.prop` starts with a file-level `{refurl=...}` (always the same as its sections' refurl). Sections the `.prop` does not define (e.g. `scaleproperty`) are presumably taken from that file; the sections it does define that carry no `refurl` are fully specified. Likely, unverified in the engine. `structtext.py` does not apply the file-level header.
- 108 `refurl/refkey` pairs point at a section that does not exist (e.g. `refproj.prop`, `hud/ref/1250/reffont.lib` `sans12`). The game ships with these; the tool treats them as empty.
- A `.prop` section with no refurl and no matching base (like `autochildrenproperty` in `battleship.prop`) is standalone.
- Value types (`True`/`False`, enum names like `aamLoop`, bare numbers, empty = unset) are never declared in the files.
