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

// Part of ViewportLayoutEditor (partial class). Inspector cards, toolbars, map pose controls, edit-mode preview composition.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  /// <summary>
  /// Keep the Inspector's vertical span. Horizontally, fit the widest
  /// ViewEdit row and right-align to the Inspector so the game view is not
  /// resized to 1920.
  /// </summary>
  private static Rect ContentRectOverInspector(
      ViewportLayoutEditor window,
      Rect inspectorRect)
  {
    float width = window != null
        ? window.MeasureViewEditContentWidth()
        : 560f;
    float x = inspectorRect.xMax - width;
    if (x < 0f)
      x = inspectorRect.x;

    // ViewEdit always spans the full monitor height: top Y = 0 and the
    // bottom edge at the monitor maximum. Keep only the fitted content width.
    return new Rect(x, 0f, width, GetViewEditMonitorHeight());
  }

  private static void CoverInspector(EditorWindow window, Rect inspectorRect)
  {
    if (window == null || inspectorRect.width < 1f || inspectorRect.height < 1f)
      return;

    UndockIfShared(window);

    if (window.maximized)
      window.maximized = false;

    Vector2 min = window.minSize;
    if (min.x > inspectorRect.width || min.y > inspectorRect.height)
    {
      window.minSize = new Vector2(
          Mathf.Min(min.x, inspectorRect.width),
          Mathf.Min(min.y, inspectorRect.height));
    }

    window.position = inspectorRect;
    window.Focus();
  }

  private static object GetEditorWindowParent(EditorWindow window)
  {
    if (window == null)
      return null;

    FieldInfo parentField = typeof(EditorWindow).GetField(
        "m_Parent",
        BindingFlags.Instance | BindingFlags.NonPublic);
    if (parentField == null)
      return null;

    return parentField.GetValue(window);
  }

  private static EditorWindow FindInspectorWindow()
  {
    if (IsInspectorWindow(mouseOverWindow))
      return mouseOverWindow;

    EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
    EditorWindow fallback = null;
    for (int i = 0; i < windows.Length; ++i)
    {
      EditorWindow candidate = windows[i];
      if (!IsInspectorWindow(candidate))
        continue;

      if (candidate.hasFocus)
        return candidate;

      if (fallback == null)
        fallback = candidate;
    }

    return fallback;
  }

  private static bool IsInspectorWindow(EditorWindow window)
  {
    return window != null
        && window.GetType().FullName == "UnityEditor.InspectorWindow";
  }

  private static bool IsDungeonFeaturesWindow(EditorWindow window)
  {
    if (window == null)
      return false;

    string typeName = window.GetType().Name;
    string title = window.titleContent != null
        ? window.titleContent.text
        : string.Empty;

    return string.Equals(typeName, "DungeonFeatureEditor",
               System.StringComparison.Ordinal)
        || typeName.IndexOf("DungeonFeature",
               System.StringComparison.OrdinalIgnoreCase) >= 0
        || string.Equals(title, "Dungeon Features",
               System.StringComparison.Ordinal);
  }

  private static void MaximizeDungeonFeaturesWindow()
  {
    EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
    for (int i = 0; i < windows.Length; ++i)
    {
      EditorWindow candidate = windows[i];
      if (!IsDungeonFeaturesWindow(candidate))
        continue;

      candidate.Focus();
      if (!candidate.maximized)
        candidate.maximized = true;

      // The window has now been opened and maximized. Request keyboard focus
      // from DungeonFeatureEditor itself; IMGUI must first register its text
      // control on a Repaint before FocusTextInControl can take effect.
      MethodInfo focusMethod = candidate.GetType().GetMethod(
          "FocusSearchItem", BindingFlags.Public | BindingFlags.Instance,
          null, System.Type.EmptyTypes, null);
      if (focusMethod != null)
        focusMethod.Invoke(candidate, null);
      else
        Debug.LogWarning("ViewEdit: Dungeon Features Search item focus method is missing.");
      return;
    }
  }

  private bool IsHiddenFromEditorPieceList(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    // The native edge crop has its own controls. The normal FrontF3 card
    // owns the center, lanes, and other FrontF3 strips drawn by V17.
    if (piece.Name == "FrontF3" && showOnlyWallsNeededForCurrentPose
        && showWallsActivFilter && IsViewport17WallAuthorityActive())
    {
      return !WasV17WallBlittedOnScreen("FrontF3", excludeFrontF3EdgeCrop: true)
          && !HasPendingWallCardCalibration(piece)
          && !IsWallCardStickyVisibleForCurrentPose(piece);
    }

    // Permanent ViewEdit exclusions.
    if (piece.Name == "Front Wall F1"
        || piece.Name == "Ceiling"
        || piece.Name == "Floor"
        || piece.Graphic == DungeonGraphicType.Ceiling
        || piece.Graphic == DungeonGraphicType.Floor
        || piece.Name == "Movement Arrows"
        || piece.Graphic == DungeonGraphicType.MovementArrows
        || piece.Name == "Champion Status Slot 1"
        || piece.Name == "Champion Status Slot 2"
        || piece.Name == "Champion Status Slot 3"
        || piece.Name == "Champion Status Slot 4"
        || piece.Name == "Ceiling Strip 84"
        || piece.Name == "Ceiling Strip 85")
    {
      return true;
    }

    // Generic stairs-down rule: when the near-center relative cell is a
    // down-stair, FrontF2 is replaced by the stair opening and is not a
    // comparison card for this pose.
    if (IsViewport17NearCenterStairsDown()
        && (IsFrontWallF2Card(piece)
            || FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic)))
    {
      return true;
    }


    // Manual inspection cards may remain reachable only while the user is in
    // Show All Walls mode on the current pose. In the normal geometry-filtered
    // mode (including immediately after any pose change), disabled walls must
    // not leak into the ViewEdit list.
    if (!showOnlyWallsNeededForCurrentPose
        && piece.Name == "LeftS3")
      return false;

    if (showOnlyWallsNeededForCurrentPose && showWallsActivFilter
        && IsViewport17WallAuthorityActive()
        && (IsNormalWallPiece(piece) || piece.Name == "LeftS3"
            || piece.Name == "RightS3"))
    {
      // The compositor is the sole authority for active V17 wall rows.
      // An override or a sticky editor card may never resurrect a non-blitted
      // wall. The explicit All Walls mode is the inspection escape hatch.
      string drawnFamily = GetViewport17NormalWallFamily(piece);
      if (string.IsNullOrEmpty(drawnFamily))
        drawnFamily = piece.Name;
      // A card whose Set was clicked stays listed, so it can be ticked again.
      if (!WasV17WallBlittedOnScreen(drawnFamily) && !HasPendingWallCardCalibration(piece)
          && !HasPreviewEnabledOverrideForPieceOrFamily(piece)
          && !IsWallCardStickyVisibleForCurrentPose(piece))
        return true;
    }

    if (showOnlyWallsNeededForCurrentPose
        && IsWallEditorPiece(piece))
    {
      // Edit Mode: show walls required by the preview geometry.
      // Play Mode: show the walls the runtime renderer has actually enabled.
      bool wallIsActive =
          Application.isPlaying
          ? piece.Enabled
          : IsWallNeededForCurrentPose(piece);

      // Any temporary ViewEdit interaction with a piece must keep its card
      // visible for the rest of the current pose, even when Enabled was turned
      // OFF. The temporary override dictionaries are cleared on pose/facing
      // change, so the card naturally disappears/resets when leaving the pose.
      if (HasPreviewEnabledOverrideForPieceOrFamily(piece)
          || previewMirrorOverrideByPiece.ContainsKey(piece)
          || previewPositionOverrideByPiece.ContainsKey(piece)
          || IsWallCardStickyVisibleForCurrentPose(piece))
      {
        wallIsActive = true;
      }

      if (!wallIsActive)
        return true;
    }

    return false;
  }


  private bool PieceMatchesSearchFilter(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (showOnlyWallsNeededForCurrentPose && showWallsActivFilter)
    {
      // Active-wall view normally follows the current resolved draw set.
      // Exception: once the user touches a wall card at this pose, keep that
      // card/family visible even after Enabled is turned OFF so it can be
      // switched back ON. This is especially important for LeftD3/RightD3,
      // whose visible card can be backed by Wall D3L2/Wall D3R2 aliases.
      return IsWallCardStickyVisibleForCurrentPose(piece)
          || MatchesShowWallsActivFilter(piece);
    }

    string search = (pieceSearchText ?? string.Empty).Trim();
    if (search.Length > 0)
    {
      string name = piece != null ? piece.Name ?? string.Empty : string.Empty;
      return name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    if (pieceSearchFamilyIndex <= 0
        || pieceSearchFamilyIndex >= PieceSearchFamilyOptions.Length)
    {
      return !IsOnDemandSearchPiece(piece);
    }

    string selectedFamily =
        PieceSearchFamilyOptions[pieceSearchFamilyIndex];
    return PieceMatchesSearchFamily(piece, selectedFamily);
  }

  /// <summary>
  /// Movement Arrows, Champion Status Slots, Ceiling, and Floor stay off the
  /// unfiltered ViewEdit list; Search Pieces text/family can still reveal them.
  /// </summary>
  private static bool IsOnDemandSearchPiece(ViewportPiece piece)
  {
    return PieceMatchesSearchFamily(piece, "Arrows")
        || PieceMatchesSearchFamily(piece, "Champion Slot 1")
        || PieceMatchesSearchFamily(piece, "Champion Slot 2")
        || PieceMatchesSearchFamily(piece, "Champion Slot 3")
        || PieceMatchesSearchFamily(piece, "Champion Slot 4")
        || PieceMatchesSearchFamily(piece, "Ceiling")
        || PieceMatchesSearchFamily(piece, "Floor");
  }

  /// <summary>
  /// Exact family filters for the Search Pieces dropdown. Prefixes use FrontF /
  /// LeftF / RightF so LeftD3 and RightD3 are not included in Left / Right.
  /// </summary>
  private static bool PieceMatchesSearchFamily(
      ViewportPiece piece,
      string family)
  {
    if (piece == null)
      return false;

    string name = piece.Name ?? string.Empty;
    switch (family)
    {
      case "Front":
        return name.StartsWith("FrontF", System.StringComparison.Ordinal)
            || name.StartsWith("Front Wall F", System.StringComparison.Ordinal);
      case "Left":
        return name.StartsWith("LeftF", System.StringComparison.Ordinal);
      case "Right":
        return name.StartsWith("RightF", System.StringComparison.Ordinal);
      case "LeftD3":
        return name == "LeftD3";
      case "RightD3":
        return name == "RightD3";
      case "Active":
        return piece.Enabled;
      case "Arrows":
        return name == "Movement Arrows"
            || piece.Graphic == DungeonGraphicType.MovementArrows;
      case "Champion Slot 1":
        return name == "Champion Status Slot 1";
      case "Champion Slot 2":
        return name == "Champion Status Slot 2";
      case "Champion Slot 3":
        return name == "Champion Status Slot 3";
      case "Champion Slot 4":
        return name == "Champion Status Slot 4";
      case "Ceiling":
        return name == "Ceiling"
            || piece.Graphic == DungeonGraphicType.Ceiling;
      case "Floor":
        return name == "Floor"
            || piece.Graphic == DungeonGraphicType.Floor;
      default:
        return true;
    }
  }

  private GUIStyle GetSearchPiecesLabelStyle()
  {
    if (searchPiecesLabelStyle == null)
    {
      searchPiecesLabelStyle = new GUIStyle(EditorStyles.label)
      {
        fontStyle = FontStyle.Bold
      };
      Color brightGreen = new Color(0.2f, 1.0f, 0.2f);
      searchPiecesLabelStyle.normal.textColor = brightGreen;
      searchPiecesLabelStyle.hover.textColor = brightGreen;
      searchPiecesLabelStyle.focused.textColor = brightGreen;
      searchPiecesLabelStyle.active.textColor = brightGreen;
    }

    return searchPiecesLabelStyle;
  }

  private GUIStyle GetPieceFamilyHeaderStyle(Color color)
  {
    if (pieceFamilyHeaderStyle == null)
    {
      pieceFamilyHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
      {
        fontStyle = FontStyle.Bold
      };
    }

    pieceFamilyHeaderStyle.normal.textColor = color;
    pieceFamilyHeaderStyle.hover.textColor = color;
    pieceFamilyHeaderStyle.focused.textColor = color;
    pieceFamilyHeaderStyle.active.textColor = color;
    return pieceFamilyHeaderStyle;
  }

  private void ShowSearchPiecesFamilyMenu(Rect popupRect)
  {
    GenericMenu menu = new GenericMenu();
    for (int i = 0; i < PieceSearchFamilyOptions.Length; i++)
    {
      string label = PieceSearchFamilyOptions[i];
      if (string.IsNullOrEmpty(label))
        continue;

      int index = i;
      menu.AddItem(
          new GUIContent(label),
          false,
          () =>
          {
            pieceSearchFamilyIndex = index;
            showWallsActivFilter = false;
            pieceSearchText = string.Empty;
            editorScroll = Vector2.zero;
            GUI.FocusControl(null);
            Repaint();
          });
    }

    menu.DropDown(popupRect);
  }

  private void ClampSearchFamilyToEnabledPieces()
  {
    if (pieceSearchFamilyIndex <= 0)
      return;

    if (pieceSearchFamilyIndex >= PieceSearchFamilyOptions.Length)
    {
      pieceSearchFamilyIndex = 0;
      return;
    }

    string family = PieceSearchFamilyOptions[pieceSearchFamilyIndex];
    if (string.IsNullOrEmpty(family))
    {
      pieceSearchFamilyIndex = 0;
      return;
    }

    // Keep the selected family even when all of its pieces are disabled.
    // This lets ViewEdit show those disabled pieces so they can be enabled again.
  }

  private bool FamilyHasEnabledPiece(string family)
  {
    if (layout == null || layout.Pieces == null || string.IsNullOrEmpty(family))
      return false;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !piece.Enabled)
        continue;

      if (PieceMatchesSearchFamily(piece, family))
        return true;
    }

    return false;
  }

  /// <summary>
  /// ViewEdit card list only. Does not change layout.Pieces or draw order.
  /// Front, then Left, then Right, then all remaining pieces in original order.
  /// </summary>
  private int CompareViewEditPieceDisplayOrder(int indexA, int indexB)
  {
    ViewportPiece pieceA = layout.Pieces[indexA];
    ViewportPiece pieceB = layout.Pieces[indexB];
    int groupA = GetViewEditDisplayFamilyGroup(pieceA);
    int groupB = GetViewEditDisplayFamilyGroup(pieceB);
    if (groupA != groupB)
      return groupA.CompareTo(groupB);

    int distanceA = GetViewEditDisplayDistanceOrder(pieceA);
    int distanceB = GetViewEditDisplayDistanceOrder(pieceB);
    if (distanceA != distanceB)
      return distanceA.CompareTo(distanceB);

    return indexA.CompareTo(indexB);
  }

  private void DrawPieceCard(
      int index,
      ViewportPiece piece,
      bool isSelected,
      ref bool changed)
  {
    Color previousBg = GUI.backgroundColor;
    if (isSelected)
      GUI.backgroundColor = new Color(0.2f, 0.55f, 1f, 1f);

    EditorGUILayout.BeginVertical(IsWallEditorPiece(piece) ? GUIStyle.none : EditorStyles.helpBox);
    GUI.backgroundColor = previousBg;

    DungeonGraphicType graphicBeforePopup = piece.Graphic;
    if (previewGraphicOverrideByPiece.TryGetValue(
            piece, out DungeonGraphicType graphicOverride))
    {
      graphicBeforePopup = graphicOverride;
      piece.Graphic = graphicOverride;
    }

    bool compactFrontWallHeader =
        IsFrontWallF1Card(piece)
        || IsFrontWallF2Card(piece)
        || IsFrontWallF3Card(piece);
    bool isLeftD3Card =
        piece.Name == "LeftD3"
        || piece.Name == "Wall D3L2"
        || piece.Name == "WallD3L2";
    bool compactD3Header =
        piece.Name == "Wall D3R2"
        || piece.Name == "WallD3R2";
    bool compactSideWallHeader =
        IsWallF0LeftPiece(piece)
        || IsWallF0RightPiece(piece)
        || IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece)
        || isLeftD3Card
        || piece.Name == "LeftS3"
        || piece.Name == "RightS3"
        || piece.Name == "RightD3";
    bool hideNameForWall = IsWallEditorPiece(piece);
    // Walls use one row: name, Set, X, Y, Mirror, Apply.
    bool oneLine = hideNameForWall || compactFrontWallHeader
        || compactD3Header || compactSideWallHeader;

    if (!oneLine)
    {
      EditorGUILayout.BeginHorizontal();
      string displayName = GetViewEditDisplayName(piece);
      string headerText = isSelected ? $"▶ {displayName}" : displayName;
      if (TryGetPieceFamilyLabelColor(piece, out Color familyColor))
      {
        EditorGUILayout.LabelField(
            headerText,
            GetPieceFamilyHeaderStyle(familyColor));
      }
      else
      {
        EditorGUILayout.LabelField(headerText, EditorStyles.label);
      }
      EditorGUILayout.EndHorizontal();
    }

    EditorGUI.BeginChangeCheck();
    EditorGUILayout.BeginHorizontal();
    float savedNameLabelWidth = EditorGUIUtility.labelWidth;
    if (compactFrontWallHeader)
    {
      string displayName = GetViewEditDisplayName(piece);
      string headerText = isSelected ? $"▶ {displayName}" : displayName;
      if (TryGetPieceFamilyLabelColor(piece, out Color familyColor))
      {
        EditorGUILayout.LabelField(
            headerText,
            GetPieceFamilyHeaderStyle(familyColor),
            GUILayout.Width(110f));
      }
      else
      {
        EditorGUILayout.LabelField(
            headerText,
            EditorStyles.label,
            GUILayout.Width(110f));
      }

      EditorGUIUtility.labelWidth = 0f;
      // Front wall identity/source is fixed by the piece name.
      // No Graphic dropdown is needed in ViewEdit.

      // Front pieces use two compact rows:
      // row 1 = name + Enabled + Mirror
      // row 2 = Width (when applicable) + X + Y + Ref.
    }
    else if (compactD3Header)
    {
      string displayName = GetViewEditDisplayName(piece);
      string headerText = isSelected ? $"▶ {displayName}" : displayName;
      if (TryGetPieceFamilyLabelColor(piece, out Color familyColor))
      {
        EditorGUILayout.LabelField(
            headerText,
            GetPieceFamilyHeaderStyle(familyColor),
            GUILayout.Width(110f));
      }
      else
      {
        EditorGUILayout.LabelField(
            headerText,
            EditorStyles.label,
            GUILayout.Width(110f));
      }

      EditorGUIUtility.labelWidth = 0f;
      // D3 wall identity/source is fixed by the piece name.
      // Enabled / Mirror / Ref stay on row 2, then X / Y on row 3.
      EditorGUILayout.EndHorizontal();
      EditorGUILayout.BeginHorizontal();
    }
    else if (compactSideWallHeader)
    {
      string displayName = GetViewEditDisplayName(piece);
      string headerText = isSelected ? $"▶ {displayName}" : displayName;
      if (TryGetPieceFamilyLabelColor(piece, out Color familyColor))
      {
        EditorGUILayout.LabelField(
            headerText,
            GetPieceFamilyHeaderStyle(familyColor),
            GUILayout.Width(110f));
      }
      else
      {
        EditorGUILayout.LabelField(
            headerText,
            EditorStyles.label,
            GUILayout.Width(110f));
      }

      EditorGUIUtility.labelWidth = 0f;
      // Left/Right wall identity/source is fixed by the piece name.
      // Keep Enabled and Mirror on the same first row.
    }
    else if (!hideNameForWall)
    {
      float nameLabelWidth =
          EditorStyles.label.CalcSize(new GUIContent("Name")).x;
      EditorGUIUtility.labelWidth = nameLabelWidth;
      piece.Name = EditorGUILayout.TextField("Name", piece.Name);
      EditorGUILayout.EndHorizontal();
      EditorGUILayout.BeginHorizontal();
    }
    else
    {
      string headerText = GetViewEditDisplayName(piece);
      if (isSelected) headerText = $"▶ {headerText}";
      EditorGUILayout.LabelField(
          headerText,
          TryGetPieceFamilyLabelColor(piece, out Color rowColor)
              ? GetPieceFamilyHeaderStyle(rowColor) : EditorStyles.label,
          GUILayout.Width(110f));
    }
    EditorGUIUtility.labelWidth = savedNameLabelWidth;

    float previousLabelWidth = EditorGUIUtility.labelWidth;
    const float ToggleBoxWidth = 18f;
    const float ToggleGroupGap = 10f;

    const string EnabledLabel = "Set";
    float enabledLabelWidth =
        EditorStyles.label.CalcSize(new GUIContent(EnabledLabel)).x;
    EditorGUIUtility.labelWidth = enabledLabelWidth;

    bool wallViewEditPreview = IsWallRenderingPiece(piece);
    bool wallRenderingPreview = wallViewEditPreview;
    bool usePreviewEnabledOverride =
        wallViewEditPreview
        || (previewDisableAllWalls && wallRenderingPreview);

    bool enabledBefore = piece.Enabled;
    if (wallViewEditPreview
        && TryGetResolvedNormalWallState(
            piece, out ResolvedNormalWallState enabledPreviewState))
    {
      enabledBefore = enabledPreviewState.Enabled;
    }


    bool viewport17LiveFields =
        IsViewport17WallAuthorityActive() && IsNormalWallPiece(piece);

    // Disable Walls blanks every wall, but an explicit ViewEdit Enabled toggle
    // may turn an individual wall back on while the hard geometry block remains.
    if (previewDisableAllWalls
        && wallRenderingPreview
        && !IsDisableWallsKeeper(piece))
    {
      enabledBefore = false;
    }

    if (usePreviewEnabledOverride
        && TryGetPreviewEnabledOverrideForPieceOrFamily(
            piece, out bool manualPreviewEnabled))
    {
      // A manual ViewEdit Enabled toggle must remain visible even while V17
      // owns the automatic wall selection for this stationary pose.
      enabledBefore = manualPreviewEnabled;
    }

    bool enabledAfter = oneLine
        ? DrawCompactMouseOnlyToggle(EnabledLabel, enabledBefore, false)
        : DrawMouseOnlyToggle(
            EnabledLabel,
            enabledBefore,
            enabledBefore,
            GUILayout.Width(enabledLabelWidth + ToggleBoxWidth),
            GUILayout.ExpandWidth(false));
    bool nameOrEnabledChanged = EditorGUI.EndChangeCheck();

    if (usePreviewEnabledOverride
        && enabledAfter != enabledBefore)
    {
      // ViewEdit-only stationary-pose test, identical in lifetime to X/Y/Mirror.
      // Geometry remains authoritative after X/Y/Facing changes.
      previewEnabledOverrideByPiece[piece] = enabledAfter;
      KeepWallCardVisibleForCurrentPose(piece);

      // FrontF3 can legitimately have no automatic FINAL DRAW lane while the
      // resolved ViewEdit card still describes a useful visible gutter (for
      // example X=0, Width=7 at 6,1 West).  If the user manually enables the
      // card, seed the temporary X/Y/Width/Mirror overrides from exactly the
      // values currently shown in ViewEdit.  Otherwise the native D3 fallback
      // would invent a 70px center draw at X=77, making the Enabled checkbox
      // appear ineffective even though the card says X=0 / Width=7.
      if (enabledAfter
          && IsFrontWallF3Card(piece)
          && TryGetResolvedNormalWallState(
              piece, out ResolvedNormalWallState manualFrontF3State))
      {
        if (!previewPositionOverrideByPiece.ContainsKey(piece))
        {
          previewPositionOverrideByPiece[piece] = new Vector2Int(
              manualFrontF3State.X, manualFrontF3State.Y);
        }

        if (!previewFrontF3WidthOverrideByPiece.ContainsKey(piece))
        {
          int manualFrontF3Width = manualFrontF3State.FrontF3Width > 0
              ? manualFrontF3State.FrontF3Width
              : GetFrontF3FullSourceWidthForViewEdit();
          previewFrontF3WidthOverrideByPiece[piece] = manualFrontF3Width;
        }

        if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          previewMirrorOverrideByPiece[piece] = manualFrontF3State.Mirror;
      }

      previewEnabledChangedThisFrame = true;
      RefreshTemporaryNormalWallPreview();
    }
    else if (!usePreviewEnabledOverride)
    {
      piece.Enabled = enabledAfter;
    }

    // Wall Mirror is a temporary ViewEdit override only. Geometry remains
    // authoritative and the override is discarded as soon as the preview pose
    // changes.
    bool normalWallMirrorPreview = wallViewEditPreview;
    bool mirrorBefore = piece.MirrorHorizontally;


    if (normalWallMirrorPreview
        && TryGetResolvedNormalWallState(
            piece, out ResolvedNormalWallState mirrorPreviewState))
    {
      mirrorBefore = mirrorPreviewState.Mirror;
    }

    // Every wall image remains manually mirrorable in ViewEdit even while
    // V17 supplies its automatic live state. Keep the stationary-pose preview
    // override visible so the checkbox never snaps back on repaint.
    if (normalWallMirrorPreview
        && previewMirrorOverrideByPiece.TryGetValue(piece, out bool previewMirror))
    {
      // Mirror is a per-image ViewEdit test. V17 still supplies the default,
      // but once the user clicks the checkbox the manual value must stay put.
      mirrorBefore = previewMirror;
    }

    if (!oneLine) GUILayout.Space(ToggleGroupGap);
    const string MirrorLabel = "Mirror";
    float mirrorLabelWidth =
        EditorStyles.label.CalcSize(new GUIContent(MirrorLabel)).x;
    EditorGUIUtility.labelWidth = mirrorLabelWidth;
    bool hasAppliedWallValues = appliedWallCardValues.TryGetValue(piece, out var appliedWallValues);
    Color previousMirrorColor = GUI.contentColor;
    if (normalWallMirrorPreview && hasAppliedWallValues && mirrorBefore != appliedWallValues.mirror)
      GUI.contentColor = Color.red;
    bool mirrorAfter = oneLine
        ? mirrorBefore // one-line rows draw Mirror after Y
        : DrawMouseOnlyToggle(
            MirrorLabel,
            mirrorBefore,
            true,
            GUILayout.Width(mirrorLabelWidth + ToggleBoxWidth),
            GUILayout.ExpandWidth(false));
    GUI.contentColor = previousMirrorColor;
    NoteContentRight();
    EditorGUIUtility.labelWidth = previousLabelWidth;
    GUILayout.Space(ToggleGroupGap);

    bool hasPieceCardReference = TryGetPieceCardReferenceXY(
        piece, mirrorAfter, out int canonicalRefX, out int canonicalRefY);

    if (compactD3Header && !oneLine)
    {
      string refLabel = hasPieceCardReference
          ? $"Ref X {canonicalRefX} / Y {canonicalRefY}"
          : "Ref X - / Y -";
      EditorGUILayout.LabelField(
          refLabel,
          GUILayout.ExpandWidth(false));
      NoteContentRight();
    }

    if (!oneLine) EditorGUILayout.EndHorizontal();

    EditorGUI.BeginChangeCheck();
    if (!oneLine)
    {
      EditorGUILayout.BeginHorizontal();

      piece.Graphic = (DungeonGraphicType)EditorGUILayout.EnumPopup(
          "Graphic",
          piece.Graphic);

      string refLabel = hasPieceCardReference
          ? $"Ref X {canonicalRefX} / Y {canonicalRefY}"
          : "Ref X - / Y -";
      EditorGUILayout.LabelField(
          refLabel,
          GUILayout.ExpandWidth(false));
      EditorGUILayout.EndHorizontal();
    }
    if (EditorGUI.EndChangeCheck() || nameOrEnabledChanged)
    {
      SelectPiece(index);
      changed = true;
    }

    if (piece.Graphic != graphicBeforePopup)
    {
      previewGraphicOverrideByPiece[piece] = piece.Graphic;
      previewGraphicChangedThisFrame = true;
      RefreshTemporaryNormalWallPreview();
    }


    if (StraightF1WallLogic.IsFloorOrCeilingGraphic(piece.Graphic))
    {
      EditorGUILayout.HelpBox(
          "Ceiling/Floor Mirror is the per-pose Mirror Horizontally flag "
              + "(Edit Mode and Play/Build).",
          MessageType.None);
    }

    if (!oneLine && mirrorAfter != mirrorBefore)
    {
      if (normalWallMirrorPreview)
      {
        previewMirrorOverrideByPiece[piece] = mirrorAfter;
        previewMirrorChangedThisFrame = true;
        RefreshTemporaryNormalWallPreview();
      }
      else
      {
        piece.MirrorHorizontally = mirrorAfter;
        changed = true;
        ApplyMirrorHorizontallyChangeForCurrentPose();
      }
    }

    bool hasFrontF1Width = IsFrontWallF1Card(piece);
    int frontF1WidthBefore = 0;
    if (hasFrontF1Width)
    {
      frontF1WidthBefore =
          StraightF1WallLogic.NormalizeFrontWallF1Width(
              piece.FrontWallF1Width);

      if (TryGetResolvedNormalWallState(
              piece, out ResolvedNormalWallState resolvedF1WidthState)
          && resolvedF1WidthState.FrontF1Width > 0)
      {
        frontF1WidthBefore =
            StraightF1WallLogic.NormalizeFrontWallF1Width(
                resolvedF1WidthState.FrontF1Width);
      }

      if (previewFrontF1WidthOverrideByPiece.TryGetValue(
              piece, out int previewF1Width)
          && !viewport17LiveFields)
      {
        frontF1WidthBefore =
            StraightF1WallLogic.NormalizeFrontWallF1Width(previewF1Width);
      }
    }

    // FrontF3 gets its own Width row so the control cannot be pushed off
    // the compact X/Y row in a narrow ViewEdit window. This is a temporary
    // live preview crop only; V17 geometry and the authored layout stay intact.
    if (IsFrontWallF3Card(piece))
    {
      int fullFrontF3Width = GetFrontF3FullSourceWidthForViewEdit();
      int frontF3Width = fullFrontF3Width;

      // Verified 10,5-West-class automatic recipe is geometry-owned. Keep
      // ViewEdit in lockstep with the full authored 141px FrontF3 width.
      bool autoD3RightOpenSlitFront = IsViewport17D3RightOpenSlitFront();
      if (autoD3RightOpenSlitFront)
      {
        frontF3Width = Mathf.Clamp(
            NativeD3RightOpenSlitFrontWidth,
            1,
            Mathf.Max(1, fullFrontF3Width));
        previewFrontF3WidthOverrideByPiece[piece] = frontF3Width;
      }
      else if (previewFrontF3WidthOverrideByPiece.TryGetValue(
                   piece, out int previewFrontF3Width))
      {
        frontF3Width = Mathf.Clamp(
            previewFrontF3Width, 1, Mathf.Max(1, fullFrontF3Width));
      }
      else if (TryGetResolvedNormalWallState(
                   piece, out ResolvedNormalWallState resolvedFrontF3Width)
               && resolvedFrontF3Width.FrontF3Width > 0)
      {
        frontF3Width = Mathf.Clamp(
            resolvedFrontF3Width.FrontF3Width, 1, Mathf.Max(1, fullFrontF3Width));
      }

      EditorGUILayout.BeginHorizontal();
      int frontF3WidthBefore = frontF3Width;
      bool frontF3WidthChanged = DrawIntStepperInline(
          "Width",
          ref frontF3Width,
          snap,
          false,
          true);
      if (!oneLine)
        EditorGUILayout.LabelField(
            $"Full {fullFrontF3Width}",
            GUILayout.Width(60f));
      EditorGUILayout.EndHorizontal();

      frontF3Width = Mathf.Clamp(
          frontF3Width, 1, Mathf.Max(1, fullFrontF3Width));

      if (frontF3WidthChanged && frontF3Width != frontF3WidthBefore)
      {
        previewFrontF3WidthOverrideByPiece[piece] = frontF3Width;
        previewFrontF3WidthChangedThisFrame = true;
        RefreshTemporaryNormalWallPreview();
      }
    }

    if (!oneLine) EditorGUILayout.BeginHorizontal();

    if (hasFrontF1Width)
    {
      EditorGUILayout.LabelField("Width", GUILayout.Width(38f));
      int widthSelected = EditorGUILayout.IntPopup(
          frontF1WidthBefore,
          new[] { "160", "192", "224" },
          new[]
          {
            StraightF1WallLogic.CompositeWidth160,
            StraightF1WallLogic.CompositeWidth191,
            StraightF1WallLogic.CompositeWidth
          },
          GUILayout.Width(52f));

      widthSelected =
          StraightF1WallLogic.NormalizeFrontWallF1Width(widthSelected);

      if (widthSelected != frontF1WidthBefore)
      {
        previewFrontF1WidthOverrideByPiece[piece] = widthSelected;
        previewFrontF1WidthChangedThisFrame = true;
        RefreshTemporaryNormalWallPreview();
      }

      GUILayout.Space(4f);
    }

    float savedXyLabelWidth = EditorGUIUtility.labelWidth;
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("X")).x;

    bool normalWallPositionPreview = wallViewEditPreview;
    bool temporaryPositionPreview = normalWallPositionPreview;

    int editX = piece.X;
    int editUnityY = piece.Y;
    if (temporaryPositionPreview
        && TryGetResolvedNormalWallState(piece, out ResolvedNormalWallState xyState))
    {
      editX = xyState.X;
      editUnityY = xyState.Y;
    }


    // Every wall image remains manually movable in ViewEdit even while V17
    // supplies its geometry. The manual position is a stationary-pose preview
    // override and is cleared on pose change, just like Enabled/Mirror.
    if (temporaryPositionPreview
        && previewPositionOverrideByPiece.TryGetValue(piece, out Vector2Int previewPosition))
    {
      editX = previewPosition.x;
      editUnityY = previewPosition.y;
    }

    int xBefore = editX;
    bool hasCanonicalRef = TryGetPieceCardReferenceXY(
        piece, mirrorAfter, out canonicalRefX, out canonicalRefY);
    int pieceHeightForY = GetPieceHeightForEditorY(piece);
    int displayYForRef = UnityYToDisplayY(editUnityY, pieceHeightForY);
    if (temporaryPositionPreview && !hasAppliedWallValues)
    {
      appliedWallValues = (editX, displayYForRef, mirrorBefore);
      appliedWallCardValues[piece] = appliedWallValues;
    }
    bool xChanged = DrawIntStepperInline(
        "X",
        ref editX,
        snap,
        temporaryPositionPreview ? editX != appliedWallValues.x
            : hasCanonicalRef && editX != canonicalRefX,
        true,
        oneLine ? 19f : 36f,
        oneLine ? 34f : ViewEditCoordinateInputWidth);
    if (xChanged && editX != xBefore)
    {
      SelectPiece(index);
      if (temporaryPositionPreview)
      {
        if (hasCanonicalRef
            && !previewPositionReferenceByPiece.ContainsKey(piece))
        {
          previewPositionReferenceByPiece[piece] =
              new Vector2Int(canonicalRefX, canonicalRefY);
        }

        previewPositionOverrideByPiece[piece] = new Vector2Int(editX, editUnityY);

        previewPositionChangedThisFrame = true;
        RefreshTemporaryNormalWallPreview();
      }
      else
      {
        piece.X = editX;
        changed = true;
      }
    }

    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("Y")).x;
    int yBefore = editUnityY;
    bool yChanged = DrawTopDownYStepperInline(
        ref editUnityY,
        pieceHeightForY,
        snap,
        temporaryPositionPreview ? displayYForRef != appliedWallValues.y
            : hasCanonicalRef && displayYForRef != canonicalRefY,
        true,
        oneLine ? 19f : 36f,
        oneLine ? 34f : ViewEditCoordinateInputWidth);
    if (yChanged && editUnityY != yBefore)
    {
      SelectPiece(index);
      if (temporaryPositionPreview)
      {
        if (hasCanonicalRef
            && !previewPositionReferenceByPiece.ContainsKey(piece))
        {
          previewPositionReferenceByPiece[piece] =
              new Vector2Int(canonicalRefX, canonicalRefY);
        }

        previewPositionOverrideByPiece[piece] = new Vector2Int(editX, editUnityY);
        previewPositionChangedThisFrame = true;
        RefreshTemporaryNormalWallPreview();
      }
      else
      {
        piece.Y = editUnityY;
        changed = true;
      }
    }
    EditorGUIUtility.labelWidth = savedXyLabelWidth;

    if (oneLine)
    {
      Color rowMirrorColor = GUI.contentColor;
      if (normalWallMirrorPreview && hasAppliedWallValues && mirrorBefore != appliedWallValues.mirror)
        GUI.contentColor = Color.red;
      mirrorAfter = DrawCompactMouseOnlyToggle(MirrorLabel, mirrorBefore, true);
      GUI.contentColor = rowMirrorColor;

      if (mirrorAfter != mirrorBefore)
      {
        if (normalWallMirrorPreview)
        {
          previewMirrorOverrideByPiece[piece] = mirrorAfter;
          previewMirrorChangedThisFrame = true;
          RefreshTemporaryNormalWallPreview();
        }
        else
        {
          piece.MirrorHorizontally = mirrorAfter;
          changed = true;
          ApplyMirrorHorizontallyChangeForCurrentPose();
        }
      }
    }

    if (temporaryPositionPreview)
    {
      var draft = (x: editX, y: UnityYToDisplayY(editUnityY, pieceHeightForY), mirror: mirrorAfter);
      if (DrawWallCalibrationApply(!draft.Equals(appliedWallValues)))
      {
        if (piece.Name != "LeftS3")
        {
          appliedWallCardValues[piece] = draft;
          appliedWallsByPose[(CurrentCalibrationPose, piece)] = (draft.x, draft.y, draft.mirror, editUnityY);
        }
        else if (SaveAcceptedOrnamentReference(
            GetLeftS3MirrorCalibrationKey(), draft.x, draft.y, draft.mirror))
        {
          appliedWallCardValues[piece] = draft;
          previewPositionOverrideByPiece.Remove(piece);
          previewPositionReferenceByPiece.Remove(piece);
          previewMirrorOverrideByPiece.Remove(piece);
          previewPositionChangedThisFrame = true;
          previewMirrorChangedThisFrame = true;
          RefreshTemporaryNormalWallPreview();
        }
        Repaint();
      }
    }

    // W is a read-only diagnostic from the actual V17 blit record.
    // It does not change the image, clipping, layout, or saved calibration.
    if (!oneLine && IsViewport17WallAuthorityActive() && IsNormalWallPiece(piece))
    {
      string drawnFamily = piece.Name;
      bool widthAvailable = TryGetV17ActuallyDrawnWidth(
          drawnFamily, out int drawnWidth);
      GUILayout.Space(7f);
      EditorGUILayout.LabelField(
          widthAvailable ? "W " + drawnWidth : "W -",
          GUILayout.Width(48f), GUILayout.ExpandWidth(false));
    }
    if (!oneLine && (compactSideWallHeader || compactFrontWallHeader))
    {
      string refLabel = hasCanonicalRef
          ? $"Ref X {canonicalRefX} / Y {canonicalRefY}"
          : "Ref X - / Y -";
      GUILayout.Space(10f);
      EditorGUILayout.LabelField(
          refLabel,
          GUILayout.Width(125f),
          GUILayout.ExpandWidth(false));
      NoteContentRight();
    }

    if (oneLine)
    {
      NoteContentRight();
      GUILayout.FlexibleSpace();
    }
    EditorGUILayout.EndHorizontal();

    EditorGUILayout.EndVertical();
  }


  private ViewportPiece FindLayoutPieceByName(string name)
  {
    if (layout == null || layout.Pieces == null || string.IsNullOrEmpty(name))
      return null;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece != null && piece.Name == name)
        return piece;
    }

    return null;
  }

  private static bool TryGetPieceFamilyLabelColor(
      ViewportPiece piece,
      out Color color)
  {
    color = default;
    if (piece == null || string.IsNullOrEmpty(piece.Name))
      return false;

    switch (piece.Name)
    {
      case "Left0":
      case "LeftF0":
      case "Wall F0Left":
        color = new Color32(0x9D, 0xCA, 0xFF, 0xFF);
        return true;
      case "Left1":
      case "LeftF1":
      case "Wall F1Left":
        color = new Color32(0x7F, 0xD3, 0xFF, 0xFF);
        return true;
      case "Left2":
      case "LeftF2":
      case "Wall F2Left":
        color = new Color32(0x2F, 0xA8, 0xFF, 0xFF);
        return true;
      case "Left3":
      case "LeftF3":
      case "Wall F3Left":
        color = new Color32(0x17, 0x6A, 0xA5, 0xFF);
        return true;
      case "Front1":
      case "FrontF1":
      case "Front Wall F1":
        color = new Color32(0x79, 0xD9, 0x96, 0xFF);
        return true;
      case "Front2":
      case "FrontF2":
      case "Front Wall F2":
        color = new Color32(0x4F, 0xB8, 0x74, 0xFF);
        return true;
      case "Front3":
      case "FrontF3":
      case "Front Wall F3":
        color = new Color32(0x33, 0x89, 0x5A, 0xFF);
        return true;
      case "Right0":
      case "RightF0":
      case "Wall F0Right":
        color = new Color32(0xFF, 0xD1, 0xA1, 0xFF);
        return true;
      case "Right1":
      case "RightF1":
      case "Wall F1Right":
        color = new Color32(0xFF, 0xB8, 0x70, 0xFF);
        return true;
      case "Right2":
      case "RightF2":
      case "Wall F2Right":
        color = new Color32(0xE8, 0x95, 0x45, 0xFF);
        return true;
      case "Right3":
      case "RightF3":
      case "Wall F3Right":
        color = new Color32(0xB9, 0x6A, 0x22, 0xFF);
        return true;
      case "LeftD3":
      case "Wall D3L2":
      case "RightD3":
      case "Wall D3R2":
        color = new Color32(0x9B, 0x6F, 0xD1, 0xFF);
        return true;
      case "LeftS3":
      case "RightS3":
        color = new Color32(0x00, 0xFF, 0xFF, 0xFF);
        return true;
      default:
        return false;
    }
  }

  private void SelectPiece(int index)
  {
    if (layout == null || layout.Pieces.Count == 0)
    {
      selectedPieceIndex = 0;
      selectionChangedThisFrame = true;
      SaveSessionPrefs();
      GUI.FocusControl(null);
      return;
    }

    int clamped = Mathf.Clamp(index, 0, layout.Pieces.Count - 1);
    if (clamped != selectedPieceIndex)
      selectionChangedThisFrame = true;

    selectedPieceIndex = clamped;
    SaveSessionPrefs();
    GUI.FocusControl(null);
  }

  private void TryRefocusPreviewWindow()
  {
    // Refocus synchronously. Do not enqueue delayCall focus requests: repeated
    // navigation used to accumulate callbacks and make ViewEdit/GameView trade
    // focus after End/PageDown.
    EditorApplication.delayCall -= RestoreViewEditKeyboardFocus;
    GUI.FocusControl(null);
    GUIUtility.keyboardControl = 0;
    Focus();
  }

  private static EventInfo GetGuiViewBeforeEventProcessedEvent()
  {
    System.Type guiViewType = typeof(EditorWindow).Assembly.GetType(
        "UnityEditor.GUIView");
    if (guiViewType == null)
      return null;

    return guiViewType.GetEvent(
        "beforeEventProcessed",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  }

  private static AudioClip ResolvePreviewClip(AudioClip clip, ref float volume)
  {
    if (clip == null) return null;
    DungeonAudioSettings settings = AssetDatabase.LoadAssetAtPath<DungeonAudioSettings>(
        "Assets/Audio/AudioSettings/AudioSettings.asset");
    return settings != null ? settings.ResolveClip(clip, ref volume) : clip;
  }

  private static AudioClip GetVolumeAdjustedPreviewClip(
      AudioClip source,
      float volume,
      ref AudioClip cachedPreviewClip,
      ref float cachedPreviewVolume,
      bool preventStreamRewind = false, bool resolveLibraryOverride = true)
  {
    if (resolveLibraryOverride) source = ResolvePreviewClip(source, ref volume);
    if (source == null)
      return null;

    volume = Mathf.Clamp01(volume);
    if (volume <= 0f)
      return null;
    if (volume == 1f)
      return source;

    // All callers share one generated asset. A per-caller cache may still
    // reference that asset after another caller has overwritten its contents.
    if (volumePreviewCache.source == source && volumePreviewCache.sourceName == source.name
        && volumePreviewCache.samples == source.samples && volumePreviewCache.channels == source.channels
        && volumePreviewCache.frequency == source.frequency && volumePreviewCache.volume == volume
        && volumePreviewCache.imported != null && File.Exists(VolumePreviewAssetPath))
    {
      cachedPreviewClip = volumePreviewCache.imported;
      cachedPreviewVolume = volumePreviewCache.volume;
      return cachedPreviewClip;
    }

    cachedPreviewClip = null;
    cachedPreviewVolume = -1f;
    volumePreviewCache = default;

    // Imported effects can defer loading until playback. Volume scaling
    // needs their PCM earlier, even on the first preview.
    if (source.loadState != AudioDataLoadState.Loaded)
      source.LoadAudioData();

    float[] samples = new float[source.samples * source.channels];
    if (!source.GetData(samples, 0))
    {
      Debug.LogError("AUDIO PREVIEW: Cannot read samples from '" + source.name
          + "'. Check its Audio Import Settings (Decompress On Load required). No silent fallback.");
      return null;
    }

    for (int i = 0; i < samples.Length; i++)
      samples[i] *= volume;

    AudioClip imported;
    try
    {
      WriteVolumePreviewWave(samples, source.channels, source.frequency);
      imported = ImportVolumePreviewClip();
    }
    catch (System.Exception exception)
    {
      Debug.LogError("AUDIO PREVIEW: Could not write scaled PCM samples for '"
          + source.name + "'. No silent fallback. " + exception.Message);
      return null;
    }

    if (imported == null || imported.samples != source.samples
        || imported.channels != source.channels || imported.frequency != source.frequency)
    {
      Debug.LogError("AUDIO PREVIEW: Cannot verify generated clip for '" + source.name + "'.");
      return null;
    }
    if (imported.loadState != AudioDataLoadState.Loaded)
      imported.LoadAudioData();
    float[] check = new float[Mathf.Min(samples.Length, 8192)];
    if (!imported.GetData(check, 0))
    {
      Debug.LogError("AUDIO PREVIEW: Cannot verify generated clip for '" + source.name + "'.");
      return null;
    }
    if (!System.Array.Exists(check, sample => Mathf.Abs(sample) > 0.000001f))
    {
      Debug.LogError("AUDIO PREVIEW: Generated clip contains no audio in its first samples for '"
          + source.name + "'.");
      return null;
    }

    volumePreviewCache = (source, source.name, source.samples, source.channels, source.frequency, volume, imported);
    cachedPreviewClip = imported;
    cachedPreviewVolume = volume;
    return cachedPreviewClip;
  }

  // Creatures behind the party (owner 2027-01-02). Lower is duller; set by ear.
  private const float MonsterBehindCutoffHz = 600f;

  private static AudioClip ImportVolumePreviewClip()
  {
    AssetDatabase.ImportAsset(VolumePreviewAssetPath,
        ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
    if (AssetImporter.GetAtPath(VolumePreviewAssetPath) is not AudioImporter importer)
      throw new System.InvalidOperationException("The generated WAV has no AudioImporter.");

    AudioImporterSampleSettings settings = importer.defaultSampleSettings;
    if (settings.loadType != AudioClipLoadType.DecompressOnLoad
        || settings.compressionFormat != AudioCompressionFormat.PCM
        || settings.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate
        || !settings.preloadAudioData || importer.forceToMono || importer.loadInBackground)
    {
      settings.loadType = AudioClipLoadType.DecompressOnLoad;
      settings.compressionFormat = AudioCompressionFormat.PCM;
      settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
      settings.preloadAudioData = true;
      importer.defaultSampleSettings = settings;
      importer.forceToMono = false;
      importer.loadInBackground = false;
      importer.SaveAndReimport();
    }
    return AssetDatabase.LoadAssetAtPath<AudioClip>(VolumePreviewAssetPath);
  }

  // A left/right version of a sound. The preview player plays imported clips,
  // so it goes through the same generated file as the volume preview.
  private static AudioClip GetStereoPreviewClip(AudioClip source, Vector2 gains,
      bool muffle)
  {
    if (source.loadState != AudioDataLoadState.Loaded) source.LoadAudioData();
    float[] samples = new float[source.samples * source.channels];
    if (!source.GetData(samples, 0)) return null;
    var stereo = new float[source.samples * 2];
    // Muffled: two low-pass stages take away the high tones.
    float pass = 1f - Mathf.Exp(-2f * Mathf.PI * MonsterBehindCutoffHz / source.frequency);
    float low1 = 0f, low2 = 0f;
    for (int i = 0; i < source.samples; i++)
    {
      float sample = samples[i * source.channels];
      if (muffle)
      {
        low1 += pass * (sample - low1);
        low2 += pass * (low1 - low2);
        sample = low2;
      }
      stereo[2 * i] = sample * gains.x;
      stereo[2 * i + 1] = sample * gains.y;
    }
    volumePreviewCache = default; // the shared file is overwritten
    try
    {
      WriteVolumePreviewWave(stereo, 2, source.frequency);
      return ImportVolumePreviewClip();
    }
    catch (System.Exception exception)
    {
      Debug.LogError("AUDIO PREVIEW: Could not write the stereo sound for '"
          + source.name + "'. " + exception.Message);
      return null;
    }
  }

  private static void WriteVolumePreviewWave(float[] samples, int channels, int frequency)
  {
    int dataBytes = checked(samples.Length * sizeof(short));
    using var wave = new BinaryWriter(File.Create(VolumePreviewAssetPath));
    wave.Write(0x46464952); // RIFF
    wave.Write(36 + dataBytes);
    wave.Write(0x45564157); // WAVE
    wave.Write(0x20746D66); // fmt
    wave.Write(16);
    wave.Write((short)1); // PCM
    wave.Write((short)channels);
    wave.Write(frequency);
    wave.Write(frequency * channels * sizeof(short));
    wave.Write((short)(channels * sizeof(short)));
    wave.Write((short)16);
    wave.Write(0x61746164); // data
    wave.Write(dataBytes);
    foreach (float sample in samples)
      wave.Write((short)Mathf.Clamp(Mathf.RoundToInt(sample * 32768f), short.MinValue, short.MaxValue));
  }

  internal static void PlayEditorPreviewClip(AudioClip clip, float volume = 1f)
  {
    clip = ResolvePreviewClip(clip, ref volume);
    AudioClip adjusted = GetVolumeAdjustedPreviewClip(clip, volume,
        ref cachedLibraryPreviewClip, ref cachedLibraryPreviewVolume, resolveLibraryOverride: false);
    PlayResolvedEditorPreviewClip(adjusted);
  }

  // Owner 2026-12-15: explosion sounds stack. The editor preview player plays a
  // single clip at a time, so a new explosion is mixed with the part of the
  // previous mix that is still to play, and the sum is played from its start.
  private static float[] explosionMixSamples;
  private static int explosionMixChannels, explosionMixFrequency;
  private static double explosionMixStartTime;
  private static AudioClip explosionMixClip;

  // A failure in the mixing must never disturb the explosion itself: it is
  // reported in the console and the sound plays the old single-clip way.
  internal static void PlayStackedEditorPreviewClip(AudioClip clip, float volume = 1f)
  {
    try
    {
      PlayStackedEditorPreviewClipCore(clip, volume);
    }
    catch (System.Exception exception)
    {
      Debug.LogError("EXPLOSION SOUND STACK failed, playing without stacking: " + exception);
      explosionMixSamples = null;
      PlayEditorPreviewClip(clip, volume);
    }
  }

  private static void PlayStackedEditorPreviewClipCore(AudioClip clip, float volume)
  {
    AudioClip originalClip = clip;
    float originalVolume = volume;
    clip = ResolvePreviewClip(clip, ref volume);
    if (clip == null) return;
    if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
    float[] added = new float[clip.samples * clip.channels];
    if (!clip.GetData(added, 0))
    {
      Debug.LogWarning("EXPLOSION SOUND: cannot read '" + clip.name
          + "' (needs Decompress On Load); played without stacking.");
      PlayEditorPreviewClip(originalClip, originalVolume);
      return;
    }
    for (int i = 0; i < added.Length; i++) added[i] *= volume;

    double now = EditorApplication.timeSinceStartup;
    int channels = clip.channels, frequency = clip.frequency;
    float[] mix = added;
    if (explosionMixSamples != null)
    {
      int offsetFrames = (int)((now - explosionMixStartTime) * explosionMixFrequency);
      int restFrames = explosionMixSamples.Length / explosionMixChannels - offsetFrames;
      if (restFrames > 0)
      {
        float[] rest = new float[restFrames * explosionMixChannels];
        System.Array.Copy(explosionMixSamples, offsetFrames * explosionMixChannels,
            rest, 0, rest.Length);
        rest = ConvertAudioFormat(rest, explosionMixChannels, explosionMixFrequency,
            channels, frequency);
        float[] sum = new float[Mathf.Max(rest.Length, added.Length)];
        for (int i = 0; i < sum.Length; i++)
          sum[i] = Mathf.Clamp((i < rest.Length ? rest[i] : 0f)
              + (i < added.Length ? added[i] : 0f), -1f, 1f);
        mix = sum;
      }
    }
    explosionMixSamples = mix;
    explosionMixChannels = channels;
    explosionMixFrequency = frequency;
    explosionMixStartTime = now;

    AudioClip mixClip = AudioClip.Create("ExplosionMix", mix.Length / channels,
        channels, frequency, false);
    mixClip.hideFlags = HideFlags.HideAndDontSave;
    mixClip.SetData(mix, 0);
    PlayResolvedEditorPreviewClip(mixClip);
    if (explosionMixClip != null) Object.DestroyImmediate(explosionMixClip);
    explosionMixClip = mixClip;
  }

  // Linear resampling and channel mapping (mono <-> stereo and the like).
  private static float[] ConvertAudioFormat(float[] samples, int fromChannels,
      int fromFrequency, int toChannels, int toFrequency)
  {
    if (fromChannels == toChannels && fromFrequency == toFrequency) return samples;
    int fromFrames = samples.Length / fromChannels;
    int toFrames = (int)((long)fromFrames * toFrequency / fromFrequency);
    float[] result = new float[toFrames * toChannels];
    for (int frame = 0; frame < toFrames; frame++)
    {
      double position = (double)frame * fromFrequency / toFrequency;
      int a = Mathf.Min((int)position, fromFrames - 1);
      int b = Mathf.Min(a + 1, fromFrames - 1);
      float t = (float)(position - a);
      for (int channel = 0; channel < toChannels; channel++)
      {
        float value;
        if (toChannels >= fromChannels)
        {
          int c = Mathf.Min(channel, fromChannels - 1);
          value = Mathf.Lerp(samples[a * fromChannels + c], samples[b * fromChannels + c], t);
        }
        else
        {
          float total = 0f;
          for (int c = 0; c < fromChannels; c++)
            total += Mathf.Lerp(samples[a * fromChannels + c], samples[b * fromChannels + c], t);
          value = total / fromChannels;
        }
        result[frame * toChannels + channel] = value;
      }
    }
    return result;
  }

  private static void PlayResolvedEditorPreviewClip(AudioClip clip)
  {
    if (clip == null)
      return;
    CaptureAviSound(clip);

    System.Type audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
    if (audioUtil == null)
      return;

    MethodInfo playMethod = audioUtil.GetMethod(
        "PlayPreviewClip",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
        null,
        new[] { typeof(AudioClip), typeof(int), typeof(bool) },
        null);

    if (playMethod != null)
    {
      playMethod.Invoke(null, new object[] { clip, 0, false });
      return;
    }

    playMethod = audioUtil.GetMethod(
        "PlayClip",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
        null,
        new[] { typeof(AudioClip), typeof(int), typeof(bool) },
        null);
    if (playMethod != null)
      playMethod.Invoke(null, new object[] { clip, 0, false });
  }

  private void DrawPreviewPosePixelText(Color32[] pixels)
  {
    if (pixels == null)
      return;

    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();
    string text = "LEVEL " + previewDungeonLevel + " - " + previewX + "," + previewY + " - " + previewFacing;

    DrawPreviewStatusLine(pixels, glyphs, text, 174, DungeonViewportLightPalettes[0][2]);
    DrawPreviewHeldItemName(pixels);
  }

  // DOS: the name of the object in hand stays above the spell panel for as long
  // as it is held (measured from the original: x 233, y 33, cyan).
  private void DrawPreviewHeldItemName(Color32[] pixels)
  {
    string id = null;
    if (previewHeldTorchCursor != null) id = previewHeldTorchId;
    else if (!string.IsNullOrEmpty(previewHeldFloorItemId)) id = previewHeldFloorItemId;
    else if (previewHeldChampionCursor != null && !string.IsNullOrEmpty(previewHeldChampionName))
      previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(
          previewHeldChampionName, previewHeldChampionItemIndex), out id);

    // Location guards against a stale pointer sprite after a script reload.
    if (!string.IsNullOrEmpty(id) && previewItemInstances.TryGetValue(id, out var held)
        && held.Location == "Cursor")
      PaintDosCasterName(pixels,
          NormalizeChampionAssetKey(held.ItemType).StartsWith("ILLUMULET",
              System.StringComparison.Ordinal) ? "Illumulet" : held.ItemType, 233, 33,
          DungeonViewportLightPalettes[0][4], maxLength: 14);
  }

  private void DrawPreviewStatusLine(Color32[] pixels, Dictionary<char, Color32[]> glyphs,
      string text, int screenTop, Color32 ink, int screenX = 4)
  {
    Color32 generatedInk = new Color32(182, 182, 182, 255);

    int cursor = screenX;
    for (int i = 0; i < text.Length; i++)
    {
      char character = char.ToUpperInvariant(text[i]);
      if (character != ' ' && !glyphs.ContainsKey(character)
          && ChampionSheetUnknownGlyphErrors.Add(character))
        Debug.LogError("[ViewportLayoutEditor] ERROR: Unsupported Champion Sheet font character '"
            + character + "' (U+" + ((int)character).ToString("X4") + ") in preview status text: " + text);
      if (character != ' ' && glyphs.TryGetValue(character, out Color32[] glyph))
      {
        for (int row = 0; row < ChampionSheetGlyphHeight; row++)
        {
          for (int column = 0; column < ChampionSheetGlyphWidth; column++)
          {
            Color32 source = glyph[row * ChampionSheetGlyphWidth + column];
            if (source.r == generatedInk.r
                && source.g == generatedInk.g
                && source.b == generatedInk.b)
            {
              SetChampionSheetPixel(
                  pixels,
                  cursor + column,
                  screenTop + row,
                  ink);
            }
          }
        }
      }

      cursor += ChampionSheetGlyphAdvance;
    }
  }

  private static ViewportLayoutEditor FindOpenViewEditWindow()
  {
    ViewportLayoutEditor[] windows =
        Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    if (windows == null)
      return null;

    for (int i = 0; i < windows.Length; i++)
    {
      ViewportLayoutEditor window = windows[i];
      if (window != null)
        return window;
    }

    return null;
  }

  private void ClampSelectedPieceIndex()
  {
    if (layout == null || layout.Pieces.Count == 0)
    {
      selectedPieceIndex = 0;
      return;
    }

    selectedPieceIndex = Mathf.Clamp(
        selectedPieceIndex,
        0,
        layout.Pieces.Count - 1);
  }

  private void DestroyEditModePreviewTextureOnly()
  {
    renderedDosWallOrnaments.Clear();
    if (editModePreviewTexture == null)
      return;

    Object.DestroyImmediate(editModePreviewTexture);
    editModePreviewTexture = null;
  }

  private static ViewportLayout LoadViewportLayoutByGuid(string guid)
  {
    if (string.IsNullOrEmpty(guid))
      return null;

    string path = AssetDatabase.GUIDToAssetPath(guid);
    if (string.IsNullOrEmpty(path))
      return null;

    ViewportLayout loaded =
        AssetDatabase.LoadAssetAtPath<ViewportLayout>(path);
    if (loaded != null)
      return loaded;

    Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
    for (int i = 0; i < assets.Length; i++)
    {
      if (assets[i] is ViewportLayout viewportLayout)
        return viewportLayout;
    }

    return null;
  }

  private static DungeonGraphics LoadDungeonGraphicsByGuid(string guid)
  {
    if (string.IsNullOrEmpty(guid))
      return null;

    string path = AssetDatabase.GUIDToAssetPath(guid);
    if (string.IsNullOrEmpty(path))
      return null;

    return AssetDatabase.LoadAssetAtPath<DungeonGraphics>(path);
  }

  private static void SaveAssetGuid(string prefsKey, Object asset)
  {
    if (asset == null)
    {
      EditorPrefs.SetString(prefsKey, string.Empty);
      return;
    }

    string path = AssetDatabase.GetAssetPath(asset);
    if (string.IsNullOrEmpty(path))
    {
      EditorPrefs.SetString(prefsKey, string.Empty);
      return;
    }

    string guid = AssetDatabase.AssetPathToGUID(path);
    EditorPrefs.SetString(prefsKey, guid ?? string.Empty);
  }

  private void DrawSnapToolbar()
  {
    EditorGUILayout.BeginHorizontal();
    EditorGUILayout.LabelField("Snap", GUILayout.Width(36));

    foreach (int value in SnapValues)
    {
      bool selected = snap == value;
      GUIStyle style = selected
          ? EditorStyles.miniButtonMid
          : EditorStyles.miniButton;

      Color previousColor = GUI.backgroundColor;
      if (selected)
        GUI.backgroundColor = new Color(0.4f, 0.7f, 1f);

      if (GUILayout.Toggle(selected, value.ToString(), style, GUILayout.Width(28))
          && !selected)
      {
        snap = value;
      }

      GUI.backgroundColor = previousColor;
    }

    GUILayout.Space(8f);
    // Caption is the next action. Hide blanks every wall. Show clears that
    // blank before refresh so the current pose's needed walls come back in
    // both the viewport and the ViewEdit list.
    Color colorBeforeHideWalls = GUI.backgroundColor;
    GUI.backgroundColor = Color.yellow;
    bool hideWallsClicked = GUILayout.Button(
        previewDisableAllWalls ? "Show Walls" : "Hide Walls",
        GUILayout.Width(90f));
    GUI.backgroundColor = colorBeforeHideWalls;
    if (hideWallsClicked)
    {
      if (previewDisableAllWalls)
      {
        previewDisableAllWalls = false;
        showOnlyWallsNeededForCurrentPose = true;
        // Boxes ticked or unticked while hidden must not carry over.
        previewEnabledOverrideByPiece.Clear();
        previewShownWhileHidden.Clear();
        hideFarOuterWallLeft = hideFarOuterWallRight = false;
      }
      else
      {
        DisableWallsKeepChrome();
      }

      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }

    // Always-visible minimap collapse toggle. Keep it in the Snap toolbar so
    // the control remains reachable even while the minimap itself is hidden.
    if (GUILayout.Button(
            previewMiniMapMuted ? "Show Map" : "Hide Map",
            GUILayout.Width(72f)))
    {
      previewMiniMapMuted = !previewMiniMapMuted;
      Repaint();
    }

    GUILayout.Space(6f);
    GUILayout.Label("Map", GUILayout.Width(28f));

    int displayedLevel = previewDungeonLevel;
    if (!string.IsNullOrEmpty(previewLevelJumpText))
      int.TryParse(previewLevelJumpText, out displayedLevel);

    if (GUILayout.Button("<", GUILayout.Width(24f)))
    {
      previewLevelJumpText = Mathf.Clamp(
          previewDungeonLevel - 1,
          0,
          PreviewLevelMapPaths.Length - 1).ToString();
      TryJumpToPreviewLevelFromField();
      GUI.FocusControl(null);
    }

    GUI.SetNextControlName(PreviewLevelJumpControlName);
    EditorGUI.BeginChangeCheck();
    int requestedLevel = EditorGUILayout.DelayedIntField(
        displayedLevel,
        GUILayout.Width(34f));
    if (EditorGUI.EndChangeCheck())
    {
      requestedLevel = Mathf.Clamp(
          requestedLevel,
          0,
          PreviewLevelMapPaths.Length - 1);
      previewLevelJumpText = requestedLevel.ToString();
      TryJumpToPreviewLevelFromField();
      GUI.FocusControl(null);
    }

    if (GUILayout.Button(">", GUILayout.Width(24f)))
    {
      previewLevelJumpText = Mathf.Clamp(
          previewDungeonLevel + 1,
          0,
          PreviewLevelMapPaths.Length - 1).ToString();
      TryJumpToPreviewLevelFromField();
      GUI.FocusControl(null);
    }

    NoteContentRight();
    EditorGUILayout.EndHorizontal();

    // Lists every wall card for manual composition/testing. This button is
    // LIST-ONLY: it must never change what is currently rendered. In
    // particular, after Hide Walls the viewport stays blank and the user can
    // enable individual pieces one by one from the expanded ViewEdit list.
    // Show Walls, or a pose change, returns the list to the normal pose view.
    EditorGUILayout.BeginHorizontal();
    if (GUILayout.Button("All Walls", GUILayout.Width(90f)))
    {
      showOnlyWallsNeededForCurrentPose = false;
      showWallsActivFilter = false;
      Repaint();
    }

    GUILayout.Space(8f);
    // Darkness level D1-D6: shows the level from torches + spells. A click
    // (also on the current level) cancels the light timers and sets that level.
    for (int stage = 1; stage <= 6; stage++)
    {
      bool current = previewDungeonLightStage == stage;
      string buttonStyle = stage == 1 ? "ButtonLeft" : stage == 6 ? "ButtonRight" : "ButtonMid";
      if (GUILayout.Toggle(current, "D" + stage, buttonStyle, GUILayout.Width(29f)) != current)
        SetDarknessLevelByClick(stage);
    }
    NoteContentRight();

    GUILayout.Space(8f);
    int requestedDepthPalette = GUILayout.Toolbar(useCustomFloorDepthPalette ? 1 : 0,
        new[] { "Reference", "Custom" }, GUILayout.Width(145f));
    if (requestedDepthPalette == 0 && useCustomFloorDepthPalette)
    {
      useCustomFloorDepthPalette = false;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
    else if (requestedDepthPalette == 1 && !useCustomFloorDepthPalette)
    {
      if ((customFloorPaletteDirty && customFloorDepthPalette != null) || TryLoadCustomFloorDepthPalette())
      {
        useCustomFloorDepthPalette = true;
        RefreshEditModePreview();
        RepaintGameViews();
      }
      Repaint();
    }
    NoteContentRight();
    if (GUILayout.Button("Edit Palette", GUILayout.Width(90f)))
    {
      showCustomFloorPaletteEditor = !showCustomFloorPaletteEditor;
      if (showCustomFloorPaletteEditor && !useCustomFloorDepthPalette)
      {
        if ((customFloorPaletteDirty && customFloorDepthPalette != null) || TryLoadCustomFloorDepthPalette())
        {
          useCustomFloorDepthPalette = true;
          RefreshCustomFloorPalettePreview();
        }
        else showCustomFloorPaletteEditor = false;
      }
      Repaint();
    }
    NoteContentRight();
    EditorGUILayout.EndHorizontal();


    if (showCustomFloorPaletteEditor && useCustomFloorDepthPalette)
      DrawCustomFloorPaletteEditor();

    // Explicit ViewEdit redraw: allows diagnostic capture at the current pose
    // without walking to another tile, turning, or recompiling scripts.
    EditorGUILayout.BeginHorizontal();
    if (GUILayout.Button("Refresh", GUILayout.Width(83f)))
    {
      // An explicit Refresh should report Hook S2 drawing again even when
      // the render is unchanged and the Unity Console has been cleared.
      if (Application.isPlaying)
      {
        Debug.LogWarning("ViewEdit Refresh: edit-mode preview redraw is unavailable in Play mode.");
      }
      else
      {
        ResetDosMonsterPreview();
        DosMonsterBehaviourPreview.ReloadData();
        ReloadViewEditArtworkForExplicitRefresh();
        ReloadWallInscriptionsFromLevelJson();
        if (previewMiniMap != null)
          LoadPreviewFeaturesFromDatabase();
        RefreshEditModePreview();
        RepaintGameViews();
        Repaint();
      }
    }
    using (new EditorGUI.DisabledScope(Application.isPlaying || previewMiniMap == null))
    {
      if (GUILayout.Button("Toggle Doors", GUILayout.Width(90f)))
      {
        previewMiniMap.ToggleDoorsForPreview();
        lastDoorVisualSignature = GetDoorVisualSignature();
        lastDoorOpeningPreviewTime = GameTime;
        RefreshEditModePreview();
        Repaint();
      }
    }
    using (new EditorGUI.DisabledScope(Application.isPlaying || previewMiniMap == null))
    {
      if (GUILayout.Button(new GUIContent("Give Key",
              "Drop the key for the lock straight ahead, or else the last opened door's key."),
          GUILayout.Width(75f)))
        GiveKeyFromButton();
    }
    using (new EditorGUI.DisabledScope(!CanUndoLastKey()))
    {
      if (GUILayout.Button("Undo Key", GUILayout.Width(75f))) UndoLastKey();
    }
    DrawDoorFrameSelector();
    NoteContentRight();
    EditorGUILayout.EndHorizontal();
    EditorGUILayout.BeginHorizontal();
    using (new EditorGUI.DisabledScope(Application.isPlaying))
    {
      if (GUILayout.Button(new GUIContent("Hurt",
              "Set the party's health, stamina and mana to 1 and poison each champion."),
          GUILayout.Width(48f)))
        HurtPreviewParty();
    }
    using (new EditorGUI.DisabledScope(Application.isPlaying))
    {
      if (EditorGUILayout.DropdownButton(new GUIContent("Refill",
              "Refill the party's health, stamina or mana, or cure poison."),
          FocusType.Passive, GUILayout.Width(60f)))
        ShowRefillMenu();
    }
    DrawItemPicker();
    using (new EditorGUI.DisabledScope(Application.isPlaying))
    {
      var testLabel = new GUIContent(monsterTestEnabled ? "Monster Test: On" : "Monster Test: Off",
          "Toggle the temporary Giant Scorpion encounter in ViewEdit.");
      var testStyle = new GUIStyle(GUI.skin.button);
      Color testColor = monsterTestEnabled ? Color.red : Color.green;
      testStyle.normal.textColor = testColor;
      testStyle.hover.textColor = testColor;
      testStyle.active.textColor = testColor;
      testStyle.focused.textColor = testColor;
      bool resetEncounter = GUILayout.Button(testLabel, testStyle, GUILayout.Width(130f));
      if (resetEncounter)
        monsterTestEnabled = !monsterTestEnabled;

      var resetStyle = new GUIStyle(GUI.skin.button);
      resetStyle.normal.textColor = Color.green;
      resetStyle.hover.textColor = Color.green;
      resetStyle.active.textColor = Color.green;
      resetStyle.focused.textColor = Color.green;
      var resetLabel = new GUIContent("Monster Reset", "Restore monsters to their starting state.");
      if (GUILayout.Button(resetLabel, resetStyle, GUILayout.Width(105f)))
        resetEncounter = true;

      if (resetEncounter)
      {
        ResetDosMonsterPreview();
        keptDungeonMonsters = null;
        UnityEditor.SessionState.EraseString(MonsterSessionKey);
        RefreshEditModePreview();
        LogMonsterReset();
        RepaintGameViews();
        Repaint();
      }
    }
    NoteContentRight();
    EditorGUILayout.EndHorizontal();
  }

  private void DrawMapPosePreviewControls()
  {
    DrawPreviewMiniMap();

  }

  private static void DrawPreviewFacingTriangle(
      Rect fillRect,
      DungeonFacing facing,
      Color color)
  {
    float pad = Mathf.Max(1.5f, Mathf.Min(fillRect.width, fillRect.height) * 0.16f);
    float left = fillRect.x + pad;
    float right = fillRect.xMax - pad;
    float top = fillRect.y + pad;
    float bottom = fillRect.yMax - pad;
    float centerX = fillRect.center.x;
    float centerY = fillRect.center.y;

    Vector3[] points;
    switch (facing)
    {
      case DungeonFacing.North:
        points = new[]
        {
          new Vector3(centerX, top, 0f),
          new Vector3(right, bottom, 0f),
          new Vector3(left, bottom, 0f)
        };
        break;
      case DungeonFacing.East:
        points = new[]
        {
          new Vector3(right, centerY, 0f),
          new Vector3(left, top, 0f),
          new Vector3(left, bottom, 0f)
        };
        break;
      case DungeonFacing.South:
        points = new[]
        {
          new Vector3(centerX, bottom, 0f),
          new Vector3(left, top, 0f),
          new Vector3(right, top, 0f)
        };
        break;
      default: // West
        points = new[]
        {
          new Vector3(left, centerY, 0f),
          new Vector3(right, bottom, 0f),
          new Vector3(right, top, 0f)
        };
        break;
    }

    Handles.BeginGUI();
    Color previousColor = Handles.color;
    Handles.color = color;
    Handles.DrawAAConvexPolygon(points);

    Vector3[] outlinePoints = new[]
    {
      points[0],
      points[1],
      points[2],
      points[0]
    };

    Handles.color = new Color(1f, 0f, 0f, 1f);
    Handles.DrawAAPolyLine(1.0f, outlinePoints);

    Handles.color = previousColor;
    Handles.EndGUI();
  }

  private void SyncViewEditCalibrationToPose()
  {
    var pose = CurrentCalibrationPose;
    if (calibrationPose.HasValue)
    {
      var previous = calibrationPose.Value;
      if (previous.Equals(pose)) return;

      ResetTemporaryViewEditPoseOverrides();
      dosDoorFrameOffsetDrafts.Clear();
      dosDoorTopMirrorDrafts.Clear();
      if (previous.level != pose.level || previous.x != pose.x || previous.y != pose.y)
      {
        dosOrnamentOffsetDrafts.Clear();
        dosMonsterOffsetDrafts.Clear();
        floorProjectionDrafts.Clear();
      }
    }

    calibrationPose = pose;
    if (layout != null && layout.Pieces != null)
      foreach (ViewportPiece piece in layout.Pieces)
        if (piece != null && appliedWallsByPose.TryGetValue((pose, piece), out var applied))
        {
          appliedWallCardValues[piece] = (applied.x, applied.y, applied.mirror);
          previewPositionOverrideByPiece[piece] = new Vector2Int(applied.x, applied.bufferY);
          previewMirrorOverrideByPiece[piece] = applied.mirror;
        }

    for (int side = -1; side <= 1; side += 2)
      if (appliedOuterWallsByPose.TryGetValue((pose, side), out var outer))
      {
        appliedOuterD2WallValues[side] = outer;
        outerD2WallOverrides[side] = (true, outer.mirror, outer.x, outer.y);
      }
  }

  // Restore the preview controls from their accepted baselines.
  private void ResetTemporaryViewEditPoseOverrides()
  {
    CancelDosDoorButtonPress(false);
    RevertUnappliedFrontF3Draft();
    outerD2WallOverrides.Clear();
    appliedOuterD2WallValues.Clear();
    appliedWallCardValues.Clear();
    // Restore manually overridden mirrors to their resolved geometry values.
    foreach (ViewportPiece overriddenPiece in previewMirrorOverrideByPiece.Keys)
    {
      if (overriddenPiece != null
          && resolvedNormalWallByPiece.TryGetValue(
              overriddenPiece, out ResolvedNormalWallState resolvedState))
        overriddenPiece.MirrorHorizontally = resolvedState.Mirror;
    }

    previewMirrorOverrideByPiece.Clear();
    previewFrontF1WidthOverrideByPiece.Clear();
    previewFrontF3WidthOverrideByPiece.Clear();
    previewPositionOverrideByPiece.Clear();
    previewPositionReferenceByPiece.Clear();
    previewEnabledOverrideByPiece.Clear();
    previewGraphicOverrideByPiece.Clear();
    previewDisableAllWalls = false;
    hideFarOuterWallLeft = false;
    hideFarOuterWallRight = false;
    ResetStairsDownF1PreviewControls();

    showOnlyWallsNeededForCurrentPose = true;
    showWallsActivFilter = false;
    pieceSearchFamilyIndex = 0;
    pieceSearchText = string.Empty;
    editorScroll = Vector2.zero;
  }

  private void SwitchPreviewPose(int newX, int newY, DungeonFacing newFacing)
  {
    // During Play the Game View is owned by DungeonRenderer — do not let the
    // editor previewFacing / minimap drift away from a skipped Refresh/log.
    if (Application.isPlaying)
      return;

    if (newX == previewX && newY == previewY && newFacing == previewFacing)
      return;

    bool positionChanged = newX != previewX || newY != previewY;

    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap != null && !previewMiniMap.CanEnter(newX, newY))
      return;

    if (positionChanged) previewPartyFootsteps.Clear();

    previewX = newX;
    previewY = newY;
    previewFacing = newFacing;
    championSheetVisible = false;


    SaveSessionPrefs();

    if (previewMiniMap != null)
      previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);

    if (positionChanged && !TryPreviewPitFall() && !TryPreviewStairsTransition())
      HandlePreviewTeleportEntry();

    ApplyCurrentPoseVisibilityToLayout();

    // Full cache reset so Console must emit the new previewFacing.
    ResetEditModeViewportLogCache();
    RefreshEditModePreview();
    GUI.changed = true;
    Repaint();
  }

  private void TryJumpToPreviewLevelFromField()
  {
    if (!int.TryParse(previewLevelJumpText, out int requestedLevel))
    {
      previewLevelJumpText = previewDungeonLevel.ToString();
      return;
    }

    requestedLevel = Mathf.Clamp(
        requestedLevel,
        0,
        PreviewLevelMapPaths.Length - 1);

    if (!TryLoadPreviewLevel(requestedLevel))
    {
      previewLevelJumpText = previewDungeonLevel.ToString();
      return;
    }

    // Direct map jumps enter the level at that map's authored/default start.
    // Stair-to-stair travel keeps using TryPreviewStairsTransition instead.
    previewX = previewMiniMap.PlayerX;
    previewY = previewMiniMap.PlayerY;
    previewFacing = previewMiniMap.PlayerFacing;
    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);


    previewLevelJumpText = previewDungeonLevel.ToString();

    SaveSessionPrefs();
    // Initialize every entered pose through the normal authoritative wall/door renderer.
    ApplyCurrentPoseVisibilityToLayout();
    ResetEditModeViewportLogCache();
    RefreshEditModePreview();
    RepaintGameViews();
    GUI.changed = true;
    Repaint();
  }

  private static bool TryReadPreviewMapOffsets(
      string json, out int offsetX, out int offsetY)
  {
    offsetX = 0;
    offsetY = 0;
    Match mx = Regex.Match(json, "\"OffsetMapX\"\\s*:\\s*(-?\\d+)");
    Match my = Regex.Match(json, "\"OffsetMapY\"\\s*:\\s*(-?\\d+)");
    return mx.Success && my.Success
        && int.TryParse(mx.Groups[1].Value, out offsetX)
        && int.TryParse(my.Groups[1].Value, out offsetY);
  }

  private bool TryLoadPreviewLevel(int level, Vector2Int? arrival = null, bool followParty = false)
  {
    if (level < 0 || level >= PreviewLevelMapPaths.Length)
      return false;

    string path = PreviewLevelMapPaths[level];
    if (!File.Exists(path))
    {
      previewMiniMapLoadError = "Map not found at " + path;
      return false;
    }

    DungeonMap previousMap = previewMiniMap;
    int previousLevel = previewDungeonLevel;
    HashSet<Vector2Int> previousDoorTiles =
        new HashSet<Vector2Int>(previewDoorTiles);

    try
    {
      string json = File.ReadAllText(path);
      DungeonMap loadedMap = DungeonMap.LoadFromJsonText(json);
      if (arrival.HasValue && !loadedMap.CanEnter(arrival.Value.x, arrival.Value.y))
      {
        previewMiniMapLoadError = "Invalid arrival tile " + arrival.Value + " on level " + level + ".";
        return false;
      }

      LeaveLevelForLoad(level);
      previewMiniMap = loadedMap;
      ApplyRememberedDoors(loadedMap, level);
      LoadPreviewDoorTilesFromMap(previewMiniMap);
      previewDungeonLevel = level;
      previewPartyFootsteps.Clear();
      monsterDeathClouds.Clear();
      DosMonsterBehaviourPreview.Reset();

      ReloadWallInscriptionsFromLevelJson();

      ChampionMirrorMapRoot mirrorRoot =
          JsonUtility.FromJson<ChampionMirrorMapRoot>(json);
      previewChampionMirrors = LoadChampionMirrorsForPreviewLevel(
          level,
          json,
          mirrorRoot);
      // The resolved all-level placement database is authoritative. Missing
      // data must never trigger synthetic Hall ornament generation.
      LoadPreviewFeaturesFromDatabase();
      ReturnToLevel(level);
      if (previousLevel == 0 && level > 0) DropClickLightOnEnteringLevelOne();

      lastKeyUndo = null; // New map instance has new door/sensor state.
      previewMiniMapLoadError = null;
      pendingStairPursuers.Clear();
      if (previousLevel != level)
        StopMonsterPreviewSounds();
      if (aggressiveMonsterAi && followParty && arrival.HasValue && previousLevel != level)
        MovePreviewPursuersBetweenLevels(previousLevel, new Vector2Int(previewX, previewY), arrival.Value);
      return true;
    }
    catch (System.Exception ex)
    {
      previewMiniMap = previousMap;
      previewDungeonLevel = previousLevel;
      previewDoorTiles.Clear();
      foreach (Vector2Int doorTile in previousDoorTiles)
        previewDoorTiles.Add(doorTile);

      if (previewMiniMap == null)
      {
        previewChampionMirrors = new ChampionMirrorPlacement[0];
        ClearPreviewOrnamentPlacements();
        LogMissingArtworkCyan("Wall ornaments: preview map unavailable; no substitute placements.");
      }

      previewMiniMapLoadError = ex.Message;
      Debug.LogWarning(
          "ViewEdit: Could not load preview level " + level
          + " from " + path + ": " + ex.Message);
      return false;
    }
  }

  private static bool IsPoseOffsetCard(ViewportPiece piece)
  {
    if (piece == null || piece.Name == null)
      return false;

    switch (piece.Name)
    {
      case "FrontF3":
      case "LeftF3":
      case "RightF3":
      case "LeftD3":
      case "RightD3":
      case "FrontF2":
      case "LeftF2":
      case "RightF2":
      case "FrontF1":
      case "LeftF1":
      case "RightF1":
      case "LeftF0":
      case "RightF0":
        return true;
      default:
        return false;
    }
  }

  /// <summary>
  /// Pose Offset X/Y toggled: capture per-pose offsets without mutating
  /// layout piece.X / piece.Y, then refresh Edit Mode preview.
  /// </summary>
  private void ApplyPoseOffsetChangeForCurrentPose()
  {
    if (Application.isPlaying || layout == null)
      return;


    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private void ApplyCurrentPoseVisibilityToLayout()
  {
    SyncViewEditCalibrationToPose();
    if (layout == null)
      return;

    // No stored view is loaded or created here.
    ApplyUnknownPoseDefaultsToLayout();
    EnsureChampionStatusSlotsEnabled();
    ApplyCeilingMirrorFromPose();
    ApplyFloorMirrorReferenceOverride();

    // CHATGPT_BUILD_F1_MINIMAP_ALGORITHM_STAGE1_20260830_AB
    // Stage 1: automatic F0/F1 wall assembly from minimap only.
    // Stage-1 wall recipe; shared DOS door renderer is independent.
    ApplyF1MinimapWallRecipe();


  }

  private bool TryGetPieceCardReferenceXY(
      ViewportPiece piece,
      bool mirror,
      out int x,
      out int y)
  {
    if (piece != null
        && previewPositionReferenceByPiece.TryGetValue(
            piece, out Vector2Int frozenReference))
    {
      x = frozenReference.x;
      y = frozenReference.y;
      return true;
    }

    // V17 Game View dest is the card Ref. Live X/Y must not show red against
    // an older family default (for example old FrontF3 Ref 7).
    if (IsViewport17WallAuthorityActive()
        && TryGetResolvedNormalWallState(
            piece, out ResolvedNormalWallState liveDraw)
        && liveDraw.Enabled)
    {
      x = liveDraw.X;
      y = UnityYToDisplayY(
          liveDraw.Y,
          GetPieceHeightForEditorY(piece));
      return true;
    }

    bool hasCurrentGeometry =
        TryGetCurrentRelativeViewportGeometry(
            out RelativeViewportGeometry currentGeometry);

    bool leftD3FrontF1Reference =
        IsFrontWallF1Card(piece)
        && hasCurrentGeometry
        && IsLeftD3ObliqueOpening(currentGeometry);

    if (TryGetSideWallCanonicalName(piece, out _)
        && TryGetActiveCanonicalReferenceXY(piece, mirror, out x, out y))
    {
      return true;
    }

    if (!TryGetActiveCanonicalReferenceXY(piece, mirror, out x, out y))
      return false;

    if (leftD3FrontF1Reference)
      x = 32;

    return true;
  }

  /// <summary>
  /// Safe live defaults when a pose has no store entry: kit Enabled (or false)
  /// and MirrorHorizontally=false so the previous pose cannot leak.
  /// Does not write the store.
  /// </summary>
  private void ApplyUnknownPoseDefaultsToLayout()
  {
    ApplyKitBaselineEnabledToLayout();
    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;

      piece.MirrorHorizontally = false;
      piece.PoseOffsetX = 0;
      piece.PoseOffsetY = 0;
      if (StraightF1WallLogic.IsStraightF1FrontGraphic(piece.Graphic))
      {
        piece.FrontWallF1Width =
            StraightF1WallLogic.DefaultFrontWallF1Width;
      }

      if (FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic))
      {
        piece.FrontWallF2Width = FrontWallF2Logic.DefaultWidth;
      }
    }
  }

  private void SwapPieces(int indexA, int indexB)
  {
    Undo.RecordObject(layout, "Viewport Layout Reorder");

    ViewportPiece temp = layout.Pieces[indexA];
    layout.Pieces[indexA] = layout.Pieces[indexB];
    layout.Pieces[indexB] = temp;
  }

  private void RefreshEditModePreview()
  {
    if (Application.isPlaying)
      return;

    if (layout == null)
    {
      RestoreViewportTextureAndDestroyPreview();
      RepaintGameViews();
      return;
    }

    if (graphics == null)
    {
      RestoreViewportTextureAndDestroyPreview();
      RepaintGameViews();
      // Still emit Console from previewFacing so it cannot lag the minimap.
      LogCurrentViewportStateToConsole();
      return;
    }

    // Drop any stale RawImage cache — hierarchy/presentation may have changed.
    cachedViewportImage = null;

    RawImage dungeonImage = FindLiveDungeonViewportRawImage();
    if (dungeonImage == null)
    {
      LogCurrentViewportStateToConsole();
      return;
    }

    cachedViewportImage = dungeonImage;

    // Recreate the preview Texture2D every refresh so RawImage/Canvas cannot
    // keep showing a stale GPU copy of an in-place updated texture.
    DestroyEditModePreviewTextureOnly();
    EnsureEditModePreviewTexture();
    ComposeEditModePreview();
    if (editModePreviewTexture == null)
    {
      LogCurrentViewportStateToConsole();
      return;
    }

    editModePreviewTexture.Apply(false);

    StealViewportTextureIfNeeded(dungeonImage);
    ApplyExact320x200EditModePresentation(dungeonImage);

    // Presentation may rebuild hierarchy — resolve the live RawImage again.
    dungeonImage = FindLiveDungeonViewportRawImage();
    if (dungeonImage == null)
    {
      LogCurrentViewportStateToConsole();
      return;
    }

    cachedViewportImage = dungeonImage;

    // Force a reference change so RawImage/Canvas pick up the new Texture2D.
    dungeonImage.texture = Texture2D.whiteTexture;
    dungeonImage.texture = editModePreviewTexture;
    if (dungeonImage.canvas != null)
      Canvas.ForceUpdateCanvases();

    MaintainMovementArrowsPreview();
    RepaintGameViews();

    // After pose visibility/mirror apply (+ compose when Game View is available).
    LogCurrentViewportStateToConsole();
  }

  /// <summary>
  /// Adds a message to the ViewEdit info panel, below the skill overview
  /// (Edit Mode only). Newest message in white, older ones in grey.
  /// </summary>
  public static void ShowInfo(string message)
  {
    if (string.IsNullOrEmpty(message))
      return;
    s_infoPanelMessages.Add(message);
    while (s_infoPanelMessages.Count > InfoPanelMaxMessages)
      s_infoPanelMessages.RemoveAt(0);
    RedrawInfoPanel();
  }

  public static void ClearInfo()
  {
    s_infoPanelMessages.Clear();
    RedrawInfoPanel();
  }

  private void EnsureInfoPanel(RawImage dungeonImage)
  {
    if (dungeonImage == null || dungeonImage.canvas == null)
      return;

    Transform canvasTransform = dungeonImage.canvas.transform;
    if (s_infoPanelImage == null || s_infoPanelImage.transform.parent != canvasTransform)
    {
      // Reuse a panel that survived a script reload; remove any duplicates.
      s_infoPanelImage = null;
      for (int i = canvasTransform.childCount - 1; i >= 0; i--)
      {
        Transform child = canvasTransform.GetChild(i);
        if (child.name != InfoPanelObjectName)
          continue;
        RawImage existing = child.GetComponent<RawImage>();
        if (s_infoPanelImage == null && existing != null)
          s_infoPanelImage = existing;
        else
          Object.DestroyImmediate(child.gameObject);
      }

      if (s_infoPanelImage == null)
      {
        GameObject panel = new GameObject(
            InfoPanelObjectName, typeof(RectTransform), typeof(RawImage));
        panel.hideFlags = HideFlags.HideAndDontSave;
        panel.transform.SetParent(canvasTransform, false);
        s_infoPanelImage = panel.GetComponent<RawImage>();
      }
    }

    s_infoPanelImage.raycastTarget = false;
    RectTransform rect = s_infoPanelImage.rectTransform;
    rect.anchorMin = new Vector2(0.5f, 0.5f);
    rect.anchorMax = new Vector2(0.5f, 0.5f);
    rect.pivot = new Vector2(0.5f, 0.5f);
    // Centre of x 0..InfoPanelWidth-1 in the centered frame: -PreviewWidth / 2.
    rect.anchoredPosition = new Vector2(-PreviewWidth * 0.5f, 0f);
    rect.sizeDelta = new Vector2(InfoPanelWidth, PreviewHeight);
    rect.localScale = Vector3.one;
    rect.localRotation = Quaternion.identity;
    rect.SetAsLastSibling();
    UpdateInfoPanelSkillOverview();
  }

  private static void DestroyInfoPanel()
  {
    if (s_infoPanelImage != null)
      Object.DestroyImmediate(s_infoPanelImage.gameObject);
    s_infoPanelImage = null;
  }

  // One block per party champion in slot order and slot colour:
  // name, then FIGHTER/NINJA/PRIEST/WIZARD 'level - experience/next level'.
  // Level 15 (Archmaster) has no next level and shows only the experience.
  private void UpdateInfoPanelSkillOverview()
  {
    s_infoPanelOverviewLines.Clear();
    s_infoPanelOverviewColors.Clear();
    s_infoPanelPulseLines.Clear();
    if (recruitedChampionNames != null)
    {
      for (int slot = 0; slot < recruitedChampionNames.Count; slot++)
      {
        HeroDefinition hero = GetResurrectedPartyChampion(slot);
        if (hero == null)
          continue;
        Color32 color = GetDosChampionColor(slot);
        if (s_infoPanelOverviewLines.Count > 0)
        {
          s_infoPanelOverviewLines.Add(null); // Gap between champions.
          s_infoPanelOverviewColors.Add(color);
        }
        AddInfoPanelLine(GetPreviewChampionDisplayName(hero.Name).ToUpperInvariant(), color);
        NoteSkillPulseLine(hero.Name, "FIGHTER");
        AddInfoPanelLine(FormatInfoPanelSkillLine("FIGHTER", hero.Skills?.Fighter,
            GetChampionEarnedClassExperience(hero.Name, "FIGHTER")), color);
        NoteSkillPulseLine(hero.Name, "NINJA");
        AddInfoPanelLine(FormatInfoPanelSkillLine("NINJA", hero.Skills?.Ninja,
            GetChampionEarnedClassExperience(hero.Name, "NINJA")), color);
        NoteSkillPulseLine(hero.Name, "PRIEST");
        AddInfoPanelLine(FormatInfoPanelSkillLine("PRIEST", hero.Skills?.Priest,
            GetChampionEarnedClassExperience(hero.Name, "PRIEST")), color);
        NoteSkillPulseLine(hero.Name, "WIZARD");
        AddInfoPanelLine(FormatInfoPanelSkillLine("WIZARD", hero.Skills?.Wizard,
            GetChampionEarnedClassExperience(hero.Name, "WIZARD")), color);
      }
    }
    AlignInfoPanelExperienceColumn();
    RedrawInfoPanel();
  }

  // Owner 2026-12-10: both XP numbers are right-aligned in their own column:
  // the current XP to the widest current XP, the next-level XP to the widest
  // next-level XP of all champions, so the '/' and the last digits line up
  // (e.g. '   48/  500' under '1.000/2.000').
  // Owner 2026-12-11: button "Dismiss" (red text on white) after the last entry
  // of the Search Pieces row. A click asks "Are you sure?" and then dismisses
  // the whole party. Not a layout change, so GUI.changed is restored.
  private void DrawDismissPartyToggle()
  {
    GUIStyle style = new GUIStyle(EditorStyles.label);
    style.alignment = TextAnchor.MiddleCenter;
    style.normal.textColor = Color.red;
    style.hover.textColor = Color.red;
    style.focused.textColor = Color.red;
    style.active.textColor = Color.red;
    style.onNormal.textColor = Color.red;
    style.onHover.textColor = Color.red;
    style.onFocused.textColor = Color.red;
    style.onActive.textColor = Color.red;
    var label = new GUIContent("Dismiss");
    float width = Mathf.Ceil(style.CalcSize(label).x) + 12f;
    Rect rect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.ExpandWidth(false));
    EditorGUI.DrawRect(rect, Color.white);
    bool guiChangedBefore = GUI.changed;
    bool previousEnabled = GUI.enabled;
    GUI.enabled = true;
    bool clicked = GUI.Button(rect, label, style);
    GUI.enabled = previousEnabled;
    GUI.changed = guiChangedBefore;
    if (clicked)
      EditorApplication.delayCall += () =>
      {
        if (EditorUtility.DisplayDialog("Dismiss", "Are you sure?", "Yes", "Cancel"))
          DismissWholeParty();
      };
  }

  // Owner 2026-12-11: dropdown right of "Dismiss": "DOS Spell" (green) casts
  // every valid spell; "Hard Spell" (gold) casts only spells learned from a
  // scroll. Saved in EditorPrefs; not a layout change.
  private void DrawSpellModeDropdown()
  {
    bool test = EditorPrefs.GetBool(PrefsTestSpellModeKey, false);
    bool hard = !test && EditorPrefs.GetBool(PrefsHardSpellModeKey, false);
    Color ink = test ? Color.cyan : hard ? new Color(1f, 0.84f, 0f) : Color.green;
    GUIStyle style = new GUIStyle(EditorStyles.popup);
    style.normal.textColor = ink;
    style.hover.textColor = ink;
    style.focused.textColor = ink;
    style.active.textColor = ink;
    var label = new GUIContent(test ? "Test Spell" : hard ? "Hard Spell" : "DOS Spell");
    float width = Mathf.Ceil(Mathf.Max(style.CalcSize(new GUIContent("DOS Spell")).x,
        Mathf.Max(style.CalcSize(new GUIContent("Hard Spell")).x,
            style.CalcSize(new GUIContent("Test Spell")).x)));
    Rect rect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.ExpandWidth(false));
    bool guiChangedBefore = GUI.changed;
    bool previousEnabled = GUI.enabled;
    GUI.enabled = true;
    if (EditorGUI.DropdownButton(rect, label, FocusType.Passive, style))
    {
      var menu = new GenericMenu();
      menu.AddItem(new GUIContent("DOS Spell"), !hard && !test, () =>
        { EditorPrefs.SetBool(PrefsHardSpellModeKey, false); EditorPrefs.SetBool(PrefsTestSpellModeKey, false); });
      menu.AddItem(new GUIContent("Hard Spell"), hard, () =>
        { EditorPrefs.SetBool(PrefsHardSpellModeKey, true); EditorPrefs.SetBool(PrefsTestSpellModeKey, false); });
      menu.AddItem(new GUIContent("Test Spell"), test, () =>
        { EditorPrefs.SetBool(PrefsHardSpellModeKey, false); EditorPrefs.SetBool(PrefsTestSpellModeKey, true); });
      menu.DropDown(rect);
    }
    GUI.enabled = previousEnabled;
    GUI.changed = guiChangedBefore;
  }

  // Owner 2026-12-17: "Doors" dropdown right of the spell mode dropdown; changes
  // the F1 door the party faces (preview only, see ShowFrontDoorMenu).
  private void DrawFrontDoorDropdown()
  {
    // Owner 2026-12-17: light brown background, white text.
    var label = new GUIContent("Doors \u25BC");
    GUIStyle style = new GUIStyle(EditorStyles.miniButton);
    style.normal.textColor = Color.white;
    style.hover.textColor = Color.white;
    style.focused.textColor = Color.white;
    style.active.textColor = Color.white;
    float width = Mathf.Ceil(style.CalcSize(label).x) + 8f;
    Rect rect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.ExpandWidth(false));
    bool guiChangedBefore = GUI.changed;
    bool previousEnabled = GUI.enabled;
    GUI.enabled = true;
    Color previousBackground = GUI.backgroundColor;
    GUI.backgroundColor = new Color(1.9f, 1.35f, 0.8f);
    if (EditorGUI.DropdownButton(rect, label, FocusType.Passive, style))
      ShowFrontDoorMenu(rect);
    GUI.backgroundColor = previousBackground;
    GUI.enabled = previousEnabled;
    GUI.changed = guiChangedBefore;
  }

  // Owner 2026-12-14: seconds (0.1 - 9.9) that an explosion on the party's square
  // and the damage numbers stay. Saved in EditorPrefs; not a layout change.
  private void DrawOwnSquareSecondsField()
  {
    var culture = System.Globalization.CultureInfo.InvariantCulture;
    string shown = OwnSquareSeconds.ToString("0.0#", culture);
    float width = Mathf.Ceil(EditorStyles.textField.CalcSize(new GUIContent("8.88")).x) + 6f;
    Rect rect = EditorGUILayout.GetControlRect(GUILayout.Width(width), GUILayout.ExpandWidth(false));
    bool guiChangedBefore = GUI.changed;
    bool previousEnabled = GUI.enabled;
    GUI.enabled = true;
    string entered = EditorGUI.DelayedTextField(rect, shown);
    GUI.Label(rect, new GUIContent(string.Empty, "Explosion Length"));
    if (entered != shown
        && float.TryParse(entered.Replace(',', '.'), System.Globalization.NumberStyles.Float,
            culture, out float seconds))
      EditorPrefs.SetFloat(PrefsOwnSquareSecondsKey, Mathf.Clamp(seconds, 0.1f, 9.9f));
    GUI.enabled = previousEnabled;
    GUI.changed = guiChangedBefore;
  }

  private static void AlignInfoPanelExperienceColumn()
  {
    int widest = 0, widestNext = 0;
    foreach (string line in s_infoPanelOverviewLines)
    {
      int dash = line != null ? line.IndexOf(" - ", System.StringComparison.Ordinal) : -1;
      if (dash < 0) continue;
      string experience = line.Substring(dash + 3);
      int slash = experience.IndexOf('/');
      widest = Mathf.Max(widest, slash >= 0 ? slash : experience.Length);
      if (slash >= 0) widestNext = Mathf.Max(widestNext, experience.Length - slash - 1);
    }
    for (int i = 0; i < s_infoPanelOverviewLines.Count; i++)
    {
      string line = s_infoPanelOverviewLines[i];
      int dash = line != null ? line.IndexOf(" - ", System.StringComparison.Ordinal) : -1;
      if (dash < 0) continue;
      string experience = line.Substring(dash + 3);
      int slash = experience.IndexOf('/');
      string current = slash >= 0 ? experience.Substring(0, slash) : experience;
      string rest = slash >= 0 ? "/" + experience.Substring(slash + 1).PadLeft(widestNext) : string.Empty;
      s_infoPanelOverviewLines[i] = line.Substring(0, dash + 3) + current.PadLeft(widest) + rest;
    }
  }

  private static void AddInfoPanelLine(string text, Color32 color)
  {
    s_infoPanelOverviewLines.Add(text);
    s_infoPanelOverviewColors.Add(color);
  }

  private static string FormatInfoPanelSkillLine(string className, int[] levels, int earnedExperience)
  {
    // Same experience as GetChampionSkillRank: hidden starting levels
    // (n >= 1 -> 250 * 2^(n-1) XP) plus earned experience.
    long experience = earnedExperience;
    if (levels != null)
      for (int i = 0; i < levels.Length; i++)
        if (levels[i] > 0)
          experience += 250L << (System.Math.Min(levels[i], 15) - 1);

    int level = GetChampionSkillRank(levels, earnedExperience);
    string text = className.PadRight(7) + " " + level.ToString().PadLeft(2)
        + " - " + FormatInfoPanelNumber(experience);
    if (level < 15)
      text += "/" + FormatInfoPanelNumber(500L << level);
    return text;
  }

  private static string FormatInfoPanelNumber(long value)
  {
    // German thousand separator: 8.192.000.
    return value.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture)
        .Replace(',', '.');
  }

  private static void RedrawInfoPanel()
  {
    if (s_infoPanelTexture == null)
    {
      s_infoPanelTexture = new Texture2D(
          InfoPanelWidth, PreviewHeight, TextureFormat.RGBA32, false)
      {
        name = "ViewEditInfoPanel",
        filterMode = FilterMode.Point,
        wrapMode = TextureWrapMode.Clamp,
        hideFlags = HideFlags.HideAndDontSave
      };
    }

    Color32 black = new Color32(0, 0, 0, 255);
    Color32 newest = new Color32(255, 255, 255, 255);
    Color32 older = new Color32(146, 146, 146, 255);
    Color32[] pixels = new Color32[InfoPanelWidth * PreviewHeight];
    for (int i = 0; i < pixels.Length; i++)
      pixels[i] = black;

    // The widest overview line sets the text width; every line starts at the
    // same x so the columns stay aligned, and the block ends a 3 px gap left
    // of the screen (widest fitting line, 28 chars: x 0..166, gap 167..169).
    int maxChars = (InfoPanelWidth - InfoPanelScreenGap + 1) / ChampionSheetGlyphAdvance;
    int widestChars = InfoPanelMinMessageChars;
    foreach (string line in s_infoPanelOverviewLines)
      if (line != null)
        widestChars = Mathf.Max(widestChars, line.Length);
    widestChars = Mathf.Min(widestChars, maxChars);
    int left = InfoPanelWidth - InfoPanelScreenGap - (widestChars * ChampionSheetGlyphAdvance - 1);

    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();
    int top = 3;
    for (int l = 0; l < s_infoPanelOverviewLines.Count; l++)
    {
      string line = s_infoPanelOverviewLines[l];
      if (line == null)
      {
        // Gap between champions, plus room for the next name frame.
        top += InfoPanelChampionGap + 2;
        continue;
      }
      DrawInfoPanelText(pixels, glyphs, left, top, line, s_infoPanelOverviewColors[l]);
      DrawSkillPulse(pixels, glyphs, left, top, l);
      if (l == 0 || s_infoPanelOverviewLines[l - 1] == null)
      {
        // Champion name: white 1 px frame around the name only, 1 px space
        // around the letters (x left-2 .. name end+1, y top-2 .. top+6).
        int frameRight = left + line.Length * ChampionSheetGlyphAdvance;
        for (int x = left - 2; x <= frameRight; x++)
          for (int y = top - 2; y <= top + 6; y++)
          {
            bool edge = x == left - 2 || x == frameRight || y == top - 2 || y == top + 6;
            if (edge && x >= 0 && x < InfoPanelWidth && y >= 0 && y < PreviewHeight)
              pixels[(PreviewHeight - 1 - y) * InfoPanelWidth + x] = newest;
          }
        top += InfoPanelLineHeight + 2;
      }
      else
        top += InfoPanelLineHeight;
    }
    if (s_infoPanelOverviewLines.Count > 0)
      top += InfoPanelChampionGap;

    // Messages below the overview, word-wrapped to the same width.
    List<string> lines = new List<string>();
    List<bool> lineIsNewest = new List<bool>();
    for (int m = 0; m < s_infoPanelMessages.Count; m++)
    {
      bool isNewest = m == s_infoPanelMessages.Count - 1;
      string current = string.Empty;
      string[] words = s_infoPanelMessages[m].ToUpperInvariant()
          .Split(new[] { ' ', '\n', '\r', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
      foreach (string word in words)
      {
        string rest = word;
        while (rest.Length > 0)
        {
          string candidate = current.Length == 0 ? rest : current + " " + rest;
          if (candidate.Length <= widestChars)
          {
            current = candidate;
            rest = string.Empty;
          }
          else if (current.Length > 0)
          {
            lines.Add(current);
            lineIsNewest.Add(isNewest);
            current = string.Empty;
          }
          else
          {
            lines.Add(rest.Substring(0, widestChars));
            lineIsNewest.Add(isNewest);
            rest = rest.Substring(widestChars);
          }
        }
      }
      if (current.Length > 0)
      {
        lines.Add(current);
        lineIsNewest.Add(isNewest);
      }
    }

    int freeLines = Mathf.Max(0, (PreviewHeight - top) / InfoPanelLineHeight);
    int first = Mathf.Max(0, lines.Count - freeLines);
    for (int l = first; l < lines.Count; l++)
    {
      DrawInfoPanelText(pixels, glyphs, left, top, lines[l], lineIsNewest[l] ? newest : older);
      top += InfoPanelLineHeight;
    }

    s_infoPanelTexture.SetPixels32(pixels);
    s_infoPanelTexture.Apply(false);
    if (s_infoPanelImage != null)
    {
      // Force a reference change so the RawImage picks up the new pixels.
      s_infoPanelImage.texture = Texture2D.whiteTexture;
      s_infoPanelImage.texture = s_infoPanelTexture;
      Canvas.ForceUpdateCanvases();
    }
    RepaintGameViews();
  }

  // 5x5 sheet font, 6 px advance, top-left origin; unknown characters as '?'.
  private static void DrawInfoPanelText(
      Color32[] pixels, Dictionary<char, Color32[]> glyphs,
      int left, int top, string text, Color32 ink)
  {
    for (int c = 0; c < text.Length; c++)
    {
      char ch = text[c];
      if (ch == ' ')
        continue;
      if (!glyphs.TryGetValue(ch, out Color32[] glyph))
        glyphs.TryGetValue('?', out glyph);
      if (glyph == null)
        continue;
      int glyphLeft = left + c * ChampionSheetGlyphAdvance;
      for (int gy = 0; gy < ChampionSheetGlyphHeight; gy++)
        for (int gx = 0; gx < ChampionSheetGlyphWidth; gx++)
        {
          if (glyph[gy * ChampionSheetGlyphWidth + gx].r != 182)
            continue;
          int x = glyphLeft + gx;
          int y = PreviewHeight - 1 - (top + gy);
          if (x >= 0 && x < InfoPanelWidth && y >= 0 && y < PreviewHeight)
            pixels[y * InfoPanelWidth + x] = ink;
        }
    }
  }


  private void EnsureEditModePreviewTexture()
  {
    if (editModePreviewTexture != null
        && editModePreviewTexture.width == PreviewWidth
        && editModePreviewTexture.height == PreviewHeight)
    {
      return;
    }

    if (editModePreviewTexture != null)
      Object.DestroyImmediate(editModePreviewTexture);

    editModePreviewTexture = new Texture2D(
        PreviewWidth,
        PreviewHeight,
        TextureFormat.RGBA32,
        false)
    {
      name = "ViewportLayoutEditModePreview",
      filterMode = FilterMode.Point,
      wrapMode = TextureWrapMode.Clamp,
      hideFlags = HideFlags.HideAndDontSave
    };
  }

  // Diagnostic only: show the width that the V17 compositor actually blitted.
  // Do not infer width from an editor placeholder or a mirrored source sprite.
  private bool TryGetV17ActuallyDrawnWidth(string family, out int width)
  {
    width = 0;
    if (string.IsNullOrEmpty(family))
      return false;

    string prefix = family + "  ";
    for (int i = v17DrawnWalls.Count - 1; i >= 0; i--)
    {
      string entry = v17DrawnWalls[i];
      if (!entry.StartsWith(prefix, System.StringComparison.Ordinal))
        continue;
      int marker = entry.LastIndexOf(" W=", System.StringComparison.Ordinal);
      if (marker < 0)
        continue;
      if (int.TryParse(entry.Substring(marker + 3), out int drawnWidth)
          && drawnWidth > 0)
      {
        width = drawnWidth;
        return true;
      }
    }
    return false;
  }

  private void ComposeEditModePreview()
  {
    // Magic Vision: compose first as if the front wall were missing.
    Color32[] behindFrontWall = RenderBehindFrontWallForMagicVision();

    SyncViewEditCalibrationToPose();
    dosCurrentOrnamentFailures.Clear();
    dosCurrentOrnamentGeometry = "";
    renderedDosWallOrnaments.Clear();
    System.Array.Clear(wallSwitchHits, 0, wallSwitchHits.Length);
    renderedDosMonsterRows.Clear();
    renderedMonsterCloudAnchors.Clear();
    doorwayMonsterPixels.Clear();
    System.Array.Clear(paintedMonsterDepths, 0, paintedMonsterDepths.Length);
    System.Array.Clear(f1MonsterHitPixels, 0, f1MonsterHitPixels.Length);
    renderedDosFloorRows.Clear();
    renderedDosDoorFrameRows.Clear();
    renderedDoorButtonF1 = false;
    renderedDoorButtonF2 = false;
    renderedDoorButtonF3 = false;
    dosFloorPixelTrace.Clear();
    dosMonsterPreviewStatus = "M4: dungeon composition has not reached the monster pass";
    renderedDosLevel = previewDungeonLevel;
    renderedDosX = previewX;
    renderedDosY = previewY;
    renderedDosFacing = previewFacing;
    renderedDosComposed = true;
    v17DrawnWalls.Clear();
    if (!previewDisableAllWalls)
      coveredOuterD2Walls.Clear();
    System.Array.Clear(paintedWallDepths, 0, paintedWallDepths.Length);
    System.Array.Clear(paintedLateralDoorDepths, 0, paintedLateralDoorDepths.Length);
    EnsureEditModePreviewTexture();
    if (editModePreviewTexture == null)
      return;

    if (ComposeTheEnd()) return;

    Color32 background = DungeonViewportLightPalettes[0][0];
    Color32[] pixels = new Color32[PreviewWidth * PreviewHeight];
    for (int i = 0; i < pixels.Length; i++)
      pixels[i] = background;

    teleportHazeVisible = false;

    // Character Sheet mode is a completely separate UI renderer.
    // Once a Champion Mirror click has selected a champion, do NOT compose
    // dungeon geometry, walls, doors, ornaments, Champion Mirrors, lighting,
    // or pose text underneath it. The mirror renderer only supplies the click
    // target; the Character Sheet owns this frame from this point onward.
    if (championSheetVisible)
    {
      EnsureOpenCharacterSheetHasPartySlot1();
      if (championSheetVisible)
      {
        ComposeCharacterSheetModePreview(pixels);
        PaintResurrectedChampionStatus(pixels, inventoryOpen: true);
        DrawPreviewHeldItemName(pixels);
        DrawDosMessageArea(pixels);
        PaintGameFrozen(pixels);
        editModePreviewTexture.SetPixels32(pixels);
        editModePreviewTexture.Apply(false);
        return;
      }
    }

    // Temporary pose for visibility/mirror only — never write the layout asset.
    DungeonMap poseMap = TryGetPreviewPoseMap();
    bool viewport17WallAuthorityActive = IsViewport17WallAuthorityActive();
    Viewport17Inspection viewport17Inspection = default;
    List<Viewport17RenderCommand> viewport17FinalWallCommands = null;
    if (viewport17WallAuthorityActive)
    {
      viewport17Inspection = BuildViewport17Inspection();
      viewport17FinalWallCommands =
          BuildViewport17FinalDrawCommands(viewport17Inspection);
      // Keep ViewEdit Enabled/X/Y/Mirror on the same values this compose
      // is about to blit, including FrontF3 L/R strips.
      ApplyViewport17LiveDrawToResolvedWalls();
      ApplyTemporaryNormalWallPreviewOverrides();
    }

    bool side2OrnamentsDrawn = false;
    if (layout != null && layout.Pieces != null)
    {
      // Draw normal walls by physical depth (far -> near) without changing
      // layout.Pieces itself. Non-wall pieces keep their original slots/order.
      List<ViewportPiece> orderedNormalWalls = new List<ViewportPiece>();
      bool hasLiveFrontF3Card = false;
      for (int i = 0; i < layout.Pieces.Count; i++)
      {
        ViewportPiece candidate = layout.Pieces[i];
        if (candidate != null && candidate.Name == "FrontF3")
          hasLiveFrontF3Card = true;
        if (IsNormalWallPiece(candidate))
          orderedNormalWalls.Add(candidate);
      }

      orderedNormalWalls.Sort(
          (a, b) => GetNormalWallRenderDepth(b).CompareTo(
              GetNormalWallRenderDepth(a)));

      int nextNormalWall = 0;
      bool viewport17NativeD3Drawn = false;
      bool viewport17D3LateralFramesDrawn = false;
      bool viewport17NativeD2Drawn = false;
      bool f2LateralDoorPanelsDrawn = false;
      bool f1LateralDoorPanelsDrawn = false;
      bool viewport17NativeD1Drawn = false;
      // Draw the S1 floor plate once, immediately before the first near wall.
      // This is not conditional on any wall's Enabled setting.
      bool stairsDepth2Drawn = false;
      bool stairsRightSideDrawn = false;
      bool stairsLeftSideDrawn = false;
      for (int i = 0; i < layout.Pieces.Count; i++)
      {
        ViewportPiece piece = layout.Pieces[i];
        if (IsNormalWallPiece(piece))
          piece = orderedNormalWalls[nextNormalWall++];

        // Finish the far wall layer after its outer side faces (LeftD3/RightD3),
        // before any nearer wall or floor plate can occlude the lateral door.
        if (viewport17NativeD3Drawn && !viewport17D3LateralFramesDrawn
            && IsNormalWallPiece(piece) && GetNormalWallRenderDepth(piece) < 3)
        {
          BlitDosF3LateralDoors(pixels);
          viewport17D3LateralFramesDrawn = true;
        }

        // D23A: finish the F2 lateral door layer before any nearer wall.
        // The actual nearer wall artwork occludes the panel, including X/Y drafts.
        if (!f2LateralDoorPanelsDrawn && IsNormalWallPiece(piece)
            && GetNormalWallRenderDepth(piece) < 2)
        {
          BlitDosDoorPanels(pixels, lateralDepth: 2);
          f2LateralDoorPanelsDrawn = true;
        }

        // F1 side panels belong behind the D0 wall bands.
        if (!f1LateralDoorPanelsDrawn && IsNormalWallPiece(piece)
            && GetNormalWallRenderDepth(piece) < 1)
        {
          BlitDosDoorPanels(pixels, lateralDepth: 1);
          f1LateralDoorPanelsDrawn = true;
        }

        // D24X: complete the D2 stair layer here only if the native D2 pass
        // has not already drawn it before its center wall.
        if (!stairsDepth2Drawn && IsNormalWallPiece(piece)
            && GetNormalWallRenderDepth(piece) < 2)
        {
          stairsDepth2Drawn = true;
          DrawStairProjections(pixels, StairProjectionPhase.Far);
        }

        if (previewDisableAllWalls
            && piece != null
            && !IsDisableWallsKeeper(piece)
            && (!previewEnabledOverrideByPiece.TryGetValue(
                    piece, out bool manuallyEnabledAfterDisable)
                || !manuallyEnabledAfterDisable))
        {
          continue;
        }

        // V17 F3 cutover: draw the original DOS D3 L/C/R artwork once, at
        // the far-wall point in painter order, before any nearer wall can
        // cover it.  The legacy 141x49 FrontF3 composite and the old F3
        // side placements are suppressed below.
        if (viewport17WallAuthorityActive
            && !viewport17NativeD3Drawn
            && piece != null
            && IsNormalWallPiece(piece))
        {
          viewport17NativeD3Drawn = true;
          BlitViewport17NativeD3Walls(
              pixels, viewport17Inspection, viewport17FinalWallCommands);
        }

        if (viewport17WallAuthorityActive
            && piece != null
            && (IsWallF3LeftPiece(piece)
                || IsFrontWallF3Card(piece)
                || IsWallF3RightPiece(piece)))
        {
          continue;
        }


        // V17 F2 cutover: wait until painter order reaches depth 2, then draw
        // the original DOS D2 L/C/R artwork once. This preserves all depth-3
        // drawing behind it and all F1/F0 drawing in front of it.
        if (viewport17WallAuthorityActive
            && !viewport17NativeD2Drawn
            && piece != null
            && IsNormalWallPiece(piece)
            && GetNormalWallRenderDepth(piece) == 2)
        {
          viewport17NativeD2Drawn = true;
          BlitViewport17NativeD2Walls(
              pixels, viewport17Inspection, viewport17FinalWallCommands,
              suppressCenter: IsStairsDownS1LeftVisible(),
              drawSideStairs: !stairsDepth2Drawn);
          stairsDepth2Drawn = true;
          // S2 wall faces are behind the same-depth door jambs and nearer geometry.
          // Use the ordinary DOS ornament renderer, never a family-specific overlay.
          BlitStrictDosWallOrnaments(pixels, side2Only: true);
          side2OrnamentsDrawn = true;
          if (TryGetFrontDoorCell(2, out Viewport17Cell f2Door))
            BlitDosDoorTopFrameAtDepth(pixels, 2, f2Door);
        }

        if (viewport17WallAuthorityActive
            && piece != null
            && (IsWallF2LeftPiece(piece)
                || IsFrontWallF2Card(piece)
                || IsWallF2RightPiece(piece)))
        {
          continue;
        }


        // V17 F1 cutover: draw the original DOS D1 L/C/R artwork once when
        // painter order reaches depth 1.  This replaces the old 224x111
        // screenshot composite and the pose-specific (5,2) RAW160 test.
        if (viewport17WallAuthorityActive
            && !viewport17NativeD1Drawn
            && piece != null
            && IsNormalWallPiece(piece)
            && GetNormalWallRenderDepth(piece) == 1)
        {
          viewport17NativeD1Drawn = true;
          BlitViewport17NativeD1Walls(
              pixels, viewport17Inspection, viewport17FinalWallCommands);
          if (TryGetFrontDoorCell(1, out Viewport17Cell f1Door))
            BlitDosDoorTopFrameAtDepth(pixels, 1, f1Door);
        }

        if (viewport17WallAuthorityActive
            && piece != null
            && (IsWallF1LeftPiece(piece)
                || IsFrontWallF1Card(piece)
                || IsWallF1RightPiece(piece)))
        {
          continue;
        }

        if (hasLiveFrontF3Card
            && piece != null
            && piece.Name == "Front Wall F3")
        {
          continue;
        }

        bool viewport17NormalWall =
            viewport17WallAuthorityActive && IsNormalWallPiece(piece);
        bool viewport17Selected =
            viewport17NormalWall
            && IsViewport17NormalWallSelected(
                piece, viewport17FinalWallCommands);
        bool viewport17EffectiveSelected = viewport17Selected;
        if (viewport17NormalWall
            && previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool manualViewport17Enabled))
        {
          // V17 remains the automatic default, but ViewEdit may temporarily
          // force any individual wall image ON or OFF for this stationary pose.
          viewport17EffectiveSelected = manualViewport17Enabled;
        }
        bool shouldDraw = viewport17NormalWall
            ? viewport17EffectiveSelected
            : ShouldDrawPieceAtPreviewPose(piece);
        bool manualNormalWallEnabledForDraw =
            !viewport17NormalWall
            && IsNormalWallPiece(piece)
            && previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool manualWallEnabledForDraw)
            && manualWallEnabledForDraw;

        // The D1-left stair projection replaces the near-left F0 wall.
        // Also suppress the more distant LeftF2 contribution in this slot;
        // otherwise the ordinary wall can remain visible behind the stairs.
        if ((IsWallF0LeftPiece(piece) || IsWallF2LeftPiece(piece)
                || IsFrontWallF2Card(piece)
                || FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic))
            && IsStairsDownS1LeftVisible())
          continue;
        if (IsWallF2RightPiece(piece)
            && IsStairsDownRightD1ForCurrentPose())
          continue;

        if (viewport17NormalWall)
        {
          // FINAL DRAW FROM VIEWPORT-17 is the automatic visibility default.
          // A ViewEdit Enabled click may temporarily override that one image
          // so the user can inspect exactly what each wall contributes.
          if (!viewport17EffectiveSelected)
            continue;
        }
        else if (!shouldDraw
            && !manualNormalWallEnabledForDraw)
        {
          continue;
        }


        if (piece.Graphic == DungeonGraphicType.MovementArrows)
          continue;

        // Structural stairs replacement: a down-stairs tile in the D1-right
        // relative cell owns the screen slot normally occupied by RightF0.
        // Draw the stairs wall here, at the exact point where RightF0 would
        // have been rendered, and skip the ordinary wall. This makes stairs
        // part of wall geometry instead of a late overlay exception.



        // Generic stairs-down rule: a down-stair in the near-center relative
        // cell occupies the FrontF2 band, so do not draw FrontF2 here.
        if (IsViewport17NearCenterStairsDown()
            && (IsFrontWallF2Card(piece)
                || FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic)))
        {
          continue;
        }

        // CUTOVER: render transient geometry assembly for normal walls.
        bool mirror = GetPreviewMirror(piece, poseMap);
        // ViewEdit Mirror remains a temporary manual test for every normal wall,
        // including F2/F3 pieces that are not in the current cutover resolver.
        if (previewMirrorOverrideByPiece.TryGetValue(piece, out bool manualPreviewMirror))
          mirror = manualPreviewMirror;
        DungeonGraphicType drawGraphic = piece.Graphic;
        int resolvedX = piece.EffectiveX;
        int resolvedY = piece.EffectiveY;
        int resolvedF1Width =
            StraightF1WallLogic.NormalizeFrontWallF1Width(
                piece.FrontWallF1Width);

        if (TryGetResolvedNormalWallState(
                piece,
                out ResolvedNormalWallState resolvedWall))
        {

          bool resolvedEnabled = viewport17NormalWall
              ? viewport17EffectiveSelected
              : resolvedWall.Enabled;

          if (!viewport17NormalWall)
          {
            if (previewEnabledOverrideByPiece.TryGetValue(
                    piece, out bool manualNormalWallEnabled))
            {
              resolvedEnabled = manualNormalWallEnabled;
            }
            else if (IsFrontWallF1Card(piece)
                && TryGetFrontF1PreviewEnabledOverride(
                    out bool frontF1EnabledOverride))
            {
              resolvedEnabled = frontF1EnabledOverride;
            }
          }

          if (!resolvedEnabled)
            continue;

          // Geometry supplies the normal orientation. A ViewEdit-only checkbox
          // override may temporarily replace it until the preview pose changes.
          mirror = resolvedWall.Mirror;
          if (previewMirrorOverrideByPiece.TryGetValue(piece, out bool previewMirror))
            mirror = previewMirror;
          drawGraphic = resolvedWall.Graphic;
          if (previewGraphicOverrideByPiece.TryGetValue(
                  piece, out DungeonGraphicType previewGraphic))
            drawGraphic = previewGraphic;
          if (!IsWallF0LeftPiece(piece) && !IsWallF0RightPiece(piece)
              && !IsWallF1LeftPiece(piece) && !IsWallF1RightPiece(piece)
              && !IsWallF2LeftPiece(piece) && !IsWallF2RightPiece(piece)
              && !IsWallF3LeftPiece(piece) && !IsWallF3RightPiece(piece))
          {
            resolvedX = resolvedWall.X;
            resolvedY = resolvedWall.Y;
            if (previewPositionOverrideByPiece.TryGetValue(piece, out Vector2Int previewPosition))
            {
              resolvedX = previewPosition.x;
              resolvedY = previewPosition.y;
            }
          }
          resolvedF1Width = resolvedWall.FrontF1Width;
        }

        if (IsFrontWallF1Card(piece)
            && previewFrontF1WidthOverrideByPiece.TryGetValue(
                piece, out int manualFrontF1Width))
        {
          resolvedF1Width =
              StraightF1WallLogic.NormalizeFrontWallF1Width(
                  manualFrontF1Width);
        }

        // Side-wall dest is override else that piece's canonical Ref.
        // Mirror flips source pixels only; it never changes X/Y.
        // V17 owns F0 dest/mirror from live overlay; do not apply the
        // canonical edge-of-map geometry restriction.
        ResolvedNormalWallState liveF0 = default;
        if (viewport17WallAuthorityActive
            && (IsWallF0LeftPiece(piece) || IsWallF0RightPiece(piece))
            && TryGetResolvedNormalWallState(piece, out liveF0))
        {
          resolvedX = liveF0.X;
          resolvedY = liveF0.Y;
          if (previewPositionOverrideByPiece.TryGetValue(
                  piece, out Vector2Int f0Override))
          {
            resolvedX = f0Override.x;
            resolvedY = f0Override.y;
          }
          if (!previewMirrorOverrideByPiece.ContainsKey(piece))
            mirror = liveF0.Mirror;
        }
        else if (IsWallF0LeftPiece(piece) || IsWallF0RightPiece(piece)
            || IsWallF1LeftPiece(piece) || IsWallF1RightPiece(piece)
            || IsWallF2LeftPiece(piece) || IsWallF2RightPiece(piece)
            || IsWallF3LeftPiece(piece) || IsWallF3RightPiece(piece))
        {
          if (previewPositionOverrideByPiece.TryGetValue(
                  piece, out Vector2Int sideWallOverride))
          {
            resolvedX = sideWallOverride.x;
            resolvedY = sideWallOverride.y;
          }
          else if (TryGetCanonicalReferenceXY(
                       piece.Name, out int sideRefX, out int sideRefY)
                   || (TryGetSideWallCanonicalName(piece, out string sideCanonicalName)
                       && TryGetCanonicalReferenceXY(
                           sideCanonicalName, out sideRefX, out sideRefY)))
          {
            resolvedX = sideRefX;
            resolvedY = DisplayYToUnityY(
                sideRefY, GetPieceHeightForEditorY(piece));
          }

          if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          {
            mirror = GetSideWallMirrorFromPose();
          }
        }

        // Temporary ViewEdit tests always win over canonical / pose
        // mirror for this stationary preview.
        if (!viewport17NormalWall
            && previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool livePreviewEnabled)
            && IsNormalWallPiece(piece)
            && !livePreviewEnabled)
        {
          continue;
        }
        if (IsFrontWallF1Card(piece)
            && TryGetFrontF1PreviewMirrorOverride(
                piece, out bool frontF1PreviewMirror))
        {
          mirror = frontF1PreviewMirror;
        }
        else if (previewMirrorOverrideByPiece.TryGetValue(
                piece, out bool livePreviewMirror))
        {
          mirror = livePreviewMirror;
        }
        if (IsFrontWallF1Card(piece)
            && TryGetFrontF1PreviewPositionOverride(
                piece, out Vector2Int frontF1PreviewPosition))
        {
          resolvedX = frontF1PreviewPosition.x;
          resolvedY = frontF1PreviewPosition.y;
        }
        else if (previewPositionOverrideByPiece.TryGetValue(
                piece, out Vector2Int livePreviewPosition))
        {
          resolvedX = livePreviewPosition.x;
          resolvedY = livePreviewPosition.y;
        }
        if (IsFrontWallF1Card(piece)
            && TryGetFrontF1PreviewWidthOverride(
                piece, out int livePreviewWidth))
        {
          resolvedF1Width = livePreviewWidth;
        }

        // LeftS3 / RightS3 use handed-source mirroring.  The ViewEdit Mirror
        // checkbox is read directly here so no later resolver can replace it.
        // LeftS3 Mirror ON = mirror the RIGHT S3 source and blit it at the
        // LEFT S3 destination (normally X=0).  X/Y never swap sides.
        if (piece.Name == "LeftS3" || piece.Name == "RightS3")
        {
          bool handedMirror = mirror;
          if (previewMirrorOverrideByPiece.TryGetValue(
                  piece, out bool manualS3Mirror))
          {
            handedMirror = manualS3Mirror;
          }

          Texture2D wallS3Texture;
          if (piece.Name == "LeftS3")
          {
            wallS3Texture = handedMirror
                ? GetRight2STexture()
                : graphics.GetTexture(DungeonGraphicType.Left2S);
          }
          else
          {
            wallS3Texture = handedMirror
                ? graphics.GetTexture(DungeonGraphicType.Left2S)
                : GetRight2STexture();
          }

          if (wallS3Texture == null)
            continue;

          BlitPieceIntoPreview(
              pixels,
              wallS3Texture,
              resolvedX,
              resolvedY,
              handedMirror, paintedWallDepths, 3, paintedLateralDoorDepths);
          RecordV17DrawnWall(piece.Name, resolvedX, resolvedY, wallS3Texture.width);
          continue;
        }

        // Native-only fallback for FrontF1 when Viewport-17 authority is OFF.
        // The production V17 path above already draws D1 L/R/C separately.
        if (StraightF1WallLogic.IsStraightF1FrontGraphic(piece.Graphic))
        {
          Texture2D f1Texture = GetReadableNativeFrontF1Texture();
          if (f1Texture == null)
            continue;

          BlitPieceIntoPreview(
              pixels,
              f1Texture,
              resolvedX,
              resolvedY,
              mirror, paintedWallDepths, GetNormalWallRenderDepth(piece));
          continue;
        }

        // Native-only fallback for FrontF2 when Viewport-17 authority is OFF.
        // The production V17 path above already draws D2 L/R/C separately.
        if (FrontWallF2Logic.IsFrontWallF2Graphic(piece.Graphic))
        {
          Texture2D f2Texture = GetReadableNativeFrontF2Texture();
          if (f2Texture == null)
            continue;

          BlitPieceIntoPreview(
              pixels,
              f2Texture,
              resolvedX,
              resolvedY,
              mirror, paintedWallDepths, GetNormalWallRenderDepth(piece));
          continue;
        }

        if (IsWallF0LeftPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF0R;
        else if (IsWallF0RightPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF0L;
        else if (IsWallF1LeftPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF1R;
        else if (IsWallF1RightPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF1L;
        else if (IsWallF2LeftPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF2R;
        else if (IsWallF2RightPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF2L;
        else if (IsWallF3LeftPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF3R;
        else if (IsWallF3RightPiece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallF3L;
        // D3 uses the same handed-source mirror rule as every other left/right
        // wall pair: Mirror ON selects the opposite-side bitmap and then
        // horizontally mirrors it in place. Destination X/Y are unchanged.
        else if (IsLeftD3Piece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallD3R2;
        else if (IsRightD3Piece(piece) && mirror)
          drawGraphic = DungeonGraphicType.WallD3L2;


        Texture2D texture = graphics.GetTexture(drawGraphic);

        if (texture == null)
          continue;

        // Owner 2027-01-01 (DOS capture, 4,16 East): where the far-outer wall
        // is already drawn at X=0, LeftD3 must not paint over it. Ticking
        // LeftD3 Set by hand still draws it. The row stays listed.
        if (viewport17WallAuthorityActive && !previewDisableAllWalls
            && IsLeftD3Piece(piece)
            && HasViewport17OuterD3Wall(viewport17Inspection, -1)
            && !(TryGetPreviewEnabledOverrideForPieceOrFamily(piece, out bool showLeftD3)
                && showLeftD3))
        {
          RecordV17DrawnWall("LeftD3", resolvedX, resolvedY, texture.width);
          continue;
        }

        if (D3R2NarrowWidthTest.ShouldReplace(piece.Graphic))
        {
          // No coordinate-specific (0,5) North RightD3 draw. Use the same
          // resolved V17/manual destination and mirror as every other D3 wall.
          BlitPieceIntoPreview(
              pixels,
              texture,
              resolvedX,
              resolvedY,
              mirror, paintedWallDepths, GetNormalWallRenderDepth(piece));
          if (IsLeftD3Piece(piece) || IsRightD3Piece(piece))
            RecordV17DrawnWall(IsLeftD3Piece(piece) ? "LeftD3" : "RightD3", resolvedX, resolvedY, texture.width);

          continue;
        }

        if (StraightF1WallLogic.IsFloorOrCeilingGraphic(piece.Graphic))
        {
          StraightF1WallLogic.BlitViewportComponentToBuffer(
              texture,
              pixels,
              PreviewWidth,
              PreviewHeight,
              piece.EffectiveX,
              piece.EffectiveY,
              mirror);
          continue;
        }


        // S2 stairs sit behind the near right wall at the calibration pose.
        // Draw once immediately before RightF0, so RightF0 masks the stair
        // artwork naturally. Never redraw S2 in the post-wall feature pass.
        // The left S1 stairs are masked by LeftF0 in the same way.
        if (!stairsLeftSideDrawn && IsWallF0LeftPiece(piece))
        {
          stairsLeftSideDrawn = true;
          DrawSideStairs(pixels, 1, false);
        }

        if (!stairsRightSideDrawn && IsWallF0RightPiece(piece))
        {
          stairsRightSideDrawn = true;
          DrawStairProjections(pixels, StairProjectionPhase.BeforeRightWall);
        }

        BlitPieceIntoPreview(
            pixels,
            texture,
            resolvedX,
            resolvedY,
            mirror, paintedWallDepths, GetNormalWallRenderDepth(piece));
        if (IsLeftD3Piece(piece) || IsRightD3Piece(piece))
          RecordV17DrawnWall(IsLeftD3Piece(piece) ? "LeftD3" : "RightD3", resolvedX, resolvedY, texture.width);

        if (piece.Graphic == DungeonGraphicType.FrontWallF3)
        {
          ClearFrontWallOverflowIntoUi(
              pixels,
              piece.EffectiveY,
              texture.height);
        }
      }


      // If there were no nearer wall cards, the D2 projection still needs
      // its single draw. This is the same renderer, not fallback artwork.
      if (!stairsDepth2Drawn)
        DrawStairProjections(pixels, StairProjectionPhase.Far);

      // Complete the D3 layer even if no nearer wall cards exist.
      if (viewport17NativeD3Drawn && !viewport17D3LateralFramesDrawn)
        BlitDosF3LateralDoors(pixels);

      // If the layout has no nearer wall cards, complete the F2 layer here.
      if (!f2LateralDoorPanelsDrawn)
        BlitDosDoorPanels(pixels, lateralDepth: 2);

      if (!f1LateralDoorPanelsDrawn)
        BlitDosDoorPanels(pixels, lateralDepth: 1);

      if (!stairsRightSideDrawn)
        DrawStairProjections(pixels, StairProjectionPhase.BeforeRightWall);
      if (!stairsLeftSideDrawn)
        DrawSideStairs(pixels, 1, false);

      // The right S1 slot is resolved with the wall geometry above, and its
      // exact 32x91 source is emitted here as the last right-wall contribution.
      // This is inside the normal wall pass, not a post-wall feature overlay.
      DrawStairProjections(pixels, StairProjectionPhase.RightWallReplacement);
    }

    // Native D3 L/C/R is drawn in the normal far-to-near wall pass.


    // Near stair artwork includes calibrated wall replacement crops. Keep
    // their established composition order until DOS layer comparisons pass.
    BlitHandTickedOuterWalls(pixels);
    DrawStairProjections(pixels, StairProjectionPhase.Near);
    DrawStairProjections(pixels, StairProjectionPhase.NearAfterPads);
    BlitDosOccupiedDoorWall(pixels);

    // All floor artwork is composed after structural walls.
    BlitNearFloorPits(pixels);
    BlitPressurePadF1IntoPreview(pixels);
    BlitPressurePadF2IntoPreview(pixels);
    BlitPressurePadF3IntoPreview(pixels);
    BlitPressurePadF3SideIntoPreview(pixels);
    BlitPressurePadS1IntoPreview(pixels);
    BlitPressurePadF1LateralIntoPreview(pixels);
    BlitMagicFootprintsIntoPreview(pixels);

    // Remaining feature layers retain their established post-map order.
    // S2 wall ornaments already composed at D2 must not be drawn again.
    floorTrace = floorArtworkInspectionKey == null ? null : "Selected item not reached in floor pass.";
    floorTraceAfter = null;
    floorTraceIndices = null;
    BlitPostMapFeaturesAndOrnamentsIntoPreview(pixels, side2OrnamentsDrawn);
    FinishFloorTrace(pixels);
    // Apply the selected original-DM light palette to the completed dungeon
    // scene before any HUD/debug redraws.  This is a pure in-place colour
    // remap of the already composed 224x136 dungeon viewport; it does not
    // resize, crop, move, or blit the framebuffer.
    CaptureDosFloorPixelTrace(pixels);
    ApplyDungeonViewportLightPalette(pixels, previewDungeonLightStage);
    BlitVisibleTeleportHaze(pixels);
    PaintFluxcage(pixels);

    // DIAGNOSTIC: redraw Champion Status Slot 4 once on top of the normal
    // composition, before pose/debug text. Slots 1–3 are not redrawn.
    ViewportPiece championStatusSlot4 =
        FindLayoutPieceByName("Champion Status Slot 4");
    if (championStatusSlot4 != null && graphics != null)
    {
      Texture2D slot4Texture = graphics.GetTexture(
          championStatusSlot4.Graphic != DungeonGraphicType.None
              ? championStatusSlot4.Graphic
              : DungeonGraphicType.ChampionStatusBackground);
      if (slot4Texture != null)
      {
        BlitPieceIntoPreview(
            pixels,
            slot4Texture,
            championStatusSlot4.EffectiveX,
            championStatusSlot4.EffectiveY,
            championStatusSlot4.MirrorHorizontally);
      }
    }

    // Pose/debug line uses the same fixed 5x5 pixel font as the Champion
    // status values. Preserve the established top-down position X=4, Y=174
    // and text format while avoiding DungeonBitmapFont scaling/bearings.
    PaintMagicVisionHole(pixels, behindFrontWall);
    PaintResurrectedChampionStatus(pixels);
    DrawPreviewPosePixelText(pixels);
    DrawDosMessageArea(pixels);
    PaintGameFrozen(pixels);
    editModePreviewTexture.SetPixels32(pixels);
    editModePreviewTexture.Apply(false);
  }

  private void PlacePreviewPursuerOnCurrentLevel(DosMonsterPlacementRow monster, Vector2Int tile, Vector2Int party)
  {
    bool changedTile = monster.level != previewDungeonLevel || monster.x != tile.x || monster.y != tile.y;
    monster.level = previewDungeonLevel;
    monster.x = tile.x;
    monster.y = tile.y;
    monster.facing = GetMonsterStepFacing(party.x - tile.x, party.y - tile.y).ToString();
    monster.nextRestlessPoseTime = 0;
    monster.nextTurnTime = 0;
    monster.lastDetectedParty = party;
    monster.lastFollowedFootstep = 0;
    monster.nextMoveTime = 0;
    if (changedTile)
      PlayMonsterMovementCue(monster);
  }

  private bool ShouldDrawPieceAtPreviewPose(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (previewDisableAllWalls
        && !IsDisableWallsKeeper(piece)
        && (!previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool manuallyEnabledAfterDisable)
            || !manuallyEnabledAfterDisable))
    {
      return false;
    }

    // Normal walls draw only when the current minimap resolver explicitly
    // produced an enabled transient state. Unresolved wall pieces remain off.
    if (IsWallRenderingPiece(piece))
    {
      if (previewEnabledOverrideByPiece.TryGetValue(
              piece, out bool previewEnabled))
      {
        return previewEnabled;
      }

      return piece.Enabled
          && TryGetResolvedNormalWallState(
              piece,
              out ResolvedNormalWallState wallState)
          && wallState.Enabled;
    }

    if (piece.Graphic == DungeonGraphicType.None)
      return false;

    return piece.Enabled;
  }

  private DungeonMap TryGetPreviewPoseMap()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return null;

    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);
    return previewMiniMap;
  }

  /// <summary>
  /// ViewEdit-only manual controls for one V17 native wall image.
  /// Geometry/V17 supplies the default Enabled/Mirror state. While the pose
  /// remains stationary, an explicit checkbox click wins for that image only.
  ///
  /// </summary>
  /// <summary>
  /// Reads a temporary ViewEdit Enabled override by the exact card first, then
  /// by its normal-wall family. The family fallback is important for FrontF2:
  /// its native D2 preview can rebuild/resolve the card while staying on the
  /// same pose, but the user's temporary checkbox state must remain attached to
  /// the visible FrontF2 row until navigation changes the pose.
  /// </summary>
  private bool TryGetPreviewEnabledOverrideForPieceOrFamily(
      ViewportPiece piece, out bool enabled)
  {
    enabled = false;
    if (piece == null)
      return false;

    if (previewEnabledOverrideByPiece.TryGetValue(piece, out enabled))
      return true;

    string family = GetViewport17NormalWallFamily(piece);
    if (string.IsNullOrEmpty(family))
      return false;

    foreach (KeyValuePair<ViewportPiece, bool> entry in previewEnabledOverrideByPiece)
    {
      ViewportPiece overriddenPiece = entry.Key;
      if (overriddenPiece == null)
        continue;

      if (string.Equals(
              GetViewport17NormalWallFamily(overriddenPiece),
              family,
              System.StringComparison.Ordinal))
      {
        enabled = entry.Value;
        return true;
      }
    }

    return false;
  }

  private bool HasPreviewEnabledOverrideForPieceOrFamily(ViewportPiece piece)
  {
    return TryGetPreviewEnabledOverrideForPieceOrFamily(piece, out _);
  }

  private bool PreviewTileIsOpen(int x, int y)
  {
    return previewMiniMap != null
        && previewMiniMap.IsInside(x, y)
        && previewMiniMap.GetTile(x, y).Type != DungeonTileType.Wall;
  }

  private static DungeonFacing OppositePreviewFacing(DungeonFacing facing)
  {
    return facing switch
    {
      DungeonFacing.North => DungeonFacing.South,
      DungeonFacing.East => DungeonFacing.West,
      DungeonFacing.South => DungeonFacing.North,
      DungeonFacing.West => DungeonFacing.East,
      _ => facing
    };
  }

  private bool LoadPreviewFeaturesFromDatabase()
  {
    ClearPreviewOrnamentPlacements();
    if (!File.Exists(DungeonFeaturePlacementsPath))
    {
      LogMissingArtworkCyan("ViewEdit: required ornament placement database missing: "
          + DungeonFeaturePlacementsPath + " (no fallback).");
      return false;
    }

    try
    {
      DungeonFeaturePlacementDatabase database =
          DungeonFeaturePlacementDatabase.LoadFromFile(
              DungeonFeaturePlacementsPath);
      if (database == null || database.ornamentPlacements == null
          || database.ornamentPlacements.Length == 0)
      {
        LogMissingArtworkCyan("ViewEdit: missing or empty ornament placements in "
            + DungeonFeaturePlacementsPath + " (no fallback).");
        return false;
      }

      List<WallOrnamentPlacement> wallOrnaments =
          new List<WallOrnamentPlacement>();
      bool hasLevelRecords = false;
      for (int i = 0; i < database.ornamentPlacements.Length; i++)
      {
        DungeonOrnamentPlacement placement =
            database.ornamentPlacements[i];
        if (placement != null && placement.level == previewDungeonLevel)
          hasLevelRecords = true;
        if (placement == null
            || placement.level != previewDungeonLevel
            || placement.resolved == null
            || string.IsNullOrEmpty(placement.resolved.type))
        {
          continue;
        }

        if (string.Equals(
                placement.domain,
                "Floor",
                System.StringComparison.OrdinalIgnoreCase))
        {
          if (string.Equals(
                  placement.resolved.type,
                  "SquarePressurePad",
                  System.StringComparison.OrdinalIgnoreCase))
          {
            previewPressurePadFloors.Add(PackPreviewTile(
                placement.normalisedX, placement.normalisedY));
          }
          else if (string.Equals(
                  placement.resolved.type,
                  "Puddle",
                  System.StringComparison.OrdinalIgnoreCase))
          {
            previewPuddleFloors.Add(
                PackPreviewTile(
                    placement.normalisedX,
                    placement.normalisedY));
          }
          else if (string.Equals(
                       placement.resolved.type,
                       "Moss",
                       System.StringComparison.OrdinalIgnoreCase))
          {
            previewMossFloors.Add(
                PackPreviewTile(
                    placement.normalisedX,
                    placement.normalisedY));
          }
          continue;
        }

        if (!string.Equals(
                placement.domain,
                "Wall",
                System.StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }

        string wallName = NormaliseFeatureFaceName(
            placement.normalisedFace);
        if (string.IsNullOrEmpty(wallName))
          continue;

        wallOrnaments.Add(
            new WallOrnamentPlacement
            {
              type = NormaliseFeatureTypeName(placement.resolved.type),
              ornamentOrdinal = placement.ornamentOrdinal,
              x = placement.normalisedX,
              y = placement.normalisedY,
              wall = wallName,
              wallTilePlacement = true
            });
      }

      if (!hasLevelRecords)
      {
        LogMissingArtworkCyan("ViewEdit: no ornament placement records for level "
            + previewDungeonLevel + " (no fallback).");
        return false;
      }
      ResolveLeverStates(wallOrnaments);
      ResolveSquareAlcoveSwitches(wallOrnaments);
      previewWallOrnaments = wallOrnaments.ToArray();
      if (previewDungeonLevel == 0 && previewPressurePadFloors.Count == 0)
        LogMissingArtworkCyan("PRESSURE PAD F1: no SquarePressurePad floor ornament in Level 0 feature database");
      return true;
    }
    catch (System.Exception ex)
    {
      ClearPreviewOrnamentPlacements();
      LogMissingArtworkCyan("ViewEdit: ornament placement database load failed (no fallback): "
          + ex.Message);
      return false;
    }
  }

  private static int PackPreviewTile(int x, int y)
  {
    return (y << 8) | (x & 0xFF);
  }

  // While walls are hidden, only features ticked by hand are drawn.
  private readonly HashSet<string> previewShownWhileHidden = new HashSet<string>();

  private bool IsPreviewFeatureEnabled(string key)
  {
    if (previewDisableAllWalls)
      return !string.IsNullOrEmpty(key) && previewShownWhileHidden.Contains(key);
    if (IsAltarInscriptionF1Key(key)) return altarInscriptionSet;
    return string.IsNullOrEmpty(key)
        || !previewDisabledFeatureKeys.Contains(key);
  }

  private void SetPreviewFeatureEnabled(string key, bool enabled)
  {
    if (string.IsNullOrEmpty(key))
      return;
    if (previewDisableAllWalls)
    {
      if (enabled) previewShownWhileHidden.Add(key);
      else previewShownWhileHidden.Remove(key);
      return;
    }
    if (IsAltarInscriptionF1Key(key))
    {
      altarInscriptionSet = enabled;
      return;
    }
    if (enabled)
      previewDisabledFeatureKeys.Remove(key);
    else
      previewDisabledFeatureKeys.Add(key);
  }

  private void ApplyPreviewFeatureRenderOverrides(
      string key,
      ref int x,
      ref int y,
      ref bool mirror)
  {
    if (string.IsNullOrEmpty(key))
      return;

    if (previewFeaturePositionOverrides.TryGetValue(key, out Vector2Int pos))
    {
      x = pos.x;
      y = pos.y;
    }

    if (previewFeatureMirrorOverrides.TryGetValue(key, out bool mirrorOverride))
      mirror = mirrorOverride;
  }




  private static string ShortDirectionLabel(string direction)
  {
    if (string.IsNullOrEmpty(direction))
      return direction;

    switch (direction.Trim().ToLowerInvariant())
    {
      case "north": return "N";
      case "south": return "S";
      case "east":  return "E";
      case "west":  return "W";
      default:      return direction;
    }
  }

  private static string ShortFacingLabel(DungeonFacing facing)
  {
    return ShortDirectionLabel(facing.ToString());
  }

  // Yellow champion and ornament captions use a shared NAME column.
  // Only the longest currently visible name determines where the first
  // separator begins. Keep the whole caption in the existing dynamic width
  // column so Set / X / Y / Apply remain aligned and compact.
  private bool DrawViewEditAlignedYellowCaption(
      GUIStyle style, string caption, bool clickable)
  {
    System.Text.RegularExpressions.Match parts =
        System.Text.RegularExpressions.Regex.Match(caption ?? string.Empty,
            @"^(?<name>.+?) - (?<depth>[FS][123][LR]?) - (?<pos>\d+,\d+ [NSEW])$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    if (!parts.Success)
    {
      float fallbackWidth = GetViewEditItemCaptionWidth(style, caption);
      if (clickable)
        return GUILayout.Button(caption, style, GUILayout.Width(fallbackWidth));
      GUILayout.Label(caption, style, GUILayout.Width(fallbackWidth));
      return false;
    }

    // GetViewEditItemCaptionWidth also resets cached sizes when the pose
    // changes. One repaint resolves rows that preceded a newly-longest name.
    GetViewEditItemCaptionWidth(style, caption);
    string name = parts.Groups["name"].Value;
    string depth = parts.Groups["depth"].Value;
    string position = parts.Groups["pos"].Value;
    float nameWidth = style.CalcSize(new GUIContent(name)).x;
    if (nameWidth > viewEditYellowNameMaxWidth)
    {
      viewEditYellowNameMaxWidth = nameWidth;
      Repaint();
    }
    float separatorWidth = style.CalcSize(new GUIContent(" - ")).x;
    float depthWidth = style.CalcSize(new GUIContent("S3R")).x;
    float positionWidth = style.CalcSize(new GUIContent(position)).x;
    float desiredWidth = viewEditYellowNameMaxWidth + separatorWidth
        + depthWidth + separatorWidth + positionWidth + 4f;
    if (desiredWidth > viewEditItemCaptionMaxWidth)
    {
      viewEditItemCaptionMaxWidth = desiredWidth;
      Repaint();
    }
    float columnWidth = viewEditItemCaptionMaxWidth;
    Rect bounds = GUILayoutUtility.GetRect(columnWidth,
        EditorGUIUtility.singleLineHeight, GUILayout.Width(columnWidth));
    bool clicked = clickable && GUI.Button(bounds, GUIContent.none, GUIStyle.none);
    float x = bounds.x;
    GUI.Label(new Rect(x, bounds.y, viewEditYellowNameMaxWidth, bounds.height), name, style);
    x += viewEditYellowNameMaxWidth;
    GUI.Label(new Rect(x, bounds.y, separatorWidth, bounds.height), " - ", style);
    x += separatorWidth;
    GUI.Label(new Rect(x, bounds.y, depthWidth, bounds.height), depth, style);
    x += depthWidth;
    GUI.Label(new Rect(x, bounds.y, separatorWidth, bounds.height), " - ", style);
    x += separatorWidth;
    GUI.Label(new Rect(x, bounds.y, positionWidth + 4f, bounds.height), position, style);
    return clicked;
  }




  private void DrawReadOnlyFeatureMapFields(int mapX, int mapY)
  {
    // Same minimum width as loose floor items. This left-aligns the feature
    // descriptions and the Enabled column across Champion Mirror, Wood Ring,
    // Slime, and the other ornament rows.
    EditorGUIUtility.labelWidth =
        EditorStyles.label.CalcSize(new GUIContent("X")).x;
    using (new EditorGUI.DisabledScope(true))
    {
      EditorGUILayout.IntField(
          "X", mapX, GUILayout.Width(FloorItemMapCoordFieldWidth));
      EditorGUIUtility.labelWidth =
          EditorStyles.label.CalcSize(new GUIContent("Y")).x;
      EditorGUILayout.IntField(
          "Y", mapY, GUILayout.Width(FloorItemMapCoordFieldWidth));
    }
  }

  private bool DrawFeatureEnabledToggle(bool enabledBefore)
  {
    const string EnabledLabel = "Set";
    const float ToggleBoxWidth = 18f;
    float enabledLabelWidth =
        EditorStyles.label.CalcSize(new GUIContent(EnabledLabel)).x;
    EditorGUIUtility.labelWidth = enabledLabelWidth;

    bool enabledAfter = DrawMouseOnlyToggle(
        EnabledLabel,
        enabledBefore,
        enabledBefore,
        GUILayout.Width(enabledLabelWidth + ToggleBoxWidth),
        GUILayout.ExpandWidth(false));
    NoteContentRight();
    return enabledAfter;
  }


  // Puddle screen calibration uses the same projection anchor as its renderer.
  // X/Y are framebuffer bottom-left coordinates, not dungeon-map coordinates.



  private void DrawFeatureChecklistRow(
      int mapX,
      int mapY,
      string displayName,
      string key,
      Color labelColor)
  {
    EditorGUILayout.BeginHorizontal();

    float savedLabelWidth = EditorGUIUtility.labelWidth;
    DrawReadOnlyFeatureMapFields(mapX, mapY);

    GUIStyle featureStyle = new GUIStyle(EditorStyles.boldLabel);
    featureStyle.normal.textColor = labelColor;
    featureStyle.hover.textColor = labelColor;
    featureStyle.focused.textColor = labelColor;
    GUILayout.Label(
        displayName,
        featureStyle,
        GUILayout.Width(FeatureDescriptionWidth));

    bool enabledBefore = IsPreviewFeatureEnabled(key);
    bool enabledAfter = DrawFeatureEnabledToggle(enabledBefore);

    EditorGUIUtility.labelWidth = savedLabelWidth;
    EditorGUILayout.EndHorizontal();

    if (enabledAfter == enabledBefore)
      return;

    SetPreviewFeatureEnabled(key, enabledAfter);
    previewEnabledChangedThisFrame = true;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private void DrawCurrentPoseFeatureRows()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    DrawWallInscriptionRows();
    DrawStrictDosWallOrnamentRows();

    // Loose-item calibrations from the original Level 0 DUNGEON.DAT.
    DrawFloorItemRows();
    DrawDosNativeMonsterRows();
    DrawTorchDownCalibrationRow();




    float pitAndPortcullisCaptionWidth = GetPitAndPortcullisCaptionWidth();
    DrawDosNativeFloorOrnamentRows(pitAndPortcullisCaptionWidth);
    DrawDosDoorFrameRows(pitAndPortcullisCaptionWidth);

    // Stairs use the renderer's exact projection geometry. The current
    // stairs renderer has an F1 front projection only: the stairs tile must
    // be exactly one cell directly ahead. Do not list stairs merely because
    // they fall somewhere inside the broad ViewEdit neighbourhood/cone.
    DungeonMap.GetForwardOffset(
        previewFacing,
        out int stairsForwardX,
        out int stairsForwardY);

    int visibleStairsX = previewX + stairsForwardX;
    int visibleStairsY = previewY + stairsForwardY;
    if (previewMiniMap.IsInside(visibleStairsX, visibleStairsY))
    {
      DungeonTile visibleStairsTile =
          previewMiniMap.GetTile(visibleStairsX, visibleStairsY);
      if (visibleStairsTile != null
          && visibleStairsTile.TryGetStairsDirection(out bool stairsUp))
      {
        string family = stairsUp ? "StairsUp" : "StairsDown";
        string key = MakePreviewFeatureKey(
            family, visibleStairsX, visibleStairsY, null);

        // Stairs-up tiles are map data, not separate viewport images.
        // Their visible graphics have their own calibration rows below.
        // Keep Stairs Down's independent Show Image control unchanged.
        if (!stairsUp)
        {
          // The F1 image has its own calibration row. Do not duplicate it
          // with the map-only Stairs Down checklist entry.
          if (IsStairsDownF1NeededForCurrentPose())
            DrawStairsDownF1ControlRow();
          else
            DrawStairsDownFeatureChecklistRow(
                visibleStairsX, visibleStairsY, key);
        }
      }
    }

    DrawSideStairsRows();

    if (IsPressurePadF1ReferencePose())
      DrawPressurePadF1CalibrationRow();
    if (IsPressurePadF2ReferencePose())
      DrawPressurePadF2CalibrationRow();
    if (IsPressurePadF3ReferencePose())
      DrawPressurePadF3CalibrationRow();
    // Keep S1 inspectable at the user's reference pose even when the
    // generic floor-feature visibility test does not currently match.
    // This affects ViewEdit only; it does not force the sprite to render.
    if ((previewDungeonLevel == 0 && previewX == 4 && previewY == 10
            && previewFacing == DungeonFacing.East)
        || IsPressurePadS1ReferencePose())
      DrawPressurePadS1CalibrationRow();
    if (IsStairsUpF1Visible())
      DrawStairsUpF1CalibrationRow();
    if (IsStairsUpFrontS1Visible())
      DrawStairsUpFrontS1CalibrationRow();
    if (IsStairsUpFrontS1LeftVisible())
      DrawStairsUpFrontS1LeftCalibrationRow();
    if (IsStairsUpStandingVisible())
    {
      DrawStairsUpS2CalibrationRow(false);
      DrawStairsUpS2CalibrationRow(true);
    }
    if (IsStairsDownStandingVisible())
    {
      DrawStairsLevel0S0CalibrationRow(false);
      DrawStairsLevel0S0CalibrationRow(true);
    }

    // S1 is the D1-right viewport cell: one step forward, one step right.
    // IsStairsDown is the same classification the minimap and wall sampler
    // already use for this cell.
    if (TryGetStairsDownS1Cell(out int stairsS1XMap, out int stairsS1YMap))
      DrawStairsDownS1CalibrationRow(stairsS1XMap, stairsS1YMap);
    // Show the S1-left controls only for a map-defined, enabled stair.
    if (TryGetStairsDownS1LeftCell(out int leftStairsX, out int leftStairsY)
        && IsPreviewFeatureEnabled(MakePreviewFeatureKey(
            "StairsDown", leftStairsX, leftStairsY, null)))
      DrawStairsDownS1LeftCalibrationRow(leftStairsX, leftStairsY);

    // Timing is a global editor setting, so display it after every feature row.
  }
  private void DrawFeatureInspectionCaption(string caption, GUIStyle style, Texture2D source,
      bool mirror, int topClip = 0, int bottomClip = 0, bool opaqueOnly = false, float minimumWidth = 0f)
  {
    float width = Mathf.Max(minimumWidth, GetViewEditItemCaptionWidth(style, caption));
    if (GUILayout.Button(caption, style, GUILayout.Width(width)))
    {
      if (source == null || !source.isReadable)
      { LogMissingArtworkCyan("ViewEdit inspection: missing or unreadable artwork " + caption); return; }
      pendingFeatureArtworkSource = source;
      pendingFeatureArtworkCaption = caption;
      pendingFeatureArtworkMirror = mirror;
      pendingFeatureTopClip = topClip;
      pendingFeatureBottomClip = bottomClip;
      pendingFeatureOpaqueOnly = opaqueOnly;
      Repaint();
    }
  }
  private void CloseFeatureArtworkInspection()
  {
    if (featureArtworkInspection != null) DestroyImmediate(featureArtworkInspection);
    featureArtworkInspection = null;
    featureArtworkInspectionRectValid = false;
  }
  private void ApplyPendingFeatureArtworkInspection()
  {
    if (pendingFeatureArtworkClose || (featureArtworkInspection != null &&
        (featureInspectionLevel != previewDungeonLevel || featureInspectionX != previewX ||
         featureInspectionY != previewY || featureInspectionFacing != previewFacing)))
    { pendingFeatureArtworkClose = false; CloseFeatureArtworkInspection(); }
    if (pendingFeatureArtworkSource == null) return;
    var source = pendingFeatureArtworkSource;
    pendingFeatureArtworkSource = null;
    CloseFeatureArtworkInspection();
    int w = source.width, h = source.height - pendingFeatureTopClip - pendingFeatureBottomClip;
    if (h <= 0) return;
    var art = source.GetPixels32();
    var result = new Color32[w * h];
    for (int y = 0; y < h; y++)
      for (int x = 0; x < w; x++)
      {
        var c = art[(y + pendingFeatureBottomClip) * w + (pendingFeatureArtworkMirror ? w - 1 - x : x)];
        result[y*w+x] = c.a == 0 || (pendingFeatureOpaqueOnly && c.a != 255)
            ? new Color32(0,255,255,255) : new Color32(c.r,c.g,c.b,255);
      }
    featureArtworkInspection = new Texture2D(w,h,TextureFormat.RGBA32,false);
    featureArtworkInspection.hideFlags = HideFlags.HideAndDontSave;
    featureArtworkInspection.filterMode = FilterMode.Point;
    featureArtworkInspection.SetPixels32(result);
    featureArtworkInspection.Apply(false,false);
    featureArtworkCaption = pendingFeatureArtworkCaption;
    featureInspectionLevel = previewDungeonLevel; featureInspectionX = previewX;
    featureInspectionY = previewY; featureInspectionFacing = previewFacing;
  }
  private void DrawFeatureArtworkInspection()
  {
    if (featureArtworkInspection == null) return;
    var t = featureArtworkInspection;
    int zoom = Mathf.Max(1, Mathf.Min(16, 320 / t.width, 180 / t.height));
    const int padding = 8;
    GUILayout.Label(featureArtworkCaption + " | " + t.width + "x" + t.height + " | Before dungeon lighting", EditorStyles.miniLabel);
    Rect r = GUILayoutUtility.GetRect(t.width*zoom+2*padding,t.height*zoom+2*padding,GUILayout.ExpandWidth(false));
    EditorGUI.DrawRect(r, Color.cyan);
    GUI.DrawTexture(new Rect(r.x+padding,r.y+padding,t.width*zoom,t.height*zoom), t, ScaleMode.StretchToFill,false);
    if (Event.current.type == EventType.Repaint)
    { featureArtworkInspectionScreenRect = new Rect(GUIUtility.GUIToScreenPoint(r.position),r.size); featureArtworkInspectionRectValid = true; }
    Event e = Event.current;
    if (e.type != EventType.MouseDown || !r.Contains(e.mousePosition)) return;
    if (e.button == 1) { pendingFeatureArtworkClose = true; e.Use(); Repaint(); }
    else if (e.button == 0)
    {
      CopyInspectionArtwork(t);
      e.Use();
    }
  }
  private void CopyInspectionArtwork(Texture2D texture)
  {
#if UNITY_EDITOR_WIN
    if (CopyFloorInspectionBitmap(texture))
    {
      ShowNotification(new GUIContent("Copied to clipboard"), 2.0);
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Click06.wav"));
    }
    else LogMissingArtworkCyan("ViewEdit artwork inspection: clipboard unavailable.");
#else
    LogMissingArtworkCyan("ViewEdit artwork inspection: Windows bitmap clipboard unavailable.");
#endif
  }

  private bool TryGetRenderedFrontLock(float x, float y, out WallOrnamentPlacement ornament)
  {
    // Share the composed-frame F1 hit test with key insertion.
    foreach (string family in DosWallOrnamentRegistry.Keys)
    {
      if (!family.EndsWith("Lock", System.StringComparison.OrdinalIgnoreCase)
          && !family.EndsWith("Keyhole", System.StringComparison.OrdinalIgnoreCase)) continue;
      if (TryGetRenderedDosFrontOrnamentHit(family, x, y, out ornament)) return true;
    }
    ornament = null;
    return false;
  }

  private void RestoreViewportTextureAndDestroyPreview()
  {
    renderedDosWallOrnaments.Clear();
    RestoreEditModePresentationOverrides();

    if (TryGetViewportRawImage(out RawImage dungeonImage)
        && viewportTextureStolen)
    {
      dungeonImage.texture = savedViewportTexture;
    }

    savedViewportTexture = null;
    viewportTextureStolen = false;
    cachedViewportImage = null;

    if (editModePreviewTexture != null)
    {
      Object.DestroyImmediate(editModePreviewTexture);
      editModePreviewTexture = null;
    }
  }

  private static void RefreshDungeonRenderer()
  {
    if (!Application.isPlaying)
      return;

    DungeonRenderer renderer =
        Object.FindAnyObjectByType<DungeonRenderer>();

    if (renderer == null)
      return;

    renderer.RequestRedraw();
  }

  private static int DrawDelayedIntFieldMaybeRed(
      string label,
      int value,
      bool valueDiffersFromRef,
      bool immediate = false,
      float fieldWidth = ViewEditCoordinateInputWidth)
  {
    Color previousGuiColor = GUI.color;
    Color previousContentColor = GUI.contentColor;
    GUIStyle fieldStyle = EditorStyles.numberField;
    if (valueDiffersFromRef)
    {
      fieldStyle = new GUIStyle(EditorStyles.numberField);
      Color red = Color.red;
      fieldStyle.normal.textColor = red;
      fieldStyle.hover.textColor = red;
      fieldStyle.focused.textColor = red;
      fieldStyle.active.textColor = red;
    }

    EditorGUILayout.LabelField(label, GUILayout.Width(12f));
    int result = immediate
        ? EditorGUILayout.IntField(value, fieldStyle, GUILayout.Width(fieldWidth))
        : EditorGUILayout.DelayedIntField(
            value, fieldStyle, GUILayout.Width(fieldWidth));
    GUI.color = previousGuiColor;
    GUI.contentColor = previousContentColor;
    return result;
  }

  private int GetPieceHeightForEditorY(ViewportPiece piece)
  {
    if (piece == null || graphics == null)
      return 1;


    if (IsFrontWallF1Card(piece))
    {
      Texture2D f1Texture = GetReadableNativeFrontF1Texture();
      if (f1Texture != null && f1Texture.height > 0)
        return f1Texture.height;
    }

    if (IsFrontWallF2Card(piece))
    {
      Texture2D f2Texture = GetReadableNativeFrontF2Texture();
      if (f2Texture != null && f2Texture.height > 0)
        return f2Texture.height;
      return 74;
    }

    if (IsFrontWallF3Card(piece))
    {
      Texture2D f3Texture = GetReadableNativeFrontF3Texture();
      if (f3Texture != null && f3Texture.height > 0)
        return f3Texture.height;
      return 49;
    }

    if (piece.Name == "RightS3")
    {
      Texture2D rightS3Texture = GetRight2STexture();
      if (rightS3Texture != null && rightS3Texture.height > 0)
        return rightS3Texture.height;
    }

    Texture2D texture = graphics.GetTexture(piece.Graphic);
    if (texture == null || texture.height <= 0)
      return 1;

    return texture.height;
  }
}
