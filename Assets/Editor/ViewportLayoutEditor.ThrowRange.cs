using System.Collections.Generic;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using PreviewAttribute = DM.Champions.ChampionAttribute;

// Part of ViewportLayoutEditor (partial class). Throw range and decay from the
// champion and the item, ported from CSBwin:
//   Character.cpp DetermineThrowingDistance (hand = weapon hand, index 1)
//   Mouse.cpp ThrowByCharacter (final range and decay passed to LaunchMissile)
//   Code11f52.cpp StaminaAdjustedAttribute
// Not modelled yet: wounded hand (halves the distance).

public partial class ViewportLayoutEditor
{
  private struct ThrowWeaponData { public bool isWeapon; public int itemClass, strength, kineticEnergy; }

  private static Dictionary<string, ThrowWeaponData> throwWeaponData;

  private static bool TryGetThrowWeaponData(string itemType, out ThrowWeaponData data)
  {
    if (throwWeaponData == null)
    {
      throwWeaponData = new Dictionary<string, ThrowWeaponData>(System.StringComparer.OrdinalIgnoreCase);
      TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
          "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      var rows = asset != null ? JsonUtility.FromJson<PreviewItemWeightTable>(asset.text)?.items : null;
      if (rows != null)
        foreach (var row in rows)
        {
          bool weapon = row.category == "Weapon" && row.weapon != null;
          var info = new ThrowWeaponData
          {
            isWeapon = weapon,
            itemClass = weapon ? row.weapon.itemClass : 0,
            strength = weapon ? row.weapon.strength : 0,
            kineticEnergy = weapon ? row.weapon.kineticEnergy : 0
          };
          var names = new List<string> { row.name, row.spriteKey };
          if (row.variants != null) names.AddRange(row.variants);
          foreach (string name in names)
          {
            if (string.IsNullOrEmpty(name)) continue;
            throwWeaponData.TryAdd(NormalizeChampionAssetKey(name), info);
            int bracket = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (bracket > 0)
              throwWeaponData.TryAdd(NormalizeChampionAssetKey(name.Substring(0, bracket)), info);
          }
        }
    }
    data = default;
    return !string.IsNullOrEmpty(itemType)
        && throwWeaponData.TryGetValue(NormalizeChampionAssetKey(itemType), out data);
  }

  // CSBwin StaminaAdjustedAttribute: below half stamina the value falls
  // linearly from full to half. Stamina and maximum use the same unit.
  private static int StaminaAdjustedValue(int baseValue, int stamina, int maxStamina)
  {
    int half = maxStamina / 2;
    if (stamina >= half || half <= 0) return baseValue;
    int low = baseValue / 2;
    return low + low * stamina / half;
  }

  // Sets item.remainingRange and item.decay for a throw by party slot
  // throwerSlot. Keeps the fixed test values if the champion is unknown.
  private void ApplyDosThrowRange(SuspendedThrownItem item, int throwerSlot)
  {
    HeroDefinition hero = throwerSlot < 0 ? null : GetResurrectedPartyChampion(throwerSlot);
    if (hero == null || item == null) return;

    int strength = GetPreviewChampionAttribute(hero, PreviewAttribute.Strength);
    int stamina = GetChampionStaminaTenths(hero);
    int maxStamina = GetPreviewChampionMaximumStamina(hero);
    int throwMastery = GetDosSkillMastery(hero, 10);
    int decay = Mathf.Max(5, 11 - throwMastery);

    if (ItemSlotRules.IsNeverStorable(item.itemType))
    {
      // Zokathra spell: not an item, keeps its fixed 11 steps.
      item.decay = decay;
      item.remainingRange = 11 * decay;
      return;
    }

    bool known = TryGetThrowWeaponData(item.itemType, out ThrowWeaponData w);
    int d7 = Random.Range(0, 16) + strength;
    int weight = GetWorldItemLoadTenths(item.itemType);
    int limit = GetChampionMaximumLoadTenths(hero) / 16;
    if (weight <= limit) d7 += weight - 12;
    else
    {
      int w2 = (limit - 12) / 2 + limit;
      if (weight <= w2) d7 += (weight - limit) / 2;
      else d7 -= 2 * (weight - w2);
    }
    int missileBonus = 1;
    if (known && w.isWeapon)
    {
      d7 += w.strength;
      int mastery = 0;
      if (w.itemClass == 0 || w.itemClass == 2) mastery = GetDosSkillMastery(hero, 4);
      if (w.itemClass != 0 && w.itemClass < 16) mastery += GetDosSkillMastery(hero, 10);
      if (w.itemClass >= 16 && w.itemClass < 112) mastery += GetDosSkillMastery(hero, 11);
      d7 += 2 * mastery;
      if (w.itemClass <= 12) missileBonus = w.kineticEnergy;
    }
    d7 = StaminaAdjustedValue(d7, stamina, maxStamina);
    int distance = Mathf.Clamp(d7 / 2, 0, 100);

    // ThrowByCharacter: add the missile bonus, then random and mastery terms.
    int range = distance + missileBonus;
    range = range + Random.Range(0, 16) + range / 2 + throwMastery;
    item.decay = decay;
    item.flightEnergy = range;
    item.strikePower = ThrownHitRules.StrikePower(throwMastery,
        count => Random.Range(0, count));

    // Owner table Assets/Data/ThrowRanges.json: measured DOS maximum in tiles
    // per item. Two flight stages per tile, decay per stage.
    if (TryGetThrowRangeCapTiles(item.itemType, out int maxTiles))
      range = Mathf.Min(range, maxTiles * 2 * decay);
    item.remainingRange = range;
  }

  [System.Serializable] private class ThrowRangeRow
  {
    public string item;
    public int maxTiles;          // 0 = use the formula
    public int[] flightWidths;    // optional: measured DOS sprite width per flight stage
    public int[] flightHeights;   // optional: matching heights
    public string landing;        // "stay" (default) or "vanish"
  }
  [System.Serializable] private class ThrowRangeTable { public ThrowRangeRow[] items; }

  // Items missing from the table keep the formula and default behaviour. Read on
  // every call so edits to the JSON apply without a recompile.
  private static bool TryGetThrowBehavior(string itemType, out ThrowRangeRow row)
  {
    row = null;
    if (string.IsNullOrEmpty(itemType)) return false;
    TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/ThrowRanges.json");
    ThrowRangeRow[] rows = asset != null ? JsonUtility.FromJson<ThrowRangeTable>(asset.text)?.items : null;
    if (rows == null) return false;
    string key = NormalizeChampionAssetKey(itemType);
    foreach (ThrowRangeRow candidate in rows)
      if (!string.IsNullOrEmpty(candidate.item)
          && NormalizeChampionAssetKey(candidate.item) == key)
      {
        row = candidate;
        return true;
      }
    return false;
  }

  private static bool TryGetThrowRangeCapTiles(string itemType, out int maxTiles)
  {
    maxTiles = 0;
    if (!TryGetThrowBehavior(itemType, out ThrowRangeRow row) || row.maxTiles <= 0) return false;
    maxTiles = row.maxTiles;
    return true;
  }

  private static bool ThrowLandingVanishes(string itemType)
  {
    return TryGetThrowBehavior(itemType, out ThrowRangeRow row)
        && string.Equals(row.landing, "vanish", System.StringComparison.OrdinalIgnoreCase);
  }
}
