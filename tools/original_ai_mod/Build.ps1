[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $GameFolder,
    [string] $OutputFolder
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $OutputFolder) { $OutputFolder = Join-Path $PSScriptRoot 'output' }

# Latin-1 round-trips the game's script bytes, including legacy comments.
$byteEncoding = [Text.Encoding]::GetEncoding(28591)
$gameRoot = (Resolve-Path -LiteralPath $GameFolder).ProviderPath
$modRoot = Join-Path ([IO.Path]::GetFullPath($OutputFolder)) 'SkirmishAI'
$scriptPath = 'data/scripts/units/global.inc'
$economicPath = Join-Path $scriptPath 'progresseconomicai.inc'
$warPath = Join-Path $scriptPath 'progresswarai.inc'
$enabledCondition = '_net_IsOffline and (not _net_IsReplay) and (not gScenario.bactive)'

function Edit-Once([string] $Source, [string] $Anchor, [string] $Replacement) {
    $Anchor = $Anchor.Replace("`r`n", "`n").TrimEnd("`n")
    $start = $Source.IndexOf($Anchor, [StringComparison]::Ordinal)
    if ($start -lt 0 -or $Source.IndexOf($Anchor, $start + $Anchor.Length, [StringComparison]::Ordinal) -ge 0) {
        $summary = ($Anchor -split "`n")[0].Trim()
        throw "Unsupported Cossacks 3 scripts. Expected exactly one '$summary' hook. Start from the stock Steam build 3154226 scripts."
    }
    $Replacement = $Replacement.Replace("`r`n", "`n").TrimEnd("`n")
    return $Source.Remove($start, $Anchor.Length).Insert($start, $Replacement)
}

function ConvertTo-Include([string] $Code) {
    $lines = $Code.Replace("`r`n", "`n").TrimEnd("`n") -split "`n"
    return (($lines | ForEach-Object { '      [*] = ;' + $_ }) -join "`n")
}

function Add-Before([string] $Source, [string] $Anchor, [string] $Code) {
    return Edit-Once $Source $Anchor ((ConvertTo-Include $Code) + "`n" + $Anchor)
}

$stockEconomic = $byteEncoding.GetString([IO.File]::ReadAllBytes((Join-Path $gameRoot $economicPath)))
$stockWar = $byteEncoding.GetString([IO.File]::ReadAllBytes((Join-Path $gameRoot $warPath)))
$economic = $stockEconomic.Replace("`r`n", "`n")
$war = $stockWar.Replace("`r`n", "`n")

$helpers = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'economy.dws'))
$economic = Add-Before $economic '      [*] = ;var bWaterScenario : Boolean;' (
    "var SkirmishAiEnabled : Boolean = bai and ($enabledCondition);`n`n" + $helpers
)

# A port candidate must face usable water for the naval opening. Keep this check
# in the native shore search so its normal placement retries can move downshore.
$economic = Add-Before $economic @'
      [*] = ;               iRes := iCheck;
      [*] = ;               jRes := jCheck;
'@ @'
               if SkirmishAiEnabled and SkirmishAiSeaMap then
               begin
                  var shoreX, shoreZ : Float;
                  _misc_ColGridIndicesToPos(iCheck, jCheck, shoreX, shoreZ);
                  if not SkirmishAiOpenShore(shoreX+0.25, shoreZ+0.25) then
                  exit;
               end;
'@

# Wrap the stock naval orders so AI outside an offline skirmish uses its usual plan.
$economic = Add-Before $economic @'
      [*] = ;      if (not gScenario.bactive) or (bWaterScenario) then // to stop ai from building ports on scenario maps cause it is bad idea
'@ @'
      if SkirmishAiEnabled and SkirmishAiSeaMap then
      begin
         var fleetSize : Integer = _ai_GetUnitCount(plind, cid, gc_ai_unit_yacht)
            + _ai_GetUnitCount(plind, cid, gc_ai_unit_galley)
            + _ai_GetUnitCount(plind, cid, gc_ai_unit_frigate)
            + _ai_GetUnitCount(plind, cid, gc_ai_unit_lineship);
         if (centercount >= 1) and (_ai_GetUnitCount(plind, cid, gc_ai_unit_market) > 0)
         and ((_ai_GetUnitCount(plind, cid, gc_ai_unit_ba17) > 0) or (_ai_GetUnitCount(plind, cid, gc_ai_unit_ba18) > 0)) then
         begin
            var portGoal : Integer = 1;
            if (fleetSize >= 4) and (artdepo >= 2) then
            portGoal := 2;
            _ai_TryUnit(plind, cid, gc_ai_unit_port, portGoal, false);
         end;
         if port > 0 then
         begin
            if artdepo = 0 then
            _ai_TryUnit(plind, cid, gc_ai_unit_artdepo, 1, false)
            else
            begin
               if fleetSize >= 2 then
               begin
                  if (gMap.settings.gen.terraintype = 3) or (gMap.settings.gen.terraintype = 4) then
                  _ai_TryUnitExt(plind, cid, gc_ai_unit_port, gc_ai_unit_ferry, 1);
                  _ai_TryUnitExt(plind, cid, gc_ai_unit_port, gc_ai_unit_lineship, port-1);
               end;
               _ai_TryUnitExt(plind, cid, gc_ai_unit_port, gc_ai_unit_frigate, port*2);
               _ai_TryUnitExt(plind, cid, gc_ai_unit_port, gc_ai_unit_galley, port*2);
               _ai_TryUnitExt(plind, cid, gc_ai_unit_port, gc_ai_unit_yacht, 2);
            end;
         end;
      end
      else
      begin
'@
$economic = Add-Before $economic @'
      [*] = ;      if (port>0) and _ai_UpgradeIsDoneById(plind, cid, gc_ai_upg_boats) then
'@ @'
      end;
'@

# If the native shore search found no candidate, skip the project this pass.
$economic = Edit-Once $economic @'
      [*] = ;                        gc_ai_unit_port : _ai_GetNewPortPos(plInd, centerX, centerZ, centerX, centerZ, curRad, curInd);
      [*] = ;                     end;
      [*] = ;
      [*] = ;                     gPlayer[plind].aidata.buildprojects[index].SetupBuildingProject(cid, id, sid, centerx, centerz, 0);
      [*] = ;                     gPlayer[plind].aidata.buildprojects[index].curRad := curRad;
      [*] = ;                     gPlayer[plind].aidata.buildprojects[index].curInd := curInd;
'@ (ConvertTo-Include @'
                        gc_ai_unit_port : begin
                           if not _ai_GetNewPortPos(plInd, centerX, centerZ, centerX, centerZ, curRad, curInd) then
                           if SkirmishAiEnabled and SkirmishAiSeaMap then
                           bskip := true;
                        end;
                     end;

                     if not bskip then
                     begin
                        gPlayer[plind].aidata.buildprojects[index].SetupBuildingProject(cid, id, sid, centerx, centerz, 0);
                        gPlayer[plind].aidata.buildprojects[index].curRad := curRad;
                        gPlayer[plind].aidata.buildprojects[index].curInd := curInd;
                     end;
'@)

# Use existing unit ideas, with enough food left for peasants and the opening economy.
$economic = Edit-Once $economic @'
      [*] = ;   if (bprocess) and ((not bai) or _ai_UpgradeIsDoneById(plind, cid, gc_ai_upg_food140)) then
      [*] = ;   _ai_RequestUnitsProduction(plind, cid);
'@ (ConvertTo-Include @'
   if (bprocess) and ((not bai) or _ai_UpgradeIsDoneById(plind, cid, gc_ai_upg_food140)) then
   _ai_RequestUnitsProduction(plind, cid)
   else
   if (bprocess) and SkirmishAiEnabled and (onFood >= 8) and (gPlayer[plind].res[gc_resource_type_food] >= 400) then
   begin
      var firstInfantry : Integer = _ai_GetInf17Unit(plind, cid);
      if cid = cid_ukr then
      firstInfantry := gc_ai_unit_musk17;
      _ai_TryUnitExt(plind, cid, gc_ai_unit_ba17, firstInfantry, 12);
   end;
'@)
$economic = Add-Before $economic '      [*] = ;      if (cid<>cid_ukr) and (_ai_GetUnitCount(plind, cid, gc_ai_unit_academi)>0) then' @'
      if SkirmishAiEnabled and (cid <> cid_alg) and (pikemanCount >= 16) and (pikemanCount < 144) then
      _ai_TryUnitExt(plind, cid, gc_ai_unit_ba17, gc_ai_unit_musk17, Min(8, pikemanCount div 4));

'@
$economic = Add-Before $economic '      [*] = ;   gPlayer[plind].aidata.inittime := GetGameTime;' @'
   if SkirmishAiEnabled then
   Log('SKIRMISH AI active player='+IntToStr(plInd)+' terrain='+IntToStr(gMap.settings.gen.terraintype));
'@

$war = Add-Before $war '      [*] = ;// _ai_ArmyCheckWallAttack' "var SkirmishAiEnabled : Boolean = bai and ($enabledCondition);`n"
$helpers = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'war.dws'))
$war = Add-Before $war '      [*] = ;// _ai_ArmyMakeWaterBattleLink' $helpers
$war = Add-Before $war '      [*] = ;   _ai_TryCreateOfficerSquad(plInd);' @'
   if SkirmishAiEnabled then
   SkirmishAiKeepReserve(plInd);
'@
$war = Edit-Once $war @'
      [*] = ;            if (pArmy1<>nil) and (TArmy(pArmy).fSpec = TArmy(pArmy1).fSpec) and (TArmy(pArmy1).fTopZone >= 0) and _ai_ArmyCanMerge(pArmy1) then
      [*] = ;            begin
      [*] = ;               var dist : Integer = TopologyGetZonesGraphDist(myZone, TArmy(pArmy1).fTopZone, gc_ai_MergeWaterArmyDist);
      [*] = ;               if dist >= 0 then
      [*] = ;               begin
      [*] = ;                  _ai_ArmyJoin(pArmy, pArmy1, true);
      [*] = ;                  exit;
      [*] = ;               end
'@ (ConvertTo-Include @'
            if (pArmy1<>nil) and (TArmy(pArmy1).fTopZone >= 0) and _ai_ArmyCanMerge(pArmy1) then
            if SkirmishAiCanGroupShips(pArmy, pArmy1) then
            begin
               var mergeDistance : Integer = gc_ai_MergeWaterArmyDist;
               if SkirmishAiEnabled then
               mergeDistance := 8;
               var dist : Integer = TopologyGetZonesGraphDist(myZone, TArmy(pArmy1).fTopZone, mergeDistance);
               if SkirmishAiEnabled and (myZone = TArmy(pArmy1).fTopZone) then
               dist := 0;
               if dist >= 0 then
               begin
                  var beforeJoin : Integer = TArmy(pArmy).fSquadList.GetCount;
                  _ai_ArmyJoin(pArmy, pArmy1, true);
                  var afterJoin : Integer = TArmy(pArmy).fSquadList.GetCount;
                  if SkirmishAiEnabled and (afterJoin > beforeJoin) then
                  Log('SKIRMISH AI fleet grouped player='+IntToStr(plInd)+' ships='+IntToStr(afterJoin));
                  exit;
               end
'@)
$war = Add-Before $war @'
      [*] = ;      if destZone < 0 then
      [*] = ;      _ai_ArmyClearOrder(pArmy)
'@ @'
      if (destZone < 0) and SkirmishAiEnabled then
      destZone := SkirmishAiFleetStation(plInd, myZone);

'@

# Prepare both patches before writing anything. A failed hook leaves the source
# and any previous output alone. Keep each file's original line ending style.
$files = @(
    @{ Path = $economicPath; Patched = $economic; Original = $stockEconomic },
    @{ Path = $warPath; Patched = $war; Original = $stockWar }
)
foreach ($file in $files) {
    $destination = Join-Path $modRoot $file.Path
    if ([IO.Path]::GetFullPath($destination).Equals([IO.Path]::GetFullPath((Join-Path $gameRoot $file.Path)), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Choose an output folder separate from the stock scripts.'
    }
    [IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
    $scriptText = $file.Patched
    if ($file.Original.Contains("`r`n")) { $scriptText = $scriptText.Replace("`n", "`r`n") }
    [IO.File]::WriteAllBytes($destination, $byteEncoding.GetBytes($scriptText))
}

Write-Output $modRoot
