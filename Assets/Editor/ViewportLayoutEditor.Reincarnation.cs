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

// Part of ViewportLayoutEditor (partial class). Reincarnation name-entry panel and input.

public partial class ViewportLayoutEditor
{
  private static RectInt GetReincarnationKeyRect(int index)
  {
    if (index == ReincarnationKeys.Length) return new RectInt(106, 146, 59, 11);
    if (index == ReincarnationKeys.Length + 1) return new RectInt(196, 146, 21, 11);
    if (index == ReincarnationKeys.Length + 2) return new RectInt(167, 146, 27, 11);
    return new RectInt(106 + index % 11 * 10, 114 + index / 11 * 10, 10, 10);
  }

  private void ResetReincarnationCursorBlink()
  {
    reincarnationCursorLit = true;
    reincarnationCursorNextBlink = EditorApplication.timeSinceStartup + ReincarnationCursorBlinkSeconds;
  }

  private void UpdateReincarnationCursor()
  {
    if (!championSheetVisible || !reincarnationNaming)
    {
      EditorApplication.update -= UpdateReincarnationCursor;
      return;
    }
    double now = EditorApplication.timeSinceStartup;
    if (now < reincarnationCursorNextBlink) return;
    reincarnationCursorLit = !reincarnationCursorLit;
    reincarnationCursorNextBlink = now + ReincarnationCursorBlinkSeconds;
    PresentEditModePreviewToGameView();
  }

  private void BackspaceReincarnationName()
  {
    if (reincarnationEditingTitle && reincarnationTitle.Length > 0)
      reincarnationTitle = reincarnationTitle.Substring(0, reincarnationTitle.Length - 1);
    else if (reincarnationFirstName.Length > 0)
    {
      reincarnationEditingTitle = false;
      reincarnationFirstName = reincarnationFirstName.Substring(0, reincarnationFirstName.Length - 1);
    }
    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void AppendReincarnationCharacter(char character)
  {
    if (reincarnationEditingTitle)
    {
      if (reincarnationTitle.Length < 19 && (character != ' ' || reincarnationTitle.Length > 0))
        reincarnationTitle += character;
    }
    else if (reincarnationFirstName.Length < 7 && (character != ' ' || reincarnationFirstName.Length > 0))
    {
      reincarnationFirstName += character;
      if (reincarnationFirstName.Length == 7) reincarnationEditingTitle = true;
    }
    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void ConfirmReincarnationName()
  {
    string firstName = reincarnationFirstName.Trim();
    if (!System.Array.Exists(firstName.ToCharArray(), character => character >= 'A' && character <= 'Z')
        || recruitedChampionNames.Exists(name => IsPreviewChampionTaken(name)
            && string.Equals(GetPreviewChampionDisplayName(name),
                firstName, System.StringComparison.OrdinalIgnoreCase)))
      return;
    string key = NormalizeChampionAssetKey(championSheetName);
    EditorPrefs.SetString(PrefsReincarnatedNamePrefix + key, firstName);
    EditorPrefs.SetString(PrefsReincarnatedTitlePrefix + key, reincarnationTitle.Trim());
    EditorPrefs.SetBool(PrefsReincarnatedFlagPrefix + key, true);
    EditorPrefs.DeleteKey(ChampionThrowingExperienceKey(championSheetName));
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Harpup.wav"));
    ConfirmChampionRecruitmentFromSheet(true);
  }

  // ORIG key: reincarnate with the champion's original given name, then
  // ConfirmReincarnationName plays Harpup.wav and closes the sheet.
  private void ApplyOriginalReincarnationName()
  {
    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    string originalName = (hero != null && !string.IsNullOrEmpty(hero.Name)
        ? hero.Name : championSheetName ?? string.Empty).Trim().ToUpperInvariant();
    if (originalName.Length > 7) originalName = originalName.Substring(0, 7);
    reincarnationFirstName = originalName;
    ConfirmReincarnationName();
  }

  private bool HandleReincarnationNamingClick(int x, int y)
  {
    if (x >= 103 && x < 219 && y >= 85 && y < 106)
      reincarnationEditingTitle = y >= 95 && reincarnationFirstName.Trim().Length > 0;

    Vector2Int pointer = new Vector2Int(x, y);
    for (int i = 0; i <= ReincarnationKeys.Length + 2; i++)
    {
      if (!GetReincarnationKeyRect(i).Contains(pointer)) continue;
      if (i == ReincarnationKeys.Length + 2)
      {
        ApplyOriginalReincarnationName();
        return true;
      }
      if (i == ReincarnationKeys.Length + 1 || (i < ReincarnationKeys.Length && ReincarnationKeys[i] == '\t'))
      {
        ConfirmReincarnationName();
        return true;
      }

      if (i == ReincarnationKeys.Length)
      {
        BackspaceReincarnationName();
        return true;
      }

      AppendReincarnationCharacter(ReincarnationKeys[i]);
      return true;
    }

    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private void PaintReincarnationArrow(Color32[] pixels, int x, int y, Color32 ink, bool down = false)
  {
    for (int row = 1; row <= 5; row++)
      for (int column = 0; column < 7; column++)
        if ((ReincarnationArrow[row] & (0x80 >> column)) != 0)
          SetChampionSheetPixel(pixels, x + (down ? 5 - row : column),
              y + (down ? column : row - 1), ink);
  }

  private void PaintReincarnationNamingPanel(Color32[] pixels)
  {
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 keyFill = new Color32(109, 109, 109, 255);
    Color32 gridLine = new Color32(182, 182, 182, 255);
    Color32 amber = DungeonViewportLightPalettes[0][9];
    Color32 white = new Color32(255, 255, 255, 255);
    FillChampionSheetRect(pixels, 103, 85, 116, 73, panel);
    DrawChampionSheetTextWithInk(pixels, glyphs, 104, 87, "FIRST NAME", DungeonViewportLightPalettes[0][11]);
    DrawChampionSheetTextWithInk(pixels, glyphs, 104, 98, "LAST NAME \\ TITLE", amber);
    Color32 guide = new Color32(182, 182, 182, 255);
    for (int i = reincarnationFirstName.Length; i < 7; i++)
      FillChampionSheetRect(pixels, 176 + i * 6, 91, 5, 1,
          reincarnationCursorLit && !reincarnationEditingTitle && i == reincarnationFirstName.Length
              ? amber : guide);
    for (int i = reincarnationTitle.Length; i < 19; i++)
      FillChampionSheetRect(pixels, 104 + i * 6, 111, 5, 1,
          reincarnationCursorLit && reincarnationEditingTitle && i == reincarnationTitle.Length
              ? amber : guide);

    PaintReincarnationArrow(pixels, 168, 87, amber);
    PaintReincarnationArrow(pixels, 210, 97, amber, down: true);

    DrawChampionSheetText(pixels, glyphs, 176, 87, reincarnationFirstName);
    DrawChampionSheetText(pixels, glyphs, 104, 106, reincarnationTitle);
    RectInt firstKey = GetReincarnationKeyRect(0);
    RectInt lastKey = GetReincarnationKeyRect(ReincarnationKeys.Length - 1);
    FillChampionSheetRect(pixels, lastKey.xMax, firstKey.y, 1, lastKey.yMax - firstKey.y, gridLine);
    FillChampionSheetRect(pixels, firstKey.x, lastKey.yMax, lastKey.xMax - firstKey.x + 1, 1, gridLine);

    for (int i = 0; i <= ReincarnationKeys.Length + 2; i++)
    {
      RectInt key = GetReincarnationKeyRect(i);
      bool backspace = i == ReincarnationKeys.Length;
      bool confirm = i == ReincarnationKeys.Length + 1;
      bool original = i == ReincarnationKeys.Length + 2;
      Color32 keyColor = backspace ? new Color32(255, 0, 0, 255)
          : confirm ? new Color32(0, 219, 0, 255)
          : original ? new Color32(0, 0, 255, 255) : gridLine;
      FillChampionSheetRect(pixels, key.x, key.y, key.width, key.height, keyColor);
      if (backspace || confirm || original)
      {
        Color32 fill = backspace ? new Color32(146, 73, 0, 255)
            : confirm ? new Color32(0, 146, 0, 255) : new Color32(65, 105, 225, 255);
        FillChampionSheetRect(pixels, key.x + 1, key.y + 1, key.width - 2, key.height - 2, fill);
      }
      else
        FillChampionSheetRect(pixels, key.x + 1, key.y + 1, key.width - 1, key.height - 1, keyFill);
      string label = backspace ? "BACKSPACE" : confirm ? "OK" : original ? "ORIG"
          : ReincarnationKeys[i].ToString();
      if (label == "\t")
      {
        // Return spans the two cells, with the arrow on the bottom row.
        if (i < 22) continue;
        PaintReincarnationArrow(pixels, key.x + 2, key.y + 1, amber, down: true);
        continue;
      }
      if (backspace || confirm || original)
      {
        int labelWidth = (label.Length - 1) * ChampionSheetGlyphAdvance + ChampionSheetGlyphWidth;
        int labelX = key.x + (key.width - labelWidth) / 2;
        int labelY = key.y + (key.height - ChampionSheetGlyphHeight) / 2;
        DrawChampionSheetTextWithInk(pixels, glyphs, labelX, labelY, label, white, preserveBackground: true);
      }
      else
        DrawChampionSheetTextWithInk(pixels, glyphs, key.x + 2, key.y + 2, label, white, preserveBackground: true);
    }
  }
}
