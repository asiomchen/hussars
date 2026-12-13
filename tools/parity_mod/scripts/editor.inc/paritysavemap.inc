section.begin
   Name = ParitySaveMap
   Code : struct.begin
      [*] = ;// Hussars parity: save the generated map under the scenario id (m_islands.map), then run
      [*] = ;//   hussars-headless map-stats m_islands.map
      [*] = ;// Generate the map first with the editor's GenerateMap, using the settings in tests/parity/maps.csv.
      [*] = ;EditorFormClear('ParitySaveMap');
      [*] = ;AddEditorFormInput('scenario', 'scenario', 'm_land');
      [*] = ;if (EditorFormExecute) then
      [*] = ;begin
      [*] = ;   var name : String = GetEditorFormValue('scenario');
      [*] = ;   if (name <> '') then UserProfileSaveMap(name + '.map');
      [*] = ;end;
   struct.end
section.end
