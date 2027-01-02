using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Monster preview, movement, sound, attacks and death clouds.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private Dictionary<Vector2Int, DungeonFacing> GetPreviewMinimapMonsterFacings()
  {
    var facings = new Dictionary<Vector2Int, DungeonFacing>();
    foreach (var placement in previewMiniMap.OriginalMonsterFacings)
      facings.Add(placement.Key, placement.Value);

    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data))
      return facings;

    // Live preview placements replace their authored markers when they move or die.
    if (data.dungeonPlacements != null)
      foreach (DosMonsterPlacementRow monster in data.dungeonPlacements)
        if (monster != null && monster.originalLevel == previewDungeonLevel)
          facings.Remove(monster.originalPosition);

    foreach (DosMonsterPlacementRow monster in GetViewEditMonsterPlacements(data))
    {
      if (monster.level != previewDungeonLevel || monster.count <= 0
          || !System.Enum.TryParse(monster.facing, true, out DungeonFacing facing)
          || !System.Enum.IsDefined(typeof(DungeonFacing), facing))
        continue;

      facings[new Vector2Int(monster.x, monster.y)] = facing;
    }

    return facings;
  }

  private DosMonsterPlacementRow FindPreviewMonsterAt(int x, int y)
  {
    return FindPreviewMonsterAt(previewDungeonLevel, x, y);
  }

  private DosMonsterPlacementRow FindPreviewMonsterAt(int level, int x, int y)
  {
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)) return null;
    foreach (DosMonsterPlacementRow item in GetViewEditMonsterPlacements(data))
      if (item != null && item.count > 0 && item.level == level
          && item.x == x && item.y == y)
        return item;
    return null;
  }

  // Exact two export quantizations of the same original 3-bit RGB palette.
  // Do not use nearest-colour recovery or PNG palette slot numbers (the PNG
  // exporter reordered entries). Ambiguous or unknown colours have no DOS index.
  private static bool TryGetMonsterSourcePaletteIndex(Color32 pixel, out int index)
  {
    index = -1;
    Color32[] palette = DungeonViewportLightPalettes[0];
    for (int i = 0; i < palette.Length; i++)
    {
      Color32 c = palette[i];
      bool exact = pixel.r == c.r && pixel.g == c.g && pixel.b == c.b;
      bool truncated = pixel.r == ((c.r * 7 + 127) / 255) * 255 / 7
          && pixel.g == ((c.g * 7 + 127) / 255) * 255 / 7
          && pixel.b == ((c.b * 7 + 127) / 255) * 255 / 7;
      if (!exact && !truncated) continue;
      if (index >= 0) return false;
      index = i;
    }
    return index >= 0;
  }

  // Preflight the whole image before drawing, so a missing mapping cannot
  // leave a partially rendered creature. Palette validation is distance-local:
  // an unsupported distant palette never disables native F1 rendering.
  private bool TryRemapDosMonsterDistance(DosMonsterPreviewRoot data,
      DosMonsterDescriptorRow descriptor, int depth, DosMonsterArtworkRow artwork, Color32[] source)
  {
    string path = artwork.path;
    DosMonsterDistancePaletteRow row = data.distancePalettes == null ? null
        : System.Array.Find(data.distancePalettes, r => r != null && r.level == previewDungeonLevel);
    int[] map = row == null ? null : (depth == 2 ? row.medium : row.far);
    if (map == null || map.Length != 16 || System.Array.Exists(map, v => v < 0 || v > 15))
    {
      ReportDosMonsterPreview("missing verified distance palette for level " + previewDungeonLevel);
      return false;
    }
    // Levels without creature palette overrides use schemes 8 and 12, which
    // match slots 9 and 10 of the project's six lighting palettes.
    bool supportsSpecialColors = row.usesDefaultSpecialColors;
    if (!supportsSpecialColors && descriptor.specialColors != 0)
    {
      ReportDosMonsterPreview("unverified special monster palette for " + path);
      return false;
    }
    int transparent = map[descriptor.transparencyIndex];
    Color32[] palette = DungeonViewportLightPalettes[0];
    for (int i = 0; i < source.Length; i++)
    {
      Color32 pixel = source[i];
      if (pixel.a == 0) continue;
      // Recolored artwork can contain RGB values outside the base DOS palette.
      // Keep those colors and apply the DOS map to exact palette matches.
      if (!TryGetMonsterSourcePaletteIndex(pixel, out int index))
        continue;
      if (!supportsSpecialColors && (index == 9 || index == 10))
      {
        ReportDosMonsterPreview("unverified native monster palette index: " + path);
        return false;
      }
      int mapped = map[index];
      if (mapped == transparent) { source[i] = new Color32(0, 0, 0, 0); continue; }
      if (!supportsSpecialColors && (mapped == 9 || mapped == 10))
      {
        ReportDosMonsterPreview("unverified dynamic monster palette colour: " + path);
        return false;
      }
      // Emit the canonical project palette so existing dungeon lighting can
      // operate on the mapped index in the normal post-composition pass.
      source[i] = palette[mapped];
    }
    return true;
  }

  private bool TryGetDosMonsterOffset(string key, out Vector2Int offset)
  {
    offset = Vector2Int.zero;
    if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore data)) return false;
    bool found = false;
    foreach (var entry in data.offsets)
    {
      if (entry == null || !string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase)) continue;
      if (found) { ReportDosMonsterPreview("duplicate calibration key " + key); return false; }
      found = true;
      offset = new Vector2Int(entry.dx, entry.dy);
    }
    if (dosMonsterOffsetDrafts.TryGetValue(key, out Vector2Int draft)) offset = draft;
    return true;
  }

  private void ReportDosMonsterPreview(string message)
  {
    dosMonsterPreviewStatus = "M4: " + message;
    if (dosMonsterPreviewDiagnostics.Add(message))
      LogMissingArtworkCyan("DOS MONSTER M4: " + message);
  }

  private static DosMonsterPlacementRow[] LoadDungeonMonsterPlacements()
  {
    var database = JsonUtility.FromJson<DungeonFeatureEditor.FloorItemPlacementDatabase>(
        File.ReadAllText(DungeonFeaturePlacementsPath));
    if (database?.placements == null)
      throw new InvalidDataException("missing dungeon creature placements");

    var monsters = new List<DosMonsterPlacementRow>();
    foreach (var entry in database.placements)
    {
      if (entry == null || entry.recordType != "Creature" || entry.level < 1
          || entry.level >= PreviewLevelMapPaths.Length || entry.thing == null
          || entry.thing.Count < 0 || entry.thing.Count > 3)
        continue;

      var thing = entry.thing;
      monsters.Add(new DosMonsterPlacementRow
      {
        name = DungeonFeatureEditor.GetMonsterMapName(thing.Type),
        level = entry.level,
        x = entry.localX,
        y = entry.localY,
        type = thing.Type,
        facing = ((DungeonFacing)(thing.Direction & 3)).ToString(),
        count = thing.Count + 1,
        cells = thing.Cells,
        health = thing.Health,
        originalLevel = entry.level,
        originalPosition = new Vector2Int(entry.localX, entry.localY)
      });
    }
    return monsters.ToArray();
  }

  // The creatures as they are now, kept while the monster data is read again.
  // Only Monster Reset returns to the dungeon's own groups (owner 2027-01-02).
  [System.NonSerialized] private DosMonsterPlacementRow[] keptDungeonMonsters;

  private void KeepDungeonMonsters()
  {
    if (dosMonsterPreviewData?.dungeonPlacements != null)
      keptDungeonMonsters = dosMonsterPreviewData.dungeonPlacements;
  }

  private bool TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)
  {
    data = null;
    try
    {
      if (!File.Exists(DosMonsterPreviewDataPath))
      {
        dosMonsterPreviewData = null;
        ReportDosMonsterPreview("missing " + DosMonsterPreviewDataPath + "; not drawn (no fallback)");
        return false;
      }
      System.DateTime stamp = File.GetLastWriteTimeUtc(DosMonsterPreviewDataPath);
      if (dosMonsterPreviewData == null || stamp != dosMonsterPreviewWriteTime)
      {
        KeepDungeonMonsters();
        dosMonsterPreviewData = null;
        DosMonsterPreviewRoot parsed = JsonUtility.FromJson<DosMonsterPreviewRoot>(File.ReadAllText(DosMonsterPreviewDataPath));
        if (parsed == null || (parsed.schemaVersion != 2 && parsed.schemaVersion != 3) || parsed.geometry == null
            || parsed.descriptors == null || parsed.types == null || parsed.artwork == null
            || parsed.placements == null || parsed.groupStride <= 0 || parsed.viewStride <= 0
            || parsed.mediumScale <= 0 || parsed.mediumScale >= 32)
        {
          ReportDosMonsterPreview("invalid original descriptor/geometry/placement data; not drawn (no fallback)");
          return false;
        }
        parsed.dungeonPlacements = keptDungeonMonsters ?? LoadDungeonMonsterPlacements();
        pendingStairPursuers.Clear();
        dosMonsterPreviewData = parsed;
        dosMonsterPreviewWriteTime = stamp;
      }
      data = dosMonsterPreviewData;
      return true;
    }
    catch (System.Exception ex)
    {
      dosMonsterPreviewData = null;
      ReportDosMonsterPreview("data read failed: " + ex.Message + "; not drawn (no fallback)");
      return false;
    }
  }

  private bool HasViewEditMonsterPlacements()
  {
    return dosMonsterPreviewData != null
        && (monsterTestEnabled
            || (dosMonsterPreviewData.dungeonPlacements != null
                && System.Array.Exists(dosMonsterPreviewData.dungeonPlacements,
                    item => item != null && item.level == previewDungeonLevel)));
  }

  private IEnumerable<DosMonsterPlacementRow> GetViewEditMonsterPlacements(DosMonsterPreviewRoot data)
  {
    if (data.dungeonPlacements != null)
      foreach (DosMonsterPlacementRow item in data.dungeonPlacements)
        if (item != null && !item.defeated) yield return item;

    if (monsterTestEnabled)
      foreach (DosMonsterPlacementRow item in data.placements)
        if (item != null && !item.defeated) yield return item;
  }

  private void ResetDosMonsterPreview()
  {
    previewPartyFootsteps.Clear();
    pendingStairPursuers.Clear();
    monsterDeathClouds.Clear();
    KeepDungeonMonsters();
    dosMonsterPreviewData = null;
    DosMonsterBehaviourPreview.Reset();
  }

  private bool IsMonsterSightTileOpen(int x, int y)
  {
    if (!PreviewTileIsOpen(x, y)) return false;
    if (previewMiniMap.GetTile(x, y).SourceType != DungeonSourceTileType.Door) return true;
    return previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door)
        && !door.IsMoving && (door.CurrentState == 0 || door.CurrentState == 5);
  }

  private bool CanMonsterSeeThroughTile(int x, int y)
  {
    if (IsMonsterSightTileOpen(x, y)) return true;
    // DOS door set 0 carries the creature see-through flag (0x100).
    return PreviewTileIsOpen(x, y)
        && previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door)
        && door.GraphicSet == 0 && door.CurrentState >= 0 && door.CurrentState <= 4;
  }

  private bool HasMonsterLineOfSight(int x, int y, int dx, int dy)
  {
    int width = Mathf.Abs(dx), height = Mathf.Abs(dy);
    int stepX = System.Math.Sign(dx), stepY = System.Math.Sign(dy);
    int crossedX = 0, crossedY = 0;
    while (crossedX < width || crossedY < height)
    {
      // Compare the next vertical and horizontal grid crossings.
      int compare = (2 * crossedX + 1) * height - (2 * crossedY + 1) * width;
      if (compare == 0
          && (!CanMonsterSeeThroughTile(x + stepX, y) || !CanMonsterSeeThroughTile(x, y + stepY)))
        return false;
      if (compare <= 0) { x += stepX; crossedX++; }
      if (compare >= 0) { y += stepY; crossedY++; }
      if (!CanMonsterSeeThroughTile(x, y)) return false;
    }
    return true;
  }

  private bool CanPreviewMonsterEnter(int x, int y)
  {
    if ((x == previewX && y == previewY) || !IsMonsterSightTileOpen(x, y)
        || FindPreviewMonsterAt(x, y) != null)
      return false;
    if (previewMiniMap.TryResolveStairExitFacing(previewX, previewY, out DungeonFacing exitFacing)
        && GetPreviewStairExit(previewX, previewY, exitFacing) == new Vector2Int(x, y))
      return false;
    DungeonSourceTileType tileType = previewMiniMap.GetTile(x, y).SourceType;
    return tileType == DungeonSourceTileType.Floor || tileType == DungeonSourceTileType.Door;
  }

  private MonsterStepResult TryStepPreviewMonster(DosMonsterPlacementRow monster, int dx, int dy, double now)
  {
    if (monster.level != previewDungeonLevel || Mathf.Abs(dx) + Mathf.Abs(dy) != 1)
      return MonsterStepResult.Blocked;
    int x = monster.x + dx, y = monster.y + dy;
    if (!CanPreviewMonsterEnter(x, y)
        || !System.Enum.TryParse(monster.facing, true, out DungeonFacing facing))
      return MonsterStepResult.Blocked;
    DungeonFacing stepFacing = GetMonsterStepFacing(dx, dy);
    if (facing != stepFacing)
      return TryTurnPreviewMonster(monster, facing, stepFacing, now)
          ? MonsterStepResult.Turned : MonsterStepResult.Blocked;

    DosMonsterBehaviourPreview.ForgetAttack(monster.level, monster.x, monster.y, monster.type);
    monster.x = x;
    monster.y = y;
    monster.facing = facing.ToString();
    monster.nextTurnTime = 0;
    PlayMonsterMovementCue(monster);
    return MonsterStepResult.Moved;
  }

  private bool TryCrushPreviewMonster(Vector2Int tile, DungeonMap.DoorData door)
  {
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(tile.x, tile.y);
    if (monster?.health == null || monster.health.Length < monster.count) return false;

    DosMonsterTypeRow type = System.Array.Find(dosMonsterPreviewData.types, row => row != null && row.type == monster.type);
    if (type == null || type.nonMaterial || door.CurrentState < (door.OpensVertically ? type.doorCrushHeight : 1))
      return false;
    // Owner 2026-12-31: in CodeRed the monster leaves the doorway at once, so
    // the door closes without hurting it.
    if (!type.invincible && aggressiveMonsterAi && !MonsterTuningStore.IsDos(monster.type)
        && MonsterTuningStore.Get(monster.type).doorStays == 0
        && TryLeapFromPreviewDoor(monster))
      return false;
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Wooden_Thud.wav"));
    if (type.invincible) return true;

    int baseDamage = DM.Dungeon.MonsterTuning.DosDoorDamage
        + (aggressiveMonsterAi ? MonsterTuningStore.Get(monster.type).doorDamageBonus : 0);
    int spread = baseDamage / 8 + 1;
    int survivors = 0;
    int survivorCells = 0;
    bool tookDamage = false;
    for (int member = 0; member < monster.count; member++)
    {
      int damage = baseDamage <= 0 ? 0
          : Mathf.Max(0, baseDamage - spread + UnityEngine.Random.Range(0, spread * 2));
      int health = monster.health[member];
      int remaining = health == ushort.MaxValue ? health : health - damage;
      tookDamage |= remaining < health;
      if (remaining <= 0)
      {
        DropPreviewMonsterRemains(monster, member);
        int position = monster.cells == 255 ? dosMonsterPreviewData.centerPosition
            : (((monster.cells >> (2 * member)) & 3) - (int)previewFacing) & 3;
        if (renderedDosLevel == previewDungeonLevel && renderedDosX == previewX
            && renderedDosY == previewY && renderedDosFacing == previewFacing
            && renderedMonsterCloudAnchors.TryGetValue((monster, position), out var anchor))
        {
          SpawnMonsterDeathCloud(anchor);
          lastDoorVisualSignature = null;
        }
        continue;
      }
      monster.health[survivors] = remaining;
      survivorCells |= ((monster.cells >> (2 * member)) & 3) << (2 * survivors);
      survivors++;
    }
    if (monster.cells != 255) monster.cells = survivorCells;
    monster.count = survivors;
    monster.defeated = survivors == 0;
    if (monster.defeated) DropPreviewMonsterCarried(monster);
    monster.retreatFromDoor = survivors > 0 && (tookDamage || monster.retreatFromDoor);
    if (monster.retreatFromDoor) monster.lastDetectedParty = null;
    DosMonsterBehaviourPreview.ForgetAttack(monster.level, monster.x, monster.y, monster.type);
    return true;
  }

  private static DungeonFacing GetMonsterStepFacing(int dx, int dy)
  {
    return dx > 0 ? DungeonFacing.East : dx < 0 ? DungeonFacing.West
        : dy > 0 ? DungeonFacing.South : DungeonFacing.North;
  }

  private bool UpdatePreviewMonsterPursuit(DosMonsterPlacementRow monster, DungeonFacing facing, double now)
  {
    Vector2Int? openPatrolGate = null;
    var monsterTile = new Vector2Int(monster.x, monster.y);
    if (monster.level == monster.originalLevel
        && DosMonsterBehaviourPreview.TryGetRestlessPatrol(monster.type, monster.level, monster.originalPosition,
            out Vector2Int otherTile, out Vector2Int gate, out double secondsPerTick)
        && (monsterTile == monster.originalPosition || monsterTile == otherTile))
    {
      if (!IsMonsterSightTileOpen(gate.x, gate.y))
      {
        monster.lastDetectedParty = null;
        return UpdateRestlessMonsterPatrol(monster, facing, otherTile, secondsPerTick, now);
      }
      openPatrolGate = gate;
    }

    if (monster.stationary
        || !DosMonsterBehaviourPreview.TryGetPursuitSettings(monster.type,
            aggressiveMonsterAi && !MonsterTuningStore.IsDos(monster.type),
            previewDungeonLightStage - 1,
            out int sight, out int scentRange,
            out bool see360, out bool adjacentAwareness, out double delay))
      return false;

    int dx = previewX - monster.x, dy = previewY - monster.y;
    int distance = Mathf.Abs(dx) + Mathf.Abs(dy);
    int forward = facing == DungeonFacing.North ? -dy : facing == DungeonFacing.South ? dy
        : facing == DungeonFacing.East ? dx : -dx;
    int lateral = facing == DungeonFacing.North || facing == DungeonFacing.South ? dx : dy;
    // CSBwin IsItInThisDirection includes the immediately adjacent side tiles.
    bool inSightCone = distance <= sight
        && (see360 || (forward >= 0 && Mathf.Abs(lateral) <= forward + 1));
    // Aggressive monsters can notice the party across a fully open doorway
    // even when the party is beside their current facing.
    bool acrossOpenDoor = adjacentAwareness && distance == 2 && distance <= sight && (dx == 0 || dy == 0)
        && previewMiniMap.TryGetDoorData(monster.x + dx / 2, monster.y + dy / 2, out DungeonMap.DoorData door)
        && !door.IsMoving && door.CurrentState == 0;
    // The restless patrol watches its gate. Once open, it can notice the party
    // down that corridor regardless of the pose shown during the patrol.
    bool acrossPatrolGate = openPatrolGate.HasValue && distance <= sight && (dx == 0 || dy == 0)
        && Mathf.Abs(openPatrolGate.Value.x - monster.x) + Mathf.Abs(openPatrolGate.Value.y - monster.y)
            + Mathf.Abs(previewX - openPatrolGate.Value.x) + Mathf.Abs(previewY - openPatrolGate.Value.y) == distance;
    // Direct scent ignores facing and shares the clear-path check with sight.
    bool detectsParty = distance > 0
        && (inSightCone || distance <= scentRange || (adjacentAwareness && distance == 1) || acrossOpenDoor || acrossPatrolGate)
        && HasMonsterLineOfSight(monster.x, monster.y, dx, dy);

    if (detectsParty)
    {
      if (!monster.lastDetectedParty.HasValue) monster.nextMoveTime = now + delay;
      monster.lastDetectedParty = new Vector2Int(previewX, previewY);
      if (distance == 1)
      {
        monster.nextMoveTime = now + delay;
        DungeonFacing towardParty = GetMonsterStepFacing(dx, dy);
        return TryTurnPreviewMonster(monster, facing, towardParty, now);
      }
    }

    if (now < monster.nextMoveTime) return false;
    if (!monster.lastDetectedParty.HasValue)
    {
      MonsterStepResult footstep = scentRange > 0
          ? TryFollowPreviewPartyFootstep(monster, now) : MonsterStepResult.Blocked;
      // Owner 2027-01-01: an idle screamer wanders about, as in DOS.
      if (footstep == MonsterStepResult.Blocked)
        return monster.type == ScreamerMonsterType && TryWanderPreviewMonster(monster, delay, now);
      monster.nextMoveTime = footstep == MonsterStepResult.Turned ? now : now + delay;
      return true;
    }

    Vector2Int target = monster.lastDetectedParty.Value;
    int targetX = target.x - monster.x, targetY = target.y - monster.y;
    int stepX = System.Math.Sign(targetX), stepY = System.Math.Sign(targetY);
    monster.nextMoveTime = now + delay;
    bool horizontalFirst = Mathf.Abs(targetX) >= Mathf.Abs(targetY);
    MonsterStepResult step = horizontalFirst
        ? TryStepPreviewMonster(monster, stepX, 0, now)
        : TryStepPreviewMonster(monster, 0, stepY, now);
    if (step == MonsterStepResult.Blocked)
      step = horizontalFirst ? TryStepPreviewMonster(monster, 0, stepY, now) : TryStepPreviewMonster(monster, stepX, 0, now);
    if (step == MonsterStepResult.Blocked && (stepX == 0 || stepY == 0) && target.x == previewX && target.y == previewY
        && previewMiniMap.TryGetDoorData(monster.x + stepX, monster.y + stepY, out DungeonMap.DoorData portcullis)
        && portcullis.GraphicSet == 0 && portcullis.CurrentState == 4 && !portcullis.IsMoving
        && HasMonsterLineOfSight(monster.x, monster.y, targetX, targetY))
      step = TryStepPreviewMonster(monster, -stepX, -stepY, now);
    if (step == MonsterStepResult.Turned) monster.nextMoveTime = now;
    if (step == MonsterStepResult.Blocked || (monster.x == target.x && monster.y == target.y))
      monster.lastDetectedParty = null;
    return step != MonsterStepResult.Blocked;
  }

  private const int ScreamerMonsterType = 6;

  // One step in a random open direction after each movement wait.
  private bool TryWanderPreviewMonster(DosMonsterPlacementRow monster, double delay, double now)
  {
    bool firstWait = monster.nextMoveTime <= 0;
    monster.nextMoveTime = now + delay * UnityEngine.Random.Range(0.5f, 1.5f);
    if (firstWait) return false;
    int first = UnityEngine.Random.Range(0, 4);
    for (int i = 0; i < 4; i++)
    {
      int direction = (first + i) & 3; // 0 north, 1 east, 2 south, 3 west
      int dx = direction == 1 ? 1 : direction == 3 ? -1 : 0;
      int dy = direction == 2 ? 1 : direction == 0 ? -1 : 0;
      if (!CanPreviewMonsterEnter(monster.x + dx, monster.y + dy)) continue;
      monster.facing = GetMonsterStepFacing(dx, dy).ToString();
      return TryStepPreviewMonster(monster, dx, dy, now) == MonsterStepResult.Moved;
    }
    return false;
  }

  private bool UpdateRestlessMonsterPatrol(DosMonsterPlacementRow monster, DungeonFacing facing,
      Vector2Int otherTile, double secondsPerTick, double now)
  {
    double NextPatrolDelay() => secondsPerTick * (2 * UnityEngine.Random.Range(6, 18));

    var tile = new Vector2Int(monster.x, monster.y);
    if (now >= monster.nextMoveTime)
    {
      if (monster.nextMoveTime > 0 && (tile == monster.originalPosition || tile == otherTile))
      {
        Vector2Int target = tile == otherTile ? monster.originalPosition : otherTile;
        MonsterStepResult step = TryStepPreviewMonster(monster, target.x - tile.x, target.y - tile.y, now);
        if (step != MonsterStepResult.Blocked)
        {
          monster.nextMoveTime = step == MonsterStepResult.Turned ? now : now + NextPatrolDelay();
          monster.nextRestlessPoseTime = now + NextPatrolDelay();
          return true;
        }
      }
      monster.nextMoveTime = now + NextPatrolDelay();
    }
    if (now < monster.nextRestlessPoseTime) return false;
    monster.nextRestlessPoseTime = now + NextPatrolDelay();
    return TryTurnPreviewMonster(monster, facing, RandomMonsterQuarterTurn(facing), now);
  }

  private static bool TryTurnPreviewMonster(DosMonsterPlacementRow monster, DungeonFacing facing,
      DungeonFacing targetFacing, double now)
  {
    if (facing == targetFacing || !DosMonsterBehaviourPreview.TryGetTurnDelay(out double delay))
      return false;
    int difference = ((int)targetFacing - (int)facing) & 3;
    monster.facing = (difference == 2 ? RandomMonsterQuarterTurn(facing) : targetFacing).ToString();
    monster.nextTurnTime = now + delay;
    return true;
  }

  private static DungeonFacing RandomMonsterQuarterTurn(DungeonFacing facing)
  {
    int step = UnityEngine.Random.Range(0, 2) == 0 ? 1 : -1;
    return (DungeonFacing)(((int)facing + step) & 3);
  }

  private void PlayMonsterMovementCue(DosMonsterPlacementRow monster)
  {
    PlayMonsterPreviewSound(DosMonsterBehaviourPreview.GetMoveSoundPath(monster.type),
        monster.level, monster.x, monster.y, movement: true);
  }

  private void PlayMonsterPreviewSound(string soundPath, int level, int x, int y, bool movement)
  {
    if (level != previewDungeonLevel || string.IsNullOrEmpty(soundPath)) return;
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    bool stereo = settings?.amigaStereoMonsterSound == true;
    bool enhanced = stereo && settings.enhancedDirectionalMonsterSound;
    if (!DosMonsterSound.TryGetGains(soundPath, x - previewX, y - previewY, previewFacing,
        stereo, enhanced, out Vector2 gains, out bool muffleBehind))
    {
      ReportDosMonsterPreview("missing monster sound distance data " + soundPath);
      return;
    }
    if (gains.x == 0 && gains.y == 0)
    {
      return;
    }
    AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(soundPath);
    if (clip == null)
    {
      ReportDosMonsterPreview("missing monster sound " + soundPath);
      return;
    }
    float clipVolume = 1f;
    clip = ResolvePreviewClip(clip, ref clipVolume);
    if (clipVolume <= 0f)
    {
      return;
    }
    gains *= clipVolume;
    AudioClip generated = stereo ? GetStereoPreviewClip(clip, gains, muffleBehind) : null;
    if (stereo && generated == null)
    {
      ReportDosMonsterPreview("unable to read mono samples for monster stereo sound " + soundPath);
      return;
    }
    // Owner 2026-12-18: the hidden AudioSource played silently in Edit Mode (log said
    // isPlaying True, nothing audible). Use the same editor preview player as every
    // other sound. It has no pan, so in stereo (plain and enhanced, owner
    // 2027-01-02) left and right are written into the clip itself.
    float playVolume = Mathf.Clamp01(Mathf.Max(gains.x, gains.y));
    AudioClip toPlay = generated != null
        ? generated
        : GetVolumeAdjustedPreviewClip(clip, playVolume, ref cachedLibraryPreviewClip,
            ref cachedLibraryPreviewVolume, resolveLibraryOverride: false);
    if (toPlay == null) return;
    PlayResolvedEditorPreviewClip(toPlay);
    if (!movement)
    {
      // Diagnostics: what was handed to the preview player, and is it playing now?
      string peak = "n/a";
      try
      {
        float[] data = new float[toPlay.samples * toPlay.channels];
        if (toPlay.GetData(data, 0))
        {
          float max = 0f;
          for (int i = 0; i < data.Length; i++) max = Mathf.Max(max, Mathf.Abs(data[i]));
          peak = max.ToString("0.000");
        }
      }
      catch (System.Exception) { }
      string playing = "unknown";
      try
      {
        System.Type audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        System.Reflection.MethodInfo isPlaying = audioUtil?.GetMethod("IsPreviewClipPlaying",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
        if (isPlaying != null) playing = isPlaying.Invoke(null, null).ToString();
        else playing = "IsPreviewClipPlaying not found";
      }
      catch (System.Exception e) { playing = "error " + e.Message; }
    }
  }

  private static void ApplyLiveMonsterSoundDirection(AudioSource source, AudioLowPassFilter rearFilter,
      Vector2 gains, bool muffleBehind)
  {
    float total = gains.x + gains.y;
    source.panStereo = total > 0f ? (gains.y - gains.x) / total : 0f;
    source.volume = Mathf.Max(gains.x, gains.y);
    rearFilter.enabled = muffleBehind;
  }

  private void StopMonsterPreviewSounds(bool movementOnly = false)
  {
    for (int i = monsterPreviewSounds.Count - 1; i >= 0; i--)
      if (!movementOnly || monsterPreviewSounds[i].movement) ReleaseMonsterPreviewSound(i);
  }

  private void ReleaseMonsterPreviewSound(int index)
  {
    var sound = monsterPreviewSounds[index];
    monsterPreviewSounds.RemoveAt(index);
    if (sound.source != null)
    {
      sound.source.Stop();
      Object.DestroyImmediate(sound.source.gameObject);
    }
    if (sound.generatedClip != null) Object.DestroyImmediate(sound.generatedClip);
  }

  // Monster Overview tuning of health and defense; Aggressive only.
  private void ApplyPreviewMonsterHealthTuning(DosMonsterPlacementRow monster)
  {
    if (monster.health == null) return;
    int wanted = aggressiveMonsterAi ? MonsterTuningStore.Get(monster.type).healthBonus : 0;
    if (wanted == monster.healthBonus) return;
    DM.Dungeon.MonsterTuning.ChangeHealth(monster.health, monster.count, wanted - monster.healthBonus);
    monster.healthBonus = wanted;
  }

  // Owner 2026-12-31: Monster Reset lists the fresh monsters of this level in
  // the Console.
  private void LogMonsterReset()
  {
    if (dosMonsterPreviewData == null)
    {
      Debug.LogWarning("MONSTER RESET: no monster data loaded.");
      return;
    }
    var text = new System.Text.StringBuilder("MONSTER RESET, level " + previewDungeonLevel);
    int listed = 0;
    foreach (DosMonsterPlacementRow item in GetViewEditMonsterPlacements(dosMonsterPreviewData))
    {
      if (item == null || item.count <= 0 || item.level != previewDungeonLevel) continue;
      ApplyPreviewMonsterHealthTuning(item);
      text.Append("\n" + item.name + " (" + (MonsterTuningStore.IsDos(item.type) ? "Dos" : "CodeRed")
          + ") at " + item.x + "," + item.y + ", health ");
      for (int member = 0; member < item.count; member++)
        text.Append((member > 0 ? " / " : "")
            + (item.health != null && member < item.health.Length ? item.health[member].ToString() : "?"));
      listed++;
    }
    if (listed == 0) text.Append("\nno monsters on this level");
    Debug.Log(text.ToString());
  }

  // Owner 2027-01-01: last line of the ViewEdit buttons, one Dos/CodeRed
  // switch per monster type of this level (same setting as Monster Overview).
  private void DrawMonsterModeRow()
  {
    if (dosMonsterPreviewData == null) return;
    var types = new SortedSet<int>();
    foreach (DosMonsterPlacementRow item in GetViewEditMonsterPlacements(dosMonsterPreviewData))
      if (item != null && item.level == previewDungeonLevel && item.type >= 0
          && item.type < DM.Dungeon.MonsterTuning.DosValues.Length)
        types.Add(item.type);
    if (types.Count == 0) return;
    EditorGUILayout.BeginHorizontal();
    foreach (int type in types)
    {
      bool dos = MonsterTuningStore.IsDos(type);
      var style = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
      style.normal.textColor = style.hover.textColor = style.active.textColor =
          style.focused.textColor = dos ? Color.green : Color.red;
      var label = new GUIContent(DM.Dungeon.MonsterTuning.DosValues[type].Name
          + (dos ? ": Dos" : ": CodeRed"), "Click to switch this monster.");
      if (GUILayout.Button(label, style, GUILayout.ExpandWidth(false)))
      {
        MonsterTuningStore.SetDos(type, !dos);
        RefreshEditModePreview();
        RepaintGameViews();
        Repaint();
      }
    }
    EditorGUILayout.EndHorizontal();
  }

  private DM.Champions.MeleeDamageRules.Monster TunedMonsterStats(int type)
  {
    var stats = DM.Champions.MeleeDamageRules.MonsterOfType(type);
    if (aggressiveMonsterAi) stats.Defense += MonsterTuningStore.Get(type).defenseBonus;
    return stats;
  }

  private void UpdateDosMonsterBehaviourPreview()
  {
    double now = GameTime;
    for (int i = monsterPreviewSounds.Count - 1; i >= 0; i--)
    {
      var sound = monsterPreviewSounds[i];
      if (sound.level != previewDungeonLevel || now >= sound.endsAt || sound.source == null)
        ReleaseMonsterPreviewSound(i);
      else if (sound.rearFilter != null && DosMonsterSound.TryGetGains(sound.path, sound.x - previewX,
          sound.y - previewY, previewFacing, true, true, out Vector2 gains, out bool muffleBehind))
        ApplyLiveMonsterSoundDirection(sound.source, sound.rearFilter, gains * sound.clipVolume, muffleBehind);
    }
    if (EditorApplication.isPlayingOrWillChangePlaymode || previewMiniMap == null || layout == null || graphics == null)
      return;
    bool cloudChanged = AdvanceMonsterDeathCloud(now);
    // FREEZE LIFE: monsters do not move, turn or attack; a death cloud goes on.
    if (previewFreezeLifeTicks > 0)
    {
      DosMonsterBehaviourPreview.Pause(now);
      if (cloudChanged)
      {
        RefreshEditModePreview();
        RepaintGameViews();
        Repaint();
      }
      return;
    }
    bool moved = TryReleasePreviewStairPursuer();
    if (!cloudChanged && !moved && !HasViewEditMonsterPlacements())
      return;
    var placements = new List<(int level, int x, int y, int type, DungeonFacing facing, bool canAttack)>();
    foreach (DosMonsterPlacementRow item in GetViewEditMonsterPlacements(dosMonsterPreviewData))
    {
      if (item == null || item.count <= 0 || item.level != previewDungeonLevel
          || !System.Enum.TryParse<DungeonFacing>(item.facing, true, out DungeonFacing facing)
          || !System.Enum.IsDefined(typeof(DungeonFacing), facing))
        continue;

      ApplyPreviewMonsterHealthTuning(item);
      // Owner 2026-12-31: in CodeRed a monster leaves a doorway the moment its
      // door starts to close.
      if (aggressiveMonsterAi && !MonsterTuningStore.IsDos(item.type) && previewMiniMap != null
          && previewMiniMap.TryGetDoorData(item.x, item.y, out DungeonMap.DoorData closing)
          && closing.IsClosing && MonsterTuningStore.Get(item.type).doorStays == 0
          && TryLeapFromPreviewDoor(item))
      {
        moved = true;
        if (System.Enum.TryParse(item.facing, true, out DungeonFacing leapt)) facing = leapt;
      }
      // An occupied doorway can close or reset around a monster. Until the
      // panel opens again, the monster cannot pursue or strike from that tile.
      bool tileOpen = IsMonsterSightTileOpen(item.x, item.y);
      bool retreating = item.retreatFromDoor;
      if (now >= item.nextTurnTime
          && (retreating ? TryRetreatFromPreviewDoor(item, now) != MonsterStepResult.Blocked
              : tileOpen && UpdatePreviewMonsterPursuit(item, facing, now)))
      {
        moved = true;
        facing = (DungeonFacing)System.Enum.Parse(typeof(DungeonFacing), item.facing);
      }
      placements.Add((item.level, item.x, item.y, item.type, facing,
          tileOpen && !retreating && now >= item.nextTurnTime));
    }
    // The shown darkness level D1-D6 is DM palette 0-5.
    DosMonsterBehaviourPreview.Aggressive = aggressiveMonsterAi;
    bool changed = DosMonsterBehaviourPreview.Update(now,
        previewDungeonLevel, previewX, previewY, placements, previewDungeonLightStage - 1,
        partyCanBeAttacked: !IsPreviewPartyOnStairs() && IsMonsterSightTileOpen(previewX, previewY));
    // One attack sound per strike, from the behaviour data. Missing clip:
    // cyan once, silent, no substitute sound.
    foreach (var strike in DosMonsterBehaviourPreview.StrikeSoundsThisUpdate)
      PlayMonsterPreviewSound(strike.path, strike.level, strike.x, strike.y, movement: false);
    foreach (var strike in DosMonsterBehaviourPreview.StrikeSoundsThisUpdate)
      ApplyPreviewMonsterStrike(strike.level, strike.x, strike.y);
    // A strike redraws too, or its damage mark is never seen.
    if (moved || changed || cloudChanged || DosMonsterBehaviourPreview.StrikeSoundsThisUpdate.Count > 0)
    {
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
  }

  private bool IsMonsterDrawTileOpen(int x, int y)
  {
    if (IsMonsterSightTileOpen(x, y)) return true;
    if (!PreviewTileIsOpen(x, y) || !previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door))
      return false;
    // Let the later center-panel pass mask the monster as a vertical door
    // lifts or closes. Use the same presentation state as the panel blit.
    int state = GetDoorPresentationState(door);
    if ((state < 4 || (state == 4 && GetQuantizedDoorFraction(door) > 0))
        && state >= 0)
      return true;

    // Fully closed grates also let monsters show through their transparent gaps.
    return (door.GraphicSet == 0 && door.OrnamentOrdinal == 0)
        || (previewDungeonLevel == 1 && door.GraphicSet == 1 && door.OrnamentOrdinal == 1)
        || IsDoorPanelSeeThrough(door);
  }

  private bool IsMonsterPreviewLaneOpen(int depth, int lane, int fx, int fy)
  {
    if (lane == 0)
    {
      for (int step = 1; step <= depth; step++)
        if (!IsMonsterDrawTileOpen(previewX + fx * step, previewY + fy * step)) return false;
      return true;
    }

    // Either near opening can expose F1. Farther lateral cells must stay
    // visible along that lane; an open center cannot reopen it behind a wall.
    int sideX = -fy * lane, sideY = fx * lane;
    if (!IsMonsterSightTileOpen(previewX + sideX, previewY + sideY)
        && !IsMonsterSightTileOpen(previewX + fx, previewY + fy))
      return false;
    for (int step = 1; step <= depth; step++)
      if (!IsMonsterDrawTileOpen(previewX + fx * step + sideX, previewY + fy * step + sideY))
        return false;
    return true;
  }

  // onlyDepth 0 draws F3, F2 and F1. 1..3 draws just that depth so the caller can
  // interleave monsters with door panels: a monster nearer than a door is drawn after it.
  private void BlitDosNativeMonstersIntoPreview(Color32[] pixels, int onlyDepth = 0)
  {
    if (pixels == null || previewMiniMap == null)
    {
      dosMonsterPreviewStatus = "M4: missing preview buffer or map"; return;
    }
    if (onlyDepth == 0 || onlyDepth == 3)
      dosMonsterPreviewStatus = "M4: no F1/F2/F3 monster visible";
    if (IsPreviewPartyOnStairs())
      return;

    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)) return;
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    // Farther creatures first, including the two adjacent viewport lanes.
    for (int depth = 3; depth >= 1; depth--)
    {
      if (onlyDepth != 0 && depth != onlyDepth) continue;
      foreach (DosMonsterPlacementRow item in GetViewEditMonsterPlacements(data))
      {
      if (item == null || item.level != previewDungeonLevel) continue;
      int tileDeltaX = item.x - previewX;
      int tileDeltaY = item.y - previewY;
      if (tileDeltaX * fx + tileDeltaY * fy != depth) continue;
      int lane = tileDeltaY * fx - tileDeltaX * fy;
      if (lane < -1 || lane > 1 || !IsMonsterPreviewLaneOpen(depth, lane, fx, fy)) continue;
      bool inClosingDoorway = lane == 0
          && previewMiniMap.TryGetDoorData(item.x, item.y, out DungeonMap.DoorData occupiedDoor)
          && occupiedDoor.IsClosing;
      DosMonsterTypeRow type = System.Array.Find(data.types, row => row != null && row.type == item.type);
      DosMonsterDescriptorRow descriptor = type == null ? null : System.Array.Find(data.descriptors, row => row != null && row.index == type.graphicDescriptor);
      if (descriptor == null || descriptor.transparencyIndex < 0 || descriptor.transparencyIndex > 15)
      {
        ReportDosMonsterPreview("missing or invalid descriptor for type " + item.type); continue;
      }
      if (!System.Enum.TryParse<DungeonFacing>(item.facing, true, out DungeonFacing facing)
          || !System.Enum.IsDefined(typeof(DungeonFacing), facing))
      {
        ReportDosMonsterPreview("invalid placement facing for " + item.name); continue;
      }
      bool attackInProgress = DosMonsterBehaviourPreview.IsAttacking(item.level, item.x, item.y, item.type, item.attacking);
      int relative = ((int)previewFacing - (int)facing) & 3;
      int flags = type.graphicFlags;
      bool hasSide = (flags & 8) != 0;
      bool hasBack = (flags & 16) != 0;
      bool sideView = hasSide && (relative & 1) != 0;
      bool backView = hasBack && relative == 0;
      bool attacking = !sideView && !backView && (flags & 32) != 0 && attackInProgress;
      bool mirrorSprite = sideView && relative == 1
          || (!sideView && !backView && !attackInProgress
              && DosMonsterBehaviourPreview.IsFrontMirrored(item.level, item.x, item.y, item.type));
      int graphic = descriptor.frontGraphic;
      // Native sprites are stored in front, side, back, attack order.
      if (sideView)
        graphic++;
      else if (backView)
        graphic += hasSide ? 2 : 1;
      else if (attacking)
        graphic += 1 + (hasSide ? 1 : 0) + (hasBack ? 1 : 0);
      DosMonsterArtworkRow art = System.Array.Find(data.artwork, row => row != null && row.graphic == graphic);
      if (art == null || string.IsNullOrEmpty(art.path))
      {
        ReportDosMonsterPreview("missing artwork registration for DOS graphic " + graphic); continue;
      }
      if (depth == 3 && (data.farScale <= 0 || data.farScale >= 32
          || data.centerF3View < 0 || data.centerF3View >= data.groupStride / data.viewStride))
      {
        ReportDosMonsterPreview("missing or invalid F3 geometry data; F3 not drawn (no fallback)"); continue;
      }
      int centerView = depth == 1 ? data.centerF1View : (depth == 2 ? data.centerF2View : data.centerF3View);
      // Each depth stores its center, left and right views in that order.
      int view = centerView + (lane < 0 ? 1 : lane > 0 ? 2 : 0);
      if (view < 0 || view >= data.groupStride / data.viewStride)
      {
        ReportDosMonsterPreview("invalid original geometry view " + view); continue;
      }
      int firstZone = data.zoneBase + descriptor.geometryGroup * data.groupStride
          + view * data.viewStride;
      Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(art.path);
      if (sprite == null)
      {
        ReportDosMonsterPreview("asset not found: " + art.path); continue;
      }
      if (!sprite.isReadable)
      {
        ReportDosMonsterPreview("Read/Write disabled: " + art.path); continue;
      }
      if (sprite.width != art.width || sprite.height != art.height)
      {
        ReportDosMonsterPreview("imported size " + sprite.width + "x" + sprite.height
            + ", expected " + art.width + "x" + art.height + ": " + art.path); continue;
      }
      Color32[] source = sprite.GetPixels32();
      // Native prepared PNG must carry the original descriptor's transparency
      // as alpha. Never guess an RGB key or reuse the ornament index 10.
      bool hasTransparent = false, hasOpaque = false, hasPartial = false;
      foreach (Color32 pixel in source)
      {
        if (pixel.a == 0) hasTransparent = true;
        else if (pixel.a == 255) hasOpaque = true;
        else hasPartial = true;
      }
      if (!hasTransparent || !hasOpaque || hasPartial)
      {
        ReportDosMonsterPreview("native PNG needs binary alpha matching DOS transparency index "
            + descriptor.transparencyIndex + ": " + art.path + "; not drawn (no fallback)"); continue;
      }
      int scale = depth == 1 ? 32 : (depth == 2 ? data.mediumScale : data.farScale);
      int width = depth == 1 ? sprite.width : (sprite.width * scale + (scale >> 1)) >> 5;
      int height = depth == 1 ? sprite.height : (sprite.height * scale + (scale >> 1)) >> 5;
      if (width <= 0 || height <= 0) { ReportDosMonsterPreview("invalid scaled dimensions"); continue; }
      string visibilityKey = "MonsterVisibility:" + item.level + ":" + item.x + ":" + item.y + ":" + item.type;
      bool monsterEnabled = IsPreviewFeatureEnabled(visibilityKey);
      string laneSuffix = lane < 0 ? "L" : lane > 0 ? "R" : string.Empty;
      string offsetKey = "MonsterProjection:" + item.type + ":F" + depth + laneSuffix;
      if (!TryGetDosMonsterOffset(offsetKey, out Vector2Int offset)) continue;
      bool drawn = false;
      int stepX = DosSixBitStep(sprite.width, width), stepY = DosSixBitStep(sprite.height, height);
      // M4: palette remap before point sampling is equivalent to remap during
      // point sampling. F1 retains native RGBA, and the sampler is unchanged.
      if (depth > 1 && !TryRemapDosMonsterDistance(data, descriptor, depth, art, source)) continue;
      int positionMask = 0;
      if (item.cells == 255)
        positionMask = 1 << data.centerPosition;
      else if (type.sizeClass < 2)
        for (int member = 0; member < item.count; member++)
        {
          int corner = (item.cells >> (2 * member)) & 3;
          positionMask |= 1 << ((corner - (int)previewFacing) & 3);
        }
      // Owner 2026-12-18: two monsters on one tile stand side by side on the near-left and
      // near-right subtiles (native positions 3 and 2), not one in the back and one in front.
      if (item.cells != 255 && type.sizeClass < 2 && item.count == 2)
        positionMask = (1 << 2) | (1 << 3);

      // Native position indices are far-left, far-right, near-right,
      // near-left, then center. Paint the far corners first.
      for (int position = 0; position < data.viewStride; position++)
      {
        if ((positionMask & (1 << position)) == 0) continue;
        int zone = firstZone + position;
        DosMonsterGeometryRow anchor = System.Array.Find(data.geometry, row => row != null && row.zone == zone);
        if (anchor == null || anchor.mode != 7 || anchor.clip != 4)
        {
          ReportDosMonsterPreview("missing or unsupported original geometry zone " + zone);
          continue;
        }
        int left = anchor.x - ((width + 1) >> 1) + offset.x;
        int top = anchor.y - height + 1 + offset.y;
        const int dungeonScreenTop = 33;
        var cloudAnchor = new MonsterCloudAnchor
        {
          center = new Vector2Int(left + width / 2, top + height / 2),
          depth = depth,
          depthScale = scale,
          strength = type.sizeClass == 0 ? 110 : type.sizeClass == 1 ? 190 : 255
        };
        cloudAnchor.burst = CaptureScreamerBurst(item, left, top, width / (float)sprite.width,
            depth, mirrorSprite, data, descriptor, art, width, height);
        renderedMonsterCloudAnchors[(item, position)] = cloudAnchor;
        // Owner 2027-01-02: as DOS, a side-lane creature shows however little of it is visible.
        F1MonsterHit hit = depth == 1 && monsterEnabled && item.count == 1 ? new F1MonsterHit
        {
          monster = item, anchor = cloudAnchor
        } : null;
        for (int sy = 0; sy < height; sy++)
        {
          int dy = top + sy;
          if (dy < 0 || dy >= DungeonViewportHeight) continue;
          int destinationRow = (PreviewHeight - 1 - dungeonScreenTop - dy) * PreviewWidth;
          int sourceY = depth == 1 ? sy : DosSixBitSample(stepY, sy, sprite.height);
          int sourceRow = (sprite.height - 1 - sourceY) * sprite.width;
          for (int sx = 0; sx < width; sx++)
          {
            int dx = left + sx;
            if (dx < 0 || dx >= DungeonViewportWidth) continue;
            int sampleX = mirrorSprite ? width - 1 - sx : sx;
            int sourceX = depth == 1 ? sampleX : DosSixBitSample(stepX, sampleX, sprite.width);
            Color32 pixel = source[sourceRow + sourceX];
            if (pixel.a == 0) continue;
            int index = destinationRow + dx;
            if (lane != 0 && (IsWallPixelOccluding(paintedWallDepths[index], depth + 1)
                || IsWallPixelOccluding(paintedLateralDoorDepths[index], depth)))
              continue;
            // Keep the eligible row even when Set hides its pixels.
            if (monsterEnabled)
            {
              if (inClosingDoorway)
                doorwayMonsterPixels.Add((index, depth, pixel, hit));
              else
              {
                pixels[index] = pixel;
                paintedMonsterDepths[index] = (byte)depth;
                if (hit != null) f1MonsterHitPixels[index] = hit;
              }
            }
            drawn = true;
          }
        }
      }
      if (drawn)
      {
        renderedDosMonsterRows.Add(new RenderedDosMonsterRow {
          caption = item.name + (sideView ? " S" : backView ? " B" : attacking ? " A" : " F") + depth + laneSuffix + " "
              + item.x + "," + item.y + " " + facing,
          key = offsetKey, visibilityKey = visibilityKey, offset = offset
        });
      }
      else if (lane == 0) ReportDosMonsterPreview("no opaque monster pixels reached viewport");
      }
    }
  }

  private bool TryDefeatVisibleMonster(Vector2 logical)
  {
    if (championSheetVisible || renderedDosLevel != previewDungeonLevel
        || renderedDosX != previewX || renderedDosY != previewY || renderedDosFacing != previewFacing
        || logical.x < 0 || logical.x >= DungeonViewportWidth
        || logical.y < 33 || logical.y >= 33 + DungeonViewportHeight)
      return false;

    int index = (PreviewHeight - 1 - Mathf.FloorToInt(logical.y)) * PreviewWidth + Mathf.FloorToInt(logical.x);
    F1MonsterHit hit = f1MonsterHitPixels[index];
    if (hit == null || hit.monster.defeated) return false;

    DefeatPreviewMonster(hit.monster);
    SpawnMonsterDeathCloud(hit.anchor);
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    return true;
  }

  private void DefeatNearbyPreviewMonsters()
  {
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)) return;
    bool changed = false;
    bool currentRender = renderedDosLevel == previewDungeonLevel && renderedDosX == previewX
        && renderedDosY == previewY && renderedDosFacing == previewFacing;
    DosMonsterPlacementRow unseenScreamer = null;
    foreach (DosMonsterPlacementRow monster in GetViewEditMonsterPlacements(data))
    {
      if (monster.level != previewDungeonLevel || monster.count <= 0
          || Mathf.Abs(monster.x - previewX) > 1 || Mathf.Abs(monster.y - previewY) > 1)
        continue;

      DefeatPreviewMonster(monster);
      changed = true;
      bool seen = false;
      if (currentRender)
        foreach (var cloud in renderedMonsterCloudAnchors)
          if (cloud.Key.Item1 == monster)
          {
            SpawnMonsterDeathCloud(cloud.Value);
            seen = true;
          }
      if (!seen && monster.type == 6) unseenScreamer = monster; // 6: Screamer
    }
    if (unseenScreamer != null) PlayUnseenScreamerDeathSound(unseenScreamer);

    if (!changed) return;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private static void DefeatPreviewMonster(DosMonsterPlacementRow monster)
  {
    monster.defeated = true;
    DosMonsterBehaviourPreview.ForgetAttack(monster.level, monster.x, monster.y, monster.type);
  }

  // Owner 2027-01-02: a Screamer killed out of view has no death animation, so
  // its thud is played here, from its side. Direction as for its attack sound.
  private void PlayUnseenScreamerDeathSound(DosMonsterPlacementRow monster)
  {
    AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Wooden_Thud.wav");
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    bool stereo = settings?.amigaStereoMonsterSound == true;
    if (clip == null || !DosMonsterSound.TryGetGains("Attack_Screamer_-_Oitu",
        monster.x - previewX, monster.y - previewY, previewFacing, stereo,
        stereo && settings.enhancedDirectionalMonsterSound,
        out Vector2 gains, out bool muffleBehind))
      return;
    float volume = 1f;
    clip = ResolvePreviewClip(clip, ref volume);
    if (clip == null || volume <= 0f) return;
    if (stereo)
      PlayResolvedEditorPreviewClip(GetStereoPreviewClip(clip, gains * volume, muffleBehind));
    else
      PlayEditorPreviewClip(clip, Mathf.Max(gains.x, gains.y));
  }

  private void SpawnMonsterDeathCloud(MonsterCloudAnchor anchor)
  {
    monsterDeathClouds.Add(new MonsterDeathCloud
    {
      center = anchor.center,
      playerTile = new Vector2Int(previewX, previewY),
      facing = previewFacing,
      level = previewDungeonLevel,
      depth = anchor.depth,
      depthScale = anchor.depthScale,
      strength = anchor.strength,
      nextTick = GameTime + MonsterDeathCloudTickSeconds,
      // The scream burst starts on the hit; only a plain cloud waits for the spell.
      afterBurst = anchor.burst != null && BurstEnabled(anchor.burst.mummy) ? null : killingSpell,
      scream = anchor.burst,
      // Burst off: count its pictures as shown, so only the cloud runs.
      screamFrame = anchor.burst != null && BurstEnabled(anchor.burst.mummy) ? 0 : ScreamerBurstFrames
    });
  }

  private bool AdvanceMonsterDeathCloud(double now)
  {
    bool changed = false;
    for (int i = monsterDeathClouds.Count - 1; i >= 0; i--)
    {
      MonsterDeathCloud cloud = monsterDeathClouds[i];
      if (cloud.afterBurst != null)
      {
        if (spellMissiles.Contains(cloud.afterBurst)) continue;
        cloud.afterBurst = null; // burst gone: the cloud's time starts now
        cloud.nextTick = now + MonsterDeathCloudTickSeconds;
        changed = true;
        continue;
      }
      // Screamer: burst first, then the cloud below, then the falling slices.
      // Mummy: the collapse, then the plain cloud (MummyCloudAfterBurst).
      if (cloud.scream != null && (cloud.screamFrame < cloud.scream.frameCount || cloud.dropStart > 0))
      {
        changed |= AdvanceScreamerBurst(cloud, now);
        // Over: slices landed, or a Mummy collapse without a cloud after it.
        if (cloud.scream == null && (cloud.dropStart > 0 || !MummyCloudAfterBurst))
          monsterDeathClouds.RemoveAt(i);
        continue;
      }
      while (now >= cloud.nextTick)
      {
        changed = true;
        if (cloud.strength <= 55)
        {
          if (cloud.scream != null)
          {
            cloud.dropStart = now; // cloud over: the Screamer slices fall
            break;
          }
          monsterDeathClouds.RemoveAt(i);
          break;
        }
        cloud.strength -= 40;
        if (cloud.scream != null && BurstEnabled(cloud.scream.mummy))
        {
          cloud.nextTick = now + ScreamerCloudFrameSeconds; // one frame per update, none skipped
          break;
        }
        cloud.nextTick += MonsterDeathCloudTickSeconds;
      }
    }
    return changed;
  }

  private void BlitMonsterDeathCloud(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (monsterDeathClouds.Count == 0) return;
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(MonsterDeathCloudPath);
    if (texture == null || !texture.isReadable || texture.width != 147 || texture.height != 91)
    {
      ReportDosMonsterPreview("missing or invalid death cloud artwork " + MonsterDeathCloudPath);
      return;
    }

    Color32[] art = texture.GetPixels32();
    foreach (MonsterDeathCloud cloud in monsterDeathClouds)
      if (cloud.level == previewDungeonLevel && cloud.facing == previewFacing
          && cloud.playerTile.x == previewX && cloud.playerTile.y == previewY
          && (cloud.afterBurst == null || !spellMissiles.Contains(cloud.afterBurst)))
      {
        // A running burst is drawn after the spells, see BlitScreamerBursts.
        if (!IsScreamerBurstShowing(cloud) && cloud.dropStart <= 0)
          BlitMonsterDeathCloudPixels(pixels, cloud, texture, art);
      }
  }

  private void BlitMonsterDeathCloudPixels(Color32[] pixels, MonsterDeathCloud cloud,
      Texture2D texture, Color32[] art)
  {
    int scale = Mathf.Max(4, Mathf.Max(48, cloud.strength + 1) * cloud.depthScale >> 8) & ~1;
    int width = (texture.width * scale + (scale >> 1)) >> 5;
    int height = (texture.height * scale + (scale >> 1)) >> 5;
    int left = cloud.center.x - width / 2;
    int top = cloud.center.y - height / 2;
    int stepX = DosSixBitStep(texture.width, width), stepY = DosSixBitStep(texture.height, height);
    bool mirror = UnityEngine.Random.Range(0, 2) == 1;
    bool flipVertically = UnityEngine.Random.Range(0, 2) == 1;
    for (int y = Mathf.Max(0, -top); y < Mathf.Min(height, DungeonViewportHeight - top); y++)
    {
      int sampleY = flipVertically ? height - 1 - y : y;
      int sourceRow = (texture.height - 1 - DosSixBitSample(stepY, sampleY, texture.height)) * texture.width;
      int targetRow = (PreviewHeight - 1 - 33 - top - y) * PreviewWidth;
      for (int x = Mathf.Max(0, -left); x < Mathf.Min(width, DungeonViewportWidth - left); x++)
      {
        int sampleX = mirror ? width - 1 - x : x;
        Color32 pixel = art[sourceRow + DosSixBitSample(stepX, sampleX, texture.width)];
        int destination = targetRow + left + x;
        if (pixel.a != 0 && !IsFloorPixelOccluded(destination, cloud.depth + 1))
        {
          pixels[destination] = pixel;
        }
      }
    }
  }

  private void DrawDosNativeMonsterRows()
  {
    if (!HasViewEditMonsterPlacements() || championSheetVisible || editModePreviewTexture == null
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing) return;
    if (renderedDosMonsterRows.Count == 0)
    {
      // Keep failure diagnostics, not ordinary empty-view status.
      if (!string.IsNullOrEmpty(dosMonsterPreviewStatus)
          && dosMonsterPreviewStatus != "M4: no F1/F2/F3 monster visible")
        EditorGUILayout.LabelField(dosMonsterPreviewStatus, EditorStyles.wordWrappedMiniLabel);
      return;
    }
    bool refresh = false;
    string changedKey = null;
    Vector2Int previousDraft = default(Vector2Int);
    bool hadPreviousDraft = false;
    var seen = new HashSet<string>();
    foreach (var row in renderedDosMonsterRows.ToArray())
    {
      if (!seen.Add(row.visibilityKey)) continue;
      bool dirty = dosMonsterOffsetDrafts.ContainsKey(row.key);
      Vector2Int current = row.offset;
      EditorGUILayout.BeginHorizontal();
      var style = new GUIStyle(EditorStyles.boldLabel);
      style.normal.textColor = Color.white;
      int nameEnd = row.caption.IndexOf(" F", System.StringComparison.Ordinal);
      if (nameEnd < 0) nameEnd = row.caption.IndexOf(" A", System.StringComparison.Ordinal);
      string name = nameEnd > 0 ? row.caption.Substring(0, nameEnd) : row.caption;
      string suffix = nameEnd > 0 ? row.caption.Substring(nameEnd) : string.Empty;
      var nameContent = new GUIContent(name);
      Rect nameRect = GUILayoutUtility.GetRect(nameContent, style,
          GUILayout.Width(style.CalcSize(nameContent).x + 8f));
      if (Event.current.type == EventType.Repaint)
        EditorGUI.DrawRect(nameRect, new Color32(160, 0, 0, 255));
      var nameStyle = new GUIStyle(style) { alignment = TextAnchor.MiddleCenter };
      GUI.Label(nameRect, nameContent, nameStyle);
      if (!string.IsNullOrEmpty(suffix))
        GUILayout.Label(suffix, style, GUILayout.Width(Mathf.Max(
            style.CalcSize(new GUIContent(suffix)).x + 3f,
            GetViewEditItemCaptionWidth(style, row.caption + "  ") - (style.CalcSize(nameContent).x + 8f) - style.margin.right)));
      bool enabledBefore = IsPreviewFeatureEnabled(row.visibilityKey);
      bool enabledAfter = DrawCompactMouseOnlyToggle("Set", enabledBefore, false);
      int dx = current.x, dy = current.y;
      DrawIntStepperInline("X", ref dx, 1, dirty, true, 19f, 34f);
      DrawIntStepperInline("Y", ref dy, 1, dirty, true, 19f, 34f);
      bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
      NoteContentRight();
      EditorGUILayout.EndHorizontal();
      var next = new Vector2Int(Mathf.Clamp(dx, -PreviewWidth, PreviewWidth),
          Mathf.Clamp(dy, -PreviewHeight, PreviewHeight));
      if (enabledAfter != enabledBefore)
      {
        SetPreviewFeatureEnabled(row.visibilityKey, enabledAfter);
        previewEnabledChangedThisFrame = true;
        refresh = true;
      }
      if (next != current)
      {
        changedKey = row.key;
        previousDraft = current;
        hadPreviousDraft = dirty;
        dosMonsterOffsetDrafts[row.key] = next;
        refresh = true;
      }
      else if (apply && SaveStrictDosOffset(row.key, next))
      {
        dosMonsterOffsetDrafts.Remove(row.key);
        refresh = true;
      }
    }
    if (!refresh) return;
    previewPositionChangedThisFrame = true;
    RefreshEditModePreview();
    if (changedKey != null && !renderedDosMonsterRows.Exists(row => row.key == changedKey))
    {
      if (hadPreviousDraft) dosMonsterOffsetDrafts[changedKey] = previousDraft;
      else dosMonsterOffsetDrafts.Remove(changedKey);
      LogMissingArtworkCyan("ViewEdit: offset rejected because the monster would no longer draw: " + changedKey);
      RefreshEditModePreview();
    }
    RepaintGameViews();
    Repaint();
  }
}
