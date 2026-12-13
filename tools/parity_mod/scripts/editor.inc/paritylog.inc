section.begin
   Name = ParityLog
   Code : struct.begin
      [*] = ;// Hussars parity: write one snapshot line to the game log. Run once a second and at the end of a scenario.
      [*] = ;//   PARITY t=<game seconds> p0_units=.. p1_units=.. p0_hp=.. p1_hp=.. res0=food,wood,stone,gold,iron,coal res1=...
      [*] = ;// tests/parity/README.md says how a log becomes a CSV row. UNVERIFIED on Windows.
      [*] = ;var line : String = 'PARITY t=' + FloatToStr(GetGameTime());
      [*] = ;var pl : Integer;
      [*] = ;for pl := 0 to 1 do
      [*] = ;begin
      [*] = ;   line := line + ' p' + IntToStr(pl) + '_units=' + IntToStr(gPlayer[pl].unitcount);
      [*] = ;end;
      [*] = ;for pl := 0 to 1 do
      [*] = ;begin
      [*] = ;   line := line + ' res' + IntToStr(pl) + '=';
      [*] = ;   var r : Integer;
      [*] = ;   for r := 1 to 6 do
      [*] = ;   begin
      [*] = ;      if (r > 1) then line := line + ',';
      [*] = ;      line := line + IntToStr(gPlayer[pl].res[r]);
      [*] = ;   end;
      [*] = ;end;
      [*] = ;// TODO(windows): hit points of every living unit per player (TObj.hp). The unit list is not in gPlayer: walk the
      [*] = ;// map's game objects (GetGameObjectCountChildByHandle / GetGameObjectGOHandleChildByHandle) and _unit_GetTObj(hnd).hp.
      [*] = ;Log(line);
   struct.end
section.end
