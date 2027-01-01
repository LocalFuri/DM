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

// Part of ViewportLayoutEditor (partial class). Wall pieces, F1 minimap recipe, native wall blits, outer D2 walls.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private bool TryGetAppliedLeftS3Calibration(
      out int x, out int displayY, out bool mirror)
  {
    x = 0;
    displayY = 57;
    mirror = false;
    EnsureAcceptedOrnamentReferencesLoaded();
    if (!cachedAcceptedOrnamentReferences.TryGetValue(
            GetLeftS3MirrorCalibrationKey(),
            out AcceptedOrnamentReference reference))
      return false;
    x = reference.x;
    displayY = reference.y;
    mirror = reference.mirror;
    return true;
  }

  private void ReapplyCurrentPoseToWallRendererAfterReload()
  {
    if (this == null || Application.isPlaying)
      return;

    // A script/domain reload must return the current saved X/Y/Facing to the
    // automatic wall renderer, never to a temporary Hide Walls / manual test.
    previewEnabledOverrideByPiece.Clear();
    previewMirrorOverrideByPiece.Clear();
    previewPositionOverrideByPiece.Clear();
    previewFrontF1WidthOverrideByPiece.Clear();
    previewFrontF3WidthOverrideByPiece.Clear();
    previewGraphicOverrideByPiece.Clear();
    previewDisableAllWalls = false;
    dynamicGeometrySignatureInitialized = false;

    showOnlyWallsNeededForCurrentPose = true;
    showWallsActivFilter = true;

    ReloadLayoutFromDisk();
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap != null)
      previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);

    CaptureNormalWallBaselinesFromLayout();
    ApplyCurrentPoseVisibilityToLayout();

    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();

    if (SessionState.GetBool(ViewEditFocusAfterCompileKey, false))
    {
      SessionState.EraseBool(ViewEditFocusAfterCompileKey);
      Focus();
    }
  }

  /// <summary>
  /// Muted investigation pieces stay in the layout asset but are not listed.
  /// Disabled pieces for the current pose are also omitted from ViewEdit.
  /// </summary>
  private void EnsurePreviewStickyWallPose()
  {
    if (previewStickyPoseLevel == previewDungeonLevel
        && previewStickyPoseX == previewX
        && previewStickyPoseY == previewY
        && previewStickyPoseFacing == previewFacing)
    {
      return;
    }

    previewStickyVisibleWallFamilies.Clear();
    previewStickyPoseLevel = previewDungeonLevel;
    previewStickyPoseX = previewX;
    previewStickyPoseY = previewY;
    previewStickyPoseFacing = previewFacing;
  }

  private void KeepWallCardVisibleForCurrentPose(ViewportPiece piece)
  {
    if (piece == null)
      return;

    EnsurePreviewStickyWallPose();

    string family = GetViewport17NormalWallFamily(piece);
    if (string.IsNullOrEmpty(family))
      family = piece.Name ?? string.Empty;

    if (!string.IsNullOrEmpty(family))
      previewStickyVisibleWallFamilies.Add(family);
  }

  private bool IsWallCardStickyVisibleForCurrentPose(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    EnsurePreviewStickyWallPose();

    string family = GetViewport17NormalWallFamily(piece);
    if (string.IsNullOrEmpty(family))
      family = piece.Name ?? string.Empty;

    return !string.IsNullOrEmpty(family)
        && previewStickyVisibleWallFamilies.Contains(family);
  }

  private void EnableAllWallsNeededForCurrentPose()
  {
    if (layout == null || layout.Pieces == null)
      return;

    Undo.RecordObject(layout, "Enable Walls Needed For Current Pose");

    bool changed = false;
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null
          || !IsWallEditorPiece(piece))
        continue;

      bool needed = IsWallNeededForCurrentPose(piece);
      if (needed && !piece.Enabled)
      {
        piece.Enabled = true;
        changed = true;
      }
    }

    if (!changed)
      return;

    EditorUtility.SetDirty(layout);

    RefreshEditModePreview();
  }

  private static bool IsWallEditorPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (IsWallF0LeftPiece(piece)
        || IsWallF0RightPiece(piece)
        || IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece)
        || IsFrontWallF1Card(piece)
        || IsFrontWallF2Card(piece)
        || IsFrontWallF3Card(piece))
    {
      return true;
    }

    string name = piece.Name ?? string.Empty;
    return name == "LeftD3"
        || name == "RightD3"
        || name == "LeftS3"
        || name == "RightS3"
        || name == "Wall D3L2"
        || name == "Wall D3R2"
        || name == "WallD3L2"
        || name == "WallD3R2";
  }



  private bool IsWallNeededForCurrentPose(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    EnsurePreviewMiniMapLoaded();

    // If the minimap cannot be read, do not hide wall cards.
    if (previewMiniMap == null)
      return true;

    string name = piece.Name ?? string.Empty;

    // Generic stairs-down rule: a down-stair in the near-center relative
    // cell occupies the FrontF2 center band, so FrontF2 is not needed.
    if (IsViewport17NearCenterStairsDown()
        && (IsFrontWallF2Card(piece)
            || FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic)))
    {
      return false;
    }


    if (IsNormalWallPiece(piece)
        && TryGetResolvedNormalWallState(
            piece, out ResolvedNormalWallState resolvedNeededState))
    {
      return resolvedNeededState.Enabled;
    }

    // LeftS3 is a ViewEdit-only geometry piece, so it is not classified as a
    // normal wall. Use the same resolved strict-geometry state for the needed
    // walls filter instead of falling through to the default-visible path.
    if (name == "LeftS3")
    {
      if (TryGetResolvedNormalWallState(
              piece, out ResolvedNormalWallState leftS2NeededState))
      {
        return leftS2NeededState.Enabled;
      }

      return false;
    }

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    bool TileIsWallOrOutside(int x, int y)
    {
      return !previewMiniMap.IsInside(x, y)
          || previewMiniMap.GetTile(x, y).Type == DungeonTileType.Wall;
    }

    int f1X = previewX + forwardX;
    int f1Y = previewY + forwardY;
    int f2X = previewX + forwardX * 2;
    int f2Y = previewY + forwardY * 2;
    int f3X = previewX + forwardX * 3;
    int f3Y = previewY + forwardY * 3;

    bool f1CenterWall = TileIsWallOrOutside(f1X, f1Y);
    bool f2CenterWall = TileIsWallOrOutside(f2X, f2Y);
    bool f3CenterWall = TileIsWallOrOutside(f3X, f3Y);

    if (IsWallF0LeftPiece(piece))
      return TileIsWallOrOutside(previewX - rightX, previewY - rightY);

    if (IsWallF0RightPiece(piece))
      return TileIsWallOrOutside(previewX + rightX, previewY + rightY);

    if (IsWallF1LeftPiece(piece))
      return !f1CenterWall
          && TileIsWallOrOutside(f1X - rightX, f1Y - rightY);

    if (IsWallF1RightPiece(piece))
      return !f1CenterWall
          && TileIsWallOrOutside(f1X + rightX, f1Y + rightY);

    if (IsWallF2LeftPiece(piece))
      return !f1CenterWall
          && !f2CenterWall
          && TileIsWallOrOutside(f2X - rightX, f2Y - rightY);

    if (IsWallF2RightPiece(piece))
      return !f1CenterWall
          && !f2CenterWall
          && TileIsWallOrOutside(f2X + rightX, f2Y + rightY);

    if (IsWallF3LeftPiece(piece))
      return !f1CenterWall
          && !f2CenterWall
          && !f3CenterWall
          && TileIsWallOrOutside(f3X - rightX, f3Y - rightY);

    if (IsWallF3RightPiece(piece))
      return !f1CenterWall
          && !f2CenterWall
          && !f3CenterWall
          && TileIsWallOrOutside(f3X + rightX, f3Y + rightY);

    if (IsFrontWallF1Card(piece))
      return f1CenterWall;

    if (IsFrontWallF3Card(piece))
    {

      return !f1CenterWall && !f2CenterWall && f3CenterWall;
    }

    if (name == "LeftD3" || name == "Wall D3L2")
    {
      return !f1CenterWall
          && !f2CenterWall
          && !f3CenterWall
          && TileIsWallOrOutside(f3X - rightX, f3Y - rightY);
    }

    if (name == "RightD3" || name == "Wall D3R2")
    {
      // RightD3 visibility is geometry-driven only. If the generic resolver
      // has no state for this piece, it is not needed at the current pose.
      if (TryGetResolvedNormalWallState(
              piece, out ResolvedNormalWallState rightD3State))
      {
        return rightD3State.Enabled;
      }

      return false;
    }


    return true;
  }

  /// <summary>
  /// Live editor cards come from layout.Pieces. Obsolete A/B pieces must be
  /// removed here so Unity in-memory state cannot write them back to disk.
  /// </summary>
  private void StripObsoleteFrontWallF1ABPieces()
  {
    if (layout == null || layout.Pieces == null)
      return;
    // One-way layout migration: delete obsolete dedicated door cards.
    // These names are serialization identifiers only, never rendering conditions.
    bool removedDoorCards = false;
    for (int i = layout.Pieces.Count - 1; i >= 0; i--)
    {
      var old = layout.Pieces[i];
      if (old == null) continue;
      string oldName = old.Name ?? string.Empty;
      if (old.Graphic != DungeonGraphicType.BlackDoor
          && !oldName.StartsWith("BlackDoor", System.StringComparison.Ordinal)
          && !oldName.StartsWith("Black Door Frame ", System.StringComparison.Ordinal)) continue;
      layout.Pieces.RemoveAt(i);
      removedDoorCards = true;
    }
    if (removedDoorCards)
    {
      EditorUtility.SetDirty(layout);
      ClampSelectedPieceIndex();
    }

    bool hasFrontWallF1 = false;
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;

      if (piece.Name == "Front Wall F1"
          || piece.Graphic == DungeonGraphicType.FrontWallF1)
      {
        hasFrontWallF1 = true;
        break;
      }
    }

    int insertAt = -1;
    int keepX = 40;
    int keepY = 47;
    bool removed = false;

    for (int i = layout.Pieces.Count - 1; i >= 0; i--)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;

      if (piece.Name != "Front Wall F1 A"
          && piece.Name != "Front Wall F1 B")
      {
        continue;
      }

      keepX = piece.X;
      keepY = piece.Y;
      insertAt = i;
      layout.Pieces.RemoveAt(i);
      removed = true;
    }

    if (!hasFrontWallF1)
    {
      if (insertAt < 0)
        insertAt = layout.Pieces.Count;

      layout.Pieces.Insert(
          insertAt,
          new ViewportPiece
          {
            Name = "Front Wall F1",
            Graphic = DungeonGraphicType.FrontWallF1,
            X = keepX,
            Y = keepY,
            Enabled = false,
            MirrorHorizontally = false,
            FrontWallF1Width = StraightF1WallLogic.DefaultFrontWallF1Width
          });
      removed = true;
    }

    if (!removed)
      return;

    EditorUtility.SetDirty(layout);
    ClampSelectedPieceIndex();
  }

  /// <summary>
  /// Show Walls Activ: only wall images the loaded map's current view has
  /// resolved as enabled. Ceiling, Floor, and unmatched catalog images are
  /// excluded. Family and text search are not applied.
  /// </summary>
  private bool MatchesShowWallsActivFilter(ViewportPiece piece)
  {
    if (piece == null || IsFloorOrCeiling(piece))
      return false;


    if (!IsWallEditorPiece(piece) && !IsNormalWallPiece(piece))
      return false;

    if (!TryGetResolvedNormalWallState(
            piece, out ResolvedNormalWallState resolvedState))
    {
      return false;
    }

    if (showOnlyWallsNeededForCurrentPose && showWallsActivFilter
        && IsViewport17WallAuthorityActive())
    {
      string family = GetViewport17NormalWallFamily(piece);
      if (string.IsNullOrEmpty(family))
        family = piece.Name;
      return resolvedState.Enabled && WasV17WallBlittedOnScreen(family);
    }
    return resolvedState.Enabled;
  }

  private static bool TryGetSideWallCanonicalName(
      ViewportPiece piece,
      out string name)
  {
    name = null;
    if (piece == null)
      return false;

    if (IsWallF0LeftPiece(piece))
    {
      name = "LeftF0";
      return true;
    }
    if (IsWallF1LeftPiece(piece))
    {
      name = "LeftF1";
      return true;
    }
    if (IsWallF2LeftPiece(piece))
    {
      name = "LeftF2";
      return true;
    }
    if (IsWallF3LeftPiece(piece))
    {
      name = "LeftF3";
      return true;
    }
    if (IsWallF0RightPiece(piece))
    {
      name = "RightF0";
      return true;
    }
    if (IsWallF1RightPiece(piece))
    {
      name = "RightF1";
      return true;
    }
    if (IsWallF2RightPiece(piece))
    {
      name = "RightF2";
      return true;
    }
    if (IsWallF3RightPiece(piece))
    {
      name = "RightF3";
      return true;
    }

    return false;
  }

  private bool IsShowAllWallsPreview()
  {
    return !Application.isPlaying && !showOnlyWallsNeededForCurrentPose;
  }

  private bool HasPendingWallCardCalibration(ViewportPiece piece)
  {
    if (!appliedWallCardValues.TryGetValue(piece, out var applied))
      return false;

    return (previewMirrorOverrideByPiece.TryGetValue(piece, out bool mirror)
            && mirror != applied.mirror)
        || (previewPositionOverrideByPiece.TryGetValue(piece, out Vector2Int position)
            && (position.x != applied.x
                || UnityYToDisplayY(position.y, GetPieceHeightForEditorY(piece)) != applied.y));
  }

  private static bool DrawWallCalibrationApply(bool pending)
  {
    using (new EditorGUI.DisabledScope(!pending))
      return GUILayout.Button("Apply", GUILayout.Width(52f));
  }

  /// <summary>
  /// ViewEdit list entries only. Separate from LeftF2 / RightF2 / LeftD3 / RightD3.
  /// No geometry or render rules yet.
  /// </summary>
  private void EnsureLeftS3AndRightS3Pieces()
  {
    // Canonical ViewEdit names now describe their real distance: LeftS3 / RightS3.
    // Keep the frozen graphic enum/asset names (Left2S / Right2S.png) unchanged.
    // Existing layout assets are migrated in-place from the older aliases.
    if (layout != null && layout.Pieces != null)
    {
      bool migrated = false;

      ViewportPiece canonicalLeftS3 = FindLayoutPieceByName("LeftS3");
      ViewportPiece oldLeftS2 = FindLayoutPieceByName("LeftS2");
      ViewportPiece oldLeft2S = FindLayoutPieceByName("Left2S");

      ViewportPiece leftSource = oldLeftS2 ?? oldLeft2S;
      if (canonicalLeftS3 == null && leftSource != null)
      {
        leftSource.Name = "LeftS3";
        if (leftSource.Graphic == DungeonGraphicType.None)
          leftSource.Graphic = DungeonGraphicType.Left2S;
        canonicalLeftS3 = leftSource;
        migrated = true;
      }

      if (canonicalLeftS3 != null)
      {
        if (oldLeftS2 != null && oldLeftS2 != canonicalLeftS3)
        {
          layout.Pieces.Remove(oldLeftS2);
          migrated = true;
        }
        if (oldLeft2S != null && oldLeft2S != canonicalLeftS3)
        {
          layout.Pieces.Remove(oldLeft2S);
          migrated = true;
        }
      }

      ViewportPiece canonicalRightS3 = FindLayoutPieceByName("RightS3");
      ViewportPiece oldRightS2 = FindLayoutPieceByName("RightS2");
      ViewportPiece oldRight2S = FindLayoutPieceByName("Right2S");

      ViewportPiece rightSource = oldRightS2 ?? oldRight2S;
      if (canonicalRightS3 == null && rightSource != null)
      {
        rightSource.Name = "RightS3";
        canonicalRightS3 = rightSource;
        migrated = true;
      }

      if (canonicalRightS3 != null)
      {
        if (oldRightS2 != null && oldRightS2 != canonicalRightS3)
        {
          layout.Pieces.Remove(oldRightS2);
          migrated = true;
        }
        if (oldRight2S != null && oldRight2S != canonicalRightS3)
        {
          layout.Pieces.Remove(oldRight2S);
          migrated = true;
        }
      }

      if (migrated)
        EditorUtility.SetDirty(layout);
    }

    EnsureNamedWallListPiece("LeftS3", "LeftF2");
    EnsureNamedWallListPiece("RightS3", "RightF2");
  }

  private ViewportPiece EnsureNamedWallListPiece(
      string name,
      string insertAfterName)
  {
    ViewportPiece existing = FindLayoutPieceByName(name);
    if (existing != null)
    {
      if (name == "LeftS3"
          && existing.Graphic == DungeonGraphicType.None)
      {
        existing.Graphic = DungeonGraphicType.Left2S;
      }

      return existing;
    }

    if (layout == null || layout.Pieces == null)
      return null;

    int insertAt = layout.Pieces.Count;
    if (!string.IsNullOrEmpty(insertAfterName))
    {
      for (int i = 0; i < layout.Pieces.Count; i++)
      {
        ViewportPiece piece = layout.Pieces[i];
        if (piece != null && piece.Name == insertAfterName)
        {
          insertAt = i + 1;
          break;
        }
      }
    }

    ViewportPiece created = new ViewportPiece
    {
      Name = name,
      Graphic = name == "LeftS3"
          ? DungeonGraphicType.Left2S
          : DungeonGraphicType.None,
      X = 0,
      Y = 0,
      Enabled = false,
      MirrorHorizontally = false
    };
    layout.Pieces.Insert(insertAt, created);
    return created;
  }
  private void DrawPreviewMiniMap()
  {
    // When hidden, reserve no minimap layout space at all. The Show/Hide Map
    // button lives in DrawSnapToolbar(), which remains visible.
    if (previewMiniMapMuted)
      return;

    EditorGUILayout.Space();
    EnsurePreviewMiniMapLoaded();

    if (previewMiniMap == null)
    {
      EditorGUILayout.HelpBox(
          string.IsNullOrEmpty(previewMiniMapLoadError)
              ? "Could not load Hall of Champions map."
              : previewMiniMapLoadError,
          MessageType.Warning);
      return;
    }

    // Keep minimap arrow on the same previewFacing as viewport + Console.
    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);

    // The minimap owns the full ViewEdit width. Do not reserve space for the
    // old 3x2 movement pad; keyboard and Game View navigation remain active.
    // Giving DungeonMiniMapGui all available width also prevents the map from
    // being artificially clipped by the old fixed 300 px column.
    EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));

    DrawPreviewMiniMapWithoutScrollbars();

    EditorGUILayout.EndVertical();
  }

  private void EnsurePreviewMiniMapLoaded()
  {
    if (previewMiniMap != null)
      return;

    TryLoadPreviewLevel(previewDungeonLevel);
  }

  /// <summary>
  /// Disables every piece except Floor, Ceiling, Movement Arrows, and
  /// Champion Status Slot 1–4 (matched by ViewportPiece.Name).
  /// </summary>
  /// <summary>
  /// ViewEdit preview only. Floor, ceiling, arrows, and champion slots stay.
  /// Stored piece Enabled / X / Y / Graphic / Mirror are not changed.
  /// </summary>
  private void DisableWallsKeepChrome()
  {
    if (Application.isPlaying)
      return;

    // Start a fresh manual wall-selection session. Geometry/pose rules remain
    // blocked, but the user can explicitly re-enable individual walls.
    previewEnabledOverrideByPiece.Clear();
    previewShownWhileHidden.Clear();
    previewDisableAllWalls = true;
  }

  private static bool IsDisableWallsKeeper(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    return piece.Name == "Floor"
        || piece.Name == "Ceiling"
        || piece.Name == "Movement Arrows"
        || piece.Name == "Champion Status Slot 1"
        || piece.Name == "Champion Status Slot 2"
        || piece.Name == "Champion Status Slot 3"
        || piece.Name == "Champion Status Slot 4";
  }

  private static bool IsFrontWallF1Card(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    return piece.Name == "FrontF1"
        || piece.Name == "Front Wall F1";
  }

  private bool TryGetFrontF1PreviewEnabledOverride(out bool value)
  {
    value = false;
    foreach (KeyValuePair<ViewportPiece, bool> entry in previewEnabledOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF1Card(entry.Key))
        continue;

      value = entry.Value;
      return true;
    }

    return false;
  }

  private bool TryGetFrontF1PreviewPositionOverride(
      ViewportPiece piece,
      out Vector2Int position)
  {
    if (piece != null
        && previewPositionOverrideByPiece.TryGetValue(piece, out position))
    {
      return true;
    }

    foreach (KeyValuePair<ViewportPiece, Vector2Int> entry in previewPositionOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF1Card(entry.Key))
        continue;
      if (piece != null && ReferenceEquals(entry.Key, piece))
        continue;

      position = entry.Value;
      return true;
    }

    position = default;
    return false;
  }

  private bool TryGetFrontF1PreviewWidthOverride(
      ViewportPiece piece,
      out int width)
  {
    if (piece != null
        && previewFrontF1WidthOverrideByPiece.TryGetValue(piece, out width))
    {
      width = StraightF1WallLogic.NormalizeFrontWallF1Width(width);
      return true;
    }

    foreach (KeyValuePair<ViewportPiece, int> entry in previewFrontF1WidthOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF1Card(entry.Key))
        continue;
      if (piece != null && ReferenceEquals(entry.Key, piece))
        continue;

      width = StraightF1WallLogic.NormalizeFrontWallF1Width(entry.Value);
      return true;
    }

    width = 0;
    return false;
  }

  private int GetFrontF3FullSourceWidthForViewEdit()
  {
    // The authored/original FrontF3 artwork is 141x49. ViewEdit Width is
    // intentionally expressed against that full source width, independent of
    // the 70x49 native center texture used by the normal V17 compositor.
    return 141;
  }

  private bool TryGetFrontF3PreviewEnabledOverride(out bool value)
  {
    foreach (KeyValuePair<ViewportPiece, bool> entry in previewEnabledOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF3Card(entry.Key))
        continue;

      value = entry.Value;
      return true;
    }

    value = false;
    return false;
  }

  private bool TryGetFrontF3PreviewWidthOverride(out int width)
  {
    foreach (KeyValuePair<ViewportPiece, int> entry in previewFrontF3WidthOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF3Card(entry.Key))
        continue;

      width = Mathf.Max(1, entry.Value);
      return true;
    }

    width = 0;
    return false;
  }

  private static bool IsFrontWallF2Card(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    return piece.Name == "FrontF2"
        || piece.Name == "Front Wall F2";
  }

  private static bool IsFrontWallF3Card(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    return piece.Name == "FrontF3"
        || piece.Name == "Front Wall F3";
  }

  private static bool IsLeftD3Piece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "LeftD3"
        || piece.Name == "Wall D3L2"
        || piece.Graphic == DungeonGraphicType.WallD3L2;
  }

  private static bool IsRightD3Piece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "RightD3"
        || piece.Name == "Wall D3R2"
        || piece.Graphic == DungeonGraphicType.WallD3R2;
  }


  private static bool IsViewEditGeometryWall(RelativeViewportCell cell)
  {
    return cell.IsWall;
  }

  private static bool IsLeftD3ObliqueOpening(RelativeViewportGeometry g)
  {
    return !IsViewEditGeometryWall(g.F0Left)
        && !IsViewEditGeometryWall(g.F0Right)
        && IsViewEditGeometryWall(g.F1Center)
        && !IsViewEditGeometryWall(g.F1Left);
  }

  private bool HasLeftD3LeadingStripActiveTile()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    int sampleX = previewX + forwardX * 2 - rightX * 2;
    int sampleY = previewY + forwardY * 2 - rightY * 2;

    if (!previewMiniMap.IsInside(sampleX, sampleY))
      return false;

    return previewMiniMap.GetTile(sampleX, sampleY).Type != DungeonTileType.Wall;
  }

  private void ApplyF1MinimapWallRecipe()
  {
    DisableAllWallRenderingPieces();

    if (layout == null || layout.Pieces == null)
      return;

    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    RelativeViewportGeometry g =
        RelativeViewportGeometry.Calculate(
            previewMiniMap,
            previewX,
            previewY,
            previewFacing);

    bool frontF1 =
        IsViewEditGeometryWall(g.F1Center);
    // Exposed left depth lane: F1/F2 centers open, F1-left open, F2-left open,
    // F3-left wall. This requires the side LeftF3 piece only. FrontF3 remains
    // the normal straight-ahead center-wall case. Keep it player-relative so
    // it works after moving or turning.
    bool leftLaneF3 =
        !IsViewEditGeometryWall(g.F1Center)
        && !IsViewEditGeometryWall(g.F2Center)
        && !IsViewEditGeometryWall(g.F1Left)
        && !IsViewEditGeometryWall(g.F2Left)
        && IsViewEditGeometryWall(g.F3Left);

    bool leftS2 =
        IsViewEditGeometryWall(g.F1Center)
        && IsViewEditGeometryWall(g.F2Center)
        && IsViewEditGeometryWall(g.F3Center)
        && !IsViewEditGeometryWall(g.F1Left)
        && !IsViewEditGeometryWall(g.F2Left)
        && IsViewEditGeometryWall(g.F3Left);

    bool frontF3 =
        (!IsViewEditGeometryWall(g.F1Center) &&
         !IsViewEditGeometryWall(g.F2Center) &&
         IsViewEditGeometryWall(g.F3Center))
        || leftS2;

    bool leftF0 = IsViewEditGeometryWall(g.F0Left);
    bool rightF0 = IsViewEditGeometryWall(g.F0Right);
    bool f0Mirror = GetF0MirrorFromPose();
    bool frontF1Mirror = leftS2 || GetFrontF1MirrorFromPose();

    bool leftF1 =
        !IsViewEditGeometryWall(g.F1Center) &&
        IsViewEditGeometryWall(g.F1Left);
    bool rightF1 =
        !IsViewEditGeometryWall(g.F1Center) &&
        IsViewEditGeometryWall(g.F1Right);

    bool leftF2 =
        !IsViewEditGeometryWall(g.F1Center) &&
        !IsViewEditGeometryWall(g.F2Center) &&
        IsViewEditGeometryWall(g.F2Left);
    bool rightF2 =
        !IsViewEditGeometryWall(g.F1Center) &&
        !IsViewEditGeometryWall(g.F2Center) &&
        IsViewEditGeometryWall(g.F2Right);

    bool leftF3 = leftLaneF3;
    bool rightF3 =
        !IsViewEditGeometryWall(g.F1Center) &&
        !IsViewEditGeometryWall(g.F2Center) &&
        !IsViewEditGeometryWall(g.F3Center) &&
        IsViewEditGeometryWall(g.F3Right);

    // RightD3 oblique-right opening derived only from player-relative near geometry,
    // never from absolute map coordinates. Verified examples include 1,6 East,
    // 1,16 East, 6,2 East, 6,14 East, and 15,7 East. Deeper F2/F3 cells
    // vary across those views, so they are deliberately not part of the rule.
    bool rightD3ObliqueOpening =
        !IsViewEditGeometryWall(g.F0Left)
        && !IsViewEditGeometryWall(g.F0Right)
        && IsViewEditGeometryWall(g.F1Center)
        && !IsViewEditGeometryWall(g.F1Right);

    // LeftD3 oblique-left opening is the independent mirror-side decision.
    // Verified at 2,17 North and 7,15 North; 16,17 North confirms that
    // LeftD3 and RightD3 can both be active at the same time.
    bool leftD3ObliqueOpening =
        IsLeftD3ObliqueOpening(g)
        && !leftS2;

    // Minimap occupancy signature, not a map pose.
    bool frontMirror =
        GetFrontF2LateralMirrorPhase(
            previewX,
            previewY,
            previewFacing);

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;

      bool enabled;
      int x;
      int y;
      bool mirror = false;
      int frontF1Width = 0;

      if (IsFrontWallF1Card(piece))
      {
        enabled = frontF1;
        // Display Y 42 -> Unity Y 47 (FrontF1 height 111).
        y = 47;
        mirror = frontF1Mirror;
        if (leftD3ObliqueOpening && rightD3ObliqueOpening)
            frontF1Width = StraightF1WallLogic.CompositeWidth160;
        else if (leftD3ObliqueOpening || rightD3ObliqueOpening)
            frontF1Width = StraightF1WallLogic.CompositeWidth191;
        else if (leftF0 && rightF0)
            frontF1Width = StraightF1WallLogic.CompositeWidth191;
        else if (leftF0 || rightF0)
            frontF1Width = StraightF1WallLogic.CompositeWidth191;
        else
            frontF1Width = StraightF1WallLogic.CompositeWidth;
        x = (leftF0 && rightF0)
            ? 0
            : frontF1Width == StraightF1WallLogic.CompositeWidth ? 0 : 32;

        // D3 oblique views keep their occupancy-specific FrontF1 anchor.
        // LeftD3 needs the first 32 screen pixels free, so FrontF1 starts at X=32.
        // RightD3-only views anchor FrontF1 at X=0. If both are active, LeftD3
        // wins because X=0 would cover the left oblique strip.
        if (leftD3ObliqueOpening)
          x = 32;
        else if (rightD3ObliqueOpening)
          x = 0;
      }
      else if (IsFrontWallF2Card(piece))
      {
        enabled = !IsViewEditGeometryWall(g.F1Center)
            && IsViewEditGeometryWall(g.F2Center);
        x = 0;
        y = DisplayYToUnityY(42, 74);
        mirror = frontMirror;
      }
      else if (IsFrontWallF3Card(piece))
      {
        enabled = frontF3;
        x = 77;
        y = DisplayYToUnityY(58, GetPieceHeightForEditorY(piece));
        mirror = GetSideWallMirrorFromPose();
      }
      else if (IsWallF0LeftPiece(piece))
      {
        enabled = leftF0;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int leftF0RefX, out int leftF0RefY))
        {
          x = leftF0RefX;
          y = DisplayYToUnityY(leftF0RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 0;
          y = DisplayYToUnityY(33, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF0RightPiece(piece))
      {
        enabled = rightF0;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int rightF0RefX, out int rightF0RefY))
        {
          x = rightF0RefX;
          y = DisplayYToUnityY(rightF0RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 191;
          y = DisplayYToUnityY(33, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF1LeftPiece(piece))
      {
        enabled = leftF1;
        mirror = GetSideWallMirrorFromPose();

        if (TryGetActiveCanonicalReferenceXY(piece, mirror, out int leftF1RefX, out int leftF1RefY))
        {
          x = leftF1RefX;
          y = DisplayYToUnityY(leftF1RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 0;
          y = DisplayYToUnityY(42, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF1RightPiece(piece))
      {
        enabled = rightF1;
        mirror = GetSideWallMirrorFromPose();

        if (TryGetActiveCanonicalReferenceXY(piece, mirror, out int rightF1RefX, out int rightF1RefY))
        {
          x = rightF1RefX;
          y = DisplayYToUnityY(rightF1RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 165;
          y = DisplayYToUnityY(41, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF2LeftPiece(piece))
      {
        enabled = leftF2;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int leftF2RefX, out int leftF2RefY))
        {
          x = leftF2RefX;
          y = DisplayYToUnityY(leftF2RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 0;
          y = DisplayYToUnityY(52, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF2RightPiece(piece))
      {
        enabled = rightF2;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int rightF2RefX, out int rightF2RefY))
        {
          x = rightF2RefX;
          y = DisplayYToUnityY(rightF2RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 147;
          y = DisplayYToUnityY(52, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF3LeftPiece(piece))
      {
        enabled = leftF3;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int leftF3RefX, out int leftF3RefY))
        {
          x = leftF3RefX;
          y = DisplayYToUnityY(leftF3RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 0;
          y = DisplayYToUnityY(58, GetPieceHeightForEditorY(piece));
        }
      }
      else if (IsWallF3RightPiece(piece))
      {
        enabled = rightF3;
        mirror = GetSideWallMirrorFromPose();
        if (TryGetActiveCanonicalReferenceXY(
                piece, mirror, out int rightF3RefX, out int rightF3RefY))
        {
          x = rightF3RefX;
          y = DisplayYToUnityY(rightF3RefY, GetPieceHeightForEditorY(piece));
        }
        else
        {
          x = 141;
          y = DisplayYToUnityY(58, GetPieceHeightForEditorY(piece));
        }
      }
      else if (piece.Name == "LeftS3")
      {
        enabled = leftS2;
        x = 0;
        y = DisplayYToUnityY(
            57,
            GetPieceHeightForEditorY(piece));
        mirror = piece.MirrorHorizontally;
        if (previewMirrorOverrideByPiece.TryGetValue(piece, out bool leftS3Mirror))
          mirror = leftS3Mirror;
      }
      else if (piece.Name == "RightS3")
      {
        // RightS3 is still manual-calibration only until its generic geometry
        // rule is verified.  Give the card real S3-space defaults so X/Y can
        // be tuned live in ViewEdit instead of showing the old placeholder
        // X=0 / Y=199 values.
        enabled = false;
        x = 216;
        y = DisplayYToUnityY(
            57,
            GetPieceHeightForEditorY(piece));
        mirror = piece.MirrorHorizontally;
        if (previewMirrorOverrideByPiece.TryGetValue(piece, out bool rightS3Mirror))
          mirror = rightS3Mirror;
      }
      else if (piece.Name == "LeftD3"
          || piece.Name == "Wall D3L2"
          || piece.Graphic == DungeonGraphicType.WallD3L2)
      {
        // Geometry-driven oblique left-side depth piece.
        // The first tiny leading strip is visible when the outer-left map tile
        // at 2-forward / 2-left is active/white. A black wall/non-existing
        // tile shifts the piece 9 px left so the strip disappears.
        enabled = leftD3ObliqueOpening;
        x = HasLeftD3LeadingStripActiveTile() ? 0 : -9;
        y = DisplayYToUnityY(
            58,
            GetPieceHeightForEditorY(piece));
        mirror = GetViewport17D3OuterMirror(false);
      }
      else if (piece.Name == "RightD3"
          || piece.Name == "Wall D3R2"
          || piece.Graphic == DungeonGraphicType.WallD3R2)
      {
        // Geometry-driven oblique right-side depth piece. Position/blit stay on
        // the existing RightD3 path; this rule decides only whether it is needed.
        enabled = rightD3ObliqueOpening;
        x = piece.EffectiveX;
        y = DisplayYToUnityY(
            58,
            GetPieceHeightForEditorY(piece));
        mirror = GetViewport17D3OuterMirror(true);
      }
      else
      {
        continue;
      }

      // Exposed-left LeftF3 visibility is geometry authority.
      if (leftLaneF3 && IsWallF3LeftPiece(piece))
      {
        enabled = true;
      }

      // Native DOS D3 center placement is authoritative.
      // FrontF3 is the raw 70px center at X=77.
      if (IsFrontWallF3Card(piece))
      {
        x = 77;
        y = DisplayYToUnityY(58, GetPieceHeightForEditorY(piece));
      }

      // RightD3 canonical position is authoritative. Ref Y is top-down display space.
      if ((piece.Name == "RightD3"
              || piece.Name == "Wall D3R2"
              || piece.Graphic == DungeonGraphicType.WallD3R2)
          && TryGetActiveCanonicalReferenceXY(
              piece, mirror, out int rightD3RefX, out int rightD3RefY))
      {
        x = rightD3RefX;
        y = DisplayYToUnityY(
            rightD3RefY, GetPieceHeightForEditorY(piece));
      }

      // LeftD3 X is geometry-driven from the outer-left active/black map tile.
      // D3 Y is canonical and always 58 in top-down display space.
      if ((piece.Name == "LeftD3"
              || piece.Name == "Wall D3L2"
              || piece.Graphic == DungeonGraphicType.WallD3L2)
          && enabled)
      {
        x = HasLeftD3LeadingStripActiveTile() ? 0 : -9;
        y = DisplayYToUnityY(
            58,
            GetPieceHeightForEditorY(piece));
      }

      if (IsFrontWallF3Card(piece))
      {
        if (previewMirrorOverrideByPiece.TryGetValue(
                piece, out bool frontF3MirrorOverride))
          mirror = frontF3MirrorOverride;
        else
          mirror = GetSideWallMirrorFromPose();
        if (previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool frontF3EnabledOverride))
          enabled = frontF3EnabledOverride;
      }

      // FrontF1 mirror is pose-parity driven and must flip when moving one
      // tile or turning 90 degrees. Keep it authoritative over any older
      // geometry-level mirror override.
      if (IsFrontWallF1Card(piece))
      {
        mirror = frontF1Mirror;
      }

      if (piece.Name == "LeftS3")
      {
        enabled = leftS2;
        x = 0;
        y = DisplayYToUnityY(
            57,
            GetPieceHeightForEditorY(piece));
        mirror = piece.MirrorHorizontally;
        if (previewMirrorOverrideByPiece.TryGetValue(
                piece, out bool leftS3MirrorAfter))
          mirror = leftS3MirrorAfter;
      }

      ResolvedNormalWallState state = new ResolvedNormalWallState
      {
        Enabled = enabled,
        Graphic = piece.Graphic,
        X = x,
        Y = y,
        Mirror = mirror,
        FrontF1Width = frontF1Width,
        FrontF2Width = 0
      };

      resolvedNormalWallByPiece[piece] = state;
      piece.Enabled = state.Enabled;
      piece.MirrorHorizontally = state.Mirror;
      piece.PoseOffsetX = 0;
      piece.PoseOffsetY = 0;
    }

    bool sideWallMirror = GetSideWallMirrorFromPose();
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null
          || (!IsWallF0LeftPiece(piece) && !IsWallF0RightPiece(piece)
              && !IsWallF1LeftPiece(piece) && !IsWallF1RightPiece(piece)
              && !IsWallF2LeftPiece(piece) && !IsWallF2RightPiece(piece)
              && !IsWallF3LeftPiece(piece) && !IsWallF3RightPiece(piece)))
        continue;

      bool resolvedSideMirror = sideWallMirror;

      if (resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState sideWallState))
      {
        sideWallState.Mirror = resolvedSideMirror;
        resolvedNormalWallByPiece[piece] = sideWallState;
      }

      piece.MirrorHorizontally = resolvedSideMirror;
    }

    // FrontF1 mirror is deterministic from the current map pose.
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsFrontWallF1Card(piece))
        continue;

      if (resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState frontF1State))
      {
        frontF1State.Mirror = frontF1Mirror;
        resolvedNormalWallByPiece[piece] = frontF1State;
      }

      piece.MirrorHorizontally = frontF1Mirror;
    }

    // LeftF0 mirror is deterministic from the current pose. A temporary manual
    // ViewEdit mirror override is applied later and can still win for testing.
    bool leftF0PoseMirror = GetSideWallMirrorFromPose();
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsWallF0LeftPiece(piece))
        continue;

      if (resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState leftF0StateAfterResolve))
      {
        leftF0StateAfterResolve.Mirror = leftF0PoseMirror;
        resolvedNormalWallByPiece[piece] = leftF0StateAfterResolve;
      }

      piece.MirrorHorizontally = leftF0PoseMirror;
    }

    // FrontF1 live X follows the canonical card reference for this geometry, so
    // the resolved value can never disagree with the Ref shown on the card.
    // Temporary ViewEdit X/Y overrides are applied afterward and still win.
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsFrontWallF1Card(piece))
        continue;

      if (!TryGetPieceCardReferenceXY(
              piece,
              GetFrontF1MirrorFromPose(),
              out int frontF1RefX,
              out _))
      {
        continue;
      }

      if (resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState frontF1StateAfterResolve))
      {
        frontF1StateAfterResolve.X = frontF1RefX;
        resolvedNormalWallByPiece[piece] = frontF1StateAfterResolve;
      }

      // Remove any older temporary ViewEdit X/Y edit for FrontF1 in the
      // solid-front geometries that previously owned this rule. Otherwise
      // ApplyTemporaryNormalWallPreviewOverrides() would put a stale X back.
      if (leftF0 && rightF0)
        previewPositionOverrideByPiece.Remove(piece);
    }

    // FrontF1 mirror is pose-parity driven. Temporary ViewEdit mirror
    // overrides are applied afterward and still win.
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsFrontWallF1Card(piece))
        continue;

      bool poseMirror = frontF1Mirror;

      if (resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState frontF1StateAfterResolve))
      {
        frontF1StateAfterResolve.Mirror = poseMirror;
        resolvedNormalWallByPiece[piece] = frontF1StateAfterResolve;
      }

      piece.MirrorHorizontally = poseMirror;
    }

    ApplyViewport17LiveDrawToResolvedWalls();
    ApplyTemporaryNormalWallPreviewOverrides();
  }

  /// <summary>
  /// Stationary-pose ViewEdit tests overlay geometry in resolved state
  /// only. They are never written to ViewportLayout.asset.
  /// </summary>
  private void ApplyTemporaryNormalWallPreviewOverrides()
  {
    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsWallRenderingPiece(piece))
        continue;

      bool hasEnabledOverride = previewEnabledOverrideByPiece.TryGetValue(
          piece, out bool previewEnabled);
      bool hasPositionOverride = previewPositionOverrideByPiece.TryGetValue(
          piece, out Vector2Int previewPosition);
      bool hasMirrorOverride = previewMirrorOverrideByPiece.TryGetValue(
          piece, out bool previewMirror);
      bool hasGraphicOverride = previewGraphicOverrideByPiece.TryGetValue(
          piece, out DungeonGraphicType previewGraphic);
      bool hasWidthOverride = false;
      bool hasFrontF3WidthOverride = false;
      int previewWidth = 0;
      int previewFrontF3Width = 0;
      if (IsFrontWallF1Card(piece)
          && previewFrontF1WidthOverrideByPiece.TryGetValue(
              piece, out previewWidth))
      {
        hasWidthOverride = true;
      }
      if (IsFrontWallF3Card(piece)
          && previewFrontF3WidthOverrideByPiece.TryGetValue(
              piece, out previewFrontF3Width))
      {
        hasFrontF3WidthOverride = true;
      }

      if (!hasEnabledOverride
          && !hasPositionOverride
          && !hasMirrorOverride
          && !hasWidthOverride
          && !hasFrontF3WidthOverride
          && !hasGraphicOverride)
      {
        continue;
      }

      if (!resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState state))
      {
        state = new ResolvedNormalWallState
        {
          Enabled = piece.Enabled,
          Graphic = piece.Graphic,
          X = piece.EffectiveX,
          Y = piece.EffectiveY,
          Mirror = piece.MirrorHorizontally,
          FrontF1Width = piece.FrontWallF1Width,
          FrontF2Width = piece.FrontWallF2Width
        };
      }

      if (hasEnabledOverride)
        state.Enabled = previewEnabled;
      if (hasGraphicOverride)
        state.Graphic = previewGraphic;
      if (hasPositionOverride)
      {
        state.X = previewPosition.x;
        state.Y = previewPosition.y;
      }
      if (hasMirrorOverride)
        state.Mirror = previewMirror;
      if (hasWidthOverride)
      {
        state.FrontF1Width =
            StraightF1WallLogic.NormalizeFrontWallF1Width(previewWidth);
      }
      if (hasFrontF3WidthOverride)
      {
        state.FrontF3Width = Mathf.Clamp(
            previewFrontF3Width, 1, GetFrontF3FullSourceWidthForViewEdit());
      }

      // Keep the resolved card in lockstep with the verified automatic
      // 10,5-West FrontF3 recipe (full authored width at X=185).
      if (IsFrontWallF3Card(piece)
          && IsViewport17D3RightOpenSlitFront())
      {
        state.FrontF3Width = NativeD3RightOpenSlitFrontWidth;
        previewFrontF3WidthOverrideByPiece[piece] =
            NativeD3RightOpenSlitFrontWidth;
      }

      resolvedNormalWallByPiece[piece] = state;
    }
  }

  /// <summary>
  /// Original-Dungeon-Master-style normal-wall authority:
  /// map + facing -> fixed relative cells -> fixed wall pieces.
  ///
  /// No saved views, no absolute map-coordinate cases, no perspective math.
  /// This stage changes only Enabled. Existing authored X/Y/width/source/mirror
  /// remain the fixed drawing recipe for each wall piece.
  /// </summary>
  private void ApplyFixedDungeonWallRecipe()
  {
    resolvedNormalWallByPiece.Clear();

    if (layout == null || layout.Pieces == null)
      return;

    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    // Always return geometry/source properties to the one shared authored
    // baseline before deciding which relative slots are occupied.
    RestoreNormalWallBaselineProperties();

    RelativeViewportGeometry g =
        RelativeViewportGeometry.Calculate(
            previewMiniMap,
            previewX,
            previewY,
            previewFacing);

    // CHATGPT_BUILD_SCUMMVM_RELATIVE_CELLS_STAGE1_20260829_AG
    // Source-backed Dungeon Master occupancy: each relative wall cell is
    // enabled directly from its own map cell. Do not manually suppress farther
    // cells; the original renderer gets occlusion from fixed draw order/shapes.
    bool leftF0   = IsViewEditGeometryWall(g.F0Left);
    bool rightF0  = IsViewEditGeometryWall(g.F0Right);

    bool leftF1   = IsViewEditGeometryWall(g.F1Left);
    bool frontF1  = IsViewEditGeometryWall(g.F1Center);
    bool rightF1  = IsViewEditGeometryWall(g.F1Right);

    bool leftF2   = IsViewEditGeometryWall(g.F2Left);
    bool rightF2  = IsViewEditGeometryWall(g.F2Right);

    bool leftF3   = IsViewEditGeometryWall(g.F3Left);
    bool frontF3  = IsViewEditGeometryWall(g.F3Center);
    bool rightF3  = IsViewEditGeometryWall(g.F3Right);

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (!IsNormalWallPiece(piece))
        continue;

      bool enabled = false;

      if (IsWallF0LeftPiece(piece))
        enabled = leftF0;
      else if (IsWallF0RightPiece(piece))
        enabled = rightF0;
      else if (IsWallF1LeftPiece(piece))
        enabled = leftF1;
      else if (IsFrontWallF1Card(piece))
        enabled = frontF1;
      else if (IsWallF1RightPiece(piece))
        enabled = rightF1;
      else if (IsWallF2LeftPiece(piece))
        enabled = leftF2;
      else if (IsFrontWallF2Card(piece))
        enabled = piece.Enabled;
      else if (IsWallF2RightPiece(piece))
        enabled = rightF2;
      else if (IsWallF3LeftPiece(piece))
        enabled = leftF3;
      else if (IsFrontWallF3Card(piece))
        enabled = frontF3;
      else if (IsWallF3RightPiece(piece))
        enabled = rightF3;
      else
      {
        // Legacy D3 helper pieces are not part of the first fixed-slot table.
        enabled = false;
      }

      if (!IsFrontWallF2Card(piece))
        piece.Enabled = enabled;
      piece.PoseOffsetX = 0;
      piece.PoseOffsetY = 0;

      // CHATGPT_BUILD_SCUMMVM_D1_Y_FIX_STAGE3_20260829_AI
      // ScummVM/DM destination frames for depth D1 only.
      // D1L: 0..63, D1C: 32..191, D1R: 160..223; ScummVM top-down y 9..119 converts to Unity bottom-up Y=16.
      // FrontF1 width 160 is centered by StraightF1WallLogic, so X=0
      // produces the source-backed D1C destination x=32.
      if (IsWallF1LeftPiece(piece))
      {
        piece.X = 0;
        piece.Y = 16;
      }
      else if (IsFrontWallF1Card(piece))
      {
        piece.X = 0;
        piece.Y = 16;
        piece.FrontWallF1Width = StraightF1WallLogic.CompositeWidth160;
      }
      else if (IsWallF1RightPiece(piece))
      {
        piece.X = 160;
        piece.Y = 16;
      }
    }
  }

  private static bool IsWallF0LeftPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F0Left" || piece.Name == "LeftF0";
  }

  private static bool IsWallF0RightPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F0Right" || piece.Name == "RightF0";
  }

  private static bool IsWallF1LeftPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F1Left" || piece.Name == "LeftF1";
  }

  private static bool IsWallF1RightPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F1Right" || piece.Name == "RightF1";
  }

  private static bool IsWallF2LeftPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F2Left" || piece.Name == "LeftF2";
  }

  private static bool IsWallF2RightPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F2Right" || piece.Name == "RightF2";
  }

  private static bool IsWallF3LeftPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F3Left" || piece.Name == "LeftF3";
  }

  private static bool IsWallF3RightPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    return piece.Name == "Wall F3Right" || piece.Name == "RightF3";
  }

  private static bool IsNormalWallPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (IsWallF0LeftPiece(piece)
        || IsWallF0RightPiece(piece)
        || IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece)
        || IsFrontWallF1Card(piece)
        || IsFrontWallF2Card(piece)
        || IsFrontWallF3Card(piece))
    {
      return true;
    }

    return piece.Name == "LeftS3"
        || piece.Name == "RightS3"
        || piece.Name == "LeftD3"
        || piece.Name == "RightD3"
        || piece.Name == "Wall D3L2"
        || piece.Name == "Wall D3R2"
        || piece.Name == "WallD3L2"
        || piece.Name == "WallD3R2";
  }

  private void CaptureNormalWallBaselinesFromLayout()
  {
    normalWallBaselineByName.Clear();

    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (!IsNormalWallPiece(piece))
        continue;

      string key = piece.Name ?? string.Empty;
      if (key.Length == 0)
        continue;

      normalWallBaselineByName[key] = new NormalWallBaseline
      {
        Graphic = piece.Graphic,
        X = piece.X,
        Y = piece.Y,
        Mirror = piece.MirrorHorizontally,
        FrontF1Width = piece.FrontWallF1Width,
        FrontF2Width = piece.FrontWallF2Width
      };
    }
  }

  private void RestoreNormalWallBaselineProperties()
  {
    if (layout == null || layout.Pieces == null)
      return;

    if (normalWallBaselineByName.Count == 0)
      CaptureNormalWallBaselinesFromLayout();

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (!IsNormalWallPiece(piece))
        continue;

      string key = piece.Name ?? string.Empty;
      if (!normalWallBaselineByName.TryGetValue(key, out NormalWallBaseline baseline))
        continue;

      piece.Graphic = baseline.Graphic;
      piece.X = baseline.X;
      piece.Y = baseline.Y;
      piece.MirrorHorizontally = baseline.Mirror;
      piece.PoseOffsetX = 0;
      piece.PoseOffsetY = 0;
      piece.FrontWallF1Width = baseline.FrontF1Width;
      piece.FrontWallF2Width = baseline.FrontF2Width;
    }
  }


  private bool TryGetResolvedNormalWallState(
      ViewportPiece piece,
      out ResolvedNormalWallState state)
  {
    state = default;
    return piece != null
        && resolvedNormalWallByPiece.TryGetValue(piece, out state);
  }

  private static int GetNormalWallRenderDepth(ViewportPiece piece)
  {
    if (piece == null)
      return -1;

    // Higher number = farther from the player. Compose draws far -> near.
    if (IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece)
        || IsFrontWallF3Card(piece)
        || piece.Graphic == DungeonGraphicType.WallD3L2
        || piece.Graphic == DungeonGraphicType.WallD3R2
        || piece.Name == "LeftD3"
        || piece.Name == "RightD3"
        || piece.Name == "Wall D3L2"
        || piece.Name == "Wall D3R2")
    {
      return 3;
    }

    if (IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsFrontWallF2Card(piece))
    {
      return 2;
    }

    if (IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsFrontWallF1Card(piece))
    {
      return 1;
    }

    if (IsWallF0LeftPiece(piece) || IsWallF0RightPiece(piece))
      return 0;

    return -1;
  }
  // Same foldout behaviour as ordinary ViewEdit wall cards.

  private bool IsFrontF3DraftModified()
  {
    return previewFrontF3Left16X != frontF3AppliedX
        || FrontF3Left16ReferenceY + previewFrontF3Left16YOffset != frontF3AppliedY
        || previewFrontF3Left16Width != frontF3AppliedWidth
        || previewFrontF3Left16Height != frontF3AppliedHeight
        || previewFrontF3CropMirror != frontF3AppliedMirror
        || previewAllowFrontF3Left16 != frontF3AppliedEnabled;
  }

  private void RevertUnappliedFrontF3Draft()
  {
    if (!IsFrontF3DraftModified()) return;
    previewFrontF3Left16X = frontF3AppliedX;
    previewFrontF3Left16YOffset = frontF3AppliedY - FrontF3Left16ReferenceY;
    previewFrontF3Left16Width = frontF3AppliedWidth;
    previewFrontF3Left16Height = frontF3AppliedHeight;
    previewFrontF3CropMirror = frontF3AppliedMirror;
    previewAllowFrontF3Left16 = frontF3AppliedEnabled;
  }

  private void ApplyFrontF3Draft()
  {
    frontF3AppliedX = previewFrontF3Left16X;
    frontF3AppliedY = FrontF3Left16ReferenceY + previewFrontF3Left16YOffset;
    frontF3AppliedWidth = previewFrontF3Left16Width;
    frontF3AppliedHeight = previewFrontF3Left16Height;
    frontF3AppliedMirror = previewFrontF3CropMirror;
    frontF3AppliedEnabled = previewAllowFrontF3Left16;
  }
  private void RecordV17DrawnWall(string family, int x, int y, int width)
  {
    string entry = family + "  X=" + x + " Y=" + y + " W=" + width;
    if (!v17DrawnWalls.Contains(entry))
      v17DrawnWalls.Add(entry);
  }

  // Global V17 ViewEdit policy: a wall card in Active Walls mode must
  // correspond to an on-screen wall blit, not to a selection, checkbox,
  // saved override, or a blit entirely outside the dungeon viewport.
  private bool WasV17WallBlittedOnScreen(string family, bool excludeFrontF3EdgeCrop = false)
  {
    if (string.IsNullOrEmpty(family))
      return false;
    string prefix = family == "FrontF3" ? "FrontF3 " : family + "  ";
    for (int i = 0; i < v17DrawnWalls.Count; i++)
    {
      string entry = v17DrawnWalls[i];
      if (!entry.StartsWith(prefix, System.StringComparison.Ordinal))
        continue;
      if (excludeFrontF3EdgeCrop && entry.StartsWith("FrontF3 D3 edge crop  ",
          System.StringComparison.Ordinal))
        continue;
      int xAt = entry.IndexOf(" X=", System.StringComparison.Ordinal);
      int yAt = entry.IndexOf(" Y=", System.StringComparison.Ordinal);
      int wAt = entry.IndexOf(" W=", System.StringComparison.Ordinal);
      if (xAt < 0 || yAt < 0 || wAt < 0)
        continue;
      int x, y, width;
      if (!int.TryParse(entry.Substring(xAt + 3, yAt - xAt - 3), out x)
          || !int.TryParse(entry.Substring(yAt + 3, wAt - yAt - 3), out y)
          || !int.TryParse(entry.Substring(wAt + 3), out width))
        continue;
      // A wall may have a valid draw command yet contribute no screen pixels.
      // The dungeon art occupies X=0..223 and Y=33..168.
      if (width > 0 && x < DungeonViewportWidth && x + width > 0
          && y < 169 && y + 49 > 33)
        return true;
    }
    return false;
  }

  private bool HasOuterD2Wall(int side)
  {
    return SampleViewport17Cell(side * 2, 2).State == Viewport17CellState.Wall;
  }

  // Preview-only switches for the two far outer walls (drawn at X=0 / X=180).
  private bool hideFarOuterWallLeft;
  private bool hideFarOuterWallRight;

  // The wall loop skips these while walls are hidden, so hand-ticked ones draw here.
  private void BlitHandTickedOuterWalls(Color32[] pixels)
  {
    if (!previewDisableAllWalls || graphics == null || !IsViewport17WallAuthorityActive())
      return;

    Viewport17Inspection inspection = BuildViewport17Inspection();
    bool mirror = GetSideWallMirrorFromPose();
    for (int side = -1; side <= 1; side += 2)
    {
      if (previewShownWhileHidden.Contains("FarWall" + side))
        BlitViewport17OuterD3Wall(pixels, inspection, side, mirror);
      BlitOuterD2Wall(pixels, side);
    }
  }

  private void DrawFarOuterWallRow(int side)
  {
    if (!IsViewport17WallAuthorityActive()
        || !HasViewport17OuterD3Wall(BuildViewport17Inspection(), side))
      return;

    string handKey = "FarWall" + side;
    bool hidden = previewDisableAllWalls ? !previewShownWhileHidden.Contains(handKey)
        : side < 0 ? hideFarOuterWallLeft : hideFarOuterWallRight;
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label(side < 0 ? "Far Wall L" : "Far Wall R",
        EditorStyles.boldLabel, GUILayout.Width(110f));
    bool shown = DrawCompactMouseOnlyToggle("Set", !hidden, false);
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();

    if (shown != hidden)
      return;
    if (previewDisableAllWalls)
    {
      SetPreviewFeatureEnabled(handKey, shown);
      if (shown) { if (side < 0) hideFarOuterWallLeft = false; else hideFarOuterWallRight = false; }
    }
    else if (side < 0) hideFarOuterWallLeft = !shown;
    else hideFarOuterWallRight = !shown;
    RefreshTemporaryNormalWallPreview();
    Repaint();
  }

  private void DrawOuterD2WallCard(int side)
  {
    if (!IsViewport17WallAuthorityActive() || !HasOuterD2Wall(side))
      return;

    var state = GetOuterD2WallState(side);
    var previous = state;
    bool hasApplied = appliedOuterD2WallValues.TryGetValue(side, out var applied);
    bool pending = hasApplied && !(state.x, state.y, state.mirror).Equals(applied);
    if (coveredOuterD2Walls.Contains(side) && !pending)
      return;

    if (!hasApplied)
    {
      applied = (state.x, state.y, state.mirror);
      appliedOuterD2WallValues[side] = applied;
    }
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label(side < 0 ? "D2L2" : "D2R2", EditorStyles.boldLabel, GUILayout.Width(110f));
    string handKey = "OuterD2" + side;
    if (previewDisableAllWalls)
    {
      bool ticked = previewShownWhileHidden.Contains(handKey);
      bool tick = DrawCompactMouseOnlyToggle("Set", ticked, false);
      if (tick != ticked)
      {
        SetPreviewFeatureEnabled(handKey, tick);
        if (tick) { state.enabled = true; previous.enabled = false; }
        else { RefreshTemporaryNormalWallPreview(); Repaint(); }
      }
    }
    else state.enabled = DrawCompactMouseOnlyToggle("Set", state.enabled, false);
    DrawIntStepperInline("X", ref state.x, 1, state.x != applied.x, true, 19f, 34f);
    DrawIntStepperInline("Y", ref state.y, 1, state.y != applied.y, true, 19f, 34f);
    Color previousColor = GUI.contentColor;
    if (state.mirror != applied.mirror)
      GUI.contentColor = Color.red;
    state.mirror = DrawCompactMouseOnlyToggle("Mirror", state.mirror, true);
    GUI.contentColor = previousColor;
    var draft = (state.x, state.y, state.mirror);
    if (DrawWallCalibrationApply(!draft.Equals(applied)))
    {
      appliedOuterD2WallValues[side] = draft;
      appliedOuterWallsByPose[(CurrentCalibrationPose, side)] = draft;
      Repaint();
    }
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();

    if (!state.Equals(previous))
    {
      outerD2WallOverrides[side] = state;
      RefreshTemporaryNormalWallPreview();
      Repaint();
    }
  }

  private void DrawV17ActualWallRows()
  {
    if (!IsViewport17WallAuthorityActive())
      return;

    // ViewEdit must list only images that the V17 compositor actually blitted
    // for this pose. The preview switch alone does not make a wall visible.
    // Reuse the compositor's recorded draw, not a second geometry decision.
    bool frontF3EdgeDrawn = WasV17WallBlittedOnScreen("FrontF3 D3 edge crop");
    if (!frontF3EdgeDrawn && !IsFrontF3DraftModified()
        && (previewAllowFrontF3Left16 || previewDisableAllWalls
            || !IsViewport17LeftD3FrontF3Extension(BuildViewport17Inspection())))
      return;
    GUILayout.Space(2f);
    // Present the native V17 wall exactly where ordinary wall cards appear.
    bool frontF3Left16Available = !previewDisableAllWalls
        && IsViewport17LeftD3FrontF3Extension(BuildViewport17Inspection());
    const int FrontF3CropOffscreenX = -20;
    int editX = previewFrontF3Left16X - FrontF3CropOffscreenX;
    int editY = FrontF3Left16ReferenceY + previewFrontF3Left16YOffset;
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label("FrontF3", EditorStyles.boldLabel, GUILayout.Width(110f));
    bool newLeft16 = DrawCompactMouseOnlyToggle(
        "Set", !previewDisableAllWalls && previewAllowFrontF3Left16, false);
    if (previewDisableAllWalls) newLeft16 = previewAllowFrontF3Left16;
    DrawIntStepperInline("X", ref editX, 1,
        previewFrontF3Left16X != frontF3AppliedX, true, 19f, 34f);
    DrawIntStepperInline("Y", ref editY, 1, editY != frontF3AppliedY, true, 19f, 34f);
    Color previousMirrorColor = GUI.contentColor;
    if (previewFrontF3CropMirror != frontF3AppliedMirror)
      GUI.contentColor = Color.red;
    bool newFrontF3Mirror = DrawCompactMouseOnlyToggle("Mirror", previewFrontF3CropMirror, true);
    GUI.contentColor = previousMirrorColor;
    using (new EditorGUI.DisabledScope(!IsFrontF3DraftModified()))
    {
      if (GUILayout.Button("Apply", GUILayout.Width(52f)))
      {
        ApplyFrontF3Draft();
        Repaint();
      }
    }
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();
    if (newFrontF3Mirror != previewFrontF3CropMirror)
    {
      previewFrontF3CropMirror = newFrontF3Mirror;
      RefreshTemporaryNormalWallPreview();
      Repaint();
    }
    if (newLeft16 != previewAllowFrontF3Left16)
    {
      previewAllowFrontF3Left16 = newLeft16;
      RefreshTemporaryNormalWallPreview();
      Repaint();
    }
    if (editX + FrontF3CropOffscreenX != previewFrontF3Left16X
        || editY != FrontF3Left16ReferenceY + previewFrontF3Left16YOffset)
    {
      previewFrontF3Left16X = editX + FrontF3CropOffscreenX;
      previewFrontF3Left16YOffset = editY - FrontF3Left16ReferenceY;
      RefreshTemporaryNormalWallPreview();
      Repaint();
    }
  }

  private static void RecordPaintedWallPixel(byte[] depths, int index, int depth)
  {
    byte encodedDepth = (byte)(depth + 1);
    if (depths[index] == 0 || encodedDepth < depths[index])
      depths[index] = encodedDepth;
  }

  private static bool IsWallPixelOccluding(byte wallDepthCode, int maxWallDepthCode)
  {
    return wallDepthCode != 0 && wallDepthCode <= maxWallDepthCode;
  }
  /// <summary>
  /// Edit Mode draw gate.
  /// There is no per-view/per-pose visibility store anymore.
  /// </summary>
  private static bool IsWallRenderingPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (IsNormalWallPiece(piece))
      return true;

    // LeftS3 / RightS3 are ViewEdit wall cards even though they are not part
    // of the normal V17 family classifier yet. Treat them as wall-rendering
    // pieces so Enabled/Mirror use the same temporary stationary-pose preview
    // override path as LeftF3/RightF3 instead of being reset by layout state.
    string name = piece.Name ?? string.Empty;
    if (name == "LeftS3" || name == "RightS3")
      return true;

    return name.Contains("Wall");
  }

  private void DisableAllWallRenderingPieces()
  {
    resolvedNormalWallByPiece.Clear();

    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (!IsWallRenderingPiece(piece))
        continue;
      if (IsFrontWallF2Card(piece))
      {
        piece.PoseOffsetX = 0;
        piece.PoseOffsetY = 0;
        continue;
      }

      piece.Enabled = false;
      piece.PoseOffsetX = 0;
      piece.PoseOffsetY = 0;
    }
  }

  private static void ClearFrontWallOverflowIntoUi(
      Color32[] pixels,
      int destinationY,
      int height)
  {
    if (pixels == null || height <= 0)
      return;

    Color32 background = DungeonViewportLightPalettes[0][0];
    int startY = Mathf.Max(0, destinationY);
    int endY = Mathf.Min(PreviewHeight, destinationY + height);

    for (int y = startY; y < endY; y++)
    {
      int row = y * PreviewWidth;
      for (int x = 224; x < PreviewWidth; x++)
        pixels[row + x] = background;
    }
  }

  private Texture2D GetReadableNativeFrontF1Texture()
  {
    Texture2D asset =
        AssetDatabase.LoadAssetAtPath<Texture2D>(NativeFrontF1AssetPath);

    if (asset != null
        && asset.width == 160
        && asset.height == 111
        && asset.isReadable)
    {
      return asset;
    }

    if (cachedNativeFrontF1ReadableCopy != null)
      return cachedNativeFrontF1ReadableCopy;

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? NativeFrontF1AssetPath
        : Path.Combine(projectRoot, NativeFrontF1AssetPath);

    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy =
        new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "FrontF1_RAW_160x111_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;

    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 160
        || readableCopy.height != 111)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedNativeFrontF1ReadableCopy = readableCopy;
    return cachedNativeFrontF1ReadableCopy;
  }

  private Texture2D GetReadableNativeFrontF2Texture()
  {
    Texture2D asset =
        AssetDatabase.LoadAssetAtPath<Texture2D>(NativeFrontF2AssetPath);

    if (asset != null
        && asset.width == 106
        && asset.height == 74
        && asset.isReadable)
    {
      return asset;
    }

    if (cachedNativeFrontF2ReadableCopy != null)
      return cachedNativeFrontF2ReadableCopy;

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? NativeFrontF2AssetPath
        : Path.Combine(projectRoot, NativeFrontF2AssetPath);

    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy =
        new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "FrontF2_RAW_106x74_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;

    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 106
        || readableCopy.height != 74)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedNativeFrontF2ReadableCopy = readableCopy;
    return cachedNativeFrontF2ReadableCopy;
  }

  private Texture2D GetReadableNativeFrontF3Texture()
  {
    Texture2D asset =
        AssetDatabase.LoadAssetAtPath<Texture2D>(NativeFrontF3AssetPath);

    if (asset != null
        && asset.width == 70
        && asset.height == 49
        && asset.isReadable)
    {
      return asset;
    }

    if (cachedNativeFrontF3ReadableCopy != null)
      return cachedNativeFrontF3ReadableCopy;

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? NativeFrontF3AssetPath
        : Path.Combine(projectRoot, NativeFrontF3AssetPath);

    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy =
        new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "FrontF3_RAW_70x49_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;

    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 70
        || readableCopy.height != 49)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedNativeFrontF3ReadableCopy = readableCopy;
    return cachedNativeFrontF3ReadableCopy;
  }

  /// <summary>
  /// V17 native-DOS D2 renderer. DOS GRAPHICS.DAT layout 696 places the
  /// original D2 wall graphics at viewport X 0 / 59 / 146 and viewport Y 19.
  /// The screen viewport starts at Y 33, so ViewEdit/Game display Y is 52.
  /// As with D3, left and right are drawn first and the center is drawn last.
  /// On the alternate wall phase the DOS engine swaps the side source and
  /// flips it, while the center source is flipped in place.
  /// </summary>
  private void BlitOuterD2Wall(Color32[] pixels, int side)
  {
    if (!HasOuterD2Wall(side)
        || (previewDisableAllWalls && !previewShownWhileHidden.Contains("OuterD2" + side)))
      return;

    var state = GetOuterD2WallState(side);

    // DOS zones 707/708 swap the left and right sources on the mirrored phase.
    string path = (side < 0) != state.mirror
        ? "Assets/Art/Walls/Wall_D2L2_DOS_0099_8x52.png"
        : "Assets/Art/Walls/Wall_D2R2_DOS_0098_8x52.png";
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable || texture.width != 8 || texture.height != 52)
      return;

    int y = DisplayYToUnityY(state.y, texture.height);
    Color32[] source = texture.GetPixels32();
    bool visible = false;
    for (int sy = 0; sy < texture.height; sy++)
    {
      int dy = y + sy;
      if (dy < 0 || dy >= PreviewHeight)
        continue;

      for (int sx = 0; sx < texture.width; sx++)
      {
        int dx = state.x + sx;
        if (dx < 0 || dx >= DungeonViewportWidth)
          continue;

        int sampleX = state.mirror ? texture.width - 1 - sx : sx;
        Color32 color = source[sy * texture.width + sampleX];
        int index = dy * PreviewWidth + dx;
        byte wallDepth = paintedWallDepths[index];
        // The inner D2 wall has already drawn. Keep its opaque pixels in front.
        if (color.a == 0 || (wallDepth != 0 && wallDepth <= 3))
          continue;

        visible = true;
        if (!state.enabled)
          continue;

        pixels[index] = color;
        RecordPaintedWallPixel(paintedWallDepths, index, 2);
      }
    }

    if (!visible)
      coveredOuterD2Walls.Add(side);
    else if (state.enabled)
      RecordV17DrawnWall(side < 0 ? "D2L2" : "D2R2", state.x, y, texture.width);
  }

  private bool PreviewTileIsWall(int x, int y)
  {
    return previewMiniMap != null
        && previewMiniMap.IsInside(x, y)
        && previewMiniMap.GetTile(x, y).Type == DungeonTileType.Wall;
  }

  // A corner wall can expose its forward-facing end as well as its side.
  // Resolve the visible physical face from wall geometry, for both champion
  // mirrors and ordinary wall ornaments. Never replace the stored wall face.
  private bool IsVisibleSideWallFace(string physicalFace, string sideFace,
      int wallX, int wallY)
  {
    if (string.Equals(physicalFace, sideFace,
        System.StringComparison.OrdinalIgnoreCase))
      return true;

    // Perpendicular end face, only if that actual wall face borders an open
    // square. E.g. a right S2 wall can expose its east face to a west-looking
    // observer around the corner.
    if (!string.Equals(physicalFace, OppositeFacingName(previewFacing),
        System.StringComparison.OrdinalIgnoreCase))
      return false;
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    return PreviewTileIsOpen(wallX - fx, wallY - fy);
  }

  // Wall feature visibility: wall ornaments and champion mirrors share
  // the same corridor, physical-face and V17 occlusion checks.
  private bool IsSharedWallFeatureVisible(
      int wallX, int wallY, string wallFace, bool wallTilePlacement,
      int maxFrontDepth = 3, int maxSideDepth = 3)
  {
    if (previewMiniMap == null || string.IsNullOrEmpty(wallFace))
      return false;

    WallOrnamentPlacement geometry = new WallOrnamentPlacement
    {
      x = wallX,
      y = wallY,
      wall = wallFace,
      wallTilePlacement = wallTilePlacement
    };
    // The ornament resolver locates candidate projections, but only V17 is
    // authoritative for whether their actual wall surface was drawn. This
    // also rejects distant decorations whose source tile is not a wall.
    if (!TryGetStandardWallOrnamentProjectionInCurrentPose(
        geometry, maxFrontDepth, maxSideDepth, out _, out _, out _))
      return false;

    return IsV17DrawnWallFeatureFace(wallX, wallY, wallFace, wallTilePlacement);
  }

  // One geometric ownership check for every feature on a wall. Distances and
  // mirroring belong to the existing artwork projection; visibility belongs
  // exclusively to the corresponding V17 wall surface.
  private bool IsV17DrawnWallFeatureFace(
      int x, int y, string wallFace, bool wallTilePlacement)
  {
    if (previewMiniMap == null || string.IsNullOrEmpty(wallFace))
      return false;

    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    DungeonMap.GetRightOffset(previewFacing, out int rx, out int ry);
    int wallX = x;
    int wallY = y;
    string physicalFace = wallFace;
    if (!wallTilePlacement)
    {
      // Corridor-stored ornaments describe the direction TO the wall.
      // Convert them to the solid wall tile and its facing surface.
      if (string.Equals(wallFace, FacingName(previewFacing),
          System.StringComparison.OrdinalIgnoreCase))
      {
        wallX += fx;
        wallY += fy;
        physicalFace = OppositeFacingName(previewFacing);
      }
      else if (string.Equals(wallFace,
          FacingName(TurnPreviewFacingLeft(previewFacing)),
          System.StringComparison.OrdinalIgnoreCase))
      {
        wallX -= rx;
        wallY -= ry;
        physicalFace = FacingName(TurnPreviewFacingRight(previewFacing));
      }
      else if (string.Equals(wallFace,
          FacingName(TurnPreviewFacingRight(previewFacing)),
          System.StringComparison.OrdinalIgnoreCase))
      {
        wallX += rx;
        wallY += ry;
        physicalFace = FacingName(TurnPreviewFacingLeft(previewFacing));
      }
      else
        return false;
    }

    if (!PreviewTileIsOrnamentWall(wallX, wallY))
      return false;

    int dx = wallX - previewX;
    int dy = wallY - previewY;
    int depth = dx * fx + dy * fy;
    int lane = dx * rx + dy * ry;
    // A D1 side-wall artwork slot represents the wall face facing INTO the
    // player's corridor.  A perpendicular end face (facing back toward the
    // player) is not that surface: a neighbouring open square must not make
    // it visible through the corner.  Leave separately resolved F2 corner
    // projections and the original V17 wall drawing unchanged.
    if (depth == 1 && (lane == -1 || lane == 1)
        && string.Equals(physicalFace, OppositeFacingName(previewFacing),
            System.StringComparison.OrdinalIgnoreCase))
      return false;
    string family = null;
    // The end face of an immediately adjacent corner wall belongs to the
    // drawn D1 side wall strip, even though the feature artwork is front-on.
    if (depth == 0 && (lane == -1 || lane == 1)
        && string.Equals(physicalFace, FacingName(previewFacing),
            System.StringComparison.OrdinalIgnoreCase)
        && PreviewTileIsOpen(wallX + fx, wallY + fy))
      family = lane == -1 ? "LeftF1" : "RightF1";
    else if (lane == 0 && depth >= 1 && depth <= 3
        && string.Equals(physicalFace, OppositeFacingName(previewFacing),
            System.StringComparison.OrdinalIgnoreCase))
      family = "FrontF" + depth;
    else if (lane == -1 && depth >= 1 && depth <= 3
        && IsVisibleSideWallFace(physicalFace,
            FacingName(TurnPreviewFacingRight(previewFacing)), wallX, wallY))
      family = "LeftF" + depth;
    else if (lane == 1 && depth >= 1 && depth <= 3
        && IsVisibleSideWallFace(physicalFace,
            FacingName(TurnPreviewFacingLeft(previewFacing)), wallX, wallY))
      family = "RightF" + depth;
    else if (depth == 3 && (lane == -2 || lane == 2)
        && string.Equals(physicalFace, lane < 0
            ? FacingName(TurnPreviewFacingRight(previewFacing))
            : FacingName(TurnPreviewFacingLeft(previewFacing)),
            System.StringComparison.OrdinalIgnoreCase)
        && PreviewTileIsOpen(wallX - (lane < 0 ? -1 : 1) * rx,
            wallY - (lane < 0 ? -1 : 1) * ry))
    {
      // Outer side is owned by the actual V17 draw, not the center corridor.
      if (!IsViewport17WallAuthorityActive()) return false;
      return WasV17WallBlittedOnScreen(lane < 0 ? "LeftD3" : "RightD3");
    }
    if (family == null)
      return false;

    // V17 writes this list only when the corresponding wall actually blits.
    // Keep the old non-V17 preview mode operable without guessing visibility.
    if (!IsViewport17WallAuthorityActive())
      return true;
    for (int i = 0; i < v17DrawnWalls.Count; i++)
    {
      if (v17DrawnWalls[i].StartsWith(family + "  ",
          System.StringComparison.Ordinal)
          || (family == "FrontF3"
              && v17DrawnWalls[i].StartsWith("FrontF3 ",
                  System.StringComparison.Ordinal)))
        return true;
    }
    return false;
  }

  // Display only: preserve the full side names in calibration keys.
  private static string ShortProjectionLabel(string projection)
  {
    if (projection == "Left") return "L";
    if (projection == "Right") return "R";
    return projection.Replace(":Left", ":L").Replace(":Right", ":R");
  }

  private int GetNativeDosInspectionPile(FloorItemPlacement item)
  {
    int pile = 0;
    foreach (var other in GetCurrentFloorItems())
    {
      if (GetFloorItemInstanceId(other) == GetFloorItemInstanceId(item)) break;
      if (other.x == item.x && other.y == item.y && other.cell == item.cell && IsPreviewFeatureEnabled(GetFloorItemFeatureKey(other)) && GetFloorItemTexture(other) != null) pile++;
    }
    return pile;
  }

  private static Texture2D GenerateDmScaledWallDecoration(
      Texture2D source,
      int targetWidth,
      int targetHeight,
      byte[] colorMap,
      string textureName)
  {
    if (source == null
        || !source.isReadable
        || targetWidth <= 0
        || targetHeight <= 0
        || colorMap == null
        || colorMap.Length < 16)
    {
      return null;
    }

    Color32[] sourcePixels = source.GetPixels32();
    Color32[] targetPixels = new Color32[targetWidth * targetHeight];

    // ONE DOS 6-bit sampler for all generated ornament distance artwork.
    // No legacy rounding, sampling-direction or virtual-padding options.
    int samplingSourceWidth = source.width;
    int stepX = DosSixBitStep(samplingSourceWidth, targetWidth);
    int stepY = DosSixBitStep(source.height, targetHeight);

    Color32[] brightPalette = DungeonViewportLightPalettes[0];

    for (int y = 0; y < targetHeight; y++)
    {
      // Unity rows are bottom-up; DOS samples top-down.
      int samplingY = targetHeight - 1 - y;
      int sourceY = source.height - 1 - DosSixBitSample(stepY, samplingY, source.height);
      int sourceRow = sourceY * source.width;
      int targetRow = y * targetWidth;

      for (int x = 0; x < targetWidth; x++)
      {
        int sourceX = DosSixBitSample(stepX, x, samplingSourceWidth);
        Color32 sourcePixel = sourcePixels[sourceRow + sourceX];
        if (sourcePixel.a == 0)
        {
          targetPixels[targetRow + x] = new Color32(0, 0, 0, 0);
          continue;
        }

        int sourcePaletteIndex = FindExactDmPaletteIndexOrNearest(
            sourcePixel,
            brightPalette);
        int mappedPaletteIndex = colorMap[sourcePaletteIndex];
        mappedPaletteIndex = Mathf.Clamp(mappedPaletteIndex, 0, 15);

        // Original DOS blit uses transparency index 10.
        // Therefore palette index 10 in the distance-scaled bitmap is a
        // transparency key and must reveal the wall behind the ornament.
        if (mappedPaletteIndex == 10)
        {
          targetPixels[targetRow + x] = new Color32(0, 0, 0, 0);
          continue;
        }

        Color32 mapped = brightPalette[mappedPaletteIndex];
        mapped.a = sourcePixel.a;
        targetPixels[targetRow + x] = mapped;
      }
    }


    Texture2D generated = new Texture2D(
        targetWidth,
        targetHeight,
        TextureFormat.RGBA32,
        false);
    generated.name = textureName;
    generated.filterMode = FilterMode.Point;
    generated.wrapMode = TextureWrapMode.Clamp;
    generated.SetPixels32(targetPixels);
    generated.Apply(false, false);
    return generated;
  }

  private static void BlitPieceIntoPreview(
      Color32[] dest,
      Texture2D source,
      int destinationX,
      int destinationY,
      bool mirrorHorizontally = false,
      byte[] wallDepths = null, int wallDepth = -1, byte[] nearerDepths = null)
  {
    if (!source.isReadable)
      return;

    Color32[] sourcePixels = source.GetPixels32();

    for (int sourceY = 0; sourceY < source.height; sourceY++)
    {
      int targetY = destinationY + sourceY;
      if (targetY < 0 || targetY >= PreviewHeight)
        continue;

      for (int column = 0; column < source.width; column++)
      {
        int sourceX = mirrorHorizontally
            ? source.width - 1 - column
            : column;
        int targetX = destinationX + column;

        // Dungeon/map graphics are clipped to the original 224-pixel viewport.
        // Right-side walls may extend geometrically past X=223, but they must
        // never paint into the HUD / magenta border at X>=224.
        if (targetX < 0 || targetX >= DungeonViewportWidth)
          continue;

        Color32 sourceColour =
            sourcePixels[sourceY * source.width + sourceX];
        if (sourceColour.a == 0)
          continue;

        int index = targetY * PreviewWidth + targetX;
        // A nearer lateral door already painted here hides this farther wall.
        if (nearerDepths != null && wallDepth >= 0
            && IsWallPixelOccluding(nearerDepths[index], wallDepth))
          continue;
        dest[index] = sourceColour;
        if (wallDepths != null && wallDepth >= 0)
          RecordPaintedWallPixel(wallDepths, index, wallDepth);
      }
    }
  }

  private static void BlitPieceScaledIntoPreview(
      Color32[] dest,
      Texture2D source,
      int destinationX,
      int destinationY,
      int destWidth,
      int destHeight,
      bool mirrorHorizontally = false,
      bool skipCyanTransparencyKey = false,
      byte[] colorMap = null)
  {
    if (source == null)
      return;

    BlitPieceScaledIntoPreview(
        dest,
        source,
        destinationX,
        destinationY,
        destWidth,
        destHeight,
        mirrorHorizontally,
        0,
        0,
        source.width,
        source.height,
        skipCyanTransparencyKey,
        colorMap);
  }

  private static void BlitPieceScaledIntoPreview(
      Color32[] dest,
      Texture2D source,
      int destinationX,
      int destinationY,
      int destWidth,
      int destHeight,
      bool mirrorHorizontally,
      int sourceX,
      int sourceY,
      int sourceWidth,
      int sourceHeight,
      bool skipCyanTransparencyKey = false,
      byte[] colorMap = null)
  {
    if (!source.isReadable
        || destWidth <= 0
        || destHeight <= 0
        || sourceWidth <= 0
        || sourceHeight <= 0)
    {
      return;
    }

    Color32[] sourcePixels = source.GetPixels32();

    for (int destRow = 0; destRow < destHeight; destRow++)
    {
      int targetY = destinationY + destRow;
      if (targetY < 0 || targetY >= PreviewHeight)
        continue;

      int sampleY = sourceY + destRow * sourceHeight / destHeight;
      if (sampleY < 0 || sampleY >= source.height)
        continue;

      for (int destCol = 0; destCol < destWidth; destCol++)
      {
        int offsetX = destCol * sourceWidth / destWidth;
        int sampleX = mirrorHorizontally
            ? sourceX + sourceWidth - 1 - offsetX
            : sourceX + offsetX;
        if (sampleX < 0 || sampleX >= source.width)
          continue;

        int targetX = destinationX + destCol;

        // Scaled dungeon/map graphics obey the same hard X=224 viewport clip.
        if (targetX < 0 || targetX >= DungeonViewportWidth)
          continue;

        Color32 sourceColour =
            sourcePixels[sampleY * source.width + sampleX];
        if (sourceColour.a == 0)
          continue;

        // Some original Dungeon Master item artwork uses pure cyan as its
        // transparency key instead of alpha. Keep this opt-in so wall and
        // ornament scaling is unchanged; generated floor-item depths can
        // discard the key colour before writing into the framebuffer.
        if (skipCyanTransparencyKey
            && sourceColour.r == 0
            && sourceColour.g == 255
            && sourceColour.b == 255)
        {
          continue;
        }

        // Optional Dungeon Master distance-palette remap. The F2 apple uses
        // the recovered Medium map, which turns the bright source red into
        // the darker brown/orange seen in the original DOS F2 view.
        if (colorMap != null && colorMap.Length >= 16)
        {
          Color32[] brightPalette = DungeonViewportLightPalettes[0];
          int sourcePaletteIndex =
              FindExactDmPaletteIndexOrNearest(sourceColour, brightPalette);
          int mappedPaletteIndex =
              Mathf.Clamp(colorMap[sourcePaletteIndex], 0, 15);
          sourceColour = brightPalette[mappedPaletteIndex];
        }

        dest[targetY * PreviewWidth + targetX] = sourceColour;
      }
    }
  }

  private void RefreshTemporaryNormalWallPreview()
  {
    if (Application.isPlaying)
      return;

    // Enabled/Mirror/X/Y tests are a ViewEdit overlay only. Do NOT rebuild the
    // automatic wall recipe here: after navigation that would switch away from
    // the destination pose's normal navigation state and could change the
    // default walls. Compose reads the temporary override dictionaries directly.
    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }
}
