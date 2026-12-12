# Locale (`data/locale/<lang>/`)

**Status:** imported (P1). Code: `src/Hussars.Formats/LocaleReader.cs`.

One folder per language (`en`, `ru`, `de`, ...; `needloc` has no `table.lib` and is skipped). `data/locale/lang.loc` maps language names to folders; the importer simply takes every folder with a `table.lib`.

- `table.lib` lists the tables: `id = units`, `filename = .\data\locale\en\units.lng`. Some listed tables aren't shipped; those are skipped.
- Each table has a binary `.lng` and a text `.txt` with the same entries. The importer reads the `.txt`:

  ```
  <TAB>@key
  first line of text
  second line
  ```

  An entry runs until the next `<TAB>@` line. Lines are joined with `\n`, and trailing blank lines are dropped.
- `%include(table;key)%` inserts another entry (resolved at import, up to 8 levels). Other placeholders (`%nat%`, `%com%`, `%pos%`, `%neg%`, `%def%`, `%value%`, ...) are left for the UI.
- Encoding: UTF-8 if valid, else Windows-1251 (Russian, Ukrainian). A built-in decoder handles 1251, so no code-page package is needed in .NET or Unity.

Unit and nation names come from the `units` table, keyed by the script sid (`archerdip` → "Archer (mercenary)").

The binary `.lng` (not needed, noted for completeness): `u32 count`, then per entry `u32 length` + `key=value` bytes, with a `0x03` byte between entries.
