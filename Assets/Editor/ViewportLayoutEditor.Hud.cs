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

// Part of ViewportLayoutEditor (partial class). Message area, spell runes, caster name, action icons.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void ShowDosMessageAreaLine(string text, Color32 ink, bool partySleeping = false)
  {
    double now = EditorApplication.timeSinceStartup;
    dosMessageAreaLines.RemoveAll(line => line.expiresAt <= now);
    if (dosMessageAreaLines.Count == DosMessageAreaCapacity)
      dosMessageAreaLines.RemoveAt(0);
    int expiryTicks = partySleeping ? DosMessageAreaSleepingRowExpiryTicks : DosMessageAreaRowExpiryTicks;
    double expiresAt = now + expiryTicks * DosMessageAreaSecondsPerTick;
    if (dosMessageAreaLines.Count > 0)
      expiresAt = System.Math.Max(expiresAt, dosMessageAreaLines[dosMessageAreaLines.Count - 1].expiresAt);
    dosMessageAreaLines.Add((text, ink, expiresAt));
    EditorApplication.update -= ExpireDosMessageAreaLines;
    EditorApplication.update += ExpireDosMessageAreaLines;
  }

  private void ExpireDosMessageAreaLines()
  {
    double now = EditorApplication.timeSinceStartup;
    int removed = dosMessageAreaLines.RemoveAll(line => line.expiresAt <= now);
    if (dosMessageAreaLines.Count == 0) EditorApplication.update -= ExpireDosMessageAreaLines;
    if (removed > 0) PresentEditModePreviewToGameView();
  }

  private void DrawDosMessageArea(Color32[] pixels)
  {
    if (pixels == null || dosMessageAreaLines.Count == 0) return;
    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();
    int top = DosMessageAreaLastRowTop - (dosMessageAreaLines.Count - 1) * DosMessageAreaRowHeight;
    foreach (var line in dosMessageAreaLines)
    {
      FillChampionSheetRect(pixels, 0, top, PreviewWidth, DosMessageAreaRowHeight,
          DungeonViewportLightPalettes[0][0]);
      DrawPreviewStatusLine(pixels, glyphs, line.text, top + 1, line.ink, screenX: 0);
      top += DosMessageAreaRowHeight;
    }
  }

  private void PaintPartyActionIcon(Color32[] pixels, HeroDefinition hero, int left)
  {
    FillChampionSheetRect(pixels, left, 86, 20, 35, DungeonViewportLightPalettes[0][4]);
    BlitPartyHudTexture(pixels, GetPartyHandIcon(hero, ChampionSheetRightHandX, ChampionSheetRightHandY),
        left + 2, 96, DungeonViewportLightPalettes[0][0]);
  }

  private int GetPreviewSpellcasterSlot()
  {
    int firstLiving = -1;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || hero.Resources.Health <= 0) continue;
      if (firstLiving < 0) firstLiving = slot;
      if (string.Equals(hero.Name, previewSpellcasterName, System.StringComparison.OrdinalIgnoreCase))
        return slot;
    }
    return firstLiving;
  }

  private IEnumerable<(int slot, HeroDefinition hero, RectInt rect)> GetPreviewCasterTabs(int casterSlot)
  {
    int x = 233;
    for (int column = 0; column < partyFormationPositions.Length; column++)
    {
      int slot = GetPartySlotAtStatusColumn(column);
      if (slot < 0) break;
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      bool active = slot == casterSlot;
      int width = active ? 45 : 12;
      yield return (slot, hero, new RectInt(x, 42, width, active ? 8 : 7));
      x += width + 2;
    }
  }

  private bool TryHandlePreviewSpellClick(float x, float y)
  {
    if (championSheetVisible || HasAnyItemOnCursor()
        || x < 233f || x >= 320f || y < 42f || y >= 75f)
      return false;
    int casterSlot = GetPreviewSpellcasterSlot();
    if (casterSlot < 0) return false;

    if (y < 50f)
    {
      foreach (var tab in GetPreviewCasterTabs(casterSlot))
      {
        if (!tab.rect.Contains(new Vector2Int((int)x, (int)y))) continue;
        if (tab.slot == casterSlot || tab.hero.Resources == null || tab.hero.Resources.Health <= 0)
          return true;
        previewSpellcasterName = tab.hero.Name;
        SaveChampionPartySession();
        PresentEditModePreviewToGameView();
        return true;
      }
      return false;
    }

    HeroDefinition caster = GetResurrectedPartyChampion(casterSlot);
    previewSpellDrafts.TryGetValue(caster.Name, out List<int> draft);
    if (y < 62f && x < 317f)
    {
      if (draft == null)
      {
        draft = new List<int>(4);
        previewSpellDrafts.Add(caster.Name, draft);
      }
      if (draft.Count < 4)
      {
        draft.Add(draft.Count * 6 + ((int)x - 233) / 14);
        PresentEditModePreviewToGameView();
      }
    }
    else if (y >= 62f && x >= 305f && draft != null && draft.Count > 0)
    {
      draft.RemoveAt(draft.Count - 1);
      PresentEditModePreviewToGameView();
    }
    return true;
  }

  private void PaintPartySpellRunes(Color32[] pixels, int casterSlot)
  {
    if (casterSlot < 0) return;
    const int left = 233;
    const int top = 50;
    Texture2D panel = AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Interface/Spell_rune_selection_panel_87x25.png");
    if (panel == null || panel.width != 87 || panel.height != 25 || !panel.isReadable) return;
    BlitPartyHudTexture(pixels, panel, left, top);
    Color32 cyan = DungeonViewportLightPalettes[0][4];
    foreach (var tab in GetPreviewCasterTabs(casterSlot))
    {
      if (tab.hero.Resources == null || tab.hero.Resources.Health <= 0) continue;
      FillChampionSheetRect(pixels, tab.rect.x, tab.rect.y, tab.rect.width, tab.rect.height, cyan);
      if (tab.slot == casterSlot)
        PaintDosCasterName(pixels, GetPreviewChampionDisplayName(tab.hero.Name), tab.rect.x + 2, tab.rect.y + 2);
    }

    DungeonBitmapFont font = FindEditModeBitmapFont();
    if (font == null) return;
    HeroDefinition caster = GetResurrectedPartyChampion(casterSlot);
    previewSpellDrafts.TryGetValue(caster.Name, out List<int> draft);
    int count = draft?.Count ?? 0;
    int group = count % 4;
    for (int rune = 0; rune < 6; rune++)
      font.DrawRune(pixels, PreviewWidth, PreviewHeight, group * 6 + rune, left + 5 + rune * 14,
          PreviewHeight - (top + 3) - 6, cyan);
    for (int i = 0; i < count; i++)
      font.DrawRune(pixels, PreviewWidth, PreviewHeight, draft[i], 241 + i * 9,
          PreviewHeight - 65 - 6, cyan);
  }

  private void PaintDosCasterName(Color32[] pixels, string name, int left, int top)
  {
    // I34E resource 695: six scanlines of 128 ASCII glyph bytes.
    // DOS uses the low five ink bits followed by one spacing pixel.
    const int glyphCount = 128;
    const int glyphRows = 6;
    const int characterAdvance = 6;
    TextAsset font = AssetDatabase.LoadAssetAtPath<TextAsset>(
        "Assets/Art/Interface/Font/DOS_Interface_Font.bytes");
    if (font == null)
    {
      LogMissingArtworkCyan("DOS caster tab: missing interface font resource 695.");
      return;
    }
    byte[] data = font.bytes;
    if (data.Length != glyphCount * glyphRows)
    {
      LogMissingArtworkCyan("DOS caster tab: invalid interface font resource 695.");
      return;
    }
    Color32 ink = DungeonViewportLightPalettes[0][0];
    for (int i = 0; i < name.Length && i < 7; i++)
    {
      int character = char.ToUpperInvariant(name[i]);
      if (character >= glyphCount) continue;
      for (int y = 0; y < glyphRows; y++)
      {
        int bits = data[y * glyphCount + character];
        for (int x = 0; x < 5; x++)
          if ((bits & (16 >> x)) != 0)
            SetChampionSheetPixel(pixels, left + i * characterAdvance + x, top + y, ink);
      }
    }
  }

  private void BlitPartyHudTexture(Color32[] pixels, Texture2D texture, int left, int top,
      Color32? ink = null)
  {
    if (texture == null || !texture.isReadable) return;
    Color32[] art = texture.GetPixels32();
    for (int y = 0; y < texture.height; y++)
      for (int x = 0; x < texture.width; x++)
      {
        Color32 pixel = art[(texture.height - 1 - y) * texture.width + x];
        if (pixel.a != 0) SetChampionSheetPixel(pixels, left + x, top + y, ink ?? pixel);
      }
  }

  private void DrawPreviewMiniMapWithoutScrollbars()
  {
    if (previewMiniMap == null)
      return;

    // ViewEdit map overview is deliberately non-scrollable. Keep every map
    // cell visible at once; scrolling is reserved for the wall/feature editor
    // controls below the overview.
    const float CellSize = 14f;
    const float AxisSize = 18f;

    float gridWidth = previewMiniMap.Width * CellSize;
    float gridHeight = previewMiniMap.Height * CellSize;
    float totalWidth = AxisSize + gridWidth;
    float totalHeight = AxisSize + gridHeight;

    Rect outer = GUILayoutUtility.GetRect(
        totalWidth,
        totalHeight,
        GUILayout.Width(totalWidth),
        GUILayout.Height(totalHeight),
        GUILayout.ExpandWidth(false),
        GUILayout.ExpandHeight(false));
    NoteContentRight(outer);

    Rect grid = new Rect(
        outer.x + AxisSize,
        outer.y + AxisSize,
        gridWidth,
        gridHeight);

    GUIStyle axisStyle = new GUIStyle(EditorStyles.miniLabel)
    {
      alignment = TextAnchor.MiddleCenter,
      fontSize = 9,
      clipping = TextClipping.Overflow
    };

    GUIStyle cellTextStyle = new GUIStyle(EditorStyles.miniBoldLabel)
    {
      alignment = TextAnchor.MiddleCenter,
      fontSize = 9,
      clipping = TextClipping.Clip
    };

    for (int x = 0; x < previewMiniMap.Width; x++)
    {
      GUI.Label(
          new Rect(
              grid.x + x * CellSize,
              outer.y,
              CellSize,
              AxisSize),
          x.ToString(),
          axisStyle);
    }

    for (int y = 0; y < previewMiniMap.Height; y++)
    {
      GUI.Label(
          new Rect(
              outer.x,
              grid.y + y * CellSize,
              AxisSize,
              CellSize),
          y.ToString(),
          axisStyle);
    }

    Event current = Event.current;
    Dictionary<Vector2Int, DungeonFacing> monsterFacings = null;
    if (current.type == EventType.Repaint)
      monsterFacings = GetPreviewMinimapMonsterFacings();

    for (int y = 0; y < previewMiniMap.Height; y++)
    {
      for (int x = 0; x < previewMiniMap.Width; x++)
      {
        Rect cellRect = new Rect(
            grid.x + x * CellSize,
            grid.y + y * CellSize,
            CellSize,
            CellSize);

        DungeonTile tile = previewMiniMap.GetTile(x, y);
        bool wall = tile == null || tile.Type == DungeonTileType.Wall;

        EditorGUI.DrawRect(cellRect, new Color(0.07f, 0.07f, 0.07f, 1f));
        Rect fillRect = new Rect(
            cellRect.x + 1f,
            cellRect.y + 1f,
            cellRect.width - 1f,
            cellRect.height - 1f);
        EditorGUI.DrawRect(
            fillRect,
            wall
                ? new Color(0.22f, 0.22f, 0.22f, 1f)
                : new Color(0.78f, 0.78f, 0.78f, 1f));

        string marker = null;
        Color markerColor = Color.black;
        bool drawFacingTriangle = false;

        if (x == previewX && y == previewY)
        {
          drawFacingTriangle = true;
          markerColor = new Color(0f, 1f, 0f, 1f);
        }
        else if (tile != null && tile.TryGetStairsDirection(out bool stairsUp))
        {
          marker = stairsUp ? "U" : "D";
          markerColor = stairsUp ? Color.blue : new Color(0.65f, 0f, 0f, 1f);
        }
        else if (x == previewMiniMap.EntranceX && y == previewMiniMap.EntranceY)
        {
          marker = "E";
          markerColor = Color.red;
        }

        if (drawFacingTriangle)
        {
          DrawPreviewFacingTriangle(fillRect, previewFacing, markerColor);
        }
        else if (monsterFacings != null
            && monsterFacings.TryGetValue(new Vector2Int(x, y), out DungeonFacing monsterFacing))
        {
          DrawPreviewFacingTriangle(fillRect, monsterFacing, Color.red);
        }
        else if (!string.IsNullOrEmpty(marker))
        {
          Color saved = GUI.contentColor;
          GUI.contentColor = markerColor;
          GUI.Label(cellRect, marker, cellTextStyle);
          GUI.contentColor = saved;
        }

        if (current.type == EventType.MouseDown
            && current.button == 0
            && cellRect.Contains(current.mousePosition)
            && previewMiniMap.CanEnter(x, y))
        {
          ApplyPreviewPoseFromMiniMapClick(x, y);
          current.Use();
          GUI.changed = true;
          Repaint();
        }
      }
    }
  }
}
