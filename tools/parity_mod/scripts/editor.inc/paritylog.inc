section.begin
   Name = ParityLog
   Code : struct.begin
      [*] = ;// Hussars parity: write one snapshot line to the game log. Run once a second and at the end of a scenario.
      [*] = ;//   PARITY t=<game seconds> n0=.. n1=.. hp0=.. hp1=.. (units alive and total hit points per player)
      [*] = ;//   PARITY pos t=<game seconds> s=<player> handle:x:z:hp,... (tiles and hit points in hundredths of a tile; one line a player)
      [*] = ;// Units are found with the same radius scan ParitySetup uses (gPlayer[].unitcount stays 0 in the editor).
      [*] = ;// tests/parity/README.md says how a log becomes a CSV row.
      [*] = ;gIntegerList.Clear;
      [*] = ;_misc_MakeListObjectsInRadius(0, 0, 200, True, (1 shl gc_obj_material_body) or (1 shl gc_obj_material_iron), 0, False, gIntegerList);
      [*] = ;var n0 : Integer = 0;
      [*] = ;var n1 : Integer = 0;
      [*] = ;var hp0 : Integer = 0;
      [*] = ;var hp1 : Integer = 0;
      [*] = ;var x0 : Float = 0;
      [*] = ;var x1 : Float = 0;
      [*] = ;var pos0 : String = '';
      [*] = ;var pos1 : String = '';
      [*] = ;var u : Integer;
      [*] = ;for u := 0 to gIntegerList.GetCount - 1 do
      [*] = ;begin
      [*] = ;   var pobj : Pointer = _unit_GetTObj(gIntegerList.Get(u));
      [*] = ;   if (pobj <> nil) then
      [*] = ;   begin
      [*] = ;      if (not TObj(pobj).bdead) then
      [*] = ;      begin
      [*] = ;         if (TObj(pobj).pl = 0) then
      [*] = ;         begin
      [*] = ;            n0 := n0 + 1;
      [*] = ;            hp0 := hp0 + TObj(pobj).hp;
      [*] = ;            x0 := x0 + GetGameObjectPositionXByHandle(gIntegerList.Get(u));
      [*] = ;            pos0 := pos0 + IntToStr(gIntegerList.Get(u)) + ':' + IntToStr(Round(GetGameObjectPositionXByHandle(gIntegerList.Get(u)) * 100)) + ':' + IntToStr(Round(GetGameObjectPositionZByHandle(gIntegerList.Get(u)) * 100)) + ':' + IntToStr(TObj(pobj).hp) + ',';
      [*] = ;         end;
      [*] = ;         if (TObj(pobj).pl = 1) then
      [*] = ;         begin
      [*] = ;            n1 := n1 + 1;
      [*] = ;            hp1 := hp1 + TObj(pobj).hp;
      [*] = ;            x1 := x1 + GetGameObjectPositionXByHandle(gIntegerList.Get(u));
      [*] = ;            pos1 := pos1 + IntToStr(gIntegerList.Get(u)) + ':' + IntToStr(Round(GetGameObjectPositionXByHandle(gIntegerList.Get(u)) * 100)) + ':' + IntToStr(Round(GetGameObjectPositionZByHandle(gIntegerList.Get(u)) * 100)) + ':' + IntToStr(TObj(pobj).hp) + ',';
      [*] = ;         end;
      [*] = ;      end;
      [*] = ;   end;
      [*] = ;end;
      [*] = ;if (n0 > 0) then x0 := x0 / n0;
      [*] = ;if (n1 > 0) then x1 := x1 / n1;
      [*] = ;Log('PARITY t=' + FloatToStr(GetGameTime()) + ' n0=' + IntToStr(n0) + ' n1=' + IntToStr(n1) + ' hp0=' + IntToStr(hp0) + ' hp1=' + IntToStr(hp1) + ' x0=' + FloatToStr(x0) + ' x1=' + FloatToStr(x1));
      [*] = ;Log('PARITY pos t=' + FloatToStr(GetGameTime()) + ' s=0 ' + pos0);
      [*] = ;Log('PARITY pos t=' + FloatToStr(GetGameTime()) + ' s=1 ' + pos1);
   struct.end
section.end
