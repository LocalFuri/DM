using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Champion mirror placement, preview pose mirrors, item drop and water helpers.

public partial class ViewportLayoutEditor
{
  private ChampionMirrorPlacement[] LoadChampionMirrorsForPreviewLevel(
      int level,
      string json,
      ChampionMirrorMapRoot mirrorRoot)
  {
    if (mirrorRoot != null
        && mirrorRoot.championMirrors != null
        && mirrorRoot.championMirrors.Length > 0)
    {
      return mirrorRoot.championMirrors;
    }

    if (level != 0)
      return new ChampionMirrorPlacement[0];

    ExtractedLevelChampionRoot extractedRoot =
        JsonUtility.FromJson<ExtractedLevelChampionRoot>(json);
    if (extractedRoot == null
        || extractedRoot.champions == null
        || extractedRoot.champions.Length == 0)
    {
      Debug.LogError(
          "ViewEdit: Level 0 map is missing both championMirrors and extracted champions.");
      return new ChampionMirrorPlacement[0];
    }

    List<ChampionMirrorPlacement> mirrors =
        new List<ChampionMirrorPlacement>(extractedRoot.champions.Length);

    for (int i = 0; i < extractedRoot.champions.Length; i++)
    {
      ExtractedLevelChampionPlacement champion = extractedRoot.champions[i];
      if (champion == null || string.IsNullOrEmpty(champion.name))
      {
        Debug.LogError(
            "ViewEdit: Level 0 champion entry " + i + " is missing a name.");
        continue;
      }

      if (previewMiniMap == null
          || !previewMiniMap.IsInside(champion.x, champion.y))
      {
        Debug.LogError(
            "ViewEdit: Champion location outside Level 0 map: "
            + champion.name + " (" + champion.x + "," + champion.y + ").");
        continue;
      }

      if (!TryResolveExtractedChampionMirrorWall(
              champion, out int wallX, out int wallY, out string wallSide))
      {
        // Diagnostic only: identify unresolved mirrors without guessing a
        // physical wall face or weakening the existing V17 occlusion rules.
        continue;
      }
      mirrors.Add(new ChampionMirrorPlacement
      {
        champion = champion.name,
        x = wallX,
        y = wallY,
        wall = wallSide,
        hasViewingFloor = true,
        viewingFloorX = champion.x,
        viewingFloorY = champion.y,
        viewingFloorDirection = champion.dir
      });
    }

    if (mirrors.Count == 0)
      Debug.LogError(
          "ViewEdit: Level 0 extracted champions were found, but no champion mirrors could be built.");

    return mirrors.ToArray();
  }

  // Champion records identify the floor cell where the champion is located.
  // The actual mirror is on its adjacent WALL tile, facing back toward that
  // floor cell. Do not treat the champion's x/y as wall coordinates.
  private bool TryResolveExtractedChampionMirrorWall(
      ExtractedLevelChampionPlacement champion,
      out int wallX,
      out int wallY,
      out string wallSide)
  {
    wallX = 0;
    wallY = 0;
    wallSide = null;
    if (champion == null || previewMiniMap == null)
      return false;

    List<ChampionMirrorPlacement> candidates = new List<ChampionMirrorPlacement>(4);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x, champion.y - 1, "South", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x + 1, champion.y, "West", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x, champion.y + 1, "North", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x - 1, champion.y, "East", candidates);

    if (candidates.Count == 1)
    {
      wallX = candidates[0].x;
      wallY = candidates[0].y;
      wallSide = candidates[0].wall;
      return true;
    }

    // Multiple adjacent walls: use only independently verified orientation
    // records from JSON, never guess based on ordering or default direction.
    if (TryGetVerifiedChampionMirrorAdjacentWall(champion.name, out string adjacentWall))
    {
      int dx = 0;
      int dy = 0;
      string expectedWallFace;
      switch (adjacentWall.ToUpperInvariant())
      {
        case "NORTH": dy = -1; expectedWallFace = "South"; break;
        case "EAST":  dx =  1; expectedWallFace = "West";  break;
        case "SOUTH": dy =  1; expectedWallFace = "North"; break;
        case "WEST":  dx = -1; expectedWallFace = "East";  break;
        default:
          Debug.LogError("ViewEdit: Invalid verified adjacent wall "
              + adjacentWall + " for " + champion.name);
          return false;
      }

      int selectedX = champion.x + dx;
      int selectedY = champion.y + dy;
      for (int i = 0; i < candidates.Count; i++)
      {
        if (candidates[i].x != selectedX || candidates[i].y != selectedY
            || !string.Equals(candidates[i].wall, expectedWallFace,
                System.StringComparison.OrdinalIgnoreCase))
          continue;
        wallX = selectedX;
        wallY = selectedY;
        wallSide = expectedWallFace;
        return true;
      }
      Debug.LogError("ViewEdit: Verified " + adjacentWall
          + " wall for champion " + champion.name + " at ("
          + champion.x + "," + champion.y
          + ") does not match any adjacent wall in the loaded map.");
      return false;
    }

    List<string> details = new List<string>(candidates.Count);
    for (int i = 0; i < candidates.Count; i++)
      details.Add(
          "(" + candidates[i].x + "," + candidates[i].y
          + ") " + candidates[i].wall);
    Debug.LogError(
        "ViewEdit: Champion mirror for " + champion.name
        + " at (" + champion.x + "," + champion.y + ") has "
        + candidates.Count + " adjacent wall candidates: "
        + string.Join(", ", details)
        + ". Verify the original mirror wall before adding an explicit placement.");
    return false;
  }

  private bool TryGetVerifiedChampionMirrorAdjacentWall(
      string championName,
      out string adjacentWall)
  {
    adjacentWall = null;
    if (!File.Exists(ChampionMirrorVerifiedFacesPath))
    {
      Debug.LogError("ViewEdit: Missing verified champion mirror faces: "
          + ChampionMirrorVerifiedFacesPath);
      return false;
    }

    ChampionMirrorVerifiedFaces records;
    try
    {
      records = JsonUtility.FromJson<ChampionMirrorVerifiedFaces>(
          File.ReadAllText(ChampionMirrorVerifiedFacesPath));
    }
    catch (System.Exception ex)
    {
      Debug.LogError("ViewEdit: Invalid champion mirror faces JSON: " + ex.Message);
      return false;
    }

    if (records == null || records.entries == null)
    {
      Debug.LogError("ViewEdit: Champion mirror verified faces JSON has no entries.");
      return false;
    }

    for (int i = 0; i < records.entries.Length; i++)
    {
      ChampionMirrorVerifiedFace record = records.entries[i];
      if (record == null || !string.Equals(record.champion, championName,
              System.StringComparison.OrdinalIgnoreCase))
        continue;
      adjacentWall = record.adjacentWall;
      return !string.IsNullOrEmpty(adjacentWall);
    }
    return false;
  }

  private void CollectExtractedChampionMirrorWallCandidate(
      int x,
      int y,
      string wallSide,
      List<ChampionMirrorPlacement> candidates)
  {
    if (previewMiniMap == null
        || !previewMiniMap.IsInside(x, y)
        || previewMiniMap.GetTile(x, y).Type != DungeonTileType.Wall)
      return;

    candidates.Add(new ChampionMirrorPlacement
    {
      x = x,
      y = y,
      wall = wallSide
    });
  }


  /// <summary>
  /// Mirror Horizontally toggled: capture per-pose flag, then force an immediate
  /// Edit Mode viewport + Console refresh (including (M) markers).
  /// </summary>
  private void ApplyMirrorHorizontallyChangeForCurrentPose()
  {
    if (Application.isPlaying || layout == null)
      return;

    EditorUtility.SetDirty(layout);

    // Same pose X/Y/Facing — clear dedupe so Console re-emits with new (M).
    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private bool TryGetFrontF1PreviewMirrorOverride(
      ViewportPiece piece,
      out bool mirror)
  {
    if (piece != null
        && previewMirrorOverrideByPiece.TryGetValue(piece, out mirror))
    {
      return true;
    }

    foreach (KeyValuePair<ViewportPiece, bool> entry in previewMirrorOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF1Card(entry.Key))
        continue;
      if (piece != null && ReferenceEquals(entry.Key, piece))
        continue;

      mirror = entry.Value;
      return true;
    }

    mirror = false;
    return false;
  }

  private bool TryGetFrontF3PreviewMirrorOverride(out bool value)
  {
    foreach (KeyValuePair<ViewportPiece, bool> entry in previewMirrorOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF3Card(entry.Key))
        continue;

      value = entry.Value;
      return true;
    }

    value = false;
    return false;
  }


  /// <summary>
  /// Stage-1 automatic wall resolver.
  /// Reads only the player-relative minimap cells and resolves F0/F1.
  /// No pose storage and no absolute map-coordinate exceptions.
  ///
  /// FrontF1:
  ///   F0L wall + F0R wall -> 160px centered at X=32
  ///   F0L wall + F0R open -> 192px mirrored, covering X=32..223
  ///   F0L open + F0R wall -> 192px normal, covering X=0..191
  ///   F0L open + F0R open -> 224px at X=0
  ///
  /// F1 side walls are visible only when F1 center is open.
  /// </summary>
  private static bool GetFrontF2LateralMirrorPhase(
      int playerX,
      int playerY,
      DungeonFacing facing)
  {
    return StraightF1WallLogic.GetFrontF2LateralMirrorPhase(
        playerX,
        playerY,
        facing);
  }

  /// <summary>
  /// Deterministic F0 side-wall mirror phase.
  /// Reference pose (1,3) South is Mirror OFF.
  /// Moving one map tile OR turning 90 degrees flips the phase.
  /// </summary>
  private bool GetSideWallMirrorFromPose()
  {
    int referenceParity =
        (1 + 3 + (int)DungeonFacing.South) & 1;
    int currentParity =
        (previewX + previewY + (int)previewFacing) & 1;

    return currentParity != referenceParity;
  }

  private bool GetF0MirrorFromPose()
  {
    return GetSideWallMirrorFromPose();
  }

  /// <summary>
  /// LeftD3 / RightD3 orientation from viewing direction. Outer D3 normally
  /// uses the FrontF1 brick phase. For LeftD3, when the outer-left leading
  /// strip is clipped away, the remaining visible face follows the side-wall
  /// phase instead. This preserves the verified full-strip LeftD3 cases while
  /// matching the clipped oblique-left geometry. RightD3 keeps its established
  /// near-left-side rule. No map coordinate is stored.
  /// </summary>
  private bool GetViewport17D3OuterMirror(bool rightOuter)
  {
    bool frontPhase = GetFrontF1MirrorFromPose();

    if (!rightOuter)
    {
      // When the tiny leading LeftD3 strip is hidden outside the viewport,
      // use the side-wall phase for the remaining visible oblique face.
      if (!HasLeftD3LeadingStripActiveTile())
        return GetSideWallMirrorFromPose();

      return frontPhase;
    }

    // D1-left solid means LeftF1 is the near-left side graphic. RightD3 must
    // share that side-wall phase (the complement of FrontF1). An open D1-left
    // keeps the FrontF1 phase, which is the verified (5,2) South case.
    if (IsViewport17Solid(SampleViewport17Cell(-1, 1)))
      return GetSideWallMirrorFromPose();

    return frontPhase;
  }

  /// <summary>
  /// Deterministic FrontF1 brick phase. Moving one map tile or turning 90
  /// degrees flips the phase. Even (X + Y + facing) parity is mirrored.
  /// FrontF2 keeps its separate lateral-coordinate phase.
  /// </summary>
  private bool GetFrontF1MirrorFromPose()
  {
    int parity =
        (previewX + previewY + (int)previewFacing) & 1;
    return parity == 0;
  }

  /// <summary>
  /// LeftF3 on a full D3 L+C+R front plane is the left third of that front
  /// wall, so it uses the FrontF1 brick phase. A partial D3 front keeps
  /// LeftF3 on the F0/F1 side-wall phase.
  /// </summary>
  private bool GetViewport17LeftF3Mirror()
  {
    bool d3FullFrontPlane =
        IsViewport17Solid(SampleViewport17Cell(-1, 3))
        && IsViewport17Solid(SampleViewport17Cell(0, 3))
        && IsViewport17Solid(SampleViewport17Cell(1, 3));

    if (d3FullFrontPlane)
      return GetFrontF1MirrorFromPose();

    return GetSideWallMirrorFromPose();
  }


  /// <summary>
  /// Ceiling mirror from (1,3) North = ON. Toggles once per tile step
  /// (forward/back/strafe) and once per 90° turn. Floor and walls unchanged.
  /// </summary>
  private void ApplyCeilingMirrorFromPose()
  {
    if (layout == null || layout.Pieces == null)
      return;

    bool mirrorOn =
        ((previewX + previewY + (int)previewFacing) & 1) == 0;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || piece.Name != "Ceiling")
        continue;

      piece.MirrorHorizontally = mirrorOn;
      return;
    }
  }

  /// <summary>
  /// Floor mirror from (1,3) North = OFF. Toggles once per tile step
  /// (forward/back/strafe) and once per 90° turn, opposite to the ceiling phase.
  /// No other piece is changed.
  /// </summary>
  private void ApplyFloorMirrorReferenceOverride()
  {
    if (layout == null || layout.Pieces == null)
      return;

    bool mirrorOn =
        ((previewX + previewY + (int)previewFacing) & 1) != 0;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || piece.Name != "Floor")
        continue;

      piece.MirrorHorizontally = mirrorOn;
      return;
    }
  }

  private void RecordPreviewPartyFootstep(int nextX, int nextY)
  {
    if (previewPartyFootsteps.Count == MaxPreviewPartyFootsteps)
      previewPartyFootsteps.RemoveAt(0);
    previewPartyFootsteps.Add((new Vector2Int(previewX, previewY), new Vector2Int(nextX, nextY),
        EditorApplication.timeSinceStartup, ++previewPartyFootstepSequence));
  }

  private MonsterStepResult TryFollowPreviewPartyFootstep(DosMonsterPlacementRow monster, double now)
  {
    var position = new Vector2Int(monster.x, monster.y);
    double lifetime = aggressiveMonsterAi ? AggressivePartyFootstepLifetime : PreviewPartyFootstepLifetime;
    for (int i = previewPartyFootsteps.Count - 1; i >= 0; i--)
    {
      var step = previewPartyFootsteps[i];
      if (step.sequence <= monster.lastFollowedFootstep || now - step.time > lifetime)
        break;
      if (step.from != position) continue;
      MonsterStepResult result = TryStepPreviewMonster(monster, step.to.x - monster.x, step.to.y - monster.y, now);
      if (result == MonsterStepResult.Moved) monster.lastFollowedFootstep = step.sequence;
      return result;
    }
    return MonsterStepResult.Blocked;
  }

  private bool IsPreviewPartyOnStairs()
  {
    return previewMiniMap != null && previewMiniMap.IsInside(previewX, previewY)
        && previewMiniMap.GetTile(previewX, previewY).TryGetStairsDirection(out _);
  }

  private bool TryBuildStrictDosChampionPortraitCanvas(string champion,
      Texture2D frame, WallOrnamentPlacement placement, out Texture2D canvas)
  {
    canvas = null;
    if (!StrictDosChampionPortraitFiles.TryGetValue(NormalizeChampionAssetKey(champion), out string file))
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "registered portrait for " + champion, placement);
      return false;
    }
    string path = ChampionArtFolder + "/" + file;
    Texture2D portrait = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (portrait == null || !portrait.isReadable || portrait.width != 32 || portrait.height != 29)
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "readable native portrait (32x29) at " + path, placement);
      return false;
    }
    // Derive the portrait aperture from the native frame's opaque cyan glass.
    // This is an artwork-derived placement, not yet a verified DOS code formula.
    Color32[] framePixels = frame.GetPixels32();
    int left = frame.width, bottom = frame.height, right = -1, top = -1;
    for (int y = 0; y < frame.height; y++)
    for (int x = 0; x < frame.width; x++)
    {
      Color32 p = framePixels[y * frame.width + x];
      if (p.a != 255 || p.r != 0 || p.g != 219 || p.b != 219) continue;
      left = Mathf.Min(left, x); right = Mathf.Max(right, x);
      bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
    }
    if (right - left + 1 != portrait.width || top - bottom + 1 != portrait.height)
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "native portrait aperture matching " + path, placement);
      return false;
    }
    // Preserve the native frame and its cyan surface wherever the portrait
    // is transparent. Both layers share the same frame-sized destination.
    Color32[] result = framePixels;
    Color32[] src = portrait.GetPixels32();
    for (int y = 0; y < portrait.height; y++)
    for (int x = 0; x < portrait.width; x++)
    {
      Color32 pixel = src[y * portrait.width + x];
      if (pixel.a != 0)
        result[(bottom + y) * frame.width + left + x] = pixel;
    }
    canvas = new Texture2D(frame.width, frame.height, TextureFormat.RGBA32, false);
    canvas.name = "DOS F1 Champion mirror composite " + champion;
    canvas.filterMode = FilterMode.Point;
    canvas.wrapMode = TextureWrapMode.Clamp;
    canvas.hideFlags = HideFlags.HideAndDontSave;
    canvas.SetPixels32(result);
    canvas.Apply(false, false);
    return true;
  }


  /// <summary>
  /// Automatic preview mirror for walls that have a V17 geometry/pose rule.
  /// LeftD3/RightD3 use the outer-D3 handedness plus pose phase. F0 uses the
  /// side-wall phase. A ViewEdit checkbox override still wins later.
  /// </summary>
  private bool GetPreviewMirror(ViewportPiece piece, DungeonMap poseMap)
  {
    if (piece == null)
      return false;

    // F0 side walls use the deterministic pose phase. F1/F2/F3 keep their
    // current imported orientation until their mirror rules are verified.
    if (IsWallF0LeftPiece(piece) || IsWallF0RightPiece(piece))
      return GetF0MirrorFromPose();

    if (IsLeftD3Piece(piece))
      return GetViewport17D3OuterMirror(false);

    if (IsRightD3Piece(piece))
      return GetViewport17D3OuterMirror(true);

    if (IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece))
      return false;

    return piece.MirrorHorizontally;
  }

  /// <summary>
  /// Automatic FrontF3 source-image mirror before any ViewEdit override.
  /// Center uses the pose brick phase. A surviving left-only strip stays
  /// unmirrored (dest 0..31). A surviving right-only strip stays mirrored
  /// (dest 192..223).
  /// </summary>
  private bool GetViewport17FrontF3DefaultMirror(
      bool frontLeft,
      bool frontCenter,
      bool frontRight)
  {
    if (frontCenter)
      return GetSideWallMirrorFromPose();

    return !frontLeft && frontRight;
  }

  private bool TryGetCurrentD1FrontChampion(out string championName)
  {
    championName = null;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null
        || previewChampionMirrors == null
        || previewChampionMirrors.Length == 0)
    {
      return false;
    }

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);

    int frontX = previewX + forwardX;
    int frontY = previewY + forwardY;
    if (!previewMiniMap.IsInside(frontX, frontY)
        || previewMiniMap.GetTile(frontX, frontY).Type != DungeonTileType.Wall)
    {
      return false;
    }

    string frontWallSide = FacingName(OppositePreviewFacing(previewFacing));
    for (int i = 0; i < previewChampionMirrors.Length; i++)
    {
      ChampionMirrorPlacement mirror = previewChampionMirrors[i];
      if (mirror != null && !IsChampionMirrorVisibleFromPlayerSide(mirror))
        continue;
      if (mirror != null
          && !IsPreviewFeatureEnabled(
              MakePreviewFeatureKey("ChampionMirror", mirror.x, mirror.y, mirror.wall)))
        continue;
      if (mirror == null
          || string.IsNullOrEmpty(mirror.wall)
          || string.IsNullOrEmpty(mirror.champion))
      {
        continue;
      }

      if (mirror.x == frontX
          && mirror.y == frontY
          && string.Equals(
              mirror.wall,
              frontWallSide,
              System.StringComparison.OrdinalIgnoreCase))
      {
        championName = mirror.champion;
        return true;
      }
    }

    return false;
  }

  private bool IsPreviewChampionTaken(string championName)
  {
    if (string.IsNullOrEmpty(championName))
      return false;

    string key = NormalizeChampionAssetKey(championName);
    return resurrectedChampionNames.Contains(key)
        && recruitedChampionNames != null
        && recruitedChampionNames.Exists(name => NormalizeChampionAssetKey(name) == key);
  }

  private bool IsChampionMirrorVisibleFromPlayerSide(ChampionMirrorPlacement mirror)
  {
    if (mirror == null || string.IsNullOrEmpty(mirror.wall))
      return false;

    // Champion mirrors live on physical solid-wall tiles, as do random
    // wall-tile ornaments. Never allow a view through a nearer wall.
    return IsSharedWallFeatureVisible(
        mirror.x, mirror.y, mirror.wall, true);
  }

  // A wall TWO lateral cells from the player can appear through an open
  // parallel lane at F3. This is a generic rotation-invariant projection:
  // use the actual solid wall face, never a champion name or absolute tile.
  // Paint during the far V17 feature stage so later near walls can occlude it.

  // ViewEdit counterpart of the extended F3 side-lane renderer. Use exactly
  // the same lane, wall-face and enable rules, and the same calibration key.
  private static string NormalizeChampionAssetKey(string value)
  {
    if (string.IsNullOrEmpty(value))
      return string.Empty;

    System.Text.StringBuilder builder = new System.Text.StringBuilder();
    for (int i = 0; i < value.Length; i++)
    {
      char c = value[i];
      if (char.IsLetterOrDigit(c))
        builder.Append(char.ToUpperInvariant(c));
    }

    return builder.ToString();
  }

  private bool IsResurrectedChampionMirrorItem(FloorItemPlacement item)
  {
    if (!item.inWallRecess || resurrectedChampionNames.Count == 0 || previewChampionMirrors == null)
      return false;
    string face = NormaliseFeatureFaceName(item.cell);
    return System.Array.Exists(previewChampionMirrors, mirror => mirror != null
        && mirror.x == item.x && mirror.y == item.y && mirror.wall == face
        && resurrectedChampionNames.Contains(NormalizeChampionAssetKey(mirror.champion)));
  }

  // Transfer Iaido's held equipment to an independent floor record. This
  // does not overwrite the champion item or alter immutable source data.
  private bool TryDropHeldChampionSword(float x, float y)
  {
    if (previewHeldChampionCursor == null || championSheetVisible
        || x < 0f || x >= 224f || y < 33f || y >= 169f)
      return false;
    if (!TryResolveManualF1Drop(x, y,
        out int dropX, out int dropY, out string dropCorner))
    {
      Debug.LogWarning("CHAMPION FLOOR DROP BLOCKED: hero="
          + (previewHeldChampionName ?? "<none>")
          + ", itemIndex=" + previewHeldChampionItemIndex
          + ", sheetVisible=" + championSheetVisible
          + ", click=(" + x + "," + y + ")"
          + ", playerLevel=" + previewDungeonLevel
          + ", tile=(" + previewX + "," + previewY + ")"
          + ", tileOpen=" + (previewMiniMap != null && PreviewTileIsOpen(previewX, previewY))
          + ". Expected a walkable tile and a click in the dungeon viewport."
          + " No item state changed.");
      return false;
    }
    return DropHeldChampionItemAt(dropX, dropY, dropCorner, inWallRecess: false);
  }

  private bool DropHeldChampionItemAt(int dropX, int dropY, string dropCorner, bool inWallRecess)
  {
    if (previewHeldChampionItemIndex < 0
        || string.IsNullOrEmpty(previewHeldChampionName))
    {
      Debug.LogError("CHAMPION FLOOR DROP BLOCKED: missing held champion identity."
          + " No item state changed.");
      return true;
    }
    HeroDefinition hero = HeroDatabase.GetByName(previewHeldChampionName);
    if (hero == null || hero.StartingItems == null
        || previewHeldChampionItemIndex >= hero.StartingItems.Count)
    {
      Debug.LogError("CHAMPION FLOOR DROP: invalid held champion item identity; item remains on cursor.");
      return true;
    }
    string itemName = GetChampionStartingItemName(
        hero.StartingItems[previewHeldChampionItemIndex]);
    // Only registered world art is eligible. F1 placement validation below
    // independently rejects types without verified screen coordinates.
    GroundArtworkEntry artwork = GetRegisteredGroundArtwork(GetChampionItemArtworkType(previewHeldChampionName, previewHeldChampionItemIndex, itemName));
    if (artwork == null)
    {
      LogMissingArtworkCyan("CHAMPION FLOOR DROP: no unique registered ground artwork for '"
          + itemName + "'; item remains on cursor. No fallback.");
      return true;
    }
    // Validate texture before transferring anything out of the cursor.
    var floorItem = new FloorItemPlacement
    {
      level = previewDungeonLevel,
      type = itemName,
      x = dropX,
      y = dropY,
      cell = dropCorner,
      inWallRecess = inWallRecess
    };
    ItemInstance droppedInstance = EnsureChampionItemInstance(
        previewHeldChampionName, previewHeldChampionItemIndex,
        itemName, previewHeldChampionSourceSlot);
    if (droppedInstance == null) return true;
    string id = droppedInstance.InstanceId;
    if (previewMovedFloorItems.ContainsKey(id)
        || previewChampionFloorIds.ContainsKey(id))
    {
      Debug.LogError("CHAMPION FLOOR DROP: duplicate instance ID; item remains on cursor.");
      return true;
    }
    floorItem.instanceId = id;
    if (GetFloorItemTexture(floorItem) == null) return true;
    previewChampionFloorIds.Add(id, new ChampionFloorIdentity
    {
      heroName = previewHeldChampionName,
      itemIndex = previewHeldChampionItemIndex,
      previousSlot = previewHeldChampionSourceSlot
    });
    previewMovedFloorItems.Add(id, floorItem);
    previewMovedFloorItemOrder.Add(id);
    MoveItemInstance(droppedInstance, "Floor", level: previewDungeonLevel,
        tileX: dropX, tileY: dropY, corner: dropCorner);
    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    RefreshEditModePreview();
    return true;
  }

  private static int WaterContainerCapacity(string itemType)
  {
    switch (NormalizeChampionAssetKey(itemType))
    {
      case "WATERSKIN":
      case "WATERSKINFULL":
      case "WATERSKINEMPTY": return 3;
      case "POTIONEMPTY":
      case "EMPTYFLASK":
      case "EMPTYPOTIONFLASK":
      case "EMPTYPOTION":
      case "WATERFLASK": return 1;
      default: return 0;
    }
  }

  private static int GetWaterServings(ItemInstance item)
  {
    if (item.WaterServings >= 0) return item.WaterServings;
    switch (NormalizeChampionAssetKey(item.ItemType))
    {
      case "WATERSKIN":
      case "WATERSKINFULL": return 3;
      case "WATERFLASK": return 1;
      default: return 0;
    }
  }

  private static string WaterContainerArtworkType(int capacity, int servings)
  {
    if (capacity == 3) return servings > 0 ? "Waterskin Full" : "Waterskin Empty";
    return servings > 0 ? "Water Flask" : "Potion Empty";
  }

  private string GetChampionItemArtworkType(string hero, int itemIndex, string authoredType)
  {
    previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(hero, itemIndex), out string id);
    return GetPhysicalItemArtworkType(id, authoredType);
  }

  private bool TryGetHeldWaterContainer(out ItemInstance item, out bool fromChampion, out int capacity)
  {
    fromChampion = previewHeldChampionCursor != null;
    string id = previewFloorPickupCompleted ? previewHeldFloorItemId : null;
    if (fromChampion)
      previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(
          previewHeldChampionName, previewHeldChampionItemIndex), out id);
    item = null;
    capacity = 0;
    if (string.IsNullOrEmpty(id) || !previewItemInstances.TryGetValue(id, out item)
        || item.Location != "Cursor") return false;
    capacity = WaterContainerCapacity(item.ItemType);
    return capacity != 0;
  }

  private bool TrySetHeldWaterServings(ItemInstance item, bool fromChampion, int capacity, int servings)
  {
    Texture2D texture = GetChampionInventoryItemTexture(WaterContainerArtworkType(capacity, servings));
    if (texture == null || !texture.isReadable || texture.width != 16 || texture.height != 16)
      return false;
    item.WaterServings = servings;
    if (fromChampion) previewHeldChampionCursor = texture;
    else previewHeldFloorItemCursor = texture;
    return true;
  }

  private bool TryDrinkHeldWater()
  {
    if (!TryGetHeldWaterContainer(out ItemInstance item, out bool fromChampion, out int capacity))
      return false;
    int servings = GetWaterServings(item);
    double now = EditorApplication.timeSinceStartup;
    if (servings == 0 || now < nextWaterDrinkTime || string.IsNullOrEmpty(championSheetName))
      return true;
    AudioClip swallow = AssetDatabase.LoadAssetAtPath<AudioClip>(WaterDrinkSoundPath);
    if (swallow == null)
    {
      LogMissingArtworkCyan("DRINK: missing audio " + WaterDrinkSoundPath + ".");
      return true;
    }
    if (!TrySetHeldWaterServings(item, fromChampion, capacity, servings - 1)) return true;

    previewChampionWater[championSheetName] = Mathf.Min(ChampionMaximumWater,
        GetChampionWater(championSheetName) + ContainerWaterPerDrink);
    championEatAnimationStarted = now;
    championEatAnimationDurationSeconds = System.Math.Max(0.01, swallow.length);
    nextWaterDrinkTime = now + System.Math.Max(WaterDrinkCooldownSeconds, championEatAnimationDurationSeconds);
    PlayEditorPreviewClip(swallow);
    PresentEditModePreviewToGameView();
    return true;
  }
}
