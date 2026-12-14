      [*] = ;// Flood the empty editor map before building topology or spawning ships.
      [*] = ;var seaX, seaZ : Integer;
      [*] = ;for seaZ := -(GetMapHeight div 2) to (GetMapHeight div 2) - 1 do
      [*] = ;   for seaX := -(GetMapWidth div 2) to (GetMapWidth div 2) - 1 do
      [*] = ;   begin
      [*] = ;      SetHeightData(seaX, seaZ, -2);
      [*] = ;      MapDrawCollision(seaX + 0.5, seaZ + 0.5, gc_collisiontag_water, 2, True);
      [*] = ;   end;
      [*] = ;WaterFieldsClear;
      [*] = ;WaterFieldAdd('ParitySea', -GetMapWidth/2, -GetMapHeight/2, GetMapWidth/2, GetMapHeight/2, -0.5);
      [*] = ;TerrainUpdate(True, False);
      [*] = ;Log('PARITY sea collision=' + IntToStr(GetMapCollisionTag(0, 0, False)));
