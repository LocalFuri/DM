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

// Part of ViewportLayoutEditor (partial class). Champion stats: load, mana, attributes, skills, ranks.

public partial class ViewportLayoutEditor
{
  private int GetChampionStaminaTenths(HeroDefinition hero)
  {
    return previewChampionStamina.TryGetValue(hero.Name, out int stamina)
        ? stamina : hero.Resources.Stamina;
  }

  // Current attribute above the champion's own value (Ku, Ros, Dane, Neta
  // potions). Not saved. Owner 2026-12-12: each boost drops 1 point every 60 s.
  private enum PreviewAttribute { Strength, Dexterity, Wisdom, Vitality }
  private const int PreviewAttributeDropTicks = 360; // 60 s at 6 ticks per second

  [System.NonSerialized] private Dictionary<(string, PreviewAttribute), int> previewAttributeBonus;

  private static int GetChampionBaseAttribute(HeroDefinition hero, PreviewAttribute attribute)
  {
    switch (attribute)
    {
      case PreviewAttribute.Strength: return hero.Attributes.Strength;
      case PreviewAttribute.Dexterity: return hero.Attributes.Dexterity;
      case PreviewAttribute.Wisdom: return hero.Attributes.Wisdom;
      default: return hero.Attributes.Vitality;
    }
  }

  private int GetPreviewChampionAttribute(HeroDefinition hero, PreviewAttribute attribute)
  {
    int bonus = 0;
    previewAttributeBonus?.TryGetValue((hero.Name, attribute), out bonus);
    return GetChampionBaseAttribute(hero, attribute) + bonus;
  }

  // CSBwin AdjustCurrentAttribute (increase): smaller above 120, limit 170.
  private int BoostPreviewChampionAttribute(HeroDefinition hero, PreviewAttribute attribute,
      int amount)
  {
    int current = GetPreviewChampionAttribute(hero, attribute);
    if (current > 120)
    {
      amount /= 2;
      if (current > 150) amount /= 2;
      amount++;
    }
    current += Mathf.Min(170 - current, amount);
    previewAttributeBonus ??= new Dictionary<(string, PreviewAttribute), int>();
    var key = (hero.Name, attribute);
    bool running = previewAttributeBonus.ContainsKey(key); // one drop timer per boost
    previewAttributeBonus[key] = current - GetChampionBaseAttribute(hero, attribute);
    if (!running) AddPreviewAttributeTimer(hero.Name, attribute);
    return current;
  }

  private void AddPreviewAttributeTimer(string championName, PreviewAttribute attribute)
  {
    AddPreviewSpellTimer(PreviewSpellTimerKind.AttributeBoost, (int)attribute,
        PreviewAttributeDropTicks);
    previewSpellTimers[previewSpellTimers.Count - 1].champion = championName;
  }

  private void DropPreviewAttributeBoost(string championName, PreviewAttribute attribute)
  {
    var key = (championName, attribute);
    if (previewAttributeBonus == null || !previewAttributeBonus.TryGetValue(key, out int bonus))
      return;
    if (bonus > 1)
    {
      previewAttributeBonus[key] = bonus - 1;
      AddPreviewAttributeTimer(championName, attribute);
    }
    else previewAttributeBonus.Remove(key);
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void ClearPreviewAttributeBoosts(string championName)
  {
    foreach (PreviewAttribute attribute in System.Enum.GetValues(typeof(PreviewAttribute)))
      previewAttributeBonus?.Remove((championName, attribute));
    previewSpellTimers?.RemoveAll(timer =>
        timer.kind == PreviewSpellTimerKind.AttributeBoost && timer.champion == championName);
  }

  private int GetChampionMaximumLoadTenths(HeroDefinition hero)
  {
    int capacity = GetPreviewChampionAttribute(hero, PreviewAttribute.Strength) * 8 + 100;
    int halfStamina = hero.Resources.Stamina / 2;
    int stamina = GetChampionStaminaTenths(hero);
    if (stamina < halfStamina)
    {
      capacity /= 2;
      capacity += capacity * stamina / halfStamina;
    }
    return (capacity + 9) / 10 * 10;
  }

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
          int weight = Mathf.RoundToInt(row.weight * 10f);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.name), weight);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.spriteKey), weight);
          if (row.variants != null)
            foreach (string variant in row.variants)
              previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(variant), weight);
        }
      }
    }
    return previewWorldItemWeights.TryGetValue(NormalizeChampionAssetKey(name), out int result)
        ? result : 0;
  }

  private int GetChampionCurrentLoadTenths(HeroDefinition hero)
  {
    if (hero == null || hero.StartingItems == null) return 0;
    int total = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      HeroStartingItem item = hero.StartingItems[i];
      if (item == null || IsChampionItemRemoved(hero.Name, i)) continue;
      string sourceKey = ChampionItemSourceKey(hero.Name, i);
      if (previewChampionItemInstanceIds.TryGetValue(sourceKey, out string id))
      {
        if (!previewItemInstances.TryGetValue(id, out ItemInstance physical))
        {
          Debug.LogError("CHAMPION LOAD: Missing item instance " + id);
          continue;
        }
        if (physical.Location != "ChampionSlot"
            || !string.Equals(physical.OwnerChampion, hero.Name,
                System.StringComparison.OrdinalIgnoreCase)) continue;
      }
      // An untouched starting item may not yet have an ItemInstance; it is
      // still carried until an actual pickup/transfer removes it.
      int count = item.ChargeCount > 0 ? item.ChargeCount : 1;
      total += item.WeightTenths * count;
    }
    foreach (ChampionReceivedItem received in previewReceivedChampionItems.Values)
    {
      if (!string.Equals(received.ownerHero, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroDefinition source = HeroDatabase.GetByName(received.sourceHero);
      if (source == null || source.StartingItems == null
          || received.sourceIndex < 0
          || received.sourceIndex >= source.StartingItems.Count)
      {
        Debug.LogError("CHAMPION LOAD: Invalid transferred item source for " + hero.Name);
        continue;
      }
      string key = ChampionItemSourceKey(received.sourceHero, received.sourceIndex);
      if (!previewChampionItemInstanceIds.TryGetValue(key, out string id)
          || !previewItemInstances.TryGetValue(id, out ItemInstance physical))
      {
        Debug.LogError("CHAMPION LOAD: Missing transferred item instance " + key);
        continue;
      }
      if (physical.Location != "ChampionSlot"
          || !string.Equals(physical.OwnerChampion, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroStartingItem item = source.StartingItems[received.sourceIndex];
      if (item == null)
      {
        Debug.LogError("CHAMPION LOAD: Null transferred item " + key);
        continue;
      }
      int count = item.ChargeCount > 0 ? item.ChargeCount : 1;
      total += item.WeightTenths * count;
    }
    foreach (var item in previewWorldWeaponsInHands.Values)
      if (string.Equals(item.ownerHero, hero.Name, System.StringComparison.OrdinalIgnoreCase))
        total += GetWorldItemLoadTenths(item.originalFloor.type);
    return total;
  }

  private static int GetPreviewChampionMaximumMana(HeroDefinition hero)
  {
    return PreviewSpellTestMana >= 0 ? PreviewSpellTestMana : hero.Resources.Mana;
  }

  private int GetPreviewChampionHealth(HeroDefinition hero)
  {
    if (hero?.Resources == null) return 0;
    return previewChampionHealth.TryGetValue(hero.Name, out int health)
        ? Mathf.Clamp(health, 0, hero.Resources.Health) : hero.Resources.Health;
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
    int maximum = hero.Resources.Health;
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
      if (hero?.Resources == null || hero.Resources.Health <= 0) continue;
      previewChampionHealth[hero.Name] = 1;
      previewChampionStamina[hero.Name] = 10; // Stamina is stored in tenths.
      CurePreviewPoison(hero.Name); // pressing Hurt again does not stack
      PoisonPreviewChampion(hero.Name, PreviewPoisonFullBar);
    }
    PresentEditModePreviewToGameView();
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
      if (hero?.Resources == null || GetPreviewChampionHealth(hero) <= 0) continue;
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

    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 145, health, hero.Resources.Health);
    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 153, stamina, hero.Resources.Stamina / 10);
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
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 ink = DungeonViewportLightPalettes[0][0];
    int rowY = 91;
    foreach (string line in previewReadingScrollText.Split('\n'))
    {
      DrawChampionSheetTextWithInk(pixels, glyphs, 114, rowY,
          line.Trim(), ink, preserveBackground: true);
      rowY += 7;
      if (rowY > 152) break;
    }
  }

  private void PaintChampionEyeStatsPanel(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    if (hero == null || hero.Attributes == null)
      return;

    // Same 116x73 screen rectangle as the Resurrect/Reincarnate panel.
    // Coordinates are screen-top based, matching the original 320x200 view.
    const int panelX = 103;
    const int panelY = 85;
    const int panelWidth = 116;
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
      int normal = GetChampionBaseAttribute(hero, attribute);
      DrawChampionAttributeLine(pixels, glyphs, attributeLabels[row], current, normal,
          labelX, valueX, statY + row * 7);
      // Boosted value in green, as in DOS.
      if (current > normal)
        DrawChampionSheetTextWithInk(pixels, glyphs, valueX, statY + row * 7,
            $"{current,3}", new Color32(0, 255, 0, 255));
    }
    DrawChampionAttributeLine(pixels, glyphs, "ANTI-MAGIC", hero.Attributes.AntiMagic, hero.Attributes.AntiMagic, labelX, valueX, statY + 28);
    DrawChampionAttributeLine(pixels, glyphs, "ANTI-FIRE", hero.Attributes.AntiFire, hero.Attributes.AntiFire, labelX, valueX, statY + 35);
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
    if (level <= 0)
      return 0;

    string rankText = GetChampionRankName(level) + " " + className;
    DrawChampionSheetText(pixels, glyphs, 105, screenTop, rankText);
    return 1;
  }

  private static int GetChampionSkillRank(int[] levels, int earnedExperience)
  {
    // Original DOS Dungeon Master: the four stored values are hidden skill
    // levels, not the visible class rank. Convert each to starting experience
    // (0 -> 0 XP; n >= 1 -> 250 * 2^(n-1)), then sum all four.
    // Visible class ranks start at 500 XP and double at each rank.
    long experience = earnedExperience;
    if (levels != null)
    {
      for (int i = 0; i < levels.Length; i++)
      {
        int hiddenLevel = levels[i];
        if (hiddenLevel > 0)
          experience += 250L << (System.Math.Min(hiddenLevel, 15) - 1);
      }
    }

    int level = 0;
    for (long threshold = 500; experience >= threshold && level < 15; threshold *= 2)
      level++;

    return level;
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
    AwardChampionClassExperience(partySlot, "NINJA", experienceAward);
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
    if (GetChampionSkillRank(levels, earnedExperience) > GetChampionSkillRank(levels, previousExperience))
      ShowDosMessageAreaLine(GetPreviewChampionDisplayName(hero.Name).ToUpperInvariant()
          + " JUST GAINED A " + className + " LEVEL", GetDosChampionColor(partySlot));
  }

  // DOS action experience (graphic 0x230 experienceForAttacking + SkillNumber,
  // Research_Results/07_Combat_Mechanics.md). Flat table values only: the
  // AdjustSkills modifiers (no monster hit, recent monster attack, level
  // multiplier) are not applied yet. THROW is awarded by AwardThrowingExperience.
  private void AwardPreviewActionExperience(int partySlot, string action, int healedSteps = 0)
  {
    if (action == "HEAL")
    {
      // DOS Heal case: 2, plus 2 per healed chunk; 0 when nothing was healed.
      if (healedSteps > 0) AwardChampionClassExperience(partySlot, "PRIEST", 2 + 2 * healedSteps);
      return;
    }
    if (PreviewActionExperience.TryGetValue(action, out (string className, int amount) grant))
      AwardChampionClassExperience(partySlot, grant.className, grant.amount);
  }

  private static string GetChampionRankName(int level)
  {
    switch (level)
    {
      case 1: return "NEOPHYTE";
      case 2: return "NOVICE";
      case 3: return "APPRENTICE";
      case 4: return "JOURNEYMAN";
      case 5: return "CRAFTSMAN";
      case 6: return "ARTISAN";
      case 7: return "ADEPT";
      case 8: return "EXPERT";
      case 9: return "LO MASTER";
      case 10: return "UM MASTER";
      case 11: return "ON MASTER";
      case 12: return "EE MASTER";
      case 13: return "PAL MASTER";
      case 14: return "MON MASTER";
      default: return "ARCHMASTER";
    }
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
