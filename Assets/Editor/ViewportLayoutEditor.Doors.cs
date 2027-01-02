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

// Part of ViewportLayoutEditor (partial class). Doors, frames, jambs, buttons, portcullis, door keys.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void LoadPreviewDoorTilesFromMap(DungeonMap map)
  {
    previewDoorTiles.Clear();
    if (map == null)
      throw new System.ArgumentNullException(nameof(map));

    // Works for both the original integer tile_grid and the old tiles JSON.
    for (int y = 0; y < map.Height; y++)
      for (int x = 0; x < map.Width; x++)
      {
        DungeonTile tile = map.GetTile(x, y);
        if (tile != null && tile.SourceType == DungeonSourceTileType.Door)
          previewDoorTiles.Add(new Vector2Int(x, y));
      }
  }

  // D18C: repair only rejected registered native panel imports, never the PNG itself.
  private void RepairDosDoorButtonImport()
  {
    var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(DosDoorButtonF1Path);
    if (texture == null || (texture.isReadable && texture.width == 8 && texture.height == 9)) return;
    var importer = AssetImporter.GetAtPath(DosDoorButtonF1Path) as TextureImporter;
    if (importer == null) return;
    importer.isReadable = true;
    importer.npotScale = TextureImporterNPOTScale.None;
    importer.textureCompression = TextureImporterCompression.Uncompressed;
    importer.mipmapEnabled = false;
    importer.filterMode = FilterMode.Point;
    var standalone = importer.GetPlatformTextureSettings("Standalone");
    if (standalone.overridden)
    {
      standalone.format = TextureImporterFormat.RGBA32;
      importer.SetPlatformTextureSettings(standalone);
    }
    importer.SaveAndReimport();
  }

  private void RepairRegisteredDoorPanelImports()
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.views == null) return;
      var visited = new HashSet<string>(System.StringComparer.Ordinal);
      foreach (var view in root.views)
      {
        if (view == null || string.IsNullOrEmpty(view.path) || !visited.Add(view.path)) continue;
        // Generated distances are not physical PNG sources. Do not repair them.
        var rules = JsonUtility.FromJson<DosDoorArtworkRulesRoot>(File.ReadAllText(DosDoorArtworkRulesPath));
        if (rules == null || rules.rules == null) return;
        DosDoorArtworkRule rule = null;
        foreach (var candidate in rules.rules)
          if (candidate != null && candidate.graphicSet == view.graphicSet &&
              candidate.ornamentOrdinal == view.ornamentOrdinal &&
              (view.ornamentOrdinal == 0 || candidate.level == view.level))
          { rule = candidate; break; }
        if (rule == null || (rule.mode != "NativePerDistance" &&
            !(rule.mode == "ScaledFromF1" && view.depth == 1))) continue;
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(view.path);
        if (texture != null && texture.isReadable && texture.width == view.width && texture.height == view.height)
          continue;
        if (!File.Exists(view.path))
        { ReportDoorArtworkProblem("PNG file not found: " + view.path); continue; }
        // Inspect PNG IHDR without changing the source artwork.
        byte[] bytes = File.ReadAllBytes(view.path);
        if (bytes.Length < 24 || bytes[0] != 137 || bytes[1] != 80 || bytes[2] != 78 || bytes[3] != 71 ||
            bytes[12] != 73 || bytes[13] != 72 || bytes[14] != 68 || bytes[15] != 82)
        { ReportDoorArtworkProblem("invalid PNG header: " + view.path); continue; }
        int w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        int h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        if (w != view.width || h != view.height)
        { ReportDoorArtworkProblem("source PNG dimensions " + w + "x" + h + " differ from registry " + view.width + "x" + view.height + ": " + view.path); continue; }
        var importer = AssetImporter.GetAtPath(view.path) as TextureImporter;
        if (importer == null)
        { ReportDoorArtworkProblem("no TextureImporter: " + view.path); continue; }
        importer.isReadable = true;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.filterMode = FilterMode.Point;
        importer.mipmapEnabled = false;
        importer.maxTextureSize = Mathf.Max(importer.maxTextureSize, Mathf.NextPowerOfTwo(Mathf.Max(w, h)));
        var standalone = importer.GetPlatformTextureSettings("Standalone");
        if (standalone.overridden)
        {
          standalone.maxTextureSize = Mathf.Max(standalone.maxTextureSize, Mathf.NextPowerOfTwo(Mathf.Max(w, h)));
          standalone.format = TextureImporterFormat.RGBA32;
          importer.SetPlatformTextureSettings(standalone);
        }
        importer.SaveAndReimport();
        texture = AssetDatabase.LoadAssetAtPath<Texture2D>(view.path);
        if (texture != null && texture.isReadable && texture.width == w && texture.height == h)
          Debug.Log("ViewEdit Refresh: repaired native door import " + view.path + " (" + w + "x" + h + ")");
        else
          ReportDoorArtworkProblem("native panel import still invalid after repair: " + view.path);
      }
    }
    catch (System.Exception ex)
    { ReportDoorArtworkProblem("door import repair: " + ex.Message); }
  }

  private double GetQuantizedDoorFraction(DungeonMap.DoorData door)
  {
    int subdivisions = DoorAnimationFrames / 4;
    if (subdivisions == 1 || !door.OpensVertically) return 0;
    if (door.IsClosing)
    {
      double progress = door.GetClosingStepFraction(DoorStepMilliseconds);
      return (subdivisions - System.Math.Min(subdivisions - 1, System.Math.Floor(progress * subdivisions))) / subdivisions;
    }
    double fraction = door.GetOpeningStepFraction(DoorStepMilliseconds);
    return System.Math.Min(subdivisions - 1, System.Math.Floor(fraction * subdivisions)) / subdivisions;
  }

  private int GetDoorPresentationState(DungeonMap.DoorData door)
  {
    return door.IsClosing && DoorAnimationFrames > 4 ? door.CurrentState + 1 : door.CurrentState;
  }

  private void DrawDoorFrameSelector()
  {
    using (new EditorGUI.DisabledScope(Application.isPlaying))
    {
      GUILayout.Label("Door Frames", GUILayout.Width(75f));
      int previous = DoorAnimationFrames;
      int index = EditorGUILayout.Popup(System.Array.IndexOf(DoorFrameOptions, previous), DoorFrameLabels, GUILayout.Width(55f));
      if (index >= 0 && index < DoorFrameOptions.Length && DoorFrameOptions[index] != previous)
      {
        EditorPrefs.SetInt(DoorFramePreference, DoorFrameOptions[index]);
        lastDoorVisualSignature = null;
        PresentEditModePreviewToGameView();
        Repaint();
      }
    }
  }
  private string GetDoorVisualSignature()
  {
    var signature = new System.Text.StringBuilder();
    for (int depth = 1; depth <= 3; depth++)
    for (int lane = -1; lane <= 1; lane++)
    {
      if (!TryGetDoorPanelCell(depth, lane, out Viewport17Cell cell)) continue;
      if (!previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door)) continue;
      signature.Append(depth).Append(':').Append(lane).Append(':').Append(cell.MapX).Append(':').Append(cell.MapY)
          .Append(':').Append(GetDoorPresentationState(door)).Append(':')
          .Append((int)System.Math.Round(GetQuantizedDoorFraction(door) * (DoorAnimationFrames / 4))).Append(';');
    }
    return signature.ToString();
  }
  private void PlayDoorRattlePreview()
  {
    AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(DoorRattlePreviewPath);
    if (clip == null)
    {
      if (!doorRattleMissingReported)
      {
        doorRattleMissingReported = true;
        LogMissingArtworkCyan("DOS DOOR SOUND: missing " + DoorRattlePreviewPath + " (no fallback)");
      }
      return;
    }
    doorRattleMissingReported = false;
    PlayEditorPreviewClip(clip);
  }

  private void UpdateDoorOpeningPreview()
  {
    double now = GameTime;
    double elapsed = now - lastDoorOpeningPreviewTime;
    lastDoorOpeningPreviewTime = now;
    if (dosDoorButtonBlockedPressGameView != null
        && EditorWindow.focusedWindow != dosDoorButtonBlockedPressGameView)
      dosDoorButtonBlockedPressGameView = null;
    if (dosDoorButtonPressActive && (EditorWindow.focusedWindow != dosDoorButtonPressGameView
        || !IsDosDoorButtonPressTargetValid())) CancelDosDoorButtonPress(true);
    if (Application.isPlaying || previewMiniMap == null) return;
    UpdatePreviewPitPlates();
    if (lastDoorVisualSignature == null) lastDoorVisualSignature = GetDoorVisualSignature();
    bool doorAnimationChanged = previewMiniMap.AdvanceDoorOpeningAnimations(elapsed, DoorStepMilliseconds,
        PlayDoorRattlePreview, DoorAnimationFrames > 4, TryCrushPreviewMonster);
    if (!doorAnimationChanged)
    {
      lastDoorVisualSignature = null;
      return;
    }
    // Do not recompose identical quantized door positions on every editor tick.
    string signature = GetDoorVisualSignature();
    if (signature == lastDoorVisualSignature) return;
    lastDoorVisualSignature = signature;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void BlitDosDoorButtonF1(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || !TryGetFrontDoorCell(1, out Viewport17Cell cell)
        || !previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door)
        || !door.HasButton || door.CurrentState < 0 || door.CurrentState > 4) return;
    RectInt r = DosDoorButtonF1Rect;
    Texture2D texture = LoadDoorFrameTexture(DosDoorButtonF1Path, r.width, r.height);
    if (texture == null) return;
    Color32[] art = texture.GetPixels32();
    // All 72 original button pixels match the DOS reference, including its border.
    // Only the inner brown face is temporarily recessed; preserve the frame.
    bool pressed = dosDoorButtonPressActive && dosDoorButtonPointerInside
        && DosDoorButtonPressPoseMatches()
        && dosDoorButtonPressTile == new Vector2Int(cell.MapX, cell.MapY);
    for (int y = 0; y < r.height; y++)
      for (int x = 0; x < r.width; x++)
      {
        Color32 pixel = art[(r.height - 1 - y) * r.width + x];
        if (pressed && x >= 2 && x <= 5 && y >= 2 && y <= 6)
        {
          // Recess the 4x5 face by one pixel down/right inside its black socket.
          // Use the original black and dark brown, not a new artwork file.
          if (x == 2 || y == 2) pixel = new Color32(0, 0, 0, 255);
          else pixel = new Color32(109, 36, 0, 255);
        }
        pixel.a = 255;
        pixels[(PreviewHeight - 1 - 33 - r.y - y) * PreviewWidth + r.x + x] = pixel;
      }
    renderedDoorButtonTile = new Vector2Int(cell.MapX, cell.MapY);
    renderedDoorButtonF1 = true;
  }

  private void BlitDosDoorButtonF2(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    renderedDoorButtonF2 = BlitDosScaledDoorButton(pixels, 2,
        DosDoorButtonF2Rect, DosDoorButtonMediumPalette, out renderedDoorButtonF2Tile);
  }

  private void BlitDosDoorButtonF3(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    renderedDoorButtonF3 = BlitDosScaledDoorButton(pixels, 3,
        DosDoorButtonF3Rect, DosFloorFarPalette, out renderedDoorButtonF3Tile);
  }

  private bool BlitDosScaledDoorButton(Color32[] pixels, int depth, RectInt r,
      int[] depthPalette, out Vector2Int tile)
  {
    tile = default;
    if (pixels == null || !TryGetFrontDoorCell(depth, out Viewport17Cell cell)) return false;
    // Do not expose a distant button behind a nearer fully closed door.
    for (int nearerDepth = 1; nearerDepth < depth; nearerDepth++)
      if (TryGetFrontDoorCell(nearerDepth, out Viewport17Cell nearer)
          && previewMiniMap.TryGetDoorData(nearer.MapX, nearer.MapY, out DungeonMap.DoorData nearerDoor)
          && nearerDoor.CurrentState == 4) return false;
    if (!BlitDosScaledDoorButton(pixels, cell, r, depthPalette)) return false;
    tile = new Vector2Int(cell.MapX, cell.MapY);
    return true;
  }

  private bool BlitDosScaledDoorButton(Color32[] pixels, Viewport17Cell cell, RectInt r, int[] depthPalette)
  {
    if (!previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door)
        || !door.HasButton || door.CurrentState < 0 || door.CurrentState > 4) return false;
    Texture2D texture = LoadDoorFrameTexture(DosDoorButtonF1Path,
        DosDoorButtonF1Rect.width, DosDoorButtonF1Rect.height);
    if (texture == null) return false;
    Color32[] art = texture.GetPixels32();
    Color32[] palette = DungeonViewportLightPalettes[0];
    // Complete exact RGB lookup: the older ornament helper omits brown/red indices.
    // Validate before drawing so an invalid source cannot leave a partial button.
    Color32[] mapped = new Color32[art.Length];
    for (int i = 0; i < art.Length; i++)
    {
      int index = -1;
      for (int j = 0; j < palette.Length; j++)
        if (art[i].r == palette[j].r && art[i].g == palette[j].g && art[i].b == palette[j].b)
        { index = j; break; }
      if (index < 0)
      {
        ReportDoorArtworkProblem("unrecognized source palette colour in " + DosDoorButtonF1Path);
        return false;
      }
      mapped[i] = palette[depthPalette[index]];
      mapped[i].a = 255;
    }
    int stepX = DosSixBitStep(texture.width, r.width);
    int stepY = DosSixBitStep(texture.height, r.height);
    for (int y = 0; y < r.height; y++)
      for (int x = 0; x < r.width; x++)
      {
        int dx = r.x + x, dy = r.y + y;
        if (dx < 0 || dx >= DungeonViewportWidth || dy < 0 || dy >= DungeonViewportHeight) continue;
        int sx = DosSixBitSample(stepX, x, texture.width);
        int sy = texture.height - 1 - DosSixBitSample(stepY, y, texture.height);
        pixels[(PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx] = mapped[sy * texture.width + sx];
      }
    return true;
  }

  private static bool IsInsideDosDoorButtonF1(float x, float y)
  {
    RectInt r = DosDoorButtonF1Rect;
    return x >= r.xMin && x < r.xMax && y >= 33 + r.yMin && y < 33 + r.yMax;
  }

  private bool DosDoorButtonPressPoseMatches()
  {
    return previewDungeonLevel == dosDoorButtonPressLevel
        && previewX == dosDoorButtonPressX && previewY == dosDoorButtonPressY
        && previewFacing == dosDoorButtonPressFacing;
  }

  private bool IsDosDoorButtonPressTargetValid()
  {
    return !Application.isPlaying && !championSheetVisible && previewMiniMap != null
        && DosDoorButtonPressPoseMatches() && renderedDoorButtonF1
        && renderedDoorButtonTile == dosDoorButtonPressTile
        && TryGetFrontDoorCell(1, out Viewport17Cell cell)
        && cell.MapX == dosDoorButtonPressTile.x && cell.MapY == dosDoorButtonPressTile.y
        && previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door)
        && door.HasButton && !door.IsMoving && door.CurrentState >= 0 && door.CurrentState <= 4;
  }

  private bool TryBeginDosDoorButtonPress(EditorWindow gameView, float logicalX, float logicalY)
  {
    // A duplicated IMGUI/UI Toolkit down event must not start another press.
    if (dosDoorButtonPressActive || dosDoorButtonBlockedPressGameView != null) return true;
    if (championSheetVisible || previewMiniMap == null || !renderedDoorButtonF1
        || !IsInsideDosDoorButtonF1(logicalX, logicalY)) return false;
    dosDoorButtonPressLevel = previewDungeonLevel;
    dosDoorButtonPressX = previewX;
    dosDoorButtonPressY = previewY;
    dosDoorButtonPressFacing = previewFacing;
    dosDoorButtonPressTile = renderedDoorButtonTile;
    // Reject the entire physical press, not just the activation event.
    if (previewMiniMap.TryGetDoorData(dosDoorButtonPressTile.x, dosDoorButtonPressTile.y,
        out DungeonMap.DoorData movingDoor) && movingDoor.IsMoving)
    {
      dosDoorButtonBlockedPressGameView = gameView;
      return true;
    }
    if (!IsDosDoorButtonPressTargetValid()) return false;
    dosDoorButtonPressGameView = gameView;
    dosDoorButtonPressActive = true;
    dosDoorButtonPointerInside = true;
    PlayPressureSwitchSound();
    PresentEditModePreviewToGameView();
    return true;
  }

  private void UpdateDosDoorButtonPressPointer(EditorWindow gameView, Vector2 mouse)
  {
    if (!dosDoorButtonPressActive) return;
    if (gameView != dosDoorButtonPressGameView || !IsDosDoorButtonPressTargetValid())
    { CancelDosDoorButtonPress(true); return; }
    bool inside = TryGetLogical320x200FromGameView(gameView, mouse, out Vector2 logical)
        && IsInsideDosDoorButtonF1(logical.x, logical.y);
    if (inside == dosDoorButtonPointerInside) return;
    dosDoorButtonPointerInside = inside;
    PresentEditModePreviewToGameView();
  }

  private void CancelDosDoorButtonPress(bool redraw)
  {
    bool wasActive = dosDoorButtonPressActive;
    dosDoorButtonPressActive = false;
    dosDoorButtonPointerInside = false;
    dosDoorButtonPressGameView = null;
    if (wasActive && redraw) PresentEditModePreviewToGameView();
  }

  private static bool DispatchDosDoorButtonRelease(EditorWindow gameView, Vector2 mouse,
      Event imguiEvent, UnityEngine.UIElements.PointerUpEvent pointerEvent)
  {
    ViewportLayoutEditor owner = FindOpenViewEditWindow();
    if (owner == null) return false;
    if (owner.dosDoorButtonBlockedPressGameView != null)
    {
      owner.dosDoorButtonBlockedPressGameView = null;
      s_lastGameViewClickTime = EditorApplication.timeSinceStartup;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      return true;
    }
    if (!owner.dosDoorButtonPressActive) return false;
    bool activate = gameView == owner.dosDoorButtonPressGameView
        && owner.IsDosDoorButtonPressTargetValid()
        && owner.TryGetLogical320x200FromGameView(gameView, mouse, out Vector2 logical)
        && IsInsideDosDoorButtonF1(logical.x, logical.y);
    Vector2Int tile = owner.dosDoorButtonPressTile;
    // Clear first so two editor input routes cannot activate the same door twice.
    owner.CancelDosDoorButtonPress(false);
    if (activate && owner.previewMiniMap.TryToggleDoorFromButton(tile.x, tile.y))
    {
      owner.lastDoorOpeningPreviewTime = GameTime;
      owner.lastDoorVisualSignature = null;
    }
    owner.PresentEditModePreviewToGameView();
    s_lastGameViewClickTime = EditorApplication.timeSinceStartup;
    if (imguiEvent != null) imguiEvent.Use();
    if (pointerEvent != null) pointerEvent.StopPropagation();
    if (gameView != null) gameView.Repaint();
    owner.Repaint();
    RepaintGameViews();
    return true;
  }

  private void ClearGeneratedDoorPanels()
  {
    doorSeeThroughCache.Clear();
    foreach (var entry in generatedDoorPanels.Values)
      if (entry.texture != null) UnityEngine.Object.DestroyImmediate(entry.texture);
    generatedDoorPanels.Clear();
  }

  internal static Texture2D CreateArchedGridDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      // Reuse the calibrated Arched Grid placement with the native F1 panel
      // for this door's graphic set. The map only shows a closed thumbnail.
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 1 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 1);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Arched Grid or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Red Triangle Lock placement
  // (portcullis, level 1, ordinal 2) on this door's own base panel.
  internal static Texture2D CreateRedTriangleLockDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 1 && candidate.graphicSet == 0 && candidate.ornamentOrdinal == 2);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Red Triangle Lock or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Square Grid placement
  // (wooden door, level 2, ordinal 2) on this door's own base panel.
  internal static Texture2D CreateSquareGridDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 2 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 2);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Square Grid or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Iron Bars placement
  // (wooden door, level 2, ordinal 3) on this door's own base panel.
  internal static Texture2D CreateIronBarsDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 2 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 3);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Iron Bars or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Corner Lock placement
  // (portcullis, level 2, ordinal 4) on this door's own base panel.
  internal static Texture2D CreateCornerLockDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 2 && candidate.graphicSet == 0 && candidate.ornamentOrdinal == 4);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Corner Lock or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Wooden Bars placement
  // (wooden door, level 1, ordinal 3) on this door's own base panel.
  internal static Texture2D CreateWoodenBarsDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 1 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 3);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Wooden Bars or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Block Lock placement
  // (wooden door, level 4, ordinal 1) on this door's own base panel.
  internal static Texture2D CreateBlockLockDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 4 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 1);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Block Lock or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Door ornament 11 (blood and scratches, DOS graphic 452), registered for level 13, set 2, ordinal 1.
  internal static Texture2D CreateBloodScratchesDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 13 && candidate.graphicSet == 2 && candidate.ornamentOrdinal == 1);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Blood Scratches or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Ra Door placement
  // (door set 3, level 6, ordinal 1) on this door's own base panel.
  internal static Texture2D CreateRaDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 6 && candidate.graphicSet == 3 && candidate.ornamentOrdinal == 1);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Ra Door or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  // Same thumbnail as the Arched Grid one, using the Jewels placement
  // (wooden door, level 6, ordinal 2) on this door's own base panel.
  internal static Texture2D CreateJewelsDoorMapPreview(int graphicSet)
  {
    try
    {
      var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
      if (root == null || root.schemaVersion != 2 || root.views == null)
        throw new InvalidDataException("invalid door panel registry");
      var template = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.level == 6 && candidate.graphicSet == 1 && candidate.ornamentOrdinal == 2);
      var baseView = System.Array.Find(root.views, candidate => candidate != null && candidate.depth == 1
          && candidate.graphicSet == graphicSet && candidate.ornamentOrdinal == 0);
      if (template == null || baseView == null)
        throw new InvalidDataException("missing Jewels or base panel entry");
      Texture2D panel = LoadDoorFrameTexture(baseView.path, baseView.width, baseView.height);
      return panel == null ? null : CompositeDosDoorOrnament(panel, template, FindDosDoorArtworkRule(template), null);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("door map preview: " + ex.Message);
      return null;
    }
  }

  private static DosDoorArtworkRule FindDosDoorArtworkRule(DosDoorPanelView view)
  {
    var rules = JsonUtility.FromJson<DosDoorArtworkRulesRoot>(File.ReadAllText(DosDoorArtworkRulesPath));
    if (rules == null || rules.schemaVersion != 1 || rules.rules == null)
      throw new System.IO.InvalidDataException("invalid door artwork rules");
    DosDoorArtworkRule rule = null;
    foreach (var candidate in rules.rules)
    {
      if (candidate == null || candidate.graphicSet != view.graphicSet
          || candidate.ornamentOrdinal != view.ornamentOrdinal
          || (candidate.ornamentOrdinal != 0 && candidate.level != view.level)) continue;
      if (rule != null) throw new System.IO.InvalidDataException("duplicate door artwork rule");
      rule = candidate;
    }
    if (rule == null) throw new System.IO.InvalidDataException("no explicit door artwork rule for set "
        + view.graphicSet + " ordinal " + view.ornamentOrdinal + " level " + view.level);
    return rule;
  }

  private static Texture2D ResolveDosDoorPanelArtwork(DosDoorPanelRoot root, DosDoorPanelView view,
      Dictionary<string, GeneratedDoorPanel> generatedDoorPanels)
  {
    DosDoorArtworkRule rule = FindDosDoorArtworkRule(view);
    if (rule.mode == "NativePerDistance")
    {
      Texture2D panel = LoadDoorFrameTexture(view.path, view.width, view.height);
      if (panel == null || string.IsNullOrEmpty(rule.ornamentPath)) return panel;
      return CompositeDosDoorOrnament(panel, view, rule, generatedDoorPanels);
    }
    if (rule.mode != "ScaledFromF1") throw new System.IO.InvalidDataException("unknown door artwork mode " + rule.mode);
    if (view.depth == 1) return LoadDoorFrameTexture(view.path, view.width, view.height);
    DosDoorPanelView native = null;
    foreach (var entry in root.views)
    {
      if (entry == null || entry.depth != 1 || entry.graphicSet != view.graphicSet
          || entry.ornamentOrdinal != view.ornamentOrdinal
          || (entry.ornamentOrdinal != 0 && entry.level != view.level)) continue;
      if (native != null) throw new System.IO.InvalidDataException("duplicate F1 door artwork source");
      native = entry;
    }
    if (native == null || native.width <= 0 || native.height <= 0 || string.IsNullOrEmpty(native.path))
      throw new System.IO.InvalidDataException("missing F1 door artwork source");
    Texture2D source = LoadDoorFrameTexture(native.path, native.width, native.height);
    if (source == null) return null;
    byte[] depthPalette;
    switch (view.depth)
    {
      case 2: depthPalette = DosDoorOrnamentMediumColorMap; break;
      case 3: depthPalette = DosDoorOrnamentFarColorMap; break;
      default: throw new System.IO.InvalidDataException("unsupported generated door depth " + view.depth);
    }
    string key = native.path + "|F" + view.depth + "|" + view.width + "x" + view.height;
    Hash128 hash = AssetDatabase.GetAssetDependencyHash(native.path);
    if (generatedDoorPanels.TryGetValue(key, out GeneratedDoorPanel cached))
    {
      if (cached.texture != null && cached.dependencyHash.Equals(hash)) return cached.texture;
      if (cached.texture != null) UnityEngine.Object.DestroyImmediate(cached.texture);
      generatedDoorPanels.Remove(key);
    }
    // Share the DOS six-bit coordinate sampler with ornaments. Remap the
    // sampled palette index, preserving the imported panel's alpha and opaque black.
    Color32[] brightPalette = DungeonViewportLightPalettes[0];
    Color32[] input = source.GetPixels32();
    Color32[] output = new Color32[view.width * view.height];
    int stepX = DosSixBitStep(source.width, view.width);
    int stepY = DosSixBitStep(source.height, view.height);
    for (int y = 0; y < view.height; y++)
    {
      int sy = source.height - 1 - DosSixBitSample(stepY, view.height - 1 - y, source.height);
      for (int x = 0; x < view.width; x++)
      {
        Color32 sample = input[sy * source.width + DosSixBitSample(stepX, x, source.width)];
        if (sample.a == 0)
        {
          output[y * view.width + x] = sample;
          continue;
        }
        if (!TryGetExactDmPaletteIndex(sample, out int paletteIndex))
          throw new System.IO.InvalidDataException("unrecognized source palette colour in " + native.path);
        Color32 mapped = brightPalette[depthPalette[paletteIndex]];
        mapped.a = sample.a;
        output[y * view.width + x] = mapped;
      }
    }
    var generated = new Texture2D(view.width, view.height, TextureFormat.RGBA32, false);
    generated.name = native.path + " generated F" + view.depth;
    generated.hideFlags = HideFlags.HideAndDontSave;
    generated.filterMode = FilterMode.Point;
    generated.wrapMode = TextureWrapMode.Clamp;
    generated.SetPixels32(output);
    generated.Apply(false, false);
    generatedDoorPanels[key] = new GeneratedDoorPanel { dependencyHash = hash, texture = generated };
    return generated;
  }

  private static Texture2D CompositeDosDoorOrnament(Texture2D panel, DosDoorPanelView view,
      DosDoorArtworkRule rule, Dictionary<string, GeneratedDoorPanel> generatedDoorPanels,
      Vector2Int shift = default)
  {
    var rect = view.ornament;
    if (rect == null || rect.x < 0 || rect.y < 0 || rect.width <= 0 || rect.height <= 0
        || rect.width > panel.width - rect.x || rect.height > panel.height - rect.y)
      throw new InvalidDataException("invalid door ornament geometry for F" + view.depth);

    string key = view.path + "|" + rule.ornamentPath + "|F" + view.depth
        + "|" + rect.x + "," + rect.y + "," + rect.width + "," + rect.height
        + "|" + shift.x + "," + shift.y;
    Hash128 panelHash = AssetDatabase.GetAssetDependencyHash(view.path);
    Hash128 ornamentHash = AssetDatabase.GetAssetDependencyHash(rule.ornamentPath);
    if (generatedDoorPanels != null && generatedDoorPanels.TryGetValue(key, out GeneratedDoorPanel cached))
    {
      if (cached.texture != null && cached.dependencyHash.Equals(panelHash)
          && cached.ornamentHash.Equals(ornamentHash))
        return cached.texture;
      if (cached.texture != null) UnityEngine.Object.DestroyImmediate(cached.texture);
      generatedDoorPanels.Remove(key);
    }

    // Unity's import can replace the RGB of alpha-zero pixels. Read the PNG
    // directly so DOS color 10 remains distinct from transparent padding.
    var artwork = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    Texture2D scaled = null;
    Color32[] nativePixels;
    Color32[] ornamentPixels;
    try
    {
      if (!artwork.LoadImage(File.ReadAllBytes(rule.ornamentPath), false)
          || artwork.width != rule.ornamentWidth || artwork.height != rule.ornamentHeight)
        throw new InvalidDataException("invalid door ornament PNG: " + rule.ornamentPath);
      nativePixels = artwork.GetPixels32();
      if (view.depth != 1)
      {
        byte[] palette = view.depth == 2 ? DosDoorOrnamentMediumColorMap : DosDoorOrnamentFarColorMap;
        scaled = GenerateDmScaledWallDecoration(artwork, rect.width, rect.height, palette, rule.ornamentPath);
        if (scaled == null) throw new InvalidDataException("failed to scale door ornament for F" + view.depth);
      }
      else if (artwork.width != rect.width || artwork.height != rect.height)
        throw new InvalidDataException("F1 door ornament requires native dimensions");
      ornamentPixels = scaled != null ? scaled.GetPixels32() : nativePixels;
    }
    finally
    {
      if (scaled != null) UnityEngine.Object.DestroyImmediate(scaled);
      UnityEngine.Object.DestroyImmediate(artwork);
    }

    Color32[] panelPixels = panel.GetPixels32();
    // Composite before the existing panel lift and clip so the ornament moves with the wood.
    int firstRow = panel.height - rect.y - shift.y - rect.height;
    int stepX = DosSixBitStep(rule.ornamentWidth, rect.width);
    int stepY = DosSixBitStep(rule.ornamentHeight, rect.height);
    for (int y = 0; y < rect.height; y++)
    {
      int sourceY = rule.ornamentHeight - 1
          - DosSixBitSample(stepY, rect.height - 1 - y, rule.ornamentHeight);
      for (int x = 0; x < rect.width; x++)
      {
        int sourceX = DosSixBitSample(stepX, x, rule.ornamentWidth);
        Color32 nativePixel = nativePixels[sourceY * rule.ornamentWidth + sourceX];
        int panelX = rect.x + shift.x + x, panelY = firstRow + y;
        if (panelX < 0 || panelX >= panel.width || panelY < 0 || panelY >= panel.height) continue;
        int panelIndex = panelY * panel.width + panelX;
        if (rule.cutOutColor10 && nativePixel.r == 219 && nativePixel.g == 146 && nativePixel.b == 109)
          panelPixels[panelIndex] = new Color32(219, 146, 109, 0);
        else
        {
          Color32 pixel = ornamentPixels[y * rect.width + x];
          if (pixel.a != 0) panelPixels[panelIndex] = pixel;
        }
      }
    }

    var composite = new Texture2D(panel.width, panel.height, TextureFormat.RGBA32, false)
    {
      name = view.caption,
      hideFlags = HideFlags.HideAndDontSave,
      filterMode = FilterMode.Point,
      wrapMode = TextureWrapMode.Clamp
    };
    composite.SetPixels32(panelPixels);
    composite.Apply(false, false);
    if (generatedDoorPanels != null)
      generatedDoorPanels[key] = new GeneratedDoorPanel
      { dependencyHash = panelHash, ornamentHash = ornamentHash, texture = composite };
    return composite;
  }

  private static string DoorComparisonLabel(DosDoorPanelView view)
  {
    string label = view.caption.Replace(" F" + view.depth, "");
    return label.StartsWith("Door ", System.StringComparison.Ordinal) ? label.Substring(5) : label;
  }

  private void ShowDoorComparisonMenu(Rect anchor)
  {
    var menu = new GenericMenu();
    menu.AddItem(new GUIContent("Map Door"), comparisonDoor == null, () =>
    {
      comparisonDoor = null;
      RefreshEditModePreview();
      Repaint();
    });

    // Choose the closest door, preferring the center at the same depth.
    for (int depth = 1; depth <= 3; depth++)
    {
      if (!TryGetDoorPanelCell(depth, 0, out Viewport17Cell cell)
          && !TryGetDoorPanelCell(depth, -1, out cell)
          && !TryGetDoorPanelCell(depth, 1, out cell)) continue;
      var tile = new Vector2Int(cell.MapX, cell.MapY);
      int level = previewDungeonLevel;
      try
      {
        foreach (DosDoorPanelView view in ReadDosDoorPanelRegistry().views)
        {
          if (view == null || view.depth != depth || string.IsNullOrEmpty(view.caption)) continue;
          bool selected = comparisonDoor != null && comparisonLevel == level && comparisonDoorTile == tile
              && comparisonDoor.graphicSet == view.graphicSet
              && comparisonDoor.ornamentOrdinal == view.ornamentOrdinal && comparisonDoor.level == view.level;
          menu.AddItem(new GUIContent(DoorComparisonLabel(view)), selected, () =>
          {
            comparisonDoor = view;
            comparisonDoorTile = tile;
            comparisonLevel = level;
            RefreshEditModePreview();
            Repaint();
          });
        }
      }
      catch (System.Exception ex)
      {
        ReportDoorArtworkProblem("door comparison menu: " + ex.Message);
        menu.AddDisabledItem(new GUIContent("Door artwork unavailable"));
      }
      menu.DropDown(anchor);
      return;
    }
    menu.AddDisabledItem(new GUIContent("No door in view"));
    menu.DropDown(anchor);
  }

  // ViewEdit "Doors" dropdown: changes the look of the doors at F1 (straight
  // ahead, left and right) and F2 (left and right) by choosing any registered F1 door panel. Preview
  // only; one choice per door square, kept until ViewEdit reloads.
  // "Map Door" returns to the door the map says.
  private readonly Dictionary<string, DosDoorPanelView> doorLookOverrides =
      new Dictionary<string, DosDoorPanelView>();

  private static string DoorLookKey(int level, int x, int y) => level + "|" + x + "|" + y;

  private void ShowFrontDoorMenu(Rect anchor)
  {
    var menu = new GenericMenu();
    int level = previewDungeonLevel;
    // Door squares in view: F1L, F1, F1R, F2L, F2R (depth, lane).
    var lanes = new List<Vector2Int>();
    foreach (Vector2Int spot in new[] { new Vector2Int(1, -1), new Vector2Int(1, 0), new Vector2Int(1, 1),
        new Vector2Int(2, -1), new Vector2Int(2, 1) })
      if (TryGetDoorPanelCell(spot.x, spot.y, out Viewport17Cell probe)) lanes.Add(spot);
    if (lanes.Count == 0)
    {
      menu.AddDisabledItem(new GUIContent("No door at F1, F1L, F1R, F2L or F2R"));
      menu.DropDown(anchor);
      return;
    }
    List<DosDoorPanelView> views = new List<DosDoorPanelView>();
    try
    {
      foreach (DosDoorPanelView view in ReadDosDoorPanelRegistry().views)
        if (view != null && view.depth == 1 && !string.IsNullOrEmpty(view.caption)) views.Add(view);
    }
    catch (System.Exception ex)
    {
      ReportDoorArtworkProblem("front door menu: " + ex.Message);
      menu.AddDisabledItem(new GUIContent("Door artwork unavailable"));
      menu.DropDown(anchor);
      return;
    }
    // Alphabetical by name, then by level.
    views.Sort((a, b) =>
    {
      int byName = string.Compare(DoorComparisonLabel(a), DoorComparisonLabel(b),
          System.StringComparison.OrdinalIgnoreCase);
      return byName != 0 ? byName : a.level.CompareTo(b.level);
    });
    foreach (Vector2Int spot in lanes)
    {
      int lane = spot.y;
      TryGetDoorPanelCell(spot.x, lane, out Viewport17Cell cell);
      var tile = new Vector2Int(cell.MapX, cell.MapY);
      string key = DoorLookKey(level, tile.x, tile.y);
      string prefix = lanes.Count == 1 ? "" : ("F" + spot.x + (lane < 0 ? "L/" : lane > 0 ? "R/" : "/"));
      doorLookOverrides.TryGetValue(key, out DosDoorPanelView current);
      menu.AddItem(new GUIContent(prefix + "Map Door"), current == null, () =>
      {
        doorLookOverrides.Remove(key);
        RefreshEditModePreview();
        Repaint();
      });
      foreach (DosDoorPanelView view in views)
      {
        bool selected = current != null && current.graphicSet == view.graphicSet
            && current.ornamentOrdinal == view.ornamentOrdinal && current.level == view.level;
        string label = DoorComparisonLabel(view) + (view.ornamentOrdinal != 0 ? " (L" + view.level + ")" : "");
        menu.AddItem(new GUIContent(prefix + label), selected, () =>
        {
          doorLookOverrides[key] = view;
          if (comparisonDoor != null && comparisonLevel == level && comparisonDoorTile == tile)
            comparisonDoor = null;
          RefreshEditModePreview();
          Repaint();
        });
      }
    }
    menu.DropDown(anchor);
  }

  private static DosDoorPanelRoot ReadDosDoorPanelRegistry()
  {
    var root = JsonUtility.FromJson<DosDoorPanelRoot>(File.ReadAllText(DosDoorPanelPreviewDataPath));
    if (root == null || root.schemaVersion != 2 || root.views == null)
      throw new InvalidDataException("invalid door panel registry");
    return root;
  }

  private void BlitDosDoorPanels(Color32[] pixels, int lateralDepth, int centerDepth = 0)
  {
    if (pixels == null || previewMiniMap == null) return;
    int firstDepth = lateralDepth != 0 ? lateralDepth : centerDepth;
    for (int depth = firstDepth != 0 ? firstDepth : 3; depth >= (firstDepth != 0 ? firstDepth : 1); depth--)
    for (int lane = (lateralDepth != 0 ? -1 : 0); lane <= (lateralDepth != 0 ? 1 : 0); lane++)
    {
      if (lateralDepth != 0 && lane == 0) continue;
      if (!TryGetDoorPanelCell(depth, lane, out Viewport17Cell cell)) continue;
      if (!previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door))
      { ReportDoorArtworkProblem("missing original door metadata at " + cell.MapX + "," + cell.MapY); continue; }
      // The stationary F1/F2 lateral track remains visible even when the panel is open.
      // DOS F2R1/F2L1 draw the F2 door track before the panel (CSBwin DrawCellF2R1).
      if (lane != 0 && (depth == 1 || depth == 2))
        BlitDosDoorTopFrameAtDepth(pixels, depth, cell, lane);
      int presentationState = GetDoorPresentationState(door);
      if (presentationState == 0) continue;
      if (presentationState < 1 || presentationState > 4)
      { ReportDoorArtworkProblem("unsupported door state for current preview projection"); continue; }
      DosDoorPanelView view = null;
      Texture2D source = null;
      bool compare = comparisonDoor != null && comparisonLevel == previewDungeonLevel
          && comparisonDoorTile == new Vector2Int(cell.MapX, cell.MapY);
      DosDoorPanelView look = compare ? comparisonDoor : null;
      if (look == null) doorLookOverrides.TryGetValue(DoorLookKey(previewDungeonLevel, cell.MapX, cell.MapY), out look);
      int graphicSet = look != null ? look.graphicSet : door.GraphicSet;
      int ornament = look != null ? look.ornamentOrdinal : door.OrnamentOrdinal;
      int artworkLevel = look != null ? look.level : previewDungeonLevel;
      try
      {
        DosDoorPanelRoot root = ReadDosDoorPanelRegistry();
        foreach (var entry in root.views)
        {
          if (entry == null || entry.graphicSet != graphicSet || entry.depth != depth
              || entry.ornamentOrdinal != ornament
              || (ornament != 0 && entry.level != artworkLevel)) continue;
          if (view != null) throw new System.IO.InvalidDataException("duplicate door panel view");
          view = entry;
        }
        if (view == null)
        { ReportDoorArtworkProblem("no panel registered for level " + artworkLevel
            + " set " + graphicSet + " ornament ordinal " + ornament + " F" + depth); continue; }
        if (view.width <= 0 || view.height <= 0 || view.x < 0 || view.y < 0
            || view.sourceBottomClipRows < 0 || view.sourceBottomClipRows >= view.height
            || view.x + view.width > DungeonViewportWidth || view.y + view.height > DungeonViewportHeight)
          throw new System.IO.InvalidDataException("invalid panel geometry");
        source = ResolveDosDoorPanelArtwork(root, view, generatedDoorPanels);
      }
      catch (System.Exception ex)
      { ReportDoorArtworkProblem("door panel registry/artwork rules: " + ex.Message); continue; }
      if (source == null || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) continue;
      string key = "DoorPanelProjection:Set" + graphicSet
          + (ornament == 0 ? "" : ":L" + artworkLevel + ":O" + ornament)
          + ":F" + depth;
      string laneSuffix = lane == 0 ? "" : (lane < 0 ? ":Left" : ":Right");
      key += laneSuffix;
      string feature = MakePreviewFeatureKey("DoorPanel:" + previewDungeonLevel + ":F" + depth + laneSuffix, cell.MapX, cell.MapY, null);
      if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) continue;
      // F2 adjacent lane pitch: 112 px, from the DOS 32-pixel edge crop.
      // F1 lateral pitch 128 and Y+2 measured from the DOS edge projection.
      // Center and previously calibrated F2 lanes remain unchanged.
      int lanePitch = depth == 1 ? 128 : DungeonViewportWidth / 2;
      int lateralY = depth == 1 && lane != 0 ? 2 : 0;
      // F3 side rectangles start at DOS X24 and X150 versus X88 for center.
      // Keep the registered artwork's inset relative to the center rectangle.
      int lateralX = depth == 3 && lane != 0
          ? (lane < 0 ? -64 : 62)
          : lane * lanePitch;
      var reference = new Vector2Int(view.x + lateralX, view.y + lateralY);
      string caption = view.caption.StartsWith("Door ", System.StringComparison.Ordinal)
          ? view.caption.Substring(5) : view.caption;
      // Owner 2027-01-01: "Wooden Door F2"; the decoration has its own row.
      foreach (string material in new[] { "Wooden", "Iron" })
        if (caption.StartsWith(material + " ", System.StringComparison.Ordinal))
          caption = material + " Door F" + depth;
      if (IsPortcullisCalibrationCaption(caption))
        caption = "Portcullis " + ShortProjectionLabel("F" + depth + laneSuffix)
            + " " + cell.MapX + "," + cell.MapY + " " + ShortFacingLabel(previewFacing);
      else if (lane != 0)
        caption += lane < 0 ? " L" : " R";

      var inspectionRow = new DosDoorFramePreviewRow
      { caption = caption, featureKey = feature, offsetKey = key, reference = reference, offset = offset, inspectionSource = source, inspectionBottomClip = view.sourceBottomClipRows };
      renderedDosDoorFrameRows.Add(inspectionRow);
      Vector2Int dest = reference + offset;
      try
      {
        source = AddDoorOrnamentRow(view, source, calibration, dest, depth, lane, cell,
            graphicSet, ornament, artworkLevel);
      }
      catch (System.Exception ex)
      { ReportDoorArtworkProblem("door ornament: " + ex.Message); }
      inspectionRow.inspectionSource = source;
      int lift = 0;
      double fraction = GetQuantizedDoorFraction(door);
      bool sidewaysOpen = !door.OpensVertically && presentationState < 4;
      if (!sidewaysOpen && (presentationState < 4 || fraction > 0))
      {
        if (view.verticalLiftPerStep <= 0 || 3 * view.verticalLiftPerStep >= view.height)
        { ReportDoorArtworkProblem("missing/invalid vertical door step for set " + door.GraphicSet + " F" + depth); continue; }
        lift = (4 - presentationState) * view.verticalLiftPerStep;
        if (fraction > 0)
        {
          int nextLift = presentationState == 1 ? view.height : lift + view.verticalLiftPerStep;
          lift = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(lift, nextLift, (float)fraction)), 0, view.height);
        }
      }
      inspectionRow.inspectionTopClip = lift;
      if (!IsPreviewFeatureEnabled(feature)) continue;
      Color32[] art = source.GetPixels32();
      bool hasVisiblePixel = false;
      foreach (Color32 pixel in art) if (pixel.a != 0) { hasVisiblePixel = true; break; }
      if (!hasVisiblePixel)
        ReportDoorArtworkProblem("all pixels transparent in " + view.path);
      if (sidewaysOpen)
      {
        BlitSidewaysDoorHalves(pixels, art, source, view, dest, depth, lane, presentationState);
        continue;
      }
      // Source artwork remains native-sized; optional registry clipping excludes bottom rows.
      // Lift without scaling: skip the top source rows and clip at the closed panel's top.
      for (int y = 0; y < source.height - view.sourceBottomClipRows - lift; y++)
      {
        int dy = dest.y + y;
        if (dy < 0 || dy >= DungeonViewportHeight) continue;
        for (int x = 0; x < source.width; x++)
        {
          int dx = dest.x + x;
          if (dx < 0 || dx >= DungeonViewportWidth) continue;
          Color32 pixel = art[(source.height - 1 - y - lift) * source.width + x];
          if (pixel.a == 0)
          {
            if (depth == 2 && lane != 0) FillDosDoorOpening(pixels, lane, dx, dy);
            continue;
          }
          pixel.a = 255;
          int destination = (PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx;
          pixels[destination] = pixel;
          if (lane != 0) RecordPaintedWallPixel(paintedLateralDoorDepths, destination, depth);
          if (depth == 1) f1MonsterHitPixels[destination] = null;
          if (depth <= wallSwitchHits[destination].depth) wallSwitchHits[destination] = default;
        }
      }
    }
  }

  // Owner 2027-01-01 (DOS capture, 1,14 East): through the window of an F2 side
  // door DOS shows the far-outer D3 wall. Only fills pixels still black.
  private void FillDosDoorOpening(Color32[] pixels, int lane, int dx, int dy)
  {
    const int width = 44, height = 49, top = 58 - 33;
    bool left = lane < 0;
    int column = left ? dx : dx - (DungeonViewportWidth - width);
    int row = dy - top;
    if (previewDisableAllWalls || graphics == null
        || column < 0 || column >= width || row < 0 || row >= height) return;
    int destination = (PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx;
    Color32 behind = pixels[destination];
    if (behind.r != 0 || behind.g != 0 || behind.b != 0) return;
    if (IsViewport17Solid(SampleViewport17Cell(lane, 3))
        || !IsViewport17Solid(SampleViewport17Cell(lane * 2, 3))) return;
    bool mirror = GetSideWallMirrorFromPose();
    Texture2D wall = graphics.GetTexture(left != mirror
        ? DungeonGraphicType.WallD3L2 : DungeonGraphicType.WallD3R2);
    if (wall == null || !wall.isReadable || wall.width != width || wall.height != height) return;
    Color32 colour = wall.GetPixel(mirror ? width - 1 - column : column, height - 1 - row);
    colour.a = 255;
    pixels[destination] = colour;
  }

  // Owner 2027-01-01: the decoration on a door (arched grid, lock, ...) is an
  // object of its own in ViewEdit, with its own Set, X and Y. Returns the door
  // picture as that row wants it: without the decoration, or with it moved.
  private Texture2D AddDoorOrnamentRow(DosDoorPanelView view, Texture2D door,
      OrnamentCalibrationJsonStore calibration, Vector2Int dest, int depth, int lane,
      Viewport17Cell cell, int graphicSet, int ornament, int artworkLevel)
  {
    DosDoorArtworkRule rule = FindDosDoorArtworkRule(view);
    if (door == null || rule.mode != "NativePerDistance" || string.IsNullOrEmpty(rule.ornamentPath))
      return door;
    string laneSuffix = lane == 0 ? "" : (lane < 0 ? ":Left" : ":Right");
    string key = "DoorOrnamentProjection:Set" + graphicSet + ":L" + artworkLevel
        + ":O" + ornament + ":F" + depth + laneSuffix;
    string feature = MakePreviewFeatureKey("DoorOrnament:" + previewDungeonLevel + ":F" + depth
        + laneSuffix, cell.MapX, cell.MapY, null);
    if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return door;
    // "Arched_Grid_30x19" is shown as "Arched Grid".
    string name = System.Text.RegularExpressions.Regex.Replace(
        Path.GetFileNameWithoutExtension(rule.ornamentPath), @"_\d+x\d+$", "").Replace('_', ' ');
    string pictureKey = "ornament:" + rule.ornamentPath;
    if (!generatedDoorPanels.TryGetValue(pictureKey, out GeneratedDoorPanel picture)
        || picture.texture == null)
    {
      var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
      { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
      texture.LoadImage(File.ReadAllBytes(rule.ornamentPath), false);
      picture = new GeneratedDoorPanel { texture = texture };
      generatedDoorPanels[pictureKey] = picture;
    }
    renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
    {
      caption = name + " F" + depth + (lane == 0 ? "" : (lane < 0 ? " L" : " R")),
      featureKey = feature, offsetKey = key,
      reference = dest + new Vector2Int(view.ornament.x, view.ornament.y),
      offset = offset, inspectionSource = picture.texture
    });
    bool shown = IsPreviewFeatureEnabled(feature);
    if (shown && offset == Vector2Int.zero) return door;
    Texture2D bare = LoadDoorFrameTexture(view.path, view.width, view.height);
    if (bare == null) return door;
    return shown ? CompositeDosDoorOrnament(bare, view, rule, generatedDoorPanels, offset) : bare;
  }

  // Sideways door, states 1-3 (CSBwin DrawDoor rect[4..9], values from
  // Research_Results/Doors/CSBwin_Door_Tables.json, not compared with DOS):
  // both halves are cut from the same closed panel and slide into the wall, so
  // each half shows its inner end, state * quarter-half columns wide.
  private void BlitSidewaysDoorHalves(Color32[] pixels, Color32[] art, Texture2D source,
      DosDoorPanelView view, Vector2Int dest, int depth, int lane, int state)
  {
    int half = depth == 1 ? 48 : depth == 2 ? 32 : 24;
    int dosLeft = depth == 1 ? 64 : depth == 2 ? 80 : 88;
    int trimLeft = view.x - dosLeft;
    int visible = state * (half / 4);
    int rows = source.height - view.sourceBottomClipRows;
    for (int side = 0; side < 2; side++)
    {
      int firstX = side == 0 ? dosLeft : dosLeft + 2 * half - visible;
      int sourceStart = side == 0 ? half - visible : half;
      for (int i = 0; i < visible; i++)
      {
        int sourceColumn = sourceStart + i - trimLeft;
        if (sourceColumn < 0 || sourceColumn >= source.width) continue;
        int dx = dest.x + (firstX + i - view.x);
        if (dx < 0 || dx >= DungeonViewportWidth) continue;
        for (int y = 0; y < rows; y++)
        {
          int dy = dest.y + y;
          if (dy < 0 || dy >= DungeonViewportHeight) continue;
          Color32 pixel = art[(source.height - 1 - y) * source.width + sourceColumn];
          if (pixel.a == 0) continue;
          pixel.a = 255;
          int destination = (PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx;
          pixels[destination] = pixel;
          if (lane != 0) RecordPaintedWallPixel(paintedLateralDoorDepths, destination, depth);
          if (depth == 1) f1MonsterHitPixels[destination] = null;
          if (depth <= wallSwitchHits[destination].depth) wallSwitchHits[destination] = default;
        }
      }
    }
  }

  // A closed door shows what is behind it where its F1 panel is transparent
  // (DOS draws the far side first, then the panel with colour 10 see-through).
  // Interior = more than 4 px from the panel edge, so the transparent bottom
  // rows and corners of the wooden and iron panels do not count.
  private readonly Dictionary<string, bool> doorSeeThroughCache = new Dictionary<string, bool>();

  private bool IsDoorPanelSeeThrough(DungeonMap.DoorData door)
  {
    string key = door.GraphicSet + "|" + door.OrnamentOrdinal + "|" + previewDungeonLevel;
    if (doorSeeThroughCache.TryGetValue(key, out bool cached)) return cached;
    bool seeThrough = false;
    try
    {
      DosDoorPanelRoot root = ReadDosDoorPanelRegistry();
      DosDoorPanelView view = null;
      foreach (var entry in root.views)
      {
        if (entry == null || entry.graphicSet != door.GraphicSet || entry.depth != 1
            || entry.ornamentOrdinal != door.OrnamentOrdinal
            || (door.OrnamentOrdinal != 0 && entry.level != previewDungeonLevel)) continue;
        view = entry;
        break;
      }
      Texture2D source = view == null ? null : ResolveDosDoorPanelArtwork(root, view, generatedDoorPanels);
      if (source != null)
      {
        Color32[] art = source.GetPixels32();
        for (int y = 4; y < source.height - 4 && !seeThrough; y++)
          for (int x = 4; x < source.width - 4; x++)
            if (art[y * source.width + x].a == 0) { seeThrough = true; break; }
      }
    }
    catch (System.Exception ex)
    { ReportDoorArtworkProblem("door see-through check: " + ex.Message); }
    doorSeeThroughCache[key] = seeThrough;
    return seeThrough;
  }

  // Adjacent F1/F2 panels share the front artwork, state, lift and clipped blit.
  // Side-lane sight check is a candidate pending DOS occlusion regression.
  private bool TryGetDoorPanelCell(int depth, int lane, out Viewport17Cell cell)
  {
    if (lane == 0) return TryGetFrontDoorCell(depth, out cell);
    cell = default;
    if (previewMiniMap == null || depth < 1 || depth > 3 || (lane != -1 && lane != 1)) return false;
    if (IsViewport17Solid(SampleViewport17Cell(lane, depth - 1))) return false;
    cell = SampleViewport17Cell(lane, depth);
    if (!cell.IsInside) return false;
    DungeonTile tile = previewMiniMap.GetTile(cell.MapX, cell.MapY);
    if (tile == null || tile.SourceType != DungeonSourceTileType.Door) return false;
    bool northSouth = (tile.Raw & 8) != 0;
    bool facingNorthSouth = previewFacing == DungeonFacing.North
        || previewFacing == DungeonFacing.South;
    return northSouth == facingNorthSouth;
  }

  private bool TryGetFrontDoorCell(int depth, out Viewport17Cell cell)
  {
    cell = default;
    if (previewMiniMap == null || depth < 1 || depth > 3
        || !IsCenterSightLineOpenBefore(depth)) return false;
    cell = SampleViewport17Cell(0, depth);
    if (!cell.IsInside) return false;
    DungeonTile tile = previewMiniMap.GetTile(cell.MapX, cell.MapY);
    if (tile == null || tile.SourceType != DungeonSourceTileType.Door) return false;

    // Original door aspect: bit 3 selects the passage axis. A perpendicular
    // view is the separate door-side aspect, not two front-facing jambs.
    bool northSouth = (tile.Raw & 8) != 0;
    bool facingNorthSouth = previewFacing == DungeonFacing.North
        || previewFacing == DungeonFacing.South;
    return northSouth == facingNorthSouth;
  }

  private bool TryGetDosDoorFrameView(int depth, out DosDoorFramePreviewView view)
  {
    view = null;
    try
    {
      var data = JsonUtility.FromJson<DosDoorFramePreviewRoot>(
          File.ReadAllText(DosDoorFramePreviewDataPath));
      if (data == null || data.schemaVersion != 1 || data.views == null)
        throw new System.IO.InvalidDataException("invalid door frame registry");
      foreach (var candidate in data.views)
      {
        if (candidate == null || candidate.depth != depth) continue;
        if (view != null) throw new System.IO.InvalidDataException("duplicate door depth " + depth);
        view = candidate;
      }
      if (view == null)
      {
        // S2/S3 are deliberately not registered until their geometry is verified.
        ReportDoorArtworkProblem("no verified regular door frame geometry for S" + depth);
        return false;
      }
      if (view.width <= 0 || view.height <= 0 || string.IsNullOrEmpty(view.path)
          || view.leftX < 0 || view.rightX < 0 || view.topY < 0
          || view.leftX + view.width > DungeonViewportWidth
          || view.rightX + view.width > DungeonViewportWidth
          || view.topY + view.height > DungeonViewportHeight)
        throw new System.IO.InvalidDataException("invalid door frame geometry for S" + depth);
      return true;
    }
    catch (System.Exception ex)
    {
      view = null;
      ReportDoorArtworkProblem(DosDoorFramePreviewDataPath + ": " + ex.Message);
      return false;
    }
  }

  private bool TryGetDosDoorFrameOffset(OrnamentCalibrationJsonStore calibration,
      string key, out Vector2Int offset)
  {
    offset = Vector2Int.zero;
    bool found = false;
    foreach (var entry in calibration.offsets)
    {
      if (entry == null || !string.Equals(entry.key, key,
          System.StringComparison.OrdinalIgnoreCase)) continue;
      if (found)
      {
        ReportDoorArtworkProblem("duplicate calibration key " + key);
        return false;
      }
      found = true;
      offset = new Vector2Int(entry.dx, entry.dy);
    }
    if (dosDoorFrameOffsetDrafts.TryGetValue(key, out Vector2Int draft)) offset = draft;
    return true;
  }

  private void BlitDosDoorJambsAtDepth(Color32[] pixels, int depth)
  {
    if (pixels == null || !TryGetFrontDoorCell(depth, out Viewport17Cell cell)
        || !TryGetDosDoorFrameView(depth, out DosDoorFramePreviewView view)) return;
    Texture2D source = LoadDoorFrameTexture(view.path, view.width, view.height);
    if (source == null || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    Color32[] art = source.GetPixels32();
    for (int side = 0; side < 2; side++)
    {
      bool mirror = side == 1;
      string sideName = mirror ? "Right" : "Left";
      string key = "DoorFrameProjection:S" + depth + ":" + sideName;
      string feature = MakePreviewFeatureKey("DoorFrame:" + previewDungeonLevel
          + ":S" + depth + ":" + sideName, cell.MapX, cell.MapY, null);
      var reference = new Vector2Int(mirror ? view.rightX : view.leftX, view.topY);
      BlitDosDoorFrameProjection(pixels, source, art, calibration, key, feature,
          "Door " + ShortProjectionLabel(sideName) + " S" + depth, reference, mirror);
    }
  }

  private void BlitDosDoorFrameProjection(Color32[] pixels, Texture2D source,
      Color32[] art, OrnamentCalibrationJsonStore calibration, string key,
      string feature, string caption, Vector2Int reference, bool mirror, int wallDepth = -1,
      int firstColumn = 0, int endColumn = int.MaxValue)
  {
      if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return;
      renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
      {
        caption = caption,
        featureKey = feature, offsetKey = key, reference = reference, offset = offset,
        inspectionSource = source, inspectionMirror = mirror
      });
      if (!IsPreviewFeatureEnabled(feature)) return;
      Vector2Int dest = reference + offset;
      // Native, unscaled 1:1 colour copy, horizontally mirrored for the right.
      // Original DOS key transparency is binary: nonzero alpha is painted.
      // The supplied F1 artwork has partially opaque pixels whose RGB values
      // match the DOS reference exactly, so promote painted pixels to opaque.
      for (int y = 0; y < source.height; y++)
      {
        int dy = dest.y + y;
        if (dy < 0 || dy >= DungeonViewportHeight) continue;
        for (int x = firstColumn; x < Mathf.Min(source.width, endColumn); x++)
        {
          int dx = dest.x + x;
          if (dx < 0 || dx >= DungeonViewportWidth) continue;
          int sx = mirror ? source.width - 1 - x : x;
          Color32 pixel = art[(source.height - 1 - y) * source.width + sx];
          if (pixel.a == 0) continue;
          pixel.a = 255;
          int destination = (PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx;
          pixels[destination] = pixel;
          if (wallDepth >= 0) RecordPaintedWallPixel(paintedWallDepths, destination, wallDepth);
        }
      }
  }

  // D15: native perpendicular view while occupying an open door tile.
  // DOS reference viewport (224x136): X=96, Y=0, 32x123.
  // The supplied artwork is asymmetric; opposite facing still needs DOS verification.
  private void BlitDosOccupiedDoorWall(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null || previewMiniMap == null
        || !previewMiniMap.IsInside(previewX, previewY)) return;
    DungeonTile tile = previewMiniMap.GetTile(previewX, previewY);
    if (tile == null || tile.SourceType != DungeonSourceTileType.Door) return;
    bool northSouth = (tile.Raw & 8) != 0;
    bool facingNorthSouth = previewFacing == DungeonFacing.North
        || previewFacing == DungeonFacing.South;
    if (northSouth == facingNorthSouth) return;
    // The occupied-tile jamb is structural, not the moving panel. Do not
    // suppress it on an animation state or missing dynamic door record.
    const string path = "Assets/Art/Doors/Door Wall_F0_32_123.png";
    Texture2D source = LoadDoorFrameTexture(path, 32, 123);
    if (source == null || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    string key = "DoorOccupiedWallProjection:S0";
    string feature = MakePreviewFeatureKey("DoorOccupiedWall:" + previewDungeonLevel + ":S0",
        previewX, previewY, null);
    BlitDosDoorFrameProjection(pixels, source, source.GetPixels32(), calibration,
        key, feature, "Door Wall S0", new Vector2Int(96, 0), false, wallDepth: 0);
  }

  private void BlitDosF3LateralDoors(Color32[] pixels)
  {
    BlitDosDoorLateralFramesAtDepth(pixels, 3);
    BlitDosDoorPanels(pixels, lateralDepth: 3);
    if (TryGetDoorPanelCell(3, 1, out Viewport17Cell cell)
        && TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration))
      BlitDosF3RightDoorButton(pixels, cell, calibration);
  }

  private void BlitDosDoorLateralFramesAtDepth(Color32[] pixels, int depth)
  {
    if (pixels == null || previewMiniMap == null) return;
    DosDoorLateralFrameRoot root;
    try
    {
      root = JsonUtility.FromJson<DosDoorLateralFrameRoot>(File.ReadAllText(DosDoorLateralFrameDataPath));
      if (root == null || root.schemaVersion != 1 || root.views == null)
        throw new System.IO.InvalidDataException("invalid lateral door frame registry");
    }
    catch (System.Exception ex)
    { ReportDoorArtworkProblem(DosDoorLateralFrameDataPath + ": " + ex.Message); return; }
    foreach (var view in root.views)
    {
      if (view == null || view.depth != depth) continue;
      if (view.lane <= 0 || view.width <= 0 || view.height <= 0 || string.IsNullOrEmpty(view.path))
      { ReportDoorArtworkProblem("invalid lateral door frame projection"); continue; }
      for (int side = -1; side <= 1; side += 2)
      {
        Viewport17Cell cell = SampleViewport17Cell(side * view.lane, depth);
        if (!cell.IsInside) continue;
        DungeonTile tile = previewMiniMap.GetTile(cell.MapX, cell.MapY);
        if (tile == null || tile.SourceType != DungeonSourceTileType.Door) continue;
        bool northSouth = (tile.Raw & 8) != 0;
        bool facingNorthSouth = previewFacing == DungeonFacing.North || previewFacing == DungeonFacing.South;
        if (northSouth != facingNorthSouth) continue;
        Texture2D source = LoadDoorFrameTexture(view.path, view.width, view.height);
        if (source == null || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) continue;
        bool mirror = side > 0;
        string name = mirror ? "Right" : "Left";
        string slot = "D" + depth + ":Lane" + view.lane + ":" + name;
        string key = "DoorLateralFrameProjection:" + slot;
        string feature = MakePreviewFeatureKey("DoorLateralFrame:" + previewDungeonLevel + ":" + slot,
            cell.MapX, cell.MapY, null);
        Color32[] art = source.GetPixels32();
        BlitDosDoorFrameProjection(pixels, source, art, calibration,
            key, feature, "Door " + ShortProjectionLabel(name) + " F" + depth + " Side",
            new Vector2Int(mirror ? view.rightX : view.leftX, view.y), mirror);
        if (depth == 3 && side == 1 && view.lane == 1)
        {
          // A solid center cell leaves four columns of the inner jamb exposed.
          // DOS graphic 90 at (141,27), with visible columns 6 through 9.
          if (IsViewport17Solid(SampleViewport17Cell(0, depth)))
            BlitDosDoorFrameProjection(pixels, source, art, calibration, key + ":Inner",
                feature + ":Inner", "Door Inner Jamb F3 R", new Vector2Int(141, 27),
                false, firstColumn: 6, endColumn: 10);
        }
      }
    }
  }

  private void BlitDosF3RightDoorButton(Color32[] pixels, Viewport17Cell cell,
      OrnamentCalibrationJsonStore calibration)
  {
    if (!previewMiniMap.TryGetDoorData(cell.MapX, cell.MapY, out DungeonMap.DoorData door)
        || !door.HasButton || door.CurrentState < 0 || door.CurrentState > 4) return;

    const string key = "DoorButtonProjection:F3:Right";
    string feature = MakePreviewFeatureKey("DoorButton:F3:Right", cell.MapX, cell.MapY, null);
    if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return;
    RectInt rect = DosDoorButtonF3RightRect;
    renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
    {
      caption = "Door Button F3 R " + cell.MapX + "," + cell.MapY,
      featureKey = feature, offsetKey = key, reference = rect.position, offset = offset,
      inspectionSource = AssetDatabase.LoadAssetAtPath<Texture2D>(DosDoorButtonF1Path)
    });
    if (!IsPreviewFeatureEnabled(feature)) return;
    rect.position += offset;
    BlitDosScaledDoorButton(pixels, cell, rect, DosFloorFarPalette);
  }

  private void BlitDosDoorTopFrameAtDepth(Color32[] pixels, int depth, Viewport17Cell cell, int lane = 0)
  {
    // F3 has no separate top frame in the approved DOS projection.
    if (depth == 3) return;
    DosDoorTopFrameView view = null;
    try
    {
      var root = JsonUtility.FromJson<DosDoorTopFrameRoot>(File.ReadAllText(DosDoorTopFramePreviewDataPath));
      if (root == null || root.schemaVersion != 1 || root.views == null)
        throw new System.IO.InvalidDataException("invalid door top frame registry");
      foreach (var entry in root.views)
      {
        if (entry == null || entry.depth != depth) continue;
        if (view != null) throw new System.IO.InvalidDataException("duplicate door top frame depth");
        view = entry;
      }
      if (view == null)
      { ReportDoorArtworkProblem("no verified door top frame geometry for F" + depth); return; }
      if (view.width <= 0 || view.height <= 0 || view.x < 0 || view.y < 0
          || view.x + view.width > DungeonViewportWidth || view.y + view.height > DungeonViewportHeight
          || string.IsNullOrEmpty(view.path))
        throw new System.IO.InvalidDataException("invalid door top frame geometry");
    }
    catch (System.Exception ex)
    { ReportDoorArtworkProblem(DosDoorTopFramePreviewDataPath + ": " + ex.Message); return; }
    Texture2D source = LoadDoorFrameTexture(view.path, view.width, view.height);
    if (source == null || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    string laneSuffix = lane == 0 ? "" : (lane < 0 ? ":Left" : ":Right");
    string key = "DoorTopFrameProjection:F" + depth + laneSuffix;
    string feature = MakePreviewFeatureKey("DoorTopFrame:" + previewDungeonLevel + ":F" + depth + laneSuffix, cell.MapX, cell.MapY, null);
    if (!TryGetDosDoorFrameOffset(calibration, key, out Vector2Int offset)) return;
    bool mirror = false;
    foreach (var entry in calibration.offsets)
      if (entry != null && string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase))
        mirror = entry.doorTopMirror;
    if (dosDoorTopMirrorDrafts.TryGetValue(key, out bool mirrorDraft)) mirror = mirrorDraft;
    // Same lateral displacement as the door panel at this depth: F1 128 px and Y+2,
    // F2 112 px and Y+0 (BlitDosDoorPanels). Clip at viewport edges.
    int topFrameLanePitch = depth == 1 ? 128 : 112;
    int topFrameLateralY = depth == 1 && lane != 0 ? 2 : 0;
    var reference = new Vector2Int(view.x + lane * topFrameLanePitch, view.y + topFrameLateralY);
    renderedDosDoorFrameRows.Add(new DosDoorFramePreviewRow
    { caption = "Door Top Frame F" + depth + (lane == 0 ? "" : (lane < 0 ? " L" : " R")), featureKey = feature, offsetKey = key, reference = reference, offset = offset, inspectionSource = source, inspectionMirror = mirror, allowTopMirror = true });
    if (!IsPreviewFeatureEnabled(feature)) return;
    Vector2Int dest = reference + offset;
    Color32[] art = source.GetPixels32();
    for (int y = 0; y < source.height; y++)
    {
      int dy = dest.y + y;
      if (dy < 0 || dy >= DungeonViewportHeight) continue;
      for (int x = 0; x < source.width; x++)
      {
        int dx = dest.x + x;
        if (dx < 0 || dx >= DungeonViewportWidth) continue;
        Color32 pixel = art[(source.height - 1 - y) * source.width + (mirror ? source.width - 1 - x : x)];
        if (pixel.a == 0) continue;
        pixel.a = 255;
        pixels[(PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx] = pixel;
      }
    }
  }

  private void DrawDosDoorFrameRows(float pitAndPortcullisCaptionWidth)
  {
    if (championSheetVisible || editModePreviewTexture == null
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing) return;
    bool refresh = false;
    foreach (var row in renderedDosDoorFrameRows.ToArray())
    {
      EditorGUILayout.BeginHorizontal();
      var style = new GUIStyle(EditorStyles.boldLabel);
      style.normal.textColor = Color.magenta;
      DrawFeatureInspectionCaption(row.caption, style, row.inspectionSource, row.inspectionMirror,
          row.inspectionTopClip, row.inspectionBottomClip,
          minimumWidth: IsPortcullisCalibrationCaption(row.caption) ? pitAndPortcullisCaptionWidth : 0f);
      bool enabled = IsPreviewFeatureEnabled(row.featureKey);
      bool nextEnabled = DrawCompactMouseOnlyToggle("Set", enabled, false);
      bool dirty = dosDoorFrameOffsetDrafts.ContainsKey(row.offsetKey) || dosDoorTopMirrorDrafts.ContainsKey(row.offsetKey);
      Vector2Int currentOffset = dosDoorFrameOffsetDrafts.TryGetValue(row.offsetKey, out Vector2Int pendingOffset)
          ? pendingOffset : row.offset;
      Vector2Int current = row.reference + currentOffset;
      int x = current.x, y = current.y;
      DrawIntStepperInline("X", ref x, 1, dirty, true, 19f, 34f);
      DrawIntStepperInline("Y", ref y, 1, dirty, true, 19f, 34f);
      bool currentMirror = dosDoorTopMirrorDrafts.TryGetValue(row.offsetKey, out bool pendingMirror)
          ? pendingMirror : row.inspectionMirror;
      bool nextMirror = currentMirror;
      if (row.allowTopMirror)
        nextMirror = DrawCompactMouseOnlyToggle("Mirror", currentMirror, true);
      // A top-track Apply commits on mouse-down, just like its Mirror toggle.
      // It must not depend on retaining an IMGUI hot-control through a preview rebuild.
      bool apply;
      if (row.allowTopMirror)
      {
        Rect applyRect = GUILayoutUtility.GetRect(new GUIContent("Apply"), GUI.skin.button, GUILayout.Width(58f));
        Event e = Event.current;
        apply = e != null && e.type == EventType.MouseDown && e.button == 0
            && applyRect.Contains(e.mousePosition) && GUI.enabled;
        if (apply)
        {
          GUI.FocusControl(null);
          GUIUtility.keyboardControl = 0;
          e.Use();
        }
        GUI.Button(applyRect, "Apply");
      }
      else apply = GUILayout.Button("Apply", GUILayout.Width(58f));
      NoteContentRight();
      EditorGUILayout.EndHorizontal();
      if (enabled != nextEnabled)
      {
        SetPreviewFeatureEnabled(row.featureKey, nextEnabled);
        previewEnabledChangedThisFrame = true;
        refresh = true;
      }
      var next = new Vector2Int(Mathf.Clamp(x, -PreviewWidth, PreviewWidth),
          Mathf.Clamp(y, -PreviewHeight, PreviewHeight)) - row.reference;
      if (next != currentOffset)
      {
        dosDoorFrameOffsetDrafts[row.offsetKey] = next;
        refresh = true;
      }
      if (row.allowTopMirror && nextMirror != currentMirror)
      {
        dosDoorTopMirrorDrafts[row.offsetKey] = nextMirror;
        refresh = true;
      }
      if (apply)
      {
        // Keep the actual pending values until persistence is confirmed.
        if (row.allowTopMirror)
        {
          dosDoorFrameOffsetDrafts[row.offsetKey] = next;
          dosDoorTopMirrorDrafts[row.offsetKey] = nextMirror;
        }
        bool saved = SaveStrictDosOffset(row.offsetKey, next, row.allowTopMirror ? (bool?)nextMirror : null);
        if (saved && row.allowTopMirror)
          saved = VerifySavedDoorTopOffset(row.offsetKey, next, nextMirror);
        if (saved)
        {
          dosDoorFrameOffsetDrafts.Remove(row.offsetKey);
          dosDoorTopMirrorDrafts.Remove(row.offsetKey);
        }
        if (row.allowTopMirror)
          ShowNotification(new GUIContent(saved ? row.caption + " saved" : row.caption + " NOT saved — check Console"));
        refresh = true;
      }
    }
    if (refresh)
    {
      previewPositionChangedThisFrame = true;
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
  }

  private static bool VerifySavedDoorTopOffset(string key, Vector2Int offset, bool mirror)
  {
    if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore data)) return false;
    int matches = 0;
    bool valuesMatch = false;
    foreach (var entry in data.offsets)
    {
      if (entry == null || !string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase)) continue;
      matches++;
      valuesMatch = entry.dx == offset.x && entry.dy == offset.y && entry.doorTopMirror == mirror;
    }
    if (matches == 1 && valuesMatch) return true;
    LogMissingArtworkCyan("ViewEdit: Door Top Frame Apply readback failed for " + key);
    return false;
  }

  // One step out of the doorway without waiting to turn. The monster faces the
  // way it goes, so its back shows (owner 2026-12-31). False when there is no
  // square to go to.
  private bool TryLeapFromPreviewDoor(DosMonsterPlacementRow monster)
  {
    Vector2Int escape = FindPreviewDoorEscape(monster);
    if (escape == Vector2Int.zero) return false;
    DosMonsterBehaviourPreview.ForgetAttack(monster.level, monster.x, monster.y, monster.type);
    monster.x += escape.x;
    monster.y += escape.y;
    monster.facing = GetMonsterStepFacing(escape.x, escape.y).ToString();
    // Keeps its back to the door for a moment instead of turning round at once.
    monster.lastDetectedParty = null;
    monster.nextTurnTime = monster.nextMoveTime = GameTime + LeapBackShownSeconds;
    monster.retreatFromDoor = false;
    PlayMonsterMovementCue(monster);
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
    return true;
  }

  private const double LeapBackShownSeconds = 2.0;

  // The open neighbouring square farthest from the party, or zero.
  private Vector2Int FindPreviewDoorEscape(DosMonsterPlacementRow monster)
  {
    Vector2Int escape = Vector2Int.zero;
    int farthest = -1;
    for (int direction = 0; direction < 4; direction++)
    {
      DungeonMap.GetForwardOffset((DungeonFacing)direction, out int dx, out int dy);
      int x = monster.x + dx, y = monster.y + dy;
      if (!CanPreviewMonsterEnter(x, y)) continue;
      int distance = Mathf.Abs(x - previewX) + Mathf.Abs(y - previewY);
      if (distance <= farthest) continue;
      farthest = distance;
      escape = new Vector2Int(dx, dy);
    }
    return escape;
  }

  private MonsterStepResult TryRetreatFromPreviewDoor(DosMonsterPlacementRow monster, double now)
  {
    Vector2Int escape = FindPreviewDoorEscape(monster);
    MonsterStepResult step = TryStepPreviewMonster(monster, escape.x, escape.y, now);
    monster.retreatFromDoor = step == MonsterStepResult.Turned;
    return step;
  }

  private void BlitClosingDoorOccupants(Color32[] pixels, int depth)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    foreach (var pixel in doorwayMonsterPixels)
    {
      if (pixel.depth != depth) continue;
      int closerMonster = paintedMonsterDepths[pixel.index];
      if (closerMonster != 0 && closerMonster < depth) continue;
      pixels[pixel.index] = pixel.color;
      if (pixel.hit != null) f1MonsterHitPixels[pixel.index] = pixel.hit;
    }
  }

  private static void ReportDoorArtworkProblem(string message)
  {
    if (DoorArtworkDiagnostics.Add(message))
      LogMissingArtworkCyan("DOS DOOR: " + message);
  }

  private static Texture2D LoadDoorFrameTexture(string path, int width, int height)
  {
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable || texture.width != width || texture.height != height)
    {
      string actual = texture == null ? "not imported" : texture.width + "x" + texture.height + ", readable=" + texture.isReadable;
      ReportDoorArtworkProblem("missing or invalid readable native artwork " + path
          + " (expected " + width + "x" + height + "; actual " + actual + "); not drawn (no fallback)");
      return null;
    }
    return texture;
  }

  private static bool IsPortcullisCalibrationCaption(string caption) =>
      caption.StartsWith("Portcullis ", System.StringComparison.Ordinal);

  private float GetPitAndPortcullisCaptionWidth()
  {
    float width = 0f;
    foreach (var row in renderedDosFloorRows)
      if (IsFloorPitCalibrationCaption(row.caption))
        width = Mathf.Max(width, EditorStyles.boldLabel.CalcSize(new GUIContent(row.caption)).x + 3f);
    foreach (var row in renderedDosDoorFrameRows)
      if (IsPortcullisCalibrationCaption(row.caption))
        width = Mathf.Max(width, EditorStyles.boldLabel.CalcSize(new GUIContent(row.caption)).x + 3f);
    return width;
  }

  private bool IsLevelOnePortcullisLever(WallOrnamentPlacement control)
  {
    // Verified from the party pose Level 1 (4,11) North.
    return previewDungeonLevel == 1 && control.x == 4 && control.y == 10 && control.wall == "South";
  }

  private bool TryGetLastOpenedDoorKeyDrop(out FloorItemPlacement placement)
  {
    placement = null;
    if (Application.isPlaying || championSheetVisible || previewMiniMap == null)
      return false;

    if (!previewMiniMap.TryGetLastOpenedDoorKeyLock(out Vector2Int door,
        out Vector2Int wall, out DungeonFacing face, out int keyIcon))
      return false;

    DungeonMap.GetForwardOffset(face, out int fx, out int fy);
    int x = wall.x + fx, y = wall.y + fy;
    if (!PreviewTileIsOpen(x, y))
      return false;

    DungeonFacing towardLock = OppositePreviewFacing(face);
    DungeonMap.GetRightOffset(towardLock, out int rx, out int ry);
    bool right = (door.x - x) * rx + (door.y - y) * ry > 0;
    return TryCreateDoorKeyDrop(door, keyIcon, x, y, towardLock, right, out placement);
  }

  // Tools > Give Key (Alt+Y): drops the key for the key lock straight ahead (F1)
  // on the party square, like clicking that lock with an empty cursor.
  [MenuItem("Tools/Give Key &y", false, 109)]
  private static void GiveKeyMenu()
  {
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
      if (window.GiveKeyForFrontLock()) return;
    ShowInfo("GIVE KEY: open ViewEdit first");
  }

  [MenuItem("Tools/Give Key &y", true, 133)]
  private static bool CanGiveKeyMenu() => !Application.isPlaying;

  // The button: the lock straight ahead first, then the last opened door's key.
  // It stays clickable so that it can say why there is no key to give.
  private void GiveKeyFromButton()
  {
    if (!championSheetVisible && previewMiniMap != null && !HasFrontLock()
        && TryGetLastOpenedDoorKeyDrop(out FloorItemPlacement keyDrop))
    {
      GiveDoorKey(keyDrop);
      return;
    }
    if (!GiveKeyForFrontLock()) ShowInfo("GIVE KEY: close the champion sheet first");
  }

  private bool HasFrontLock() => renderedDosWallOrnaments.Exists(IsFrontLock);

  private static bool IsFrontLock(RenderedDosWallOrnament hit) =>
      hit.view == 14 && hit.family != null
      && (hit.family.EndsWith("Lock", System.StringComparison.OrdinalIgnoreCase)
          || hit.family.EndsWith("Keyhole", System.StringComparison.OrdinalIgnoreCase));

  private bool GiveKeyForFrontLock()
  {
    if (championSheetVisible || previewMiniMap == null) return false;
    bool found = false;
    Vector2 point = default;
    for (int i = renderedDosWallOrnaments.Count - 1; i >= 0 && !found; --i)
    {
      RenderedDosWallOrnament hit = renderedDosWallOrnaments[i];
      if (!IsFrontLock(hit)) continue;
      point = hit.screenBounds.center;
      found = true;
    }
    string problem = null;
    if (!found || !TryGetRenderedFrontLock(point.x, point.y, out WallOrnamentPlacement lockPlacement))
      problem = "no key lock straight ahead";
    else if (!lockPlacement.wallTilePlacement
        || !System.Enum.TryParse(lockPlacement.wall, out DungeonFacing face)
        || !previewMiniMap.TryGetKeyForLock(lockPlacement.x, lockPlacement.y, (int)face,
            lockPlacement.ornamentOrdinal, out Vector2Int door, out int keyIcon))
      problem = "this lock needs no key now";
    else if (TryCreateDoorKeyDrop(door, keyIcon, previewX, previewY, previewFacing,
        point.x >= 112f, out FloorItemPlacement placement))
    {
      GiveDoorKey(placement);
      return true;
    }
    else
      problem = "the key was already dropped";
    Debug.Log("GIVE KEY: " + problem + ".");
    ShowInfo("GIVE KEY: " + problem);
    return true;
  }

  private bool TryCreateDoorKeyDrop(Vector2Int door, int keyIcon, int x, int y,
      DungeonFacing facing, bool right, out FloorItemPlacement placement)
  {
    placement = null;
    string baseId = "give-key:" + previewDungeonLevel + ":" + door.x + "," + door.y;
    string id = baseId;
    for (int copy = 1; previewItemInstances.TryGetValue(id, out ItemInstance existing); copy++)
    {
      if (existing.Location != "Consumed")
        return false;
      id = baseId + ":" + copy;
    }

    placement = new FloorItemPlacement
    {
      instanceId = id,
      type = DosKeyNames[keyIcon - 176],
      level = previewDungeonLevel,
      x = x,
      y = y,
      cell = FloorCornerForFacing(facing, right)
    };
    return true;
  }

  private void GiveDoorKey(FloorItemPlacement placement)
  {
    if (GetFloorItemTexture(placement) == null)
      return;

    string id = placement.instanceId;
    if (EnsureWorldItemInstance(id, placement.type, "Floor",
        placement.level, placement.x, placement.y, placement.cell) == null)
      return;
    previewMovedFloorItems.Add(id, placement);
    previewMovedFloorItemOrder.Add(id);
    AudioClip dropSound = AssetDatabase.LoadAssetAtPath<AudioClip>(KeyDropSoundPath);
    if (dropSound != null)
      PlayEditorPreviewClip(dropSound);
    else
      LogMissingArtworkCyan("GIVE KEY: missing audio " + KeyDropSoundPath + ".");
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }
}
