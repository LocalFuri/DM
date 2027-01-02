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

// Part of ViewportLayoutEditor (partial class). Wall/floor ornaments, inscriptions, alcoves, levers and switches.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void PlayPressureSwitchSound()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings == null)
    {
      Debug.LogError("PRESSURE SWITCH: DungeonAudioSettings asset is missing. Assign a settings asset in the project.");
      return;
    }

    AudioClip clip = settings.switchSound;
    if (clip == null)
    {
      Debug.LogError("PRESSURE SWITCH: assign Switch to DungeonAudioSettings > Dungeon Floor Switch > Switch Sound.");
      return;
    }

    float volume = Mathf.Clamp01(settings.switchVolume);
    clip = ResolvePreviewClip(clip, ref volume);
    if (volume <= 0f) return;
    AudioClip previewClip = GetVolumeAdjustedPreviewClip(
        clip, volume, ref cachedSwitchPreviewClip, ref cachedSwitchPreviewVolume, resolveLibraryOverride: false);
    if (previewClip == null)
    {
      Debug.LogError("PRESSURE SWITCH: unable to prepare the assigned Switch AudioClip.");
      return;
    }
    PlayResolvedEditorPreviewClip(previewClip);
  }

  // Level 0 retains its verified map inscription metadata; other levels load
  // the complete researched inscription dataset separately from map geometry.
  private bool ReloadWallInscriptionsFromLevelJson()
  {
    string path = PreviewLevelMapPaths[previewDungeonLevel];
    if (!File.Exists(path))
    {
      previewWallInscriptions = new WallInscriptionEntry[0];
      Debug.LogError("WALL INSCRIPTION DATA MISSING: Level " + previewDungeonLevel
          + " map does not exist: " + path);
      return false;
    }

    try
    {
      string json = File.ReadAllText(path);
      WallInscriptionMapRoot root =
          JsonUtility.FromJson<WallInscriptionMapRoot>(json);
      // Keep Level 0's existing verified source-wall coordinates, stable
      // TextDataWordOffset keys and accepted HALL OF CHAMPIONS calibration.
      if (previewDungeonLevel != 0)
      {
        if (!File.Exists(InscriptionPositionsPath))
        {
          previewWallInscriptions = new WallInscriptionEntry[0];
          Debug.LogError("WALL INSCRIPTION DATA MISSING: " + InscriptionPositionsPath);
          return false;
        }
        InscriptionPositionRoot positions =
            JsonUtility.FromJson<InscriptionPositionRoot>(
                File.ReadAllText(InscriptionPositionsPath));
        if (positions == null || positions.inscriptions == null)
        {
          previewWallInscriptions = new WallInscriptionEntry[0];
          Debug.LogError("WALL INSCRIPTION DATA INVALID: " + InscriptionPositionsPath);
          return false;
        }
        var selected = new List<WallInscriptionEntry>();
        for (int i = 0; i < positions.inscriptions.Length; i++)
        {
          InscriptionPositionEntry item = positions.inscriptions[i];
          if (item.level != previewDungeonLevel) continue;
          if (string.IsNullOrEmpty(item.text))
          {
            Debug.LogError("WALL INSCRIPTION TEXT MISSING: level=" + item.level
                + " tile=" + item.x + "," + item.y);
            return false;
          }
          // Source entries are wall-facing reading locations (the map
          // metadata is not changed). Resolve the actual wall tile below.
          selected.Add(new WallInscriptionEntry {
            x = item.x, y = item.y, dir = item.wall,
            Text = item.text, Visible = item.initiallyHidden ? 0 : 1,
            TextDataWordOffset = 10000 + i
          });
        }
        previewWallInscriptions = selected.ToArray();
        return true;
      }
      if (root == null || root.wall_inscriptions == null)
      {
        previewWallInscriptions = new WallInscriptionEntry[0];
        Debug.LogError("WALL INSCRIPTION DATA MISSING: Level 00 map's verified inscriptions");
        return false;
      }
      previewWallInscriptions = root.wall_inscriptions;
      // Level 00 still carries original DAT coordinates for several texts.
      // Reconcile the Altar inscription with the verified reading-tile
      // coordinate in DungeonInscriptions.json. Keep the original record's
      // stable offset/calibration key and all other Level 00 records intact.
      if (File.Exists(InscriptionPositionsPath))
      {
        InscriptionPositionRoot authoritative =
            JsonUtility.FromJson<InscriptionPositionRoot>(
                File.ReadAllText(InscriptionPositionsPath));
        if (authoritative != null && authoritative.inscriptions != null)
        {
          InscriptionPositionEntry altar = null;
          foreach (InscriptionPositionEntry item in authoritative.inscriptions)
            if (item.level == 0 && item.x == 4 && item.y == 17
                && item.wall == "E")
            {
              altar = item;
              break;
            }
          if (altar != null)
          {
            bool updated = false;
            foreach (WallInscriptionEntry entry in previewWallInscriptions)
            {
              if (entry == null || string.IsNullOrEmpty(entry.Text)
                  || !entry.Text.ToUpperInvariant().Contains("ALTAR OF"))
                continue;
              entry.x = altar.x;
              entry.y = altar.y;
              entry.dir = altar.wall;
              entry.SourceMapLocation = null;
              entry.Text = altar.text;
              entry.Visible = altar.initiallyHidden ? 0 : 1;
              updated = true;
              break;
            }
            if (!updated)
              Debug.LogError("INSCRIPTION: Level 00 Altar record was not found"
                  + " in the existing wall_inscriptions array.");
          }
          else
            Debug.LogError("INSCRIPTION: missing Level 00 (4,17) E in "
                + InscriptionPositionsPath);
        }
      }
      if (previewDungeonLevel == 0 && previewWallInscriptions.Length != 4)
        Debug.LogWarning("WALL INSCRIPTION: Level 0 expected four text entries"
            + " but got " + previewWallInscriptions.Length + " from " + path);
      return true;
    }
    catch (System.Exception ex)
    {
      previewWallInscriptions = new WallInscriptionEntry[0];
      Debug.LogError("WALL INSCRIPTION DATA ERROR: " + path + " — " + ex.Message);
      return false;
    }
  }

  // Strict DOS-only ornament stages. No family-specific legacy drawing.
  // Unregistered DOS artwork is reported in cyan, and not fabricated.


  /// <summary>
  /// Post-map feature layer. This method is intentionally called only after
  /// floor/ceiling/walls/doors/stairs have completed their geometry pass.
  /// Preserve non-ornament gameplay draw ordering.
  /// </summary>
  // Ordinary standard wall slots use the regression-tested DOS resolver.
  // Champion frames and F1 portraits use the same standard slots.
  // Special faces and floor decorations remain unresolved.
  private void BlitPostMapFeaturesAndOrnamentsIntoPreview(Color32[] pixels, bool side2OrnamentsDrawn)
  {
    BlitStrictDosWallOrnaments(pixels, skipSide2: side2OrnamentsDrawn);
    BlitDosNativeFloorOrnaments(pixels);
    BlitDroppedTorchesIntoPreview(pixels);
    PatchAltarInscriptionMortarJoint(pixels);
    if (HasVisibleEnabledWallInscriptionAtPreviewPose())
      BlitWallInscriptionsIntoPreview(pixels);
    BlitFloorItemsIntoPreview(pixels);
    BlitMonsterDeathCloud(pixels);
    // At each depth, draw the center jambs, panel, then button.
    // Lateral doors are drawn in the depth-ordered wall pass above.
    BlitSuspendedThrownItemsIntoPreview(pixels);
    BlitSpellMissiles(pixels);
    BlitScreamerBursts(pixels);
    for (int depth = 3; depth >= 1; depth--)
    {
      // Owner 2026-12-18: far to near. Monsters in this depth's tile (including a
      // doorway) go under the door panel; nearer monsters are drawn after it.
      BlitDosNativeMonstersIntoPreview(pixels, depth);
      BlitDosDoorJambsAtDepth(pixels, depth);
      BlitDosDoorPanels(pixels, lateralDepth: 0, centerDepth: depth);
      BlitClosingDoorOccupants(pixels, depth);
      switch (depth)
      {
        case 3: BlitDosDoorButtonF3(pixels); break;
        case 2: BlitDosDoorButtonF2(pixels); break;
        case 1: BlitDosDoorButtonF1(pixels); break;
      }
    }
  }
  private void BlitDosNativeFloorOrnaments(Color32[] pixels)
  {
    if (pixels == null || previewMiniMap == null
        || (previewPuddleFloors.Count == 0 && previewMossFloors.Count == 0)) return;
    DosFloorPreviewRoot data;
    try
    {
      data = JsonUtility.FromJson<DosFloorPreviewRoot>(File.ReadAllText(DosFloorPreviewDataPath));
      if (data == null || data.schemaVersion != 1 || data.families == null)
        throw new System.IO.InvalidDataException("invalid native floor data");
    }
    catch (System.Exception e) { ReportDosFloorPreview(e.Message); return; }
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    DungeonMap.GetRightOffset(previewFacing, out int rx, out int ry);
    if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    for (int depth = 3; depth >= 1; depth--)
    {
      for (int lane = -1; lane <= 1; lane++)
      {
      int x = previewX + fx * depth + rx * lane, y = previewY + fy * depth + ry * lane;
      foreach (var family in data.families)
      {
        if (family == null) continue;
        HashSet<int> tiles;
        switch (family.name)
        {
          case "Puddle": tiles = previewPuddleFloors; break;
          case "Moss": tiles = previewMossFloors; break;
          default: ReportDosFloorPreview("unknown native floor ornament family " + family.name); continue;
        }
        if (!IsFloorOrnamentProjectionVisibleInCurrentPose(tiles, x, y, depth, lane, true)) continue;
        if (family.views == null)
        { ReportDosFloorPreview("missing native floor ornament views " + family.name); continue; }
        var view = System.Array.Find(family.views, v => v != null && v.depth == depth && v.lane == lane);
        string projection = lane == 0 ? "F" + depth : "S" + depth + (lane < 0 ? ":Left" : ":Right");
        if (view == null || (view.mode != 0 && view.mode != 6 && view.mode != 8) || view.clip != 4 || view.width <= 0 || view.height <= 0)
        { ReportDosFloorPreview("missing or invalid native projection " + family.name + " " + projection); continue; }
        string feature = MakePreviewFeatureKey(family.name, x, y, null);
        string key = "FloorOrnamentProjection:" + family.name + ":" + projection;
        Vector2Int offset = Vector2Int.zero;
        bool found = false, duplicate = false;
        foreach (var entry in calibration.offsets)
        {
          if (entry == null || !string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase)) continue;
          if (found) { duplicate = true; break; }
          found = true; offset = new Vector2Int(entry.dx, entry.dy);
        }
        if (duplicate) { ReportDosFloorPreview("duplicate offset " + key); continue; }
        if (dosOrnamentOffsetDrafts.TryGetValue(key, out Vector2Int draft)) offset = draft;
        Texture2D sprite = AssetDatabase.LoadAssetAtPath<Texture2D>(view.path);
        if (sprite == null || !sprite.isReadable || sprite.width != view.width || sprite.height != view.height)
        { ReportDosFloorPreview("missing or invalid readable native artwork " + view.path); continue; }

        bool enabled = IsPreviewFeatureEnabled(feature);
        int left = view.x - (view.mode == 8 ? 0 : view.mode == 6 ? sprite.width - 1 : ((sprite.width + 1) >> 1)) + offset.x;
        int top = view.y - ((sprite.height + 1) >> 1) + offset.y;
        Color32[] source = sprite.GetPixels32();
        var trace = new DosFloorPixelTrace { key = key };
        dosFloorPixelTrace.Add(trace);
        int opaque = 0, partial = 0, blue = 0;
        foreach (var c in source) { if (c.a == 255) { opaque++; if (c.b > c.r && c.b > c.g) blue++; } else if (c.a != 0) partial++; }
        int sx0 = Mathf.Clamp(-left, 0, sprite.width), sx1 = Mathf.Clamp(DungeonViewportWidth - left, 0, sprite.width);
        int sy0 = Mathf.Clamp(-top, 0, sprite.height), sy1 = Mathf.Clamp(DungeonViewportHeight - top, 0, sprite.height);
        trace.description = "Set " + enabled + "; offset " + offset.x + "," + offset.y
          + "; dest " + left + "," + top + " " + sprite.width + "x" + sprite.height
          + "; mirror " + view.mirror + "\nsource clipped X " + (view.mirror ? sprite.width - sx1 : sx0) + ".." + (view.mirror ? sprite.width - sx0 : sx1)
          + " Y " + sy0 + ".." + sy1 + " (end exclusive); opaque " + opaque + "; partial alpha " + partial + "; blue " + blue;
        bool hasOccludedPixel = false;
        bool hasUncoveredPixel = false;
        for (int sy = 0; sy < sprite.height; sy++)
        {
          int dy = top + sy;
          if (dy < 0 || dy >= DungeonViewportHeight) continue;
          for (int sx = 0; sx < sprite.width; sx++)
          {
            int dx = left + sx;
            if (dx < 0 || dx >= DungeonViewportWidth) continue;
            Color32 pixel = source[(sprite.height - 1 - sy) * sprite.width + (view.mirror ? sprite.width - 1 - sx : sx)];
            if (pixel.a != 255) continue;
            int dst = (PreviewHeight - 1 - 33 - dy) * PreviewWidth + dx;
            // DOS draws nearer geometry over floor decorations. The stored depth is
            // depth + 1, so a cutoff of depth covers only strictly nearer surfaces.
            if (IsFloorPixelOccluded(dst, depth))
            {
              hasOccludedPixel = true;
              continue;
            }

            hasUncoveredPixel = true;
            if (!enabled) continue;
            pixels[dst] = pixel;
            trace.written[dst] = pixel;
          }
        }

        if (hasUncoveredPixel || !hasOccludedPixel || dosOrnamentOffsetDrafts.ContainsKey(key))
          renderedDosFloorRows.Add(new DosFloorPreviewRow
          {
            caption = family.name + " " + ShortProjectionLabel(projection)
                + " " + x + "," + y + " " + ShortFacingLabel(previewFacing),
            featureKey = feature,
            offsetKey = key,
            offset = offset,
            inspectionSource = sprite,
            inspectionMirror = view.mirror
          });
      }
      }
    }
  }
  private void DrawDosNativeFloorOrnamentRows(float pitAndPortcullisCaptionWidth)
  {
    if (championSheetVisible || editModePreviewTexture == null || renderedDosLevel != previewDungeonLevel
        || renderedDosX != previewX || renderedDosY != previewY || renderedDosFacing != previewFacing) return;
    bool refresh = false;
    foreach (var row in renderedDosFloorRows.ToArray())
    {
      EditorGUILayout.BeginHorizontal();
      var style = new GUIStyle(EditorStyles.boldLabel); style.normal.textColor = Color.magenta;
      DrawFeatureInspectionCaption(row.caption, style, row.inspectionSource, row.inspectionMirror,
          opaqueOnly: true,
          minimumWidth: IsFloorPitCalibrationCaption(row.caption) ? pitAndPortcullisCaptionWidth : 0f);
      bool enabled = IsPreviewFeatureEnabled(row.featureKey);
      bool nextEnabled = DrawCompactMouseOnlyToggle("Set", enabled, false);
      bool dirty = dosOrnamentOffsetDrafts.ContainsKey(row.offsetKey);
      int dx = row.coordinateOrigin.x + row.offset.x, dy = row.coordinateOrigin.y + row.offset.y;
      DrawIntStepperInline("X", ref dx, 1, dirty, true, 19f, 34f);
      DrawIntStepperInline("Y", ref dy, 1, dirty, true, 19f, 34f);
      bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
      NoteContentRight(); EditorGUILayout.EndHorizontal();
      if (enabled != nextEnabled) { SetPreviewFeatureEnabled(row.featureKey, nextEnabled); refresh = true; }
      var next = new Vector2Int(
          Mathf.Clamp(dx - row.coordinateOrigin.x, -PreviewWidth, PreviewWidth),
          Mathf.Clamp(dy - row.coordinateOrigin.y, -PreviewHeight, PreviewHeight));
      if (next != row.offset) { dosOrnamentOffsetDrafts[row.offsetKey] = next; refresh = true; }
      if (apply && SaveStrictDosOffset(row.offsetKey, next)) { dosOrnamentOffsetDrafts.Remove(row.offsetKey); refresh = true; }
    }
    if (refresh) { previewPositionChangedThisFrame = true; RefreshEditModePreview(); RepaintGameViews(); Repaint(); }
  }

  private void BlitStrictDosWallOrnaments(Color32[] pixels, bool side2Only = false, bool skipSide2 = false)
  {
    if (!IsViewport17WallAuthorityActive()) return;
    // DOS view order is far to near. The D2 lateral front faces share
    // the draw list with the other mapped wall faces.
    var pending = new List<KeyValuePair<int, WallOrnamentPlacement>>();
    if (previewWallOrnaments != null)
    foreach (WallOrnamentPlacement ornament in previewWallOrnaments)
    {
      // Champion map placements are authoritative for mirror identity/state.
      if (ornament != null && string.Equals(ornament.type, "ChampionMirror",
          System.StringComparison.OrdinalIgnoreCase)) continue;
      if (ornament == null || !IsSharedWallFeatureVisible(ornament.x, ornament.y, ornament.wall,
              ornament.wallTilePlacement)) continue;
      if (!TryGetStrictDosStandardView(ornament, out int view))
      {
        ReportStrictOrnamentMissing(ornament.type, "wall face", "verified DOS view mapping", ornament);
        continue;
      }
      bool isSide2 = view == 7 || view == 8;
      if ((side2Only && !isSide2) || (skipSide2 && isSide2)) continue;
      pending.Add(new KeyValuePair<int, WallOrnamentPlacement>(view, ornament));
    }
    // Adapt physical champion map faces to the same ordinary wall draw list.
    // No independent mirror geometry, sampler, clipping or calibration path.
    if (previewChampionMirrors != null)
    foreach (ChampionMirrorPlacement mirror in previewChampionMirrors)
    {
      if (mirror == null || string.IsNullOrEmpty(mirror.champion)
          || !IsChampionMirrorVisibleFromPlayerSide(mirror)) continue;
      var placement = new WallOrnamentPlacement {
        type = "ChampionMirror", champion = mirror.champion, x = mirror.x, y = mirror.y,
        wall = mirror.wall, wallTilePlacement = true
      };
      if (!TryGetStrictDosStandardView(placement, out int mirrorView))
      {
        ReportStrictOrnamentMissing(placement.type, "wall face", "verified DOS view mapping", placement);
        continue;
      }
      bool isSide2 = mirrorView == 7 || mirrorView == 8;
      if ((side2Only && !isSide2) || (skipSide2 && isSide2)) continue;
      pending.Add(new KeyValuePair<int, WallOrnamentPlacement>(mirrorView, placement));
    }
    if (pending.Count == 0 || !TryGetStrictDosGeometry(out DosOrnamentGeometryResolver resolver)) return;
    if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return;
    pending.Sort((a, b) => a.Key.CompareTo(b.Key));
    foreach (var entry in pending)
    {
      string family = GetCurrentDosWallOrnamentFamily(entry.Value);
      if (!DosWallOrnamentRegistry.TryGetValue(family, out DosWallOrnamentRegistration registration))
      {
        ReportStrictOrnamentMissing(family, "view " + entry.Key, "verified native DOS registration", entry.Value);
        continue;
      }
      Texture2D scaled = null;
      Texture2D portraitCanvas = null;
      try
      {
        GetStrictDosOrnamentOffset(calibration, family, entry.Key, out int dx, out int dy);
        string draftKey = GetStrictDosOffsetKey(family, entry.Key, out _);
        if (dosOrnamentOffsetDrafts.TryGetValue(draftKey, out Vector2Int draft))
        { dx = draft.x; dy = draft.y; }
        DosOrnamentGeometryResolver.Result r = resolver.Resolve(registration.type, entry.Key, dx, dy);
        dosCurrentOrnamentGeometry = " | DOS view " + entry.Key
            + " | clipped X=" + r.ClippedX + " Y=" + r.ClippedY
            + " | W=" + r.Width + " H=" + r.Height;
        if (!r.ClippedX.HasValue || !r.ClippedY.HasValue || !r.SourceX.HasValue || !r.SourceY.HasValue)
          continue; // Fully clipped by original layout.
        // Retain a calibration row when Set is off, without drawing or hit-testing it.
        if (!IsPreviewFeatureEnabled(GetStrictDosWallFeatureKey(entry.Value, family)))
        {
          renderedDosWallOrnaments.Add(new RenderedDosWallOrnament {
            placement = entry.Value, family = family, view = entry.Key,
            screenBounds = Rect.zero, width = r.Width, height = r.Height, dx = dx, dy = dy
          });
          continue;
        }
        if (!TryLoadStrictDosOrnamentSource(family, registration, r, entry.Value, out Texture2D source))
          continue;
        // F1 unrecruited: composite the portrait inside the native mirror frame.
        // Keep the same resolved frame canvas, clipping and calibration.
        if (family == "ChampionMirror" && entry.Key == 14
            && !IsPreviewChampionTaken(entry.Value.champion))
        {
          if (!TryBuildStrictDosChampionPortraitCanvas(entry.Value.champion,
              source, entry.Value, out portraitCanvas)) continue;
          source = portraitCanvas;
        }
        if ((entry.Key == 0 || entry.Key == 1) && r.PaletteGroup != "D3 special")
        {
          ReportStrictOrnamentMissing(family, r.ViewName, "verified DOS outer D3 palette group; resolver returned " + r.PaletteGroup, entry.Value);
          continue;
        }
        byte[] palette;
        switch (r.PaletteGroup)
        {
          case "native": palette = DosNativeOrnamentColorMap; break;
          case "D2": palette = WallOrnamentMediumColorMap; break;
          case "D3":
          case "D3 special":
            // FIRES DS:2B67: views 0/1 and 2..6 use the same D3 palette.
            // Outer D3 differs in scale (30/14), not in palette.
            palette = WallOrnamentFarColorMap; break;
          default:
            ReportStrictOrnamentMissing(family, r.ViewName, "verified DOS palette group", entry.Value);
            continue;
        }
        // The mirror composite is native F1 artwork, not a distance-scaled graphic.
        // Preserve its imported RGBA pixels at 1:1; shared blit still owns clipping.
        if (portraitCanvas != null && source.width == r.Width && source.height == r.Height)
          scaled = portraitCanvas;
        else
          scaled = GenerateDmScaledWallDecoration(source, r.Width, r.Height, palette,
              "DOS ornament " + r.Graphic + " view " + r.View);
        if (scaled == null)
        {
          ReportStrictOrnamentMissing(family, r.ViewName, "scaled DOS artwork", entry.Value);
          continue;
        }
        int wallDepth = entry.Key <= 6 ? 3 : entry.Key <= 11 ? 2 : 1;
        if (BlitStrictDosOrnamentRect(pixels, scaled, r, out Rect screenBounds,
            paintedWallDepths, wallDepth, wallSwitchHits,
            IsWallSwitchOrLever(family) ? new WallSwitchHit(entry.Value, wallDepth) : default,
            paintedLateralDoorDepths))
          renderedDosWallOrnaments.Add(new RenderedDosWallOrnament {
            placement = entry.Value, family = family, view = entry.Key,
            screenBounds = screenBounds, width = r.Width, height = r.Height, dx = dx, dy = dy
          });
      }
      catch (System.Exception ex)
      {
        ReportStrictOrnamentMissing(family, "view " + entry.Key, "valid DOS draw data: " + ex.Message, entry.Value);
      }
      finally
      {
        dosCurrentOrnamentGeometry = "";
        if (scaled != null && scaled != portraitCanvas) UnityEngine.Object.DestroyImmediate(scaled);
        if (portraitCanvas != null) UnityEngine.Object.DestroyImmediate(portraitCanvas);
      }
    }
  }

  private static void GetStrictDosOrnamentOffset(OrnamentCalibrationJsonStore data,
      string family, int view, out int dx, out int dy)
  {
    dx = 0; dy = 0;
    string exactKey = GetStrictDosOffsetKey(family, view, out string key);
    string sideKey = exactKey == key ? null : exactKey;
    if (data.offsets == null) return;
    OrnamentPlacementOffsetEntry shared = null, specific = null;
    foreach (OrnamentPlacementOffsetEntry offset in data.offsets)
    {
      if (offset == null) continue;
      if (string.Equals(offset.key, key, System.StringComparison.OrdinalIgnoreCase))
      {
        if (shared != null) throw new System.IO.InvalidDataException("Duplicate calibration key " + key);
        shared = offset;
      }
      else if (sideKey != null && string.Equals(offset.key, sideKey,
          System.StringComparison.OrdinalIgnoreCase))
      {
        if (specific != null) throw new System.IO.InvalidDataException("Duplicate calibration key " + sideKey);
        specific = offset;
      }
    }
    OrnamentPlacementOffsetEntry selected = specific ?? shared;
    if (selected != null) { dx = selected.dx; dy = selected.dy; }
  }

  private bool TryLoadStrictDosOrnamentSource(string family,
      DosWallOrnamentRegistration registration, DosOrnamentGeometryResolver.Result r,
      WallOrnamentPlacement placement, out Texture2D source)
  {
    string sourcePath = (r.Graphic - 259) % 2 == 1 ? registration.frontPath : registration.sidePath;
    source = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);
    if (source != null && source.isReadable && source.width == r.NativeWidth
        && source.height == r.NativeHeight) return true;
    ReportStrictOrnamentMissing(family, r.ViewName,
        "readable native graphic " + r.Graphic + " (" + r.NativeWidth + "x" + r.NativeHeight + ") at " + sourcePath, placement);
    return false;
  }

  private static bool BlitStrictDosOrnamentRect(Color32[] dest, Texture2D source,
      DosOrnamentGeometryResolver.Result r, out Rect screenBounds,
      byte[] wallDepths = null, int maxOccludingWallDepthCode = 0,
      WallSwitchHit[] switchHits = null, WallSwitchHit switchHit = default,
      byte[] lateralDoorDepths = null)
  {
    screenBounds = new Rect();
    int minX = PreviewWidth, minY = PreviewHeight, maxX = -1, maxY = -1;
    bool drewPixel = false;
    Color32[] artwork = source.GetPixels32();
    // Resource 696 coordinates are top-down within the 224x136 dungeon.
    // Unity's 320x200 framebuffer is bottom-up; dungeon screen top is 33.
    const int dungeonScreenTop = 33;
    for (int y = 0; y < r.ClippedHeight; y++)
    {
      int localY = r.ClippedY.Value + y;
      int sy = r.SourceY.Value + y;
      if (localY < 0 || localY >= DungeonViewportHeight || sy < 0 || sy >= source.height) continue;
      int dy = PreviewHeight - 1 - dungeonScreenTop - localY;
      for (int x = 0; x < r.ClippedWidth; x++)
      {
        int dx = r.ClippedX.Value + x;
        int sx = r.SourceX.Value + x;
        if (r.Mirrored) sx = source.width - 1 - sx;
        if (dx < 0 || dx >= DungeonViewportWidth || sx < 0 || sx >= source.width) continue;
        int destination = dy * PreviewWidth + dx;
        // Callers select the cutoff in the buffer's depth + 1 encoding.
        // Wall ornaments exclude their supporting wall from the cutoff.
        if ((wallDepths != null && IsWallPixelOccluding(wallDepths[destination], maxOccludingWallDepthCode))
            || (lateralDoorDepths != null
                && IsWallPixelOccluding(lateralDoorDepths[destination], maxOccludingWallDepthCode)))
          continue;
        Color32 pixel = artwork[(source.height - 1 - sy) * source.width + sx];
        // Record the same clipped destination rectangle the blitter visits,
        // in top-down screen coordinates. Transparent padding stays inside
        // the rectangle; completely transparent artwork is not clickable.
        int screenY = dungeonScreenTop + localY;
        minX = Mathf.Min(minX, dx); maxX = Mathf.Max(maxX, dx);
        minY = Mathf.Min(minY, screenY); maxY = Mathf.Max(maxY, screenY);
        if (pixel.a != 0)
        {
          dest[destination] = pixel;
          if (switchHits != null) switchHits[destination] = switchHit;
          drewPixel = true;
        }
      }
    }
    if (!drewPixel) return false;
    screenBounds = new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    return true;
  }

  // D24Y5: DOS synthesizes ornament-bearing walls one square beyond a
  // corridor/pit map edge. The placement database owns the selected ornament;
  // this helper only recognizes its wall surface for visibility checks.
  private bool PreviewTileIsOrnamentWall(int x, int y)
  {
    if (previewMiniMap == null) return false;
    if (previewMiniMap.IsInside(x, y)) return PreviewTileIsWall(x, y);
    int edgeX = x, edgeY = y;
    if (x == -1) edgeX = 0;
    else if (x == previewMiniMap.Width) edgeX = x - 1;
    else if (y == -1) edgeY = 0;
    else if (y == previewMiniMap.Height) edgeY = y - 1;
    else return false;
    if (!previewMiniMap.IsInside(edgeX, edgeY)) return false;
    int tileType = (previewMiniMap.GetTile(edgeX, edgeY).Raw >> 5) & 7;
    return tileType == 1 || tileType == 2;
  }


  // Absolute references are restricted to unrelated existing subsystems.
  private static bool IsNonOrnamentReferenceKey(string key)
  {
    return !string.IsNullOrEmpty(key)
        && (key.StartsWith("Inscription:", System.StringComparison.Ordinal)
            || key.StartsWith("FloorItemProjection:", System.StringComparison.Ordinal)
            || key.StartsWith("WallMirror_", System.StringComparison.Ordinal));
  }

  private static bool TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore data)
  {
    data = null;
    try
    {
      if (!File.Exists(OrnamentOffsetsJsonPath))
      {
        LogMissingArtworkCyan("ViewEdit: required ornament calibration JSON missing: "
            + OrnamentOffsetsJsonPath);
        return false;
      }
      data = JsonUtility.FromJson<OrnamentCalibrationJsonStore>(
          File.ReadAllText(OrnamentOffsetsJsonPath));
      if (data == null || data.version != 2 || data.offsets == null)
        throw new System.IO.InvalidDataException("Invalid ornament calibration JSON format/version");
      return true;
    }
    catch (System.Exception e)
    {
      LogMissingArtworkCyan("ViewEdit: cannot read " + OrnamentOffsetsJsonPath + ": " + e.Message);
      return false;
    }
  }






  // Other wall ornaments retain their existing artwork code unchanged.






















  /// <summary>
  /// Loads resolved wall and floor ornaments from the all-level placement database.
  /// </summary>
  private void ClearPreviewOrnamentPlacements()
  {
    previewWallOrnaments = new WallOrnamentPlacement[0];
    previewPuddleFloors.Clear();
    previewMossFloors.Clear();
    previewPressurePadFloors.Clear();
  }

  // Level 0 Front F1 Altar inscription defaults to Set checked.
  // Match the actual inscription record, not a player-view coordinate.
  private bool IsAltarInscriptionF1Key(string key)
  {
    if (previewDungeonLevel != 0 || string.IsNullOrEmpty(key)
        || previewWallInscriptions == null)
      return false;
    foreach (WallInscriptionEntry entry in previewWallInscriptions)
    {
      if (string.IsNullOrEmpty(entry.Text)) continue;
      string inscription = entry.Text.ToUpperInvariant()
          .Replace("\r", " ").Replace("\n", " ");
      if (inscription.Contains("ALTAR OF") && inscription.Contains("REBIRTH")
          && string.Equals(key, InscriptionProjectionKey(entry, 1),
              System.StringComparison.OrdinalIgnoreCase))
        return true;
    }
    return false;
  }





  private bool TryGetStandardWallOrnamentProjectionInCurrentPose(
      WallOrnamentPlacement ornament,
      int maxFrontDepth,
      int maxSideDepth,
      out int dungeonFeatureX,
      out int dungeonFeatureY,
      out string dungeonFeatureFace)
  {
    dungeonFeatureX = ornament != null ? ornament.x : 0;
    dungeonFeatureY = ornament != null ? ornament.y : 0;
    dungeonFeatureFace = null;
    if (ornament == null || previewMiniMap == null)
      return false;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    string viewedWallSide = FacingName(previewFacing);
    string visibleFrontFace = OppositeFacingName(previewFacing);

    // Near-corner end faces are visible at the extreme left/right viewport
    // boundary. They belong to the adjacent wall (depth 0, lateral +/-1),
    // not to an invented wall two tiles ahead. Share this classification
    // between ordinary ornaments and champion mirror features.
    for (int side = -1; side <= 1; side += 2)
    {
      int cornerX = previewX + rightX * side;
      int cornerY = previewY + rightY * side;
      if (maxSideDepth < 1 || !PreviewTileIsOrnamentWall(cornerX, cornerY)
          || !PreviewTileIsOpen(cornerX + forwardX, cornerY + forwardY))
        continue;
      if (ornament.wallTilePlacement
          && ornament.x == cornerX && ornament.y == cornerY
          && string.Equals(ornament.wall, viewedWallSide,
              System.StringComparison.OrdinalIgnoreCase))
      {
        dungeonFeatureX = cornerX + forwardX;
        dungeonFeatureY = cornerY + forwardY;
        dungeonFeatureFace = visibleFrontFace;
        return true;
      }
    }

    // Front F1..F3. This is the same map geometry used by the ornament
    // renderers: every nearer center cell must be open, then the ornament
    // must belong to the front wall boundary at the requested depth.
    for (int depth = 1; depth <= Mathf.Min(3, maxFrontDepth); depth++)
    {
      bool corridorOpen = true;
      for (int step = 1; step < depth; step++)
      {
        int cx = previewX + forwardX * step;
        int cy = previewY + forwardY * step;
        if (!PreviewTileIsOpen(cx, cy))
        {
          corridorOpen = false;
          break;
        }
      }
      if (!corridorOpen)
        continue;

      int wallX = previewX + forwardX * depth;
      int wallY = previewY + forwardY * depth;
      if (!previewMiniMap.IsInside(wallX, wallY)
          && !PreviewTileIsOrnamentWall(wallX, wallY))
        continue;

      // F1 renderers require an actual wall directly ahead. F2/F3 use the
      // authoritative ornament placement after the nearer sight line is open.
      if (depth == 1 && !PreviewTileIsOrnamentWall(wallX, wallY))
        continue;

      if (ornament.wallTilePlacement)
      {
        if (ornament.x == wallX
            && ornament.y == wallY
            && string.Equals(
                ornament.wall,
                visibleFrontFace,
                System.StringComparison.OrdinalIgnoreCase))
        {
          // Dungeon Features/ViewEdit describes the accessible corridor
          // square and the direction from that square toward the wall. The
          // renderer stores random ornaments on the solid wall tile itself.
          dungeonFeatureX = wallX - forwardX;
          dungeonFeatureY = wallY - forwardY;
          dungeonFeatureFace = viewedWallSide;
          return true;
        }
      }
      else
      {
        int storageX = previewX + forwardX * (depth - 1);
        int storageY = previewY + forwardY * (depth - 1);
        if (ornament.x == storageX
            && ornament.y == storageY
            && string.Equals(
                ornament.wall,
                viewedWallSide,
                System.StringComparison.OrdinalIgnoreCase))
        {
          dungeonFeatureX = storageX;
          dungeonFeatureY = storageY;
          dungeonFeatureFace = viewedWallSide;
          return true;
        }
      }
    }

    string leftPhysicalFace =
        FacingName(TurnPreviewFacingRight(previewFacing));
    string rightPhysicalFace =
        FacingName(TurnPreviewFacingLeft(previewFacing));
    string leftBoundaryDirection =
        FacingName(TurnPreviewFacingLeft(previewFacing));
    string rightBoundaryDirection =
        FacingName(TurnPreviewFacingRight(previewFacing));

    // Outer D3 side faces (DOS views 0/1) are accessible from the parallel
    // lateral lane. Final visibility is checked by the actual V17 wall blit.
    if (maxSideDepth >= 3 && TryGetStrictDosStandardView(ornament, out int outerView)
        && (outerView == 0 || outerView == 1))
    {
      int side = outerView == 0 ? -1 : 1;
      int outerX = previewX + 3 * forwardX + 2 * side * rightX;
      int outerY = previewY + 3 * forwardY + 2 * side * rightY;
      int innerX = outerX - side * rightX;
      int innerY = outerY - side * rightY;
      if (PreviewTileIsOrnamentWall(outerX, outerY) && PreviewTileIsOpen(innerX, innerY))
      {
        dungeonFeatureX = innerX;
        dungeonFeatureY = innerY;
        dungeonFeatureFace = side < 0 ? leftBoundaryDirection : rightBoundaryDirection;
        return true;
      }
    }

    // D3 lateral front faces look back across their own lane at D1/D2.
    // The D3 center wall can be solid while either lateral face is visible.
    if (maxFrontDepth >= 3 && ornament.wallTilePlacement
        && TryGetStrictDosStandardView(ornament, out int lateralD3View)
        && (lateralD3View == 4 || lateralD3View == 6)
        && PreviewTileIsOrnamentWall(ornament.x, ornament.y)
        && PreviewTileIsOpen(ornament.x - 2 * forwardX, ornament.y - 2 * forwardY)
        && PreviewTileIsOpen(ornament.x - forwardX, ornament.y - forwardY))
    {
      dungeonFeatureX = ornament.x - forwardX;
      dungeonFeatureY = ornament.y - forwardY;
      dungeonFeatureFace = viewedWallSide;
      return true;
    }

    // DOS views 9/11 are lateral D2 front faces. The center tile at D2
    // can also be solid: both walls face the player across the D1 row.
    if (maxFrontDepth >= 2 && ornament.wallTilePlacement
        && TryGetStrictDosStandardView(ornament, out int lateralFrontView)
        && (lateralFrontView == 9 || lateralFrontView == 11)
        && PreviewTileIsOrnamentWall(ornament.x, ornament.y)
        && PreviewTileIsOpen(previewX + forwardX, previewY + forwardY)
        && PreviewTileIsOpen(ornament.x - forwardX, ornament.y - forwardY))
    {
      dungeonFeatureX = ornament.x - forwardX;
      dungeonFeatureY = ornament.y - forwardY;
      dungeonFeatureFace = viewedWallSide;
      return true;
    }

    // Side S1..S3. This mirrors the renderer exactly: the center corridor
    // must stay open through the requested depth and only the immediate wall
    // to the left/right of that center lane can carry the visible ornament.
    for (int depth = 1; depth <= Mathf.Min(3, maxSideDepth); depth++)
    {
      bool corridorOpen = true;
      for (int step = 1; step <= depth; step++)
      {
        int cx = previewX + forwardX * step;
        int cy = previewY + forwardY * step;
        if (!PreviewTileIsOpen(cx, cy))
        {
          corridorOpen = false;
          break;
        }
      }
      if (!corridorOpen)
        continue;

      int centerX = previewX + forwardX * depth;
      int centerY = previewY + forwardY * depth;
      int leftWallX = centerX - rightX;
      int leftWallY = centerY - rightY;
      int rightWallX = centerX + rightX;
      int rightWallY = centerY + rightY;

      bool leftWallExists = PreviewTileIsOrnamentWall(leftWallX, leftWallY);
      bool rightWallExists = PreviewTileIsOrnamentWall(rightWallX, rightWallY);

      if (ornament.wallTilePlacement)
      {
        if (leftWallExists
            && ornament.x == leftWallX
            && ornament.y == leftWallY
            && IsVisibleSideWallFace(ornament.wall,
                leftPhysicalFace, leftWallX, leftWallY))
        {
          dungeonFeatureX = centerX;
          dungeonFeatureY = centerY;
          dungeonFeatureFace = leftBoundaryDirection;
          return true;
        }

        if (rightWallExists
            && ornament.x == rightWallX
            && ornament.y == rightWallY
            && IsVisibleSideWallFace(ornament.wall,
                rightPhysicalFace, rightWallX, rightWallY))
        {
          dungeonFeatureX = centerX;
          dungeonFeatureY = centerY;
          dungeonFeatureFace = rightBoundaryDirection;
          return true;
        }
      }
      else
      {
        if (ornament.x == centerX && ornament.y == centerY)
        {
          if (leftWallExists
              && string.Equals(
                  ornament.wall,
                  leftBoundaryDirection,
                  System.StringComparison.OrdinalIgnoreCase))
          {
            dungeonFeatureX = centerX;
            dungeonFeatureY = centerY;
            dungeonFeatureFace = leftBoundaryDirection;
            return true;
          }

          if (rightWallExists
              && string.Equals(
                  ornament.wall,
                  rightBoundaryDirection,
                  System.StringComparison.OrdinalIgnoreCase))
          {
            dungeonFeatureX = centerX;
            dungeonFeatureY = centerY;
            dungeonFeatureFace = rightBoundaryDirection;
            return true;
          }
        }
      }
    }

    return false;
  }

  // Keep the front-only check for features that are specific to front views.
  private bool TryGetInscriptionFrontProjection(WallInscriptionEntry inscription, out int depth)
  {
    return TryGetInscriptionProjection(inscription, out depth, out int sideView) && sideView < 0;
  }

  // Text containing unverified DAT control codes remains data-only; it is not
  // silently changed into an arbitrary replacement glyph.
  private bool TryGetInscriptionProjection(
      WallInscriptionEntry inscription, out int depth, out int sideView)
  {
    depth = 0;
    sideView = -1;
    if (inscription == null || inscription.Visible == 0
        || string.IsNullOrEmpty(inscription.Text)
        || inscription.Text.IndexOf('<') >= 0)
      return false;

    int wallX = inscription.SourceMapLocation != null
        ? inscription.SourceMapLocation.x : inscription.x;
    int wallY = inscription.SourceMapLocation != null
        ? inscription.SourceMapLocation.y : inscription.y;
    string face = inscription.SourceMapLocation != null
        ? inscription.SourceMapLocation.dir : inscription.dir;
    // Extracted location may designate the floor tile from which a wall is
    // read. Preserve wall tiles as-is; for floor tiles use the adjacent
    // wall in the recorded viewing direction. Never synthesize a wall.
    if (inscription.SourceMapLocation == null && !PreviewTileIsWall(wallX, wallY))
    {
      int ox = face == "E" ? 1 : face == "W" ? -1 : 0;
      int oy = face == "S" ? 1 : face == "N" ? -1 : 0;
      int adjacentX = wallX + ox, adjacentY = wallY + oy;
      if (!PreviewTileIsWall(adjacentX, adjacentY)) return false;
      wallX = adjacentX;
      wallY = adjacentY;
      face = face == "N" ? "S" : face == "S" ? "N"
          : face == "E" ? "W" : face == "W" ? "E" : face;
    }
    string physicalFace = face == "N" ? "North"
        : face == "S" ? "South" : face == "E" ? "East"
        : face == "W" ? "West" : face;
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    DungeonMap.GetRightOffset(previewFacing, out int rx, out int ry);
    int dx = wallX - previewX, dy = wallY - previewY;
    depth = dx * fx + dy * fy;
    if (depth < 1 || depth > 3)
      return false;
    int lane = dx * rx + dy * ry;
    if (lane == 0)
    {
      if (!string.Equals(physicalFace, OppositeFacingName(previewFacing),
          System.StringComparison.OrdinalIgnoreCase)) return false;
    }
    else
    {
      if (depth == 2 && Mathf.Abs(lane) == 1
          && string.Equals(physicalFace, OppositeFacingName(previewFacing),
              System.StringComparison.OrdinalIgnoreCase))
      {
        sideView = lane < 0 ? 9 : 11;
        // A solid F1 center can still leave this lateral lane open.
        // Check the approach to this face and the actual supporting wall draw.
        return PreviewTileIsOpen(wallX - fx, wallY - fy)
            && IsV17DrawnWallFeatureFace(wallX, wallY, physicalFace, true);
      }
      int lineCount = inscription.Text.Split('\n').Length;
      if (depth > 2 || Mathf.Abs(lane) != 1
          || (lineCount != 2 && lineCount != 3))
        return false;
      string inward = FacingName(lane < 0 ? TurnPreviewFacingRight(previewFacing)
          : TurnPreviewFacingLeft(previewFacing));
      if (!string.Equals(physicalFace, inward, System.StringComparison.OrdinalIgnoreCase))
        return false;
      sideView = depth == 1 ? (lane < 0 ? 12 : 13) : (lane < 0 ? 7 : 8);
    }
    return IsSharedWallFeatureVisible(wallX, wallY, physicalFace, true);
  }

  private static string InscriptionRenderKey(WallInscriptionEntry entry, int depth, int sideView)
  {
    if (sideView == 9 || sideView == 11)
      return InscriptionProjectionKey(entry, depth) + (sideView == 9 ? ":Left" : ":Right");
    return sideView < 0 ? InscriptionProjectionKey(entry, depth)
        : "Inscription:" + entry.TextDataWordOffset + ":S" + depth
          + (sideView == 12 || sideView == 7 ? "L" : "R");
  }

  private static string InscriptionProjectionKey(WallInscriptionEntry entry, int depth)
  {
    // F1 inscription calibrations are shared by number of text lines.
    // INS1 and INS2 have verified references; other lengths remain individual.
    if (depth == 1 && !string.IsNullOrEmpty(entry.Text))
    {
      int lineCount = entry.Text.Split('\n').Length;
      if (lineCount == 1) return "Inscription:INS1:F1";
      if (lineCount == 2) return "Inscription:INS2:F1";
    }
    return "Inscription:" + entry.TextDataWordOffset + ":F" + depth;
  }

  private bool GetInscriptionDefaultPosition(
      WallInscriptionEntry entry, int depth, out int x, out int y, out int scale,
      int sideView = -1)
  {
    // First-placement defaults are intentionally adjustable, not calibrated
    // pixel-exact originals. Nearest-neighbour character raster only.
    scale = depth == 1 ? 1 : depth;
    string[] lines = entry.Text.Split('\n');
    int maxLength = 0;
    for (int i = 0; i < lines.Length; i++)
      maxLength = System.Math.Max(maxLength, lines[i].Length);
    int width = (maxLength * 8 + scale - 1) / scale;
    x = (DungeonViewportWidth - width) / 2;
    y = depth == 1 ? 92 : depth == 2 ? 106 : 112;
    // INS1: verified reference THE VAULT, Level 02 (11,14) S, F1.
    // Saved class calibration, when present, still takes precedence.
    // x stays centred on the longest line, as DOS does.
    if (depth == 1 && lines.Length == 1)
    {
      y = 111;
    }
    // INS2: verified reference HALL OF CHAMPIONS, Level 00 (8,4) S, F1.
    if (depth == 1 && lines.Length == 2)
    {
      y = 118;
    }
    if ((sideView >= 0 || depth >= 2)
        && TryGetStrictDosGeometry(out var resolver))
    {
      var layout = resolver.Resolve(0, sideView >= 0 ? sideView : (depth == 2 ? 10 : 5));
      x = layout.X;
      y = PreviewHeight - 1 - 33 - layout.Y;
      return true;
    }
    return false;
  }

  private void BlitDosInscription(Color32[] pixels, int view, int lineCount, int dx, int dy)
  {
    if (!TryGetStrictDosGeometry(out var resolver)) return;
    var layout = resolver.Resolve(0, view, dx, dy);
    bool lateralFront = view == 9 || view == 11;
    bool front = lateralFront || view == 10 || view == 5;
    string path = front ? DosInscriptionFrontPath : DosInscriptionSidePath;
    Texture2D source = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (source == null || !source.isReadable || source.width != layout.NativeWidth
        || source.height != layout.NativeHeight)
    {
      LogMissingArtworkCyan("WALL INSCRIPTION: missing or invalid DOS graphic " + layout.Graphic + ": " + path);
      return;
    }
    if (!layout.SourceY.HasValue) return;
    int visibleHeight = layout.Height;
    if (front)
    {
      int[] bottomRows = view == 5 ? DosFrontInscriptionF3BottomRows : DosFrontInscriptionF2BottomRows;
      if (lineCount <= bottomRows.Length)
        visibleHeight = bottomRows[lineCount - 1] + 1 - (layout.Y - dy);
    }
    else
    {
      // The DOS side slice uses the same crop for two- and three-line inscriptions.
      visibleHeight = layout.ScaleY == 32 ? 21 : DosInscriptionS2Height;
    }
    layout.ClippedHeight = Mathf.Min(layout.ClippedHeight, visibleHeight - layout.SourceY.Value);
    if (layout.ClippedHeight <= 0) return;
    if (lateralFront)
    {
      if (!layout.ClippedX.HasValue || !layout.SourceX.HasValue) return;
      const int edgeWidth = 32;
      int edgeLeft = view == 9 ? 0 : DungeonViewportWidth - edgeWidth;
      int left = Mathf.Max(edgeLeft, layout.ClippedX.Value);
      int right = Mathf.Min(edgeLeft + edgeWidth, layout.ClippedX.Value + layout.ClippedWidth);
      if (right <= left) return;
      layout.SourceX += left - layout.ClippedX.Value;
      layout.ClippedX = left;
      layout.ClippedWidth = right - left;
    }
    Texture2D scaled = GenerateDmScaledWallDecoration(source, layout.Width, layout.Height,
        layout.ScaleY == 32 ? DosNativeOrnamentColorMap
            : view == 5 ? WallOrnamentFarColorMap : WallOrnamentMediumColorMap,
        "DOS inscription view " + view);
    if (scaled == null) return;
    try { BlitStrictDosOrnamentRect(pixels, scaled, layout, out _, paintedWallDepths, lateralFront ? 2 : 0); }
    finally { UnityEngine.Object.DestroyImmediate(scaled); }
  }

  private bool HasVisibleEnabledWallInscriptionAtPreviewPose()
  {
    if (previewWallInscriptions == null || previewWallInscriptions.Length == 0)
      ReloadWallInscriptionsFromLevelJson();
    if (previewWallInscriptions == null) return false;

    foreach (WallInscriptionEntry entry in previewWallInscriptions)
    {
      if (!TryGetInscriptionProjection(entry, out int depth, out int sideView))
        continue;
      if (IsPreviewFeatureEnabled(InscriptionRenderKey(entry, depth, sideView)))
        return true;
    }
    return false;
  }

  private void PatchAltarInscriptionMortarJoint(Color32[] pixels)
  {
    if (previewDungeonLevel != 0 || previewX != 4 || previewY != 17
        || previewFacing != DungeonFacing.East || !WasV17WallBlittedOnScreen("FrontF1"))
      return;

    const int left = 110;
    const int screenTop = 33 + 65;
    Color32[] palette = DungeonViewportLightPalettes[0];
    for (int y = 0; y < AltarInscriptionMortarRows.Length; y++)
    {
      int row = (PreviewHeight - 1 - screenTop - y) * PreviewWidth + left;
      string correction = AltarInscriptionMortarRows[y];
      for (int x = 0; x < correction.Length; x++)
      {
        char index = correction[x];
        if (index != '.')
          pixels[row + x] = palette[index <= '9' ? index - '0' : index - 'A' + 10];
      }
    }
  }

  private void BlitWallInscriptionsIntoPreview(Color32[] pixels)
  {
    // A ViewEdit window may be restored without calling TryLoadPreviewLevel.
    // In that case resolve the authoritative file before rendering, rather
    // than silently leaving the inscription list empty.
    if (previewWallInscriptions == null || previewWallInscriptions.Length == 0)
      ReloadWallInscriptionsFromLevelJson();
    if (previewWallInscriptions == null || previewWallInscriptions.Length == 0)
      return;
    Texture2D alphabet = null;
    Color32[] glyphs = null;
    foreach (WallInscriptionEntry entry in previewWallInscriptions)
    {
      if (!TryGetInscriptionProjection(entry, out int depth, out int sideView))
        continue;
      string key = InscriptionRenderKey(entry, depth, sideView);
      if (!IsPreviewFeatureEnabled(key)) continue;
      bool useDosArtwork = GetInscriptionDefaultPosition(entry, depth,
          out int x, out int y, out int scale, sideView);
      int baseX = x, baseY = y;
      bool mirror = false;
      ApplyAcceptedOrnamentReference(key, ref x, ref y, ref mirror);
      ApplyPreviewFeatureRenderOverrides(key, ref x, ref y, ref mirror);
      if (useDosArtwork)
      {
        BlitDosInscription(pixels, sideView >= 0 ? sideView : (depth == 2 ? 10 : 5),
            entry.Text.Split('\n').Length, x - baseX, baseY - y);
        continue;
      }
      if (sideView >= 0) continue;
      if (alphabet == null)
      {
        alphabet = AssetDatabase.LoadAssetAtPath<Texture2D>(InscriptionFontPath);
        if (alphabet == null || alphabet.width != 288 || alphabet.height != 8
            || !alphabet.isReadable)
        {
          LogMissingArtworkCyan("WALL INSCRIPTION: missing/unreadable 288x8 font: "
              + InscriptionFontPath + ". Enable Read/Write; Point filtering; no compression.");
          return;
        }
        glyphs = alphabet.GetPixels32();
      }
      string[] lines = entry.Text.ToUpperInvariant().Split('\n');
      int glyphWidth = (8 + scale - 1) / scale;
      int longestLine = 0;
      foreach (string inscriptionLine in lines)
        longestLine = System.Math.Max(longestLine, inscriptionLine.Length);
      // Rows and columns of the whole block, with a small margin.
      int textBottom = y - (lines.Length - 1) * (glyphWidth + 3)
          - (lines.Length == 3 ? 3 : 0);
      PaintOutInscriptionJoints(entry, pixels, x - 2, x + longestLine * glyphWidth + 1,
          textBottom - 1, y + glyphWidth);
      for (int row = 0; row < lines.Length; row++)
      {
        string line = lines[row];
        // X positions the full inscription block; center each line within it.
        int lineX = x + ((longestLine - line.Length) * glyphWidth) / 2;
        for (int n = 0; n < line.Length; n++)
        {
          char letter = line[n];
          if (letter == ' ') continue;
          // Original inscription alphabet has letters plus punctuation.
          // Slot 27 is '.'; unsupported characters are reported, not guessed.
          if ((letter < 'A' || letter > 'Z') && letter != '.')
          {
            Debug.LogError("WALL INSCRIPTION: unsupported glyph '" + letter
                + "' at offset " + entry.TextDataWordOffset);
            continue;
          }
          int letterIndex = letter == '.' ? 27 : letter - 'A';
          int w = (8 + scale - 1) / scale;
          for (int yy = 0; yy < w; yy++)
            for (int xx = 0; xx < w; xx++)
            {
              int tx = lineX + n * w + xx;
              // Keep adjacent inscription lines visually separated.
              // Screen Y is bottom-origin in this preview pixel buffer.
              const int inscriptionLineGap = 3;
              // Exactly three lines: 3 px after line 1, 6 px after line 2.
              int extraThirdLineGap = lines.Length == 3 && row == 2 ? 3 : 0;
              int ty = y - row * (w + inscriptionLineGap) - extraThirdLineGap + yy;
              if (tx < 0 || tx >= DungeonViewportWidth || ty < 0
                  || ty >= PreviewHeight) continue;
              Color32 c = glyphs[(yy * scale) * alphabet.width
                  + letterIndex * 8 + xx * scale];
              if (c.a > 0)
                pixels[ty * PreviewWidth + tx] = c;
            }
        }
      }
    }
  }

  private void DrawWallInscriptionRows()
  {
    if (previewWallInscriptions == null) return;
    foreach (WallInscriptionEntry entry in previewWallInscriptions)
    {
      if (!TryGetInscriptionProjection(entry, out int depth, out int sideView)) continue;
      string key = InscriptionRenderKey(entry, depth, sideView);
      GetInscriptionDefaultPosition(entry, depth,
          out int baseX, out int baseY, out int ignoredScale, sideView);
      bool baseMirror = false;
      ApplyAcceptedOrnamentReference(key, ref baseX, ref baseY, ref baseMirror);
      int x = baseX, y = baseY;
      bool mirror = baseMirror;
      ApplyPreviewFeatureRenderOverrides(key, ref x, ref y, ref mirror);
      // Status row for the current Front inscription. This is display-only;
      // the existing Set checkbox below remains the enable/disable control.
      bool inscriptionActive = IsPreviewFeatureEnabled(key);
      EditorGUILayout.BeginHorizontal();
      GUIStyle inscriptionStatusStyle = new GUIStyle(EditorStyles.boldLabel);
      inscriptionStatusStyle.normal.textColor = inscriptionActive
          ? Color.green : Color.gray;
      GUILayout.Label(inscriptionActive ? "\u2713 Inscription Active"
                                    : "Inscription Inactive",
          inscriptionStatusStyle);
      EditorGUILayout.EndHorizontal();

      EditorGUILayout.BeginHorizontal();
      GUIStyle green = new GUIStyle(EditorStyles.boldLabel);
      green.normal.textColor = Color.green;
      string title = entry.Text.Replace('\n', ' ');
      if (title.Length > 27) title = title.Substring(0, 27) + "...";
      string caption = title + " " + entry.x + "," + entry.y + " "
          + entry.dir + (sideView < 0 || sideView == 9 || sideView == 11 ? " F" : " S") + depth
          + (sideView == 9 ? " L" : sideView == 11 ? " R" : "");
      // Fit the label to its actual text instead of reserving a fixed 375 px.
      float captionWidth = green.CalcSize(new GUIContent(caption)).x + 3f;
      GUILayout.Label(caption, green, GUILayout.Width(captionWidth));
      bool enabled = IsPreviewFeatureEnabled(key);
      bool newEnabled = EditorGUILayout.ToggleLeft("Set", enabled, GUILayout.Width(39f));
      GUILayout.Label("X", GUILayout.Width(11f));
      bool xMinus = GUILayout.Button("-", GUILayout.Width(19f));
      // Red while it differs from the applied value.
      int newX = EditorGUILayout.IntField(x, InscriptionFieldStyle(x != baseX),
          GUILayout.Width(ViewEditCoordinateInputWidth));
      bool xPlus = GUILayout.Button("+", GUILayout.Width(19f));
      GUILayout.Label("Y", GUILayout.Width(11f));
      bool yMinus = GUILayout.Button("-", GUILayout.Width(19f));
      int newY = EditorGUILayout.IntField(y, InscriptionFieldStyle(y != baseY),
          GUILayout.Width(ViewEditCoordinateInputWidth));
      bool yPlus = GUILayout.Button("+", GUILayout.Width(19f));
      if (xMinus) newX--;
      if (xPlus) newX++;
      if (yMinus) newY--;
      if (yPlus) newY++;
      bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
      NoteContentRight();
      EditorGUILayout.EndHorizontal();
      bool changed = false;
      if (depth == 1 && sideView < 0)
      {
        changed = DrawInscriptionJointRow(entry);
        // Before the X/Y save, which can recompile and drop the draft.
        if (apply) SaveInscriptionJoints(entry);
      }
      if (enabled != newEnabled)
      {
        SetPreviewFeatureEnabled(key, newEnabled);
        changed = true;
      }
      if (newX != x || newY != y)
      {
        previewFeaturePositionOverrides[key] = new Vector2Int(newX, newY);
        changed = true;
      }
      if (apply && SaveAcceptedOrnamentReference(key, newX, newY, false))
      {
        previewFeaturePositionOverrides.Remove(key);
        previewFeatureMirrorOverrides.Remove(key);
        changed = true;
      }
      if (changed)
      {
        RefreshEditModePreview();
        RepaintGameViews();
        Repaint();
      }
    }
  }

  // Rows are sourced from the actual frame's projection list, including unchecked ornaments.
  private void DrawStrictDosWallOrnamentRows()
  {
    if (championSheetVisible || editModePreviewTexture == null
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing) return;
    var rows = renderedDosWallOrnaments.ToArray();
    var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
    bool refresh = false;
    string changedKey = null;
    Vector2Int previousDraft = default(Vector2Int);
    bool hadPreviousDraft = false;
    foreach (var row in rows)
    {
      string key = GetStrictDosOffsetKey(row.family, row.view, out _);
      string featureKey = GetStrictDosWallFeatureKey(row.placement, row.family);
      if (!seen.Add(key + "|" + featureKey)) continue;
      string projection = key.Substring(("OrnamentProjection:" + row.family + ":").Length);
      Vector2Int current = new Vector2Int(row.dx, row.dy);
      bool dirty = dosOrnamentOffsetDrafts.TryGetValue(key, out Vector2Int draft);
      if (dirty) current = draft;
      EditorGUILayout.BeginHorizontal();
      var style = new GUIStyle(EditorStyles.boldLabel);
      style.normal.textColor = Color.yellow;
      string displayName = row.family == "ChampionMirror" && !string.IsNullOrEmpty(row.placement.champion)
          ? row.placement.champion : row.family;
      string caption = displayName + " " + ShortProjectionLabel(projection) + " " + row.placement.x + "," + row.placement.y
          + " " + ShortDirectionLabel(row.placement.wall);
      GUILayout.Label(caption, style, GUILayout.Width(GetViewEditItemCaptionWidth(style, caption)));
      bool enabled = IsPreviewFeatureEnabled(featureKey);
      bool nextEnabled = DrawCompactMouseOnlyToggle("Set", enabled, false);
      int dx = current.x, dy = current.y;
      DrawIntStepperInline("X", ref dx, 1, dirty, true, 19f, 34f);
      DrawIntStepperInline("Y", ref dy, 1, dirty, true, 19f, 34f);
      if (row.family != "ChampionMirror")
        GUILayout.Label(row.width + "x" + row.height, GUILayout.Width(48f));
      if (row.placement.alternateSwitchState != null
          && row.placement.alternateSwitchState.type != "SquareAlcove" && row.view >= 12)
      {
        using (new EditorGUI.DisabledScope(!enabled || row.placement.switchSpent))
        {
          string state = row.family == "LeverUp" ? "Up" : "Down";
          string nextState = state == "Up" ? "Down" : "Up";
          if (GUILayout.Button(new GUIContent("Lever: " + state, "Move the lever " + nextState + "."),
              GUILayout.Width(86f)) && TryToggleLever(row.placement))
          {
            PlayPressureSwitchSound();
            refresh = true;
          }
        }
        if (GUILayout.Button(new GUIContent("Reset Switch", "Reset all levers and their linked doors and pits on this level."),
            GUILayout.Width(92f)))
        {
          ResetPreviewLevers();
          refresh = true;
        }
      }
      bool apply = GUILayout.Button("Apply", GUILayout.Width(58f));
      NoteContentRight();
      EditorGUILayout.EndHorizontal();
      // Offsets are in top-down screen coordinates: +X right, +Y down.
      var next = new Vector2Int(Mathf.Clamp(dx, -PreviewWidth, PreviewWidth),
          Mathf.Clamp(dy, -PreviewHeight, PreviewHeight));
      if (enabled != nextEnabled)
      {
        SetPreviewFeatureEnabled(featureKey, nextEnabled);
        previewEnabledChangedThisFrame = true;
        refresh = true;
      }
      if (next != current)
      {
        changedKey = key;
        hadPreviousDraft = dirty;
        previousDraft = current;
        dosOrnamentOffsetDrafts[key] = next;
        refresh = true;
      }
      else if (apply && SaveStrictDosOffset(key, next))
      {
        dosOrnamentOffsetDrafts.Remove(key);
        refresh = true;
      }
    }
    if (!refresh) return;
    previewPositionChangedThisFrame = true;
    RefreshEditModePreview();
    // Do not let an unsaved edit completely remove its own calibration row.
    if (changedKey != null && !renderedDosWallOrnaments.Exists(row =>
        string.Equals(GetStrictDosOffsetKey(row.family, row.view, out _), changedKey,
            System.StringComparison.OrdinalIgnoreCase)))
    {
      if (hadPreviousDraft) dosOrnamentOffsetDrafts[changedKey] = previousDraft;
      else dosOrnamentOffsetDrafts.Remove(changedKey);
      LogMissingArtworkCyan("ViewEdit: offset rejected because the ornament would no longer draw: " + changedKey);
      RefreshEditModePreview();
    }
    RepaintGameViews();
    Repaint();
  }

  private void ReportStrictOrnamentMissing(string family, string projection,
      string requirement, int? ornamentX = null, int? ornamentY = null, string wall = null)
  {
    string message = family + " " + projection
        + ": missing " + requirement + "; not drawn (no fallback)";
    string location = ornamentX.HasValue && ornamentY.HasValue
        ? ornamentX.Value + "," + ornamentY.Value
            + (string.IsNullOrEmpty(wall) ? "" : " " + wall.Substring(0, 1).ToUpperInvariant())
        : "Registry";
    string key = (ornamentX.HasValue ? previewDungeonLevel + ":" : "") + location + " | " + message;
    string previewLocation = "Level " + previewDungeonLevel + " "
        + previewX + "/" + previewY + " " + previewFacing;
    string consoleMessage = previewLocation + " | " + message;
    string currentFailure = consoleMessage + dosCurrentOrnamentGeometry;
    if (!dosCurrentOrnamentFailures.Contains(currentFailure))
      dosCurrentOrnamentFailures.Add(currentFailure);
    if (StrictOrnamentMissingDiagnostics.Add(key))
      LogMissingArtworkCyan(consoleMessage);
  }

  private void ReportStrictOrnamentMissing(string family, string projection,
      string requirement, WallOrnamentPlacement placement)
  {
    string displayName = string.Equals(family, "ChampionMirror", System.StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrEmpty(placement.champion) ? placement.champion : family;
    ReportStrictOrnamentMissing(displayName, projection, requirement,
        placement.x, placement.y, placement.wall);
  }

  private bool IsFloorOrnamentProjectionVisibleInCurrentPose(
      HashSet<int> floorOrnamentTiles,
      int mapX,
      int mapY,
      int depth,
      int lane, bool allowThirdSide = false)
  {
    if (floorOrnamentTiles == null
        || previewMiniMap == null
        || !previewMiniMap.IsInside(mapX, mapY)
        || !floorOrnamentTiles.Contains(PackPreviewTile(mapX, mapY)))
      return false;

    // Center floor ornaments can be seen at F1/F2/F3 only while every nearer
    // center tile remains open.
    if (lane == 0)
    {
      if (depth < 1 || depth > 3)
        return false;

      DungeonMap.GetForwardOffset(
          previewFacing,
          out int centerForwardX,
          out int centerForwardY);

      for (int nearerDepth = 1; nearerDepth < depth; nearerDepth++)
      {
        int nearerX = previewX + centerForwardX * nearerDepth;
        int nearerY = previewY + centerForwardY * nearerDepth;
        if (!PreviewTileIsOpen(nearerX, nearerY))
          return false;
      }

      return true;
    }

    if (Mathf.Abs(lane) != 1 || depth < 1 || depth > (allowThirdSide ? 3 : 2))
      return false;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    int side = lane < 0 ? -1 : 1;
    int f0SideX = previewX + rightX * side;
    int f0SideY = previewY + rightY * side;
    bool f0SideOpen =
        previewMiniMap.IsInside(f0SideX, f0SideY)
        && previewMiniMap.GetTile(f0SideX, f0SideY).Type != DungeonTileType.Wall;
    if (!f0SideOpen)
      return false;

    if (depth == 1)
      return true;

    int f1SideX = previewX + forwardX + rightX * side;
    int f1SideY = previewY + forwardY + rightY * side;
    bool f1SideOpen = previewMiniMap.IsInside(f1SideX, f1SideY)
        && previewMiniMap.GetTile(f1SideX, f1SideY).Type != DungeonTileType.Wall;
    if (!f1SideOpen || depth == 2) return f1SideOpen;
    int f2SideX = previewX + forwardX * 2 + rightX * side;
    int f2SideY = previewY + forwardY * 2 + rightY * side;
    return previewMiniMap.IsInside(f2SideX, f2SideY)
        && previewMiniMap.GetTile(f2SideX, f2SideY).Type != DungeonTileType.Wall;
  }

  // A full map fixture owns one original torch. Its state changes without
  // modifying map data or allocating a replacement item. An authored empty
  // fixture stays empty; only the existing same-fixture return is supported.
  private string GetCurrentDosWallOrnamentFamily(WallOrnamentPlacement ornament)
  {
    string family = ornament.switchStateActive && ornament.alternateSwitchState != null
        ? ornament.alternateSwitchState.type : ornament.type ?? "Unknown";
    if (string.Equals(family, "FullTorchHolder", System.StringComparison.OrdinalIgnoreCase)
        && previewRemovedTorchHolderKeys.Contains(MakeTorchHolderInstanceKey(ornament)))
      return "EmptyTorchHolder";
    return family;
  }

  private static string GetAlternateLeverFamily(string family)
  {
    switch (family)
    {
      case "LeverUp": return "LeverDown";
      case "LeverDown": return "LeverUp";
      default: return null;
    }
  }

  private void ResolveLeverStates(List<WallOrnamentPlacement> ornaments)
  {
    if (previewMiniMap == null) return;
    // The last authored actuator on a face supplies the initial graphic.
    for (int i = ornaments.Count - 1; i >= 0; i--)
    {
      var initial = ornaments[i];
      string alternateFamily = GetAlternateLeverFamily(initial.type);
      if (alternateFamily == null || !System.Enum.TryParse(initial.wall, out DungeonFacing face)
          || !previewMiniMap.TryGetWallSwitchPressRule(initial.x, initial.y, face,
              initial.ornamentOrdinal, out bool initialOneShot))
        continue;

      int alternateIndex = ornaments.FindLastIndex(i, i + 1, candidate =>
          candidate.type == alternateFamily && candidate.x == initial.x && candidate.y == initial.y
          && candidate.wall == initial.wall && previewMiniMap.TryGetWallSwitchPressRule(
              candidate.x, candidate.y, face, candidate.ornamentOrdinal, out _));
      if (alternateIndex < 0) continue;
      var alternate = ornaments[alternateIndex];
      previewMiniMap.TryGetWallSwitchPressRule(alternate.x, alternate.y, face, alternate.ornamentOrdinal,
          out bool alternateOneShot);
      initial.switchOneShot = initialOneShot;
      alternate.switchOneShot = alternateOneShot;
      initial.alternateSwitchState = alternate;
      initial.switchInitialState = false; // the last authored lever art, up at 4,10
      initial.switchStateActive = initial.switchInitialState;
      ornaments.RemoveAt(alternateIndex);
      i--;
    }
  }

  private static bool IsWallSwitchOrLever(string family)
  {
    return family.IndexOf("Switch", System.StringComparison.OrdinalIgnoreCase) >= 0
        || family == "LeverUp" || family == "LeverDown";
  }

  private void ResolveSquareAlcoveSwitches(List<WallOrnamentPlacement> ornaments)
  {
    if (previewMiniMap == null) return;
    for (int i = ornaments.Count - 1; i > 0; i--)
    {
      WallOrnamentPlacement button = ornaments[i];
      if (button.type != "BigSwitchOut"
          || !System.Enum.TryParse(button.wall, out DungeonFacing face)
          || !previewMiniMap.TryGetWallSwitchPressRule(button.x, button.y, face,
              button.ornamentOrdinal, out bool onceOnly) || !onceOnly)
        continue;

      // The visible one-shot button follows the dormant alcove on the same face.
      int alcoveIndex = ornaments.FindLastIndex(i - 1, i, candidate => candidate.type == "SquareAlcove"
          && candidate.x == button.x && candidate.y == button.y && candidate.wall == button.wall);
      if (alcoveIndex < 0) continue;
      button.alternateSwitchState = ornaments[alcoveIndex];
      button.switchOneShot = true;
      ornaments.RemoveAt(alcoveIndex);
      i--;
    }
  }

  private bool TryPlayWallSwitchClick(Vector2 logical)
  {
    if (championSheetVisible || editModePreviewTexture == null
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing
        || logical.x < 0 || logical.x >= DungeonViewportWidth
        || logical.y < 33 || logical.y >= 33 + DungeonViewportHeight)
      return false;
    int index = (PreviewHeight - 1 - Mathf.FloorToInt(logical.y)) * PreviewWidth + Mathf.FloorToInt(logical.x);
    WallSwitchHit hit = wallSwitchHits[index];
    if (hit.ornament == null || IsWallPixelOccluding(paintedWallDepths[index], hit.depth)) return false;
    PlayPressureSwitchSound();

    if (hit.depth == 1 && TryToggleLever(hit.ornament))
      PresentEditModePreviewToGameView();
    return true;
  }

  private bool TryToggleLever(WallOrnamentPlacement control)
  {
    if (control.alternateSwitchState == null || control.switchSpent || !TryApplyLeverTarget(control))
      return false;

    var current = control.switchStateActive ? control.alternateSwitchState : control;
    control.switchSpent = current.switchOneShot;
    control.switchStateActive = !control.switchStateActive;
    return true;
  }

  private void ResetPreviewLevers()
  {
    foreach (WallOrnamentPlacement control in previewWallOrnaments)
    {
      if (control.alternateSwitchState == null)
        continue;

      control.switchStateActive = control.switchInitialState;
      control.switchSpent = false;
      if (previewMiniMap != null && System.Enum.TryParse(control.wall, out DungeonFacing face))
        previewMiniMap.ResetWallSwitchTargets(control.x, control.y, face);
    }
  }

  private bool TryApplyLeverTarget(WallOrnamentPlacement control)
  {
    if (control.alternateSwitchState?.type == "SquareAlcove") return true;
    if (IsLevelOnePortcullisLever(control))
    {
      if (previewMiniMap == null || !previewMiniMap.TryToggleDoorFromWallSwitch(
          new Vector2Int(control.x, control.y), DungeonFacing.South))
        return false;
      lastDoorOpeningPreviewTime = GameTime;
    }
    else if (previewMiniMap != null
        && System.Enum.TryParse(control.wall, out DungeonFacing face))
    {
      previewMiniMap.TryTogglePitFromWallSwitch(new Vector2Int(control.x, control.y), face);
    }

    return true;
  }

  private bool TryGetRenderedDosFrontOrnamentHit(string family, float x, float y,
      out WallOrnamentPlacement ornament)
  {
    ornament = null;
    if (championSheetVisible || editModePreviewTexture == null
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing) return false;
    var point = new Vector2(x, y);
    for (int i = renderedDosWallOrnaments.Count - 1; i >= 0; --i)
    {
      RenderedDosWallOrnament hit = renderedDosWallOrnaments[i];
      if (!IsPreviewFeatureEnabled(GetStrictDosWallFeatureKey(hit.placement, hit.family))) continue;
      if (!hit.screenBounds.Contains(point)) continue;
      if (hit.view != 14 || !string.Equals(hit.family, family,
          System.StringComparison.OrdinalIgnoreCase)) return false;
      string featureFamily = string.Equals(hit.family, "ChampionMirror",
          System.StringComparison.OrdinalIgnoreCase) ? "ChampionMirror" : "Ornament";
      if (!IsPreviewFeatureEnabled(MakePreviewFeatureKey(featureFamily, hit.placement.x,
          hit.placement.y, hit.placement.wall)) || !string.Equals(hit.family,
          GetCurrentDosWallOrnamentFamily(hit.placement), System.StringComparison.OrdinalIgnoreCase))
        return false;
      ornament = hit.placement;
      return true;
    }
    return false;
  }

  // Never move an item until the opposite holder state has valid native art
  // and can be resolved by the same DOS geometry / calibration mechanism.
  private bool CanDrawStrictDosFrontOrnament(string family, WallOrnamentPlacement placement)
  {
    if (!DosWallOrnamentRegistry.TryGetValue(family, out DosWallOrnamentRegistration registration))
    {
      ReportStrictOrnamentMissing(family, "F1", "verified native DOS registration", placement);
      return false;
    }
    if (!TryGetStrictDosGeometry(out DosOrnamentGeometryResolver resolver)
        || !TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore calibration)) return false;
    Texture2D scaled = null;
    try
    {
      GetStrictDosOrnamentOffset(calibration, family, 14, out int dx, out int dy);
      var r = resolver.Resolve(registration.type, 14, dx, dy);
      if (!r.ClippedX.HasValue || !r.ClippedY.HasValue || !r.SourceX.HasValue
          || !r.SourceY.HasValue || r.ClippedWidth <= 0 || r.ClippedHeight <= 0)
      {
        ReportStrictOrnamentMissing(family, "F1", "visible clipped DOS geometry", placement);
        return false;
      }
      if (!TryLoadStrictDosOrnamentSource(family, registration, r, placement, out Texture2D source)) return false;
      if (r.PaletteGroup != "native")
      {
        ReportStrictOrnamentMissing(family, "F1", "verified DOS native palette", placement);
        return false;
      }
      scaled = GenerateDmScaledWallDecoration(source, r.Width, r.Height,
          DosNativeOrnamentColorMap, "DOS ornament " + r.Graphic + " view " + r.View);
      if (scaled != null) return true;
      ReportStrictOrnamentMissing(family, "F1", "scaled DOS artwork", placement);
      return false;
    }
    catch (System.Exception ex)
    {
      ReportStrictOrnamentMissing(family, "F1", "valid DOS draw data: " + ex.Message, placement);
      return false;
    }
    finally
    {
      if (scaled != null) UnityEngine.Object.DestroyImmediate(scaled);
    }
  }

  // Temporary (2027-01-01): what a click does while a fountain is drawn.
  private void LogFountainClick(float x, float y)
  {
    foreach (RenderedDosWallOrnament drawn in renderedDosWallOrnaments)
    {
      if (drawn.family != "Fountain") continue;
      HeroDefinition leader = partyLeaderIndex < 0 ? null
          : GetResurrectedPartyChampion(partyLeaderIndex);
      Debug.Log("FOUNTAIN CLICK: click " + x + "," + y + " image " + drawn.screenBounds
          + " view " + drawn.view + " hit " + TryGetRenderedDosFrontOrnamentHit("Fountain", x, y, out _)
          + " pointer full " + HasAnyItemOnCursor() + " leader "
          + (leader == null ? "none" : leader.Name + " water " + GetChampionWater(leader.Name)));
    }
  }

  private bool TryFillHeldContainerAtFountain(float x, float y)
  {
    LogFountainClick(x, y);
    if (!TryGetRenderedDosFrontOrnamentHit("Fountain", x, y, out _)) return false;
    if (!HasAnyItemOnCursor()) return TryDrinkAtFountain();
    if (!TryGetHeldWaterContainer(out ItemInstance item, out bool fromChampion, out int capacity))
      return false;
    if (GetWaterServings(item) < capacity
        && TrySetHeldWaterServings(item, fromChampion, capacity, capacity))
    {
      PresentEditModePreviewToGameView();
    }
    return true;
  }

  // Owner 2027-01-01, as in DOS: with an empty pointer the leader drinks from
  // the fountain and the water is full again.
  private bool TryDrinkAtFountain()
  {
    HeroDefinition leader = partyLeaderIndex < 0 ? null
        : GetResurrectedPartyChampion(partyLeaderIndex);
    if (leader == null || GetPreviewChampionHealth(leader) <= 0) return false;
    previewChampionWater[leader.Name] = ChampionMaximumWater;
    AudioClip swallow = AssetDatabase.LoadAssetAtPath<AudioClip>(WaterDrinkSoundPath);
    if (swallow == null) LogMissingArtworkCyan("DRINK: missing audio " + WaterDrinkSoundPath + ".");
    else PlayEditorPreviewClip(swallow);
    PresentEditModePreviewToGameView();
    return true;
  }
}
