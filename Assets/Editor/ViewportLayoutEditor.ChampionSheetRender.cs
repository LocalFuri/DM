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

// Part of ViewportLayoutEditor (partial class). Champion sheet rendering: portrait, item icons, textures, overlays, food/water, eat animation.

public partial class ViewportLayoutEditor
{
  private void PaintChampionSheetPortrait(Color32[] pixels, HeroDefinition hero, int partySlotLeft = 0)
  {
    if (hero == null)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Cannot render Champion portrait: hero definition is null.");
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    string portraitName = hero.Name;
    Texture2D portrait = GetReadableChampionPortrait(portraitName);
    if (portrait == null)
    {
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    Color32[] source = portrait.GetPixels32();
    if (source == null || source.Length != ChampionSheetPortraitWidth * ChampionSheetPortraitHeight)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion portrait pixel data is invalid for "
          + portraitName + ".");
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    // Render the Champion's own fixed 32x29 image from Assets/Art/Champions.
    // Transparent portrait pixels must render as RGB(109,109,109).
    // Party slot 1 is screen X=7, Y=0.
    Color32 transparentBackground = new Color32(109, 109, 109, 255);
    for (int row = 0; row < ChampionSheetPortraitHeight; row++)
    {
      int sourceRow = ChampionSheetPortraitHeight - 1 - row;
      for (int column = 0; column < ChampionSheetPortraitWidth; column++)
      {
        Color32 color = source[sourceRow * ChampionSheetPortraitWidth + column];
        if (color.a == 0)
          color = transparentBackground;

        SetChampionSheetPixel(
            pixels,
            partySlotLeft + ChampionSheetPortraitX + column,
            ChampionSheetPortraitScreenTop + row,
            color);
      }
    }
  }

  private Texture2D GetReadableChampionPortrait(string championName)
  {
    string wantedKey = NormalizeChampionAssetKey(championName);
    if (string.IsNullOrEmpty(wantedKey))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion portrait name is empty.");
      return null;
    }

    if (cachedReadableChampionPortraits.TryGetValue(
            wantedKey,
            out Texture2D cached)
        && cached != null)
    {
      return cached;
    }

    string folder = Path.Combine(
        Path.GetDirectoryName(Application.dataPath) ?? string.Empty,
        ChampionArtFolder);
    if (!Directory.Exists(folder))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion art folder not found: "
          + ChampionArtFolder);
      return null;
    }

    // Champion portrait assets are the hero's own 32x29 PNGs in
    // Assets/Art/Champions. Accept only the hero key itself or the explicit
    // _32x29 suffix; do not fall back to another image or folder match.
    string wantedSizedKey = wantedKey + "32X29";
    string[] files = Directory.GetFiles(folder, "*.png", SearchOption.TopDirectoryOnly);
    string match = null;
    for (int i = 0; i < files.Length; i++)
    {
      string fileKey = NormalizeChampionAssetKey(
          Path.GetFileNameWithoutExtension(files[i]));
      if (fileKey.IndexOf("MIRROR", System.StringComparison.Ordinal) >= 0)
        continue;

      if (string.Equals(fileKey, wantedKey, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wantedSizedKey, System.StringComparison.Ordinal))
      {
        if (match != null)
        {
          Debug.LogError(
              "[ViewportLayoutEditor] ERROR: More than one Champion portrait matches "
              + championName + " in " + ChampionArtFolder + ".");
          return null;
        }
        match = files[i];
      }
    }

    if (match == null)
    {
      LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: No 32x29 Champion portrait asset found for "
          + championName + " in " + ChampionArtFolder + ".");
      return null;
    }

    byte[] pngBytes;
    try
    {
      pngBytes = File.ReadAllBytes(match);
    }
    catch (System.Exception exception)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Failed reading Champion portrait "
          + match + ": " + exception.Message);
      return null;
    }

    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionPortrait_32x29_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Failed decoding Champion portrait PNG: "
          + match);
      DestroyImmediate(readableCopy);
      return null;
    }

    if (readableCopy.width != ChampionSheetPortraitWidth
        || readableCopy.height != ChampionSheetPortraitHeight)
    {
      LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: Champion portrait must be exactly 32x29: "
          + match + " is " + readableCopy.width + "x" + readableCopy.height + ".");
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedReadableChampionPortraits[wantedKey] = readableCopy;
    return readableCopy;
  }

  // HeroStartingItem existed in two project generations: one stores the
  // champion item label in `ItemName`, the other in `ObjectType`.  The editor
  // must accept both so the Hall of Champions data remains authoritative
  // regardless of which HeroDefinition version is currently compiled.
  private static string GetChampionStartingItemName(HeroStartingItem item)
  {
    if (item == null)
      return string.Empty;

    System.Type type = item.GetType();
    const System.Reflection.BindingFlags flags =
        System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.NonPublic;

    string[] memberNames = { "ItemName", "ObjectType" };
    for (int i = 0; i < memberNames.Length; i++)
    {
      System.Reflection.FieldInfo field = type.GetField(memberNames[i], flags);
      if (field != null && field.FieldType == typeof(string))
      {
        string value = field.GetValue(item) as string;
        if (!string.IsNullOrWhiteSpace(value))
          return CanonicalChampionStartingItemName(value);
      }

      System.Reflection.PropertyInfo property =
          type.GetProperty(memberNames[i], flags);
      if (property != null
          && property.PropertyType == typeof(string)
          && property.GetIndexParameters().Length == 0)
      {
        string value = property.GetValue(item, null) as string;
        if (!string.IsNullOrWhiteSpace(value))
          return CanonicalChampionStartingItemName(value);
      }
    }

    return string.Empty;
  }

  // Use one item identity for inventory, Eye inspection and dungeon floor.
  // Existing HeroDatabase data can still contain the historical "Empty Flask".
  private static string CanonicalChampionStartingItemName(string name)
  {
    string key = NormalizeChampionAssetKey(name);
    if (key == "EMPTYFLASK" || key == "EMPTYPOTIONFLASK"
        || key == "EMPTYPOTION" || key == "POTIONEMPTY")
      return "Potion Empty";
    return name.Trim();
  }

  private bool DrawChampionSheetItemIcon(
      Color32[] pixels,
      int localX,
      int localY,
      string objectType,
      bool suppressSpriteErrors = false)
  {
    // STRICT starting-item rendering: there is exactly one source of artwork --
    // the real inventory PNG for the canonical item. Do not draw a hardcoded
    // mask, generated approximation, or any other fallback. A missing or
    // invalid asset is an error and must be visible in the Unity Console.
    string spriteKey = ResolveChampionInventorySpriteKey(objectType);
    // Around the neck (5,32) the Illumulet shows its glowing icon.
    if (localX == 5 && localY == 32
        && NormalizeChampionAssetKey(spriteKey) == "ILLUMULET")
      spriteKey = "Illumulet Worn";
    if (string.IsNullOrEmpty(spriteKey))
    {
      if (!suppressSpriteErrors)
        LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: Starting item '" + objectType
          + "' has no canonical inventory sprite key.");
      return false;
    }

    return TryDrawChampionSheetInventoryItemTexture(
        pixels, localX, localY, spriteKey, suppressSpriteErrors);
  }

  private bool TryDrawChampionSheetInventoryItemTexture(
      Color32[] pixels,
      int slotX,
      int slotY,
      string objectType,
      bool suppressSpriteErrors = false)
  {
    Texture2D texture = GetChampionInventoryItemTexture(objectType, suppressSpriteErrors);
    if (texture == null || !texture.isReadable)
      return false;

    // Strict 16x16 inventory art only. Never allow 18x18 textures to
    // overpaint slot borders or independently center icons.
    if (texture.width != ChampionSheetItemSize
        || texture.height != ChampionSheetItemSize)
    {
      LogMissingArtworkCyan("[ViewportLayoutEditor] ERROR: Inventory sprite '"
          + objectType + "' is " + texture.width + "x" + texture.height
          + "; exactly 16x16 is required. No fallback.");
      return false;
    }

    Rect itemRect = GetChampionSheetItemScreenRect(slotX, slotY);
    int drawX = (int)itemRect.x;
    int screenTop = (int)itemRect.y;

    Color32[] source = texture.GetPixels32();

    for (int row = 0; row < texture.height; row++)
    {
      int sourceRow = texture.height - 1 - row;
      for (int column = 0; column < texture.width; column++)
      {
        Color32 color = source[sourceRow * texture.width + column];
        if (color.a == 0)
          continue;

        SetChampionSheetPixel(
            pixels,
            drawX + column,
            screenTop + row,
            color);
      }
    }

    return true;
  }

  private static string ResolveChampionInventorySpriteKey(string objectType)
  {
    if (string.IsNullOrEmpty(objectType))
      return string.Empty;

    // HeroDatabase starting-item names are gameplay-friendly labels, while the
    // canonical item database / inventory art uses a few different names.
    // Resolve those aliases before looking for the real inventory PNG.
    string key = NormalizeChampionAssetKey(objectType);
    switch (key)
    {
      case "ILLUMULET":
      case "ILLUMULETLIT":
      case "ILLUMULETUNLIT":
        return "Illumulet";
      case "ROBE":
      case "ROBEBODY":
        // Explicit canonical artwork for ELIJA's torso robe.
        return "Robe Body";
      case "ROBELEGS":
        return "Robe (Legs)";
      // Hero data names the torso item "Ghi"; its explicit 16x16 artwork
      // is stored as Assets/Art/Armor/Ghi_Body_16x16.png.
      case "GHI":
        return "Ghi Body";
      // Explicit inventory identity for BORIS's leather boots.
      case "LEATHERBOOTS":
        return "Leather Boots";
      case "BLUEMAGICALBOX":
      case "MAGICALBOXBLUE":
        return "Magical Box (Blue)";
      case "BERSERKERHELM":
        return "Bezerker Helm";
      // Item-table names "Compass (North/East/South/West)": inventory art is Compass_16x16.png.
      case "COMPASSNORTH":
      case "COMPASSEAST":
      case "COMPASSSOUTH":
      case "COMPASSWEST":
        return "Compass";
      // Item-table name "Chest (Closed)": inventory art is Chest_16x16.png.
      case "CHESTCLOSED":
        return "Chest";
      // Item-table name "Chest (Opened)": inventory art is Chest_Open_16x16.png.
      case "CHESTOPENED":
        return "Chest Open";
      // Item-table name "Dragon Spit": inventory art is Dragon_Spit_16x16.png.
      case "DRAGONSPIT":
        return "Dragon Spit";
      // Dungeon loader weapon names whose inventory art has the item-table name.
      case "EYEOFTIME":
        return "Eye Of Time (Full)";
      case "FLAMITT":
        return "Flamitt (Full)";
      case "STORM":
        return "Bolt Blade (Full)";
      case "RABLADE":
        return "Fury (Full)";
      case "BITER":
        return "Sabre";
      case "SIDESPLITTER":
        return "Delta";
      case "EXECUTIONER":
        return "Hardcleave";
      case "CLAWBOW":
        return "Bow";
      case "STAFFOFIRRA":
        return "Staff Of Manar";
      case "CROSSOFNETA":
        return "Snake Staff";
      case "EMPTYPOTIONFLASK":
      case "EMPTYPOTION":
      case "EMPTYFLASK":
      case "POTIONEMPTY":
        // Canonical 16x16 inventory sprite: Potion_Empty_16x16.png.
        return "Potion Empty";
      case "WATERFLASK":
        return "Water Flask";
      case "WATERSKIN":
        // Exact inventory sprite identity: Waterskin_full_16x16.png.
        // Ground F1 artwork remains separately registered.
        return "Waterskin Full";
      case "TORCH":
        // A champion's starting torch is initialized with full fuel (15).
        // Show the bright inventory graphic rather than the unlit graphic.
        // This selects artwork only; it never modifies the physical torch's fuel.
        // Strict lookup reports a Console error if Torch_Lit_16x16.png is missing.
        return "Torch (Lit)";
      default:
        return objectType;
    }
  }

  private static void LogChampionInventorySpriteError(bool suppress, string message)
  {
    if (!suppress)
      Debug.LogError(message);
  }

  private Texture2D GetChampionInventoryItemTexture(
      string objectType, bool suppressSpriteErrors = false)
  {
    string spriteKey = ResolveChampionInventorySpriteKey(objectType);
    string wantedKey = NormalizeChampionAssetKey(spriteKey);
    if (string.IsNullOrEmpty(wantedKey))
    {
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Empty inventory sprite key for starting item '"
          + objectType + "'.");
      return null;
    }

    if (cachedChampionInventoryItemTextures.TryGetValue(
            wantedKey, out Texture2D cached)
        && cached != null)
    {
      return cached;
    }

    if (missingChampionInventoryItemTextureKeys.Contains(wantedKey))
      return null;

    // STRICT lookup. Valid filenames are the canonical sprite key itself or the
    // canonical key with an explicit 16x16 / 18x18 size suffix. No prefix/score
    // guessing and no alternate artwork fallback.
    string wanted16 = wantedKey == "BEZERKERHELM" ? "BEZERKERHELMET16X16" : wantedKey + "16X16";
    string wanted18 = wantedKey + "18X18";
    string[] guids = AssetDatabase.FindAssets(
        "t:Texture2D", new[] { "Assets" });
    System.Collections.Generic.List<string> matches =
        new System.Collections.Generic.List<string>();

    for (int i = 0; i < guids.Length; i++)
    {
      string path = AssetDatabase.GUIDToAssetPath(guids[i]);
      if (string.IsNullOrEmpty(path)
          || !path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      string fileKey = NormalizeChampionAssetKey(
          Path.GetFileNameWithoutExtension(path));
      bool exactPrimary =
          string.Equals(fileKey, wantedKey, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wanted16, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wanted18, System.StringComparison.Ordinal);
      if (!exactPrimary)
      {
        continue;
      }

      Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
      if (imported == null)
      {
        LogChampionInventorySpriteError(suppressSpriteErrors, 
            "[ViewportLayoutEditor] ERROR: Inventory sprite asset exists but Unity could not load it: "
            + path);
        continue;
      }

      if (imported.width <= 0 || imported.height <= 0
          || imported.width != ChampionSheetItemSize
          || imported.height != ChampionSheetItemSize)
      {
        LogChampionInventorySpriteError(suppressSpriteErrors, 
            "[ViewportLayoutEditor] ERROR: Inventory sprite for '" + spriteKey
            + "' has invalid Champion-sheet size " + imported.width + "x"
            + imported.height + ": " + path);
        continue;
      }

      matches.Add(path);
    }

    if (matches.Count == 0)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Required inventory sprite not found for starting item '"
          + objectType + "' (canonical spriteKey '" + spriteKey
          + "'). Expected an exact PNG identity anywhere under Assets: "
          + spriteKey + ".png, " + spriteKey + "_16x16.png, or "
          + spriteKey + "_18x18.png.");
      return null;
    }

    if (matches.Count > 1)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Ambiguous inventory sprite for starting item '"
          + objectType + "' (canonical spriteKey '" + spriteKey
          + "'). More than one exact candidate exists: "
          + string.Join(", ", matches.ToArray()));
      return null;
    }

    string bestPath = matches[0];
    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? bestPath
        : Path.Combine(projectRoot, bestPath);
    if (!File.Exists(absolutePath))
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Inventory sprite AssetDatabase path exists but file is missing on disk: "
          + bestPath);
      return null;
    }

    byte[] pngBytes;
    try
    {
      pngBytes = File.ReadAllBytes(absolutePath);
    }
    catch (System.Exception exception)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Failed reading inventory sprite '"
          + bestPath + "': " + exception.Message);
      return null;
    }

    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionInventoryItem_" + wantedKey;
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      DestroyImmediate(readableCopy);
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Failed decoding inventory sprite PNG: "
          + bestPath);
      return null;
    }

    if (readableCopy.width != ChampionSheetItemSize
        || readableCopy.height != ChampionSheetItemSize)
    {
      int width = readableCopy.width;
      int height = readableCopy.height;
      DestroyImmediate(readableCopy);
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Decoded inventory sprite for '" + spriteKey
          + "' is invalid for a 16x16 Champion item area: " + width + "x"
          + height + " at " + bestPath);
      return null;
    }

    cachedChampionInventoryItemTextures[wantedKey] = readableCopy;
    return readableCopy;
  }

  private void DrawChampionSheetMask(
      Color32[] pixels,
      int slotX,
      int slotY,
      string[] rows)
  {
    int screenTop = ChampionSheetInventoryScreenTop + slotY;
    for (int row = 0; row < rows.Length; row++)
    {
      string line = rows[row];
      for (int column = 0; column < line.Length; column++)
      {
        if (!TryGetChampionSheetMaskColor(line[column], out Color32 color))
          continue;
        SetChampionSheetPixel(
            pixels,
            slotX + column,
            screenTop + row,
            color);
      }
    }
  }

  private static bool TryGetChampionSheetMaskColor(
      char token,
      out Color32 color)
  {
    switch (token)
    {
      case 'W':
        color = new Color32(255, 255, 255, 255);
        return true;
      case 'w':
        color = new Color32(182, 182, 182, 255);
        return true;
      case 'g':
        color = new Color32(146, 146, 146, 255);
        return true;
      case 'G':
        color = new Color32(0, 219, 0, 255);
        return true;
      case 'R':
        color = new Color32(255, 0, 0, 255);
        return true;
      case 'K':
        color = new Color32(0, 0, 0, 255);
        return true;
      case 'b':
        color = new Color32(146, 73, 0, 255);
        return true;
      case 'd':
        color = new Color32(73, 73, 73, 255);
        return true;
      case 'm':
        color = new Color32(109, 109, 109, 255);
        return true;
      case 'q':
        color = new Color32(109, 36, 0, 255);
        return true;
      case 'O':
        color = new Color32(255, 182, 0, 255);
        return true;
      case 'Y':
        color = new Color32(255, 255, 0, 255);
        return true;
      case 'B':
        color = new Color32(0, 0, 255, 255);
        return true;
      case 'C':
        color = new Color32(0, 219, 219, 255);
        return true;
      case 'p':
        color = new Color32(219, 146, 109, 255);
        return true;
      default:
        color = default;
        return false;
    }
  }

  private void CaptureChampionSheetGlyph(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      char character,
      int screenX,
      int screenTop)
  {
    Color32[] glyph = new Color32[
        ChampionSheetGlyphWidth * ChampionSheetGlyphHeight];
    for (int row = 0; row < ChampionSheetGlyphHeight; row++)
    {
      for (int column = 0; column < ChampionSheetGlyphWidth; column++)
      {
        glyph[row * ChampionSheetGlyphWidth + column] =
            GetChampionSheetPixel(pixels, screenX + column, screenTop + row);
      }
    }

    glyphs[character] = glyph;
  }

  private static bool ChampionSheetTextHasGlyphs(
      Dictionary<char, Color32[]> glyphs,
      string text)
  {
    for (int i = 0; i < text.Length; i++)
    {
      char character = text[i];
      if (character == ' ')
        continue;
      if (!glyphs.ContainsKey(character))
        return false;
    }

    return true;
  }

  private void DrawChampionSheetText(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int screenX,
      int screenTop,
      string text)
  {
    int cursor = screenX;
    for (int i = 0; i < text.Length; i++)
    {
      char character = char.ToUpperInvariant(text[i]);
      if (character != ' ' && !glyphs.ContainsKey(character))
      {
        if (ChampionSheetUnknownGlyphErrors.Add(character))
          Debug.LogError("[ViewportLayoutEditor] ERROR: Unsupported Champion Sheet font character '"
              + character + "' (U+" + ((int)character).ToString("X4") + ") in text: " + text);
      }
      if (character != ' '
          && glyphs.TryGetValue(character, out Color32[] glyph))
      {
        for (int row = 0; row < ChampionSheetGlyphHeight; row++)
        {
          for (int column = 0; column < ChampionSheetGlyphWidth; column++)
          {
            SetChampionSheetPixel(
                pixels,
                cursor + column,
                screenTop + row,
                glyph[row * ChampionSheetGlyphWidth + column]);
          }
        }
      }

      cursor += ChampionSheetGlyphAdvance;
    }
  }

  // Same 5x5 glyph shapes, with an alternate foreground ink for item effects.
  private void DrawChampionSheetTextWithInk(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int screenX,
      int screenTop,
      string text,
      Color32 ink,
      bool preserveBackground = false)
  {
    int cursor = screenX;
    for (int i = 0; i < text.Length; i++)
    {
      char character = char.ToUpperInvariant(text[i]);
      if (character != ' ' && !glyphs.ContainsKey(character))
      {
        if (ChampionSheetUnknownGlyphErrors.Add(character))
          Debug.LogError("[ViewportLayoutEditor] ERROR: Unsupported Champion Sheet font character '"
              + character + "' in text: " + text);
      }
      if (character != ' ' && glyphs.TryGetValue(character, out Color32[] glyph))
      {
        for (int row = 0; row < ChampionSheetGlyphHeight; row++)
          for (int column = 0; column < ChampionSheetGlyphWidth; column++)
          {
            Color32 source = glyph[row * ChampionSheetGlyphWidth + column];
            bool isGlyphInk = source.r == 182 && source.g == 182 && source.b == 182;
            if (!isGlyphInk && preserveBackground) continue;
            SetChampionSheetPixel(pixels, cursor + column, screenTop + row,
                isGlyphInk ? ink : source);
          }
      }
      cursor += ChampionSheetGlyphAdvance;
    }
  }

  private void FillChampionSheetRect(
      Color32[] pixels,
      int screenX,
      int screenTop,
      int width,
      int height,
      Color32 color)
  {
    for (int row = 0; row < height; row++)
    {
      for (int column = 0; column < width; column++)
        SetChampionSheetPixel(pixels, screenX + column, screenTop + row, color);
    }
  }

  private Color32 GetChampionSheetPixel(
      Color32[] pixels,
      int screenX,
      int screenY)
  {
    int index = ChampionSheetPixelIndex(screenX, screenY);
    if (index < 0)
      return new Color32(0, 0, 0, 255);
    return pixels[index];
  }

  private void SetChampionSheetPixel(
      Color32[] pixels,
      int screenX,
      int screenY,
      Color32 color)
  {
    int index = ChampionSheetPixelIndex(screenX, screenY);
    if (index >= 0)
      pixels[index] = color;
  }

  private int ChampionSheetPixelIndex(int screenX, int screenY)
  {
    if (screenX < 0 || screenX >= PreviewWidth
        || screenY < 0 || screenY >= PreviewHeight)
    {
      return -1;
    }

    int framebufferY = PreviewHeight - 1 - screenY;
    return framebufferY * PreviewWidth + screenX;
  }


  private Texture2D GetChampionsBackgroundTexture()
  {
    if (cachedChampionsBackgroundTexture != null
        && cachedChampionsBackgroundTexture.isReadable
        && cachedChampionsBackgroundTexture.width == 67
        && cachedChampionsBackgroundTexture.height == 29)
    {
      return cachedChampionsBackgroundTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? ChampionsBackgroundAssetPath
        : Path.Combine(projectRoot, ChampionsBackgroundAssetPath);
    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Champions_Background_67x29_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 67
        || readableCopy.height != 29)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionsBackgroundTexture = readableCopy;
    return cachedChampionsBackgroundTexture;
  }

  private Texture2D GetCharacterSheetTexture()
  {
    if (cachedCharacterSheetTexture != null
        && cachedCharacterSheetTexture.isReadable
        && cachedCharacterSheetTexture.width == DungeonViewportWidth
        && cachedCharacterSheetTexture.height == DungeonViewportHeight)
    {
      return cachedCharacterSheetTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? CharacterSheetAssetPath
        : Path.Combine(projectRoot, CharacterSheetAssetPath);
    if (!File.Exists(absolutePath))
    {
      LogMissingArtworkCyan(
          "Character Sheet ERROR: required asset not found at exact path: "
          + absolutePath);
      return null;
    }

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "CharacterSheet_224x136_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      Debug.LogError(
          "Character Sheet ERROR: failed to decode PNG at exact path: "
          + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    if (readableCopy.width != DungeonViewportWidth
        || readableCopy.height != DungeonViewportHeight)
    {
      LogMissingArtworkCyan(
          "Character Sheet ERROR: CharacterSheet_224x136.png must be exactly "
          + DungeonViewportWidth + "x" + DungeonViewportHeight
          + " but is " + readableCopy.width + "x" + readableCopy.height
          + ". Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedCharacterSheetTexture = readableCopy;
    return cachedCharacterSheetTexture;
  }

  private Texture2D GetChampionEyeMovedTexture()
  {
    if (cachedChampionEyeMovedTexture != null
        && cachedChampionEyeMovedTexture.isReadable
        && cachedChampionEyeMovedTexture.width == 16
        && cachedChampionEyeMovedTexture.height == 16)
    {
      return cachedChampionEyeMovedTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionEyeMovedAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionEyeMovedAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Eye_moved_16x16_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 16
        || readableCopy.height != 16)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionEyeMovedAssetFileName
          + " must be exactly 16x16. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionEyeMovedTexture = readableCopy;
    return cachedChampionEyeMovedTexture;
  }

  private Texture2D GetChampionEyeMiddleTexture()
  {
    if (cachedChampionEyeMiddleTexture != null
        && cachedChampionEyeMiddleTexture.isReadable
        && cachedChampionEyeMiddleTexture.width == 16
        && cachedChampionEyeMiddleTexture.height == 16)
    {
      return cachedChampionEyeMiddleTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionEyeMiddleAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionEyeMiddleAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Eye_middle_16x16_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 16
        || readableCopy.height != 16)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionEyeMiddleAssetFileName
          + " must be exactly 16x16. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionEyeMiddleTexture = readableCopy;
    return cachedChampionEyeMiddleTexture;
  }

  private void PaintChampionMovedEyeOverlay(Color32[] pixels)
  {
    if (!championEyeMoved
        || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    Texture2D texture = GetChampionEyeMovedTexture();
    if (texture == null)
      return;

    const int screenLeft = 12;
    const int screenTop = 46;
    const int width = 16;
    const int height = 16;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        // Strict 1:1 pixel copy. No scaling, resampling, reconstruction,
        // recolouring, or interpolation.
        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private void PaintChampionMiddleEyeOverlay(Color32[] pixels)
  {
    if (!championEyeMiddle
        || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    Texture2D texture = GetChampionEyeMiddleTexture();
    if (texture == null)
      return;

    const int screenLeft = 12;
    const int screenTop = 46;
    const int width = 16;
    const int height = 16;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private Texture2D GetChampionFoodLabelTexture()
  {
    if (cachedChampionFoodLabelTexture != null
        && cachedChampionFoodLabelTexture.isReadable
        && cachedChampionFoodLabelTexture.width == 48
        && cachedChampionFoodLabelTexture.height == 9)
    {
      return cachedChampionFoodLabelTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionFoodLabelAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionFoodLabelAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Food_Label_48x9_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 48
        || readableCopy.height != 9)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionFoodLabelAssetFileName
          + " must be exactly 48x9. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionFoodLabelTexture = readableCopy;
    return cachedChampionFoodLabelTexture;
  }

  private Texture2D GetChampionWaterLabelTexture()
  {
    if (cachedChampionWaterLabelTexture != null
        && cachedChampionWaterLabelTexture.isReadable
        && cachedChampionWaterLabelTexture.width == 48
        && cachedChampionWaterLabelTexture.height == 9)
    {
      return cachedChampionWaterLabelTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionWaterLabelAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionWaterLabelAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Water_Label_48x9_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 48
        || readableCopy.height != 9)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionWaterLabelAssetFileName
          + " must be exactly 48x9. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionWaterLabelTexture = readableCopy;
    return cachedChampionWaterLabelTexture;
  }

  // Four chewing poses from the original sprites: open, half, closed,
  // half, returning to the wide-open resting mouth.
  private void UpdateChampionEatAnimation()
  {
    if (championEatAnimationStarted < 0) return;
    double now = GameTime;
    if (!championSheetVisible || now - championEatAnimationStarted >= championEatAnimationDurationSeconds)
      championEatAnimationStarted = -1;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private Texture2D GetChampionEatingFrame(int index)
  {
    if (index < 0 || index >= championEatFrames.Length) return null;
    if (championEatFrames[index] != null) return championEatFrames[index];
    string[] names = { "Mouth_closed_16x16.png", "Mouth_half_16x16.png", "Mouth_open_16x16.png" };
    string assetPath = "Assets/Art/Interface/" + names[index];
    string projectRoot = System.IO.Directory.GetParent(Application.dataPath).FullName;
    string absolutePath = System.IO.Path.Combine(projectRoot, assetPath);
    if (!System.IO.File.Exists(absolutePath))
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: missing required asset " + assetPath);
      return null;
    }
    Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    texture.filterMode = FilterMode.Point;
    texture.wrapMode = TextureWrapMode.Clamp;
    texture.hideFlags = HideFlags.HideAndDontSave;
    if (!texture.LoadImage(System.IO.File.ReadAllBytes(absolutePath), false)
        || texture.width != 16 || texture.height != 16)
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: expected 16x16 PNG: " + assetPath);
      DestroyImmediate(texture);
      return null;
    }
    championEatFrames[index] = texture;
    return texture;
  }

  // The mouth sprite uses the same screen bounds as potion clicks.
  // Diagnostic slot 32 frame remains fixed at (52,45).
  private static int GetChampionMouthFrame(double elapsed, double duration)
  {
    int phase = (int)(elapsed * 4.0 / duration);
    return phase == 1 || phase == 3 ? 1 : phase == 2 ? 0 : 2;
  }

  private void PaintChampionEatingAnimation(Color32[] pixels)
  {
    if (!championSheetVisible || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    int frameIndex = 2; // Wide-open mouth is the resting frame.
    if (championEatAnimationStarted >= 0)
    {
      double elapsed = GameTime - championEatAnimationStarted;
      frameIndex = GetChampionMouthFrame(elapsed, championEatAnimationDurationSeconds);
    }

    Texture2D frame = GetChampionEatingFrame(frameIndex);
    if (frame == null)
      return; // GetChampionEatingFrame logs the missing/invalid asset.

    if (frame.width != ChampionMouthSize || frame.height != ChampionMouthSize)
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: frame must be exactly 16x16: "
          + frame.name);
      return;
    }

    Color32[] source = frame.GetPixels32();
    // PNG pixels are bottom-up; the screen's Y origin is top-left.
    for (int sourceY = 0; sourceY < ChampionMouthSize; sourceY++)
    {
      int screenY = ChampionMouthY + (ChampionMouthSize - 1 - sourceY);
      int destinationRow = (PreviewHeight - 1 - screenY) * PreviewWidth;
      int sourceRow = sourceY * ChampionMouthSize;
      for (int sourceX = 0; sourceX < ChampionMouthSize; sourceX++)
      {
        Color32 colour = source[sourceRow + sourceX];
        if (colour.a == 0)
          continue;
        pixels[destinationRow + ChampionMouthX + sourceX] = colour;
      }
    }
  }

  // DOS PC 3.4 (owner 2026-12-28), read from FIRES and layout resource 696:
  // the bar is (value + 1024) of 3072, in ten-thousandths, of the 95 px zone.
  private static int DosFoodWaterBarWidth(int value)
  {
    int parts = Mathf.Clamp((value + 1024) * 10000 / 3072, 0, 10000);
    return 95 * parts / 10000;
  }

  // Red below -512, yellow below 0, otherwise the bar's own colour.
  private static Color32 DosFoodWaterBarColour(int value, Color32 normal) =>
      value < -512 ? new Color32(255, 0, 0, 255)
      : value < 0 ? new Color32(255, 255, 0, 255) : normal;

  private void PaintChampionFoodWaterPanel(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    // Left frame line 5 px left, right edge unchanged (owner 2026-12-23).
    const int panelX = 99;
    const int panelY = 85;
    const int panelWidth = 120;
    const int panelHeight = 73;

    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 border = new Color32(109, 109, 109, 255);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, panelHeight, panel);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY + panelHeight - 1, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY, 1, panelHeight, border);
    FillChampionSheetRect(pixels, panelX + panelWidth - 1, panelY, 1, panelHeight, border);

    // Poison bar width. FOOD and WATER use DosFoodWaterBarWidth.
    const int fullBarWidth = 78;
    const int barHeight = 6;
    const int shadowHeight = 2;

    Color32 foodColour = new Color32(146, 73, 0, 255);
    Color32 waterColour = new Color32(0, 0, 255, 255);
    Color32 shadowColour = new Color32(0, 0, 0, 255);

    // Positions as DOS (owner 2026-12-28): each bar over an equally large black
    // shadow, 2 px right and 2 px down.
    int currentFood = GetOrInitializeChampionFood(championSheetName);
    foodColour = DosFoodWaterBarColour(currentFood, foodColour);
    int foodFillWidth = DosFoodWaterBarWidth(currentFood);
    FillChampionSheetRect(pixels, 115, 104, foodFillWidth, barHeight, shadowColour);
    FillChampionSheetRect(pixels, 113, 102, foodFillWidth, barHeight, foodColour);

    // WATER: independently tracked value; shadow follows its fill width.
    int currentWater = GetChampionWater(championSheetName);
    waterColour = DosFoodWaterBarColour(currentWater, waterColour);
    int waterFillWidth = DosFoodWaterBarWidth(currentWater);
    FillChampionSheetRect(pixels, 115, 127, waterFillWidth, barHeight, shadowColour);
    FillChampionSheetRect(pixels, 113, 125, waterFillWidth, barHeight, waterColour);

    // The FOOD and WATER captions remain the original 48x9 PNGs placed
    // pixel-exact at their calibrated screen coordinates.
    Texture2D foodTexture = GetChampionFoodLabelTexture();
    Texture2D waterTexture = GetChampionWaterLabelTexture();
    if (foodTexture != null)
      PaintChampionSheetOverlayTexture(pixels, foodTexture, 112, 93, foodTexture.width, foodTexture.height);
    if (waterTexture != null)
      PaintChampionSheetOverlayTexture(pixels, waterTexture, 112, 116, waterTexture.width, waterTexture.height);

    if (previewPoisonedChampions.Contains(championSheetName))
    {
      const string poisonLabelPath = "Assets/Art/Interface/Poisoned_label_96x15.png";
      Texture2D poisonLabel = AssetDatabase.LoadAssetAtPath<Texture2D>(poisonLabelPath);
      if (poisonLabel == null || !poisonLabel.isReadable || poisonLabel.width != 96 || poisonLabel.height != 15)
        LogMissingArtworkCyan("Champion Sheet ERROR: expected a readable 96x15 asset at " + poisonLabelPath);
      else
        PaintChampionSheetOverlayTexture(pixels, poisonLabel, 105, 131, 96, 15);
      // Poison bar (owner 2026-12-12): remaining strength, full at 128.
      // Colour not confirmed against DOS.
      int poisonFillWidth = Mathf.CeilToInt(fullBarWidth * Mathf.Clamp01(
          (float)GetPreviewPoisonStrength(championSheetName) / PreviewPoisonFullBar));
      FillChampionSheetRect(pixels, 111, 147, poisonFillWidth, barHeight, new Color32(0, 146, 0, 255));
      FillChampionSheetRect(pixels, 111, 153, poisonFillWidth, shadowHeight, shadowColour);
    }
  }

  private void PaintChampionSheetOverlayTexture(
      Color32[] pixels,
      Texture2D texture,
      int screenLeft,
      int screenTop,
      int width,
      int height)
  {
    if (pixels == null
        || texture == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    // Strict 1:1 pixel placement. Do not scale, resample, reconstruct,
    // recolour, or alpha-blend these overlay PNGs. Every visible source
    // pixel is copied verbatim from the PNG into the 320x200 buffer.
    Color32[] source = texture.GetPixels32();
    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private Texture2D GetResurrectReincarnateTexture()
  {
    if (cachedResurrectReincarnateTexture != null
        && cachedResurrectReincarnateTexture.isReadable
        && cachedResurrectReincarnateTexture.width == 116
        && cachedResurrectReincarnateTexture.height == 73)
    {
      return cachedResurrectReincarnateTexture;
    }

    // The artwork may be organised anywhere below Assets. Resolve it by its
    // unique filename so moving interface art between Assets subfolders does
    // not break the Champion Mirror click screen.
    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ResurrectReincarnateAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ResurrectReincarnateAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Resurrect_Reincarnate_116x73_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 116
        || readableCopy.height != 73)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ResurrectReincarnateAssetFileName
          + " must be exactly 116x73. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedResurrectReincarnateTexture = readableCopy;
    return cachedResurrectReincarnateTexture;
  }

  private string GetPreviewChampionDisplayName(string originalName)
  {
    string key = NormalizeChampionAssetKey(originalName);
    return resurrectedChampionNames.Contains(key)
        ? EditorPrefs.GetString(PrefsReincarnatedNamePrefix + key, originalName)
        : originalName;
  }

  private void PaintResurrectReincarnateOverlay(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    Texture2D texture = GetResurrectReincarnateTexture();
    if (texture == null)
      return;

    const int screenLeft = 103;
    const int screenTop = 85;
    const int width = 116;
    const int height = 73;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        // Pixel-exact 1:1 placement. Do not scale, resample, recolour,
        // reconstruct, or alpha-blend the artwork. Every visible source
        // pixel is copied verbatim from the PNG into the 320x200 buffer.
        int destinationIndex = destinationRow + screenX;
        pixels[destinationIndex] = sourcePixel;
      }
    }
  }

  private Texture2D GetChampionInventoryTexture()
  {
    if (cachedChampionInventoryTexture != null
        && cachedChampionInventoryTexture.isReadable
        && cachedChampionInventoryTexture.width == 224
        && cachedChampionInventoryTexture.height == 136)
    {
      return cachedChampionInventoryTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? ChampionInventoryAssetPath
        : Path.Combine(projectRoot, ChampionInventoryAssetPath);
    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionInventory_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 224
        || readableCopy.height != 136)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionInventoryTexture = readableCopy;
    return cachedChampionInventoryTexture;
  }

  private void CopyInventoryRect(
      Color32[] pixels,
      Color32[] inventory,
      int inventoryWidth,
      int localX,
      int localY,
      int width,
      int height)
  {
    int inventoryHeight = 136;
    for (int row = 0; row < height; row++)
    {
      int sourceY = inventoryHeight - 1 - (localY + row);
      int screenY = ChampionSheetInventoryScreenTop + localY + row;
      for (int column = 0; column < width; column++)
      {
        int sourceIndex = sourceY * inventoryWidth + localX + column;
        if (sourceIndex < 0 || sourceIndex >= inventory.Length)
          continue;
        Color32 sourceColor = inventory[sourceIndex];
        // The blank inventory fill is flat grey. Keep the peach body
        // outline already on the sheet; the original (10,4) North empty
        // slots still show that silhouette.
        Color32 existing = GetChampionSheetPixel(
            pixels,
            localX + column,
            screenY);
        if (existing.r == 219 && existing.g == 146 && existing.b == 109
            && sourceColor.r == 73 && sourceColor.g == 73 && sourceColor.b == 73)
        {
          continue;
        }

        SetChampionSheetPixel(
            pixels,
            localX + column,
            screenY,
            sourceColor);
      }
    }
  }
}
