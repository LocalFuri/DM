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

// Part of ViewportLayoutEditor (partial class). Stairs, pits, puddles and pressure pads, incl. calibration Apply rows.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private static bool IsOpenFallThroughPit(DungeonTile tile)
  {
    return tile != null && tile.SourceType == DungeonSourceTileType.Pit
        && (tile.Raw & 0x09) == 0x08;
  }

  // Damage for each level fallen; the rule is in PitFallRules.
  private void DamagePreviewPartyByFall(int levelsFallen)
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      int health = GetPreviewChampionHealth(hero);
      if (health <= 0) continue;
      int lost = 0;
      for (int fall = 0; fall < levelsFallen; fall++)
        lost += PitFallRules.Damage(part => GetPreviewArmourValue(hero, part),
            count => UnityEngine.Random.Range(0, count));
      if (lost <= 0) continue;
      previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
      ShowChampionDamage(hero.Name, lost, 5 * DosMessageAreaSecondsPerTick);
      if (previewChampionHealth[hero.Name] == 0)
        (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, slot));
    }
    damageSnapshotPending = false; // no screenshot for a fall
    if (pendingDeadDrops != null && pendingDeadDrops.Count > 0) DropPendingDeadChampions();
  }

  private bool TryPreviewPitFall()
  {
    if (previewMiniMap == null || !previewMiniMap.IsInside(previewX, previewY)
        || !IsOpenFallThroughPit(previewMiniMap.GetTile(previewX, previewY)))
      return false;

    try
    {
      string sourceJson = File.ReadAllText(PreviewLevelMapPaths[previewDungeonLevel]);
      if (!TryReadPreviewMapOffsets(sourceJson, out int sourceOffsetX, out int sourceOffsetY))
        throw new System.InvalidOperationException("Missing source map offsets.");

      int worldX = previewX + sourceOffsetX;
      int worldY = previewY + sourceOffsetY;
      for (int level = previewDungeonLevel + 1; level < PreviewLevelMapPaths.Length; level++)
      {
        string json = File.ReadAllText(PreviewLevelMapPaths[level]);
        if (!TryReadPreviewMapOffsets(json, out int offsetX, out int offsetY))
          throw new System.InvalidOperationException("Missing landing map offsets for level " + level + ".");

        DungeonMap destination = DungeonMap.LoadFromJsonText(json);
        int x = worldX - offsetX;
        int y = worldY - offsetY;
        if (!destination.CanEnter(x, y))
          throw new System.InvalidOperationException("Invalid landing tile on level " + level + ".");
        if (IsOpenFallThroughPit(destination.GetTile(x, y)))
          continue;
        int levelsFallen = level - previewDungeonLevel;
        if (!TryLoadPreviewLevel(level, new Vector2Int(x, y), followParty: true))
          throw new System.InvalidOperationException("Could not load landing level " + level + ".");

        previewX = x;
        previewY = y;
        previewMiniMap.SetPlayerPose(x, y, previewFacing);
        previewLevelJumpText = level.ToString();
        previewPartyFootsteps.Clear();
        SaveSessionPrefs();
        PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
        DamagePreviewPartyByFall(levelsFallen);
        return true;
      }

      Debug.LogError("ViewEdit: No landing level below this pit.");
    }
    catch (System.Exception ex)
    {
      Debug.LogError("ViewEdit: Pit fall could not resolve a landing. " + ex.Message);
    }

    return false;
  }

  private bool TryPreviewStairsTransition()
  {
    if (previewMiniMap == null || !previewMiniMap.IsInside(previewX, previewY))
      return false;

    DungeonTile currentTile = previewMiniMap.GetTile(previewX, previewY);
    if (currentTile == null || !currentTile.TryGetStairsDirection(out bool stairsUp))
      return false;

    int sourceLevel = previewDungeonLevel;
    int targetLevel = sourceLevel + (stairsUp ? -1 : 1);
    if (targetLevel < 0 || targetLevel >= PreviewLevelMapPaths.Length)
    {
      Debug.LogError("ViewEdit: Stair target level out of bounds: " + targetLevel);
      return false;
    }

    string sourcePath = PreviewLevelMapPaths[sourceLevel];
    string targetPath = PreviewLevelMapPaths[targetLevel];
    if (!File.Exists(sourcePath) || !File.Exists(targetPath))
    {
      Debug.LogError("ViewEdit: Missing staircase map: " + sourcePath + " or " + targetPath);
      return false;
    }

    string sourceJson = File.ReadAllText(sourcePath);
    string targetJson = File.ReadAllText(targetPath);
    if (!TryReadPreviewMapOffsets(sourceJson, out int sourceOffsetX, out int sourceOffsetY)
        || !TryReadPreviewMapOffsets(targetJson, out int targetOffsetX, out int targetOffsetY))
    {
      Debug.LogError("ViewEdit: Missing OffsetMapX/OffsetMapY in stair maps.");
      return false;
    }

    int targetX = previewX + sourceOffsetX - targetOffsetX;
    int targetY = previewY + sourceOffsetY - targetOffsetY;
    DungeonMap destinationMap;
    try
    {
      destinationMap = DungeonMap.LoadFromJsonText(targetJson);
    }
    catch (System.Exception ex)
    {
      Debug.LogError("ViewEdit: Cannot load stair destination map: " + ex.Message);
      return false;
    }

    if (!destinationMap.IsInside(targetX, targetY)
        || !destinationMap.GetTile(targetX, targetY).TryGetStairsDirection(out bool destinationUp)
        || destinationUp == stairsUp
        || !destinationMap.CanEnter(targetX, targetY)
        || !destinationMap.TryResolveStairExitFacing(targetX, targetY, out DungeonFacing targetFacing))
    {
      Debug.LogError("ViewEdit: Invalid staircase connection from level " + sourceLevel
          + " (" + previewX + "," + previewY + ") to level " + targetLevel
          + " (" + targetX + "," + targetY + "). Transition cancelled.");
      return false;
    }

    Vector2Int exit = GetPreviewStairExit(targetX, targetY, targetFacing);
    if (FindPreviewMonsterAt(targetLevel, exit.x, exit.y) != null)
      return false;

    // Validate the matching stair BEFORE changing preview level or map.
    if (!TryLoadPreviewLevel(targetLevel, new Vector2Int(targetX, targetY), followParty: true))
    {
      Debug.LogError("ViewEdit: Could not load level " + targetLevel + " for stair transition.");
      return false;
    }

    previewX = targetX;
    previewY = targetY;
    previewFacing = targetFacing;
    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);
    previewLevelJumpText = previewDungeonLevel.ToString();
    SaveSessionPrefs();
    return true;
  }

  private bool TryReleasePreviewStairPursuer()
  {
    while (pendingStairPursuers.Count > 0 && pendingStairPursuers.Peek().defeated)
      pendingStairPursuers.Dequeue();
    if (pendingStairPursuers.Count == 0 || IsPreviewPartyOnStairs() || dosMonsterPreviewData == null)
      return false;

    foreach (DosMonsterPlacementRow monster in GetViewEditMonsterPlacements(dosMonsterPreviewData))
      if (monster.level == previewDungeonLevel && monster.count > 0
          && monster.x == pendingPursuerStair.x && monster.y == pendingPursuerStair.y)
        return false;

    PlacePreviewPursuerOnCurrentLevel(pendingStairPursuers.Dequeue(), pendingPursuerStair,
        new Vector2Int(previewX, previewY));
    return true;
  }

  private static Vector2Int GetPreviewStairExit(int x, int y, DungeonFacing facing)
  {
    DungeonMap.GetForwardOffset(facing, out int dx, out int dy);
    return new Vector2Int(x + dx, y + dy);
  }




  private void ResetStairsDownF1PreviewControls()
  {
    // Match wall preview behavior: edits in ViewEdit are temporary for the
    // current pose only. Leaving the pose restores the code-assigned defaults.
    stairsDownF1PreviewEnabled = true;
    stairsDownF1PreviewX = StairsDownF1X;
    stairsDownF1PreviewDisplayY = StairsDownF1DisplayY;
    previewDisabledFeatureKeys.Clear();
    previewForcedStairsDownImageKeys.Clear();
    stairsD0LX = EditorPrefs.GetInt(StairsD0LPrefsPrefix + "X", 208);
    stairsD0LTopY = EditorPrefs.GetInt(StairsD0LPrefsPrefix + "Y", 106);
    stairsD0LMirror = EditorPrefs.GetBool(StairsD0LPrefsPrefix + "Mirror", false);
    stairsD0LEnabled = EditorPrefs.GetBool(StairsD0LPrefsPrefix + "Enabled", true);
    stairsdownS2X = EditorPrefs.GetInt(StairsdownS2PrefsPrefix + "X", 174);
    stairsdownS2TopY = EditorPrefs.GetInt(StairsdownS2PrefsPrefix + "Y", 96);
    stairsdownS2Mirror = EditorPrefs.GetBool(StairsdownS2PrefsPrefix + "Mirror", false);
    stairsdownS2Enabled = EditorPrefs.GetBool(StairsdownS2PrefsPrefix + "Enabled", true);
    stairsdownS2F2NorthX = EditorPrefs.GetInt(StairsdownS2F2NorthPrefsPrefix + "X", 0);
    stairsdownS2F2NorthTopY = EditorPrefs.GetInt(StairsdownS2F2NorthPrefsPrefix + "Y", 96);
    stairsdownS2F2NorthMirror = EditorPrefs.GetBool(StairsdownS2F2NorthPrefsPrefix + "Mirror", false);
    stairsdownS2F2NorthEnabled = EditorPrefs.GetBool(StairsdownS2F2NorthPrefsPrefix + "Enabled", true);
    stairsdownS2LeftX = EditorPrefs.GetInt(StairsdownS2LeftPrefsPrefix + "X", 0);
    stairsdownS2LeftTopY = EditorPrefs.GetInt(StairsdownS2LeftPrefsPrefix + "Y", 106);
    stairsdownS2LeftMirror = EditorPrefs.GetBool(StairsdownS2LeftPrefsPrefix + "Mirror", false);
    stairsdownS2LeftEnabled = EditorPrefs.GetBool(StairsdownS2LeftPrefsPrefix + "Enabled", true);
    stairsS0D2NorthX = EditorPrefs.GetInt(StairsS0D2NorthPrefsPrefix + "X", 56);
    stairsS0D2NorthTopY = EditorPrefs.GetInt(StairsS0D2NorthPrefsPrefix + "Y", 80);
    stairsS0D2NorthMirror = EditorPrefs.GetBool(StairsS0D2NorthPrefsPrefix + "Mirror", false);
    stairsS0D2NorthEnabled = EditorPrefs.GetBool(StairsS0D2NorthPrefsPrefix + "Enabled", true);
    stairsUpF1X = EditorPrefs.GetInt(StairsUpF1Prefs + "X", 32);
    stairsUpF1Y = EditorPrefs.GetInt(StairsUpF1Prefs + "Y", 42);
    stairsUpF1Mirror = EditorPrefs.GetBool(StairsUpF1Prefs + "Mirror", false);
    stairsUpF1Enabled = EditorPrefs.GetBool(StairsUpF1Prefs + "Enabled", true);
    LoadPressurePadF1AcceptedCalibration();
    LoadPressurePadF2AcceptedCalibration();
    LoadPressurePadF3AcceptedCalibration();
    LoadPressurePadS1AcceptedCalibration();
    stairsUpFrontS1LeftX = EditorPrefs.GetInt(StairsUpFrontS1LeftPrefs + "X", 0);
    stairsUpFrontS1LeftY = EditorPrefs.GetInt(StairsUpFrontS1LeftPrefs + "Y", 32);
    stairsUpFrontS1LeftMirror = EditorPrefs.GetBool(StairsUpFrontS1LeftPrefs + "Mirror", true);
    stairsUpFrontS1LeftEnabled = EditorPrefs.GetBool(StairsUpFrontS1LeftPrefs + "Enabled", true);
    stairsUpFrontS1X = EditorPrefs.GetInt(StairsUpFrontS1Prefs + "X", 192);
    stairsUpFrontS1Y = EditorPrefs.GetInt(StairsUpFrontS1Prefs + "Y", 32);
    stairsUpFrontS1Mirror = EditorPrefs.GetBool(StairsUpFrontS1Prefs + "Mirror", false);
    stairsUpFrontS1Enabled = EditorPrefs.GetBool(StairsUpFrontS1Prefs + "Enabled", true);
    stairsUpFrontS2X = EditorPrefs.GetInt(StairsUpFrontS2Prefs + "X", 0);
    stairsUpFrontS2Y = EditorPrefs.GetInt(StairsUpFrontS2Prefs + "Y", 52);
    stairsUpFrontS2Mirror = EditorPrefs.GetBool(StairsUpFrontS2Prefs + "Mirror", false);
    stairsUpFrontS2Enabled = EditorPrefs.GetBool(StairsUpFrontS2Prefs + "Enabled", true);
    stairsUpFrontS2RightX = EditorPrefs.GetInt(StairsUpFrontS2RightPrefs + "X", 204);
    stairsUpFrontS2RightY = EditorPrefs.GetInt(StairsUpFrontS2RightPrefs + "Y", 52);
    stairsUpFrontS2RightMirror = EditorPrefs.GetBool(StairsUpFrontS2RightPrefs + "Mirror", true);
    stairsUpFrontS2RightEnabled = EditorPrefs.GetBool(StairsUpFrontS2RightPrefs + "Enabled", true);
    stairsUpFrontS3X = EditorPrefs.GetInt(StairsUpFrontS3Prefs + "X", 58);
    stairsUpFrontS3Y = EditorPrefs.GetInt(StairsUpFrontS3Prefs + "Y", 87);
    stairsUpFrontS3Mirror = EditorPrefs.GetBool(StairsUpFrontS3Prefs + "Mirror", false);
    stairsUpFrontS3Enabled = EditorPrefs.GetBool(StairsUpFrontS3Prefs + "Enabled", true);
    stairsUpFrontS3RightX = EditorPrefs.GetInt(StairsUpFrontS3RightPrefs + "X", 150);
    stairsUpFrontS3RightY = EditorPrefs.GetInt(StairsUpFrontS3RightPrefs + "Y", 87);
    stairsUpFrontS3RightMirror = EditorPrefs.GetBool(StairsUpFrontS3RightPrefs + "Mirror", true);
    stairsUpFrontS3RightEnabled = EditorPrefs.GetBool(StairsUpFrontS3RightPrefs + "Enabled", true);
    stairsUpS2LeftX = EditorPrefs.GetInt(StairsUpS2LeftPrefs + "X", 0);
    stairsUpS2LeftY = EditorPrefs.GetInt(StairsUpS2LeftPrefs + "Y", 61);
    stairsUpS2LeftMirror = EditorPrefs.GetBool(StairsUpS2LeftPrefs + "Mirror", false);
    stairsUpS2LeftEnabled = EditorPrefs.GetBool(StairsUpS2LeftPrefs + "Enabled", true);
    stairsUpS2RightX = EditorPrefs.GetInt(StairsUpS2RightPrefs + "X", 194);
    stairsUpS2RightY = EditorPrefs.GetInt(StairsUpS2RightPrefs + "Y", 61);
    stairsUpS2RightMirror = EditorPrefs.GetBool(StairsUpS2RightPrefs + "Mirror", true);
    stairsUpS2RightEnabled = EditorPrefs.GetBool(StairsUpS2RightPrefs + "Enabled", true);
    stairsLevel0S0LeftX = EditorPrefs.GetInt(StairsLevel0S0LeftPrefs + "X", 0);
    stairsLevel0S0LeftY = EditorPrefs.GetInt(StairsLevel0S0LeftPrefs + "Y", 109);
    stairsLevel0S0LeftMirror = EditorPrefs.GetBool(StairsLevel0S0LeftPrefs + "Mirror", false);
    stairsLevel0S0LeftEnabled = EditorPrefs.GetBool(StairsLevel0S0LeftPrefs + "Enabled", true);
    stairsLevel0S0RightX = EditorPrefs.GetInt(StairsLevel0S0RightPrefs + "X", 194);
    stairsLevel0S0RightY = EditorPrefs.GetInt(StairsLevel0S0RightPrefs + "Y", 109);
    stairsLevel0S0RightMirror = EditorPrefs.GetBool(StairsLevel0S0RightPrefs + "Mirror", true);
    stairsLevel0S0RightEnabled = EditorPrefs.GetBool(StairsLevel0S0RightPrefs + "Enabled", true);
    // Initialize from the last applied calibration in source, not stale EditorPrefs.
    // Otherwise X/Y can appear red on startup without any user edits.
    string[] stairsS3Saved = StairsS3RightSouthAccepted.Split('|');
    if (stairsS3Saved.Length == 4
        && int.TryParse(stairsS3Saved[0], out int stairsS3SavedX)
        && int.TryParse(stairsS3Saved[1], out int stairsS3SavedY)
        && bool.TryParse(stairsS3Saved[2], out bool stairsS3SavedMirror)
        && bool.TryParse(stairsS3Saved[3], out bool stairsS3SavedEnabled))
    {
      stairsS3RightSouthX = stairsS3SavedX;
      stairsS3RightSouthTopY = stairsS3SavedY;
      stairsS3RightSouthMirror = stairsS3SavedMirror;
      stairsS3RightSouthEnabled = stairsS3SavedEnabled;
    }
    else
    {
      Debug.LogError("STAIRS S3 RIGHT SOUTH: invalid accepted calibration in .cs");
    }
    stairsS1X = EditorPrefs.GetInt(StairsS1PrefsPrefix + "X", StairsDownRightD1X);
    stairsS1TopY = EditorPrefs.GetInt(StairsS1PrefsPrefix + "Y", StairsDownRightD1DisplayY);
    stairsS1Mirror = EditorPrefs.GetBool(StairsS1PrefsPrefix + "Mirror", false);
    stairsS1LeftX = EditorPrefs.GetInt(StairsS1LeftPrefsPrefix + "X", 0);
    stairsS1LeftTopY = EditorPrefs.GetInt(StairsS1LeftPrefsPrefix + "Y", 33);
    stairsS1LeftMirror = EditorPrefs.GetBool(StairsS1LeftPrefsPrefix + "Mirror", true);
    previewFeaturePositionOverrides.Clear();
    previewFeatureMirrorOverrides.Clear();
  }

  private bool IsStairsDownF1NeededForCurrentPose()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);

    int stairsX = previewX + forwardX;
    int stairsY = previewY + forwardY;

    return previewMiniMap.IsInside(stairsX, stairsY)
        && previewMiniMap.GetTile(stairsX, stairsY)
            .TryGetStairsDirection(out bool stairsUp)
        && !stairsUp
        && HasVisibleStairs(0, 1, false, true)
        && IsPreviewFeatureEnabled(
            MakePreviewFeatureKey("StairsDown", stairsX, stairsY, null));
  }

  /// <summary>
  /// True when a down-stairs tile is immediately to the player's right.
  /// This is geometry-relative and contains no map-coordinate special case.
  /// </summary>
  // A single authoritative D1-right stairs projection lookup is shared by
  // the wall painter and ViewEdit. Right is the clockwise perpendicular of
  // forward in map coordinates (Y increases towards South).
  private bool TryGetStairsDownS1Cell(out int mapX, out int mapY)
  {
    mapX = 0;
    mapY = 0;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    // The same D1-right cell sampling used by the wall engine. Never
    // reimplement the coordinate transform or infer a stairs sprite.
    Viewport17Cell cell = SampleViewport17Cell(1, 1);
    // An immediately adjacent solid wall occludes the diagonal stairs.
    // This applies to every map position and facing, not only the test pose.
    if (!HasVisibleStairs(1, 1, false, true)
        || IsViewport17Solid(SampleViewport17Cell(1, 0)))
      return false;

    mapX = cell.MapX;
    mapY = cell.MapY;
    return true;
  }

  private bool IsStairsDownRightD1ForCurrentPose()
  {
    if (!stairsS1PreviewEnabled
        || !TryGetStairsDownS1Cell(out int mapX, out int mapY))
      return false;
    return IsPreviewFeatureEnabled(
        MakePreviewFeatureKey("StairsDown", mapX, mapY, null));
  }

  /// <summary>
  /// Replace the RightF0 screen slot with the exact original down-stairs
  /// D1-right wall projection. The asset already contains the original
  /// depth/palette pixels and is therefore blitted 1:1 with no scaling or
  /// colour conversion.
  /// </summary>

  // Generic S1-left projection: one cell forward and one cell left.
  // Use the same map-cell sampler as the established S1-right projection.
  // No player-position or facing exceptions.
  private bool IsStairsDownS1LeftVisible()
  {
    if (!stairsS1LeftPreviewEnabled
        || !TryGetStairsDownS1LeftCell(out int mapX, out int mapY))
      return false;
    return IsPreviewFeatureEnabled(
        MakePreviewFeatureKey("StairsDown", mapX, mapY, null));
  }

  // D1-left: same stairs tile can be viewed from the opposite side.
  private bool TryGetStairsDownS1LeftCell(out int mapX, out int mapY)
  {
    mapX = 0;
    mapY = 0;
    EnsurePreviewMiniMapLoaded();

    if (previewMiniMap == null)
    {
      return false;
    }

    Viewport17Cell diagonal = SampleViewport17Cell(-1, 1);
    Viewport17Cell nearLeft = SampleViewport17Cell(-1, 0);
    bool adjacentSolid = IsViewport17Solid(nearLeft);
    bool hasDownStairs = HasVisibleStairs(-1, 1, false, true);
    bool passes = hasDownStairs && !adjacentSolid;
    if (!passes)
      return false;
    mapX = diagonal.MapX;
    mapY = diagonal.MapY;
    return true;
  }

  private void DrawStairsDownFeatureChecklistRow(
      int mapX,
      int mapY,
      string key)
  {
    EditorGUILayout.BeginHorizontal();

    float savedLabelWidth = EditorGUIUtility.labelWidth;
    DrawReadOnlyFeatureMapFields(mapX, mapY);

    GUIStyle featureStyle = new GUIStyle(EditorStyles.boldLabel);
    featureStyle.normal.textColor = Color.magenta;
    featureStyle.hover.textColor = Color.magenta;
    featureStyle.focused.textColor = Color.magenta;
    GUILayout.Label(
        "Stairs Down",
        featureStyle,
        GUILayout.Width(FeatureDescriptionWidth));

    bool enabledBefore = IsPreviewFeatureEnabled(key);
    bool enabledAfter = DrawFeatureEnabledToggle(enabledBefore);

    GUILayout.Space(8f);
    const string ShowImageLabel = "Show Image";
    float showImageLabelWidth =
        EditorStyles.label.CalcSize(new GUIContent(ShowImageLabel)).x;
    EditorGUIUtility.labelWidth = showImageLabelWidth;
    bool showImageBefore = previewForcedStairsDownImageKeys.Contains(key);
    bool showImageAfter = DrawMouseOnlyToggle(
        ShowImageLabel,
        showImageBefore,
        showImageBefore,
        GUILayout.Width(showImageLabelWidth + 18f),
        GUILayout.ExpandWidth(false));

    EditorGUIUtility.labelWidth = savedLabelWidth;
    EditorGUILayout.EndHorizontal();

    bool changed = false;
    if (enabledAfter != enabledBefore)
    {
      SetPreviewFeatureEnabled(key, enabledAfter);
      previewEnabledChangedThisFrame = true;
      changed = true;
    }

    if (showImageAfter != showImageBefore)
    {
      if (showImageAfter)
        previewForcedStairsDownImageKeys.Add(key);
      else
        previewForcedStairsDownImageKeys.Remove(key);
      changed = true;
    }

    if (!changed)
      return;

    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  // Same-tile right-side down-stairs detail. Detection matches its ViewEdit row.

  // S0 left-side calibration at (4,15) North. Uses the same 16x13 artwork
  // as the working South S0, but has independent placement/Enabled/Mirror.

  // D2 left-side down-stairs projection, selected by relative map geometry.
  private bool IsStairsDownD2LeftVisible()
  {
    return HasVisibleStairs(-1, 2, false, false);
  }


  // Calibration preview: this row must draw the supplied sprite whenever the
  // right-side reference view is active and Enabled is checked. Do not gate the preview on
  // map stair detection: this is the calibration used to diagnose that mapping.
  // A fully generic map-relative rule can be added after visual verification.
  // Calibration pose; rendering and ViewEdit use precisely the same gate.
  // Single source of truth for runtime controls and the ViewEdit accepted values.
  // Reload on window enable and on pose resets; never reuse a stale field initializer.
  private void LoadPressurePadF1AcceptedCalibration()
  {
    if (TryReadSavedStairCalibration("PressurePadF1Accepted", out string pressurePadSaved))
    {
      string[] values = pressurePadSaved.Split('|');
      if (values.Length == 4
          && int.TryParse(values[0], out int savedPadX)
          && int.TryParse(values[1], out int savedPadY)
          && bool.TryParse(values[2], out bool savedPadMirror)
          && bool.TryParse(values[3], out bool savedPadEnabled))
      {
        pressurePadF1X = savedPadX;
        pressurePadF1Y = savedPadY;
        pressurePadF1Mirror = savedPadMirror;
        pressurePadF1Enabled = savedPadEnabled;
      }
      else
        Debug.LogError("PRESSURE PAD F1: invalid accepted calibration: " + pressurePadSaved);
    }
    else
      Debug.LogError("PRESSURE PAD F1: accepted calibration could not be loaded from source");
  }

  // Floor ornaments are on map tiles, not on fixed player poses.
  // F1 is the floor tile immediately ahead, regardless of player facing.
  private bool IsPressurePadF1ReferencePose()
  {
    if (previewMiniMap == null || previewPressurePadFloors.Count == 0)
      return false;

    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int tileX = previewX + forwardX;
    int tileY = previewY + forwardY;
    return IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPressurePadFloors, tileX, tileY, 1, 0)
        && IsPreviewFeatureEnabled(MakePreviewFeatureKey("SquarePressurePad", tileX, tileY, null));
  }

  private void BlitPressurePadF1IntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || !IsPressurePadF1ReferencePose() || !pressurePadF1Enabled)
      return;
    const string assetPath =
        "Assets/Art/Ornaments/Square_Pressure_Pad_F1_62x21.png";
    Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    if (sprite == null)
    {
      LogMissingArtworkCyan("PRESSURE PAD F1: missing asset: " + assetPath);
      return;
    }
    if (sprite.width != 62 || sprite.height != 21 || !sprite.isReadable)
    {
      LogMissingArtworkCyan("PRESSURE PAD F1: expected readable 62x21 image: " + assetPath);
      return;
    }
    BlitGroundDecoration(pixels, sprite, pressurePadF1X, pressurePadF1Y, pressurePadF1Mirror, 1);
  }

  private bool SavePressurePadF1Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("PRESSURE PAD F1 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string PressurePadF1Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("PRESSURE PAD F1 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("PRESSURE PAD F1 Apply: malformed saved constant");
        return false;
      }
      string accepted = pressurePadF1X + "|" + pressurePadF1Y + "|"
          + (pressurePadF1Mirror ? "true" : "false") + "|"
          + (pressurePadF1Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Do not report success unless the permanent .cs value really matches.
      if (!TryReadSavedStairCalibration("PressurePadF1Accepted", out string verified)
          || verified != accepted)
      {
        Debug.LogError("PRESSURE PAD F1 Apply: saved value verification failed: " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(PressurePadF1Prefs + "X", pressurePadF1X);
      EditorPrefs.SetInt(PressurePadF1Prefs + "Y", pressurePadF1Y);
      EditorPrefs.SetBool(PressurePadF1Prefs + "Mirror", pressurePadF1Mirror);
      EditorPrefs.SetBool(PressurePadF1Prefs + "Enabled", pressurePadF1Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("PRESSURE PAD F1 Apply: " + exception);
      return false;
    }
  }

  // Floor ornaments have a map tile but no wall facing; show the viewing direction.
  private string GetPressurePadViewEditCaption(string projection, int depth, int lane)
  {
    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int tileX = previewX + depth * forwardX - lane * forwardY;
    int tileY = previewY + depth * forwardY + lane * forwardX;
    return "PressurePad " + ShortProjectionLabel(projection) + " " + tileX + "," + tileY + " " + ShortFacingLabel(previewFacing);
  }

  private void DrawPressurePadF1CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("PressurePadF1Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("PRESSURE PAD F1: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = GetPressurePadViewEditCaption("F1", 1, 0);
    DrawFeatureInspectionCaption(caption, style, AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Ornaments/Square_Pressure_Pad_F1_62x21.png"), pressurePadF1Mirror);
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = pressurePadF1Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", pressurePadF1Enabled, pressurePadF1Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = pressurePadF1X != acceptedX ? Color.red : oldColor;
    int x = pressurePadF1X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = pressurePadF1Y != acceptedY ? Color.red : oldColor;
    int y = pressurePadF1Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = pressurePadF1Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", pressurePadF1Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != pressurePadF1Enabled || (xChanged && x != pressurePadF1X)
        || (yChanged && y != pressurePadF1Y) || mirror != pressurePadF1Mirror)
    {
      pressurePadF1Enabled = enabled;
      pressurePadF1X = x;
      pressurePadF1Y = y;
      pressurePadF1Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SavePressurePadF1Calibration();
  }

  private void LoadPressurePadF2AcceptedCalibration()
  {
    if (TryReadSavedStairCalibration("PressurePadF2Accepted", out string pressurePadSaved))
    {
      string[] values = pressurePadSaved.Split('|');
      if (values.Length == 4
          && int.TryParse(values[0], out int savedPadX)
          && int.TryParse(values[1], out int savedPadY)
          && bool.TryParse(values[2], out bool savedPadMirror)
          && bool.TryParse(values[3], out bool savedPadEnabled))
      {
        pressurePadF2X = savedPadX;
        pressurePadF2Y = savedPadY;
        pressurePadF2Mirror = savedPadMirror;
        pressurePadF2Enabled = savedPadEnabled;
      }
      else
        Debug.LogError("PRESSURE PAD F2: invalid accepted calibration: " + pressurePadSaved);
    }
    else
      Debug.LogError("PRESSURE PAD F2: accepted calibration could not be loaded from source");
  }

  // Floor ornaments are on map tiles, not on fixed player poses.
  // F2 is the floor tile two steps ahead, regardless of player facing.
  private bool IsPressurePadF2ReferencePose()
  {
    if (previewMiniMap == null || previewPressurePadFloors.Count == 0)
      return false;

    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int tileX = previewX + 2 * forwardX;
    int tileY = previewY + 2 * forwardY;
    return IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPressurePadFloors, tileX, tileY, 2, 0)
        && IsPreviewFeatureEnabled(MakePreviewFeatureKey("SquarePressurePad", tileX, tileY, null));
  }

  private void BlitPressurePadF2IntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || !IsPressurePadF2ReferencePose() || !pressurePadF2Enabled)
      return;
    const string assetPath =
        "Assets/Art/Ornaments/Square_Pressure_Pad_F2_42x11.png";
    Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    if (sprite == null)
    {
      LogMissingArtworkCyan("PRESSURE PAD F2: missing asset: " + assetPath);
      return;
    }
    if (sprite.width != 42 || sprite.height != 11 || !sprite.isReadable)
    {
      LogMissingArtworkCyan("PRESSURE PAD F2: expected readable 42x11 image: " + assetPath);
      return;
    }
    BlitGroundDecoration(pixels, sprite, pressurePadF2X, pressurePadF2Y, pressurePadF2Mirror, 2);
  }

  private bool SavePressurePadF2Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("PRESSURE PAD F2 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string PressurePadF2Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("PRESSURE PAD F2 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("PRESSURE PAD F2 Apply: malformed saved constant");
        return false;
      }
      string accepted = pressurePadF2X + "|" + pressurePadF2Y + "|"
          + (pressurePadF2Mirror ? "true" : "false") + "|"
          + (pressurePadF2Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Do not report success unless the permanent .cs value really matches.
      if (!TryReadSavedStairCalibration("PressurePadF2Accepted", out string verified)
          || verified != accepted)
      {
        Debug.LogError("PRESSURE PAD F2 Apply: saved value verification failed: " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(PressurePadF2Prefs + "X", pressurePadF2X);
      EditorPrefs.SetInt(PressurePadF2Prefs + "Y", pressurePadF2Y);
      EditorPrefs.SetBool(PressurePadF2Prefs + "Mirror", pressurePadF2Mirror);
      EditorPrefs.SetBool(PressurePadF2Prefs + "Enabled", pressurePadF2Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("PRESSURE PAD F2 Apply: " + exception);
      return false;
    }
  }

  private void DrawPressurePadF2CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("PressurePadF2Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("PRESSURE PAD F2: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = GetPressurePadViewEditCaption("F2", 2, 0);
    DrawFeatureInspectionCaption(caption, style, AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Ornaments/Square_Pressure_Pad_F2_42x11.png"), pressurePadF2Mirror);
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = pressurePadF2Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", pressurePadF2Enabled, pressurePadF2Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = pressurePadF2X != acceptedX ? Color.red : oldColor;
    int x = pressurePadF2X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = pressurePadF2Y != acceptedY ? Color.red : oldColor;
    int y = pressurePadF2Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = pressurePadF2Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", pressurePadF2Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != pressurePadF2Enabled || (xChanged && x != pressurePadF2X)
        || (yChanged && y != pressurePadF2Y) || mirror != pressurePadF2Mirror)
    {
      pressurePadF2Enabled = enabled;
      pressurePadF2X = x;
      pressurePadF2Y = y;
      pressurePadF2Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SavePressurePadF2Calibration();
  }

  private void LoadPressurePadF3AcceptedCalibration()
  {
    if (TryReadSavedStairCalibration("PressurePadF3Accepted", out string pressurePadSaved))
    {
      string[] values = pressurePadSaved.Split('|');
      if (values.Length == 4
          && int.TryParse(values[0], out int savedPadX)
          && int.TryParse(values[1], out int savedPadY)
          && bool.TryParse(values[2], out bool savedPadMirror)
          && bool.TryParse(values[3], out bool savedPadEnabled))
      {
        pressurePadF3X = savedPadX;
        pressurePadF3Y = savedPadY;
        pressurePadF3Mirror = savedPadMirror;
        pressurePadF3Enabled = savedPadEnabled;
      }
      else
        Debug.LogError("PRESSURE PAD F3: invalid accepted calibration: " + pressurePadSaved);
    }
    else
      Debug.LogError("PRESSURE PAD F3: accepted calibration could not be loaded from source");
  }

  // Floor ornaments are on map tiles, not on fixed player poses.
  // F3 is the floor tile three steps ahead, regardless of player facing.
  private bool IsPressurePadF3ReferencePose()
  {
    if (previewMiniMap == null || previewPressurePadFloors.Count == 0)
      return false;

    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int tileX = previewX + 3 * forwardX;
    int tileY = previewY + 3 * forwardY;
    return IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPressurePadFloors, tileX, tileY, 3, 0)
        && IsPreviewFeatureEnabled(MakePreviewFeatureKey("SquarePressurePad", tileX, tileY, null));
  }

  private void BlitPressurePadF3IntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || !IsPressurePadF3ReferencePose() || !pressurePadF3Enabled)
      return;
    const string assetPath =
        "Assets/Art/Ornaments/Square_Pressure_Pad_F3_26x6.png";
    Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    if (sprite == null)
    {
      LogMissingArtworkCyan("PRESSURE PAD F3: missing asset: " + assetPath);
      return;
    }
    if (sprite.width != 26 || sprite.height != 6 || !sprite.isReadable)
    {
      LogMissingArtworkCyan("PRESSURE PAD F3: expected readable 26x6 image: " + assetPath);
      return;
    }
    BlitGroundDecoration(pixels, sprite, pressurePadF3X, pressurePadF3Y, pressurePadF3Mirror, 3);
  }

  // Three squares ahead, one to the side. The native art is the left lane.
  private void BlitPressurePadF3SideIntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || previewMiniMap == null || previewPressurePadFloors.Count == 0) return;
    const string assetPath =
        "Assets/Art/Ornaments/Square_Pressure_Pad_F3_side_40x6.png";
    for (int lane = -1; lane <= 1; lane += 2)
    {
      Viewport17Cell cell = SampleViewport17Cell(lane, 3);
      if (!cell.IsInside || !IsFloorOrnamentProjectionVisibleInCurrentPose(
          previewPressurePadFloors, cell.MapX, cell.MapY, 3, lane, true)) continue;
      Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
      if (sprite == null || !sprite.isReadable || sprite.width != 40 || sprite.height != 6)
      {
        LogMissingArtworkCyan("PRESSURE PAD F3 side: expected readable 40x6 image: " + assetPath);
        return;
      }
      if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
      string side = lane < 0 ? "Left" : "Right";
      string key = "FloorOrnamentProjection:SquarePressurePad:F3Side:" + side;
      if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return;
      string feature = MakePreviewFeatureKey("SquarePressurePad", cell.MapX, cell.MapY, null);
      // Starting position estimated from the nearer lanes; adjust in ViewEdit.
      var reference = new Vector2Int(lane < 0 ? 42 : DungeonViewportWidth - sprite.width - 42,
          pressurePadF3Y);
      bool mirror = lane > 0;
      renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
      {
        caption = "PressurePad F3 " + (lane < 0 ? "L " : "R ") + cell.MapX + "," + cell.MapY
            + " " + ShortFacingLabel(previewFacing),
        featureKey = feature, offsetKey = key, reference = reference, offset = offset,
        inspectionSource = sprite, inspectionMirror = mirror
      });
      if (!IsPreviewFeatureEnabled(feature)) continue;
      Vector2Int dest = reference + offset;
      BlitGroundDecoration(pixels, sprite, dest.x, dest.y, mirror, 3);
    }
  }

  private bool SavePressurePadF3Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("PRESSURE PAD F3 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string PressurePadF3Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("PRESSURE PAD F3 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("PRESSURE PAD F3 Apply: malformed saved constant");
        return false;
      }
      string accepted = pressurePadF3X + "|" + pressurePadF3Y + "|"
          + (pressurePadF3Mirror ? "true" : "false") + "|"
          + (pressurePadF3Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Do not report success unless the permanent .cs value really matches.
      if (!TryReadSavedStairCalibration("PressurePadF3Accepted", out string verified)
          || verified != accepted)
      {
        Debug.LogError("PRESSURE PAD F3 Apply: saved value verification failed: " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(PressurePadF3Prefs + "X", pressurePadF3X);
      EditorPrefs.SetInt(PressurePadF3Prefs + "Y", pressurePadF3Y);
      EditorPrefs.SetBool(PressurePadF3Prefs + "Mirror", pressurePadF3Mirror);
      EditorPrefs.SetBool(PressurePadF3Prefs + "Enabled", pressurePadF3Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("PRESSURE PAD F3 Apply: " + exception);
      return false;
    }
  }

  private void DrawPressurePadF3CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("PressurePadF3Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("PRESSURE PAD F3: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = GetPressurePadViewEditCaption("F3", 3, 0);
    DrawFeatureInspectionCaption(caption, style, AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Ornaments/Square_Pressure_Pad_F3_26x6.png"), pressurePadF3Mirror);
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = pressurePadF3Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", pressurePadF3Enabled, pressurePadF3Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = pressurePadF3X != acceptedX ? Color.red : oldColor;
    int x = pressurePadF3X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = pressurePadF3Y != acceptedY ? Color.red : oldColor;
    int y = pressurePadF3Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = pressurePadF3Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", pressurePadF3Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != pressurePadF3Enabled || (xChanged && x != pressurePadF3X)
        || (yChanged && y != pressurePadF3Y) || mirror != pressurePadF3Mirror)
    {
      pressurePadF3Enabled = enabled;
      pressurePadF3X = x;
      pressurePadF3Y = y;
      pressurePadF3Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SavePressurePadF3Calibration();
  }

  private void LoadPressurePadS1AcceptedCalibration()
  {
    if (TryReadSavedStairCalibration("PressurePadS1Accepted", out string pressurePadSaved))
    {
      string[] values = pressurePadSaved.Split('|');
      if (values.Length == 4
          && int.TryParse(values[0], out int savedPadX)
          && int.TryParse(values[1], out int savedPadY)
          && bool.TryParse(values[2], out bool savedPadMirror)
          && bool.TryParse(values[3], out bool savedPadEnabled))
      {
        pressurePadS1X = savedPadX;
        pressurePadS1Y = savedPadY;
        pressurePadS1Mirror = savedPadMirror;
        pressurePadS1Enabled = savedPadEnabled;
      }
      else
        Debug.LogError("PRESSURE PAD S1: invalid accepted calibration: " + pressurePadSaved);
    }
    else
      Debug.LogError("PRESSURE PAD S1: accepted calibration could not be loaded from source");
  }

  // Floor ornaments are on map tiles, not on fixed player poses.
  // S1 is two steps ahead and one tile left, regardless of player facing.
  private bool IsPressurePadS1ReferencePose()
  {
    if (previewMiniMap == null || previewPressurePadFloors.Count == 0)
      return false;

    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    // Left relative to facing is (forwardY, -forwardX) in map coordinates.
    int tileX = previewX + 2 * forwardX + forwardY;
    int tileY = previewY + 2 * forwardY - forwardX;
    return IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPressurePadFloors, tileX, tileY, 2, -1)
        && IsPreviewFeatureEnabled(MakePreviewFeatureKey("SquarePressurePad", tileX, tileY, null));
  }

  private void BlitPressurePadS1IntoPreview(Color32[] pixels)
  {
    if (pixels == null || previewMiniMap == null) return;
    bool drawLeft = IsPressurePadS1ReferencePose() && pressurePadS1Enabled;
    Viewport17Cell right = SampleViewport17Cell(1, 2);
    bool hasRight = right.IsInside && IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPressurePadFloors, right.MapX, right.MapY, 2, 1);
    if (!drawLeft && !hasRight) return;
    const string assetPath =
        "Assets/Art/Ornaments/Square_Pressure_Pad_S2_60x11.png";
    Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    if (sprite == null)
    {
      LogMissingArtworkCyan("PRESSURE PAD S1: missing asset: " + assetPath);
      return;
    }
    if (sprite.width != 60 || sprite.height != 11 || !sprite.isReadable)
    {
      LogMissingArtworkCyan("PRESSURE PAD S1: expected readable 60x11 image: " + assetPath);
      return;
    }
    // Both lanes share the native image and the existing clipped floor blit.
    if (drawLeft)
      BlitGroundDecoration(pixels, sprite, pressurePadS1X, pressurePadS1Y, pressurePadS1Mirror, 2);
    if (!hasRight || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    const string key = "FloorOrnamentProjection:SquarePressurePad:S1:Right";
    string feature = MakePreviewFeatureKey("SquarePressurePad", right.MapX, right.MapY, null);
    if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return;
    // Symmetric candidate anchor; independent right-lane calibration in ViewEdit.
    var reference = new Vector2Int(DungeonViewportWidth - sprite.width - pressurePadS1X,
        pressurePadS1Y);
    bool mirror = !pressurePadS1Mirror;
    renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
    {
      caption = "PressurePad F2 R " + right.MapX + "," + right.MapY + " " + ShortFacingLabel(previewFacing),
      featureKey = feature, offsetKey = key, reference = reference, offset = offset,
      inspectionSource = sprite, inspectionMirror = mirror
    });
    if (!IsPreviewFeatureEnabled(feature)) return;
    Vector2Int dest = reference + offset;
    BlitGroundDecoration(pixels, sprite, dest.x, dest.y, mirror, 2);
  }

  // D23I: native F1 lateral floor projection, graphic 395. The right-hand
  // reference matches all 208 opaque DOS screenshot pixels at X199/Y130
  // (full GameView coordinates). Left geometry is its symmetric candidate.
  private void BlitPressurePadF1LateralIntoPreview(Color32[] pixels)
  {
    if (pixels == null || previewMiniMap == null || previewPressurePadFloors.Count == 0) return;
    for (int lane = -1; lane <= 1; lane += 2)
    {
      Viewport17Cell cell = SampleViewport17Cell(lane, 1);
      if (!cell.IsInside || !IsFloorOrnamentProjectionVisibleInCurrentPose(
          previewPressurePadFloors, cell.MapX, cell.MapY, 1, lane)) continue;
      const string path = "Assets/Art/Ornaments/Square_Pressure_Pad_S1_25x20.png";
      Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
      if (sprite == null || !sprite.isReadable || sprite.width != 25 || sprite.height != 20)
      {
        LogMissingArtworkCyan("PRESSURE PAD F1 lateral: expected readable 25x20 image: " + path);
        return;
      }
      if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
      bool mirror = lane > 0;
      string key = "FloorOrnamentProjection:SquarePressurePad:F1:" + (mirror ? "Right" : "Left");
      string feature = MakePreviewFeatureKey("SquarePressurePad", cell.MapX, cell.MapY, null);
      if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) continue;
      var reference = new Vector2Int(mirror ? DungeonViewportWidth - sprite.width : 0, 130);
      renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
      {
        caption = "PressurePad F1 " + (mirror ? "R" : "L") + " " + cell.MapX + "," + cell.MapY + " " + ShortFacingLabel(previewFacing),
        featureKey = feature, offsetKey = key, reference = reference, offset = offset,
        inspectionSource = sprite, inspectionMirror = mirror
      });
      if (!IsPreviewFeatureEnabled(feature)) continue;
      Vector2Int dest = reference + offset;
      BlitGroundDecoration(pixels, sprite, dest.x, dest.y, mirror, 1);
    }
  }

  private bool SavePressurePadS1Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("PRESSURE PAD S1 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string PressurePadS1Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("PRESSURE PAD S1 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("PRESSURE PAD S1 Apply: malformed saved constant");
        return false;
      }
      string accepted = pressurePadS1X + "|" + pressurePadS1Y + "|"
          + (pressurePadS1Mirror ? "true" : "false") + "|"
          + (pressurePadS1Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Do not report success unless the permanent .cs value really matches.
      if (!TryReadSavedStairCalibration("PressurePadS1Accepted", out string verified)
          || verified != accepted)
      {
        Debug.LogError("PRESSURE PAD S1 Apply: saved value verification failed: " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(PressurePadS1Prefs + "X", pressurePadS1X);
      EditorPrefs.SetInt(PressurePadS1Prefs + "Y", pressurePadS1Y);
      EditorPrefs.SetBool(PressurePadS1Prefs + "Mirror", pressurePadS1Mirror);
      EditorPrefs.SetBool(PressurePadS1Prefs + "Enabled", pressurePadS1Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("PRESSURE PAD S1 Apply: " + exception);
      return false;
    }
  }

  private void DrawPressurePadS1CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("PressurePadS1Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("PRESSURE PAD S1: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = GetPressurePadViewEditCaption("S1:Left", 2, -1);
    DrawFeatureInspectionCaption(caption, style, AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Ornaments/Square_Pressure_Pad_S2_60x11.png"), pressurePadS1Mirror);
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = pressurePadS1Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", pressurePadS1Enabled, pressurePadS1Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = pressurePadS1X != acceptedX ? Color.red : oldColor;
    int x = pressurePadS1X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = pressurePadS1Y != acceptedY ? Color.red : oldColor;
    int y = pressurePadS1Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = pressurePadS1Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", pressurePadS1Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != pressurePadS1Enabled || (xChanged && x != pressurePadS1X)
        || (yChanged && y != pressurePadS1Y) || mirror != pressurePadS1Mirror)
    {
      pressurePadS1Enabled = enabled;
      pressurePadS1X = x;
      pressurePadS1Y = y;
      pressurePadS1Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SavePressurePadS1Calibration();
  }

  // D24S: one native stair artwork loader/blitter for all calibrated projections.
  // Phase controls composition; geometry predicates are shared with ViewEdit.
  // Native stair crops already contain their depth colours; do not rescale.
  private void DrawNativeStairProjection(Color32[] pixels, string path,
      int width, int height, int x, int topY, bool mirror, bool viewportY)
  {
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || texture.width != width || texture.height != height || !texture.isReadable)
    {
      LogMissingArtworkCyan("STAIRS: expected readable " + width + "x" + height + " at " + path);
      return;
    }
    int y = viewportY ? DungeonViewportHeight - topY - height
        : DisplayYToUnityY(topY, height);
    BlitPieceIntoPreview(pixels, texture, x, y, mirror);
  }

  private void DrawStairProjections(Color32[] pixels, StairProjectionPhase phase)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null) return;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null) return;
    const string root = "Assets/Art/Walls/Stairs/";
    switch (phase)
    {
      case StairProjectionPhase.Far:
        DrawSideStairs(pixels, 2, false);
        DrawSideStairs(pixels, 2, true);
        break;
      case StairProjectionPhase.BeforeRightWall:
        DrawSideStairs(pixels, 1, true);
        break;
      case StairProjectionPhase.RightWallReplacement:
        if (IsStairsDownRightD1ForCurrentPose())
          DrawNativeStairProjection(pixels, root + "Stairs_Down_Front_D1_32x91.png", 32, 91,
              stairsS1X, stairsS1TopY, stairsS1Mirror, true);
        break;
      case StairProjectionPhase.Near:
        if (IsStairsDownF1NeededForCurrentPose() && stairsDownF1PreviewEnabled)
          DrawNativeStairProjection(pixels, StairsDownF1AssetPath, 152, 92,
              stairsDownF1PreviewX, stairsDownF1PreviewDisplayY, false, false);
        if (IsStairsDownS1LeftVisible())
          DrawNativeStairProjection(pixels, root + "Stairs_Down_Front_D1_32x91.png", 32, 91,
              stairsS1LeftX, stairsS1LeftTopY, stairsS1LeftMirror, true);
        DrawSideStairs(pixels, 0, true);
        DrawSideStairs(pixels, 0, false);
        break;
      case StairProjectionPhase.NearAfterPads:
        if (IsStairsUpF1Visible() && stairsUpF1Enabled)
          DrawNativeStairProjection(pixels, root + "StairsUp_F1_160x100.png", 160, 100,
              stairsUpF1X, stairsUpF1Y, stairsUpF1Mirror, false);
        if (IsStairsUpFrontS1Visible() && stairsUpFrontS1Enabled)
          DrawNativeStairProjection(pixels, root + "StairsUp_Front_S1_32x100.png", 32, 100,
              stairsUpFrontS1X, stairsUpFrontS1Y, stairsUpFrontS1Mirror, false);
        if (IsStairsUpFrontS1LeftVisible() && stairsUpFrontS1LeftEnabled)
          DrawNativeStairProjection(pixels, root + "StairsUp_Front_S1_32x100.png", 32, 100,
              stairsUpFrontS1LeftX, stairsUpFrontS1LeftY, stairsUpFrontS1LeftMirror, false);
        if (IsStairsUpStandingVisible() && stairsUpS2LeftEnabled)
          DrawNativeStairProjection(pixels, root + "Stairs_S0_30x44.png", 30, 44,
              stairsUpS2LeftX, stairsUpS2LeftY, stairsUpS2LeftMirror, false);
        if (IsStairsUpStandingVisible() && stairsUpS2RightEnabled)
          DrawNativeStairProjection(pixels, root + "Stairs_S0_30x44.png", 30, 44,
              stairsUpS2RightX, stairsUpS2RightY, stairsUpS2RightMirror, false);
        if (IsStairsDownStandingVisible() && stairsLevel0S0LeftEnabled)
          DrawNativeStairProjection(pixels, root + "Stairs_Down_S0_30x60.png", 30, 60,
              stairsLevel0S0LeftX, stairsLevel0S0LeftY, stairsLevel0S0LeftMirror, false);
        if (IsStairsDownStandingVisible() && stairsLevel0S0RightEnabled)
          DrawNativeStairProjection(pixels, root + "Stairs_Down_S0_30x60.png", 30, 60,
              stairsLevel0S0RightX, stairsLevel0S0RightY, stairsLevel0S0RightMirror, false);
        break;
    }
  }

  // Stairs seen from the side (owner 2026-12-31: one rule for every place).
  // One entry per distance: the picture and its place on the LEFT, on the
  // 320x200 screen. The right side is always the mirror image of the left.
  // As in CSBwin, only one square ahead has separate up and down pictures.
  // Drawing and the ViewEdit rows both ask here, so they list the same pieces.
  // The positions are in SideStairsAccepted (ViewportLayoutEditor.cs).
  [System.NonSerialized] private Vector2Int[] sideStairsLeft; // unsaved edits included

  private static int SideStairsEntry(int depth, bool up)
  {
    return depth == 0 ? 0 : depth == 1 ? (up ? 1 : 2) : 3;
  }

  private static Vector2Int[] ParseSideStairs(string text)
  {
    string[] entries = text.Split(';');
    var result = new Vector2Int[entries.Length];
    for (int i = 0; i < entries.Length; i++)
    {
      string[] values = entries[i].Split(',');
      result[i] = new Vector2Int(int.Parse(values[0]), int.Parse(values[1]));
    }
    return result;
  }

  private Vector2Int[] SideStairsLeft()
  {
    return sideStairsLeft ??= ParseSideStairs(SideStairsAccepted);
  }

  // Saves one entry; unsaved edits of the other entries stay unsaved.
  private bool SaveSideStairs(int entry)
  {
    if (!TryReadSavedStairCalibration("SideStairsAccepted", out string old)) return false;
    Vector2Int[] saved = ParseSideStairs(old);
    saved[entry] = SideStairsLeft()[entry];
    string[] parts = System.Array.ConvertAll(saved, p => p.x + "," + p.y);
    string token = "private const string SideStairsAccepted = \"";
    string sourcePath = GetThisEditorSourceAssetPath();
    try
    {
      string source = File.ReadAllText(sourcePath);
      string updated = source.Replace(token + old + "\"", token + string.Join(";", parts) + "\"");
      if (updated == source) return true;
      WriteViewEditTextWithTimestamp(sourcePath, updated);
      AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("SIDE STAIRS Apply: " + exception);
      return false;
    }
  }

  private bool TryGetSideStairs(int depth, bool rightSide, out bool up,
      out string name, out int width, out int height, out int x, out int y,
      out int mapX, out int mapY, out string key)
  {
    int lane = rightSide ? 1 : -1;
    name = null;
    key = null;
    width = height = x = y = mapX = mapY = 0;
    up = HasVisibleStairs(lane, depth, true, false);
    if (!up && !HasVisibleStairs(lane, depth, false, false)) return false;

    if (depth == 0)
    {
      name = "Stairs_Side_D0L_16x13"; width = 16; height = 13;
    }
    else if (depth == 1 && up)
    {
      name = "StairsUp_S2_20x43"; width = 20; height = 43;
    }
    else if (depth == 1)
    {
      name = "Stairsdown_S2_20x39"; width = 20; height = 39;
    }
    else
    {
      name = "Stairsdown_S3_16x5"; width = 16; height = 5;
    }
    Vector2Int left = SideStairsLeft()[SideStairsEntry(depth, up)];
    x = rightSide ? DungeonViewportWidth - left.x - width : left.x;
    y = left.y;
    Viewport17Cell cell = SampleViewport17Cell(lane, depth);
    mapX = cell.MapX;
    mapY = cell.MapY;
    key = MakePreviewFeatureKey("StairsSide", mapX, mapY, null);
    return true;
  }

  private void DrawSideStairs(Color32[] pixels, int depth, bool rightSide)
  {
    if (!TryGetSideStairs(depth, rightSide, out _, out string name, out int width,
        out int height, out int x, out int y, out _, out _, out string key)
        || !IsPreviewFeatureEnabled(key)) return;
    DrawNativeStairProjection(pixels, "Assets/Art/Walls/Stairs/" + name + ".png",
        width, height, x, y, rightSide, false);
  }

  // One ViewEdit row for every side stair piece in view. X/Y change the shared
  // table, so the edit applies to both sides and to every such place.
  private void DrawSideStairsRows()
  {
    if (!TryReadSavedStairCalibration("SideStairsAccepted", out string accepted)) return;
    Vector2Int[] saved = ParseSideStairs(accepted);
    bool refresh = false;
    for (int depth = 0; depth <= 2; depth++)
      for (int side = 0; side < 2; side++)
      {
        bool rightSide = side == 1;
        if (!TryGetSideStairs(depth, rightSide, out bool up, out _, out int width,
            out _, out int x, out int y, out _, out _, out string key))
          continue;
        int entry = SideStairsEntry(depth, up);
        bool dirty = SideStairsLeft()[entry] != saved[entry];
        EditorGUILayout.BeginHorizontal();
        var style = new GUIStyle(EditorStyles.boldLabel);
        style.normal.textColor = Color.magenta;
        string caption = (up ? "Stairs Up D" : "Stairs Down D") + depth + " "
            + (rightSide ? "R " : "L ") + previewFacing.ToString().Substring(0, 1);
        GUILayout.Label(caption, style, GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
        bool enabled = IsPreviewFeatureEnabled(key);
        bool nextEnabled = DrawCompactMouseOnlyToggle("Set", enabled, false);
        int nextX = x, nextY = y;
        DrawIntStepperInline("X", ref nextX, 1, dirty, true, 19f, 34f);
        DrawIntStepperInline("Y", ref nextY, 1, dirty, true, 19f, 34f);
        bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
        NoteContentRight();
        EditorGUILayout.EndHorizontal();
        if (enabled != nextEnabled)
        {
          SetPreviewFeatureEnabled(key, nextEnabled);
          previewEnabledChangedThisFrame = true;
          refresh = true;
        }
        if (nextX != x || nextY != y)
        {
          // The right side is the mirror image, so turn X back into the left X.
          SideStairsLeft()[entry] = new Vector2Int(
              rightSide ? DungeonViewportWidth - nextX - width : nextX, nextY);
          refresh = true;
        }
        else if (apply && SaveSideStairs(entry))
          refresh = true;
      }
    if (!refresh) return;
    previewPositionChangedThisFrame = true;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private bool HasVisibleStairs(int lane, int depth, bool up, bool front)
  {
    if (previewMiniMap == null) return false;
    Viewport17Cell cell = SampleViewport17Cell(lane, depth);
    if (!cell.IsInside || !cell.HasStairs || cell.StairsUp != up) return false;
    DungeonTile tile = previewMiniMap.GetTile(cell.MapX, cell.MapY);
    bool northSouth = (tile.Raw & 8) != 0;
    bool facingNorthSouth = previewFacing == DungeonFacing.North
        || previewFacing == DungeonFacing.South;
    if ((northSouth == facingNorthSouth) != front) return false;
    // Reject deeper geometry behind the center wall; the wall pass handles
    // partial side occlusion. Do not reject an entire side lane merely
    // because a nearer lateral wall exists: it can be partially visible.
    for (int d = 1; d < depth; d++)
      if (IsViewport17Solid(SampleViewport17Cell(0, d))) return false;
    return true;
  }

  private bool IsStairsUpF1Visible()
  {
    return HasVisibleStairs(0, 1, true, true);
  }


  private bool SaveStairsUpF1Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP F1 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpF1Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP F1 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP F1 Apply: malformed saved constant");
        return false;
      }
      string accepted = stairsUpF1X + "|" + stairsUpF1Y + "|"
          + (stairsUpF1Mirror ? "true" : "false") + "|"
          + (stairsUpF1Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Apply succeeds only if the accepted value was actually written.
      // Do not acknowledge a failed write or silently use stale EditorPrefs.
      string persistedSource = File.ReadAllText(sourcePath);
      string persistedToken = token + accepted + "\"";
      if (persistedSource.IndexOf(persistedToken,
          System.StringComparison.Ordinal) < 0)
      {
        Debug.LogError("STAIRS UP F1 Apply: saved calibration verification failed");
        return false;
      }
      EditorPrefs.SetInt(StairsUpF1Prefs + "X", stairsUpF1X);
      EditorPrefs.SetInt(StairsUpF1Prefs + "Y", stairsUpF1Y);
      EditorPrefs.SetBool(StairsUpF1Prefs + "Mirror", stairsUpF1Mirror);
      EditorPrefs.SetBool(StairsUpF1Prefs + "Enabled", stairsUpF1Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP F1 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpF1CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpF1Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP F1: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_F1 (160x100)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = stairsUpF1Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpF1Enabled, stairsUpF1Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpF1X != acceptedX ? Color.red : oldColor;
    int x = stairsUpF1X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpF1Y != acceptedY ? Color.red : oldColor;
    int y = stairsUpF1Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpF1Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpF1Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpF1Enabled || (xChanged && x != stairsUpF1X)
        || (yChanged && y != stairsUpF1Y) || mirror != stairsUpF1Mirror)
    {
      stairsUpF1Enabled = enabled;
      stairsUpF1X = x;
      stairsUpF1Y = y;
      stairsUpF1Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpF1Calibration();
  }

  // S1 front-side projection: the staircase is one tile forward and
  // one tile to the viewer's right (or left). The map defines the stair
  // type; absolute player coordinates and dungeon level do not.
  private bool HasStairsUpFrontS1AtSide(bool rightSide)
  {
    int lane = rightSide ? 1 : -1;
    return HasVisibleStairs(lane, 1, true, true)
        && !IsViewport17Solid(SampleViewport17Cell(lane, 0));
  }

  private bool IsStairsUpFrontS1Visible()
  {
    return HasStairsUpFrontS1AtSide(true);
  }


  private bool SaveStairsUpFrontS1Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S1 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS1Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S1 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S1 Apply: malformed saved constant");
        return false;
      }
      string accepted = stairsUpFrontS1X + "|" + stairsUpFrontS1Y + "|"
          + (stairsUpFrontS1Mirror ? "true" : "false") + "|"
          + (stairsUpFrontS1Enabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS1Prefs + "X", stairsUpFrontS1X);
      EditorPrefs.SetInt(StairsUpFrontS1Prefs + "Y", stairsUpFrontS1Y);
      EditorPrefs.SetBool(StairsUpFrontS1Prefs + "Mirror", stairsUpFrontS1Mirror);
      EditorPrefs.SetBool(StairsUpFrontS1Prefs + "Enabled", stairsUpFrontS1Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S1 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS1CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS1Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S1: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_Front_S1 (32x100)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = stairsUpFrontS1Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS1Enabled, stairsUpFrontS1Enabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS1X != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS1X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS1Y != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS1Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS1Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS1Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS1Enabled || (xChanged && x != stairsUpFrontS1X)
        || (yChanged && y != stairsUpFrontS1Y) || mirror != stairsUpFrontS1Mirror)
    {
      stairsUpFrontS1Enabled = enabled;
      stairsUpFrontS1X = x;
      stairsUpFrontS1Y = y;
      stairsUpFrontS1Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS1Calibration();
  }

  private bool IsStairsUpFrontS1LeftVisible()
  {
    return HasStairsUpFrontS1AtSide(false);
  }


  private bool SaveStairsUpFrontS1LeftCalibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S1 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS1LeftAccepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S1 Apply: expected exactly one saved constant");
        return false;
      }
      int start = begin + token.Length;
      int end = source.IndexOf('"', start);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S1 Apply: malformed saved constant");
        return false;
      }
      string accepted = stairsUpFrontS1LeftX + "|" + stairsUpFrontS1LeftY + "|"
          + (stairsUpFrontS1LeftMirror ? "true" : "false") + "|"
          + (stairsUpFrontS1LeftEnabled ? "true" : "false");
      string updated = source.Substring(0, start) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS1LeftPrefs + "X", stairsUpFrontS1LeftX);
      EditorPrefs.SetInt(StairsUpFrontS1LeftPrefs + "Y", stairsUpFrontS1LeftY);
      EditorPrefs.SetBool(StairsUpFrontS1LeftPrefs + "Mirror", stairsUpFrontS1LeftMirror);
      EditorPrefs.SetBool(StairsUpFrontS1LeftPrefs + "Enabled", stairsUpFrontS1LeftEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S1 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS1LeftCalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS1LeftAccepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S1: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_Front_S1 L (32x100)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float setWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = setWidth;
    GUI.contentColor = stairsUpFrontS1LeftEnabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS1LeftEnabled, stairsUpFrontS1LeftEnabled,
        GUILayout.Width(setWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS1LeftX != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS1LeftX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS1LeftY != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS1LeftY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS1LeftMirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS1LeftMirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS1LeftEnabled || (xChanged && x != stairsUpFrontS1LeftX)
        || (yChanged && y != stairsUpFrontS1LeftY) || mirror != stairsUpFrontS1LeftMirror)
    {
      stairsUpFrontS1LeftEnabled = enabled;
      stairsUpFrontS1LeftX = x;
      stairsUpFrontS1LeftY = y;
      stairsUpFrontS1LeftMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS1LeftCalibration();
  }

  // S2 is the side-on view of an up staircase one tile ahead and one
  // tile sideways. Currently calibrated for the East/West projection;
  // South-facing diagonal views use the separate S1 front-side artwork.
  // Both GameView and ViewEdit call this same geometry predicate.
  private bool HasStairsUpS2AtSide(bool rightSide)
  {
    return HasVisibleStairs(rightSide ? 1 : -1, 1, true, false);
  }

  private bool IsStairsUpFrontS2Visible()
  {
    return HasStairsUpS2AtSide(false);
  }


  private bool SaveStairsUpFrontS2Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S2 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS2Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S2 Apply: expected exactly one StairsUpFrontS2Accepted");
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S2 Apply: malformed StairsUpFrontS2Accepted");
        return false;
      }
      string accepted = stairsUpFrontS2X + "|" + stairsUpFrontS2Y + "|"
          + (stairsUpFrontS2Mirror ? "true" : "false") + "|"
          + (stairsUpFrontS2Enabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS2Prefs + "X", stairsUpFrontS2X);
      EditorPrefs.SetInt(StairsUpFrontS2Prefs + "Y", stairsUpFrontS2Y);
      EditorPrefs.SetBool(StairsUpFrontS2Prefs + "Mirror", stairsUpFrontS2Mirror);
      EditorPrefs.SetBool(StairsUpFrontS2Prefs + "Enabled", stairsUpFrontS2Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S2 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS2CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS2Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S2: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_S2 (20x43)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsUpFrontS2Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS2Enabled, stairsUpFrontS2Enabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS2X != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS2X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS2Y != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS2Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS2Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS2Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS2Enabled || (xChanged && x != stairsUpFrontS2X)
        || (yChanged && y != stairsUpFrontS2Y) || mirror != stairsUpFrontS2Mirror)
    {
      stairsUpFrontS2Enabled = enabled;
      stairsUpFrontS2X = x;
      stairsUpFrontS2Y = y;
      stairsUpFrontS2Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS2Calibration();
  }

  private bool IsStairsUpFrontS2RightVisible()
  {
    return HasStairsUpS2AtSide(true);
  }


  private bool SaveStairsUpFrontS2RightCalibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S2 RIGHT Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS2RightAccepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S2 RIGHT Apply: expected exactly one StairsUpFrontS2RightAccepted");
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S2 RIGHT Apply: malformed StairsUpFrontS2RightAccepted");
        return false;
      }
      string accepted = stairsUpFrontS2RightX + "|" + stairsUpFrontS2RightY + "|"
          + (stairsUpFrontS2RightMirror ? "true" : "false") + "|"
          + (stairsUpFrontS2RightEnabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS2RightPrefs + "X", stairsUpFrontS2RightX);
      EditorPrefs.SetInt(StairsUpFrontS2RightPrefs + "Y", stairsUpFrontS2RightY);
      EditorPrefs.SetBool(StairsUpFrontS2RightPrefs + "Mirror", stairsUpFrontS2RightMirror);
      EditorPrefs.SetBool(StairsUpFrontS2RightPrefs + "Enabled", stairsUpFrontS2RightEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S2 RIGHT Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS2RightCalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS2RightAccepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S2 RIGHT: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_S2 R (20x43)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsUpFrontS2RightEnabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS2RightEnabled, stairsUpFrontS2RightEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS2RightX != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS2RightX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS2RightY != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS2RightY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS2RightMirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS2RightMirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS2RightEnabled || (xChanged && x != stairsUpFrontS2RightX)
        || (yChanged && y != stairsUpFrontS2RightY) || mirror != stairsUpFrontS2RightMirror)
    {
      stairsUpFrontS2RightEnabled = enabled;
      stairsUpFrontS2RightX = x;
      stairsUpFrontS2RightY = y;
      stairsUpFrontS2RightMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS2RightCalibration();
  }

  // S3 up-stair projection: two tiles forward and one tile to either side.
  // The original reference views are West/left and East/right. Restrict to
  // those verified facing axes until the North/South projections are calibrated.
  private bool HasStairsUpS3AtSide(bool rightSide)
  {
    return HasVisibleStairs(rightSide ? 1 : -1, 2, true, false);
  }

  private bool IsStairsUpFrontS3Visible()
  {
    return HasStairsUpS3AtSide(false);
  }


  private bool SaveStairsUpFrontS3Calibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S3 Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS3Accepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S3 Apply: expected exactly one StairsUpFrontS3Accepted");
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S3 Apply: malformed StairsUpFrontS3Accepted");
        return false;
      }
      string accepted = stairsUpFrontS3X + "|" + stairsUpFrontS3Y + "|"
          + (stairsUpFrontS3Mirror ? "true" : "false") + "|"
          + (stairsUpFrontS3Enabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS3Prefs + "X", stairsUpFrontS3X);
      EditorPrefs.SetInt(StairsUpFrontS3Prefs + "Y", stairsUpFrontS3Y);
      EditorPrefs.SetBool(StairsUpFrontS3Prefs + "Mirror", stairsUpFrontS3Mirror);
      EditorPrefs.SetBool(StairsUpFrontS3Prefs + "Enabled", stairsUpFrontS3Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S3 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS3CalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS3Accepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S3: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_S3 (16x5)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsUpFrontS3Enabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS3Enabled, stairsUpFrontS3Enabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS3X != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS3X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS3Y != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS3Y;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS3Mirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS3Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS3Enabled || (xChanged && x != stairsUpFrontS3X)
        || (yChanged && y != stairsUpFrontS3Y) || mirror != stairsUpFrontS3Mirror)
    {
      stairsUpFrontS3Enabled = enabled;
      stairsUpFrontS3X = x;
      stairsUpFrontS3Y = y;
      stairsUpFrontS3Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS3Calibration();
  }

  private bool IsStairsUpFrontS3RightVisible()
  {
    return HasStairsUpS3AtSide(true);
  }


  private bool SaveStairsUpFrontS3RightCalibration()
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP FRONT S3 RIGHT Apply: source script missing: " + sourcePath);
      return false;
    }
    const string token = "private const string StairsUpFrontS3RightAccepted = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP FRONT S3 RIGHT Apply: expected exactly one StairsUpFrontS3RightAccepted");
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP FRONT S3 RIGHT Apply: malformed StairsUpFrontS3RightAccepted");
        return false;
      }
      string accepted = stairsUpFrontS3RightX + "|" + stairsUpFrontS3RightY + "|"
          + (stairsUpFrontS3RightMirror ? "true" : "false") + "|"
          + (stairsUpFrontS3RightEnabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      EditorPrefs.SetInt(StairsUpFrontS3RightPrefs + "X", stairsUpFrontS3RightX);
      EditorPrefs.SetInt(StairsUpFrontS3RightPrefs + "Y", stairsUpFrontS3RightY);
      EditorPrefs.SetBool(StairsUpFrontS3RightPrefs + "Mirror", stairsUpFrontS3RightMirror);
      EditorPrefs.SetBool(StairsUpFrontS3RightPrefs + "Enabled", stairsUpFrontS3RightEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP FRONT S3 RIGHT Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpFrontS3RightCalibrationRow()
  {
    if (!TryReadSavedStairCalibration("StairsUpFrontS3RightAccepted", out string accepted))
      return;
    string[] saved = accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP FRONT S3 RIGHT: invalid saved calibration in source");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    const string caption = "StairsUp_S3 R (16x5)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsUpFrontS3RightEnabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", stairsUpFrontS3RightEnabled, stairsUpFrontS3RightEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsUpFrontS3RightX != acceptedX ? Color.red : oldColor;
    int x = stairsUpFrontS3RightX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsUpFrontS3RightY != acceptedY ? Color.red : oldColor;
    int y = stairsUpFrontS3RightY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsUpFrontS3RightMirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsUpFrontS3RightMirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsUpFrontS3RightEnabled || (xChanged && x != stairsUpFrontS3RightX)
        || (yChanged && y != stairsUpFrontS3RightY) || mirror != stairsUpFrontS3RightMirror)
    {
      stairsUpFrontS3RightEnabled = enabled;
      stairsUpFrontS3RightX = x;
      stairsUpFrontS3RightY = y;
      stairsUpFrontS3RightMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpFrontS3RightCalibration();
  }

  private bool IsStairsUpStandingVisible()
  {
    return HasVisibleStairs(0, 0, true, true);
  }


  private bool SaveStairsUpS2Calibration(bool right)
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS UP S2 Apply: source script missing: " + sourcePath);
      return false;
    }
    string fieldName = right ? "StairsUpS2RightAccepted" : "StairsUpS2LeftAccepted";
    string prefix = right ? StairsUpS2RightPrefs : StairsUpS2LeftPrefs;
    int x = right ? stairsUpS2RightX : stairsUpS2LeftX;
    int y = right ? stairsUpS2RightY : stairsUpS2LeftY;
    bool mirror = right ? stairsUpS2RightMirror : stairsUpS2LeftMirror;
    bool enabled = right ? stairsUpS2RightEnabled : stairsUpS2LeftEnabled;
    string token = "private const string " + fieldName + " = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS UP S2 Apply: expected exactly one " + fieldName);
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS UP S2 Apply: malformed " + fieldName);
        return false;
      }
      string accepted = x + "|" + y + "|" + (mirror ? "true" : "false")
          + "|" + (enabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Verify the persistent .cs write before marking the calibration applied.
      string persisted = File.ReadAllText(sourcePath);
      if (persisted != updated)
      {
        Debug.LogError("STAIRS Apply: calibration did not persist in " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(prefix + "X", x);
      EditorPrefs.SetInt(prefix + "Y", y);
      EditorPrefs.SetBool(prefix + "Mirror", mirror);
      EditorPrefs.SetBool(prefix + "Enabled", enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS UP S2 Apply: " + exception);
      return false;
    }
  }

  // Read the persisted calibration from the source file rather than a stale
  // compiled constant. Apply changes the .cs file before Unity recompiles.
  private bool TryReadSavedStairCalibration(string fieldName, out string accepted)
  {
    accepted = null;
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS Apply: source script missing: " + sourcePath);
      return false;
    }
    string token = "private const string " + fieldName + " = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS Apply: expected exactly one " + fieldName);
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS Apply: invalid saved calibration " + fieldName);
        return false;
      }
      accepted = source.Substring(valueStart, end - valueStart);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsUpS2CalibrationRow(bool right)
  {
    if (!TryReadSavedStairCalibration(
        right ? "StairsUpS2RightAccepted" : "StairsUpS2LeftAccepted",
        out string savedValue))
      return;
    // Once Apply has saved the .cs file, retain the accepted value across
    // Unity's assembly reload. The source remains the permanent record.
    string acceptedPrefsKey = (right ? StairsUpS2RightPrefs : StairsUpS2LeftPrefs) + "Accepted";
    if (EditorPrefs.HasKey(acceptedPrefsKey))
      savedValue = EditorPrefs.GetString(acceptedPrefsKey);
    string[] saved = savedValue.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS UP S2: invalid saved calibration in source");
      return;
    }
    int currentX = right ? stairsUpS2RightX : stairsUpS2LeftX;
    int currentY = right ? stairsUpS2RightY : stairsUpS2LeftY;
    bool currentMirror = right ? stairsUpS2RightMirror : stairsUpS2LeftMirror;
    bool currentEnabled = right ? stairsUpS2RightEnabled : stairsUpS2LeftEnabled;
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = right ? "Stairs_S0 R (30x44)" : "Stairs_S0 L (30x44)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = currentEnabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", currentEnabled, currentEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = currentX != acceptedX ? Color.red : oldColor;
    int x = currentX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = currentY != acceptedY ? Color.red : oldColor;
    int y = currentY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = currentMirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", currentMirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != currentEnabled || (xChanged && x != currentX)
        || (yChanged && y != currentY) || mirror != currentMirror)
    {
      if (right)
      {
        stairsUpS2RightEnabled = enabled;
        stairsUpS2RightX = x;
        stairsUpS2RightY = y;
        stairsUpS2RightMirror = mirror;
      }
      else
      {
        stairsUpS2LeftEnabled = enabled;
        stairsUpS2LeftX = x;
        stairsUpS2LeftY = y;
        stairsUpS2LeftMirror = mirror;
      }
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsUpS2Calibration(right);
  }

  private bool IsStairsDownStandingVisible()
  {
    return HasVisibleStairs(0, 0, false, true);
  }


  private bool SaveStairsLevel0S0Calibration(bool right)
  {
    string sourcePath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
    {
      Debug.LogError("STAIRS DOWN LEVEL0 S0 Apply: source script missing: " + sourcePath);
      return false;
    }
    string fieldName = right ? "StairsLevel0S0RightAccepted" : "StairsLevel0S0LeftAccepted";
    string prefix = right ? StairsLevel0S0RightPrefs : StairsLevel0S0LeftPrefs;
    int x = right ? stairsLevel0S0RightX : stairsLevel0S0LeftX;
    int y = right ? stairsLevel0S0RightY : stairsLevel0S0LeftY;
    bool mirror = right ? stairsLevel0S0RightMirror : stairsLevel0S0LeftMirror;
    bool enabled = right ? stairsLevel0S0RightEnabled : stairsLevel0S0LeftEnabled;
    string token = "private const string " + fieldName + " = \"";
    try
    {
      string source = File.ReadAllText(sourcePath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS DOWN LEVEL0 S0 Apply: expected exactly one " + fieldName);
        return false;
      }
      int valueStart = begin + token.Length;
      int end = source.IndexOf('"', valueStart);
      if (end < 0)
      {
        Debug.LogError("STAIRS DOWN LEVEL0 S0 Apply: malformed " + fieldName);
        return false;
      }
      string accepted = x + "|" + y + "|" + (mirror ? "true" : "false")
          + "|" + (enabled ? "true" : "false");
      string updated = source.Substring(0, valueStart) + accepted + source.Substring(end);
      if (updated != source)
        WriteViewEditTextWithTimestamp(sourcePath, updated);
      // Verify the persistent .cs write before marking the calibration applied.
      string persisted = File.ReadAllText(sourcePath);
      if (persisted != updated)
      {
        Debug.LogError("STAIRS Apply: calibration did not persist in " + sourcePath);
        return false;
      }
      EditorPrefs.SetInt(prefix + "X", x);
      EditorPrefs.SetInt(prefix + "Y", y);
      EditorPrefs.SetBool(prefix + "Mirror", mirror);
      EditorPrefs.SetBool(prefix + "Enabled", enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS DOWN LEVEL0 S0 Apply: " + exception);
      return false;
    }
  }

  private void DrawStairsLevel0S0CalibrationRow(bool right)
  {
    if (!TryReadSavedStairCalibration(
        right ? "StairsLevel0S0RightAccepted" : "StairsLevel0S0LeftAccepted",
        out string savedValue))
      return;
    // The .cs source is the sole accepted calibration authority. An older
    // EditorPrefs Accepted value may be stale after recompilation or import.
    string[] saved = savedValue.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS DOWN LEVEL0 S0: invalid saved calibration in source");
      return;
    }
    int currentX = right ? stairsLevel0S0RightX : stairsLevel0S0LeftX;
    int currentY = right ? stairsLevel0S0RightY : stairsLevel0S0LeftY;
    bool currentMirror = right ? stairsLevel0S0RightMirror : stairsLevel0S0LeftMirror;
    bool currentEnabled = right ? stairsLevel0S0RightEnabled : stairsLevel0S0LeftEnabled;
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    string caption = right ? "Stairs_Down_S0 R (30x60)" : "Stairs_Down_S0 L (30x60)";
    GUILayout.Label(caption, style, GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = currentEnabled != acceptedEnabled ? Color.red : oldColor;
    bool enabled = DrawMouseOnlyToggle("Set", currentEnabled, currentEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = currentX != acceptedX ? Color.red : oldColor;
    int x = currentX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = currentY != acceptedY ? Color.red : oldColor;
    int y = currentY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = currentMirror != acceptedMirror ? Color.red : oldColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", currentMirror, GUILayout.Width(56f));
    GUI.contentColor = oldColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != currentEnabled || (xChanged && x != currentX)
        || (yChanged && y != currentY) || mirror != currentMirror)
    {
      if (right)
      {
        stairsLevel0S0RightEnabled = enabled;
        stairsLevel0S0RightX = x;
        stairsLevel0S0RightY = y;
        stairsLevel0S0RightMirror = mirror;
      }
      else
      {
        stairsLevel0S0LeftEnabled = enabled;
        stairsLevel0S0LeftX = x;
        stairsLevel0S0LeftY = y;
        stairsLevel0S0LeftMirror = mirror;
      }
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsLevel0S0Calibration(right);
  }

  private bool IsStairsDownD2RightVisible()
  {
    return HasVisibleStairs(1, 2, false, false);
  }



  // Temporary calibration only. Do not generalize this S2 side view
  // until the original and Unity images agree at the reference position.
  private bool IsStairsDownD1RightSideVisible()
  {
    return HasVisibleStairs(1, 1, false, false);
  }


  private bool SaveStairsdownS2AcceptedToSource()
  {
    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError("STAIRSDOWN S2 Apply: source script is missing: " + assetPath);
      return false;
    }
    const string token = "private const string StairsdownS2Accepted = \"";
    try
    {
      string source = File.ReadAllText(assetPath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRSDOWN S2 Apply: expected exactly one saved-values marker in " + assetPath);
        return false;
      }
      int valueBegin = begin + token.Length;
      int valueEnd = source.IndexOf('"', valueBegin);
      if (valueEnd < 0)
      {
        Debug.LogError("STAIRSDOWN S2 Apply: unterminated saved-values marker in " + assetPath);
        return false;
      }
      string accepted = stairsdownS2X.ToString() + "|" + stairsdownS2TopY.ToString()
          + "|" + (stairsdownS2Mirror ? "true" : "false")
          + "|" + (stairsdownS2Enabled ? "true" : "false");
      string updated = source.Substring(0, valueBegin) + accepted + source.Substring(valueEnd);
      if (updated != source)
        WriteViewEditTextWithTimestamp(assetPath, updated);
      // Preserve values through the pending Unity domain/script reload.
      EditorPrefs.SetInt(StairsdownS2PrefsPrefix + "X", stairsdownS2X);
      EditorPrefs.SetInt(StairsdownS2PrefsPrefix + "Y", stairsdownS2TopY);
      EditorPrefs.SetBool(StairsdownS2PrefsPrefix + "Mirror", stairsdownS2Mirror);
      EditorPrefs.SetBool(StairsdownS2PrefsPrefix + "Enabled", stairsdownS2Enabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRSDOWN S2 Apply: failed to save source: " + exception);
      return false;
    }
  }

  private void DrawStairsdownS2CalibrationRow()
  {
    string[] saved = StairsdownS2Accepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRSDOWN S2: invalid saved calibration values in .cs");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldContentColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairsdown_S2";
    GUILayout.Label(caption, style,
        GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsdownS2Enabled != acceptedEnabled ? Color.red : oldContentColor;
    bool enabled = DrawCompactMouseOnlyToggle("Set", stairsdownS2Enabled, false);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsdownS2X != acceptedX ? Color.red : oldContentColor;
    int x = stairsdownS2X;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsdownS2TopY != acceptedY ? Color.red : oldContentColor;
    int y = stairsdownS2TopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsdownS2Mirror != acceptedMirror ? Color.red : oldContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsdownS2Mirror, GUILayout.Width(56f));
    GUI.contentColor = oldContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsdownS2Enabled || (xChanged && x != stairsdownS2X)
        || (yChanged && y != stairsdownS2TopY) || mirror != stairsdownS2Mirror)
    {
      stairsdownS2Enabled = enabled;
      stairsdownS2X = x;
      stairsdownS2TopY = y;
      stairsdownS2Mirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsdownS2AcceptedToSource();
  }

  private bool SaveStairsdownS2F2NorthAcceptedToSource()
  {
    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError("STAIRSDOWN S2 Apply: source script is missing: " + assetPath);
      return false;
    }
    const string token = "private const string StairsdownS2F2NorthAccepted = \"";
    try
    {
      string source = File.ReadAllText(assetPath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRSDOWN S2 Apply: expected exactly one saved-values marker in " + assetPath);
        return false;
      }
      int valueBegin = begin + token.Length;
      int valueEnd = source.IndexOf('"', valueBegin);
      if (valueEnd < 0)
      {
        Debug.LogError("STAIRSDOWN S2 Apply: unterminated saved-values marker in " + assetPath);
        return false;
      }
      string accepted = stairsdownS2F2NorthX.ToString() + "|" + stairsdownS2F2NorthTopY.ToString()
          + "|" + (stairsdownS2F2NorthMirror ? "true" : "false")
          + "|" + (stairsdownS2F2NorthEnabled ? "true" : "false");
      string updated = source.Substring(0, valueBegin) + accepted + source.Substring(valueEnd);
      if (updated != source)
        WriteViewEditTextWithTimestamp(assetPath, updated);
      // Preserve values through the pending Unity domain/script reload.
      EditorPrefs.SetInt(StairsdownS2F2NorthPrefsPrefix + "X", stairsdownS2F2NorthX);
      EditorPrefs.SetInt(StairsdownS2F2NorthPrefsPrefix + "Y", stairsdownS2F2NorthTopY);
      EditorPrefs.SetBool(StairsdownS2F2NorthPrefsPrefix + "Mirror", stairsdownS2F2NorthMirror);
      EditorPrefs.SetBool(StairsdownS2F2NorthPrefsPrefix + "Enabled", stairsdownS2F2NorthEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRSDOWN S2 Apply: failed to save source: " + exception);
      return false;
    }
  }

  private void DrawStairsdownS2F2NorthCalibrationRow()
  {
    string[] saved = StairsdownS2F2NorthAccepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRSDOWN S2 F2 NORTH: invalid saved calibration values in .cs");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldContentColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairsdown_S2";
    GUILayout.Label(caption, style,
        GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsdownS2F2NorthEnabled != acceptedEnabled ? Color.red : oldContentColor;
    bool enabled = DrawMouseOnlyToggle(
        "Set", stairsdownS2F2NorthEnabled, stairsdownS2F2NorthEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsdownS2F2NorthX != acceptedX ? Color.red : oldContentColor;
    int x = stairsdownS2F2NorthX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsdownS2F2NorthTopY != acceptedY ? Color.red : oldContentColor;
    int y = stairsdownS2F2NorthTopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsdownS2F2NorthMirror != acceptedMirror ? Color.red : oldContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsdownS2F2NorthMirror, GUILayout.Width(56f));
    GUI.contentColor = oldContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsdownS2F2NorthEnabled || (xChanged && x != stairsdownS2F2NorthX)
        || (yChanged && y != stairsdownS2F2NorthTopY) || mirror != stairsdownS2F2NorthMirror)
    {
      stairsdownS2F2NorthEnabled = enabled;
      stairsdownS2F2NorthX = x;
      stairsdownS2F2NorthTopY = y;
      stairsdownS2F2NorthMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsdownS2F2NorthAcceptedToSource();
  }

  private bool SaveStairsdownS2LeftAcceptedToSource()
  {
    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError("STAIRSDOWN S2 LEFT Apply: source script is missing: " + assetPath);
      return false;
    }
    const string token = "private const string StairsdownS2LeftAccepted = \"";
    try
    {
      string source = File.ReadAllText(assetPath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRSDOWN S2 LEFT Apply: expected exactly one saved-values marker in " + assetPath);
        return false;
      }
      int valueBegin = begin + token.Length;
      int valueEnd = source.IndexOf('"', valueBegin);
      if (valueEnd < 0)
      {
        Debug.LogError("STAIRSDOWN S2 LEFT Apply: unterminated saved-values marker in " + assetPath);
        return false;
      }
      string accepted = stairsdownS2LeftX.ToString() + "|" + stairsdownS2LeftTopY.ToString()
          + "|" + (stairsdownS2LeftMirror ? "true" : "false")
          + "|" + (stairsdownS2LeftEnabled ? "true" : "false");
      string updated = source.Substring(0, valueBegin) + accepted + source.Substring(valueEnd);
      if (updated != source)
        WriteViewEditTextWithTimestamp(assetPath, updated);
      // Preserve values through the pending Unity domain/script reload.
      EditorPrefs.SetInt(StairsdownS2LeftPrefsPrefix + "X", stairsdownS2LeftX);
      EditorPrefs.SetInt(StairsdownS2LeftPrefsPrefix + "Y", stairsdownS2LeftTopY);
      EditorPrefs.SetBool(StairsdownS2LeftPrefsPrefix + "Mirror", stairsdownS2LeftMirror);
      EditorPrefs.SetBool(StairsdownS2LeftPrefsPrefix + "Enabled", stairsdownS2LeftEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRSDOWN S2 LEFT Apply: failed to save source: " + exception);
      return false;
    }
  }

  private void DrawStairsdownS2LeftCalibrationRow()
  {
    string[] saved = StairsdownS2LeftAccepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRSDOWN S2 LEFT: invalid saved calibration values in .cs");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldContentColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairs S0";
    GUILayout.Label(caption, style,
        GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsdownS2LeftEnabled != acceptedEnabled ? Color.red : oldContentColor;
    bool enabled = DrawCompactMouseOnlyToggle("Set", stairsdownS2LeftEnabled, false);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsdownS2LeftX != acceptedX ? Color.red : oldContentColor;
    int x = stairsdownS2LeftX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsdownS2LeftTopY != acceptedY ? Color.red : oldContentColor;
    int y = stairsdownS2LeftTopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsdownS2LeftMirror != acceptedMirror ? Color.red : oldContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsdownS2LeftMirror, GUILayout.Width(56f));
    GUI.contentColor = oldContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsdownS2LeftEnabled || (xChanged && x != stairsdownS2LeftX)
        || (yChanged && y != stairsdownS2LeftTopY) || mirror != stairsdownS2LeftMirror)
    {
      stairsdownS2LeftEnabled = enabled;
      stairsdownS2LeftX = x;
      stairsdownS2LeftTopY = y;
      stairsdownS2LeftMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsdownS2LeftAcceptedToSource();
  }

  private bool SaveStairsS0D2NorthAcceptedToSource()
  {
    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError("STAIRS S0 D2 NORTH Apply: source script is missing: " + assetPath);
      return false;
    }
    const string token = "private const string StairsS0D2NorthAccepted = \"";
    try
    {
      string source = File.ReadAllText(assetPath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS S0 D2 NORTH Apply: expected exactly one saved-values marker in " + assetPath);
        return false;
      }
      int valueBegin = begin + token.Length;
      int valueEnd = source.IndexOf('"', valueBegin);
      if (valueEnd < 0)
      {
        Debug.LogError("STAIRS S0 D2 NORTH Apply: unterminated saved-values marker in " + assetPath);
        return false;
      }
      string accepted = stairsS0D2NorthX.ToString() + "|" + stairsS0D2NorthTopY.ToString()
          + "|" + (stairsS0D2NorthMirror ? "true" : "false")
          + "|" + (stairsS0D2NorthEnabled ? "true" : "false");
      string updated = source.Substring(0, valueBegin) + accepted + source.Substring(valueEnd);
      if (updated != source)
        WriteViewEditTextWithTimestamp(assetPath, updated);
      // Preserve values through the pending Unity domain/script reload.
      EditorPrefs.SetInt(StairsS0D2NorthPrefsPrefix + "X", stairsS0D2NorthX);
      EditorPrefs.SetInt(StairsS0D2NorthPrefsPrefix + "Y", stairsS0D2NorthTopY);
      EditorPrefs.SetBool(StairsS0D2NorthPrefsPrefix + "Mirror", stairsS0D2NorthMirror);
      EditorPrefs.SetBool(StairsS0D2NorthPrefsPrefix + "Enabled", stairsS0D2NorthEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS S0 D2 NORTH Apply: failed to save source: " + exception);
      return false;
    }
  }

  private void DrawStairsS0D2NorthCalibrationRow()
  {
    string[] saved = StairsS0D2NorthAccepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS S0 D2 NORTH: invalid saved calibration values in .cs");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldContentColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairsdown_S3 (16x5)";
    GUILayout.Label(caption, style,
        GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsS0D2NorthEnabled != acceptedEnabled ? Color.red : oldContentColor;
    bool enabled = DrawMouseOnlyToggle(
        "Set", stairsS0D2NorthEnabled, stairsS0D2NorthEnabled,
        GUILayout.Width(enabledWidth + 18f), GUILayout.ExpandWidth(false));
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsS0D2NorthX != acceptedX ? Color.red : oldContentColor;
    int x = stairsS0D2NorthX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsS0D2NorthTopY != acceptedY ? Color.red : oldContentColor;
    int y = stairsS0D2NorthTopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsS0D2NorthMirror != acceptedMirror ? Color.red : oldContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsS0D2NorthMirror, GUILayout.Width(56f));
    GUI.contentColor = oldContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsS0D2NorthEnabled || (xChanged && x != stairsS0D2NorthX)
        || (yChanged && y != stairsS0D2NorthTopY) || mirror != stairsS0D2NorthMirror)
    {
      stairsS0D2NorthEnabled = enabled;
      stairsS0D2NorthX = x;
      stairsS0D2NorthTopY = y;
      stairsS0D2NorthMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsS0D2NorthAcceptedToSource();
  }

  private bool SaveStairsS3RightSouthAcceptedToSource()
  {
    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError("STAIRS S3 RIGHT SOUTH Apply: source script is missing: " + assetPath);
      return false;
    }
    const string token = "private const string StairsS3RightSouthAccepted = \"";
    try
    {
      string source = File.ReadAllText(assetPath);
      int begin = source.IndexOf(token, System.StringComparison.Ordinal);
      if (begin < 0 || source.IndexOf(token, begin + token.Length,
          System.StringComparison.Ordinal) >= 0)
      {
        Debug.LogError("STAIRS S3 RIGHT SOUTH Apply: expected exactly one saved-values marker in " + assetPath);
        return false;
      }
      int valueBegin = begin + token.Length;
      int valueEnd = source.IndexOf('"', valueBegin);
      if (valueEnd < 0)
      {
        Debug.LogError("STAIRS S3 RIGHT SOUTH Apply: unterminated saved-values marker in " + assetPath);
        return false;
      }
      string accepted = stairsS3RightSouthX.ToString() + "|" + stairsS3RightSouthTopY.ToString()
          + "|" + (stairsS3RightSouthMirror ? "true" : "false")
          + "|" + (stairsS3RightSouthEnabled ? "true" : "false");
      string updated = source.Substring(0, valueBegin) + accepted + source.Substring(valueEnd);
      if (updated != source)
        WriteViewEditTextWithTimestamp(assetPath, updated);
      // Preserve values through the pending Unity domain/script reload.
      EditorPrefs.SetInt(StairsS3RightSouthPrefsPrefix + "X", stairsS3RightSouthX);
      EditorPrefs.SetInt(StairsS3RightSouthPrefsPrefix + "Y", stairsS3RightSouthTopY);
      EditorPrefs.SetBool(StairsS3RightSouthPrefsPrefix + "Mirror", stairsS3RightSouthMirror);
      EditorPrefs.SetBool(StairsS3RightSouthPrefsPrefix + "Enabled", stairsS3RightSouthEnabled);
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
      if (updated != source)
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
      return true;
    }
    catch (System.Exception exception)
    {
      Debug.LogError("STAIRS S3 RIGHT SOUTH Apply: failed to save source: " + exception);
      return false;
    }
  }

  private void DrawStairsS3RightSouthCalibrationRow()
  {
    string[] saved = StairsS3RightSouthAccepted.Split('|');
    if (saved.Length != 4 || !int.TryParse(saved[0], out int acceptedX)
        || !int.TryParse(saved[1], out int acceptedY)
        || !bool.TryParse(saved[2], out bool acceptedMirror)
        || !bool.TryParse(saved[3], out bool acceptedEnabled))
    {
      Debug.LogError("STAIRS S3 RIGHT SOUTH: invalid saved calibration values in .cs");
      return;
    }
    EditorGUILayout.BeginHorizontal();
    float oldLabelWidth = EditorGUIUtility.labelWidth;
    Color oldContentColor = GUI.contentColor;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairs Down S3 R";
    GUILayout.Label(caption, style,
        GUILayout.Width(style.CalcSize(new GUIContent(caption)).x));
    GUILayout.Space(8f);
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsS3RightSouthEnabled != acceptedEnabled ? Color.red : oldContentColor;
    bool enabled = DrawCompactMouseOnlyToggle("Set", stairsS3RightSouthEnabled, false);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    GUI.contentColor = stairsS3RightSouthX != acceptedX ? Color.red : oldContentColor;
    int x = stairsS3RightSouthX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    GUI.contentColor = stairsS3RightSouthTopY != acceptedY ? Color.red : oldContentColor;
    int y = stairsS3RightSouthTopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, false, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsS3RightSouthMirror != acceptedMirror ? Color.red : oldContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsS3RightSouthMirror, GUILayout.Width(56f));
    GUI.contentColor = oldContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = oldLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsS3RightSouthEnabled || (xChanged && x != stairsS3RightSouthX)
        || (yChanged && y != stairsS3RightSouthTopY) || mirror != stairsS3RightSouthMirror)
    {
      stairsS3RightSouthEnabled = enabled;
      stairsS3RightSouthX = x;
      stairsS3RightSouthTopY = y;
      stairsS3RightSouthMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
      SaveStairsS3RightSouthAcceptedToSource();
  }

  private void DrawStairsDownD0LCalibrationRow()
  {
    // Compare against the last applied calibration, not the previous frame.
    int savedX = EditorPrefs.GetInt(StairsD0LPrefsPrefix + "X", 208);
    int savedY = EditorPrefs.GetInt(StairsD0LPrefsPrefix + "Y", 106);
    bool savedMirror = EditorPrefs.GetBool(StairsD0LPrefsPrefix + "Mirror", false);
    bool savedEnabled = EditorPrefs.GetBool(StairsD0LPrefsPrefix + "Enabled", true);
    Color originalContentColor = GUI.contentColor;
    EditorGUILayout.BeginHorizontal();
    float previousLabelWidth = EditorGUIUtility.labelWidth;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairs S0";
    GUILayout.Label(caption, style,
        GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
    float enabledWidth = EditorStyles.label.CalcSize(new GUIContent("Set")).x;
    EditorGUIUtility.labelWidth = enabledWidth;
    GUI.contentColor = stairsD0LEnabled != savedEnabled ? Color.red : originalContentColor;
    bool enabled = DrawCompactMouseOnlyToggle("Set", stairsD0LEnabled, false);
    GUI.contentColor = originalContentColor;
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("X")).x;
    int x = stairsD0LX;
    bool xChanged = DrawIntStepperInline("X", ref x, snap, stairsD0LX != savedX, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    int y = stairsD0LTopY;
    bool yChanged = DrawIntStepperInline("Y", ref y, snap, stairsD0LTopY != savedY, true, 24f, ViewEditCoordinateInputWidth);
    GUI.contentColor = stairsD0LMirror != savedMirror ? Color.red : originalContentColor;
    bool mirror = EditorGUILayout.ToggleLeft("Mirror", stairsD0LMirror, GUILayout.Width(56f));
    GUI.contentColor = originalContentColor;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = previousLabelWidth;
    EditorGUILayout.EndHorizontal();
    if (enabled != stairsD0LEnabled || (xChanged && x != stairsD0LX)
        || (yChanged && y != stairsD0LTopY) || mirror != stairsD0LMirror)
    {
      stairsD0LEnabled = enabled;
      stairsD0LX = x;
      stairsD0LTopY = y;
      stairsD0LMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
    {
      EditorPrefs.SetInt(StairsD0LPrefsPrefix + "X", 208);
      EditorPrefs.SetInt(StairsD0LPrefsPrefix + "Y", 106);
      EditorPrefs.SetBool(StairsD0LPrefsPrefix + "Mirror", false);
      EditorPrefs.SetBool(StairsD0LPrefsPrefix + "Enabled", true);
    }
  }

  private void DrawStairsDownS1CalibrationRow(int mapX, int mapY)
  {
    // Match the existing Hook/WoodRing ornament calibration row.
    // Compare against the last applied calibration, not the previous frame.
    int savedX = EditorPrefs.GetInt(StairsS1PrefsPrefix + "X", StairsDownRightD1X);
    int savedY = EditorPrefs.GetInt(StairsS1PrefsPrefix + "Y", StairsDownRightD1DisplayY);
    bool savedMirror = EditorPrefs.GetBool(StairsS1PrefsPrefix + "Mirror", false);
    bool savedEnabled = EditorPrefs.GetBool(StairsS1PrefsPrefix + "Enabled", true);
    Color originalContentColor = GUI.contentColor;
    EditorGUILayout.BeginHorizontal();
    float savedLabelWidth = EditorGUIUtility.labelWidth;
    GUIStyle featureStyle = new GUIStyle(EditorStyles.boldLabel);
    featureStyle.normal.textColor = Color.magenta;
    featureStyle.hover.textColor = Color.magenta;
    featureStyle.focused.textColor = Color.magenta;
    const string caption = "Stairs S1";
    GUILayout.Label(caption, featureStyle,
        GUILayout.Width(GetViewEditItemCaptionWidth(featureStyle, caption)));
    GUI.contentColor = stairsS1PreviewEnabled != savedEnabled ? Color.red : originalContentColor;
    bool updatedEnabled = DrawCompactMouseOnlyToggle(
        "Set", stairsS1PreviewEnabled, false);
    if (updatedEnabled != stairsS1PreviewEnabled)
    {
      stairsS1PreviewEnabled = updatedEnabled;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }

    GUI.contentColor = originalContentColor;
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("X")).x;
    int x = stairsS1X;
    bool xChanged = DrawIntStepperInline(
        "X", ref x, snap, stairsS1X != savedX, true, 24f, ViewEditCoordinateInputWidth);

    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    int y = stairsS1TopY;
    bool yChanged = DrawIntStepperInline(
        "Y", ref y, snap, stairsS1TopY != savedY, true, 24f, ViewEditCoordinateInputWidth);

    GUI.contentColor = stairsS1Mirror != savedMirror ? Color.red : originalContentColor;
    bool updatedMirror = EditorGUILayout.ToggleLeft(
        "Mirror", stairsS1Mirror, GUILayout.Width(56f));
    bool mirrorChanged = updatedMirror != stairsS1Mirror;
    GUI.contentColor = originalContentColor;
    bool apply = GUILayout.Button("Apply",
        GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = savedLabelWidth;
    EditorGUILayout.EndHorizontal();

    if ((xChanged && x != stairsS1X) || (yChanged && y != stairsS1TopY))
    {
      stairsS1X = x;
      stairsS1TopY = y;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }

    if (mirrorChanged)
    {
      stairsS1Mirror = updatedMirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }

    if (apply)
    {
      EditorPrefs.SetInt(StairsS1PrefsPrefix + "X", stairsS1X);
      EditorPrefs.SetInt(StairsS1PrefsPrefix + "Y", stairsS1TopY);
      EditorPrefs.SetBool(StairsS1PrefsPrefix + "Mirror", stairsS1Mirror);
      EditorPrefs.SetBool(StairsS1PrefsPrefix + "Enabled", stairsS1PreviewEnabled);
    }
  }

  private void DrawStairsDownS1LeftCalibrationRow(int mapX, int mapY)
  {
    // Compare against the last applied calibration, not the previous frame.
    int savedX = EditorPrefs.GetInt(StairsS1LeftPrefsPrefix + "X", 0);
    int savedY = EditorPrefs.GetInt(StairsS1LeftPrefsPrefix + "Y", 33);
    bool savedMirror = EditorPrefs.GetBool(StairsS1LeftPrefsPrefix + "Mirror", true);
    bool savedEnabled = EditorPrefs.GetBool(StairsS1LeftPrefsPrefix + "Enabled", true);
    Color originalContentColor = GUI.contentColor;
    EditorGUILayout.BeginHorizontal();
    float savedLabelWidth = EditorGUIUtility.labelWidth;
    GUIStyle style = new GUIStyle(EditorStyles.boldLabel);
    style.normal.textColor = Color.magenta;
    style.hover.textColor = Color.magenta;
    style.focused.textColor = Color.magenta;
    const string caption = "Stairs S1";
    GUILayout.Label(caption, style,
        GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
    GUI.contentColor = stairsS1LeftPreviewEnabled != savedEnabled ? Color.red : originalContentColor;
    bool updatedEnabled = DrawCompactMouseOnlyToggle(
        "Set", stairsS1LeftPreviewEnabled, false);
    if (updatedEnabled != stairsS1LeftPreviewEnabled)
    {
      stairsS1LeftPreviewEnabled = updatedEnabled;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }

    GUI.contentColor = originalContentColor;
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("X")).x;
    int x = stairsS1LeftX;
    bool xChanged = DrawIntStepperInline(
        "X", ref x, snap, stairsS1LeftX != savedX, true, 24f, ViewEditCoordinateInputWidth);
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    int y = stairsS1LeftTopY;
    bool yChanged = DrawIntStepperInline(
        "Y", ref y, snap, stairsS1LeftTopY != savedY, true, 24f, ViewEditCoordinateInputWidth);

    GUI.contentColor = stairsS1LeftMirror != savedMirror ? Color.red : originalContentColor;
    bool mirror = EditorGUILayout.ToggleLeft(
        "Mirror", stairsS1LeftMirror, GUILayout.Width(56f));
    bool mirrorChanged = mirror != stairsS1LeftMirror;
    GUI.contentColor = originalContentColor;
    bool apply = GUILayout.Button("Apply",
        GUILayout.Width(58f), GUILayout.ExpandWidth(false));
    NoteContentRight();
    EditorGUIUtility.labelWidth = savedLabelWidth;
    EditorGUILayout.EndHorizontal();

    if ((xChanged && x != stairsS1LeftX) || (yChanged && y != stairsS1LeftTopY)
        || mirrorChanged)
    {
      stairsS1LeftX = x;
      stairsS1LeftTopY = y;
      stairsS1LeftMirror = mirror;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    if (apply)
    {
      EditorPrefs.SetInt(StairsS1LeftPrefsPrefix + "X", stairsS1LeftX);
      EditorPrefs.SetInt(StairsS1LeftPrefsPrefix + "Y", stairsS1LeftTopY);
      EditorPrefs.SetBool(StairsS1LeftPrefsPrefix + "Mirror", stairsS1LeftMirror);
      EditorPrefs.SetBool(StairsS1LeftPrefsPrefix + "Enabled", stairsS1LeftPreviewEnabled);
    }
  }

  private void DrawStairsDownF1ControlRow()
  {
    if (!IsStairsDownF1NeededForCurrentPose())
      return;

    EditorGUILayout.BeginHorizontal();
    const string stairsDownCaption = "Stairs Down F1 152x92";
    GUIStyle stairsDownStyle = GetPieceFamilyHeaderStyle(Color.magenta);
    GUILayout.Label(
        stairsDownCaption,
        stairsDownStyle,
        GUILayout.Width(stairsDownStyle.CalcSize(new GUIContent(stairsDownCaption)).x + 4f));

    float savedLabelWidth = EditorGUIUtility.labelWidth;
    const float ToggleBoxWidth = 18f;
    const string EnabledLabel = "Set";
    float enabledLabelWidth =
        EditorStyles.label.CalcSize(new GUIContent(EnabledLabel)).x;
    EditorGUIUtility.labelWidth = enabledLabelWidth;

    bool enabledBefore = stairsDownF1PreviewEnabled;
    bool enabledAfter = DrawMouseOnlyToggle(
        EnabledLabel,
        enabledBefore,
        enabledBefore,
        GUILayout.Width(enabledLabelWidth + ToggleBoxWidth),
        GUILayout.ExpandWidth(false));

    GUILayout.Space(3f);
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("X")).x;

    int xBefore = stairsDownF1PreviewX;
    int editX = xBefore;
    bool xChanged = DrawIntStepperInline(
        "X",
        ref editX,
        snap,
        false,
        true);

    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    int displayYBefore = stairsDownF1PreviewDisplayY;
    int editUnityY = DisplayYToUnityY(displayYBefore, 92);
    bool yChanged = DrawTopDownYStepperInline(
        ref editUnityY,
        92,
        snap,
        false,
        true);
    int displayYAfter = UnityYToDisplayY(editUnityY, 92);

    EditorGUIUtility.labelWidth = savedLabelWidth;
    EditorGUILayout.EndHorizontal();

    bool controlChanged = false;
    if (enabledAfter != enabledBefore)
    {
      stairsDownF1PreviewEnabled = enabledAfter;
      previewEnabledChangedThisFrame = true;
      controlChanged = true;
    }

    if (xChanged && editX != xBefore)
    {
      stairsDownF1PreviewX = editX;
      previewPositionChangedThisFrame = true;
      controlChanged = true;
    }

    if (yChanged && displayYAfter != displayYBefore)
    {
      stairsDownF1PreviewDisplayY = displayYAfter;
      previewPositionChangedThisFrame = true;
      controlChanged = true;
    }

    if (controlChanged)
    {
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
  }

  private bool IsPuddleProjectionVisibleInCurrentPose(
      int mapX,
      int mapY,
      int depth,
      int lane)
  {
    return IsFloorOrnamentProjectionVisibleInCurrentPose(
        previewPuddleFloors,
        mapX,
        mapY,
        depth,
        lane);
  }
}
