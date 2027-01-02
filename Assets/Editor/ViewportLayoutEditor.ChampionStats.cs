using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Champions;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Champion stats: load, mana, attributes, skills, ranks.

public partial class ViewportLayoutEditor
{
  private int GetChampionStaminaTenths(HeroDefinition hero)
  {
    return previewChampionStamina.TryGetValue(hero.Name, out int stamina)
        ? stamina : GetPreviewChampionMaximumStamina(hero);
  }

  // Tools > Raise Skills also raises health, stamina, mana and attributes.
  private const int RaisedValue = 999;
  private static bool previewRaisedValues; // set by Raise Skills and Revive

  private static int GetPreviewChampionMaximumStamina(HeroDefinition hero)
  {
    // Stamina is stored in tenths.
    return previewRaisedValues ? RaisedValue * 10 : DosRefMaximumStaminaTenths(hero);
  }

  // Current attribute above the champion's own value (Ku, Ros, Dane, Neta
  // potions). Not saved. Owner 2026-12-12: each boost drops 1 point every 60 s.

  private Dictionary<(string, PreviewAttribute), int> previewAttributeBonus
      => championState.AttributeBonus;

  private static int GetChampionBaseAttribute(HeroDefinition hero, PreviewAttribute attribute)
  {
    if (dosRefValues.TryGetValue(hero.Name, out DosRefValues dos)) return dos.Attribute[(int)attribute] + LevelGain(hero.Name, attribute);
    int gained = LevelGain(hero.Name, attribute);
    switch (attribute)
    {
      case PreviewAttribute.Strength: return hero.Attributes.Strength + gained;
      case PreviewAttribute.Dexterity: return hero.Attributes.Dexterity + gained;
      case PreviewAttribute.Wisdom: return hero.Attributes.Wisdom + gained;
      default: return hero.Attributes.Vitality + gained;
    }
  }

  private int GetPreviewChampionAttribute(HeroDefinition hero, PreviewAttribute attribute)
  {
    if (previewRaisedValues) return RaisedValue;
    int bonus = 0;
    previewAttributeBonus?.TryGetValue((hero.Name, attribute), out bonus);
    return GetChampionBaseAttribute(hero, attribute) + bonus
        + WornItemAttributeBonus(hero, attribute);
  }

  private int BoostPreviewChampionAttribute(HeroDefinition hero, PreviewAttribute attribute,
      int amount)
  {
    return championState.BoostAttribute(hero.Name, attribute,
        GetChampionBaseAttribute(hero, attribute), amount, previewGameTick);
  }

  private void ClearPreviewAttributeBoosts(string championName)
  {
    championState.ClearAttributeBoosts(championName);
  }

  private int GetChampionMaximumLoadTenths(HeroDefinition hero)
  {
    return ChampionRules.MaximumLoadTenths(
        GetPreviewChampionAttribute(hero, PreviewAttribute.Strength),
        GetChampionStaminaTenths(hero), GetPreviewChampionMaximumStamina(hero));
  }

  private static readonly Dictionary<string, string> WorldItemWeightNames =
      new Dictionary<string, string>
  {
    { "THEFIRESTAFFA", "The Firestaff" },
    { "THEFIRESTAFFB", "The Firestaff (Complete)" },
    { "DRAGONFANG", "The Inquisitor" },
    { "SERPENTSTAFF", "The Conduit" },
    { "TATTEREDPANTS", "Barbarian Hide" },
    { "TATTEREDSHIRT", "Robe (Body)" },
    { "ROBE", "Robe (Legs)" },
    { "FINEROBEA", "Fine Robe (Body)" },
    { "FINEROBEB", "Fine Robe (Legs)" },
    { "GHIBODY", "Ghi" },
    { "SARSHIELD", "Large Shield" },
    { "HELMOFRA", "Helm Of Lyte" },
    { "DRAGONHELM", "Helm Of Darc" },
    { "PLATEOFRA", "Plate Of Lyte" },
    { "DRAGONPLATE", "Plate Of Darc" },
    { "POLEYNOFRA", "Poleyn Of Lyte" },
    { "DRAGONPOLEYN", "Poleyn Of Darc" },
    { "GREAVEOFRA", "Greave Of Lyte" },
    { "DRAGONGREAVE", "Greave Of Darc" },
    { "SHIELDOFRA", "Shield Of Lyte" },
    { "DRAGONSHIELD", "Shield Of Darc" },
    { "COMPASS", "Compass (North)" },
    { "JEWELSYMAL", "Jewel Symal (Unequipped)" },
    { "ILLUMULET", "Illumulet (Lit)" },
    { "BONESOFHERO", "<Name>Bones" },
    { "SARCOIN", "Copper Coin" },
    { "GORCOIN", "Gold Coin" },
    { "SHANK", "Drumstick" },
    { "MAGICALBOXA", "Magical Box (Blue)" },
    { "MAGICALBOXB", "Magical Box (Green)" },
    { "GREENMAGICALBOX", "Magical Box (Green)" },
    { "CORBUM", "Corbamite" },
    { "WATERSKINEMPTY", "Waterskin" },
    { "WATERSKINFULL", "Waterskin" },
    { "CHEST", "Chest (Closed)" },
    { "CHESTOPEN", "Chest (Closed)" },
    { "CHESTOPENED", "Chest (Closed)" },
  };

  private int GetWorldItemLoadTenths(string name)
  {
    if (previewWorldItemWeights == null)
    {
      previewWorldItemWeights = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
      TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
          "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      var rows = asset != null ? JsonUtility.FromJson<PreviewItemWeightTable>(asset.text)?.items : null;
      if (rows != null)
      {
        foreach (var row in rows)
        {
          int weight = ChampionRules.WeightTenths(row.weight);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.name), weight);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.spriteKey), weight);
          if (row.variants != null)
            foreach (string variant in row.variants)
              previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(variant), weight);
        }
        // Weapons are also known without the state: "Staff Of Claws (Full)".
        foreach (var row in rows)
        {
          int bracket = row.category == "Weapon" ? row.name.IndexOf(" (", System.StringComparison.Ordinal) : -1;
          if (bracket > 0)
            previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.name.Substring(0, bracket)),
                ChampionRules.WeightTenths(row.weight));
        }
      }
    }
    if (IsChampionBones(name)) name = "Bones";
    // A torch is just "Torch" once picked up; the table lists it by state.
    if (NormalizeChampionAssetKey(name) == "TORCH") name = "Torch (Unlit)";
    if (previewWorldItemWeights.TryGetValue(NormalizeChampionAssetKey(name), out int result))
      return result;
    // Dungeon names listed under another name. Pairs follow the DOS item order;
    // the table's weights match FIRES_UNPACKED.EXE (checked 2026-12-25).
    string key = NormalizeChampionAssetKey(name);
    if (WorldItemWeightNames.TryGetValue(key, out string tableName))
      return previewWorldItemWeights.TryGetValue(NormalizeChampionAssetKey(tableName), out result)
          ? result : 0;
    // DOS: every filled potion and bomb weighs 0.3 kg, an empty flask 0.1 kg.
    if (key == "POTIONEMPTY" || key == "EMPTYPOTION") return 1;
    if (key.EndsWith("BOMB", System.StringComparison.Ordinal)
        || key.Contains("POTION") || key == "ANTIVENIN") return 3;
    tableName = ResolveChampionInventorySpriteKey(name);
    return previewWorldItemWeights.TryGetValue(NormalizeChampionAssetKey(tableName), out result)
        ? result : 0;
  }

  private int GetChampionCurrentLoadTenths(HeroDefinition hero) =>
      itemState.CurrentLoadTenths(hero, ChampionItemSourceKey, GetWorldItemLoadTenths,
          message => Debug.LogError(message))
      + (hero == null ? 0
          : itemState.ChestContentsLoadTenths(hero.Name, GetWorldItemLoadTenths));

  // Includes the bonus of the action hand item and of a worn Moonstone.
  private int GetPreviewChampionMaximumMana(HeroDefinition hero)
  {
    if (previewRaisedValues) return RaisedValue;
    int mana = PreviewSpellTestMana >= 0 ? PreviewSpellTestMana : DosRefBaseMana(hero);
    return mana
        + DM.Champions.ItemManaRules.ActionHandBonus(
            NormalizeChampionAssetKey(GetActionHandItemName(hero)))
        + DM.Champions.ItemManaRules.NeckBonus(
            NormalizeChampionAssetKey(GetActionHandItemName(hero, 5, 32))); // neck slot
  }

  // Tools > Raise HP, Alt+R (testing tool): sets each living champion's maximum
  // and current health to 999, the most the display can show (owner
  // 2026-12-13). Editor session only, like health.
  private const int RaisedHealth = 999;
  private readonly HashSet<string> previewRaisedHealth =
      new HashSet<string>(System.StringComparer.Ordinal);

  private int GetPreviewChampionMaximumHealth(HeroDefinition hero)
  {
    return previewRaisedValues || previewRaisedHealth.Contains(hero.Name)
        ? RaisedHealth : DosRefMaximumHealth(hero);
  }

  [MenuItem("Tools/Raise HP &r", false, 116)]
  private static void RaiseHealthMenu()
  {
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
      window.RaisePreviewPartyHealth();
  }

  private void RaisePreviewPartyHealth()
  {
    int raised = 0;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || GetPreviewChampionHealth(hero) <= 0) continue;
      previewRaisedHealth.Add(hero.Name);
      previewChampionHealth[hero.Name] = RaisedHealth;
      raised++;
    }
    Debug.Log("RAISE HP: " + raised + " champion(s) set to " + RaisedHealth + " health.");
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private int GetPreviewChampionHealth(HeroDefinition hero)
  {
    if (hero?.Resources == null) return 0;
    return previewChampionHealth.TryGetValue(hero.Name, out int health)
        ? Mathf.Clamp(health, 0, GetPreviewChampionMaximumHealth(hero))
        : GetPreviewChampionMaximumHealth(hero);
  }

  // HEAL (wand etc., owner rule 2026-12-10): heals only the champion who uses
  // it, turning his mana into health in steps until full health or no mana.
  // Each step: 2 mana, heals up to min(10, Priest level) (at least 1).
  // Step values from memory of the original code (ReDMCSB); verify in DOSBox.
  // Returns false (nothing spent) when already at full health or without mana.
  private bool HealChampionWithMana(HeroDefinition hero)
  {
    return HealChampionWithMana(hero, out _);
  }

  private bool HealChampionWithMana(HeroDefinition hero, out int healedSteps)
  {
    healedSteps = 0;
    if (hero?.Resources == null) return false;
    int maximum = GetPreviewChampionMaximumHealth(hero);
    int health = GetPreviewChampionHealth(hero);
    int mana = GetPreviewChampionMana(hero);
    int missing = maximum - health;
    if (missing <= 0 || mana <= 0) return false;
    int perStep = Mathf.Clamp(GetChampionSkillRank(hero.Skills?.Priest, 0), 1, 10);
    do
    {
      int step = Mathf.Min(missing, perStep);
      health += step;
      missing -= step;
      mana -= 2;
      healedSteps++;
    } while (mana > 0 && missing > 0);
    previewChampionHealth[hero.Name] = health;
    previewChampionMana[hero.Name] = Mathf.Max(0, mana);
    return true;
  }

  private void HurtPreviewParty()
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || GetPreviewChampionHealth(hero) <= 0) continue;
      previewChampionHealth[hero.Name] = 1;
      previewChampionStamina[hero.Name] = 10; // Stamina is stored in tenths.
      CurePreviewPoison(hero.Name); // pressing Hurt again does not stack
      PoisonPreviewChampion(hero.Name, PreviewPoisonFullBar);
    }
    PresentEditModePreviewToGameView();
    Repaint();
  }

  [MenuItem("Tools/Revive &e", false, 121)]
  private static void ReviveMenu()
  {
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
      window.ReviveDeadChampions();
  }

  // Same as the ViewEdit button: not while playing.
  [MenuItem("Tools/Revive &e", true)]
  private static bool CanReviveMenu() => !Application.isPlaying;

  // A missing entry means full. The dead keep their health of 0.
  private void RefillRaisedChampions()
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      if (GetPreviewChampionHealth(hero) > 0) previewChampionHealth.Remove(hero.Name);
      previewChampionStamina.Remove(hero.Name);
      previewChampionMana.Remove(hero.Name);
    }
  }

  // Testing tool: every champion gets health, stamina, mana and attributes 999,
  // full food and water, and loses all poison (earned experience stays); the
  // dead come back with their dropped items. Standing poison clouds are removed.
  private void ReviveDeadChampions()
  {
    // Owner 2026-12-13: everything except experience goes to 999. Skills and
    // ranks show what was really earned (ends the raised mastery).
    previewRaisedSkills = false;
    previewRaisedValues = true;
    spellMissiles?.RemoveAll(missile => missile.cloud);
    shownDamage?.Clear();
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      bool wasDead = GetPreviewChampionHealth(hero) <= 0;
      // A missing entry means full.
      previewChampionHealth.Remove(hero.Name);
      previewChampionStamina.Remove(hero.Name);
      previewChampionMana.Remove(hero.Name);
      championState.Food.Remove(hero.Name);
      championState.Water.Remove(hero.Name);
      ClearPreviewAttributeBoosts(hero.Name);
      CurePreviewPoison(hero.Name);
      if (wasDead) ReturnDeadChampionItems(hero);
    }
    RefreshEditModePreview();
    Repaint();
  }

  private void ShowRefillMenu()
  {
    var menu = new GenericMenu();
    void Add(string label, bool health, bool stamina, bool mana, bool poison) =>
        menu.AddItem(new GUIContent(label), false,
            () => RefillPreviewParty(health, stamina, mana, poison));
    Add("All", true, true, true, true);
    menu.AddSeparator(string.Empty);
    Add("Health", true, false, false, false);
    Add("Stamina", false, true, false, false);
    Add("Mana", false, false, true, false);
    Add("Cure Poison", false, false, false, true);
    menu.ShowAsContext();
  }

  // A missing entry means full, so removing it refills the value.
  private void RefillPreviewParty(bool health, bool stamina, bool mana, bool poison)
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      // Refilling health also brings a dead champion back (testing tool).
      if (hero?.Resources == null || (!health && GetPreviewChampionHealth(hero) <= 0)) continue;
      if (health) previewChampionHealth.Remove(hero.Name);
      if (stamina) previewChampionStamina.Remove(hero.Name);
      if (mana) previewChampionMana.Remove(hero.Name);
      if (poison) CurePreviewPoison(hero.Name);
      if (health && stamina && mana && poison) ClearPreviewAttributeBoosts(hero.Name);
    }
    PresentEditModePreviewToGameView();
    Repaint();
  }

  // Uses one charge of the item in the champion's action hand. The first use
  // starts from PreviewItemInitialCharges. Returns false when none are left.
  private bool TryUseActionHandItemCharge(HeroDefinition hero)
  {
    string key = NormalizeChampionAssetKey(GetActionHandItemName(hero));
    string id = GetHandItemInstanceId(hero);
    if (string.IsNullOrEmpty(id) || !PreviewItemInitialCharges.TryGetValue(key, out int initial))
      return false;
    int charges = previewItemCharges.TryGetValue(id, out int left) ? left : initial;
    if (charges <= 0) return false;
    previewItemCharges[id] = charges - 1;
    return true;
  }

  private int GetPreviewChampionMana(HeroDefinition hero)
  {
    if (previewChampionMana.TryGetValue(hero.Name, out int mana))
      return mana;
    return GetPreviewChampionMaximumMana(hero);
  }

  private void PaintChampionSheetStats(Color32[] pixels)
  {
    PaintChampionSheetName(pixels);
    ClearChampionSheetEquipment(pixels);
    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    PaintChampionSheetPortrait(pixels, hero);
    PaintChampionSheetEquipment(pixels, hero);
    PaintReceivedChampionEquipment(pixels, championSheetName);
    PaintChampionHeadSlotMarker(pixels, hero);
    PaintChampionEquipmentSlotMarker(pixels, hero, 5, 32, "Neck");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 45, "Torso");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 65, "Legs_both");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 85, "Feet_both");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetLeftHandX, ChampionSheetLeftHandY, "Hand_right");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetRightHandX, ChampionSheetRightHandY, "Hand_left");
    // Neck is at screen (5,65), distinct from the upper-right pouch.
    PaintChampionEquipmentSlotMarker(pixels, hero, 5, 72, "Pouch_side");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetRightHandX, 72, "Quiver");
    PaintChampionAutoHighlights(pixels, championSheetName);
    if (hero == null || hero.Resources == null || hero.Attributes == null)
      return;

    int health = GetPreviewChampionHealth(hero);
    int stamina = GetChampionStaminaTenths(hero) / 10;
    int mana = GetPreviewChampionMana(hero);
    // LOAD follows physical ownership, not the immutable starting template.
    // A removed/cursor/floor item weighs nothing for this champion; a received
    // item contributes its original weight exactly once to its new owner.
    int loadTenths = GetChampionCurrentLoadTenths(hero);

    int maxLoadTenths = GetChampionMaximumLoadTenths(hero);
    int maxLoadKilograms = maxLoadTenths / 10;
    Color32 loadInk = loadTenths > maxLoadTenths
        ? new Color32(255, 0, 0, 255)
        : loadTenths * 8 > maxLoadTenths * 5
            ? new Color32(255, 255, 0, 255)
            : new Color32(182, 182, 182, 255);

    string loadText =
        $"{loadTenths / 10,3}.{loadTenths % 10}/{maxLoadKilograms,3} KG";

    // CharacterSheet_224x136.png is intentionally transparent. Therefore the
    // complete status block is runtime UI and must be painted here rather than
    // expected to exist in the PNG. Clear the full text band first so stale
    // pixels from a previously selected champion can never survive.
    Color32 panel = new Color32(73, 73, 73, 255);
    FillChampionSheetRect(pixels, 0, 143, 224, 23, panel);

    Dictionary<char, Color32[]> statusGlyphs = BuildChampionSheetStatusGlyphs();
    DrawChampionSheetText(pixels, statusGlyphs, 4, 145, "HEALTH");
    DrawChampionSheetText(pixels, statusGlyphs, 4, 153, "STAMINA");
    DrawChampionSheetText(pixels, statusGlyphs, 4, 161, "MANA");
    DrawChampionSheetTextWithInk(pixels, statusGlyphs, 104, 161, "LOAD", loadInk);

    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 145, health, GetPreviewChampionMaximumHealth(hero));
    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 153, stamina, GetPreviewChampionMaximumStamina(hero) / 10);
    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 161, mana, GetPreviewChampionMaximumMana(hero));
    DrawChampionSheetTextWithInk(pixels, statusGlyphs, 148, 161, loadText, loadInk);
  }

  private bool TryBeginPreviewScrollReading(float x, float y)
  {
    if (!championSheetVisible || reincarnationNaming || !previewFloorPickupCompleted
        || previewHeldFloorItem?.type != "Scroll" || x < 12f || x >= 28f || y < 46f || y >= 62f)
      return false;

    previewReadingScrollText = DungeonOriginalItemLoader.ReadScrollText(previewHeldFloorItemId);
    if (!string.IsNullOrEmpty(previewReadingScrollText))
    {
      LearnPreviewSpellsFromScroll(previewReadingScrollText);
      championEyePressed = true;
      championEyeMoved = true;
      championEyeMiddle = false;
      championMouthPressed = false;
      PresentEditModePreviewToGameView();
      Repaint();
    }
    return true;
  }

  private void PaintPreviewReadingScroll(Color32[] pixels)
  {
    Texture2D panel = AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Interface/Font/Scroll_reading_panel_144x73.png");
    if (panel == null || !panel.isReadable || panel.width != 144 || panel.height != 73)
      return;
    Color32[] art = panel.GetPixels32();
    for (int y = 0; y < panel.height; y++)
      for (int x = 0; x < panel.width; x++)
      {
        Color32 pixel = art[(panel.height - 1 - y) * panel.width + x];
        if (pixel.r != 255 || pixel.g != 0 || pixel.b != 0)
          SetChampionSheetPixel(pixels, 80 + x, 85 + y, pixel);
      }
    Color32 ink = DungeonViewportLightPalettes[0][0];
    string[] lines = previewReadingScrollText.TrimEnd('\r', '\n').Split('\n');
    // DOS (CSBwin DisplayScroll): 7-pixel line pitch, the block centred vertically
    // and every line centred on its own. Positions match the DOS picture.
    int rowY = 122 - 7 * lines.Length / 2;
    foreach (string rawLine in lines)
    {
      string line = rawLine.Trim().ToUpperInvariant();
      int left = 164 - 3 * line.Length;
      for (int i = 0; i < line.Length; i++)
      {
        if (!ScrollGlyphs.TryGetValue(line[i], out byte[] rows)) continue;
        for (int y = 0; y < rows.Length; y++)
          for (int x = 0; x < 5; x++)
            if ((rows[y] & (16 >> x)) != 0)
              SetChampionSheetPixel(pixels, left + i * 6 + x, rowY + y, ink);
      }
      rowY += 7;
    }
  }

  // Scroll lettering: 5x6 rows, bit 4 = left pixel. A C E F G H I K L M N O R T U V
  // were read from the owner's DOS picture; the rest are drawn to match.
  private static readonly Dictionary<char, byte[]> ScrollGlyphs = new Dictionary<char, byte[]>
  {
    { 'A', new byte[] { 30, 13, 15, 25, 25, 0 } },
    { 'C', new byte[] { 15, 20, 24, 31, 15, 0 } },
    { 'E', new byte[] { 15, 28, 27, 28, 15, 0 } },
    { 'F', new byte[] { 31, 12, 15, 6, 6, 12 } },
    { 'G', new byte[] { 14, 24, 27, 29, 14, 0 } },
    { 'H', new byte[] { 25, 27, 31, 27, 19, 0 } },
    { 'I', new byte[] { 31, 6, 6, 12, 31, 0 } },
    { 'K', new byte[] { 25, 30, 28, 30, 27, 0 } },
    { 'L', new byte[] { 12, 12, 12, 24, 31, 0 } },
    { 'M', new byte[] { 17, 27, 29, 25, 25, 16 } },
    { 'N', new byte[] { 25, 13, 13, 11, 17, 0 } },
    { 'O', new byte[] { 14, 25, 25, 31, 14, 0 } },
    { 'R', new byte[] { 30, 13, 14, 11, 17, 0 } },
    { 'T', new byte[] { 31, 4, 12, 14, 7, 0 } },
    { 'U', new byte[] { 25, 13, 13, 13, 6, 0 } },
    { 'V', new byte[] { 25, 13, 13, 14, 4, 0 } },
    { 'B', new byte[] { 30, 13, 14, 13, 30, 0 } },
    { 'D', new byte[] { 30, 13, 13, 13, 30, 0 } },
    { 'J', new byte[] { 7, 3, 3, 19, 14, 0 } },
    { 'P', new byte[] { 30, 13, 14, 12, 28, 0 } },
    { 'Q', new byte[] { 14, 25, 25, 27, 15, 1 } },
    { 'S', new byte[] { 15, 24, 14, 3, 30, 0 } },
    { 'W', new byte[] { 25, 25, 27, 29, 17, 0 } },
    { 'X', new byte[] { 25, 14, 6, 14, 19, 0 } },
    { 'Y', new byte[] { 25, 13, 6, 6, 6, 12 } },
    { 'Z', new byte[] { 31, 2, 6, 12, 31, 0 } },
    { '0', new byte[] { 14, 25, 25, 25, 14, 0 } },
    { '1', new byte[] { 6, 14, 6, 6, 15, 0 } },
    { '2', new byte[] { 30, 3, 14, 24, 31, 0 } },
    { '3', new byte[] { 30, 3, 14, 3, 30, 0 } },
    { '4', new byte[] { 25, 25, 31, 3, 3, 0 } },
    { '5', new byte[] { 31, 24, 30, 3, 30, 0 } },
    { '6', new byte[] { 14, 24, 30, 25, 14, 0 } },
    { '7', new byte[] { 31, 3, 6, 12, 12, 0 } },
    { '8', new byte[] { 14, 25, 14, 25, 14, 0 } },
    { '9', new byte[] { 14, 25, 15, 3, 14, 0 } },
    { '.', new byte[] { 0, 0, 0, 12, 12, 0 } },
    { ',', new byte[] { 0, 0, 0, 12, 12, 8 } },
    { '\'', new byte[] { 6, 4, 0, 0, 0, 0 } },
    { '"', new byte[] { 27, 18, 0, 0, 0, 0 } },
    { '!', new byte[] { 6, 6, 6, 0, 6, 0 } },
    { '?', new byte[] { 30, 3, 6, 0, 6, 0 } },
    { '-', new byte[] { 0, 0, 14, 0, 0, 0 } },
    { ':', new byte[] { 0, 12, 0, 12, 0, 0 } },
  };

  private void PaintChampionEyeStatsPanel(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    if (hero == null || hero.Attributes == null)
      return;

    // Same 120x73 screen rectangle as the food/water panel (owner 2026-12-23).
    // Coordinates are screen-top based, matching the original 320x200 view.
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

    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();

    // The original eye panel prints the champion's non-zero class ranks first.
    // The four stored hidden-skill levels contribute starting experience;
    // visible class ranks are derived from their total, as in DOS DM.
    // Match the original 7-pixel line spacing; the final attribute stays
    // inside the panel so LOAD remains unobstructed below its border.
    int rankY = 87;
    int ranksDrawn = 0;
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Fighter : null,
        "FIGHTER", rankY + ranksDrawn * 7, GetChampionEarnedClassExperience(hero.Name, "FIGHTER"));
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Ninja : null,
        "NINJA", rankY + ranksDrawn * 7, GetChampionEarnedClassExperience(hero.Name, "NINJA"));
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Priest : null,
        "PRIEST", rankY + ranksDrawn * 7, GetChampionEarnedClassExperience(hero.Name, "PRIEST"));
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Wizard : null,
        "WIZARD", rankY + ranksDrawn * 7, GetChampionEarnedClassExperience(hero.Name, "WIZARD"));

    // Attribute block. Current and maximum are identical for the initial
    // champion definitions; later gameplay can replace either side with live
    // values without changing the layout.
    const int labelX = 105;
    const int valueX = 171;
    int statY = ranksDrawn <= 2 ? 110 : 110 + (ranksDrawn - 2) * 3;
    string[] attributeLabels = { "STRENGTH", "DEXTERITY", "WISDOM", "VITALITY" };
    for (int row = 0; row < attributeLabels.Length; row++)
    {
      var attribute = (PreviewAttribute)row;
      int current = GetPreviewChampionAttribute(hero, attribute);
      int normal = previewRaisedValues ? RaisedValue : GetChampionBaseAttribute(hero, attribute);
      // A worn item raises the maximum by the same amount (owner 2026-12-31).
      int worn = previewRaisedValues ? 0 : WornItemAttributeBonus(hero, attribute);
      normal = LevelUpShownNormal(hero, row, normal) + worn;
      DrawChampionAttributeLine(pixels, glyphs, attributeLabels[row], current, normal,
          labelX, valueX, statY + row * 7);
      // Boosted value in green, as in DOS. A worn item's bonus is green only
      // for a while after it is put on (owner 2026-12-31).
      // A newly worn item shows both numbers green, a boost only the first.
      bool newlyWorn = worn > 0 && IsWornItemBonusNew(hero);
      if (current > normal || newlyWorn)
        DrawChampionSheetTextWithInk(pixels, glyphs, valueX, statY + row * 7,
            newlyWorn ? $"{current,3}/{normal,3}" : $"{current,3}",
            new Color32(0, 255, 0, 255));
    }
    string[] resistanceLabels = { "ANTI-MAGIC", "ANTI-FIRE" };
    for (int row = 0; row < resistanceLabels.Length; row++)
    {
      int current = previewRaisedValues ? RaisedValue
          : row == 0 ? DosRefAntiMagic(hero) : DosRefAntiFire(hero);
      int normal = LevelUpShownNormal(hero, 4 + row, current);
      int top = statY + 28 + row * 7;
      DrawChampionAttributeLine(pixels, glyphs, resistanceLabels[row], current, normal,
          labelX, valueX, top);
      if (current > normal)
        DrawChampionSheetTextWithInk(pixels, glyphs, valueX, top,
            $"{current,3}", new Color32(0, 255, 0, 255));
    }
  }

  private int DrawChampionRankLine(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int[] levels,
      string className,
      int screenTop,
      int earnedExperience = 0)
  {
    int level = GetChampionSkillRank(levels, earnedExperience);
    if (className == "WIZARD" && previewWizardLevel >= 0) level = previewWizardLevel; // Tools > Wizard
    if (level <= 0)
      return 0;

    string rankText = GetChampionRankName(level) + " " + className;
    DrawChampionSheetText(pixels, glyphs, 105, screenTop, rankText);
    return 1;
  }

  private static int GetChampionSkillRank(int[] levels, int earnedExperience)
  {
    // Tools > Raise Skills: show the raised rank on the champion sheet.
    return previewRaisedSkills ? RaisedSkillMastery
        : ChampionRules.SkillRank(levels, earnedExperience);
  }

  private static string ChampionThrowingExperienceKey(string name)
  {
    return "ViewportLayoutEditor.ThrowingExperience." + NormalizeChampionAssetKey(name);
  }

  private void AwardPartyLeaderThrowingExperience(string itemType)
  {
    AwardThrowingExperience(partyLeaderIndex, itemType, fromActionMenu: false);
  }

  // Throwing experience goes to the champion who threw: the party leader for
  // a throw from the cursor, the acting champion for the action menu THROW
  // (owner rule 2026-12-10). The level-up message uses that champion's colour.
  // Amount (CSBwin Mouse.cpp ThrowByCharacter, skill 10 Throw): 8; a weapon
  // +4, and a weapon of class <= 12 also + kinetic energy / 4. The action menu
  // THROW adds the action table grant 5 (Attack.cpp, experienceForAttacking[42]).
  // Weapon class and kinetic energy: DungeonMasterItems-with-slot-rules.json,
  // identical to the DOS 3.4 weapon table (FIRES_UNPACKED.EXE offset 162776).
  private void AwardThrowingExperience(int partySlot, string itemType, bool fromActionMenu)
  {
    // The ZOKATHRA spell is not in the item table: throwing it earns nothing.
    if (ItemSlotRules.IsNeverStorable(itemType)) return;
    if (!TryGetPreviewItemThrowInfo(itemType, out bool isWeapon, out int itemClass, out int kineticEnergy))
    {
      Debug.LogError("Throw experience: no item data for '" + itemType + "'; no experience awarded.");
      return;
    }
    int experienceAward = 8;
    if (isWeapon)
    {
      experienceAward += 4;
      if (itemClass <= 12)
        experienceAward += kineticEnergy / 4;
    }
    if (fromActionMenu)
      experienceAward += 5;
    // DOS ThrowByCharacter: the Throw skill (10) and with it the Ninja class.
    AwardChampionSkillExperience(partySlot, 10, experienceAward);
  }

  // Category, weapon class and kinetic energy per item name (name, sprite key,
  // variants, and the name without a "(...)" state suffix such as "Torch (Lit)").
  private bool TryGetPreviewItemThrowInfo(string itemType, out bool isWeapon,
      out int itemClass, out int kineticEnergy)
  {
    if (previewItemThrowInfo == null)
    {
      previewItemThrowInfo = new Dictionary<string, (bool, int, int)>(System.StringComparer.OrdinalIgnoreCase);
      TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
          "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      var rows = asset != null ? JsonUtility.FromJson<PreviewItemWeightTable>(asset.text)?.items : null;
      if (rows == null)
        Debug.LogError("Throw experience: could not read Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      else
        foreach (var row in rows)
        {
          bool weapon = row.category == "Weapon";
          var info = (weapon, weapon && row.weapon != null ? row.weapon.itemClass : 0,
              weapon && row.weapon != null ? row.weapon.kineticEnergy : 0);
          var names = new List<string> { row.name, row.spriteKey };
          if (row.variants != null) names.AddRange(row.variants);
          foreach (string name in names)
          {
            if (string.IsNullOrEmpty(name)) continue;
            previewItemThrowInfo.TryAdd(NormalizeChampionAssetKey(name), info);
            int bracket = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (bracket > 0)
              previewItemThrowInfo.TryAdd(NormalizeChampionAssetKey(name.Substring(0, bracket)), info);
          }
        }
    }
    if (IsChampionBones(itemType)) itemType = "Bones"; // "Wuuf Bones" and the like
    // The game calls it "Potion Empty", the item table "Empty Flask".
    if (NormalizeChampionAssetKey(itemType) == "POTIONEMPTY") itemType = "Empty Flask";
    isWeapon = false; itemClass = 0; kineticEnergy = 0;
    if (string.IsNullOrEmpty(itemType)
        || !previewItemThrowInfo.TryGetValue(NormalizeChampionAssetKey(itemType), out var found))
      return false;
    (isWeapon, itemClass, kineticEnergy) = found;
    return true;
  }

  // Earned class experience per champion (EditorPrefs). NINJA keeps the
  // former throwing-experience key so existing Ninja XP is not lost.
  private static string ChampionClassExperienceKey(string name, string className)
  {
    if (className == "NINJA") return ChampionThrowingExperienceKey(name);
    return "ViewportLayoutEditor.ClassExperience." + className + "." + NormalizeChampionAssetKey(name);
  }

  private static int GetChampionEarnedClassExperience(string name, string className)
  {
    return EditorPrefs.GetInt(ChampionClassExperienceKey(name, className), 0);
  }

  private static void DeleteChampionEarnedClassExperience(string name)
  {
    foreach (string className in new[] { "FIGHTER", "NINJA", "PRIEST", "WIZARD" })
      EditorPrefs.DeleteKey(ChampionClassExperienceKey(name, className));
    DeleteChampionSkillExperience(name);
    DeleteLevelGains(name);
  }

  // DOS: an action adds its experience to one skill and to that skill's class
  // (major skill); a higher class rank shows "<NAME> JUST GAINED A <CLASS> LEVEL"
  // in the champion's colour. Only the champion in partySlot gains anything.
  private void AwardChampionClassExperience(int partySlot, string className, int amount)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(partySlot);
    if (hero == null || amount <= 0) return;
    int[] levels;
    switch (className)
    {
      case "FIGHTER": levels = hero.Skills?.Fighter; break;
      case "NINJA": levels = hero.Skills?.Ninja; break;
      case "PRIEST": levels = hero.Skills?.Priest; break;
      case "WIZARD": levels = hero.Skills?.Wizard; break;
      default: Debug.LogError("Class experience: unknown class '" + className + "'"); return;
    }
    string key = ChampionClassExperienceKey(hero.Name, className);
    int previousExperience = EditorPrefs.GetInt(key, 0);
    int earnedExperience = previousExperience + amount;
    EditorPrefs.SetInt(key, earnedExperience);
    StartSkillPulse(hero.Name, className);
    if (GetChampionSkillRank(levels, earnedExperience) > GetChampionSkillRank(levels, previousExperience))
    {
      ApplyLevelUpGains(hero, System.Array.IndexOf(OverviewClasses, className),
          GetChampionSkillRank(levels, earnedExperience));
      ShowDosMessageAreaLine(GetPreviewChampionDisplayName(hero.Name).ToUpperInvariant()
          + " JUST GAINED A " + className + " LEVEL", GetDosChampionColor(partySlot));
      StartLevelUpFrame(hero.Name, GetDosChampionColor(partySlot));
      StartSkillPulse(hero.Name, className, LevelUpFrameSeconds);
    }
  }

  // DOS action experience (graphic 0x230 experienceForAttacking + SkillNumber,
  // Research_Results/07_Combat_Mechanics.md). Table values; the DOS modifiers
  // are applied in AwardChampionSkillExperience. THROW is awarded by
  // AwardThrowingExperience.
  private void AwardPreviewActionExperience(int partySlot, string action, int healedSteps = 0)
  {
    if (action == "HEAL")
    {
      // DOS Heal case: 2, plus 2 per healed chunk; 0 when nothing was healed.
      if (healedSteps > 0)
        AwardChampionSkillExperience(partySlot, PreviewActionSkill[action], 2 + 2 * healedSteps);
      return;
    }
    if (PreviewActionExperience.TryGetValue(action, out (string className, int amount) grant))
      // DOS: the hidden skill and its class both gain (unlocks further actions).
      AwardChampionSkillExperience(partySlot, PreviewActionSkill[action], grant.amount);
  }

  private static string GetChampionRankName(int level)
  {
    return ChampionRules.RankName(level);
  }

  private void DrawChampionAttributeLine(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      string label,
      int current,
      int maximum,
      int labelX,
      int valueX,
      int screenTop)
  {
    DrawChampionSheetText(pixels, glyphs, labelX, screenTop, label);
    DrawChampionStatNumbers(pixels, glyphs, valueX, screenTop, current, maximum);
  }

  private void DrawChampionStatNumbers(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int x,
      int y,
      int current,
      int maximum)
  {
    DrawChampionSheetText(pixels, glyphs, x, y, $"{current,3}/{maximum,3}");
  }
}
