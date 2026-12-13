section.begin
   Name = ParitySetup
   Code : struct.begin
      [*] = ;// Hussars parity: stand up one battle scenario from the same settings string the CSV uses.
      [*] = ;//   a=100 pikeman;b=100 musketeer;nation=eng;gap=20
      [*] = ;// Side A (player 0) stands gap/2 tiles to the left of the origin, side B (player 1) to the right.
      [*] = ;// Built on CreateUnits (scripts\editor.inc\createunits.inc). Flat code only: nested routines did not compile.
      [*] = ;var settings : String = 'a=100 pikeman;b=100 musketeer;nation=eng;gap=20';
      [*] = ;EditorFormClear('ParitySetup');
      [*] = ;AddEditorFormInput('settings', 'settings', settings);
      [*] = ;if (EditorFormExecute) then settings := GetEditorFormValue('settings') else exit;
      [*] = ;
      [*] = ;// GetDelimiterString* also splits on spaces, so the settings are cut with StrPos and SubStr.
      [*] = ;var specA : String = '100 pikeman';
      [*] = ;var specB : String = '100 musketeer';
      [*] = ;var nation : String = 'eng';
      [*] = ;var gap : Float = 20;
      [*] = ;var volleyOn : Integer = 0;
      [*] = ;var rest : String = settings + ';';
      [*] = ;while (StrLength(rest) > 0) do
      [*] = ;begin
      [*] = ;   var semipos : Integer = StrPos(';', rest);
      [*] = ;   var item : String = SubStr(rest, 1, semipos - 1);
      [*] = ;   rest := SubStr(rest, semipos + 1, StrLength(rest) - semipos);
      [*] = ;   var eqpos : Integer = StrPos('=', item);
      [*] = ;   if (eqpos = 0) then continue;
      [*] = ;   var key : String = SubStr(item, 1, eqpos - 1);
      [*] = ;   var sv : String = SubStr(item, eqpos + 1, 200);
      [*] = ;   if (key = 'a') then specA := sv;
      [*] = ;   if (key = 'b') then specB := sv;
      [*] = ;   if (key = 'nation') then nation := sv;
      [*] = ;   if (key = 'gap') then gap := StrToFloat(sv);
      [*] = ;   if (key = 'mode') and (sv = 'volley') then volleyOn := 1;
      [*] = ;end;
      [*] = ;Log('PARITY parsed a=[' + specA + '] b=[' + specB + '] nation=' + nation + ' gap=' + FloatToStr(gap));
      [*] = ;
      [*] = ;// The editor starts without the service player that processes movement paths.
      [*] = ;var slot : Integer;
      [*] = ;for slot := 0 to gc_MaxPlayerCount - 1 do
      [*] = ;   if (GetPlayerHandleByIndex(slot) = 0) then _player_AddGamePlayer;
      [*] = ;if (GetPlayerHandleByName(gc_racename_progress) = 0) then
      [*] = ;begin
      [*] = ;   _player_AddServicePlayers;
      [*] = ;   var progressPlayer : Integer = GetPlayerHandleByName(gc_racename_progress);
      [*] = ;   if (progressPlayer = 0) then
      [*] = ;   begin
      [*] = ;      Log('PARITY setup failed: movement service player unavailable');
      [*] = ;      exit;
      [*] = ;   end;
      [*] = ;   PlayerExecuteStateByHandle(progressPlayer, 'Initial');
      [*] = ;end;
      [*] = ;gbool_editor_peacemode := False;
      [*] = ;gbool_peacemode := False;
      [*] = ;var cid : Integer = _country_GetIDBySID(nation);
      [*] = ;var side : Integer;
      [*] = ;for side := 0 to 1 do
      [*] = ;begin
      [*] = ;   var spec : String = specA;
      [*] = ;   if (side = 1) then spec := specB;
      [*] = ;   var sppos : Integer = StrPos(' ', spec);
      [*] = ;   var count : Integer = StrToInt(SubStr(spec, 1, sppos - 1));
      [*] = ;   var sid : String = SubStr(spec, sppos + 1, 100);
      [*] = ;   var plHnd : Integer = GetPlayerHandleByIndex(side);
      [*] = ;   gPlayer[side].bexists := True;
      [*] = ;   gPlayer[side].enemyplmask := 1 shl (1 - side);
      [*] = ;   AddPlayerEnemyPlayerByHandle(plHnd, GetPlayerHandleByIndex(1 - side));
      [*] = ;   var resource : Integer;
      [*] = ;   for resource := 0 to gc_ResCount - 1 do _res_SetResToPlayerByIndex(side, resource, 1000000);
      [*] = ;   var dir : Float = -1;
      [*] = ;   if (side = 1) then dir := 1;
      [*] = ;   var k : Integer;
      [*] = ;   for k := 0 to count - 1 do
      [*] = ;   begin
      [*] = ;      // ten wide, 0.6 tiles apart, like hussars-headless battle
      [*] = ;      var posx : Float = dir * (gap / 2 + (k div 10) * 0.6);
      [*] = ;      var posz : Float = ((k mod 10) - 4.5) * 0.6;
      [*] = ;      var parg : Pointer = StateMachineGetArgDataByInd(GetPlayerStateMachineHandle(plHnd), gc_argplayer_plr);
      [*] = ;      TPlayerArgs(parg).fposx := posx;
      [*] = ;      TPlayerArgs(parg).fposz := posz;
      [*] = ;      TPlayerArgs(parg).fracename := gc_racename_units;
      [*] = ;      TPlayerArgs(parg).fbasename := sid;
      [*] = ;      TPlayerArgs(parg).fcid := -cid;
      [*] = ;      PlayerExecuteStateByHandle(plHnd, 'WriteNew');
      [*] = ;   end;
      [*] = ;   Log('PARITY spawned side ' + IntToStr(side) + ': ' + IntToStr(count) + ' ' + sid);
      [*] = ;end;
      [*] = ;_control_MoveCameraToPosition(0, 0, 0, True);
      [*] = ;var hzcx, hzcy, hzcz : Float;
      [*] = ;GetCameraTargetPosition(hzcx, hzcy, hzcz);
      [*] = ;Log('PARITY camera x=' + FloatToStr(hzcx) + ' y=' + FloatToStr(hzcy) + ' z=' + FloatToStr(hzcz));
      [*] = ;_unit_IdleGridResetUnits;
      [*] = ;// What the game does after loading a map (data\scripts\common.inc\onloadfull.inc), which the editor's empty map skips.
      [*] = ;_misc_UpdateTopologyZoneSizeToMapSize(True);
      [*] = ;_misc_SetUseCollision(True);
      [*] = ;_misc_ResetProgressPlayer;
      [*] = ;Log('PARITY onload steps done');
      [*] = ;Log('PARITY map ' + IntToStr(GetMapWidth) + 'x' + IntToStr(GetMapHeight));
      [*] = ;// Collect every body near the middle, then send each side across: search for enemies on, walk to the other side.
      [*] = ;gIntegerList.Clear;
      [*] = ;_misc_MakeListObjectsInRadius(0, 0, gap + 30, True, (1 shl gc_obj_material_body) or (1 shl gc_obj_material_iron), 0, False, gIntegerList);
      [*] = ;var facingA : Float = 0;
      [*] = ;var facingB : Float = 0;
      [*] = ;// mode=volley: side B stands passive, side A's gun is ordered after the loop to attack the B man at row 5, first column
      [*] = ;// (gap/2 + 3 tiles ahead, 2.7 to the side), like the Volley scenario of hussars-headless. Few locals: the script compiler refuses more.
      [*] = ;var volleyTarget : Integer = 0;
      [*] = ;var gunHnd : Integer = 0;
      [*] = ;var ordered : Integer = 0;
      [*] = ;var u : Integer;
      [*] = ;for u := 0 to gIntegerList.GetCount - 1 do
      [*] = ;begin
      [*] = ;   var hnd : Integer = gIntegerList.Get(u);
      [*] = ;   var pobj : Pointer = _unit_GetTObj(hnd);
      [*] = ;   if (pobj <> nil) and ((TObj(pobj).pl = 0) or (TObj(pobj).pl = 1)) then
      [*] = ;   begin
      [*] = ;      TObj(pobj).bstandground := False;
      [*] = ;      TObj(pobj).bsearchenemy := True;
      [*] = ;      var tx : Float = gap;
      [*] = ;      var dirx : Float = 1;
      [*] = ;      if (TObj(pobj).pl = 1) then
      [*] = ;      begin
      [*] = ;         tx := -gap;
      [*] = ;         dirx := -1;
      [*] = ;      end;
      [*] = ;      var oldx : Float = GetGameObjectTransformedVirtualDirectionXByHandle(hnd);
      [*] = ;      var oldz : Float = GetGameObjectTransformedVirtualDirectionZByHandle(hnd);
      [*] = ;      var turn : Float = VectorAngle(dirx, 0, 0, oldx, 0, oldz);
      [*] = ;      if (dirx * oldz > 0) then turn := -turn;
      [*] = ;      if (turn <> 0) then GameObjectVirtualTurnByHandle(hnd, turn);
      [*] = ;      var facing : Float = GetGameObjectTransformedVirtualDirectionXByHandle(hnd);
      [*] = ;      if (TObj(pobj).pl = 0) then facingA := facingA + facing else facingB := facingB + facing;
      [*] = ;      if (volleyOn = 1) and (TObj(pobj).pl = 1) then TObj(pobj).bsearchenemy := False;
      [*] = ;      if (volleyOn = 1) and (TObj(pobj).pl = 1) then TObj(pobj).bstandground := True;
      [*] = ;      if (volleyOn = 1) and (TObj(pobj).pl = 0) then gunHnd := hnd;
      [*] = ;      if (volleyOn = 1) and (TObj(pobj).pl = 1) and (Abs(GetGameObjectPositionXByHandle(hnd) - gap / 2 - 3) < 0.25) and (Abs(GetGameObjectPositionZByHandle(hnd) + 2.7) < 0.25) then volleyTarget := hnd;
      [*] = ;      if not (volleyOn = 1) then _unit_OrderMove(hnd, tx, 0, dirx, 0, gc_obj_order_move_mode_attack, True);
      [*] = ;      ordered := ordered + 1;
      [*] = ;   end;
      [*] = ;end;
      [*] = ;if (volleyOn = 1) then _unit_OrderAttack(gunHnd, volleyTarget, True, True, True);
      [*] = ;Log('PARITY facing sums x0=' + FloatToStr(facingA) + ' x1=' + FloatToStr(facingB));
      [*] = ;Log('PARITY setup done t=' + FloatToStr(GetGameTime()) + ' found=' + IntToStr(gIntegerList.GetCount) + ' ordered=' + IntToStr(ordered));
      [*] = ;Log('PARITY pause=' + BoolToStr(GetProgressingPauseMode));
      [*] = ;SetProgressingPauseMode(False);
      [*] = ;// Run ParityLog by hand (or about once a second) to follow the fight.
   struct.end
section.end
