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

// Part of ViewportLayoutEditor (partial class). Floor items, pickup, throwing, missiles, torches.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void RestoreOriginalFloorTestItemsAfterReload()
  {
    lastKeyUndo = null;
    previewPickedFloorItemIds.Clear();
    previewMovedFloorItems.Clear();
    previewMovedFloorItemOrder.Clear();
    previewHeldFloorItemId = null;
    previewHeldFloorItem = null;
    previewHeldFloorItemCursor = null;
    previewFloorPickupCompleted = false;
    // Remove only the synthetic sword created by older diagnostic builds.
    previewItemInstances.Remove("diagnostic:samurai-sword:reload");
    foreach (FloorItemPlacement item in HallOfChampionsFloorItems)
      previewItemInstances.Remove(GetFloorItemInstanceId(item));
    foreach (FloorItemPlacement item in HallOfChampionsFloorItems)
      previewDisabledFeatureKeys.Remove(GetFloorItemFeatureKey(item));
  }

  [MenuItem("Tools/Check Original Ground Items", false, 104)]
  private static void CheckOriginalGroundItemsMenu()
  {
    FloorItemPlacement[] all = HallOfChampionsFloorItems;
    Debug.Log("FLOOR ITEM CHECK: original pickable source records: " + all.Length);
    ViewportLayoutEditor[] windows = Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    foreach (ViewportLayoutEditor window in windows)
    {
      window.EnsurePreviewMiniMapLoaded();
      Debug.Log("FLOOR ITEM CHECK: level=" + window.previewDungeonLevel
          + ", player=(" + window.previewX + "," + window.previewY + ") facing="
          + window.previewFacing + ", activeFloorItems=" + window.GetCurrentFloorItems().Length);
      foreach (FloorItemPlacement item in all)
      {
        if (item.level != window.previewDungeonLevel) continue;
        if (!window.TryProjectFloorItem(item, out FloorItemDepth depth, out bool right)) continue;
        GroundArtworkEntry art = window.GetRegisteredGroundArtwork(item.type);
        Debug.Log("FLOOR ITEM CHECK: " + item.instanceId + " " + item.type
            + " tile=(" + item.x + "," + item.y + ") corner=" + item.cell
            + ", depth=" + depth + ", right=" + right
            + ", registry=" + (art == null ? "MISSING" : art.groundF1Path)
            + ", picked=" + window.previewPickedFloorItemIds.Contains(item.instanceId));
      }
    }
  }

  [MenuItem("Tools/Restore Original Ground Items", false, 120)]
  private static void RestoreOriginalGroundItemsMenu()
  {
    ViewportLayoutEditor[] windows = Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    foreach (ViewportLayoutEditor window in windows)
    {
      window.RestoreOriginalFloorTestItemsAfterReload();
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
      HideHeldItemPointerOverlay();
      window.RefreshEditModePreview(); window.Repaint();
    }
    Debug.Log("FLOOR ITEMS: Restored original item placements from authoritative map records.");
  }

  // Shared throw sound: assigned and adjusted through DungeonAudioSettings.
  // Missing references are errors; never search for or substitute other clips.
  private void PlayItemThrowSound()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings == null)
    {
      Debug.LogError("ITEM THROW SOUND: DungeonAudioSettings asset missing.");
      return;
    }
    if (settings.itemThrowSound == null)
    {
      Debug.LogError("ITEM THROW SOUND: assign Combat_Attack.wav to AudioSettings > Item Throw Sound.");
      return;
    }
    AudioClip clip = GetVolumeAdjustedPreviewClip(settings.itemThrowSound,
        settings.itemThrowVolume, ref cachedThrowPreviewClip, ref cachedThrowPreviewVolume);
    if (clip != null) PlayResolvedEditorPreviewClip(clip);
  }
  private float ItemImpactVolumeAtDistance(int distance)
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings == null)
    {
      Debug.LogError("ITEM IMPACT: DungeonAudioSettings asset is missing; "
          + "cannot play impact without configured distance volume.");
      return -1f;
    }
    switch (distance)
    {
      case 0:
      case 1: return Mathf.Clamp01(settings.itemImpactF1Volume);
      case 2: return Mathf.Clamp01(settings.itemImpactF2Volume);
      case 3:
      case 4:
      case 5:
      case 6: return Mathf.Clamp01(settings.itemImpactF3Volume);
      default:
        Debug.LogError("ITEM IMPACT: illegal throw distance " + distance
            + "; maximum is 6 tiles.");
        return -1f;
    }
  }

  private void PlayItemLandingThudSound(ThrownItemSoundCategory category, int distance)
  {
    if (distance < 0 || distance > MaximumItemThrowDistance)
    {
      Debug.LogError("ITEM IMPACT: invalid impact distance " + distance);
      return;
    }
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings == null)
    {
      Debug.LogError("ITEM IMPACT: DungeonAudioSettings asset missing.");
      return;
    }
    bool weapon = category == ThrownItemSoundCategory.Weapon;
    // Armor impacts use Wooden_Thud, not Metallic_Thud.
    AudioClip source = weapon ? settings.weaponImpactSound : settings.otherItemImpactSound;
    if (source == null)
    {
      Debug.LogError(weapon
          ? "ITEM IMPACT: assign Metallic_Thud.wav to AudioSettings > Weapon Impact Sound."
          : "ITEM IMPACT: assign Wooden_Thud.wav to AudioSettings > Other Item Impact Sound.");
      return;
    }
    float distanceVolume = ItemImpactVolumeAtDistance(distance);
    if (distanceVolume < 0f) return;
    float baseVolume = weapon ? settings.weaponImpactVolume : settings.otherItemImpactVolume;
    float volume = Mathf.Clamp01(baseVolume) * distanceVolume;
    source = ResolvePreviewClip(source, ref volume);
    if (volume <= 0f) return;
    AudioClip adjusted;
    if (category == ThrownItemSoundCategory.Weapon)
      adjusted = GetVolumeAdjustedPreviewClip(source, volume,
          ref cachedWeaponThudPreviewClip, ref cachedWeaponThudPreviewVolume, resolveLibraryOverride: false);
    else
      adjusted = GetVolumeAdjustedPreviewClip(source, volume,
          ref cachedOtherThudPreviewClip, ref cachedOtherThudPreviewVolume, resolveLibraryOverride: false);
    if (adjusted == null)
    {
      Debug.LogError("ITEM IMPACT: could not prepare assigned impact clip " + source.name);
      return;
    }
    PlayResolvedEditorPreviewClip(adjusted);
  }

  private bool TryGetReceivedItemAt(string owner, int x, int y,
      out ChampionReceivedItem received)
  {
    foreach (var item in previewReceivedChampionItems.Values)
      if (string.Equals(item.ownerHero, owner, System.StringComparison.OrdinalIgnoreCase)
          && item.slot.x == x && item.slot.y == y)
      {
        received = item;
        return true;
      }
    received = null;
    return false;
  }

  // Existing authored map/holder IDs already uniquely identify physical items.
  // Register them once, never replace a record during pickup or drop.
  private ItemInstance EnsureWorldItemInstance(string id, string type,
      string location, int level, int x, int y, string corner)
  {
    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type))
    {
      Debug.LogError("ITEM INSTANCE: missing physical item ID/type");
      return null;
    }
    if (previewItemInstances.TryGetValue(id, out ItemInstance existing))
    {
      if (!string.Equals(existing.ItemType, type, System.StringComparison.OrdinalIgnoreCase))
      {
        Debug.LogError("ITEM INSTANCE: type mismatch for " + id);
        return null;
      }
      return existing;
    }
    ItemInstance created = new ItemInstance {
      InstanceId = id, ItemType = type, Location = location,
      Level = level, TileX = x, TileY = y, FloorCorner = corner
    };
    previewItemInstances.Add(id, created);
    return created;
  }

  private static readonly Dictionary<string, string> s_pickupFloorCorner =
      new Dictionary<string, string>();

  // True = right lane, false = left lane, from the floor corner the item was
  // picked up from, seen from the current facing. False result: no corner known.
  private bool TryGetPickupLane(string instanceId, out bool right)
  {
    right = false;
    if (string.IsNullOrEmpty(instanceId)
        || !s_pickupFloorCorner.TryGetValue(instanceId, out string cell)
        || !TryGetFloorItemSubSquareOffset(cell, out int ox, out int oy)) return false;
    GetFloorItemViewBasis(previewFacing, out _, out _, out int rx, out int ry);
    int lateral = ox * rx + oy * ry;
    if (lateral == 0) return false;
    right = lateral > 0;
    return true;
  }

  private static void MoveItemInstance(ItemInstance item, string location,
      string owner = null, int slotX = -1, int slotY = -1,
      int level = -1, int tileX = -1, int tileY = -1, string corner = null)
  {
    // Immutable identity, item type, burning state and fuel are never touched.
    // Remember the floor corner an item was picked up from, so a throw can use
    // the same lane (owner rule 2026-12-18). Any other move forgets it.
    if (location == "Cursor" && item.Location == "Floor" && !string.IsNullOrEmpty(item.FloorCorner))
      s_pickupFloorCorner[item.InstanceId] = item.FloorCorner;
    else if (location != "Cursor")
      s_pickupFloorCorner.Remove(item.InstanceId);
    item.Location = location;
    item.OwnerChampion = owner;
    item.SlotX = slotX; item.SlotY = slotY;
    item.Level = level; item.TileX = tileX; item.TileY = tileY;
    item.FloorCorner = corner;
  }

  // The same outer-D2 tile decides the lane-end strip on either side.
  // No other S3 projection recipes exist. Viewer-relative cells rotate
  // with N/E/S/W.
  private static bool IsViewport17S3LaneEndBlockedByFloor(
      Viewport17Inspection inspection, int localSide)
  {
    return IsViewport17S3LaneEndCore(inspection, localSide)
        && !IsViewport17S3OuterSideSolid(inspection, localSide);
  }

  private static bool IsFloorOrCeiling(ViewportPiece piece)
  {
    return piece.Graphic == DungeonGraphicType.Floor
        || piece.Graphic == DungeonGraphicType.Ceiling
        || piece.Name == "Floor"
        || piece.Name == "Ceiling";
  }
  private void CaptureDosFloorPixelTrace(Color32[] pixels)
  {
    foreach (var trace in dosFloorPixelTrace)
    {
      trace.retained = 0;
      foreach (var pair in trace.written)
        if (pixels[pair.Key].Equals(pair.Value)) trace.retained++;
    }
  }
  private void ReportDosFloorPreview(string message)
  {
    if (dosFloorPreviewDiagnostics.Add(message)) LogMissingArtworkCyan("DOS FLOOR: " + message);
  }

  private bool IsFloorPixelOccluded(int index, int depthCode)
  {
    return IsWallPixelOccluding(paintedWallDepths[index], depthCode)
        || IsWallPixelOccluding(paintedLateralDoorDepths[index], depthCode);
  }

  private float GetViewEditItemCaptionWidth(GUIStyle style, string caption)
  {
    if (viewEditItemCaptionPoseX != previewX
        || viewEditItemCaptionPoseY != previewY
        || viewEditItemCaptionPoseLevel != previewDungeonLevel
        || viewEditItemCaptionPoseFacing != previewFacing)
    {
      viewEditItemCaptionPoseX = previewX;
      viewEditItemCaptionPoseY = previewY;
      viewEditItemCaptionPoseLevel = previewDungeonLevel;
      viewEditItemCaptionPoseFacing = previewFacing;
      viewEditItemCaptionMaxWidth = 0f;
      viewEditYellowNameMaxWidth = 0f;
    }

    float measured = style.CalcSize(new GUIContent(caption ?? string.Empty)).x + 4f;
    if (measured > viewEditItemCaptionMaxWidth)
    {
      viewEditItemCaptionMaxWidth = measured;
      // Earlier rows in this GUI pass may have used the previous maximum.
      // Repaint once more so ALL Set columns use the new longest caption.
      Repaint();
    }
    return viewEditItemCaptionMaxWidth;
  }








  // Champion mirror calibration controls position only. Historical Mirror
  // values in accepted references or live ViewEdit overrides must never
  // override the physical wall-side orientation chosen by the renderer.

  // Champion mirrors use the same wall-ornament ViewEdit calibration model.
  // F1 includes the portrait; F2/F3 show frames only. These rows change only the
  // projected ornament artwork, never the underlying V17 wall geometry.
  // Speed draft (owner 2026-12-13): a changed value is red until Apply, and is
  // dropped when the party moves to another map tile. -1 = nothing pending.
  private int speedDraftPerSquare = -1;
  private int speedDraftLevel, speedDraftX, speedDraftY;

  // Per square at top speed, measured in the owner's DOS recording.
  private const int DosRefDelayPerSquareMs = 280;

  private static GUIStyle ColorDelayRowStyle(GUIStyle source, Color color)
  {
    var style = new GUIStyle(source);
    style.normal.textColor = color;
    style.hover.textColor = color;
    style.active.textColor = color;
    style.focused.textColor = color;
    return style;
  }

  private void DrawGenericThrowViewEditControls()
  {
    // Shown per square; stored per half square, the flight step.
    int applied = GenericThrowDelayMs * 2;
    if (speedDraftPerSquare >= 0 && (speedDraftLevel != previewDungeonLevel
        || speedDraftX != previewX || speedDraftY != previewY))
    {
      speedDraftPerSquare = -1;
      GUI.FocusControl(null); // the text field must show the old value again
    }
    bool pending = speedDraftPerSquare >= 0;
    int shown = pending ? speedDraftPerSquare : applied;
    EditorGUILayout.BeginHorizontal();
    // Owner 2026-12-30: the row is yellow, and red when the value is not the
    // DOS value. Set on the styles: a content tint would darken the grey text.
    Color rowColor = shown == DosRefDelayPerSquareMs ? Color.yellow : Color.red;
    GUIStyle rowLabel = ColorDelayRowStyle(EditorStyles.label, rowColor);
    // Labels only as wide as their text, so the row stays tight.
    GUILayout.Label("Delay (ms)", rowLabel, GUILayout.ExpandWidth(false));
    int typed = EditorGUILayout.IntField(shown,
        ColorDelayRowStyle(EditorStyles.numberField, rowColor), GUILayout.Width(32f));
    // Owner 2026-12-30: the DOS value stays beside the input. One Apply: a
    // typed value if there is one, otherwise the DOS value.
    GUILayout.Label("Ref " + DosRefDelayPerSquareMs, rowLabel, GUILayout.ExpandWidth(false));
    bool clicked = GUILayout.Button("Apply",
        ColorDelayRowStyle(GUI.skin.button, rowColor), GUILayout.Width(50f));
    bool apply = pending && clicked;
    bool applyRef = !pending && clicked;
    NoteContentRight();
    EditorGUILayout.EndHorizontal();
    if (typed != shown)
    {
      speedDraftPerSquare = typed == applied ? -1 : Mathf.Clamp(typed, 0, 999);
      speedDraftLevel = previewDungeonLevel;
      speedDraftX = previewX;
      speedDraftY = previewY;
      Repaint();
    }
    if (applyRef)
    {
      GenericThrowDelayMs = DosRefDelayPerSquareMs / 2;
      GUI.FocusControl(null); // the text field must show the new value
      Repaint();
    }
    if (apply)
    {
      GenericThrowDelayMs = speedDraftPerSquare / 2; // at least 20 ms per half square
      speedDraftPerSquare = -1;
      GUI.FocusControl(null);
      Repaint();
    }
  }

  private static bool IsFloorPitCalibrationCaption(string caption) =>
      caption.StartsWith("Floor Pit ", System.StringComparison.Ordinal);

  private void BlitGroundDecoration(Color32[] pixels, Texture2D texture,
      int left, int displayY, bool mirror, int depth)
  {
    int bottom = DisplayYToUnityY(displayY, texture.height);
    Color32[] art = texture.GetPixels32();
    for (int y = 0; y < texture.height; y++)
    {
      int targetY = bottom + y;
      if (targetY < 0 || targetY >= PreviewHeight) continue;
      for (int x = 0; x < texture.width; x++)
      {
        int targetX = left + x;
        if (targetX < 0 || targetX >= DungeonViewportWidth) continue;
        Color32 ink = art[y * texture.width + (mirror ? texture.width - 1 - x : x)];
        int index = targetY * PreviewWidth + targetX;
        if (ink.a != 0 && !IsFloorPixelOccluded(index, depth))
          pixels[index] = ink;
      }
    }
  }

  // DOS floor pit graphics 49-63, named as DOS_Graphics_Named/index.html saves
  // them (owner 2027-01-02). Right lanes are the left artwork mirrored.
  // Rows 66/65 (F3) and 76 (F2 side) are estimates; adjust in ViewEdit.
  private readonly struct FloorPitView
  {
    public readonly int Depth, Lane, Top;
    public readonly string Projection, Open, Invisible;

    public FloorPitView(int depth, int lane, string projection, int top, string open, string invisible)
    {
      Depth = depth;
      Lane = lane;
      Projection = projection;
      Top = top;
      Open = open;
      Invisible = invisible;
    }
  }

  // Far to near. Lane is the distance to the side; 0 is straight ahead.
  private static readonly FloorPitView[] FloorPitViews =
  {
    new FloorPitView(3, 2, "FarS3", 65,
        "Floor_Pit_F3_far_side_22x10.png",
        null),
    new FloorPitView(3, 1, "S3", 66,
        "Floor_Pit_F3_side_78x8.png",
        null),
    new FloorPitView(3, 0, "F3", 66,
        "Floor_Pit_F3_center_64x8.png",
        null),
    new FloorPitView(2, 1, "S2", 76,
        "Floor_Pit_F2_side_72x13.png",
        "Invisible_Floor_Pit_F2_side_72x12.png"),
    new FloorPitView(2, 0, "F2", 77,
        "Floor_Pit_F2_center_92x12.png",
        "Invisible_Floor_Pit_F2_center_92x12.png"),
    new FloorPitView(1, 1, "S1", 93,
        "Floor_Pit_F1_side_57x24.png",
        "Invisible_Floor_Pit_F1_side_52x24.png"),
    new FloorPitView(1, 0, "F1", 93,
        "Floor_Pit_F1_center_139x24.png",
        "Invisible_Floor_Pit_F1_center_144x24.png"),
    new FloorPitView(0, 1, "S0", 126,
        "Floor_Pit_F0_side_24x10.png",
        "Invisible_Floor_Pit_F0_side_18x12.png"),
    new FloorPitView(0, 0, "F0", 127,
        "Floor_Pit_F0_center_170x9.png",
        "Invisible_Floor_Pit_F0_center_174x12.png"),
  };

  private void BlitNearFloorPits(Color32[] pixels)
  {
    if (previewMiniMap == null) return;
    foreach (FloorPitView view in FloorPitViews)
    {
      if (view.Lane == 0) BlitFloorPit(pixels, view, 0);
      else
      {
        BlitFloorPit(pixels, view, -view.Lane);
        BlitFloorPit(pixels, view, view.Lane);
      }
    }
  }

  private void BlitFloorPit(Color32[] pixels, FloorPitView view, int lane)
  {
    Viewport17Cell cell = SampleViewport17Cell(lane, view.Depth);
    if (!cell.IsInside) return;

    DungeonTile tile = previewMiniMap.GetTile(cell.MapX, cell.MapY);
    // 0x08 open, 0x04 invisible (drawn as an outline only).
    if (tile.SourceType != DungeonSourceTileType.Pit || (tile.Raw & 0x08) == 0) return;
    string file = (tile.Raw & 0x04) != 0 ? view.Invisible : view.Open;
    if (file == null) return;
    // Every nearer square of this lane must be open.
    for (int nearer = 1; nearer < view.Depth; nearer++)
    {
      Viewport17Cell between = SampleViewport17Cell(System.Math.Sign(lane), nearer);
      if (!PreviewTileIsOpen(between.MapX, between.MapY)) return;
    }

    string path = "Assets/Art/Walls/Pits/" + file;
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("FLOOR PIT: missing or invalid artwork " + path);
      return;
    }
    int width = texture.width, height = texture.height;

    string projection = lane == 0 ? view.Projection
        : view.Projection + (lane < 0 ? ":Left" : ":Right");
    string feature = MakePreviewFeatureKey("FloorPit:" + previewDungeonLevel + ":" + projection,
        cell.MapX, cell.MapY, null);
    string key = "FloorPitProjection:" + projection;
    if (!dosOrnamentOffsetDrafts.TryGetValue(key, out Vector2Int offset)
        && TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration))
    {
      var entry = calibration.offsets.Find(item =>
          item != null && string.Equals(item.key, key, System.StringComparison.OrdinalIgnoreCase));
      if (entry != null)
        offset = new Vector2Int(entry.dx, entry.dy);
    }

    int baseLeft = lane < 0 ? 0 : lane == 0 ? (DungeonViewportWidth - width) / 2 : DungeonViewportWidth - width;
    int baseTop = view.Top;
    // DOS view at level 1: the middle pit one square ahead sits at 43,94.
    if (view.Depth == 1 && lane == 0 && file == view.Open)
    {
      baseLeft++;
      baseTop++;
    }
    renderedDosFloorRows.Add(new DosFloorPreviewRow
    {
      caption = "Floor Pit " + ShortProjectionLabel(projection) + " "
          + cell.MapX + "," + cell.MapY + " " + ShortFacingLabel(previewFacing),
      featureKey = feature,
      offsetKey = key,
      offset = offset,
      coordinateOrigin = new Vector2Int(baseLeft, baseTop),
      inspectionSource = texture,
      inspectionMirror = lane > 0
    });
    if (!IsPreviewFeatureEnabled(feature)) return;

    int left = baseLeft + offset.x;
    int destinationTop = baseTop + offset.y;
    int depthCode = view.Depth == 0 ? 1 : view.Depth == 3 ? 3 : 2;
    Color32[] art = texture.GetPixels32();
    for (int sy = Mathf.Max(0, -destinationTop); sy < Mathf.Min(height, DungeonViewportHeight - destinationTop); sy++)
    {
      int row = DisplayYToUnityY(33 + destinationTop + sy, 1) * PreviewWidth + left;
      int sourceRow = (height - 1 - sy) * width;
      for (int x = Mathf.Max(0, -left); x < Mathf.Min(width, DungeonViewportWidth - left); x++)
      {
        int sourceX = lane > 0 ? width - 1 - x : x;
        Color32 pixel = art[sourceRow + sourceX];
        if (pixel.a == 0 || IsFloorPixelOccluded(row + x, depthCode)) continue;
        pixels[row + x] = pixel;
      }
    }
  }

  private static bool TryGetFloorItemSubSquareOffset(
      string cell,
      out int offsetX,
      out int offsetY)
  {
    // Dungeon Master N/E/S/W floor-item positions are corner slots.
    // Map Y increases south: N=NW, E=NE, S=SE, W=SW.
    offsetX = 0;
    offsetY = 0;
    switch ((cell ?? string.Empty).ToUpperInvariant())
    {
      case "N": offsetX = -1; offsetY = -1; return true;
      case "E": offsetX =  1; offsetY = -1; return true;
      case "S": offsetX =  1; offsetY =  1; return true;
      case "W": offsetX = -1; offsetY =  1; return true;
      default: return false;
    }
  }

  private static void GetFloorItemViewBasis(
      DungeonFacing facing,
      out int forwardX,
      out int forwardY,
      out int rightX,
      out int rightY)
  {
    DungeonMap.GetForwardOffset(facing, out forwardX, out forwardY);
    DungeonMap.GetRightOffset(facing, out rightX, out rightY);
  }
  private static string GetFloorItemInstanceId(FloorItemPlacement item)
  {
    return !string.IsNullOrEmpty(item.instanceId) ? item.instanceId
        : "0:" + item.type + ":" + item.x + ":" + item.y + ":" + item.cell;
  }

  private FloorItemPlacement[] GetCurrentFloorItems()
  {
    var items = new List<FloorItemPlacement>();
    foreach (FloorItemPlacement source in HallOfChampionsFloorItems)
    {
      string id = GetFloorItemInstanceId(source);
      if (source.level == previewDungeonLevel
          && !previewPickedFloorItemIds.Contains(id)
          && !IsResurrectedChampionMirrorItem(source)
          && !(previewFloorPickupCompleted && id == previewHeldFloorItemId))
        items.Add(source);
    }
    foreach (string id in previewMovedFloorItemOrder)
    {
      if (!previewMovedFloorItems.TryGetValue(id, out FloorItemPlacement moved))
      {
        Debug.LogError("FLOOR ITEM ORDER: ordered item '" + id + "' has no placement.");
        continue;
      }
      if (moved.level == previewDungeonLevel
          && !(previewFloorPickupCompleted && id == previewHeldFloorItemId))
        items.Add(moved);
    }
    return items.ToArray();
  }

  private bool TryProjectFloorItem(
      FloorItemPlacement item,
      out FloorItemDepth depth,
      out bool isRight)
  {
    depth = FloorItemDepth.SameTile;
    isRight = false;
    if (item == null || previewMiniMap == null)
      return false;

    GetFloorItemViewBasis(
        previewFacing,
        out int forwardX,
        out int forwardY,
        out int rightX,
        out int rightY);

    int dx = item.x - previewX;
    int dy = item.y - previewY;
    int forwardDistance = dx * forwardX + dy * forwardY;
    int lateralTileDistance = dx * rightX + dy * rightY;

    if (item.inWallRecess)
    {
      depth = (FloorItemDepth)forwardDistance;
      DungeonFacing recessFacing = OppositePreviewFacing(previewFacing);
      string face = FacingName(recessFacing);
      if (!DosOrnamentGeometryResolver.IsAlcoveItemView(forwardDistance, lateralTileDistance)
          || item.cell != ShortFacingLabel(recessFacing)
          || previewWallOrnaments == null)
        return false;
      isRight = lateralTileDistance > 0;
      foreach (WallOrnamentPlacement ornament in previewWallOrnaments)
        if (ornament != null && ornament.x == item.x && ornament.y == item.y
            && ornament.wall == face && IsVisibleItemRecess(ornament)
            && IsSharedWallFeatureVisible(item.x, item.y, face, true))
          return true;
      return false;
    }

    // The S3 lane can be reached through either near opening. The lane
    // itself must stay open, and the wall mask clips pixels at the corner.
    bool sideS3 = forwardDistance == 2 && Mathf.Abs(lateralTileDistance) == 1;
    if (!sideS3 && (lateralTileDistance != 0 || forwardDistance < 0 || forwardDistance > 3))
      return false;
    if (sideS3)
    {
      int laneX = rightX * lateralTileDistance;
      int laneY = rightY * lateralTileDistance;
      if ((!PreviewTileIsOpen(previewX + laneX, previewY + laneY)
              && !PreviewTileIsOpen(previewX + forwardX, previewY + forwardY))
          || !PreviewTileIsOpen(previewX + forwardX + laneX, previewY + forwardY + laneY)
          || !PreviewTileIsOpen(previewX + forwardX * 2 + laneX,
              previewY + forwardY * 2 + laneY))
        return false;
    }
    else
    {
      for (int step = 1; step <= forwardDistance; step++)
      {
        int stepX = previewX + forwardX * step, stepY = previewY + forwardY * step;
        // The last tile may be a closed door: items rest on its near half.
        if (!PreviewTileIsOpen(stepX, stepY)
            && !(step == forwardDistance && IsDoorSourceTile(stepX, stepY)))
          return false;
      }
    }

    if (!TryGetFloorItemSubSquareOffset(
            item.cell,
            out int cornerX,
            out int cornerY))
      return false;

    int cornerLateral = cornerX * rightX + cornerY * rightY;
    int cornerForward = cornerX * forwardX + cornerY * forwardY;

    // The near half of the third tile ahead is still visible at F3.
    // Its far half would be F4 and must remain outside the viewport.
    // Do not alter the previously tested 0/1/2-tile projection paths.
    if (forwardDistance == 3 && cornerForward >= 0)
      return false;

    // A floor item on the player's own tile must be in the half facing
    // the viewer. Turning away from a dropped item must not make the same
    // physical corner appear in front on the opposite facing. This is a
    // visibility/pickup test only: never modify the stored corner or the
    // verified F1/F2/F3 scaling, palette and screen placement.
    // Items on a different tile retain their existing four-corner rules.
    if (forwardDistance == 0 && cornerForward < 0)
      return false;

    // A wall in the NEXT tile must not hide an item on the player's OWN tile.
    // In particular, a sword dropped into the forward-facing sub-square
    // remains visible and pickable when the player faces a wall. Occlusion
    // of the next tile is handled by the forward-distance open-tile test above.
    // Do not change item corners, scaling, artwork, anchoring, or pickup order.

    // F1 floor interactions cover all four N/E/S/W subtiles of the
    // current floor tile, including the two rear subtiles. Turning to
    // place an item changes its stored physical corner, never its F1
    // projection depth. The drawing and pickup paths share this test.
    // Keep the forward-distance classifications and original artwork
    // scaling/palette paths unchanged.
    if (cornerLateral == 0)
      return false;

    if (sideS3)
    {
      // Side lane takes its screen side from the tile, not the local corner.
      isRight = lateralTileDistance > 0;
      depth = FloorItemDepth.SideTwoAhead;
      return true;
    }
    isRight = cornerLateral > 0;
    depth = forwardDistance == 0
        ? FloorItemDepth.SameTile
        : forwardDistance == 1
            ? FloorItemDepth.OneAhead
            : FloorItemDepth.TwoAhead;
    return true;
  }

  private string GetFloorItemFeatureKey(FloorItemPlacement item)
  {
    return MakePreviewFeatureKey(
        "Item-" + item.type,
        item.x,
        item.y,
        item.cell);
  }

  private void ReportFloorItemTextureProblem(string itemName, string assetPath, string reason)
  {
    string key = itemName + ":" + assetPath + ":" + reason;
    if (loggedFloorItemTextureErrors.Add(key))
      LogMissingArtworkCyan("[ViewportLayoutEditor] " + itemName + " floor graphic " + reason +
          " at exact path '" + assetPath + "'. Check its current location and Texture Import Settings (Read/Write). No fallback will be used.");
  }

  private void RecordGroundRegistryFileStamp()
  {
    if (!File.Exists(ItemArtworkRegistryPath))
    {
      lastGroundRegistryWriteUtc = System.DateTime.MinValue;
      lastGroundRegistrySize = -1;
      lastGroundRegistryContents = null;
      return;
    }
    try
    {
      var info = new FileInfo(ItemArtworkRegistryPath);
      lastGroundRegistryContents = File.ReadAllText(ItemArtworkRegistryPath);
      lastGroundRegistryWriteUtc = info.LastWriteTimeUtc;
      lastGroundRegistrySize = info.Length;
    }
    catch (System.Exception ex)
    {
      ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath,
          "cannot be read: " + ex.Message);
    }
  }

  private void RefreshGroundRegistryIfChanged()
  {
    if (EditorApplication.timeSinceStartup < nextGroundRegistryCheckTime) return;
    nextGroundRegistryCheckTime = EditorApplication.timeSinceStartup + 0.5;
    if (!File.Exists(ItemArtworkRegistryPath))
    {
      if (lastGroundRegistrySize != -1)
      {
        RecordGroundRegistryFileStamp();
        ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath, "is missing");
      }
      return;
    }
    string currentContents;
    try
    {
      currentContents = File.ReadAllText(ItemArtworkRegistryPath);
    }
    catch (System.Exception ex)
    {
      ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath,
          "cannot be read: " + ex.Message);
      return;
    }
    // Check the actual contents, not just time/size: ZIP extraction can preserve both.
    if (string.Equals(currentContents, lastGroundRegistryContents,
        System.StringComparison.Ordinal)) return;
    // Record before importing to avoid repeated reloads during repaint.
    RecordGroundRegistryFileStamp();
    AssetDatabase.ImportAsset(ItemArtworkRegistryPath, ImportAssetOptions.ForceUpdate);
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private GroundArtworkRegistry ReadGroundArtworkRegistry()
  {
    if (!File.Exists(ItemArtworkRegistryPath))
    {
      ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath, "is missing");
      return null;
    }
    try
    {
      var registry = JsonUtility.FromJson<GroundArtworkRegistry>(
          File.ReadAllText(ItemArtworkRegistryPath));
      if (registry != null && registry.entries != null) return registry;
    }
    catch (System.Exception ex)
    {
      ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath,
          "cannot be parsed: " + ex.Message);
      return null;
    }
    ReportFloorItemTextureProblem("Registry", ItemArtworkRegistryPath, "has no entries array");
    return null;
  }

  private GroundArtworkEntry GetRegisteredGroundArtwork(string itemType)
  {
    GroundArtworkRegistry registry = ReadGroundArtworkRegistry();
    if (registry == null) return null;
    GroundArtworkEntry found = null;
    foreach (GroundArtworkEntry entry in registry.entries)
    {
      if (entry == null || !string.Equals(entry.itemType, itemType,
          System.StringComparison.OrdinalIgnoreCase)) continue;
      if (found != null)
      {
        ReportFloorItemTextureProblem(itemType, ItemArtworkRegistryPath,
            "contains duplicate item mappings");
        return null;
      }
      found = entry;
    }
    return found;
  }

  private Texture2D LoadRegisteredF1GroundArtwork(string itemType)
  {
    GroundArtworkEntry entry = GetRegisteredGroundArtwork(itemType);
    if (entry == null)
    {
      ReportFloorItemTextureProblem(itemType, ItemArtworkRegistryPath,
          "has no unique ground F1 mapping");
      return null;
    }
    if (entry.dosNativeGraphic <= 0) { ReportFloorItemTextureProblem(itemType, ItemArtworkRegistryPath, "missing verified DOS native registration"); return null; }
    if (string.IsNullOrEmpty(entry.groundF1Path) || entry.width <= 0 || entry.height <= 0)
    {
      ReportFloorItemTextureProblem(itemType, ItemArtworkRegistryPath,
          "has invalid F1 path or dimensions");
      return null;
    }
    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.groundF1Path);
    if (tex == null || !tex.isReadable || tex.width != entry.width
        || tex.height != entry.height)
    {
      ReportFloorItemTextureProblem(itemType, entry.groundF1Path,
          tex == null ? "is missing" : "is not readable or has incorrect dimensions; expected "
              + entry.width + "x" + entry.height);
      return null;
    }
    return tex;
  }

  // Every floor item, including Apple and Bread, uses the same registry path.
  private Texture2D GetFloorItemTexture(FloorItemPlacement item)
  {
    return item == null ? null : LoadRegisteredF1GroundArtwork(GetFloorItemArtworkType(item));
  }

  private static int DosFloorAbsoluteCorner(string cell)
  {
    if (string.Equals(cell, "N", System.StringComparison.OrdinalIgnoreCase)) return 0;
    if (string.Equals(cell, "E", System.StringComparison.OrdinalIgnoreCase)) return 1;
    if (string.Equals(cell, "S", System.StringComparison.OrdinalIgnoreCase)) return 2;
    if (string.Equals(cell, "W", System.StringComparison.OrdinalIgnoreCase)) return 3;
    Debug.LogError("DOS floor: unknown floor sub-square '" + cell + "'.");
    return -1;
  }

  private void BlitFloorItemsIntoPreview(Color32[] pixels)
  {
    if (pixels == null)
      return;

    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    FloorItemPlacement[] items = GetCurrentFloorItems();
    // Original DOS pile order; no legacy geometry.
    var pileCounts = new Dictionary<string, int>(System.StringComparer.Ordinal);
    for (int i = 0; i < items.Length; i++)
    {
      FloorItemPlacement item = items[i];
      MonsterDeathCloud dropDeath = FindScreamerBurstOfDrop(item);
      if (IsDropHidden(dropDeath)) continue;
      bool trace = TraceFloorItem(item);
      if (!TryProjectFloorItem(item, out FloorItemDepth depth, out bool isRight))
      {
        if (trace) floorTrace = "Projection rejected";
        continue;
      }
      if (!IsPreviewFeatureEnabled(GetFloorItemFeatureKey(item)))
      {
        if (trace) floorTrace = "Feature disabled";
        continue;
      }

      Texture2D texture = GetFloorItemTexture(item);
      if (texture == null)
      {
        if (trace) floorTrace = "Missing texture";
        continue;
      }
      if (!texture.isReadable || texture.width <= 0 || texture.height <= 0)
      {
        if (trace) floorTrace = "Invalid texture";
        ReportFloorItemTextureProblem(item.type, ItemArtworkRegistryPath,
            !texture.isReadable ? "texture is not readable" : "texture has invalid dimensions");
        continue;
      }

      string pileKey = item.x + ":" + item.y + ":" + item.cell;
      pileCounts.TryGetValue(pileKey, out int indexInPile);
      pileCounts[pileKey] = indexInPile + 1;
      Vector2Int pileOffset = Vector2Int.zero;
      bool flying = false;
      for (int f = 0; f < genericThrowsInFlight.Count; f++)
        if (genericThrowsInFlight[f].id == GetFloorItemInstanceId(item))
        { flying = true; break; }
      if (!flying)
      {
        Color32[] before = trace ? (Color32[])pixels.Clone() : null;
        if (dropDeath != null) BlitFallingScreamerDrop(pixels, item, texture, indexInPile, dropDeath);
        else BlitNativeDosFloorItem(pixels, item, texture, indexInPile, maskByWalls: true);
        if (trace)
        {
          floorTraceIndices = new List<int>();
          int minX = PreviewWidth, maxX = -1, minY = PreviewHeight, maxY = -1;
          for (int k = 0; k < pixels.Length; k++)
          {
            if (pixels[k].Equals(before[k])) continue;
            floorTraceIndices.Add(k);
            int x = k % PreviewWidth, y = PreviewHeight - 1 - k / PreviewWidth;
            minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
            minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
          }
          floorTraceAfter = (Color32[])pixels.Clone();
          floorTrace = "Blitter called | pile=" + indexInPile + " offset=" + pileOffset
              + " | changed=" + floorTraceIndices.Count
              + (maxX < 0 ? "" : " | screen X=" + minX + ".." + maxX + " Y=" + minY + ".." + maxY);
        }
      }
      else
      {
        if (trace) floorTrace = "Flying-object path";
        // Flying items are centered at 50% of GameView height (Y=100 in
        // 320x200 screen coordinates). ViewEdit Y offset fine-tunes this flight
        // height without moving the item's verified landing/floor anchors.
        Color32[] itemPixels = new Color32[pixels.Length];
        BlitProjectedFloorItem(itemPixels, item, texture, depth, isRight, pileOffset, indexInPile);
        int minY = PreviewHeight;
        int maxY = -1;
        for (int py = 0; py < PreviewHeight; py++)
        {
          int row = py * PreviewWidth;
          for (int px = 0; px < 224; px++)
          {
            if (itemPixels[row + px].a == 0) continue;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
          }
        }
        if (maxY >= minY)
        {
          int sourceCenterY = (minY + maxY) / 2;
          int targetCenterY = PreviewHeight / 2 - GenericThrowFlightYOffset;
          int deltaY = targetCenterY - sourceCenterY; // Pixel buffer origin is bottom-left.
          int maxWallDepthCode = GetFloorItemOccludingWallDepthCode(item);
          for (int py = 0; py < PreviewHeight; py++)
          {
            int dstY = py + deltaY;
            if (dstY < 0 || dstY >= PreviewHeight) continue;
            int srcRow = py * PreviewWidth;
            int dstRow = dstY * PreviewWidth;
            for (int px = 0; px < 224; px++)
            {
              Color32 c = itemPixels[srcRow + px];
              int destination = dstRow + px;
              if (c.a != 0 && !IsFloorPixelOccluded(destination, maxWallDepthCode))
                pixels[destination] = c;
            }
          }
        }
      }
    }
  }

  private bool IsNativeDosFloorItem(FloorItemPlacement item)
  {
    var a = item == null ? null : GetRegisteredGroundArtwork(GetFloorItemArtworkType(item));
    return a != null && a.dosNativeGraphic > 0;
  }

  private DosOrnamentGeometryResolver.Result ResolveNativeDosFloorItem(FloorItemPlacement item, int pileOrder, bool calibrated = true)
  {
    var a = GetRegisteredGroundArtwork(GetFloorItemArtworkType(item));
    if (a == null || a.dosNativeGraphic <= 0 || !TryGetStrictDosGeometry(out var resolver)) return null;
    GetFloorItemViewBasis(previewFacing, out int fx, out int fy, out int rx, out int ry);
    int dx = item.x-previewX, dy = item.y-previewY;
    int depth = dx*fx+dy*fy, lane = dx*rx+dy*ry;
    if (item.inWallRecess)
    {
      return resolver.ResolveAlcoveItem(a.dosNativeGraphic, a.dosCoordinateSet, a.dosHasAlcoveImage,
          a.dosFlipOnRight, depth, lane, DosFloorAbsoluteCorner(item.cell), pileOrder);
    }
    int cell = GetFloorScreenCorner(item), absoluteCell = DosFloorAbsoluteCorner(item.cell);
    var result = resolver.ResolveFloor(a.dosNativeGraphic, depth, lane, cell, absoluteCell, pileOrder, a.dosFlipOnRight);
    if (!calibrated || result == null) return result;
    var offset = FindFloorProjectionCalibration(item.type, NativeDosFloorCalibrationView(result), 0);
    int side = ScreamerSliceSide(item) * (result.Width / 2);
    int x = side + (offset == null ? 0 : offset.x), y = offset == null ? 0 : offset.y;
    if (x == 0 && y == 0) return result;
    return resolver.ResolveFloor(a.dosNativeGraphic, depth, lane, cell, absoluteCell, pileOrder, a.dosFlipOnRight, x, y);
  }

  // Owner 2026-12-25: screamer slices sharing a floor cell lie side by side,
  // the first one left (-1), the next right (1). A single slice is not moved.
  private int ScreamerSliceSide(FloorItemPlacement item)
  {
    if (item.type != "Screamer Slice") return 0;
    int count = 0, index = -1;
    foreach (string id in previewMovedFloorItemOrder)
    {
      if (previewPickedFloorItemIds.Contains(id)
          || !previewMovedFloorItems.TryGetValue(id, out FloorItemPlacement other)
          || other.type != item.type || other.inWallRecess || other.level != item.level
          || other.x != item.x || other.y != item.y || other.cell != item.cell)
        continue;
      if (id == item.instanceId) index = count;
      count++;
    }
    if (count < 2 || index < 0) return 0;
    return index % 2 == 0 ? -1 : 1;
  }
  private static string NativeDosFloorCalibrationView(DosOrnamentGeometryResolver.Result r)
  { return NativeDosFloorCalibrationPrefix + r.Graphic + "_" + r.Zone; }

  private void DrawNativeDosFloorCalibration(FloorItemPlacement item, int pile = -1)
  {
    if (item.inWallRecess) return;
    var r = ResolveNativeDosFloorItem(item, pile < 0 ? GetNativeDosInspectionPile(item) : pile, false);
    if (r == null) return;
    string view = NativeDosFloorCalibrationView(r);
    string key = FloorCalibrationKey(item.type, view, 0);
    var accepted = FindSavedFloorProjectionCalibration(item.type, view, 0);
    var current = FindFloorProjectionCalibration(item.type, view, 0);
    int x = r.X + (current == null ? 0 : current.x);
    int y = r.Y + (current == null ? 0 : current.y);
    Color normal = GUI.contentColor;
    float previousLabelWidth = EditorGUIUtility.labelWidth;
    EditorGUIUtility.labelWidth = 12f;
    GUI.contentColor = x != r.X + (accepted == null ? 0 : accepted.x) ? Color.red : normal;
    bool changedX = DrawIntStepperInline("X", ref x, 1, false, true, 19f, 34f);
    GUI.contentColor = y != r.Y + (accepted == null ? 0 : accepted.y) ? Color.red : normal;
    bool changedY = DrawIntStepperInline("Y", ref y, 1, false, true, 19f, 34f);
    EditorGUIUtility.labelWidth = previousLabelWidth;
    GUI.contentColor = normal;
    bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
    if (changedX || changedY || apply)
    {
      var updated = new FloorProjectionCalibrationEntry { itemType = item.type, view = view, corner = 0,
        x = (int)System.Math.Max(-224L, System.Math.Min(224L, (long)x-r.X)),
        y = (int)System.Math.Max(-136L, System.Math.Min(136L, (long)y-r.Y)),
        width = r.Width, height = r.Height, mirror = r.Mirrored };
      if (changedX || changedY) floorProjectionDrafts[key] = updated;
      if (apply) SaveFloorProjectionCalibration(updated);
      RefreshEditModePreview(); RepaintGameViews(); Repaint();
    }
  }

  private int GetFloorItemOccludingWallDepthCode(FloorItemPlacement item)
  {
    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    // Compare map tile depths. The F1/F2/F3 artwork band can span two tiles.
    int tileDepth = (item.x - previewX) * forwardX + (item.y - previewY) * forwardY;
    return item.inWallRecess ? tileDepth : tileDepth + 1;
  }

  private bool IsFloorItemClickOccluded(FloorItemPlacement item, float x, float y)
  {
    if (x < 0 || x >= DungeonViewportWidth || y < 33 || y >= 33 + DungeonViewportHeight)
      return false;
    int index = (PreviewHeight - 1 - Mathf.FloorToInt(y)) * PreviewWidth + Mathf.FloorToInt(x);
    return IsFloorPixelOccluded(index, GetFloorItemOccludingWallDepthCode(item));
  }

  private void BlitNativeDosFloorItem(Color32[] pixels, FloorItemPlacement item, Texture2D texture,
      int pileOrder, bool maskByWalls = false)
  {
    Texture2D scaled = null;
    Texture2D keyedCopy = null;
    try
    {
      var r = ResolveNativeDosFloorItem(item, pileOrder);
      if (r == null) return;
      var artwork = item.inWallRecess ? GetRegisteredGroundArtwork(GetFloorItemArtworkType(item)) : null;
      if (artwork != null && r.Graphic != artwork.dosNativeGraphic)
        texture = string.IsNullOrEmpty(artwork.dosAlcoveImagePath) ? null
            : AssetDatabase.LoadAssetAtPath<Texture2D>(artwork.dosAlcoveImagePath);
      if (texture == null || !texture.isReadable || texture.width != r.NativeWidth || texture.height != r.NativeHeight)
      {
        ReportFloorItemTextureProblem(item.type, ItemArtworkRegistryPath, "DOS native graphic dimensions mismatch: " + r.NativeWidth + "x" + r.NativeHeight);
        return;
      }
      byte[] map = new byte[16];
      int[] active = r.PaletteGroup == "native" ? null
          : GetFloorDepthPalette(r.PaletteGroup == "D3", allowCustom: !item.inWallRecess);
      if (active == null && r.PaletteGroup != "native") throw new InvalidDataException("Missing floor palette");
      for (int i=0;i<16;i++) map[i]=(byte)(active==null?i:active[i]);
      // Reject unexpected opaque RGB instead of nearest-colour guessing.
      foreach (Color32 c in texture.GetPixels32())
      {
        if (c.a==0) continue;
        bool exact=false;
        foreach (Color32 col in DungeonViewportLightPalettes[0])
          if(c.r==col.r && c.g==col.g && c.b==col.b) {exact=true;break;}
        if (!exact && !(WaterContainerCapacity(item.type) == 1 && TryGetMonsterSourcePaletteIndex(c, out _)))
          throw new InvalidDataException("Non-DOS native artwork colour");
      }
      keyedCopy = StripCyanEdgeKey(texture);
      scaled=GenerateDmScaledWallDecoration(keyedCopy != null ? keyedCopy : texture,r.Width,r.Height,map,"DOS floor "+item.type);
      if(scaled==null) throw new InvalidDataException("DOS sampling failed");
      BlitStrictDosOrnamentRect(pixels, scaled, r, out _,
          maskByWalls ? paintedWallDepths : null,
          maskByWalls ? GetFloorItemOccludingWallDepthCode(item) : 0,
          lateralDoorDepths: maskByWalls ? paintedLateralDoorDepths : null);
    }
    catch (System.Exception ex) { ReportFloorItemTextureProblem(item.type, ItemArtworkRegistryPath, ex.Message); }
    finally
    {
      if(scaled!=null) UnityEngine.Object.DestroyImmediate(scaled);
      if(keyedCopy!=null) UnityEngine.Object.DestroyImmediate(keyedCopy);
    }
  }

  // Some original item PNGs carry a pure-cyan (0,255,255) margin used as a transparency key.
  // Only cyan connected to the sprite edge is made transparent; cyan inside the art stays.
  // Returns null when the sprite has no such edge key.
  private static Texture2D StripCyanEdgeKey(Texture2D source)
  {
    int w = source.width, h = source.height;
    Color32[] px = source.GetPixels32();
    bool[] seen = new bool[px.Length];
    var stack = new Stack<int>();
    System.Action<int> push = i =>
    {
      if (seen[i]) return;
      Color32 c = px[i];
      if (c.a == 0 || (c.r == 0 && c.g == 255 && c.b == 255)) { seen[i] = true; stack.Push(i); }
    };
    for (int x = 0; x < w; x++) { push(x); push((h - 1) * w + x); }
    for (int y = 0; y < h; y++) { push(y * w); push(y * w + w - 1); }
    bool any = false;
    while (stack.Count > 0)
    {
      int i = stack.Pop();
      if (px[i].a != 0) { px[i] = new Color32(0, 0, 0, 0); any = true; }
      int x = i % w, y = i / w;
      if (x > 0) push(i - 1);
      if (x < w - 1) push(i + 1);
      if (y > 0) push(i - w);
      if (y < h - 1) push(i + w);
    }
    if (!any) return null;
    var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
    t.hideFlags = HideFlags.HideAndDontSave;
    t.filterMode = FilterMode.Point;
    t.SetPixels32(px);
    t.Apply(false, false);
    return t;
  }

  private void BlitProjectedFloorItem(Color32[] pixels, FloorItemPlacement item, Texture2D texture, FloorItemDepth depth, bool isRight, Vector2Int pileOffset, int pileOrder = 0)
  { BlitNativeDosFloorItem(pixels, item, texture, pileOrder); }
  private static string FloorCalibrationKey(string type, string view, int corner)
  { return (type ?? "").Trim().ToUpperInvariant() + "|" + view + "|" + corner; }
  private FloorProjectionCalibrationEntry FindFloorProjectionCalibration(
      string type, string view, int corner)
  {
    string key = FloorCalibrationKey(type, view, corner);
    if (floorProjectionDrafts.TryGetValue(key, out FloorProjectionCalibrationEntry draft))
      return draft;
    if (!File.Exists(FloorProjectionCalibrationPath)) return null;
    try
    {
      FloorProjectionCalibrationDatabase db = JsonUtility.FromJson<FloorProjectionCalibrationDatabase>(
          File.ReadAllText(FloorProjectionCalibrationPath));
      if (db?.entries == null) return null;
      foreach (FloorProjectionCalibrationEntry entry in db.entries)
        if (entry != null && FloorCalibrationKey(entry.itemType, entry.view, entry.corner) == key)
          return entry;
    }
    catch (System.Exception ex)
    { Debug.LogError("FLOOR CALIBRATION: Invalid JSON: " + ex.Message); }
    return null;
  }
  private static FloorProjectionCalibrationEntry CloneFloorProjectionCalibration(
      FloorProjectionCalibrationEntry source)
  {
    return new FloorProjectionCalibrationEntry { itemType = source.itemType,
        view = source.view, corner = source.corner, x = source.x, y = source.y,
        width = source.width, height = source.height, mirror = source.mirror,
        verified = source.verified };
  }
  private bool SaveFloorProjectionCalibration(FloorProjectionCalibrationEntry entry)
  {
    bool nativeOffset = entry != null && entry.view != null && entry.view.StartsWith(NativeDosFloorCalibrationPrefix, System.StringComparison.Ordinal);
    if (entry == null || entry.width < 1 || entry.height < 1
        || !nativeOffset || entry.x < -224 || entry.x > 224 || entry.y < -136 || entry.y > 136)
    { Debug.LogError("FLOOR CALIBRATION: Rectangle must fit within the 224x136 viewport."); return false; }
    try
    {
      FloorProjectionCalibrationDatabase db = File.Exists(FloorProjectionCalibrationPath)
          ? JsonUtility.FromJson<FloorProjectionCalibrationDatabase>(File.ReadAllText(FloorProjectionCalibrationPath))
          : new FloorProjectionCalibrationDatabase();
      if (db == null) db = new FloorProjectionCalibrationDatabase();
      var entries = new List<FloorProjectionCalibrationEntry>(
          db.entries ?? new FloorProjectionCalibrationEntry[0]);
      string key = FloorCalibrationKey(entry.itemType, entry.view, entry.corner);
      entries.RemoveAll(e => e != null && FloorCalibrationKey(e.itemType, e.view, e.corner) == key);
      FloorProjectionCalibrationEntry saved = CloneFloorProjectionCalibration(entry);
      saved.verified = true;
      entries.Add(saved);
      db.entries = entries.ToArray();
      WriteViewEditTextWithTimestamp(FloorProjectionCalibrationPath, JsonUtility.ToJson(db, true) + "\n");
      AssetDatabase.ImportAsset(FloorProjectionCalibrationPath, ImportAssetOptions.ForceUpdate);
      floorProjectionDrafts.Remove(key);
      return true;
    }
    catch (System.Exception ex)
    { Debug.LogError("FLOOR CALIBRATION: Could not save: " + ex.Message); return false; }
  }
  private int GetFloorScreenCorner(FloorItemPlacement item)
  {
    int absolute = DosFloorAbsoluteCorner(item.cell);
    if (absolute < 0) return -1;
    int facing = previewFacing == DungeonFacing.North ? 0 :
        previewFacing == DungeonFacing.East ? 1 :
        previewFacing == DungeonFacing.South ? 2 : 3;
    return (absolute - facing + 4) & 3;
  }
  // Dedicated F2 artwork: no predictor, fixed native dimensions and editable X/Y.
  private FloorProjectionCalibrationEntry FindSavedFloorProjectionCalibration(
      string type, string view, int corner)
  {
    string key = FloorCalibrationKey(type, view, corner);
    if (!File.Exists(FloorProjectionCalibrationPath)) return null;
    try
    {
      FloorProjectionCalibrationDatabase db = JsonUtility.FromJson<FloorProjectionCalibrationDatabase>(
          File.ReadAllText(FloorProjectionCalibrationPath));
      if (db?.entries != null)
        foreach (FloorProjectionCalibrationEntry entry in db.entries)
          if (entry != null && FloorCalibrationKey(entry.itemType, entry.view, entry.corner) == key)
            return entry;
    }
    catch (System.Exception ex)
    { Debug.LogError("FLOOR CALIBRATION: Invalid JSON: " + ex.Message); }
    return null;
  }

  private static bool IsValidFloorDepthMap(int[] map)
  {
    if (map == null || map.Length != 16) return false;
    foreach (int index in map)
      if (index < 0 || index > 15) return false;
    return true;
  }

  private bool TryLoadCustomFloorDepthPalette()
  {
    try
    {
      string path = Path.Combine(Application.dataPath, "Editor", "CustomDepthPalette.json");
      CustomFloorDepthPaletteData loaded = JsonUtility.FromJson<CustomFloorDepthPaletteData>(File.ReadAllText(path));
      if (loaded == null || !IsValidFloorDepthMap(loaded.F2) || !IsValidFloorDepthMap(loaded.F3))
        throw new System.IO.InvalidDataException("F2 and F3 each require 16 indices in the range 0–15.");
      customFloorDepthPalette = loaded;
      return true;
    }
    catch (System.Exception ex)
    {
      Debug.Log("<color=#00DBDB>Custom depth palette: " + ex.Message + "; Reference remains selected.</color>");
      return false;
    }
  }

  private void RefreshCustomFloorPalettePreview()
  {
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private int DrawFloorPaletteSwatches(int selected)
  {
    // Show original L1 indices regardless of the current GameView lighting.
    for (int row = 0; row < 2; row++)
    {
      EditorGUILayout.BeginHorizontal();
      for (int col = 0; col < 8; col++)
      {
        int index = row * 8 + col;
        Rect r = GUILayoutUtility.GetRect(30f, 27f, GUILayout.Width(30f));
        EditorGUI.DrawRect(r, index == selected ? Color.cyan : Color.gray);
        Rect inner = new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4);
        Color32 c = DungeonViewportLightPalettes[0][index];
        EditorGUI.DrawRect(inner, c);
        GUIStyle style = new GUIStyle(EditorStyles.miniLabel);
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = (c.r * 299 + c.g * 587 + c.b * 114 > 128000)
            ? Color.black : Color.white;
        GUI.Label(inner, index.ToString(), style);
        if (Event.current.type == EventType.MouseDown && Event.current.button == 0
            && r.Contains(Event.current.mousePosition))
        {
          selected = index;
          Event.current.Use();
          Repaint();
        }
      }
      NoteContentRight();
      GUILayout.FlexibleSpace();
      EditorGUILayout.EndHorizontal();
    }
    return selected;
  }

  private void DrawCustomFloorPaletteEditor()
  {
    if (customFloorDepthPalette == null) return;
    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label("Custom depth palette", EditorStyles.boldLabel);
    customFloorPaletteBand = GUILayout.Toolbar(customFloorPaletteBand,
        new[] { "F2", "F3" }, GUILayout.Width(80f));
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();
    int[] map = customFloorPaletteBand == 0 ? customFloorDepthPalette.F2 : customFloorDepthPalette.F3;
    GUILayout.Label("Source index");
    customFloorPaletteSource = DrawFloorPaletteSwatches(customFloorPaletteSource);
    GUILayout.Label("Destination: " + customFloorPaletteSource + " -> " + map[customFloorPaletteSource]);
    int destination = DrawFloorPaletteSwatches(map[customFloorPaletteSource]);
    if (destination != map[customFloorPaletteSource])
    {
      map[customFloorPaletteSource] = destination;
      customFloorPaletteDirty = true;
      RefreshCustomFloorPalettePreview();
    }
    EditorGUILayout.BeginHorizontal();
    if (GUILayout.Button("Reset to Reference", GUILayout.Width(130f)))
    {
      customFloorDepthPalette.F2 = (int[])DosFloorMediumPalette.Clone();
      customFloorDepthPalette.F3 = (int[])DosFloorFarPalette.Clone();
      customFloorPaletteDirty = true;
      RefreshCustomFloorPalettePreview();
    }
    using (new EditorGUI.DisabledScope(!customFloorPaletteDirty))
    {
      if (GUILayout.Button("Save", GUILayout.Width(60f)))
      {
        try
        {
          File.WriteAllText(Path.Combine(Application.dataPath, "Editor", "CustomDepthPalette.json"),
              JsonUtility.ToJson(customFloorDepthPalette, true));
          customFloorPaletteDirty = false;
        }
        catch (System.Exception ex)
        {
          Debug.Log("<color=#00DBDB>Custom depth palette save: " + ex.Message + "</color>");
        }
      }
    }
    GUILayout.Label(customFloorPaletteDirty ? "Unsaved changes" : "Saved", EditorStyles.miniLabel);
    NoteContentRight();
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();
    EditorGUILayout.EndVertical();
  }

  private int[] GetFloorDepthPalette(bool far, bool allowCustom = true)
  {
    if (allowCustom && useCustomFloorDepthPalette)
      return far ? customFloorDepthPalette.F3 : customFloorDepthPalette.F2;
    return far ? DosFloorFarPalette : DosFloorMediumPalette;
  }

  private string GetViewEditFloorItemDistance(FloorItemPlacement item)
  {
    GetFloorItemViewBasis(previewFacing,
        out int forwardX, out int forwardY,
        out int rightX, out int rightY);
    int tilesAhead = (item.x - previewX) * forwardX
        + (item.y - previewY) * forwardY;
    if (item.inWallRecess) return "F" + tilesAhead;
    if (!TryGetFloorItemSubSquareOffset(item.cell,
        out int cornerX, out int cornerY))
    {
      Debug.LogError("VIEWEDIT FLOOR DEPTH: invalid subtile '"
          + item.cell + "' for " + item.type);
      return "?";
    }
    int subtileForward = cornerX * forwardX + cornerY * forwardY;
    // Front of our own square: F1. Near half of the next square: F1;
    // far half: F2. The same progression holds for the second square.
    int visibleDistance = tilesAhead + (subtileForward > 0 ? 1 : 0);
    if (visibleDistance < 1 || visibleDistance > 3)
    {
      Debug.LogError("VIEWEDIT FLOOR DEPTH: unsupported position for "
          + item.type + " at (" + item.x + "," + item.y + ") "
          + item.cell + ", facing " + previewFacing);
      return "?";
    }
    return "F" + visibleDistance;
  }
  private bool TraceFloorItem(FloorItemPlacement item)
  {
    return floorArtworkInspectionKey != null && floorArtworkInspectionKey == FloorArtworkInspectionKey(item);
  }
  private void FinishFloorTrace(Color32[] pixels)
  {
    if (floorTraceAfter == null || floorTraceIndices == null) return;
    int retained = 0;
    foreach (int i in floorTraceIndices)
      if (pixels[i].Equals(floorTraceAfter[i])) retained++;
    floorTrace += " | retained before lighting=" + retained + "/" + floorTraceIndices.Count;
    floorTraceAfter = null;
    floorTraceIndices = null;
  }
  private void ApplyPendingFloorArtworkInspection()
  {
    if (pendingFloorArtworkClose)
    {
      pendingFloorArtworkClose = false;
      pendingFloorArtworkInspection = null;
      CloseFloorArtworkInspection();
    }
    if (pendingFloorArtworkInspection == null) return;
    FloorItemPlacement item = pendingFloorArtworkInspection;
    pendingFloorArtworkInspection = null;
    if (pendingFloorArtworkInspectionKey == FloorArtworkInspectionKey(item)
        && TryProjectFloorItem(item, out FloorItemDepth depth, out bool isRight))
    {
      OpenFloorArtworkInspection(item, depth, isRight);
      floorTrace = "No GameView trace yet (Edit mode required).";
      RefreshEditModePreview();
      RepaintGameViews();
    }
  }
  private bool HandleFloorArtworkInspectionClick()
  {
    Event e = Event.current;
    if (e.type != EventType.MouseDown || (e.button != 0 && e.button != 1) ||
        !floorArtworkInspectionRectValid || floorArtworkInspection == null ||
        !floorArtworkInspectionScreenRect.Contains(GUIUtility.GUIToScreenPoint(e.mousePosition))) return false;
    if (e.button == 1) pendingFloorArtworkClose = true;
    else CopyInspectionArtwork(floorArtworkInspection);
    e.Use(); Repaint(); return true;
  }
  private string FloorArtworkInspectionKey(FloorItemPlacement item)
  {
    return previewDungeonLevel + ":" + previewX + ":" + previewY + ":" + previewFacing
        + ":" + GetFloorItemInstanceId(item);
  }
  private void CloseFloorArtworkInspection()
  {
    if (floorArtworkInspection != null) DestroyImmediate(floorArtworkInspection);
    floorArtworkInspection = null;
    floorArtworkInspectionKey = null;
    floorArtworkInspectionStatus = null;
    floorArtworkInspectionRectValid = false;
  }
  private void OpenFloorArtworkInspection(FloorItemPlacement item, FloorItemDepth depth, bool isRight)
  {
    CloseFloorArtworkInspection();
    floorArtworkInspectionKey = FloorArtworkInspectionKey(item);
    Texture2D source = GetFloorItemTexture(item);
    if (source == null || !source.isReadable)
    {
      floorArtworkInspectionStatus = "Preview unavailable: F1 artwork missing or unreadable.";
      return;
    }
    var buffer = new Color32[PreviewWidth * PreviewHeight];
    BlitProjectedFloorItem(buffer, item, source, depth, isRight, Vector2Int.zero, IsNativeDosFloorItem(item) ? GetNativeDosInspectionPile(item) : 0);
    int left = PreviewWidth, right = -1, bottom = PreviewHeight, top = -1;
    for (int y = 0; y < PreviewHeight; y++)
      for (int x = 0; x < DungeonViewportWidth; x++)
        if (buffer[y * PreviewWidth + x].a != 0)
        { left = Mathf.Min(left, x); right = Mathf.Max(right, x);
          bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y); }
    if (right < left || top < bottom)
    {
      floorArtworkInspectionStatus = "Preview unavailable: floor renderer produced no visible pixels.";
      return;
    }
    int w = right - left + 1, h = top - bottom + 1;
    var crop = new Color32[w * h];
    for (int y = 0; y < h; y++)
      for (int x = 0; x < w; x++)
      {
        Color32 c = buffer[(bottom + y) * PreviewWidth + left + x];
        crop[y * w + x] = c.a == 0 ? new Color32(0, 255, 255, 255) : c;
      }
    floorArtworkInspection = new Texture2D(w, h, TextureFormat.RGBA32, false);
    floorArtworkInspection.hideFlags = HideFlags.HideAndDontSave;
    floorArtworkInspection.filterMode = FilterMode.Point;
    floorArtworkInspection.SetPixels32(crop);
    floorArtworkInspection.Apply(false, false);
    floorArtworkInspectionKey = FloorArtworkInspectionKey(item);
    Repaint();
  }
  private void DrawFloorArtworkInspection(FloorItemPlacement item)
  {
    if (floorArtworkInspectionKey != FloorArtworkInspectionKey(item)) return;
    if (!string.IsNullOrEmpty(floorTrace))
      EditorGUILayout.LabelField(floorTrace, EditorStyles.wordWrappedLabel);
    if (floorArtworkInspection == null)
    {
      if (!string.IsNullOrEmpty(floorArtworkInspectionStatus))
        GUILayout.Label(floorArtworkInspectionStatus, EditorStyles.miniLabel);
      return;
    }
    // Inspection only: enlarge tiny distant sprites without resampling the texture.
    int zoom = Mathf.Max(1, Mathf.Min(16, 256 / floorArtworkInspection.width,
        144 / floorArtworkInspection.height));
    const int padding = 8;
    EditorGUILayout.BeginHorizontal();
    Rect r = GUILayoutUtility.GetRect(floorArtworkInspection.width * zoom + padding * 2,
        floorArtworkInspection.height * zoom + padding * 2, GUILayout.ExpandWidth(false));
    Rect imageRect = new Rect(r.x + padding, r.y + padding,
        floorArtworkInspection.width * zoom, floorArtworkInspection.height * zoom);
    EditorGUI.DrawRect(r, Color.cyan);
    GUI.DrawTexture(imageRect, floorArtworkInspection, ScaleMode.StretchToFill, false);
    if (Event.current.type == EventType.Repaint)
    {
      floorArtworkInspectionScreenRect = new Rect(GUIUtility.GUIToScreenPoint(r.position), r.size);
      floorArtworkInspectionRectValid = true;
    }
    GUILayout.Label(floorArtworkInspection.width + "x" + floorArtworkInspection.height
        + " | Before dungeon lighting", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
    EditorGUILayout.EndHorizontal();
    Event e = Event.current;
    if (e.type != EventType.MouseDown || !r.Contains(e.mousePosition)) return;
    if (e.button == 1)
    {
      pendingFloorArtworkClose = true;
      e.Use(); Repaint();
    }
    else if (e.button == 0)
    {
      CopyInspectionArtwork(floorArtworkInspection);
      e.Use();
    }
  }

  // Near-floor (F1 visual band): the torch lies on the visible front half
  // of the player's own map square, not on the vertical F1 wall.
  // Keep this screen-space calibration independent of item map position.



  // The held item is authoritative only when its original fixture was emptied.
  // A script reload or editor Restore can otherwise leave a stale mouse sprite
  // over a FULL holder. Do not synthesize a second item from that stale state.
  private bool HasPickedUpTorchOnCursor()
  {
    return !string.IsNullOrEmpty(previewHeldTorchId)
        && previewHeldTorchCursor != null
        && previewRemovedTorchHolderKeys.Contains(previewHeldTorchId);
  }

  private bool HasAnyItemOnCursor()
  {
    return previewHeldChampionCursor != null || HasPickedUpTorchOnCursor()
        || (previewFloorPickupCompleted && previewHeldFloorItem != null
            && !string.IsNullOrEmpty(previewHeldFloorItemId)
            && previewHeldFloorItemCursor != null
            && string.IsNullOrEmpty(previewHeldTorchId));
  }

  // Near-floor click rectangles share the exact generic drawing geometry.
  private bool TryGetFloorItemScreenRect(FloorItemPlacement item, out Rect rect)
  {
    rect = new Rect();
    if (!TryProjectFloorItem(item, out FloorItemDepth depth, out bool right) || GetViewEditFloorItemDistance(item) != "F1" || GetFloorItemTexture(item) == null) return false;
    var r = ResolveNativeDosFloorItem(item, GetNativeDosInspectionPile(item));
    if (r == null || !r.ClippedX.HasValue || !r.ClippedY.HasValue) return false;
    rect = new Rect(r.ClippedX.Value, r.ClippedY.Value + 33, r.ClippedWidth, r.ClippedHeight);
    return true;
  }

  private static Rect GetFloorItemPickupHitRect(FloorItemPlacement item, Rect spriteRect)
  {
    float tolerance = string.Equals(item.type, "Samurai Sword",
        System.StringComparison.OrdinalIgnoreCase) ? 4f : 0f;
    float yMin = Mathf.Min(spriteRect.yMin, 120f + 33f);
    float yMax = Mathf.Max(spriteRect.yMax, 136f + 33f);
    return Rect.MinMaxRect(spriteRect.xMin - tolerance, yMin,
        spriteRect.xMax + tolerance, yMax);
  }

  private bool TryPickupVisibleFloorItem(float x, float y)
  {
    if (championSheetVisible) return false;
    if (HasAnyItemOnCursor()) return false;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null) return false;
    var items = GetCurrentFloorItems();
    // LIFO in a floor pile. Locate the clicked pile by its visible sprite,
    // then transfer its most recently placed item first.
    FloorItemPlacement clicked = null;
    for (int i = items.Length - 1; i >= 0; --i)
    {
      FloorItemPlacement candidate = items[i];
      if (IsPreviewFeatureEnabled(GetFloorItemFeatureKey(candidate))
          && TryProjectFloorItem(candidate, out FloorItemDepth candidateDepth,
              out bool candidateRight)
          && GetViewEditFloorItemDistance(candidate) == "F1"
          && !IsFloorItemClickOccluded(candidate, x, y)
          && TryGetFloorItemScreenRect(candidate, out Rect hitRect)
          // Owner 2026-12-18: every floor item at F1 can be picked up anywhere in
          // viewport rows 120-136 (+33 screen offset) across its own sprite width.
          // Tall sprites keep their true rendering rect as well (union of both).
          // The sword keeps its extra 4 px of horizontal tolerance.
          && GetFloorItemPickupHitRect(candidate, hitRect)
                .Contains(new Vector2(x, y)))
      {
        clicked = candidate;
        break;
      }
    }
    if (clicked == null)
    {
      // Diagnostic on a missed click, not on every rendering frame.
      foreach (FloorItemPlacement candidate in items)
      {
        if (!string.Equals(candidate.type, "Samurai Sword",
              System.StringComparison.OrdinalIgnoreCase)) continue;
        bool projected = TryProjectFloorItem(candidate, out FloorItemDepth diagnosticDepth,
            out bool diagnosticRight);
        bool hasRect = TryGetFloorItemScreenRect(candidate, out Rect diagnosticRect);
        Debug.LogWarning("F1 SWORD PICKUP MISS: click=(" + x + "," + y
            + ") sword=(" + candidate.x + "," + candidate.y + ") cell="
            + candidate.cell + " band=" + GetViewEditFloorItemDistance(candidate)
            + " visible=" + IsPreviewFeatureEnabled(GetFloorItemFeatureKey(candidate))
            + " projected=" + projected + " rect="
            + (hasRect ? diagnosticRect.ToString() : "UNAVAILABLE"));
      }
      return false;
    }
    // Newest-first pickup: use the clicked sprite to locate the pile, then
    // select the LAST placed item belonging to that pile. Sprites may have
    // differently sized hit rectangles but share an overlapping floor pile.
    if (!TryGetFloorItemScreenRect(clicked, out Rect clickedRect)) return false;
    for (int i = items.Length - 1; i >= 0; --i)
    {
      FloorItemPlacement item = items[i];
      if (!IsPreviewFeatureEnabled(GetFloorItemFeatureKey(item))
          || !TryProjectFloorItem(item, out FloorItemDepth itemDepth,
              out bool itemRight)
          || GetViewEditFloorItemDistance(item) != "F1"
          || !TryGetFloorItemScreenRect(item, out Rect rect)) continue;
      bool sameCorner = item.x == clicked.x && item.y == clicked.y
          && string.Equals(item.cell, clicked.cell,
              System.StringComparison.OrdinalIgnoreCase);
      bool overlappingSameFloor = item.x == clicked.x && item.y == clicked.y
          && rect.Overlaps(clickedRect);
      if (!sameCorner && !overlappingSameFloor) continue;
      // Previously dropped champion equipment retains its exact champion item
      // index and the inventory cursor texture, rather than becoming a clone.
      string id = GetFloorItemInstanceId(item);
      if (previewChampionFloorIds.TryGetValue(id, out ChampionFloorIdentity identity))
      {
        HeroDefinition swordHero = HeroDatabase.GetByName(identity.heroName);
        if (swordHero == null || swordHero.StartingItems == null
            || identity.itemIndex < 0
            || identity.itemIndex >= swordHero.StartingItems.Count)
        {
          Debug.LogError("SAMURAI SWORD FLOOR PICKUP: champion identity invalid; item stays on floor.");
          return true;
        }
        string swordItemName = GetChampionStartingItemName(
            swordHero.StartingItems[identity.itemIndex]);
        Texture2D swordCursor = GetChampionInventoryItemTexture(
            GetChampionItemArtworkType(identity.heroName, identity.itemIndex, swordItemName));
        if (swordCursor == null || !swordCursor.isReadable
            || swordCursor.width != 16 || swordCursor.height != 16)
        {
          Debug.LogError("SAMURAI SWORD FLOOR PICKUP: missing valid 16x16 inventory art; item stays on floor.");
          return true;
        }
        if (!previewItemInstances.TryGetValue(id, out ItemInstance retrievedInstance))
        {
          Debug.LogError("ITEM INSTANCE: missing champion floor record " + id);
          return true;
        }
        MoveItemInstance(retrievedInstance, "Cursor");
        previewMovedFloorItems.Remove(id);
        previewMovedFloorItemOrder.Remove(id);
        previewChampionFloorIds.Remove(id);
        previewHeldChampionName = identity.heroName;
        previewHeldChampionItemIndex = identity.itemIndex;
        previewHeldChampionSourceSlot = identity.previousSlot;
        previewHeldChampionCursor = swordCursor;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        RefreshEditModePreview();
        return true;
      }
      // Inventory art is always the explicitly named 16x16 sprite, never
      // the differently sized floor sprite. Do not search globally or fall back.
      bool recessTorch = item.inWallRecess && item.type == "Torch";
      Texture2D cursor = recessTorch ? FindExactTorchTexture("Torch_Unlit_16x16.png", 16, 16)
          : GetChampionInventoryItemTexture(GetFloorItemArtworkType(item));
      if (cursor == null || cursor.width != 16 || cursor.height != 16
          || !cursor.isReadable)
      {
        LogMissingArtworkCyan("FLOOR ITEM PICKUP: expected readable 16x16 inventory "
            + "texture for '" + item.type + "'. No fallback used.");
        return true; // Leave the item on the ground.
      }
      ItemInstance floorInstance = EnsureWorldItemInstance(id, item.type,
          "Floor", previewDungeonLevel, item.x, item.y, item.cell);
      if (floorInstance == null) return true;
      MoveItemInstance(floorInstance, "Cursor");
      if (previewMovedFloorItems.ContainsKey(id))
      {
        previewMovedFloorItems.Remove(id);
        previewMovedFloorItemOrder.Remove(id);
      }
      else previewPickedFloorItemIds.Add(id);
      if (recessTorch)
      {
        previewHeldTorchId = id;
        previewHeldTorchCursor = cursor;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        RefreshEditModePreview();
        return true;
      }
      previewHeldFloorItemId = id;
      // Never mutate the immutable source map placement on subsequent drops.
      previewHeldFloorItem = new FloorItemPlacement
      {
        level = item.level, type = item.type, x = item.x, y = item.y,
        cell = item.cell, instanceId = id
      };
      previewHeldFloorItemCursor = cursor;
      previewFloorPickupCompleted = true;
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
      RefreshEditModePreview();
      return true;
    }
    return false;
  }
  private static string UnityThrowTraceCsv(string value)
  {
    return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
  }
  private void TraceUnityThrow(string evt, SuspendedThrownItem item, string detail = "")
  {
    if (item == null || item.silentWallDrop) return; // Wall drops are instantaneous, not flights.
    try
    {
      string path = Path.GetFullPath(Path.Combine(Application.dataPath, "Editor", UnityThrowTraceFileName));
      bool header = !File.Exists(path) || new FileInfo(path).Length == 0;
      using (StreamWriter writer = new StreamWriter(path, true))
      {
        if (header) writer.WriteLine("event,unity_seconds,level,item_id,item_type,map_x,map_y,subtile,direction,range,decay,step,mouse_y,screen_x,screen_y,screen_w,screen_h,detail");
        string itemType = "";
        if (previewItemInstances.TryGetValue(item.id, out ItemInstance instance) && instance != null)
          itemType = instance.ItemType;
        int corner = ThrowCornerIndex(item.landingCorner);
        bool drawn = TryGetActiveFlyingRect(item, out Rect sprite);
        int w = drawn ? Mathf.RoundToInt(sprite.width) : 0;
        int h = drawn ? Mathf.RoundToInt(sprite.height) : 0;
        int sx = drawn ? Mathf.RoundToInt(sprite.x) : -1;
        int sy = drawn ? Mathf.RoundToInt(sprite.y) : -1;
        writer.WriteLine(string.Join(",", new string[] {
          evt,
          EditorApplication.timeSinceStartup.ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
          item.level.ToString(), UnityThrowTraceCsv(item.id), UnityThrowTraceCsv(itemType),
          item.tileX.ToString(), item.tileY.ToString(), corner.ToString(),
          (((int)item.direction) & 3).ToString(), item.remainingRange.ToString(),
          item.decay.ToString(), item.flightStage.ToString(),
          item.displayY.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
          sx.ToString(), sy.ToString(), w.ToString(), h.ToString(), UnityThrowTraceCsv(detail)
        }));
      }
    }
    catch (System.Exception ex)
    {
      Debug.LogError("UNITY THROW TRACE: could not write CSV: " + ex.Message);
    }
  }

  private static int ThrowCornerIndex(string corner)
  {
    switch (corner)
    {
      case "N": return 0;
      case "E": return 1;
      case "S": return 2;
      case "W": return 3;
      default: throw new System.ArgumentException("Invalid thrown item corner: " + corner);
    }
  }

  private static string ThrowCornerName(int index)
  {
    return new[] { "N", "E", "S", "W" }[index & 3];
  }

  // Reuse the existing head/torso/legs/feet equipment classification,
  // rather than maintaining a second incomplete list of armor names.
  // Shields are worn protective equipment despite their hand slot.
  private static bool IsThrowArmorItem(string itemType)
  {
    if (string.IsNullOrEmpty(itemType)) return false;
    if (NormalizeChampionAssetKey(itemType).Contains("SHIELD")) return true;
    bool handUsed = false, quiverUsed = false;
    if (!TryGetChampionSheetEquipSlot(itemType, ref handUsed, ref quiverUsed,
        out int slotX, out int slotY)) return false;
    return slotX == 33 && (slotY == 25 || slotY == 45
        || slotY == 65 || slotY == 85);
  }

  private static ThrownItemSoundCategory ThrowImpactCategoryForItem(string itemType)
  {
    if (IsThrowArmorItem(itemType)) return ThrownItemSoundCategory.Armor;
    return IsAutomaticAttackHandWeapon(itemType)
        ? ThrownItemSoundCategory.Weapon : ThrownItemSoundCategory.Other;
  }

  // throwerPartySlot: party slot of the champion who threw from his action
  // hand (action menu THROW); -1 = a cursor throw by the party leader.
  private bool CaptureSuspendedThrowRelease(float y, int throwerPartySlot = -1,
      bool awardThrowingExperience = true, float releaseX = -1f)
  {
    SuspendedThrownItem item = null;
    for (int i = suspendedThrownItems.Count - 1; i >= 0; --i)
      if (!suspendedThrownItems[i].releaseCaptured)
      { item = suspendedThrownItems[i]; break; }
    if (item == null) return false;
    item.displayY = Mathf.Clamp(y, 0f, PreviewHeight - 1f);
    item.releaseCaptured = true;
    // Owner 2026-12-19: the stone flies on the side of the mouse at RELEASE
    // (left or right of the viewport centre), not on the side it was picked up.
    if (releaseX >= 0f && !item.silentWallDrop)
    {
      item.right = releaseX >= 112f;
      item.landingCorner = FloorCornerForFacing(item.direction, item.right);
    }
    item.landingTime = GameTime + GenericThrowStepSeconds;
    // Owner 2026-12-31: a slow screen update must not eat a Club picture's time.
    item.holdStepTimer = UsesProjectilePictures(item.itemType);
    item.stepStartedAt = GameTime;
    if (!awardThrowingExperience) { }
    else if (throwerPartySlot >= 0)
      AwardThrowingExperience(throwerPartySlot, item.itemType, fromActionMenu: true);
    else
      AwardPartyLeaderThrowingExperience(item.itemType);
    // DOS range and decay from the thrower and the item (ThrowByCharacter).
    ApplyDosThrowRange(item, throwerPartySlot >= 0 ? throwerPartySlot : partyLeaderIndex);
    // Who threw, and the values the range came from (testing, owner 2027-01-01).
    HeroDefinition thrower = GetResurrectedPartyChampion(
        throwerPartySlot >= 0 ? throwerPartySlot : partyLeaderIndex);
    TraceUnityThrow("RELEASE", item, "mouse button released; range=" + item.remainingRange
        + " decay=" + item.decay + (thrower == null ? " thrower=none"
        : " thrower=" + thrower.Name
          + " strength=" + GetPreviewChampionAttribute(thrower, DM.Champions.ChampionAttribute.Strength)
          + " stamina=" + GetChampionStaminaTenths(thrower)
          + " throwSkill=" + GetDosSkillMastery(thrower, 10)));
    // Start the throw sound with the first visible release-frame update.
    // Do not add a fixed audio delay or alter flight physics.
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    ScheduleThrowSoundWithReleaseFrame();
    return true;
  }
  private void ScheduleThrowSoundWithReleaseFrame()
  {
    ++pendingReleaseFrameThrowSounds;
    if (pendingReleaseFrameThrowSounds == 1)
    {
      EditorApplication.update -= PlayPendingReleaseFrameThrowSound;
      EditorApplication.update += PlayPendingReleaseFrameThrowSound;
    }
  }

  private void PlayPendingReleaseFrameThrowSound()
  {
    EditorApplication.update -= PlayPendingReleaseFrameThrowSound;
    int soundsToPlay = pendingReleaseFrameThrowSounds;
    pendingReleaseFrameThrowSounds = 0;
    for (int i = 0; i < soundsToPlay; ++i)
      PlayItemThrowSound();
  }

  // After the original missile ticks, transfer the SAME physical item
  // instance into the normal floor system. Timing is configured by ViewEdit.
  // Owner 2026-12-18: a thrown item (from the hand or the weapon slot) never
  // passes a door. Only an open (0) or destroyed (5) door lets it through;
  // otherwise it lands on the tile it is leaving, in front of the door.
  private bool IsDoorSourceTile(int x, int y)
  {
    return previewMiniMap != null && previewMiniMap.IsInside(x, y)
        && previewMiniMap.GetTile(x, y).SourceType == DungeonSourceTileType.Door;
  }

  private bool IsClosedDoorForThrownItem(int x, int y)
  {
    if (previewMiniMap == null
        || previewMiniMap.GetTile(x, y).SourceType != DungeonSourceTileType.Door)
      return false;
    return !(previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door)
        && (door.CurrentState == 0 || door.CurrentState == 5));
  }

  // Owner 2026-12-31: how long Unity last took to show the Club's next flight
  // picture and the landed Club, so each picture can stay on screen for
  // ThrownClubRules.PictureSeconds. The start values were measured in Alt+T
  // recordings and are replaced by each throw.
  private double clubFlyDrawSeconds = 0.11, clubLandDrawSeconds = 0.2;
  private double clubLandedAt = -1.0; // set until the landed Club was shown
  private ThrownItemSoundCategory clubThudCategory;
  private int clubThudDistance;

  private void UpdateSuspendedThrowLandings()
  {
    if (clubLandedAt >= 0.0)
    {
      // First editor update after the landing was drawn: the thud now.
      clubLandDrawSeconds = GameTime - clubLandedAt;
      clubLandedAt = -1.0;
      PlayItemLandingThudSound(clubThudCategory, clubThudDistance);
    }
    if (suspendedThrownItems.Count == 0) return;
    double now = GameTime;
    bool changed = false;
    for (int i = suspendedThrownItems.Count - 1; i >= 0; --i)
    {
      SuspendedThrownItem item = suspendedThrownItems[i];
      if (!item.releaseCaptured) continue;
      if (item.holdStepTimer)
      {
        // A step is timed from the first editor update after its picture was
        // drawn. The time the NEXT picture needs to appear is taken off.
        item.holdStepTimer = false;
        if (item.flightStage > 0) clubFlyDrawSeconds = now - item.stepStartedAt;
        bool landsNext = item.flightStage > 0 && item.remainingRange <= item.decay;
        item.landingTime = now + System.Math.Max(0.0, ProjectilePictureSeconds(item.itemType)
            // Owner 2027-01-01: the Apple's last picture was cut short (9 frames
            // of 70, the others 13), so it does not use the landing draw time.
            - (landsNext && NormalizeChampionAssetKey(item.itemType) != "APPLE"
                ? clubLandDrawSeconds : clubFlyDrawSeconds));
        // Owner 2027-01-01: the Dagger's first picture appears late after the
        // release (recording: 9 frames of 70, DOS 15), so it is held longer.
        if (item.flightStage == 0 && NormalizeChampionAssetKey(item.itemType) == "DAGGER")
          item.landingTime += 6.0 / 70.0;
        continue;
      }
      if (!item.silentWallDrop && now < item.landingTime) continue;
      if (!item.silentWallDrop) TraceUnityThrow("TICK_BEGIN", item);
      if (!item.silentWallDrop)
      {
      // CSBwin Timer.cpp MissileTimer: TT_Missile0 first moves without energy
      // decay. Later events test range <= decay BEFORE the next subtile step.
      // CSBwin looks for a monster on the missile's square before it moves on.
      item.hitMonster = item.flightStage > 0 && TryHitMonsterWithThrownItem(item);
      bool land = item.hitMonster
          || (item.flightStage > 0 && item.remainingRange <= item.decay);
      if (!land)
      {
        if (item.flightStage > 0)
        {
          item.remainingRange -= item.decay;
          item.flightEnergy -= item.decay;
          item.strikePower = System.Math.Max(1, item.strikePower - item.decay);
        }
        int dir = ((int)item.direction) & 3;
        int oldCorner = ThrowCornerIndex(item.landingCorner);
        bool leavingCell = dir == oldCorner || ((dir + 1) & 3) == oldCorner;
        if (leavingCell)
        {
          int nextX = item.tileX + item.forwardX;
          int nextY = item.tileY + item.forwardY;
          EnsurePreviewMiniMapLoaded();
          if (previewMiniMap == null || !PreviewTileIsOpen(nextX, nextY)
              || IsClosedDoorForThrownItem(nextX, nextY))
          {
            // Stopped by a door: the item keeps the corner it flew along, which is
            // the tile edge touching the door.
            // A closed door tile can be typed as a wall, so test the source type.
            item.doorBlocked = previewMiniMap != null
                && previewMiniMap.IsInside(nextX, nextY)
                && previewMiniMap.GetTile(nextX, nextY).SourceType == DungeonSourceTileType.Door;
            TraceUnityThrow("BLOCKED", item, "next tile=" + nextX + ":" + nextY);
            // CSBwin MissileTimer: a missile is stopped by a closed door only
            // INSIDE the door cell. It first steps into the door tile, onto the
            // subsquare nearest to the thrower, and lands there.
            if (item.doorBlocked && IsClosedDoorForThrownItem(nextX, nextY))
            {
              int enterCorner = ((dir & 1) == (oldCorner & 1))
                  ? ((oldCorner + 3) & 3) : ((oldCorner + 1) & 3);
              item.tileX = nextX;
              item.tileY = nextY;
              item.landingCorner = ThrowCornerName(enterCorner);
              item.inDoorTile = true;
              item.flightStage++;
            }
            land = true;
          }
          else
          {
            item.tileX = nextX;
            item.tileY = nextY;
          }
        }
        if (!land)
        {
          int newCorner = ((dir & 1) == (oldCorner & 1))
              ? ((oldCorner + 3) & 3) : ((oldCorner + 1) & 3);
          item.landingCorner = ThrowCornerName(newCorner);
          item.flightStage++;
          item.landingTime = now + GenericThrowStepSeconds;
          item.holdStepTimer = UsesProjectilePictures(item.itemType);
          item.stepStartedAt = now;
          TraceUnityThrow("STEP_END", item);
          changed = true;
          continue;
        }
      }
      }
      if (!previewItemInstances.TryGetValue(item.id, out ItemInstance physical))
      {
        Debug.LogError("THROW LAND: missing item instance " + item.id);
        continue;
      }
      // Poison bomb (owner rule 2026-12-12): a thrown Ven Potion bursts and is
      // gone, flask included. A thrown Ven Potion normally never lands: it is
      // turned into a poison missile first (TryThrowHeldVenPotionAsPoisonBomb).
      if (!item.silentWallDrop && string.Equals(physical.ItemType, "Ven Potion",
              System.StringComparison.OrdinalIgnoreCase))
      {
        PlayItemLandingThudSound(item.impactCategory,
            Mathf.Clamp((item.flightStage + 1) / 2, 0, MaximumItemThrowDistance));
        previewItemInstances.Remove(item.id);
        suspendedThrownItems.RemoveAt(i);
        changed = true;
        continue;
      }
      // ThrowRanges.json "landing": "vanish" removes the item on impact.
      if (!item.silentWallDrop && ThrowLandingVanishes(physical.ItemType))
      {
        PlayItemLandingThudSound(item.impactCategory,
            Mathf.Clamp((item.flightStage + 1) / 2, 0, MaximumItemThrowDistance));
        previewItemInstances.Remove(item.id);
        suspendedThrownItems.RemoveAt(i);
        changed = true;
        continue;
      }
      // Door stop: the far (upper) left or right corner of the tile, next to the
      // door, in the lane the item was thrown along.
      // Also when the range ran out on the tile in front of a closed door.
      bool closedDoorAhead = item.doorBlocked
          || (!item.silentWallDrop && previewMiniMap != null
              && previewMiniMap.IsInside(item.tileX + item.forwardX, item.tileY + item.forwardY)
              && IsClosedDoorForThrownItem(item.tileX + item.forwardX, item.tileY + item.forwardY));
      string corner = item.inDoorTile || item.hitMonster // drops where it struck
          ? item.landingCorner
          : closedDoorAhead
          ? GetFarCornerNextToDoor(item.direction, item.right)
          // Owner 2027-01-01 (DOS): every item rests on the quarter it had reached,
          // near or far, as in CSBwin Timer.cpp MissileTimer.
          : item.landingCorner;
      // Prefer the physical item's saved type, not a newly allocated object.
      if (item.torch)
      {
        if (previewDroppedTorches.ContainsKey(item.id))
        {
          Debug.LogError("THROW LAND: duplicate torch floor id " + item.id);
          continue;
        }
        previewDroppedTorches.Add(item.id, new DroppedTorch {
          id = item.id, level = item.level, x = item.tileX,
          y = item.tileY, corner = corner
        });
        previewDroppedTorchOrder.Add(item.id);
      }
      else
      {
        if (previewMovedFloorItems.ContainsKey(item.id))
        {
          Debug.LogError("THROW LAND: duplicate floor id " + item.id);
          continue;
        }
        var placement = new FloorItemPlacement {
          instanceId = item.id, type = physical.ItemType,
          level = item.level, x = item.tileX, y = item.tileY,
          cell = corner
        };
        previewMovedFloorItems.Add(item.id, placement);
        previewMovedFloorItemOrder.Add(item.id);
        if (!string.IsNullOrEmpty(item.championName))
          previewChampionFloorIds[item.id] = new ChampionFloorIdentity {
            heroName = item.championName,
            itemIndex = item.championItemIndex,
            previousSlot = item.championSourceSlot
          };
      }
      MoveItemInstance(physical, "Floor", level: item.level,
          tileX: item.tileX, tileY: item.tileY, corner: corner);
      // Wall collision or maximum-range landing: play the category's impact once.
      // Owner 2027-01-01: the owner counts the party's own square as F2. A Club is
      // heard up to F5 (three squares ahead); farther away it makes no sound.
      // Owner 2027-01-01: the same for the Falchion and Sword.
      if (!item.silentWallDrop && UsesProjectilePictures(item.itemType)
          // The F5 sound limit is an owner rule for the Club and blades only.
          && NormalizeChampionAssetKey(item.itemType) != "DAGGER"
          && NormalizeChampionAssetKey(item.itemType) != "LEATHERJERKIN"
          && NormalizeChampionAssetKey(item.itemType) != "APPLE"
          && System.Math.Abs(item.tileX - previewX) + System.Math.Abs(item.tileY - previewY) > 3)
      {
        // No thud.
      }
      else if (!item.silentWallDrop && UsesProjectilePictures(item.itemType))
      {
        clubThudCategory = item.impactCategory;
        clubThudDistance = Mathf.Clamp((item.flightStage + 1) / 2, 0, MaximumItemThrowDistance);
        clubLandedAt = now;
      }
      else if (!item.silentWallDrop)
        PlayItemLandingThudSound(item.impactCategory,
            Mathf.Clamp((item.flightStage + 1) / 2, 0, MaximumItemThrowDistance));
      TraceUnityThrow("LAND", item, item.silentWallDrop ? "silent wall drop" :
          (item.remainingRange <= item.decay ? "range exhausted" : "blocked or other")
          + "; corner=" + corner + " closedDoorAhead=" + closedDoorAhead
          + " doorBlocked=" + item.doorBlocked + " right=" + item.right
          + " facing=" + item.direction + " tile=" + item.tileX + "," + item.tileY);
      suspendedThrownItems.RemoveAt(i);
      changed = true;
    }
    if (changed) { RefreshEditModePreview(); RepaintGameViews(); Repaint(); }
  }

  private static bool DispatchGameViewSuspendedThrowRelease(
      EditorWindow gameView, Vector2 windowMouse)
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || gameView == null) return false;
    if (!window.TryGetLogical320x200FromGameView(
        gameView, windowMouse, out Vector2 logical)) return false;
    bool captured = window.CaptureSuspendedThrowRelease(logical.y, releaseX: logical.x);
    if (captured) { gameView.Repaint(); window.Repaint(); RepaintGameViews(); }
    return captured;
  }

  private bool TryGetDosAppleFlightRect(SuspendedThrownItem item, out Rect rect)
  {
    rect = new Rect();
    if (item == null || item.flightStage < 0) return false;
    if (!previewItemInstances.TryGetValue(item.id, out ItemInstance instance)
        || instance == null || !string.Equals(instance.ItemType, "Apple",
          System.StringComparison.OrdinalIgnoreCase)) return false;
    // Stage 0 is the release frame. It must be visible before audio starts.
    // Every simulation stage gets its own DOS image; do not repeat stage 0.
    int stage = Mathf.Clamp(item.flightStage, 0, DosAppleFlightW.Length - 1);
    int width = DosAppleFlightW[stage];
    int height = DosAppleFlightH[stage];
    float scale = width / (float)DosAppleFlightW[0];
    float vanishingX = DosAppleVanishingX;
    float vanishingY = DosAppleVanishingY;
    float centerX = vanishingX + (DosAppleStartCenterX - vanishingX) * scale;
    float centerY = vanishingY + (DosAppleStartCenterY - vanishingY) * scale;
    // Right-hand measured flight is the reference; mirror its center for
    // screen-left throws, using the SAME 224px viewport center as before.
    if (!item.right) centerX = 224f - centerX;
    int x = Mathf.RoundToInt(centerX - width * 0.5f);
    int y = Mathf.RoundToInt(centerY - height * 0.5f);
    if (stage == 5)
    {
      x += item.right ? -3 : 3;
      y += 1;
    }
    rect = new Rect(x, y, width, height);
    return true;
  }

  // Visual overlay only. Never put suspended items in the floor collection.
  private void BlitSuspendedThrownItemsIntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (pixels == null) return;
    for (int i = 0; i < suspendedThrownItems.Count; ++i)
    {
      SuspendedThrownItem item = suspendedThrownItems[i];
      if (item.level != previewDungeonLevel || item.texture == null) continue;
      Texture2D tex = item.texture;
      if (!tex.isReadable) continue;
      Color32[] src = tex.GetPixels32();
      // The silent wall drop is transferred instantly; it must never enter
      // this visual-flight path.
      if (item.silentWallDrop) continue;
      if (TryBlitClubFlight(pixels, item)) continue;
      if (TryBlitDaggerFlight(pixels, item)) continue;
      bool dosApple = !ItemSlotRules.IsNeverStorable(item.itemType);
      if (!TryGetActiveFlyingRect(item, out Rect sprite)) continue;
      RectInt visible = new RectInt(0, 0, tex.width, tex.height);
      if (dosApple && !TryGetFlyingVisiblePixels(src, tex.width, tex.height,
          out visible)) continue;
      int drawW = Mathf.RoundToInt(sprite.width);
      int drawH = Mathf.RoundToInt(sprite.height);
      int left = Mathf.RoundToInt(sprite.x);
      int top = Mathf.RoundToInt(sprite.y);
      for (int sy = 0; sy < drawH; ++sy)
      {
        int dy = PreviewHeight - top - drawH + sy;
        if (dy < 0 || dy >= PreviewHeight) continue;
        int sourceY = visible.y + Mathf.Min(visible.height - 1,
            sy * visible.height / drawH);
        for (int sx = 0; sx < drawW; ++sx)
        {
          int dx = left + sx;
          if (dx < 0 || dx >= 224) continue;
          int sourceX = visible.x + Mathf.Min(visible.width - 1,
              sx * visible.width / drawW);
          Color32 c = src[sourceY * tex.width + sourceX];
          if (c.a != 0) pixels[dy * PreviewWidth + dx] = c;
        }
      }
    }
  }

  // Original CSBwin Mouse.cpp DropAreas; logical coordinates are 320x200,
  // origin at upper-left. Inclusive bounds, checked in original slot order.
  // slot 0/1 = current tile; slot 2/3 = one tile forward.
  // The original world-space corner is (facing + slot) & 3 (N,E,S,W).
  private bool TryResolveManualF1Drop(float logicalX, float logicalY,
      out int tileX, out int tileY, out string corner)
  {
    tileX = previewX;
    tileY = previewY;
    corner = null;
    if (championSheetVisible) return false;

    int slot = -1;
    if (logicalY >= 148f && logicalY < 169f)
    {
      if (logicalX >= 24f && logicalX < 112f) slot = 0;
      else if (logicalX >= 112f && logicalX < 200f) slot = 1;
    }
    else if (logicalY >= 122f && logicalY < 148f)
    {
      if (logicalX >= 112f && logicalX < 184f) slot = 2;
      else if (logicalX >= 40f && logicalX < 112f) slot = 3;
    }
    if (slot < 0) return false;

    if (slot >= 2)
    {
      DungeonMap.GetForwardOffset(previewFacing, out int dx, out int dy);
      tileX += dx;
      tileY += dy;
    }
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null || !PreviewTileIsOpen(tileX, tileY)) return false;

    int facingIndex = previewFacing == DungeonFacing.North ? 0
        : previewFacing == DungeonFacing.East ? 1
        : previewFacing == DungeonFacing.South ? 2 : 3;
    int cornerIndex = (facingIndex + slot) & 3;
    corner = cornerIndex == 0 ? "N" : cornerIndex == 1 ? "E"
        : cornerIndex == 2 ? "S" : "W";
    return true;
  }

  private bool TryDropHeldFloorItem(float x, float y)
  {
    if (!previewFloorPickupCompleted || previewHeldFloorItem == null)
      return false;
    if (!TryResolveManualF1Drop(x, y,
        out int dropX, out int dropY, out string dropCorner))
    {
      return false;
    }

    return DropHeldWorldItemAt(dropX, dropY, dropCorner, inWallRecess: false);
  }

  private bool DropHeldWorldItemAt(int dropX, int dropY, string dropCorner, bool inWallRecess)
  {
    bool heldTorch = inWallRecess && HasPickedUpTorchOnCursor();
    string heldId = heldTorch ? previewHeldTorchId : previewHeldFloorItemId;
    FloorItemPlacement heldItem = heldTorch
        ? new FloorItemPlacement { type = "Torch", instanceId = heldId }
        : previewHeldFloorItem;
    if (heldItem == null || string.IsNullOrEmpty(heldId)) return false;
    // Validate the registered ground artwork before moving the item.
    Texture2D texture = GetFloorItemTexture(heldItem);
    if (texture == null)
    {
      LogMissingArtworkCyan("F1 FLOOR DROP: missing world artwork for '"
          + heldItem.type + "'; item remains on cursor.");
      return true;
    }
    if (previewMovedFloorItems.ContainsKey(heldId))
    {
      Debug.LogError("FLOOR ITEM: duplicate instance " + heldId);
      return true;
    }
    if (!previewItemInstances.TryGetValue(heldId,
        out ItemInstance floorDropInstance))
    {
      Debug.LogError("ITEM INSTANCE: missing floor item " + heldId);
      return true;
    }
    heldItem.level = previewDungeonLevel;
    heldItem.x = dropX;
    heldItem.y = dropY;
    heldItem.cell = dropCorner;
    heldItem.instanceId = heldId;
    heldItem.inWallRecess = inWallRecess;
    previewMovedFloorItems.Add(heldId, heldItem);
    previewMovedFloorItemOrder.Add(heldId);
    MoveItemInstance(floorDropInstance, "Floor", level: previewDungeonLevel,
        tileX: dropX, tileY: dropY, corner: dropCorner);
    previewHeldFloorItemId = null;
    previewHeldFloorItem = null;
    previewHeldFloorItemCursor = null;
    previewFloorPickupCompleted = false;
    if (heldTorch)
    {
      previewHeldTorchId = null;
      previewHeldTorchCursor = null;
    }
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    RefreshEditModePreview();
    return true;
  }

  // A torch on the cursor becomes an ordinary held item, so a champion can take
  // it (owner 2026-12-12). Same instance id; its holder stays empty.
  private void ConvertHeldTorchToItem()
  {
    if (!HasPickedUpTorchOnCursor()) return;
    string id = previewHeldTorchId;
    if (!previewItemInstances.TryGetValue(id, out ItemInstance torch))
    {
      Debug.LogError("ITEM INSTANCE: missing torch " + id);
      return;
    }
    if (!torch.HasTorchState)
    {
      torch.HasTorchState = true;
      torch.RemainingFuel = 15; // Full charge, as for starting torches.
    }
    previewHeldFloorItemId = id;
    previewHeldFloorItem = new FloorItemPlacement {
      level = previewDungeonLevel, type = "Torch", x = previewX, y = previewY,
      cell = "N", instanceId = id
    };
    previewHeldFloorItemCursor = previewHeldTorchCursor;
    previewFloorPickupCompleted = true;
    previewHeldTorchId = null;
    previewHeldTorchCursor = null;
  }

  private void ClearStaleHeldTorchState()
  {
    if (string.IsNullOrEmpty(previewHeldTorchId) && previewHeldTorchCursor == null)
      return;
    if (HasPickedUpTorchOnCursor())
      return;
    previewHeldTorchId = null;
    previewHeldTorchCursor = null;
    HideHeldItemPointerOverlay();
  }

  private string MakeTorchHolderInstanceKey(WallOrnamentPlacement ornament)
  {
    return previewDungeonLevel + ":" + ornament.x + ":" + ornament.y
        + ":" + ornament.wall.ToUpperInvariant() + ":Weapon:2";
  }

  private bool IsVisibleItemRecess(WallOrnamentPlacement ornament)
  {
    string family = GetCurrentDosWallOrnamentFamily(ornament);
    return family == "ViAltar" || (family == "SquareAlcove"
        && IsPreviewFeatureEnabled(GetStrictDosWallFeatureKey(ornament, family)));
  }

  private static Texture2D FindExactTorchTexture(string name, int width, int height)
  {
    string query = System.IO.Path.GetFileNameWithoutExtension(name);
    string[] guids = AssetDatabase.FindAssets(query + " t:Texture2D");
    Texture2D result = null;
    int count = 0;
    foreach (string guid in guids)
    {
      string path = AssetDatabase.GUIDToAssetPath(guid);
      if (!string.Equals(System.IO.Path.GetFileName(path), name,
              System.StringComparison.Ordinal))
        continue;
      ++count;
      result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
    if (count != 1 || result == null || result.width != width
        || result.height != height || !result.isReadable)
    {
      LogMissingArtworkCyan("TORCH PICKUP: expected one readable " + width + "x"
          + height + " texture '" + name + "'; matches=" + count);
      return null;
    }
    return result;
  }

  // Transfer the same held torch back to its own empty wall fixture.  The
  // fixture key remains the item identity; no new torch is allocated.
  private static string FloorCornerForFacing(DungeonFacing facing, bool right)
  {
    // N/E/S/W are NW/NE/SE/SW map-space corners.
    // This helper is for the player's CURRENT tile when dropping onto an F1 wall:
    // choose the two FRONT corners of the current square.
    switch (facing)
    {
      case DungeonFacing.North: return right ? "E" : "N";
      case DungeonFacing.East:  return right ? "S" : "E";
      case DungeonFacing.South: return right ? "W" : "S";
      default:                  return right ? "N" : "W";
    }
  }

  // The corner on the far edge of a tile (the side the party looks toward), on the
  // left or right of the lane. Worked out from the view basis, so it does not
  // depend on how the corner letters were numbered.
  // N/E/S/W corner names mean NW/NE/SE/SW.
  private static string FloorCornerDiagonalName(string corner)
  {
    switch (corner)
    {
      case "N": return "NW";
      case "E": return "NE";
      case "S": return "SE";
      case "W": return "SW";
      default: return "?";
    }
  }

  private static string GetFarCornerNextToDoor(DungeonFacing facing, bool right)
  {
    GetFloorItemViewBasis(facing, out int forwardX, out int forwardY,
        out int rightX, out int rightY);
    foreach (string name in new[] { "N", "E", "S", "W" })
    {
      if (!TryGetFloorItemSubSquareOffset(name, out int ox, out int oy)) continue;
      int forward = ox * forwardX + oy * forwardY;
      int lateral = ox * rightX + oy * rightY;
      if (forward > 0 && (lateral > 0) == right) return name;
    }
    return FloorForwardVisibleCornerForFacing(facing, right);
  }

  private static string FloorForwardVisibleCornerForFacing(DungeonFacing facing, bool right)
  {
    // For a landed thrown item, use the two VISIBLE corners of the TARGET tile
    // directly ahead in that lane. This converts the transient missile lane into
    // the ordinary floor-item corner system. The missile subtile trace remains
    // unchanged; only the final floor placement uses this mapping.
    switch (facing)
    {
      case DungeonFacing.North: return right ? "S" : "W";
      case DungeonFacing.East:  return right ? "W" : "N";
      case DungeonFacing.South: return right ? "N" : "E";
      // West: the visible corners are the east edge, NE ("E") and SE ("S"); the
      // right lane is north. (Was swapped: right throws landed on the left.)
      default:                  return right ? "E" : "S";
    }
  }

  private bool TryDropHeldTorchOnFloor(float logicalX, float logicalY)
  {
    ClearStaleHeldTorchState();
    if (!HasPickedUpTorchOnCursor() || championSheetVisible)
      return false;
    // Use the same original CSBwin F0/F1 drop regions as all other items.
    // Returning the torch to its holder is tested first by the click handler.
    if (!TryResolveManualF1Drop(logicalX, logicalY,
        out int dropX, out int dropY, out string dropCorner)) return false;
    // Do not modify occupancy/hand state if ground artwork is unavailable.
    if (GetTorchGroundTexture() == null)
      return true;
    string id = previewHeldTorchId;
    if (previewDroppedTorches.ContainsKey(id))
    {
      Debug.LogError("TORCH DROP: item already has a floor location: " + id);
      return true;
    }
    if (!previewItemInstances.TryGetValue(id, out ItemInstance droppedTorchInstance))
    {
      Debug.LogError("ITEM INSTANCE: missing torch " + id);
      return true;
    }
    previewDroppedTorches.Add(id, new DroppedTorch
    {
      id = id, level = previewDungeonLevel, x = dropX, y = dropY,
      corner = dropCorner
    });
    previewDroppedTorchOrder.Add(id);
    MoveItemInstance(droppedTorchInstance, "Floor", level: previewDungeonLevel,
        tileX: dropX, tileY: dropY,
        corner: dropCorner);
    previewHeldTorchId = null;
    previewHeldTorchCursor = null;
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    RefreshEditModePreview();
    Debug.Log("TORCH DROP: moved existing " + id + " onto level "
        + previewDungeonLevel + " tile " + dropX + "," + dropY
        + " corner " + previewDroppedTorches[id].corner);
    return true;
  }

  private Texture2D GetTorchGroundTexture()
  { return LoadRegisteredF1GroundArtwork("Torch"); }

  private FloorItemPlacement DroppedTorchPlacement(DroppedTorch item)
  { return new FloorItemPlacement { type = "Torch", x = item.x, y = item.y, cell = item.corner, level = item.level, instanceId = item.id }; }
  private int DroppedTorchPile(DroppedTorch item)
  {
    int n = 0;
    foreach(var other in GetCurrentFloorItems())
      if(other.x == item.x && other.y == item.y && other.cell == item.corner && IsPreviewFeatureEnabled(GetFloorItemFeatureKey(other)) && GetFloorItemTexture(other) != null) n++;
    foreach(string id in previewDroppedTorchOrder) {
      if(id == item.id) break;
      if(previewDroppedTorches.TryGetValue(id, out DroppedTorch other) && other.x == item.x && other.y == item.y && other.corner == item.corner) n++;
    }
    return n;
  }
  private void DrawTorchDownCalibrationRow()
  {
    foreach(var item in previewDroppedTorches.Values) {
      if(!TryGetDroppedTorchFloorSlot(item, out FloorItemDepth depth, out bool right)) continue;
      var placement = DroppedTorchPlacement(item);
      EditorGUILayout.BeginHorizontal();
      GUILayout.Label("Torch " + GetViewEditFloorItemDistance(placement), EditorStyles.boldLabel);
      DrawNativeDosFloorCalibration(placement, DroppedTorchPile(item));
      EditorGUILayout.EndHorizontal();
    }
  }

  private void BlitDroppedTorchesIntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if(pixels == null) return;
    foreach(string id in previewDroppedTorchOrder) {
      if(!previewDroppedTorches.TryGetValue(id, out DroppedTorch item) || !TryGetDroppedTorchFloorSlot(item, out FloorItemDepth depth, out bool right)) continue;
      var placement = DroppedTorchPlacement(item);
      var sprite = GetFloorItemTexture(placement);
      if (sprite != null)
        BlitNativeDosFloorItem(pixels, placement, sprite, DroppedTorchPile(item), maskByWalls: true);
    }
  }

  private bool TryPickupGroundTorchAt(float logicalX, float logicalY)
  {
    ClearStaleHeldTorchState();
    if (HasAnyItemOnCursor() || championSheetVisible)
      return false;
    for (int i = previewDroppedTorchOrder.Count - 1; i >= 0; i--)
    {
      string torchId = previewDroppedTorchOrder[i];
      if (!previewDroppedTorches.TryGetValue(torchId, out DroppedTorch item))
      {
        Debug.LogError("TORCH PICKUP: missing ordered floor torch " + torchId);
        return true;
      }
      if (!TryGetDroppedTorchFloorSlot(item, out FloorItemDepth depth, out bool right) || GetViewEditFloorItemDistance(DroppedTorchPlacement(item)) != "F1") continue;
      var placement = DroppedTorchPlacement(item);
      if (IsFloorItemClickOccluded(placement, logicalX, logicalY)) continue;
      var r = ResolveNativeDosFloorItem(placement, DroppedTorchPile(item));
      if (r == null || !r.ClippedX.HasValue || !r.ClippedY.HasValue || !new Rect(r.ClippedX.Value, r.ClippedY.Value+33, r.ClippedWidth, r.ClippedHeight).Contains(new Vector2(logicalX, logicalY))) continue;
      Texture2D cursor = FindExactTorchTexture("Torch_Unlit_16x16.png", 16, 16);
      if (cursor == null || GetTorchGroundTexture() == null)
        return true;
      if (!previewItemInstances.TryGetValue(item.id, out ItemInstance pickupTorchInstance))
      {
        Debug.LogError("ITEM INSTANCE: missing ground torch " + item.id);
        return true;
      }
      MoveItemInstance(pickupTorchInstance, "Cursor");
      previewHeldTorchId = item.id;
      previewHeldTorchCursor = cursor;
      previewDroppedTorches.Remove(item.id);
      previewDroppedTorchOrder.RemoveAt(i);
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
      RefreshEditModePreview();
      return true;
    }
    return false;
  }

  // "Wuuf Bones" and the like share the art and weight of "Bones".
  private static bool IsChampionBones(string type) =>
      type != null && type.EndsWith(" Bones", System.StringComparison.Ordinal);

  private string GetPhysicalItemArtworkType(string id, string authoredType)
  {
    if (IsChampionBones(authoredType)) return "Bones";
    if (id != null && previewItemInstances.TryGetValue(id, out ItemInstance item)
        && item.WaterServings >= 0)
      return WaterContainerArtworkType(WaterContainerCapacity(item.ItemType), item.WaterServings);
    return WaterContainerCapacity(authoredType) == 1
        && NormalizeChampionAssetKey(authoredType) != "WATERFLASK" ? "Potion Empty" : authoredType;
  }

  private string GetFloorItemArtworkType(FloorItemPlacement item)
  {
    return GetPhysicalItemArtworkType(GetFloorItemInstanceId(item), item.type);
  }

  private bool TryDropKeyForClickedLock(float x, float y)
  {
    if (championSheetVisible || previewMiniMap == null
        || !TryGetRenderedFrontLock(x, y, out WallOrnamentPlacement lockPlacement))
      return false;
    if (lockPlacement.wallTilePlacement
        && System.Enum.TryParse(lockPlacement.wall, out DungeonFacing face)
        && previewMiniMap.TryGetKeyForLock(lockPlacement.x, lockPlacement.y, (int)face,
            lockPlacement.ornamentOrdinal, out Vector2Int door, out int keyIcon)
        && TryCreateDoorKeyDrop(door, keyIcon, previewX, previewY, previewFacing, x >= 112f,
            out FloorItemPlacement placement))
      GiveDoorKey(placement);
    return true;
  }

  private bool TryReturnHeldTorchToVisibleHolder(float logicalX, float logicalY)
  {
    ClearStaleHeldTorchState();
    if (championSheetVisible) return false;
    if (!TryGetRenderedDosFrontOrnamentHit("EmptyTorchHolder", logicalX, logicalY,
        out WallOrnamentPlacement ornament)) return false;
    string id = MakeTorchHolderInstanceKey(ornament);
    // A holder torch that was carried as an ordinary item goes back the same way.
    if (previewFloorPickupCompleted && previewHeldFloorItem != null
        && previewHeldFloorItemId == id && previewRemovedTorchHolderKeys.Contains(id))
    {
      previewHeldTorchId = id;
      previewHeldTorchCursor = previewHeldFloorItemCursor;
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    if (!HasPickedUpTorchOnCursor()) return false;
    if (!string.Equals(ornament.type, "FullTorchHolder", System.StringComparison.OrdinalIgnoreCase)
        || id != previewHeldTorchId || !previewRemovedTorchHolderKeys.Contains(id))
      return true; // Empty but unrelated fixture: consume the click, do not drop/throw.
    if (!CanDrawStrictDosFrontOrnament("FullTorchHolder", ornament)) return true;
    if (!previewItemInstances.TryGetValue(id, out ItemInstance returnedTorchInstance)
        || returnedTorchInstance.Location != "Cursor")
    {
      LogMissingArtworkCyan("TORCH HOLDER: missing held item instance " + id);
      return true;
    }
    MoveItemInstance(returnedTorchInstance, "Holder", level: previewDungeonLevel,
        tileX: ornament.x, tileY: ornament.y);
    previewRemovedTorchHolderKeys.Remove(id);
    previewHeldTorchId = null;
    previewHeldTorchCursor = null;
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    RefreshEditModePreview();
    Debug.Log("TORCH HOLDER: returned existing item " + id
        + "; holder full; mouse hand empty.");
    return true;
  }

  private bool TryPickupVisibleTorchAt(float logicalX, float logicalY)
  {
    ClearStaleHeldTorchState();
    if (championSheetVisible || HasAnyItemOnCursor()) return false;
    if (!TryGetRenderedDosFrontOrnamentHit("FullTorchHolder", logicalX, logicalY,
        out WallOrnamentPlacement ornament)) return false;
    string id = MakeTorchHolderInstanceKey(ornament);
    if (previewRemovedTorchHolderKeys.Contains(id)) return true;
    // Do not allocate or transfer the torch if its empty-holder state or
    // cursor artwork is unavailable. Use the registered native geometry.
    if (!CanDrawStrictDosFrontOrnament("EmptyTorchHolder", ornament)) return true;
    Texture2D cursorImage = FindExactTorchTexture("Torch_Unlit_16x16.png", 16, 16);
    if (cursorImage == null) return true;
    ItemInstance heldTorchInstance = EnsureWorldItemInstance(id, "Torch",
        "Holder", previewDungeonLevel, ornament.x, ornament.y, null);
    if (heldTorchInstance == null) return true;
    if (heldTorchInstance.Location != "Holder")
    {
      LogMissingArtworkCyan("TORCH HOLDER: item is not in its fixture " + id);
      return true;
    }
    MoveItemInstance(heldTorchInstance, "Cursor");
    previewHeldTorchId = id;
    previewHeldTorchCursor = cursorImage;
    previewRemovedTorchHolderKeys.Add(id);
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    RefreshEditModePreview();
    return true;
  }
}
