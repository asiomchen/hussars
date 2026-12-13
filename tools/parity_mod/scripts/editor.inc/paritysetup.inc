section.begin
   Name = ParitySetup
   Code : struct.begin
      [*] = ;// Hussars parity: stand up one battle scenario from the same settings string the CSV uses.
      [*] = ;//   a=100 pikeman;b=100 musketeer;nation=eng;gap=20
      [*] = ;// Side A (player 0) stands gap/2 tiles to the left of the origin facing right, side B (player 1) to the right.
      [*] = ;// Built on CreateUnits (scripts\editor.inc\createunits.inc). UNVERIFIED on Windows: see tools/parity_mod/README.md.
      [*] = ;var settings : String = 'a=100 pikeman;b=100 musketeer;nation=eng;gap=20';
      [*] = ;EditorFormClear('ParitySetup');
      [*] = ;AddEditorFormInput('settings', 'settings', settings);
      [*] = ;if (EditorFormExecute) then settings := GetEditorFormValue('settings') else exit;
      [*] = ;
      [*] = ;function Setting(const key, fallback : String) : String;
      [*] = ;begin
      [*] = ;   Result := fallback;
      [*] = ;   var from : Integer = Pos(key + '=', ';' + settings + ';');
      [*] = ;   if (from = 0) then exit;
      [*] = ;   var rest : String = Copy(';' + settings + ';', from + Length(key) + 1, 1000);
      [*] = ;   Result := Copy(rest, 1, Pos(';', rest) - 1);
      [*] = ;end;
      [*] = ;
      [*] = ;procedure Spawn(side : Integer; const spec, csid : String; gap : Float);
      [*] = ;begin
      [*] = ;   var sp : Integer = Pos(' ', spec);
      [*] = ;   var count : Integer = StrToInt(Copy(spec, 1, sp - 1));
      [*] = ;   var sid : String = Copy(spec, sp + 1, 100);
      [*] = ;   var cid : Integer = _country_GetIDBySID(csid);
      [*] = ;   while (GetPlayerHandleByIndex(side) = 0) do _player_AddGamePlayer;
      [*] = ;   var plHnd : Integer = GetPlayerHandleByIndex(side);
      [*] = ;   var dir : Float = -1; if (side = 1) then dir := 1;
      [*] = ;   var i : Integer;
      [*] = ;   for i := 0 to count - 1 do
      [*] = ;   begin
      [*] = ;      // ten wide, 0.6 tiles apart, like hussars-headless battle
      [*] = ;      var posx : Float = dir * (gap / 2 + (i div 10) * 0.6);
      [*] = ;      var posz : Float = ((i mod 10) - 4.5) * 0.6;
      [*] = ;      var parg : Pointer = StateMachineGetArgDataByInd(GetPlayerStateMachineHandle(plHnd), gc_argplayer_plr);
      [*] = ;      TPlayerArgs(parg).fposx := posx;
      [*] = ;      TPlayerArgs(parg).fposz := posz;
      [*] = ;      TPlayerArgs(parg).fracename := gc_racename_units;
      [*] = ;      TPlayerArgs(parg).fbasename := sid;
      [*] = ;      TPlayerArgs(parg).fcid := -cid;
      [*] = ;      PlayerExecuteStateByHandle(plHnd, 'WriteNew');
      [*] = ;   end;
      [*] = ;end;
      [*] = ;
      [*] = ;var gap : Float = StrToFloat(Setting('gap', '20'));
      [*] = ;var nation : String = Setting('nation', 'eng');
      [*] = ;Spawn(0, Setting('a', '100 pikeman'), nation, gap);
      [*] = ;Spawn(1, Setting('b', '100 musketeer'), nation, gap);
      [*] = ;_unit_IdleGridResetUnits;
      [*] = ;Log('PARITY setup ' + settings + ' t=' + FloatToStr(GetGameTime()));
      [*] = ;// TODO(windows): collect the unit handles of each side, then give the attack-move order the headless runner gives:
      [*] = ;//   _player_OrderUnitsToAttackPoint(GetPlayerHandleByIndex(0), listA, +gap, 0, True);
      [*] = ;//   _player_OrderUnitsToAttackPoint(GetPlayerHandleByIndex(1), listB, -gap, 0, True);
      [*] = ;// and start the once-a-second ParityLog (a timer or the cadencer). Until then run ParityLog by hand.
   struct.end
section.end
