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

// Part of ViewportLayoutEditor (partial class). Equipment slots, held item cursor, hands, quiver, auto-equip.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private static bool IsAutomaticAttackHandWeapon(string name)
  {
    // Explicit recognized weapons only. Armor, food, projectiles, tools and
    // unknown items must retain normal floor pickup behavior.
    switch (NormalizeChampionAssetKey(name))
    {
      case "BOW": case "SWORD": case "SAMURAISWORD": case "FALCHION":
      case "SABRE": case "AXE": case "CLUB": case "DAGGER":
      case "KNIFE": case "MACE": case "MORNINGSTAR": case "SLING":
      case "STAFF": case "QUARTERSTAFF": case "WAND":
      case "RAPIER": case "SHORTSWORD": case "LONGSWORD":
      case "BATTLEAXE": case "EXECUTIONER": case "FURY":
      case "DELTA": case "INQUISITOR": case "HARDCLEAVE":
        return true;
      default: return false;
    }
  }

  private bool TryGetWorldWeaponInHand(string hero, int x, int y,
      out WorldWeaponInHand weapon)
  {
    foreach (WorldWeaponInHand entry in previewWorldWeaponsInHands.Values)
      if (string.Equals(entry.ownerHero, hero,
              System.StringComparison.OrdinalIgnoreCase)
          && entry.slot.x == x && entry.slot.y == y)
      {
        weapon = entry;
        return true;
      }
    weapon = null;
    return false;
  }

  private bool IsChampionAttackHandEmpty(string name)
  {
    return IsChampionHandEmpty(name, ChampionSheetRightHandX, ChampionSheetRightHandY);
  }

  private bool IsChampionHandEmpty(string name, int x, int y)
  {
    HeroDefinition hero = HeroDatabase.GetByName(name);
    if (hero == null || hero.StartingItems == null) return false;
    return !GetOccupiedChampionSlots(hero).Contains(new Vector2Int(x, y));
  }

  // Every filled slot of a champion, whatever the item's origin. Ask here
  // instead of reading the item lists again (one list, step 1).
  private HashSet<Vector2Int> GetOccupiedChampionSlots(HeroDefinition hero) =>
      itemState.OccupiedSlots(hero.Name, GetDefaultStartingSlots(hero));

  // What is in one slot of a champion (one list, step 2).
  private SlotItem GetChampionSlotItem(HeroDefinition hero, int x, int y) =>
      itemState.ItemAt(hero.Name, new Vector2Int(x, y), GetDefaultStartingSlots(hero));

  // Where each starting item sits before the player moves it.
  private List<KeyValuePair<int, Vector2Int>> GetDefaultStartingSlots(HeroDefinition hero)
  {
    var startingSlots = new List<KeyValuePair<int, Vector2Int>>();
    if (hero.StartingItems == null) return startingSlots;
    bool hand = false, quiver = false;
    int arrow = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string name = GetChampionStartingItemName(hero.StartingItems[i]);
      if (string.IsNullOrEmpty(name) || !TryGetChampionStartingItemSlot(
              hero.Name, name, ref hand, ref quiver, ref arrow, out int x, out int y)) continue;
      startingSlots.Add(new KeyValuePair<int, Vector2Int>(i, new Vector2Int(x, y)));
    }
    return startingSlots;
  }

  // ONLY called when the player clicks a hero's image with an item already
  // held on the cursor. Ground pickup itself NEVER auto-equips.
  // Finds the first free all-purpose (backpack) slot for a champion, scanning the
  // same 2x8 grid the armor auto-equip uses. Returns false when all 16 are occupied.
  private bool TryFindFreeChampionBackpackSlot(HeroDefinition target, out Vector2Int slot)
  {
    slot = default;
    if (target == null || target.StartingItems == null) return false;
    HashSet<Vector2Int> occupied = GetOccupiedChampionSlots(target);
    for (int row = 0; row < 2; row++)
      for (int col = 0; col < 8; col++)
      {
        Vector2Int candidate = new Vector2Int(82 + col * ChampionSheetBackpackPitch,
            15 + row * ChampionSheetBackpackPitch);
        if (!occupied.Contains(candidate)) { slot = candidate; return true; }
      }
    return false;
  }

  // Owner rule 2026-12-10: throwable ammunition (ChampionAutoAmmoItems) dropped
  // on a champion goes, in this order, to:
  //   1. the ready (left) hand, if it is empty and the attack hand holds a
  //      sling or bow that shoots this ammunition (PreviewShootAmmunition);
  //   2. the ammunition slots (side pouches and quiver), top to bottom, left
  //      to right (ChampionAutoAmmoSlots);
  //   3. the first free backpack slot.
  // Returns false (nothing changed) for other items or when all are full.
  // forcedDestination: place into exactly this slot instead (attack-hand reload).
  private bool TryAutoPlaceHeldAmmo(string targetHero, Vector2Int? forcedDestination = null)
  {
    HeroDefinition target = HeroDatabase.GetByName(targetHero);
    if (target == null || HasPickedUpTorchOnCursor()) return false;
    bool fromWorld = previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId);
    string heldName = null;
    HeroDefinition source = null;
    if (fromWorld) heldName = previewHeldFloorItem.type;
    else if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName))
    {
      source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source == null || source.StartingItems == null
          || previewHeldChampionItemIndex >= source.StartingItems.Count) return false;
      heldName = GetChampionStartingItemName(source.StartingItems[previewHeldChampionItemIndex]);
    }
    string ammoKey = NormalizeChampionAssetKey(heldName);
    if (!ChampionAutoAmmoItems.Contains(ammoKey)) return false;

    Vector2Int destination = forcedDestination ?? new Vector2Int(-1, -1);
    string launcher = NormalizeChampionAssetKey(GetActionHandItemName(target));
    if (destination.x < 0 && LauncherOffHandFirstItems.TryGetValue(launcher, out string[] offHandFirst)
        && System.Array.IndexOf(offHandFirst, ammoKey) >= 0
        && IsChampionHandEmpty(target.Name, ChampionSheetLeftHandX, ChampionSheetLeftHandY))
      destination = new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY);
    if (destination.x < 0)
      foreach (Vector2Int pouch in ChampionAutoAmmoSlots)
        if (IsChampionHandEmpty(target.Name, pouch.x, pouch.y)) { destination = pouch; break; }
    if (destination.x < 0 && !TryFindFreeChampionBackpackSlot(target, out destination))
      return false;

    if (fromWorld)
    {
      string id = previewHeldFloorItemId;
      if (!previewItemInstances.TryGetValue(id, out ItemInstance physical))
      {
        Debug.LogError("AMMO AUTO PLACE: Missing physical item " + id);
        return false;
      }
      itemState.PlaceWorldItem(id, target.Name, destination, previewHeldFloorItem);
      MoveItemInstance(physical, "ChampionSlot", target.Name, destination.x, destination.y);
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    else
    {
      int sourceIndex = previewHeldChampionItemIndex;
      ItemInstance physical = EnsureChampionItemInstance(source.Name, sourceIndex,
          heldName, previewHeldChampionSourceSlot);
      if (physical == null) return false;
      itemState.PlaceStartingItem(source.Name, sourceIndex,
          ChampionItemSourceKey(source.Name, sourceIndex), target.Name, destination);
      MoveItemInstance(physical, "ChampionSlot", target.Name, destination.x, destination.y);
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    BeginChampionAutoHighlight(target.Name, destination);
    return true;
  }

  private bool TryAutoEquipHeldWeaponOnHeroClick(string targetHero, bool allowOrdinaryWorldItem = false)
  {
    if (IsHoldingUnstorableItem()) return false;
    HeroDefinition target = HeroDatabase.GetByName(targetHero);
    if (target == null) return false;
    string heldName = null;
    bool fromWorld = previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId);
    if (fromWorld) heldName = previewHeldFloorItem.type;
    else if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName))
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source == null || source.StartingItems == null
          || previewHeldChampionItemIndex >= source.StartingItems.Count) return false;
      heldName = GetChampionStartingItemName(source.StartingItems[previewHeldChampionItemIndex]);
    }
    // Amazon-only equipment (e.g. the Halter) must never auto-equip or be placed in a
    // male champion's hand via quick-equip, even if the worn slot is free. A floor-picked
    // one is carried instead: silently drop it into a free all-purpose (backpack) slot.
    if (fromWorld && !string.IsNullOrEmpty(heldName)
        && ((IsWomanOnlyItem(NormalizeChampionAssetKey(heldName))
                && target.Gender != HeroGender.Female)
            // Owner 2026-12-12: only weapons go to a hand; anything else from
            // the floor goes to the next free all-purpose slot.
            || (allowOrdinaryWorldItem && !IsAutomaticAttackHandWeapon(heldName))))
    {
      if (!TryFindFreeChampionBackpackSlot(target, out Vector2Int packSlot))
        return true;
      string worldId = previewHeldFloorItemId;
      if (string.IsNullOrEmpty(worldId)
          || !previewItemInstances.TryGetValue(worldId, out ItemInstance packPhysical))
        return true;
      itemState.PlaceWorldItem(worldId, target.Name, packSlot, previewHeldFloorItem);
      MoveItemInstance(packPhysical, "ChampionSlot", target.Name, packSlot.x, packSlot.y);
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
      HideHeldItemPointerOverlay();
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
      BeginChampionAutoHighlight(target.Name, packSlot);
      return true;
    }
    bool canUseEitherHand = allowOrdinaryWorldItem && fromWorld && !HasPickedUpTorchOnCursor();
    if (!IsAutomaticAttackHandWeapon(heldName) && !canUseEitherHand) return false;
    Vector2Int destination = new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
    if (!IsChampionAttackHandEmpty(target.Name) && allowOrdinaryWorldItem)
    {
      // Owner 2027-01-01: a weapon clicked on a champion's box goes to the
      // action hand, or with that hand full to a free all-purpose slot.
      if (!TryFindFreeChampionBackpackSlot(target, out destination)) return false;
    }
    else if (!IsChampionAttackHandEmpty(target.Name))
    {
      if (!canUseEitherHand
          || !IsChampionHandEmpty(target.Name, ChampionSheetLeftHandX, ChampionSheetLeftHandY))
        return false;
      if (ItemSlotRules.IsRightHandOnlyWeapon(heldName)) return false; // no dual wielding
      destination = new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY);
    }
    if (fromWorld)
    {
      string id = previewHeldFloorItemId;
      if (!previewItemInstances.TryGetValue(id, out ItemInstance physical))
      {
        Debug.LogError("WEAPON HERO CLICK: Missing physical item " + id);
        return false;
      }
      // Preserve the original physical ID and the original floor placement.
      itemState.PlaceWorldItem(id, target.Name, destination, previewHeldFloorItem);
      MoveItemInstance(physical, "ChampionSlot", target.Name,
          destination.x, destination.y);
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    else
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      int sourceIndex = previewHeldChampionItemIndex;
      ItemInstance physical = EnsureChampionItemInstance(source.Name, sourceIndex,
          heldName, previewHeldChampionSourceSlot);
      if (physical == null) return false;
      itemState.PlaceReceivedItem(source.Name, sourceIndex,
          ChampionItemSourceKey(source.Name, sourceIndex), target.Name, destination);
      MoveItemInstance(physical, "ChampionSlot", target.Name,
          destination.x, destination.y);
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    BeginChampionAutoHighlight(target.Name, destination);
    Debug.Log("WEAPON HERO CLICK: " + heldName + " -> " + target.Name
        + " slot " + destination.x + "," + destination.y);
    return true;
  }

  // Invoked on opening a mirror with a champion starting item on the cursor.
  // Non-armour items retain the normal cursor interaction.
  // Gender-restricted equipment. The Halter is woman-only; extend this set as needed.
  private static bool IsWomanOnlyItem(string normalizedName)
  {
    return !string.IsNullOrEmpty(normalizedName) && normalizedName.Contains("HALTER");
  }

  private void TryAutoEquipHeldArmor(string targetHero, bool allowBackpack = false)
  {
    if (IsHoldingUnstorableItem()) return;
    if (previewHeldChampionCursor == null || previewHeldChampionItemIndex < 0
        || string.IsNullOrEmpty(previewHeldChampionName))
    {
      if (previewFloorPickupCompleted && previewHeldFloorItem != null)
        Debug.LogError("CHAMPION AUTO EQUIP: Held item '" + previewHeldFloorItem.type
            + "' uses the ordinary floor-item cursor rather than a champion-equipment"
            + " identity. Transfer requires a floor-to-inventory item record;"
            + " item remains on cursor (no fallback).");
      else if (HasPickedUpTorchOnCursor())
        Debug.Log("CHAMPION AUTO EQUIP: Torch cursor remains unchanged; auto equip applies only to armor.");
      else if (HasAnyItemOnCursor())
        Debug.LogError("CHAMPION AUTO EQUIP: Held item has incomplete champion identity;"
            + " item remains on cursor.");
      return;
    }
    HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
    HeroDefinition target = HeroDatabase.GetByName(targetHero);
    if (source == null || target == null || source.StartingItems == null
        || target.StartingItems == null
        || previewHeldChampionItemIndex >= source.StartingItems.Count)
    {
      Debug.LogError("CHAMPION AUTO EQUIP: Invalid source or target; item remains on cursor.");
      return;
    }
    string itemName = GetChampionStartingItemName(
        source.StartingItems[previewHeldChampionItemIndex]);
    string normalized = NormalizeChampionAssetKey(itemName);
    // Woman-only equipment (e.g. the Halter) cannot be WORN by a male champion, but he
    // may still carry it: forced into an all-purpose (backpack) slot below. Message omitted.
    bool womanOnlyOnMale = IsWomanOnlyItem(normalized) && target.Gender != HeroGender.Female;
    // Rope is carried in all-purpose inventory slots #1 through #17, not worn.
    // Slot #1 is the upper pouch (65,32); slots #2-#17 are the 2x8 backpack.
    bool isRope = normalized == "ROPE";
    bool hand = false, quiver = false;
    int equipmentX = 65, equipmentY = 32;
    bool hasEquipmentSlot = isRope || TryGetChampionSheetEquipSlot(itemName, ref hand, ref quiver,
        out equipmentX, out equipmentY);
    if (!hasEquipmentSlot && !allowBackpack)
    {
      Debug.LogError("CHAMPION AUTO EQUIP: No valid equipment slot for '" + itemName
          + "'; item stays on cursor.");
      return;
    }
    bool isArmor = hasEquipmentSlot && equipmentX == 33 && (equipmentY == 25
        || equipmentY == 45 || equipmentY == 65 || equipmentY == 85);
    if (!isArmor && !isRope && !allowBackpack)
    {
      Debug.Log("CHAMPION AUTO EQUIP: '" + itemName
          + "' is not head/torso/legs/feet armor; cursor remains active.");
      return;
    }
    // Only allow known armor or the explicitly approved Rope carry item.
    if (string.IsNullOrEmpty(normalized)) return;
    HashSet<Vector2Int> occupied = GetOccupiedChampionSlots(target);
    Vector2Int destination = new Vector2Int(equipmentX, equipmentY);
    if ((!isArmor && !isRope) || occupied.Contains(destination) || womanOnlyOnMale)
    {
      bool found = false;
      for (int row = 0; row < 2 && !found; row++)
        for (int col = 0; col < 8; col++)
        {
          Vector2Int candidate = new Vector2Int(82 + col * ChampionSheetBackpackPitch, 15 + row * ChampionSheetBackpackPitch);
          if (!occupied.Contains(candidate))
          {
            destination = candidate;
            found = true;
            break;
          }
        }
      if (!found)
      {
        Debug.LogWarning("CHAMPION AUTO EQUIP: All 16 backpack slots occupied for "
            + target.Name + "; '" + itemName + "' stays on cursor.");
        return;
      }
    }
    ItemInstance physical = EnsureChampionItemInstance(
        source.Name, previewHeldChampionItemIndex, itemName,
        previewHeldChampionSourceSlot);
    if (physical == null)
    {
      Debug.LogError("CHAMPION AUTO EQUIP: Physical item record unavailable for '"
          + itemName + "'; cursor remains active.");
      return;
    }
    itemState.PlaceStartingItem(source.Name, previewHeldChampionItemIndex,
        ChampionItemSourceKey(source.Name, previewHeldChampionItemIndex), target.Name, destination);
    MoveItemInstance(physical, "ChampionSlot", target.Name,
        destination.x, destination.y);
    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    BeginChampionAutoHighlight(target.Name, destination);
  }

  private void ResetChampionEquipmentCursorAfterReload()
  {
    if (previewHeldChampionCursor == null
        && previewHeldChampionItemIndex < 0
        && string.IsNullOrEmpty(previewHeldChampionName))
      return;

    // Restore the original slot instead of discarding the item when a domain
    // reload interrupts a pickup. This does not touch placed equipment.
    if (!string.IsNullOrEmpty(previewHeldChampionName)
        && previewHeldChampionItemIndex >= 0
        && previewRemovedChampionItemIndexes.TryGetValue(
            previewHeldChampionName, out var removed))
      removed.Remove(previewHeldChampionItemIndex);

    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
  }

  private Vector2Int GetPreviewChampionItemSlot(
      string heroName, int itemIndex, int originalX, int originalY)
  {
    if (previewChampionItemSlots.TryGetValue(heroName, out var slots)
        && slots.TryGetValue(itemIndex, out var changed))
      return changed;
    return new Vector2Int(originalX, originalY);
  }

  private static bool IsChampionBackpackSlot(int x, int y) =>
      ItemSlotRules.IsChampionBackpackSlot(x, y);

  private static bool IsChampionHandSlot(int x, int y) =>
      ItemSlotRules.IsChampionHandSlot(x, y);

  private static bool IsChampionQuiverSlot(int x, int y) =>
      ItemSlotRules.IsChampionQuiverSlot(x, y);

  private static bool IsChampionQuiverItem(string name) =>
      ItemSlotRules.IsChampionQuiverItem(name);

  // Stage 1: reserve this for a FUTURE successful combat action.
  // Never call it on mouse clicks or merely on inventory inspection.
  // Returns false when the hand is occupied or no compatible item exists.
  private bool TryReloadChampionFromQuiver(string heroName, bool bowMode)
  {
    HeroDefinition hero = HeroDatabase.GetByName(heroName);
    if (hero == null || hero.StartingItems == null) return false;
    Vector2Int destination = bowMode
        ? new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY)
        : new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
    bool handUsed = false, quiverUsed = false;
    int arrowIndex = 0;
    var positions = new Dictionary<int, Vector2Int>();
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string name = GetChampionStartingItemName(hero.StartingItems[i]);
      if (string.IsNullOrEmpty(name) || !TryGetChampionStartingItemSlot(
              hero.Name, name, ref handUsed, ref quiverUsed, ref arrowIndex,
              out int initialX, out int initialY)) continue;
      if (IsChampionItemRemoved(hero.Name, i)) continue;
      Vector2Int pos = GetPreviewChampionItemSlot(hero.Name, i, initialX, initialY);
      if (pos == destination) return false;
      positions[i] = pos;
    }
    if (TryGetReceivedItemAt(hero.Name, destination.x, destination.y, out _))
      return false;
    foreach (Vector2Int slot in ChampionQuiverSlots)
    {
      // A transferred item may also occupy a quiver slot. Move its actual
      // source identity, never generate a new item.
      if (TryGetReceivedItemAt(hero.Name, slot.x, slot.y, out var received))
      {
        HeroDefinition origin = HeroDatabase.GetByName(received.sourceHero);
        if (origin == null || origin.StartingItems == null
            || received.sourceIndex < 0 || received.sourceIndex >= origin.StartingItems.Count)
        {
          Debug.LogError("QUIVER RELOAD: transferred item source missing.");
          return false;
        }
        string name = GetChampionStartingItemName(origin.StartingItems[received.sourceIndex]);
        if (!(bowMode ? IsChampionBowAmmunition(name) : IsChampionQuiverItem(name)))
          continue;
        ItemInstance item = EnsureChampionItemInstance(received.sourceHero,
            received.sourceIndex, name, slot);
        if (item == null) return false;
        received.slot = destination;
        MoveItemInstance(item, "ChampionSlot", hero.Name, destination.x, destination.y);
        return true;
      }
      foreach (var pair in positions)
      {
        if (pair.Value != slot) continue;
        string name = GetChampionStartingItemName(hero.StartingItems[pair.Key]);
        if (!(bowMode ? IsChampionBowAmmunition(name) : IsChampionQuiverItem(name)))
          break;
        ItemInstance item = EnsureChampionItemInstance(hero.Name, pair.Key, name, slot);
        if (item == null) return false;
        if (!previewChampionItemSlots.TryGetValue(hero.Name, out var moved))
        {
          moved = new Dictionary<int, Vector2Int>();
          previewChampionItemSlots.Add(hero.Name, moved);
        }
        moved[pair.Key] = destination;
        MoveItemInstance(item, "ChampionSlot", hero.Name, destination.x, destination.y);
        return true;
      }
    }
    return false;
  }

  private static bool IsPermittedChampionItemSlot(
      string itemName, int originalX, int originalY, int targetX, int targetY) =>
      ItemSlotRules.IsPermittedChampionItemSlot(
          itemName, originalX, originalY, targetX, targetY);

  // Resolves the currently-held item's name whether it came from the floor or
  // from another champion's inventory. Used for gender-restricted equip checks.
  private bool TryGetHeldEquipItemName(out string itemName)
  {
    itemName = null;
    if (previewFloorPickupCompleted && previewHeldFloorItem != null)
    {
      itemName = previewHeldFloorItem.type;
      return !string.IsNullOrEmpty(itemName);
    }
    if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName))
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source?.StartingItems != null
          && previewHeldChampionItemIndex < source.StartingItems.Count)
      {
        itemName = GetChampionStartingItemName(
            source.StartingItems[previewHeldChampionItemIndex]);
        return !string.IsNullOrEmpty(itemName);
      }
    }
    return false;
  }

  private bool IsHoldingUnstorableItem() =>
      TryGetHeldEquipItemName(out string heldName) && ItemSlotRules.IsNeverStorable(heldName);

  private bool TryHandleChampionEquipmentClick(float x, float y)
  {
    HeroDefinition hero = HeroDatabase.GetByName(championSheetName);
    if (hero == null || hero.StartingItems == null)
      return false;

    ConvertHeldTorchToItem();

    // The logical pointer is the center hotspot of the 16x16 held sprite.
    // Target selection: hotspot first, then strictly >20% square overlap.
    // Transparent pixels still count as part of the cursor square.
    Vector2 slotClick = new Vector2(x, y);
    // Pixel-art slot geometry uses integral 320x200 coordinates. GameView
    // scaling can yield fractional mouse coordinates (e.g. Y=47.90 for a
    // visually aligned hotspot at Y=48). Snap ONLY hotspot hit testing to
    // the nearest logical pixel; leave the cursor rectangle and artwork alone.
    Vector2 pixelHotspot = new Vector2(Mathf.Round(x), Mathf.Round(y));
    int targetX = -1, targetY = -1;
    float bestOverlap = 0f;
    Rect cursorRect = new Rect(x - ChampionSheetItemSize * 0.5f,
        y - ChampionSheetItemSize * 0.5f,
        ChampionSheetItemSize, ChampionSheetItemSize);
    bool placingHeldItem = previewHeldChampionCursor != null;
    // First preference: hotspot inside the visible slot, INCLUDING its border.
    // Backpack outer rectangles share a one-pixel border, so resolve any
    // shared-edge candidates by distance to their exact icon centers.
    float bestHotspotDistance = float.MaxValue;
    foreach (Vector2Int slot in ChampionSheetAllItemSlots)
    {
      Rect outer = GetChampionSheetSlotScreenRect(slot.x, slot.y);
      if (!outer.Contains(pixelHotspot))
        continue;
      Rect icon = GetChampionSheetItemScreenRect(slot.x, slot.y);
      float distance = (pixelHotspot - icon.center).sqrMagnitude;
      if (distance < bestHotspotDistance)
      {
        bestHotspotDistance = distance;
        targetX = slot.x;
        targetY = slot.y;
      }
    }
    // Second preference: >20% of the complete 16x16 cursor square overlaps
    // a measured icon rectangle. Alpha/transparency is intentionally ignored.
    // Measure the maximum RAW overlap for diagnostics even if no slot qualifies.
    float highestObservedOverlap = 0f;
    float bestOverlapCenterDistance = float.MaxValue;
    Vector2Int nearestOverlappedSlot = new Vector2Int(-1, -1);
    if (placingHeldItem && targetX < 0)
    {
      foreach (Vector2Int slot in ChampionSheetAllItemSlots)
      {
        Rect slotRect = GetChampionSheetItemScreenRect(slot.x, slot.y);
        float overlapWidth = Mathf.Max(0f,
            Mathf.Min(cursorRect.xMax, slotRect.xMax)
            - Mathf.Max(cursorRect.xMin, slotRect.xMin));
        float overlapHeight = Mathf.Max(0f,
            Mathf.Min(cursorRect.yMax, slotRect.yMax)
            - Mathf.Max(cursorRect.yMin, slotRect.yMin));
        float overlap = overlapWidth * overlapHeight;
        if (overlap > highestObservedOverlap)
        {
          highestObservedOverlap = overlap;
          nearestOverlappedSlot = slot;
        }
        // Strictly more than 20% overlap qualifies. When two slots have
        // equal overlap, prefer the icon center nearest the red hotspot.
        // If still tied, choose the leftmost slot, then the uppermost.
        if (overlap > ChampionSheetItemSize * ChampionSheetItemSize * 0.2f)
        {
          const float overlapTieEpsilon = 0.0001f;
          float centerDistance = (slotClick - slotRect.center).sqrMagnitude;
          bool greaterOverlap = overlap > bestOverlap + overlapTieEpsilon;
          bool equalOverlap = Mathf.Abs(overlap - bestOverlap) <= overlapTieEpsilon;
          bool closerCenter = centerDistance < bestOverlapCenterDistance - overlapTieEpsilon;
          bool equalCenter = Mathf.Abs(centerDistance - bestOverlapCenterDistance) <= overlapTieEpsilon;
          if (targetX < 0 || greaterOverlap
              || (equalOverlap && (closerCenter
                  || (equalCenter && (slot.x < targetX
                      || (slot.x == targetX && slot.y < targetY))))))
          {
            bestOverlap = overlap;
            bestOverlapCenterDistance = centerDistance;
            targetX = slot.x;
            targetY = slot.y;
          }
        }
      }
    }
    if (targetX < 0)
      // Owner 2026-12-10: ammunition dropped on the open sheet outside a slot
      // is placed automatically (left hand / pouches / backpack).
      return HasAnyItemOnCursor() && TryAutoPlaceHeldAmmo(hero.Name);

    // Woman-only equipment (e.g. the Halter) cannot be WORN by a male champion,
    // including by dragging it onto the sheet. Worn-armor slots are x==33,
    // y in {25,45,65,85}; carrying the item in a hand or the backpack is allowed.
    if (targetX == 33 && (targetY == 25 || targetY == 45 || targetY == 65 || targetY == 85)
        && hero.Gender != HeroGender.Female
        && TryGetHeldEquipItemName(out string heldEquipName)
        && IsWomanOnlyItem(NormalizeChampionAssetKey(heldEquipName)))
    {
      // A male dragging woman-only armor onto a worn slot: refuse and show the gag line.
      int queerSlot = recruitedChampionNames?.IndexOf(championSheetName) ?? -1;
      ShowDosMessageAreaLine("ONLY QUEERS WILL WEAR " + heldEquipName.ToUpperInvariant() + ".",
          GetDosChampionColor(queerSlot));
      return true;
    }

    SlotItem target = GetChampionSlotItem(hero, targetX, targetY);
    if (!HasAnyItemOnCursor() && target.World != null)
    {
      WorldWeaponInHand worldWeapon = target.World;
      if (!previewItemInstances.TryGetValue(worldWeapon.itemId,
              out ItemInstance physical))
      {
        Debug.LogError("WEAPON HAND PICKUP: Missing instance " + worldWeapon.itemId);
        return true;
      }
      Texture2D icon = GetChampionInventoryItemTexture(GetFloorItemArtworkType(worldWeapon.originalFloor));
      if (icon == null || !icon.isReadable || icon.width != 16 || icon.height != 16)
      {
        LogMissingArtworkCyan("WEAPON HAND PICKUP: Missing exact 16x16 sprite; item unchanged.");
        return true;
      }
      MoveItemInstance(physical, "Cursor");
      itemState.TakeWorldItem(worldWeapon.itemId);
      previewHeldFloorItemId = worldWeapon.itemId;
      previewHeldFloorItem = worldWeapon.originalFloor;
      previewHeldFloorItemCursor = icon;
      previewFloorPickupCompleted = true;
      PresentEditModePreviewToGameView();
      Repaint();
      return true;
    }

    bool handUsed = false;
    bool quiverUsed = false;
    int hawkArrowIndex = 0;
    int occupiedIndex = target.StartingIndex;
    int heldOriginalX = -1, heldOriginalY = -1;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string name = GetChampionStartingItemName(hero.StartingItems[i]);
      if (string.IsNullOrEmpty(name)
          || !TryGetChampionStartingItemSlot(hero.Name, name, ref handUsed,
              ref quiverUsed, ref hawkArrowIndex, out int originalX, out int originalY))
        continue;
      if (i == previewHeldChampionItemIndex
          && string.Equals(hero.Name, previewHeldChampionName,
              System.StringComparison.OrdinalIgnoreCase))
      {
        heldOriginalX = originalX;
        heldOriginalY = originalY;
      }
    }

    // Holding an item over a slot (owner 2026-12-12): any champion's item or a
    // floor item goes into any slot that accepts it; a filled slot swaps.
    if (TryGetHeldEquipItemName(out string placedName) && !HasPickedUpTorchOnCursor())
    {
      // Owner rule 2026-12-15: a right-hand-only weapon dropped on the left hand
      // goes into the right hand when that is empty, else into the first free
      // all-purpose (backpack) slot; with none free it is refused below.
      if (targetX == ChampionSheetLeftHandX && targetY == ChampionSheetLeftHandY
          && ItemSlotRules.IsRightHandOnlyWeapon(placedName))
      {
        if (IsChampionHandEmpty(hero.Name, ChampionSheetRightHandX, ChampionSheetRightHandY))
        {
          targetX = ChampionSheetRightHandX;
          targetY = ChampionSheetRightHandY;
        }
        else if (TryFindFreeChampionBackpackSlot(hero, out Vector2Int packSlot))
        {
          targetX = packSlot.x;
          targetY = packSlot.y;
        }
      }
      bool returningToPickedSlot = previewHeldChampionCursor != null
          && string.Equals(previewHeldChampionName, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)
          && previewHeldChampionSourceSlot.x == targetX
          && previewHeldChampionSourceSlot.y == targetY;
      // Body slots (x 33) take the armour made for them, as auto equip does.
      bool hand = false, quiver = false;
      bool fitsBody = targetX == 33
          && TryGetChampionSheetEquipSlot(placedName, ref hand, ref quiver,
              out int bodyX, out int bodyY)
          && bodyX == targetX && bodyY == targetY;
      if (!returningToPickedSlot && !fitsBody && !IsPermittedChampionItemSlot(
              placedName, heldOriginalX, heldOriginalY, targetX, targetY))
      {
        Debug.Log("SLOT REFUSED: '" + placedName + "' does not go in " + hero.Name
            + " slot (" + targetX + "," + targetY + ").");
        return true;
      }
      if (TrySwapHeldItemWithSlot(hero, targetX, targetY))
      {
        SaveSessionPrefs();
        PresentEditModePreviewToGameView();
        Repaint();
      }
      else
        Debug.LogWarning("SLOT REFUSED: could not move '" + placedName + "' to "
            + hero.Name + " slot (" + targetX + "," + targetY + "); item stays on cursor.");
      return true;
    }

    if (!HasAnyItemOnCursor() && target.Received != null)
    {
      ChampionReceivedItem received = target.Received;
      HeroDefinition origin = HeroDatabase.GetByName(received.sourceHero);
      if (origin == null || origin.StartingItems == null
          || received.sourceIndex < 0
          || received.sourceIndex >= origin.StartingItems.Count)
      {
        Debug.LogError("CHAMPION TRANSFER: Invalid item source; pickup refused.");
        return true;
      }
      string name = GetChampionStartingItemName(origin.StartingItems[received.sourceIndex]);
      Texture2D sprite = GetChampionInventoryItemTexture(
          GetChampionItemArtworkType(origin.Name, received.sourceIndex, name));
      if (sprite == null || !sprite.isReadable || sprite.width != 16 || sprite.height != 16)
      {
        LogMissingArtworkCyan("CHAMPION TRANSFER: Missing 16x16 sprite for '" + name + "'.");
        return true;
      }
      ItemInstance physical = EnsureChampionItemInstance(origin.Name,
          received.sourceIndex, name, received.slot);
      if (physical == null) return true;
      MoveItemInstance(physical, "Cursor");
      itemState.TakeReceivedItem(ChampionItemSourceKey(
          received.sourceHero, received.sourceIndex));
      previewHeldChampionName = origin.Name;
      previewHeldChampionItemIndex = received.sourceIndex;
      previewHeldChampionSourceSlot = received.slot;
      previewHeldChampionCursor = sprite;
      PresentEditModePreviewToGameView();
      Repaint();
      return true;
    }
    if (occupiedIndex < 0 || HasAnyItemOnCursor())
      return true;
    string itemName = GetChampionStartingItemName(
        hero.StartingItems[occupiedIndex]);
    Texture2D texture = GetChampionInventoryItemTexture(GetChampionItemArtworkType(hero.Name, occupiedIndex, itemName));
    if (texture == null || !texture.isReadable
        || texture.width != ChampionSheetItemSize
        || texture.height != ChampionSheetItemSize)
    {
      LogMissingArtworkCyan("CHAMPION PICKUP: Missing/unreadable or invalid inventory "
          + "sprite for '" + itemName + "'. Item remains equipped; no fallback.");
      return true;
    }
    ItemInstance pickedInstance = EnsureChampionItemInstance(hero.Name,
        occupiedIndex, itemName, new Vector2Int(targetX, targetY));
    if (pickedInstance == null) return true;
    MoveItemInstance(pickedInstance, "Cursor");
    itemState.TakeStartingItem(hero.Name, occupiedIndex);
    previewHeldChampionName = hero.Name;
    previewHeldChampionItemIndex = occupiedIndex;
    previewHeldChampionSourceSlot = new Vector2Int(targetX, targetY);
    previewHeldChampionCursor = texture;
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  // What each dead champion dropped and where, for Revive. Not saved.
  private readonly Dictionary<string, List<(string id, Vector2Int slot)>> deadChampionDrops =
      new Dictionary<string, List<(string, Vector2Int)>>();
  private readonly Dictionary<string, Vector3Int> deadChampionDropPlace =
      new Dictionary<string, Vector3Int>(); // x, y, level

  private void ClearPointerItem()
  {
    previewHeldFloorItemId = null;
    previewHeldFloorItem = null;
    previewHeldFloorItemCursor = null;
    previewFloorPickupCompleted = false;
    previewHeldTorchId = null;
    previewHeldTorchCursor = null;
    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
  }

  // Remembers what is on the mouse pointer; the returned action puts it back.
  private System.Action KeepPointerItem()
  {
    var floorId = previewHeldFloorItemId;
    var floorItem = previewHeldFloorItem;
    var floorCursor = previewHeldFloorItemCursor;
    var pickupDone = previewFloorPickupCompleted;
    var torchId = previewHeldTorchId;
    var torchCursor = previewHeldTorchCursor;
    var championName = previewHeldChampionName;
    var championIndex = previewHeldChampionItemIndex;
    var championCursor = previewHeldChampionCursor;
    var championSlot = previewHeldChampionSourceSlot;
    return () =>
    {
      previewHeldFloorItemId = floorId;
      previewHeldFloorItem = floorItem;
      previewHeldFloorItemCursor = floorCursor;
      previewFloorPickupCompleted = pickupDone;
      previewHeldTorchId = torchId;
      previewHeldTorchCursor = torchCursor;
      previewHeldChampionName = championName;
      previewHeldChampionItemIndex = championIndex;
      previewHeldChampionCursor = championCursor;
      previewHeldChampionSourceSlot = championSlot;
    };
  }

  // Owner 2026-12-27: before a resurrection or reincarnation everything the
  // champion carries is removed; then he has the original items again, new, in
  // their original slots. Old copies of those vanish from wherever they are.
  private void RestoreChampionStartingItems(HeroDefinition hero)
  {
    if (hero == null || hero.StartingItems == null) return;
    bool clearPointer = previewHeldChampionCursor != null && string.Equals(
        previewHeldChampionName, hero.Name, System.StringComparison.OrdinalIgnoreCase);

    // Carried: dungeon items and items received from other champions.
    var carriedWorld = new List<string>();
    foreach (WorldWeaponInHand world in itemState.WorldItems.Values)
      if (string.Equals(world.ownerHero, hero.Name, System.StringComparison.OrdinalIgnoreCase))
        carriedWorld.Add(world.itemId);
    foreach (string id in carriedWorld) RemoveItemEverywhere(id);
    var carriedReceived = new List<string>();
    foreach (var pair in previewReceivedChampionItems)
      if (string.Equals(pair.Value.ownerHero, hero.Name, System.StringComparison.OrdinalIgnoreCase))
        carriedReceived.Add(pair.Key);
    foreach (string key in carriedReceived)
    {
      previewReceivedChampionItems.Remove(key);
      if (!previewChampionItemInstanceIds.TryGetValue(key, out string id)) continue;
      previewChampionItemInstanceIds.Remove(key);
      RemoveItemEverywhere(id);
    }

    // His original items, wherever they are now.
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string key = ChampionItemSourceKey(hero.Name, i);
      previewReceivedChampionItems.Remove(key);
      previewItemCharges.Remove(key);
      previewPotionPower?.Remove(key);
      if (!previewChampionItemInstanceIds.TryGetValue(key, out string id)) continue;
      previewChampionItemInstanceIds.Remove(key);
      // A torch put into a wall holder now belongs to the dungeon and stays.
      if (previewItemInstances.TryGetValue(id, out ItemInstance old) && old.Location == "Holder")
        continue;
      clearPointer |= previewHeldFloorItemId == id || previewHeldTorchId == id;
      RemoveItemEverywhere(id);
    }
    previewRemovedChampionItemIndexes.Remove(hero.Name);
    itemState.StartingItemSlots.Remove(hero.Name);
    EmptyStartingFlasks(hero);
    deadChampionDrops.Remove(hero.Name);
    deadChampionDropPlace.Remove(hero.Name);
    SaveDeadDrops();
    if (clearPointer)
    {
      ClearPointerItem();
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
      HideHeldItemPointerOverlay();
    }
  }

  private void RemoveItemEverywhere(string id)
  {
    previewItemInstances.Remove(id);
    itemState.WorldItems.Remove(id);
    previewMovedFloorItems.Remove(id);
    previewMovedFloorItemOrder.Remove(id);
    previewChampionFloorIds.Remove(id);
    previewDroppedTorches.Remove(id);
    previewDroppedTorchOrder.Remove(id);
    suspendedThrownItems.RemoveAll(thrown => thrown.id == id);
    genericThrowsInFlight.RemoveAll(thrown => thrown.id == id);
    previewItemCharges.Remove(id);
    previewPotionPower?.Remove(id);
  }

  // Revive: what still lies where the champion died goes back into its slot,
  // and the bones disappear. Items taken or moved away stay where they are.
  private void ReturnDeadChampionItems(HeroDefinition hero)
  {
    if (!deadChampionDrops.TryGetValue(hero.Name, out var dropped)) return;
    Vector3Int place = deadChampionDropPlace[hero.Name];
    System.Action restorePointer = KeepPointerItem();
    foreach (var (id, slot) in dropped)
    {
      if (!previewMovedFloorItems.TryGetValue(id, out FloorItemPlacement item)
          || item.x != place.x || item.y != place.y || item.level != place.z) continue;
      if (slot.x < 0) // the bones
      {
        previewMovedFloorItems.Remove(id);
        previewMovedFloorItemOrder.Remove(id);
        previewItemInstances.Remove(id);
        continue;
      }
      ClearPointerItem();
      bool fromChampion = previewChampionFloorIds.TryGetValue(id,
          out ChampionFloorIdentity identity);
      if (fromChampion)
      {
        HeroDefinition source = HeroDatabase.GetByName(identity.heroName);
        string name = GetChampionStartingItemName(source.StartingItems[identity.itemIndex]);
        previewHeldChampionName = identity.heroName;
        previewHeldChampionItemIndex = identity.itemIndex;
        previewHeldChampionSourceSlot = identity.previousSlot;
        previewHeldChampionCursor = GetChampionInventoryItemTexture(
            GetChampionItemArtworkType(identity.heroName, identity.itemIndex, name));
      }
      else
      {
        previewHeldFloorItemId = id;
        previewHeldFloorItem = item;
        previewHeldFloorItemCursor = GetChampionInventoryItemTexture(GetFloorItemArtworkType(item));
        previewFloorPickupCompleted = true;
      }
      if (!TrySwapHeldItemWithSlot(hero, slot.x, slot.y))
      {
        Debug.LogWarning("REVIVE: could not return an item to " + hero.Name + "; it stays on the floor.");
        continue;
      }
      previewMovedFloorItems.Remove(id);
      previewMovedFloorItemOrder.Remove(id);
      previewChampionFloorIds.Remove(id);
    }
    deadChampionDrops.Remove(hero.Name);
    deadChampionDropPlace.Remove(hero.Name);
    SaveDeadDrops();
    restorePointer();
  }

  // A dead champion's items fall onto the front half of the party square, on
  // the champion's side (owner 2026-12-13). Uses the ordinary pickup and floor
  // drop. Whatever is on the mouse pointer stays there.
  private void DropDeadChampionItems(HeroDefinition hero, int partySlot)
  {
    System.Action restorePointer = KeepPointerItem();
    var dropped = new List<(string id, Vector2Int slot)>();
    deadChampionDrops[hero.Name] = dropped;
    deadChampionDropPlace[hero.Name] = new Vector3Int(previewX, previewY, previewDungeonLevel);

    int position = partyFormationPositions[partySlot];
    string corner = FloorCornerForFacing(previewFacing, position == 1 || position == 2);
    foreach (Vector2Int slot in new List<Vector2Int>(GetOccupiedChampionSlots(hero)))
    {
      ClearPointerItem();
      if (!TryPickActionHandItemOntoCursor(hero, slot.x, slot.y)) continue;
      if (previewHeldFloorItem != null)
        DropHeldWorldItemAt(previewX, previewY, corner, false);
      else
        DropHeldChampionItemAt(previewX, previewY, corner, false);
      // No floor art: the item goes back to its slot (already logged).
      if (HasAnyItemOnCursor()) TrySwapHeldItemWithSlot(hero, slot.x, slot.y);
      else dropped.Add((previewMovedFloorItemOrder[previewMovedFloorItemOrder.Count - 1], slot));
    }

    // The champion's bones land on top, in the same corner.
    string bonesId = "bones:" + (++previewItemInstanceSerial);
    string bonesType = hero.Name + " Bones";
    if (EnsureWorldItemInstance(bonesId, bonesType, "Floor", previewDungeonLevel,
            previewX, previewY, corner) != null)
    {
      previewMovedFloorItems.Add(bonesId, new FloorItemPlacement {
        level = previewDungeonLevel, type = bonesType, x = previewX, y = previewY,
        cell = corner, instanceId = bonesId
      });
      previewMovedFloorItemOrder.Add(bonesId);
      dropped.Add((bonesId, new Vector2Int(-1, -1)));
    }

    SaveDeadDrops();
    restorePointer();
  }

  // Action THROW: take the item from the champion's action hand (right hand
  // on screen) onto the cursor with the same transfers as a manual pickup
  // (world weapon, received item, starting item), so the ordinary throw path
  // can launch it. Returns false and leaves everything unchanged on failure.
  // slotX/slotY: the action hand by default; SHOOT passes the ready hand.
  private bool TryPickActionHandItemOntoCursor(HeroDefinition hero,
      int slotX = ChampionSheetRightHandX, int slotY = ChampionSheetRightHandY)
  {
    if (hero == null || HasAnyItemOnCursor()) return false;

    SlotItem held = GetChampionSlotItem(hero, slotX, slotY);
    if (held.World != null)
    {
      WorldWeaponInHand worldWeapon = held.World;
      if (!previewItemInstances.TryGetValue(worldWeapon.itemId, out ItemInstance physical))
      {
        Debug.LogError("ACTION THROW: Missing instance " + worldWeapon.itemId);
        return false;
      }
      Texture2D icon = GetChampionInventoryItemTexture(GetFloorItemArtworkType(worldWeapon.originalFloor));
      if (icon == null || !icon.isReadable)
      {
        LogMissingArtworkCyan("ACTION THROW: Missing sprite for " + worldWeapon.itemId + "; item unchanged.");
        return false;
      }
      MoveItemInstance(physical, "Cursor");
      itemState.TakeWorldItem(worldWeapon.itemId);
      previewHeldFloorItemId = worldWeapon.itemId;
      previewHeldFloorItem = worldWeapon.originalFloor;
      previewHeldFloorItemCursor = icon;
      previewFloorPickupCompleted = true;
      return true;
    }

    if (held.Received != null)
    {
      ChampionReceivedItem received = held.Received;
      HeroDefinition origin = HeroDatabase.GetByName(received.sourceHero);
      if (origin == null || origin.StartingItems == null || received.sourceIndex < 0
          || received.sourceIndex >= origin.StartingItems.Count)
      {
        Debug.LogError("ACTION THROW: Invalid item source; throw refused.");
        return false;
      }
      string receivedName = GetChampionStartingItemName(origin.StartingItems[received.sourceIndex]);
      Texture2D sprite = GetChampionInventoryItemTexture(
          GetChampionItemArtworkType(origin.Name, received.sourceIndex, receivedName));
      if (sprite == null || !sprite.isReadable)
      {
        LogMissingArtworkCyan("ACTION THROW: Missing sprite for '" + receivedName + "'; item unchanged.");
        return false;
      }
      ItemInstance physical = EnsureChampionItemInstance(origin.Name,
          received.sourceIndex, receivedName, received.slot);
      if (physical == null) return false;
      MoveItemInstance(physical, "Cursor");
      itemState.TakeReceivedItem(ChampionItemSourceKey(
          received.sourceHero, received.sourceIndex));
      previewHeldChampionName = origin.Name;
      previewHeldChampionItemIndex = received.sourceIndex;
      previewHeldChampionSourceSlot = received.slot;
      previewHeldChampionCursor = sprite;
      return true;
    }

    int i = held.StartingIndex;
    if (i < 0) return false;
    string name = GetChampionStartingItemName(hero.StartingItems[i]);
    Texture2D texture = GetChampionInventoryItemTexture(GetChampionItemArtworkType(hero.Name, i, name));
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("ACTION THROW: Missing sprite for '" + name + "'; item unchanged.");
      return false;
    }
    ItemInstance picked = EnsureChampionItemInstance(hero.Name, i, name,
        new Vector2Int(slotX, slotY));
    if (picked == null) return false;
    MoveItemInstance(picked, "Cursor");
    itemState.TakeStartingItem(hero.Name, i);
    previewHeldChampionName = hero.Name;
    previewHeldChampionItemIndex = i;
    previewHeldChampionSourceSlot = new Vector2Int(slotX, slotY);
    previewHeldChampionCursor = texture;
    return true;
  }

  // Click on a slot or status-box hand while holding an item (owner 2026-12-12): place it in
  // that exact slot; a filled slot swaps its item onto the cursor. Returns false
  // and leaves everything unchanged if it cannot.
  private bool TrySwapHeldItemWithSlot(HeroDefinition hero, int slotX, int slotY)
  {
    if (hero == null || !HasAnyItemOnCursor() || HasPickedUpTorchOnCursor()) return false;
    if (IsHoldingUnstorableItem()) return false;
    string floorId = previewHeldFloorItemId;
    FloorItemPlacement floorItem = previewHeldFloorItem;
    Texture2D floorCursor = previewHeldFloorItemCursor;
    bool floorCompleted = previewFloorPickupCompleted;
    string championName = previewHeldChampionName;
    int championIndex = previewHeldChampionItemIndex;
    Texture2D championCursor = previewHeldChampionCursor;
    Vector2Int championSlot = previewHeldChampionSourceSlot;
    bool fromChampion = championCursor != null;

    ItemInstance held = null;
    HeroDefinition source = null;
    if (fromChampion)
    {
      source = HeroDatabase.GetByName(championName);
      if (source == null || source.StartingItems == null || championIndex < 0
          || championIndex >= source.StartingItems.Count) return false;
      held = EnsureChampionItemInstance(source.Name, championIndex,
          GetChampionStartingItemName(source.StartingItems[championIndex]), championSlot);
    }
    else previewItemInstances.TryGetValue(floorId, out held);
    if (held == null)
    {
      Debug.LogError("HAND SWAP: Held item has no instance record; nothing changed.");
      return false;
    }

    // Empty the cursor so the ordinary pickup can take the hand's item.
    previewHeldFloorItemId = null;
    previewHeldFloorItem = null;
    previewHeldFloorItemCursor = null;
    previewFloorPickupCompleted = false;
    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    if (!IsChampionHandEmpty(hero.Name, slotX, slotY)
        && !TryPickActionHandItemOntoCursor(hero, slotX, slotY))
    {
      previewHeldFloorItemId = floorId;
      previewHeldFloorItem = floorItem;
      previewHeldFloorItemCursor = floorCursor;
      previewFloorPickupCompleted = floorCompleted;
      previewHeldChampionName = championName;
      previewHeldChampionItemIndex = championIndex;
      previewHeldChampionCursor = championCursor;
      previewHeldChampionSourceSlot = championSlot;
      return false;
    }

    Vector2Int destination = new Vector2Int(slotX, slotY);
    if (!fromChampion)
      itemState.PlaceWorldItem(floorId, hero.Name, destination, floorItem);
    else
      itemState.PlaceStartingItem(source.Name, championIndex,
          ChampionItemSourceKey(source.Name, championIndex), hero.Name, destination);
    MoveItemInstance(held, "ChampionSlot", hero.Name, slotX, slotY);
    if (!HasAnyItemOnCursor())
    {
      HideHeldItemPointerOverlay();
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    }
    return true;
  }

  private void PaintPartyStatusHand(Color32[] pixels, HeroDefinition hero, int left,
      int slotX, int slotY, Color32 border)
  {
    FillChampionSheetRect(pixels, left, 8, 18, 19, border);
    FillChampionSheetRect(pixels, left + 1, 9, 16, 17, DungeonViewportLightPalettes[0][12]);
    Texture2D icon = GetPartyHandIcon(hero, slotX, slotY);
    BlitPartyHudTexture(pixels, icon, left + 1, 9);
  }

  private bool HasPreviewChampionSpeedBoots(HeroDefinition hero)
  {
    const int feetX = 33, feetY = 85;
    if (TryGetReceivedItemAt(hero.Name, feetX, feetY, out var received))
    {
      HeroDefinition source = HeroDatabase.GetByName(received.sourceHero);
      return source?.StartingItems != null && received.sourceIndex >= 0
          && received.sourceIndex < source.StartingItems.Count
          && IsSpeedBoots(GetChampionStartingItemName(source.StartingItems[received.sourceIndex]));
    }

    bool hand = false, quiver = false;
    int arrow = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string name = GetChampionStartingItemName(hero.StartingItems[i]);
      if (TryGetChampionStartingItemSlot(hero.Name, name, ref hand, ref quiver, ref arrow,
              out int x, out int y) && !IsChampionItemRemoved(hero.Name, i)
          && GetPreviewChampionItemSlot(hero.Name, i, x, y) == new Vector2Int(feetX, feetY))
        return IsSpeedBoots(name);
    }
    return false;

    bool IsSpeedBoots(string name)
    {
      string key = NormalizeChampionAssetKey(name);
      return key == "BOOTSOFSPEED" || key == "BOOTOFSPEED";
    }
  }

  // Action box shows the item icon for weapons and for items with their own action
  // menu (e.g. ROCK -> THROW). Auto-equip keeps using IsAutomaticAttackHandWeapon only.
  private static bool IsActionIconItem(string name)
  {
    return IsAutomaticAttackHandWeapon(name)
        || PreviewWeaponActionMenus.ContainsKey(NormalizeChampionAssetKey(name));
  }

  // Name of the item in the champion's action hand (right hand on screen), or null.
  // Same lookup order as GetPartyHandIcon: world item, received item, starting item.
  // Physical item instance ID of the item in a hand slot (action hand by
  // default), creating the champion-item instance record when needed.
  private string GetHandItemInstanceId(HeroDefinition hero,
      int slotX = ChampionSheetRightHandX, int slotY = ChampionSheetRightHandY)
  {
    if (hero == null) return null;
    SlotItem item = GetChampionSlotItem(hero, slotX, slotY);
    if (item.World != null) return item.World.itemId;
    if (item.Received != null)
    {
      HeroDefinition origin = HeroDatabase.GetByName(item.Received.sourceHero);
      if (origin?.StartingItems == null || item.Received.sourceIndex < 0
          || item.Received.sourceIndex >= origin.StartingItems.Count) return null;
      return EnsureChampionItemInstance(origin.Name, item.Received.sourceIndex,
          GetChampionStartingItemName(origin.StartingItems[item.Received.sourceIndex]),
          item.Received.slot)?.InstanceId;
    }
    if (item.StartingIndex < 0) return null;
    return EnsureChampionItemInstance(hero.Name, item.StartingIndex,
        GetChampionStartingItemName(hero.StartingItems[item.StartingIndex]),
        new Vector2Int(slotX, slotY))?.InstanceId;
  }

  // slotX/slotY: the action hand by default; SHOOT asks for the ready hand.
  private string GetActionHandItemName(HeroDefinition hero,
      int slotX = ChampionSheetRightHandX, int slotY = ChampionSheetRightHandY)
  {
    SlotItem item = GetChampionSlotItem(hero, slotX, slotY);
    if (item.World != null) return item.World.originalFloor?.type;
    if (item.Received != null)
    {
      HeroDefinition origin = HeroDatabase.GetByName(item.Received.sourceHero);
      return origin?.StartingItems != null && item.Received.sourceIndex >= 0
          && item.Received.sourceIndex < origin.StartingItems.Count
          ? GetChampionStartingItemName(origin.StartingItems[item.Received.sourceIndex]) : null;
    }
    return item.StartingIndex < 0 ? null
        : GetChampionStartingItemName(hero.StartingItems[item.StartingIndex]);
  }

  // weaponsOnly (action icons): items that are not weapons show the empty hand.
  private Texture2D GetPartyHandIcon(HeroDefinition hero, int slotX, int slotY,
      bool weaponsOnly = false)
  {
    string artwork = null;
    SlotItem item = GetChampionSlotItem(hero, slotX, slotY);
    if (item.World != null)
    {
      if (!weaponsOnly || IsActionIconItem(item.World.originalFloor?.type))
        artwork = GetFloorItemArtworkType(item.World.originalFloor);
    }
    else if (item.Received != null)
    {
      HeroDefinition origin = HeroDatabase.GetByName(item.Received.sourceHero);
      if (origin?.StartingItems != null && item.Received.sourceIndex >= 0
          && item.Received.sourceIndex < origin.StartingItems.Count)
      {
        string receivedName = GetChampionStartingItemName(
            origin.StartingItems[item.Received.sourceIndex]);
        if (!weaponsOnly || IsActionIconItem(receivedName))
          artwork = GetChampionItemArtworkType(origin.Name, item.Received.sourceIndex, receivedName);
      }
    }
    else if (item.StartingIndex >= 0)
    {
      string name = GetChampionStartingItemName(hero.StartingItems[item.StartingIndex]);
      if (!weaponsOnly || IsActionIconItem(name))
        artwork = GetChampionItemArtworkType(hero.Name, item.StartingIndex, name);
    }

    if (!string.IsNullOrEmpty(artwork))
      return GetChampionInventoryItemTexture(artwork, suppressSpriteErrors: true);
    if (weaponsOnly)
    {
      // DOS action-area empty hand: 14x13, drawn at box +2,+10 like 16x16 item icons.
      Texture2D emptyHand = AssetDatabase.LoadAssetAtPath<Texture2D>(ActionEmptyHandAssetPath);
      if ((emptyHand == null || !emptyHand.isReadable) && !actionEmptyHandMissingLogged)
      {
        actionEmptyHandMissingLogged = true;
        LogMissingArtworkCyan("Action icon: missing or unreadable " + ActionEmptyHandAssetPath);
      }
      return emptyHand;
    }
    return AssetDatabase.LoadAssetAtPath<Texture2D>(slotX == ChampionSheetLeftHandX
        ? "Assets/Art/Interface/Hand_right_16x16.png"
        : "Assets/Art/Interface/Hand_left_16x16.png");
  }

  // The open sheet must have party slot 1 before any Character Sheet pixels
  // are composed. A domain reload keeps the sheet open and can restore an
  // empty party list. Slot 1 is the sheet champion, otherwise the D1 mirror
  // still in front of the party.
  private void EnsureOpenCharacterSheetHasPartySlot1()
  {
    if (!championSheetVisible)
      return;

    if (recruitedChampionNames == null)
      recruitedChampionNames = new List<string>(4);

    if (recruitedChampionNames.Count > 0)
      return;

    if (!string.IsNullOrEmpty(championSheetName))
    {
      recruitedChampionNames.Add(championSheetName);
      SaveChampionPartySession();
      return;
    }

    EnsurePreviewMiniMapLoaded();
    if (previewChampionMirrors == null || previewChampionMirrors.Length == 0)
      return;

    if (TryGetCurrentD1FrontChampion(out string frontChampion)
        && !string.IsNullOrEmpty(frontChampion))
    {
      championSheetName = frontChampion;
      recruitedChampionNames.Add(frontChampion);
      SaveChampionPartySession();
      return;
    }

    championSheetVisible = false;
    SaveChampionPartySession();
  }

  private static Vector2Int[] BuildChampionSheetAllItemSlots()
  {
    var slots = new System.Collections.Generic.List<Vector2Int>();
    slots.Add(new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY));
    slots.Add(new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY));
    for (int i = 0; i < ChampionSheetEquipSlotXY.Length; i += 2)
      AddChampionItemSlotIfMissing(slots,
          ChampionSheetEquipSlotXY[i], ChampionSheetEquipSlotXY[i + 1]);
    for (int i = 0; i < ChampionSheetAdditionalSlotXY.Length; i += 2)
      AddChampionItemSlotIfMissing(slots,
          ChampionSheetAdditionalSlotXY[i], ChampionSheetAdditionalSlotXY[i + 1]);
    foreach (Vector2Int slot in ChampionQuiverSlots)
      AddChampionItemSlotIfMissing(slots, slot.x, slot.y);
    for (int row = 0; row < 2; row++)
      for (int col = 0; col < 8; col++)
        AddChampionItemSlotIfMissing(slots,
            82 + col * ChampionSheetBackpackPitch,
            15 + row * ChampionSheetBackpackPitch);
    return slots.ToArray();
  }

  private static void AddChampionItemSlotIfMissing(
      System.Collections.Generic.List<Vector2Int> slots, int x, int y)
  {
    var position = new Vector2Int(x, y);
    if (!slots.Contains(position))
      slots.Add(position);
  }

  private static Rect GetChampionSheetSlotScreenRect(int slotX, int slotY)
  {
    return new Rect(slotX, ChampionSheetInventoryScreenTop + slotY,
        ChampionSheetSlotSize, ChampionSheetSlotSize);
  }

  // The 320x200 image is the shared sheet layout. The clicked champion's
  // name, health, stamina, mana, and load are drawn over it.
  // Stamina is stored in raw units and shown divided by 10.
  // Load is the sum of that champion's carried-item weights.
  // Max load is (8 * Strength + 100) tenths of a kilogram.
  // The sheet prints that maximum as a whole kilogram, rounded up.
  // IAIDO is 444 tenths (44.4 kg); the original (10,4) North sheet
  // shows 45. An exact multiple such as 460 tenths stays 46.
  // Temporary on-screen slot index for the 17 all-purpose locations marked
  // by the user: lower-left first, then alternate upper/lower left-to-right.
  // Equipment/head/hand slots are deliberately not numbered.
  private void PaintChampionAllPurposeSlotNumbers(Color32[] pixels)
  {
    if (pixels == null) return;
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 black = new Color32(0, 0, 0, 255);
    Color32 yellow = new Color32(255, 255, 0, 255);
    for (int number = 1; number <= 17; number++)
    {
      int x, localY;
      if (number == 1) { x = 65; localY = 32; }
      else
      {
        int col = (number - 2) / 2;
        x = 82 + col * ChampionSheetBackpackPitch;
        localY = number % 2 == 0 ? 15 : 32;
      }
      string label = number.ToString();
      int labelX = x + 2;
      int labelY = ChampionSheetInventoryScreenTop + localY + 2;
      int width = label.Length * ChampionSheetGlyphAdvance;
      for (int iy = 0; iy < ChampionSheetGlyphHeight + 2; iy++)
        for (int ix = 0; ix < width + 1; ix++)
          SetChampionSheetPixel(pixels, labelX + ix, labelY + iy, black);
      DrawChampionSheetTextWithInk(pixels, glyphs, labelX, labelY, label, yellow);
    }
  }

  // VISUAL DIAGNOSTIC ONLY: permanent cell labels #18-#32.
  // #1-#17 are painted by PaintChampionAllPurposeSlotNumbers above.
  // These coordinates are EXISTING inventory-local cell positions; Eye and
  // Mouth use complete-screen positions. No slot/hit-test logic uses this list.
  private void PaintChampionRemainingSlotNumbers(Color32[] pixels)
  {
    if (pixels == null) return;
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 black = new Color32(0, 0, 0, 255);
    Color32 yellow = new Color32(255, 255, 0, 255);
    Vector2Int[] cells =
    {
      new Vector2Int(33, 25), // 18 Head
      new Vector2Int(5, 32),  // 19 Neck
      new Vector2Int(33, 45), // 20 Torso
      new Vector2Int(33, 65), // 21 Legs
      new Vector2Int(33, 85), // 22 Feet
      new Vector2Int(61, 52), // 23 Screen-right hand
      new Vector2Int(5, 52),  // 24 Screen-left hand
      new Vector2Int(5, 72),  // 25 Side pouch, upper
      new Vector2Int(5, 89),  // 26 Side pouch, lower
      new Vector2Int(61, 72), // 27 Quiver top-left
      new Vector2Int(78, 72), // 28 Quiver top-right
      new Vector2Int(61, 89), // 29 Quiver bottom-left
      new Vector2Int(78, 89)  // 30 Quiver bottom-right
    };
    for (int i = 0; i < cells.Length + 2; i++)
    {
      int number = 18 + i;
      int labelX, labelY;
      if (i < cells.Length)
      {
        labelX = cells[i].x + 2;
        labelY = ChampionSheetInventoryScreenTop + cells[i].y + 2;
      }
      else if (number == 31) // Eye, complete screen coordinates
      {
        labelX = 12 + 1;
        labelY = 46 + 1;
      }
      else // 32 Mouth: source-art frame (55,45), inner image (56,46)
      {
        labelX = 56;
        labelY = 46;
      }
      string label = number.ToString();
      int width = label.Length * ChampionSheetGlyphAdvance;
      for (int iy = 0; iy < ChampionSheetGlyphHeight + 2; iy++)
        for (int ix = 0; ix < width + 1; ix++)
          SetChampionSheetPixel(pixels, labelX + ix, labelY + iy, black);
      DrawChampionSheetTextWithInk(pixels, glyphs, labelX, labelY, label, yellow);
    }
  }

  // The held-item inspection is temporary. It never removes, drops, or
  // changes the identity of the inventory item on the cursor.
  private void SetChampionHeldItemOverEye(bool active)
  {
    active = active && championSheetVisible && championEyePressed
        && ((previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0)
            || IsHoldingDungeonItem);
    if (championHeldItemOverEye == active)
      return;
    championHeldItemOverEye = active;
    // During an Eye inspection, hide the entire cursor artwork (including
    // the diagnostic red hotspot) without releasing or changing the item.
    // Mouse-up restores the very same 16x16 held sprite.
    if (s_heldItemPointerOverlay != null)
      s_heldItemPointerOverlay.style.display = active
          ? UnityEngine.UIElements.DisplayStyle.None
          : UnityEngine.UIElements.DisplayStyle.Flex;
    championEyeMoved = active || championEyePressed;
    championEyeMiddle = !active && !championEyePressed;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  // An item picked up from the floor or a wall (it belongs to no champion).
  private bool IsHoldingDungeonItem => previewFloorPickupCompleted
      && previewHeldFloorItem != null && previewHeldFloorItemCursor != null;

  private void PaintChampionHeldItemEyePanel(Color32[] pixels)
  {
    if (!championHeldItemOverEye || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
      return;
    bool dungeonItem = IsHoldingDungeonItem;
    HeroStartingItem item = null;
    if (!dungeonItem)
    {
      HeroDefinition hero = HeroDatabase.GetByName(previewHeldChampionName);
      if (hero == null || hero.StartingItems == null
          || previewHeldChampionItemIndex < 0
          || previewHeldChampionItemIndex >= hero.StartingItems.Count)
      {
        Debug.LogError("CHAMPION EYE: Held item identity is unavailable. No fallback.");
        return;
      }
      item = hero.StartingItems[previewHeldChampionItemIndex];
    }
    string name = dungeonItem ? previewHeldFloorItem.type
        : GetChampionItemArtworkType(previewHeldChampionName, previewHeldChampionItemIndex,
            GetChampionStartingItemName(item));
    // Present the canonical Empty Flask artwork name in the Eye inspector.
    // Keep the underlying starting-item identity unchanged.
    if (NormalizeChampionAssetKey(name) == "EMPTYFLASK"
        || NormalizeChampionAssetKey(name) == "EMPTYPOTIONFLASK"
        || NormalizeChampionAssetKey(name) == "EMPTYPOTION")
      name = "Potion Empty";
    // Blue and green boxes have distinct artwork and item identities, but
    // the Eye inspector shows the same original-game display name.
    string boxKey = NormalizeChampionAssetKey(name);
    if (boxKey == "BLUEMAGICALBOX" || boxKey == "MAGICALBOXBLUE"
        || boxKey == "GREENMAGICALBOX" || boxKey == "MAGICALBOXGREEN")
      name = "Magical Box";
    // The original calls it just ILLUMULET; a "(Lit)" suffix overflows the panel.
    if (boxKey.StartsWith("ILLUMULET", System.StringComparison.Ordinal))
      name = "Illumulet";
    // The Firestaff with the power gem reads (COMPLETE) (owner 2026-12-25).
    if (boxKey.StartsWith("THEFIRESTAFF", System.StringComparison.Ordinal))
      name = boxKey == "THEFIRESTAFFB" || boxKey == "THEFIRESTAFFCOMPLETE"
          ? "The Firestaff (Complete)" : "The Firestaff";
    Texture2D art = dungeonItem ? previewHeldFloorItemCursor : previewHeldChampionCursor;
    if (art == null || !art.isReadable || art.width != 16 || art.height != 16)
    {
      LogMissingArtworkCyan("CHAMPION EYE: Required 16x16 readable held-item image is missing.");
      return;
    }
    // All dimensions use the full 320x200 screen, origin top-left.
    const int x = 99, y = 85, w = 120, h = 73;
    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 border = new Color32(109, 109, 109, 255);
    FillChampionSheetRect(pixels, x, y, w, h, panel);
    FillChampionSheetRect(pixels, x, y, w, 1, border);
    FillChampionSheetRect(pixels, x, y + h - 1, w, 1, border);
    FillChampionSheetRect(pixels, x, y, 1, h, border);
    FillChampionSheetRect(pixels, x + w - 1, y, 1, h, border);
    // The original item inspection shows its 16x16 item inside the
    // Object_Description_Circle_32x27 artwork. Use the exact named asset;
    // missing/duplicate/wrong-sized artwork is an error, never a fallback.
    const string circleName = "Object_Description_Circle_32x27.png";
    string[] circleGuids = AssetDatabase.FindAssets(
        "Object_Description_Circle_32x27 t:Texture2D", new[] { "Assets" });
    string circlePath = null;
    for (int i = 0; i < circleGuids.Length; i++)
    {
      string candidate = AssetDatabase.GUIDToAssetPath(circleGuids[i]);
      if (!string.Equals(Path.GetFileName(candidate), circleName,
              System.StringComparison.OrdinalIgnoreCase))
        continue;
      if (circlePath != null)
      {
        LogMissingArtworkCyan("CHAMPION EYE: Duplicate " + circleName
            + " assets found: " + circlePath + " and " + candidate);
        return;
      }
      circlePath = candidate;
    }
    if (circlePath == null)
    {
      LogMissingArtworkCyan("CHAMPION EYE: Missing required asset " + circleName);
      return;
    }
    Texture2D circle = AssetDatabase.LoadAssetAtPath<Texture2D>(circlePath);
    if (circle == null || !circle.isReadable || circle.width != 32 || circle.height != 27)
    {
      LogMissingArtworkCyan("CHAMPION EYE: " + circleName
          + " must be a readable 32x27 Texture2D at " + circlePath);
      return;
    }
    // Circle and item stay fully within the proven stats-panel frame.
    // GIMP Circle_Mask.png is a measurement guide only, not runtime artwork.
    // Its 16x16 green target occupies local X=6..21, Y=6..21 in the 32x27
    // circle. Use this SAME offset for every inspected 16x16 inventory item.
    const int circleX = 100; // 1 px left (owner 2026-12-21, 2026-12-23, twice 2026-12-25)
    const int circleY = 87;
    const int circleWidth = 32;
    const int circleHeight = 27;
    const int itemSize = 16;
    const int itemX = circleX + 6; // 106
    const int itemY = circleY + 6; // 93
    // Paint circle first, then item, respecting transparent pixels.
    Color32[] circlePixels = circle.GetPixels32();
    for (int sy = 0; sy < circleHeight; sy++)
      for (int sx = 0; sx < circleWidth; sx++)
      {
        Color32 pixel = circlePixels[sy * circleWidth + sx];
        // The circle art is opaque: keep it off the panel's left border.
        if (pixel.a != 0 && circleX + sx > x)
          SetChampionSheetPixel(pixels, circleX + sx, circleY + circleHeight - 1 - sy, pixel);
      }
    Color32[] sprite = art.GetPixels32();
    for (int sy = 0; sy < itemSize; sy++)
      for (int sx = 0; sx < itemSize; sx++)
      {
        Color32 pixel = sprite[sy * itemSize + sx];
        if (pixel.a != 0)
          SetChampionSheetPixel(pixels, itemX + sx, itemY + itemSize - 1 - sy, pixel);
      }
    // The original inspection symbol sits immediately right of the sword
    // in the 320x200 reference, outside the description panel.
    // Load exactly the authored 16x16 artwork; do not generate a substitute.
    const string inspectionSymbolName = "Inspection_Symbol_16x16.png";
    string[] inspectionSymbolGuids = AssetDatabase.FindAssets(
        "Inspection_Symbol_16x16 t:Texture2D", new[] { "Assets" });
    string inspectionSymbolPath = null;
    for (int i = 0; i < inspectionSymbolGuids.Length; i++)
    {
      string candidate = AssetDatabase.GUIDToAssetPath(inspectionSymbolGuids[i]);
      if (!string.Equals(Path.GetFileName(candidate), inspectionSymbolName,
              System.StringComparison.OrdinalIgnoreCase))
        continue;
      if (inspectionSymbolPath != null)
      {
        LogMissingArtworkCyan("CHAMPION EYE: Duplicate " + inspectionSymbolName
            + " assets found: " + inspectionSymbolPath + " and " + candidate);
        return;
      }
      inspectionSymbolPath = candidate;
    }
    if (inspectionSymbolPath == null)
    {
      LogMissingArtworkCyan("CHAMPION EYE: Missing required asset " + inspectionSymbolName);
      return;
    }
    Texture2D inspectionSymbol = AssetDatabase.LoadAssetAtPath<Texture2D>(inspectionSymbolPath);
    if (inspectionSymbol == null || !inspectionSymbol.isReadable
        || inspectionSymbol.width != 16 || inspectionSymbol.height != 16)
    {
      LogMissingArtworkCyan("CHAMPION EYE: " + inspectionSymbolName
          + " must be a readable 16x16 Texture2D at " + inspectionSymbolPath);
      return;
    }
    const int inspectionSymbolX = 82;
    const int inspectionSymbolY = 85;
    Color32[] inspectionSymbolPixels = inspectionSymbol.GetPixels32();
    for (int sy = 0; sy < 16; sy++)
      for (int sx = 0; sx < 16; sx++)
      {
        Color32 pixel = inspectionSymbolPixels[sy * 16 + sx];
        if (pixel.a != 0)
          SetChampionSheetPixel(pixels, inspectionSymbolX + sx,
              inspectionSymbolY + 15 - sy, pixel);
      }
    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();
    // Start the item name immediately to the right of the description circle
    // with no extra gap (owner 2026-12-21), and vertically center the 5 px font against the 27 px
    // circle artwork.
    // The 32 px sprite includes 5 transparent columns on its right edge.
    // Match the visible circle edge rather than the texture bounds.
    const int itemNameGap = 1;
    const int circleTransparentRightPadding = 5;
    // No character space, 1 px gap between circle and name (owner 2026-12-25).
    int itemNameX = circleX + circleWidth - circleTransparentRightPadding + itemNameGap;
    int itemNameY = circleY + (circleHeight - ChampionSheetGlyphHeight) / 2;
    // "Poleyn Of ..." names 1 px left (owner 2026-12-22).
    if (name.StartsWith("Poleyn Of ", System.StringComparison.OrdinalIgnoreCase))
      itemNameX -= 1;
    // "Sceptre Of Lyf" name 1 px left (owner 2026-12-23).
    if (string.Equals(name, "Sceptre Of Lyf", System.StringComparison.OrdinalIgnoreCase))
      itemNameX -= 1;
    // Potions (owner 2026-12-12): power symbol (level 1-6) before the name, as in
    // CSBwin, and "(CONSUMABLE)" above the weight.
    if (IsDosSpellPotionName(name) || IsStaminaPotionName(name))
    {
      string potionKey = ChampionItemSourceKey(previewHeldChampionName,
          previewHeldChampionItemIndex);
      DungeonBitmapFont runeFont = FindEditModeBitmapFont();
      string potionId = previewHeldFloorItemId;
      if (runeFont != null
          && (dungeonItem || previewChampionItemInstanceIds.TryGetValue(potionKey, out potionId))
          && potionId != null
          && TryGetPotionPower(potionId, out int potionPower))
      {
        int powerRune = PotionRules.PowerLevel(potionPower) - 1;
        runeFont.DrawRune(pixels, PreviewWidth, PreviewHeight, powerRune, itemNameX,
            PreviewHeight - itemNameY - 6, new Color32(182, 182, 182, 255));
        // Rune width plus one empty character before the name.
        itemNameX += 8 + ChampionSheetGlyphAdvance;
      }
      // 115 = second letter position of the WEIGHS line.
      DrawChampionSheetText(pixels, glyphs, 109, 119, "(CONSUMABLE)");
    }
    // A name too wide for the panel breaks between words onto a second line
    // (owner 2026-12-24); both lines stay centered against the circle.
    string nameText = name.ToUpperInvariant();
    int nameMaxChars = (x + w - itemNameX) / ChampionSheetGlyphAdvance;
    int nameBreak = nameText.Length > nameMaxChars
        ? nameText.LastIndexOf(' ', nameMaxChars) : -1;
    if (nameBreak > 0)
    {
      DrawChampionSheetText(pixels, glyphs, itemNameX, itemNameY - 4,
          nameText.Substring(0, nameBreak));
      DrawChampionSheetText(pixels, glyphs, itemNameX, itemNameY + 4,
          nameText.Substring(nameBreak + 1));
    }
    else
      DrawChampionSheetText(pixels, glyphs, itemNameX, itemNameY, nameText);
    // WeightTenths is stored in tenths of a kilogram in champion JSON.
    int weight = dungeonItem ? GetWorldItemLoadTenths(previewHeldFloorItem.type)
        : item.WeightTenths;
    string weightText = "WEIGHS " + (weight / 10).ToString()
        + "." + Mathf.Abs(weight % 10).ToString() + " KG";
    const int weightX = 109;
    // Potions: one line lower, below (CONSUMABLE).
    int weightY = IsDosSpellPotionName(name) || IsStaminaPotionName(name) ? 127 : 119;
    DrawChampionSheetText(pixels, glyphs, weightX, weightY, weightText);
    // Moonstone bonus starts at the same X as WEIGHS, below the weight line.
    if (string.Equals(name.Trim(), "Moonstone", System.StringComparison.OrdinalIgnoreCase))
      DrawChampionSheetTextWithInk(pixels, glyphs, weightX, weightY + 12,
          "+3 MAXIMUM MANA", new Color32(0, 255, 0, 255));
    // Rabbit's Foot grants +10 hidden Luck while carried. This Eye line is
    // informational; actual Luck gameplay calculations are not yet implemented.
    if (string.Equals(NormalizeChampionAssetKey(name), "RABBITSFOOT",
            System.StringComparison.Ordinal))
      DrawChampionSheetTextWithInk(pixels, glyphs, weightX, weightY + 12,
          "LUCK +10", new Color32(0, 255, 0, 255));
    // Charged items show what is left (owner 2026-12-24). An item not used yet
    // has its full count; the Eye of Time is unlimited (owner 2026-12-24).
    string chargeKey = NormalizeChampionAssetKey(name);
    string chargeText = null;
    if (chargeKey.StartsWith("EYEOFTIME", System.StringComparison.Ordinal))
      chargeText = "CHARGES UNLIMITED";
    else if (PreviewItemInitialCharges.TryGetValue(chargeKey, out int initialCharges))
    {
      string chargeId = previewHeldFloorItemId;
      if (!dungeonItem)
        previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(
            previewHeldChampionName, previewHeldChampionItemIndex), out chargeId);
      int charges = chargeId != null && previewItemCharges.TryGetValue(chargeId, out int left)
          ? left : initialCharges;
      chargeText = "CHARGES " + charges + "/" + initialCharges;
    }
    if (chargeText != null)
      DrawChampionSheetTextWithInk(pixels, glyphs, weightX, weightY + 12,
          chargeText, new Color32(0, 255, 0, 255));
    // Inspect the physical torch instance, not the hero's starting-item template.
    // The state is persistent across slot transfers and opening this panel never
    // resets or consumes fuel. Missing instance/state is a Console error.
    if (string.Equals(NormalizeChampionAssetKey(name), "TORCH",
            System.StringComparison.Ordinal))
    {
      string sourceKey = ChampionItemSourceKey(previewHeldChampionName,
          previewHeldChampionItemIndex);
      string torchId = previewHeldFloorItemId;
      if ((!dungeonItem && !previewChampionItemInstanceIds.TryGetValue(sourceKey, out torchId))
          || torchId == null
          || !previewItemInstances.TryGetValue(torchId, out ItemInstance torch)
          || !torch.HasTorchState)
      {
        Debug.LogError("CHAMPION EYE: Missing physical torch state for " + sourceKey);
        return;
      }
      if (torch.RemainingFuel < 0 || torch.RemainingFuel > 15)
      {
        Debug.LogError("CHAMPION EYE: Invalid torch fuel " + torch.RemainingFuel
            + " for " + torchId);
        return;
      }
      DrawChampionSheetTextWithInk(pixels, glyphs, weightX, weightY + 12,
          "LIGHT POWER " + torch.RemainingFuel + "/15",
          new Color32(0, 255, 0, 255));
    }
  }

  private void ClearChampionSheetEquipment(Color32[] pixels)
  {
    Texture2D inventory = GetChampionInventoryTexture();
    if (inventory == null)
      return;

    Color32[] source = inventory.GetPixels32();
    if (source == null || source.Length != inventory.width * inventory.height)
      return;

    for (int i = 0; i < ChampionSheetEquipSlotXY.Length; i += 2)
    {
      CopyInventoryRect(
          pixels,
          source,
          inventory.width,
          ChampionSheetEquipSlotXY[i],
          ChampionSheetEquipSlotXY[i + 1],
          ChampionSheetSlotSize,
          ChampionSheetSlotSize);
    }
  }

  private void PaintChampionSheetEquipment(Color32[] pixels, HeroDefinition hero)
  {
    if (hero == null)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Cannot render Champion equipment: hero definition is null.");
      return;
    }

    if (hero.StartingItems == null)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion " + hero.Name
          + " has a null StartingItems list.");
      return;
    }

    bool handUsed = false;
    bool quiverUsed = false;
    int hawkArrowIndex = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      HeroStartingItem item = hero.StartingItems[i];
      string itemName = GetChampionStartingItemName(item);
      if (string.IsNullOrEmpty(itemName))
      {
        Debug.LogError(
            "[ViewportLayoutEditor] ERROR: Champion " + hero.Name
            + " starting item #" + i
            + " has no readable ItemName/ObjectType.");
        continue;
      }

      if (!TryGetChampionStartingItemSlot(
              hero.Name, itemName,
              ref handUsed,
              ref quiverUsed,
              ref hawkArrowIndex,
              out int localX,
              out int localY))
      {
        LogMissingArtworkCyan(
            "[ViewportLayoutEditor] ERROR: No Champion-sheet slot mapping for "
            + hero.Name + " starting item '" + itemName + "'.");
        continue;
      }

      if (IsChampionItemRemoved(hero.Name, i))
        continue;

      Vector2Int placedSlot = GetPreviewChampionItemSlot(
          hero.Name, i, localX, localY);
      localX = placedSlot.x;
      localY = placedSlot.y;

      if (!DrawChampionSheetItemIcon(
              pixels,
              localX,
              localY,
              GetChampionItemArtworkType(hero.Name, i, itemName),
              SuppressHalkEquipmentSpriteErrors
                  && string.Equals(hero.Name, "HALK", System.StringComparison.OrdinalIgnoreCase)))
      {
        if (!(SuppressHalkEquipmentSpriteErrors
              && string.Equals(hero.Name, "HALK", System.StringComparison.OrdinalIgnoreCase)))
          Debug.LogError(
            "[ViewportLayoutEditor] ERROR: Failed to render "
            + hero.Name + " starting item '" + itemName
            + "' at Champion-sheet slot X=" + localX + " Y=" + localY + ".");
      }
    }
  }


  private void PaintReceivedChampionEquipment(Color32[] pixels, string hero)
  {
    foreach (WorldWeaponInHand equipped in previewWorldWeaponsInHands.Values)
    {
      if (!string.Equals(equipped.ownerHero, hero,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      if (!DrawChampionSheetItemIcon(pixels, equipped.slot.x, equipped.slot.y,
              GetFloorItemArtworkType(equipped.originalFloor), false))
        Debug.LogError("WEAPON AUTO PICKUP: Cannot render '"
            + equipped.originalFloor.type + "' for " + hero + ".");
    }
    foreach (var received in previewReceivedChampionItems.Values)
    {
      if (!string.Equals(received.ownerHero, hero,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroDefinition source = HeroDatabase.GetByName(received.sourceHero);
      if (source == null || source.StartingItems == null
          || received.sourceIndex < 0
          || received.sourceIndex >= source.StartingItems.Count)
      {
        Debug.LogError("CHAMPION TRANSFER: Missing original item identity for " + hero);
        continue;
      }
      string itemName = GetChampionStartingItemName(
          source.StartingItems[received.sourceIndex]);
      if (!DrawChampionSheetItemIcon(pixels, received.slot.x,
              received.slot.y, GetChampionItemArtworkType(received.sourceHero, received.sourceIndex, itemName), false))
        Debug.LogError("CHAMPION TRANSFER: Cannot render '" + itemName
            + "' for " + hero + ". No fallback.");
    }
  }

  // Equipment silhouettes are purely visual: draw only in empty slots.
  // They never become champion items and cannot be picked up or swapped.
  // Coordinates are the existing inventory-local slot IDs, NOT the PNG pixels.
  private void PaintChampionEquipmentSlotMarker(Color32[] pixels,
      HeroDefinition hero, int slotX, int slotY, string markerAssetName)
  {
    if (hero == null || hero.StartingItems == null)
      return;

    bool handUsed = false;
    bool quiverUsed = false;
    int hawkArrowIndex = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      string itemName = GetChampionStartingItemName(hero.StartingItems[i]);
      if (string.IsNullOrEmpty(itemName)
          || !TryGetChampionStartingItemSlot(hero.Name, itemName, ref handUsed,
              ref quiverUsed, ref hawkArrowIndex, out int originalX, out int originalY))
        continue;
      if (IsChampionItemRemoved(hero.Name, i))
        continue;
      Vector2Int position = GetPreviewChampionItemSlot(
          hero.Name, i, originalX, originalY);
      if (position.x == slotX && position.y == slotY)
        return; // A real item always hides the marker.
    }

    if (TryGetReceivedItemAt(hero.Name, slotX, slotY, out var receivedItem)
        || TryGetWorldWeaponInHand(hero.Name, slotX, slotY, out _))
      return;

    // Strict inventory texture lookup: a missing 16x16 marker is an error.
    TryDrawChampionSheetInventoryItemTexture(
        pixels, slotX, slotY, markerAssetName);
  }

  private void PaintChampionHeadSlotMarker(Color32[] pixels,
      HeroDefinition hero)
  {
    // The head is the upper-center equipment slot, not the upper-left slot.
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 25, "Head");
  }

  private void PaintChampionPouchSlotMarker(Color32[] pixels,
      HeroDefinition hero)
  {
    // The upper-right pouch accepts any item; the marker is visual only.
    PaintChampionEquipmentSlotMarker(pixels, hero,
        65, 32, "Pouch");
  }

  // Starting-item placement uses monitor-relative directions. HAWK's Arrow
  // starts in the screen-RIGHT hand, not in the quiver. Player movements
  // remain authoritative after initialization.
  private static bool TryGetChampionStartingItemSlot(
      string heroName, string itemName, ref bool handUsed, ref bool quiverUsed, ref int hawkArrowIndex,
      out int localX, out int localY)
  {
    // A potion made by a spell is the champion's former Empty Flask: keep the
    // flask's starting slot so the item stays where the flask was (2026-12-11).
    if (IsDosSpellPotionName(itemName))
      itemName = "Empty Flask";
    // LEYLA: original Rope starts in numbered inventory slot #1.
    // This is a starting placement only; player transfers remain authoritative.
    if (string.Equals(heroName, "LEYLA", System.StringComparison.OrdinalIgnoreCase)
        && NormalizeChampionAssetKey(itemName) == "ROPE")
    {
      localX = 65;
      localY = 32;
      return true;
    }
    // Verified against SYRA's original CSBwin sheet. These are starting
    // positions only; after first activation, player item transfers remain
    // authoritative. Do not infer unverified backpack placements for others.
    if (string.Equals(heroName, "SYRA", System.StringComparison.OrdinalIgnoreCase))
    {
      string syraItemKey = NormalizeChampionAssetKey(itemName);
      if (syraItemKey == "APPLE")
      {
        localX = 65; // Upper-right pouch (original sheet).
        localY = 32;
        return true;
      }
      if (syraItemKey == "ELVENDOUBLET")
      {
        localX = 33; // Torso.
        localY = 45;
        return true;
      }
      if (syraItemKey == "TABARD")
      {
        localX = 33; // Legs.
        localY = 65;
        return true;
      }
    }
    // MOPHUS original starting food arrangement. The three food items
    // must occupy individual, real inventory slots rather than being
    // silently skipped by the generic equipment-only slot selector.
    // Inventory-local positions: upper pouch, backpack #1 and backpack #2.
    if (string.Equals(heroName, "MOPHUS", System.StringComparison.OrdinalIgnoreCase))
    {
      switch (NormalizeChampionAssetKey(itemName))
      {
        case "BREAD": localX = 65; localY = 32; return true;
        case "CHEESE": localX = 82; localY = 15; return true;
        case "APPLE": localX = 99; localY = 15; return true;
      }
    }
    // GANDO: two independent Poison Darts, never one item with ChargeCount=2.
    // Verified numbered slots: #1 (upper pouch at 65,32) and
    // #23 (screen-right attack hand). Preserve each dart's own item ID.
    if (string.Equals(heroName, "GANDO", System.StringComparison.OrdinalIgnoreCase)
        && NormalizeChampionAssetKey(itemName) == "POISONDART")
    {
      if (hawkArrowIndex == 0)
      {
        localX = 65; // Diagnostic inventory slot #1.
        localY = 32;
      }
      else if (hawkArrowIndex == 1)
      {
        localX = ChampionSheetRightHandX; // Diagnostic slot #23.
        localY = ChampionSheetRightHandY;
        handUsed = true;
      }
      else
      {
        Debug.LogError("GANDO STARTING ITEMS: More than two Poison Darts.");
        localX = -1; localY = -1; return false;
      }
      hawkArrowIndex++;
      return true;
    }
    // WU TSE original character sheet: three distinct Throwing Stars.
    // First backpack cell, upper quiver cell, and screen-right attack hand.
    // Each star is an independent HeroStartingItem (never ChargeCount=3).
    if (string.Equals(heroName, "WU TSE", System.StringComparison.OrdinalIgnoreCase)
        && NormalizeChampionAssetKey(itemName) == "THROWINGSTAR")
    {
      switch (hawkArrowIndex++)
      {
        case 0: localX = 82; localY = 15; return true;
        case 1: localX = 65; localY = 32; quiverUsed = true; return true;
        case 2: localX = ChampionSheetRightHandX;
                localY = ChampionSheetRightHandY;
                handUsed = true; return true;
        default:
          Debug.LogError("WU TSE STARTING ITEMS: More than three Throwing Stars; no verified fourth slot.");
          localX = -1; localY = -1; return false;
      }
    }
    if (string.Equals(heroName, "HAWK", System.StringComparison.OrdinalIgnoreCase)
        && string.Equals(NormalizeChampionAssetKey(itemName), "ARROW",
            System.StringComparison.Ordinal))
    {
      localX = 61;
      if (hawkArrowIndex == 0)
      {
        localY = 52; // Screen-right hand.
        handUsed = true;
      }
      else if (hawkArrowIndex == 1)
      {
        // User-numbered all-purpose slot #1 (far-left lower slot).
        localX = 65;
        localY = 32;
      }
      else
      {
        Debug.LogError("HAWK STARTING ITEMS: More than two Arrows; no verified third slot.");
        localY = -1;
        return false;
      }
      hawkArrowIndex++;
      return true;
    }
    return TryGetChampionSheetEquipSlot(
        itemName, ref handUsed, ref quiverUsed, out localX, out localY);
  }

  private static bool TryGetChampionSheetEquipSlot(string objectType,
      ref bool handUsed, ref bool quiverUsed, out int localX, out int localY) =>
      ItemSlotRules.TryGetChampionSheetEquipSlot(
          objectType, ref handUsed, ref quiverUsed, out localX, out localY);

  private bool TryGetViewport17FrontProjectionSlot(
      int depth,
      int localX,
      out Viewport17FrontProjectionSlot slot)
  {
    slot = default;
    if (depth < 1 || depth > 3 || localX < -1 || localX > 1)
      return false;

    bool center = localX == 0;
    bool d3Left = depth == 3 && localX == -1;
    bool d3Right = depth == 3 && localX == 1;
    bool d3Side = d3Left || d3Right;
    string lane = localX < 0 ? "LEFT" : localX > 0 ? "RIGHT" : "CENTER";

    string d3SideSourceWindow = "PENDING";
    string d3SideOriginRule = "PENDING";
    bool d3SideMirror = false;
    string d3SideStatus = "PENDING_LANE_CALIBRATION";

    if (d3Side)
    {
      int sourceStart = Viewport17D3SideLockedSourceX;
      d3SideSourceWindow = "LOCKED_32_FROM_X_" + sourceStart;
      d3SideMirror = d3Left
          ? Viewport17D3LeftLockedMirror
          : Viewport17D3RightCandidateMirror;
      d3SideOriginRule = d3Left
          ? "CROP_LOCKED_32_TO_DEST_X_0_31"
          : "CROP_SYMMETRIC_32_TO_DEST_X_192_223";
      d3SideStatus = d3Left
          ? "LOCKED_D3_LEFT_SOURCE_X_64_MIRROR_OFF"
          : "SYMMETRIC_D3_RIGHT_CANDIDATE_SOURCE_X_64_MIRROR_ON";
    }

    slot = new Viewport17FrontProjectionSlot
    {
      Depth = depth,
      LocalX = localX,
      Lane = lane,
      PieceFamily = "FrontF" + depth,
      UseCanonicalBase = true,

      // CENTER is fully calibrated from the canonical family Ref.
      // D3 LEFT is fully locked from the original reference. D3 RIGHT uses
      // the symmetric candidate slot until an original-game right-side case
      // visually confirms it.
      HasDisplayXOffset = center,
      HasDisplayYOffset = center || d3Side,
      // Calibrated from the original Dungeon Master reference: D1 CENTER
      // FrontF1 sits exactly one pixel right of its canonical ViewEdit Ref.
      // This is a generic depth/lane projection rule, not a map-position fix.
      DisplayOffsetX = center && depth == 1 ? 1 : 0,
      DisplayOffsetY = 0,
      HasClipWindow = d3Side,
      ClipMinX = d3Left ? 0 : d3Right ? 192 : 0,
      ClipMaxX = d3Left ? 31 : d3Right ? 223 : 0,
      ClipMode = center
          ? "NONE"
          : d3Left
              ? "DEST_X_0_31"
              : d3Right
                  ? "DEST_X_192_223"
                  : (localX < 0 ? "LEFT_LANE_PENDING" : "RIGHT_LANE_PENDING"),
      SourceWindowMode = center
          ? "FULL_SOURCE"
          : d3Side
              ? d3SideSourceWindow
              : "PENDING",
      GraphicOriginRule = center
          ? "CANONICAL_REF_X"
          : d3Side
              ? d3SideOriginRule
              : "PENDING",
      HasMirror = d3Side,
      Mirror = d3SideMirror,
      CalibrationStatus = center
          ? (depth == 1
              ? "CALIBRATED_D1_CENTER_X_PLUS_1"
              : "CALIBRATED_CANONICAL_CENTER")
          : d3Side
              ? d3SideStatus
              : "PENDING_LANE_CALIBRATION"
    };

    return true;
  }

  private static bool IsChampionStatusSlotPiece(ViewportPiece piece)
  {
    if (piece == null)
      return false;

    if (piece.Graphic == DungeonGraphicType.ChampionStatusBackground)
      return true;

    return piece.Name == "Champion Status Slot 1"
        || piece.Name == "Champion Status Slot 2"
        || piece.Name == "Champion Status Slot 3"
        || piece.Name == "Champion Status Slot 4";
  }

  private void EnsureChampionStatusSlotsEnabled()
  {
    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;

      if (piece.Name == "Champion Status Slot 1"
          || piece.Name == "Champion Status Slot 2"
          || piece.Name == "Champion Status Slot 3"
          || piece.Name == "Champion Status Slot 4")
      {
        piece.Enabled = true;
      }
    }
  }

  private Texture2D GetHeldItemCursorTexture()
  {
    if (partyFormationCursor != null)
      return partyFormationCursor;
    if (previewHeldChampionCursor != null)
      return previewHeldChampionCursor;
    return previewFloorPickupCompleted && previewHeldFloorItem != null
        ? previewHeldFloorItemCursor : previewHeldTorchCursor;
  }

  // Mouse DOWN starts one map-tile advance; mouse UP freezes its screen Y.
  // This intentionally differs from CSBwin's original release semantics.
  private bool TryThrowHeldItemFromViewport(float x, float y)
  {
    if (championSheetVisible) return false;
    bool heldWorld = previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId);
    bool heldChampion = previewHeldChampionCursor != null
        && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName);
    ClearStaleHeldTorchState();
    bool heldTorch = HasPickedUpTorchOnCursor();
    if (!heldWorld && !heldChampion && !heldTorch) return false;
    EnsurePreviewMiniMapLoaded();
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    if (previewMiniMap == null) return false;
    // F1 wall click uses the wall's own Y interval, not the adjustable throw
    // limit or CSBwin floor-drop areas. Mouse Y NEVER selects a landing tile.
    bool frontWall = !PreviewTileIsOpen(previewX + fx, previewY + fy);
    bool silentWallDrop = frontWall && y >= 32f && y < 169f;
    bool yAllowed = silentWallDrop || (y >= 0f && y <= GenericThrowMouseYMax);
    bool xAllowed = x >= 32f && x <= 191f;
    if (!yAllowed || !xAllowed) return false;
    // On a front wall, never reinterpret a lower click as a floor drop into
    // another tile. The ordinary four-region floor drop handler remains
    // responsible for clicks outside the wall / throwing regions.
    if (frontWall && !silentWallDrop) return false;

    // Owner rule 2026-12-15: a Ven Potion thrown with the mouse behaves exactly
    // like one thrown from the action menu (poison missile flies at once).
    // Clicking on the front wall still just puts the item down.
    if (!silentWallDrop && !heldTorch && TryThrowHeldVenPotionAsPoisonBomb()) return true;

    string id;
    Texture2D texture;
    ItemInstance physical;
    if (heldTorch)
    {
      id = previewHeldTorchId;
      if (!previewItemInstances.TryGetValue(id, out physical)) return false;
      texture = GetTorchGroundTexture();
    }
    else if (heldWorld)
    {
      id = previewHeldFloorItemId;
      if (!previewItemInstances.TryGetValue(id, out physical)) return false;
      texture = GetFloorItemTexture(previewHeldFloorItem);
    }
    else
    {
      HeroDefinition hero = HeroDatabase.GetByName(previewHeldChampionName);
      if (hero == null || hero.StartingItems == null
          || previewHeldChampionItemIndex >= hero.StartingItems.Count) return false;
      string itemType = GetChampionStartingItemName(
          hero.StartingItems[previewHeldChampionItemIndex]);
      physical = EnsureChampionItemInstance(previewHeldChampionName,
          previewHeldChampionItemIndex, itemType, previewHeldChampionSourceSlot);
      if (physical == null) return false;
      id = physical.InstanceId;
      texture = GetFloorItemTexture(new FloorItemPlacement { type = itemType, instanceId = id });
    }
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("THROW: missing readable item art, id=" + id);
      return true;
    }
    string thrownChampionName = heldChampion ? previewHeldChampionName : null;
    int thrownChampionIndex = heldChampion ? previewHeldChampionItemIndex : -1;
    Vector2Int thrownChampionSlot = previewHeldChampionSourceSlot;
    if (heldTorch) { previewHeldTorchId = null; previewHeldTorchCursor = null; }
    else if (heldWorld)
    {
      previewHeldFloorItemId = null; previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null; previewFloorPickupCompleted = false;
    }
    else
    {
      previewHeldChampionName = null; previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    // Items picked up from a floor corner fly in the lane of that corner;
    // otherwise the clicked half of the viewport decides.
    // Lane = side of the mouse (press now, release later); not the pickup corner.
    bool laneRight = x >= 112f;
    int destX = previewX, destY = previewY;
    MoveItemInstance(physical, "SuspendedThrow", level: previewDungeonLevel,
        tileX: destX, tileY: destY);
    suspendedThrownItems.Add(new SuspendedThrownItem {
      id = id, texture = texture, level = previewDungeonLevel,
      tileX = destX, tileY = destY, right = laneRight,
      // On a wall drop choose the two FRONT corners of the current tile.
      // N/E/S/W subtile names represent NW/NE/SE/SW, respectively.
      // Thus facing North uses N (front-left), E (front-right), not W.
      // Mouse Y never influences tile or corner.
      landingCorner = FloorCornerForFacing(previewFacing, laneRight),
      displayY = y, releaseCaptured = silentWallDrop,
      silentWallDrop = silentWallDrop, wallStartY = y,
      wallDropStartTime = GameTime,
      landingTime = silentWallDrop ? GameTime : 0,
      torch = heldTorch,
      championName = thrownChampionName, championItemIndex = thrownChampionIndex,
      championSourceSlot = thrownChampionSlot,
      flightStage = 0,
      remainingRange = ItemSlotRules.IsNeverStorable(physical.ItemType)
          ? ZokathraThrowRange : TestThrowInitialRange,
      decay = TestThrowDecay, direction = previewFacing,
      impactCategory = ThrowImpactCategoryForItem(physical.ItemType),
      itemType = physical.ItemType,
      forwardX = fx, forwardY = fy
    });
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    if (!silentWallDrop) MarkAviThrow();
    if (!silentWallDrop)
      TraceUnityThrow("LAUNCH", suspendedThrownItems[suspendedThrownItems.Count - 1],
          "press; waiting for release");
    if (silentWallDrop)
    {
      // Immediately transfer the same item to the selected floor subtile.
      // No suspended frame, timer delay, throw sound or landing sound.
      UpdateSuspendedThrowLandings();
    }
    else RefreshEditModePreview();
    return true;
  }

  // The Ven Potion on the cursor is used up and its poison missile launched,
  // as THROW in the action menu does (see TryThrowActionHandItem). The thrower
  // is the party leader.
  private bool TryThrowHeldVenPotionAsPoisonBomb()
  {
    bool heldWorld = previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId);
    ItemInstance physical = null;
    if (heldWorld)
    {
      if (!IsVenPotionName(previewHeldFloorItem.type)) return false;
      previewItemInstances.TryGetValue(previewHeldFloorItemId, out physical);
    }
    else if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName))
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source?.StartingItems == null
          || previewHeldChampionItemIndex >= source.StartingItems.Count) return false;
      string itemType = GetChampionStartingItemName(source.StartingItems[previewHeldChampionItemIndex]);
      if (!IsVenPotionName(itemType)) return false;
      physical = EnsureChampionItemInstance(previewHeldChampionName,
          previewHeldChampionItemIndex, itemType, previewHeldChampionSourceSlot);
    }
    else return false;

    int bombPower = 120; // power level 3 if the record is missing
    if (physical != null && TryGetPotionPower(physical.InstanceId, out int storedPower))
      bombPower = storedPower;

    // Use the flask up: clear the cursor and mark the instance consumed.
    if (heldWorld)
    {
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    else
    {
      if (physical != null)
        previewReceivedChampionItems.Remove(ChampionItemSourceKey(
            previewHeldChampionName, previewHeldChampionItemIndex));
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    if (physical != null) MoveItemInstance(physical, "Consumed");
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);

    HeroDefinition thrower = GetResurrectedPartyChampion(partyLeaderIndex);
    PlayItemThrowSound();
    LaunchFireball(partyLeaderIndex, Mathf.Clamp(bombPower, 21, 255),
        thrower != null ? GetPreviewChampionMaximumMana(thrower) : 0,
        PotionRules.PowerLevel(bombPower), poison: true, cloud: true);
    AwardPartyLeaderThrowingExperience("Ven Potion");
    return true;
  }

  // Owner 2026-12-14: the ZOKATHRA spell flies at most 6 squares. Two movement
  // events per square; it lands on reaching the near half of the sixth.
  private const int ZokathraThrowRange = 11 * TestThrowDecay;

  private bool TryDropHeldItemInRecess(float x, float y)
  {
    if (!HasAnyItemOnCursor() || championSheetVisible
        || renderedDosLevel != previewDungeonLevel || renderedDosX != previewX
        || renderedDosY != previewY || renderedDosFacing != previewFacing)
      return false;

    foreach (RenderedDosWallOrnament recess in renderedDosWallOrnaments)
    {
      if (recess.view != 14 || recess.screenBounds.width <= 0) continue;
      Rect opening;
      if (recess.family == "SquareAlcove")
        opening = new Rect(recess.screenBounds.x + 16, recess.screenBounds.y + 5, 58, 45);
      else if (recess.family == "ViAltar" && previewFloorPickupCompleted && previewHeldFloorItem?.type == "Scroll")
        opening = new Rect(recess.screenBounds.x + 21, recess.screenBounds.y + 16, 54, 40);
      else
        continue;
      if (!opening.Contains(new Vector2(x, y))) continue;
      string face = ShortFacingLabel(OppositePreviewFacing(previewFacing));
      if (previewHeldChampionCursor != null)
        return DropHeldChampionItemAt(recess.placement.x, recess.placement.y, face, inWallRecess: true);
      return DropHeldWorldItemAt(recess.placement.x, recess.placement.y, face, inWallRecess: true);
    }
    return false;
  }

  private static void UpdateHeldItemPointerOverlay(
      EditorWindow gameView, Vector2 pointerPosition)
  {
    ViewportLayoutEditor owner = FindOpenViewEditWindow();
    if (owner != null)
      owner.ClearStaleHeldTorchState();
    if (gameView == null || owner == null
        || (!owner.HasAnyItemOnCursor() && owner.partyFormationCursor == null
            && !owner.HasDosPointer)
        || Application.isPlaying)
    {
      HideHeldItemPointerOverlay();
      return;
    }
    if (s_heldItemPointerOverlayWindow != gameView
        || s_heldItemPointerOverlay == null)
    {
      HideHeldItemPointerOverlay();
      var overlay = new UnityEngine.UIElements.VisualElement();
      overlay.name = "DungeonMasterHeldItemCursor";
      overlay.pickingMode = UnityEngine.UIElements.PickingMode.Ignore;
      overlay.style.position = UnityEngine.UIElements.Position.Absolute;
      overlay.style.backgroundImage = new UnityEngine.UIElements.StyleBackground(
          owner.GetHeldItemCursorTexture());
      overlay.style.backgroundSize = new UnityEngine.UIElements.BackgroundSize(
          new UnityEngine.UIElements.Length(100, UnityEngine.UIElements.LengthUnit.Percent),
          new UnityEngine.UIElements.Length(100, UnityEngine.UIElements.LengthUnit.Percent));
      // Debug-only visual marker at the held icon's center hotspot (8,8).
      // This never receives mouse events and does not change hit testing.
      var hotspot = new UnityEngine.UIElements.VisualElement();
      hotspot.name = "DungeonMasterHeldItemCursorHotspot";
      hotspot.pickingMode = UnityEngine.UIElements.PickingMode.Ignore;
      hotspot.style.position = UnityEngine.UIElements.Position.Absolute;
      hotspot.style.backgroundColor = new UnityEngine.UIElements.StyleColor(
          new Color(1f, 0f, 0f, 1f));
      overlay.Add(hotspot);
      gameView.rootVisualElement.Add(overlay);
      overlay.BringToFront();
      s_heldItemPointerOverlay = overlay;
      s_heldItemHotspotOverlay = hotspot;
      s_heldItemPointerOverlayWindow = gameView;

    }
    // Refresh the texture even when the overlay already exists: picking up
    // a different inventory item must replace the previous held sprite.
    // Nothing held: the DOS hand or arrow.
    bool hand = owner.HasDosPointer;
    Texture2D heldCursor = hand ? owner.GetDosPointerTexture(gameView, pointerPosition)
        : owner.GetHeldItemCursorTexture();
    if (heldCursor == null)
    {
      LogMissingArtworkCyan("HELD ITEM CURSOR: held item has no inventory sprite.");
      HideHeldItemPointerOverlay();
      return;
    }
    if (owner.previewHeldChampionCursor != null
        && (heldCursor.width != 16 || heldCursor.height != 16))
    {
      LogMissingArtworkCyan("CHAMPION EQUIPMENT CURSOR: Expected 16x16 inventory sprite, got "
          + heldCursor.width + "x" + heldCursor.height + " for held item.");
      HideHeldItemPointerOverlay();
      return;
    }
    s_heldItemPointerOverlay.style.backgroundImage =
        new UnityEngine.UIElements.StyleBackground(heldCursor);
    // Derive the visual size from the same Unity GameView transform used for
    // inventory click positions. m_ZoomArea.m_Scale is not necessarily the
    // final UI Toolkit point-to-render-pixel ratio (DPI/zoom can differ).
    // For a 16x16 cursor this must cover precisely 16x16 render pixels.
    if (!TryGetGameViewRenderMouse(
            gameView, pointerPosition, out Vector2 ignoredPixel,
            out Vector2 ignoredSize))
    {
      Debug.LogError("HELD ITEM CURSOR: Could not read GameView mouse "
          + "transform; cursor cannot be sized exactly. No fallback used.");
      HideHeldItemPointerOverlay();
      return;
    }
    const BindingFlags mouseFlags = BindingFlags.Instance
        | BindingFlags.Public | BindingFlags.NonPublic;
    PropertyInfo mouseScaleProperty = gameView.GetType().GetProperty(
        "gameMouseScale", mouseFlags);
    object mouseScaleValue = mouseScaleProperty != null
        ? mouseScaleProperty.GetValue(gameView, null) : null;
    float renderPixelsPerPoint;
    try { renderPixelsPerPoint = System.Convert.ToSingle(mouseScaleValue); }
    catch { renderPixelsPerPoint = 0f; }
    if (renderPixelsPerPoint <= 0f)
    {
      Debug.LogError("HELD ITEM CURSOR: Invalid GameView mouse scale; "
          + "cursor cannot be sized exactly. No fallback used.");
      HideHeldItemPointerOverlay();
      return;
    }
    float displayWidth = heldCursor.width / renderPixelsPerPoint;
    float displayHeight = heldCursor.height / renderPixelsPerPoint;
    s_heldItemPointerOverlay.style.width = displayWidth;
    s_heldItemPointerOverlay.style.height = displayHeight;
    s_heldItemPointerOverlay.style.left = pointerPosition.x - (hand ? 0f : displayWidth * 0.5f);
    s_heldItemPointerOverlay.style.top = pointerPosition.y - (hand ? 0f : displayHeight * 0.5f);
    if (s_heldItemHotspotOverlay != null)
    {
      s_heldItemHotspotOverlay.style.display = !hand && owner.partyFormationCursor == null
          ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
      float pixelWidth = displayWidth / heldCursor.width;
      float pixelHeight = displayHeight / heldCursor.height;
      s_heldItemHotspotOverlay.style.width = pixelWidth;
      s_heldItemHotspotOverlay.style.height = pixelHeight;
      s_heldItemHotspotOverlay.style.left = 8f * pixelWidth;
      s_heldItemHotspotOverlay.style.top = 8f * pixelHeight;
      s_heldItemHotspotOverlay.BringToFront();
    }
    if (owner.championSheetVisible
        && (owner.previewHeldChampionCursor != null || owner.IsHoldingDungeonItem))
    {
      Vector2 eyeLogical;
      // Match the same 320x200 coordinate system as inventory hit testing.
      bool onEye = owner.TryGetLogical320x200FromGameView(
          gameView, pointerPosition, out eyeLogical)
          && IsHeldChampionItemOverEye(eyeLogical.x, eyeLogical.y);
      owner.SetChampionHeldItemOverEye(onEye);
    }
    else
      owner.SetChampionHeldItemOverEye(false);
    // The cursor must disappear only for the duration of the pressed Eye
    // inspection, and reappear as soon as the button is released.
    Vector2 cursorLogical = Vector2.zero;
    bool overGameplay = mouseOverWindow == gameView
        && owner.TryGetLogical320x200FromGameView(gameView, pointerPosition, out cursorLogical)
        && cursorLogical.x >= 0f && cursorLogical.x < PreviewWidth
        && cursorLogical.y >= 0f && cursorLogical.y < PreviewHeight;
    overGameplay = overGameplay && IsHeldItemCursorApplicationActive();
    s_heldItemPointerOverlay.style.display = !overGameplay || owner.championHeldItemOverEye
        ? UnityEngine.UIElements.DisplayStyle.None
        : UnityEngine.UIElements.DisplayStyle.Flex;
    SetHeldItemNativeCursorHidden(overGameplay);
    s_heldItemPointerOverlay.BringToFront();
  }

  // Read the marker's measured on-screen geometry, NOT a second mouse
  // conversion. Converting the UITK marker position back into 320x200 space
  // makes placement follow precisely what the player sees in red.
  private static bool TryGetRenderedHeldItemHotspotLogical(
      ViewportLayoutEditor owner, EditorWindow gameView,
      Vector2 windowMouse, out Vector2 logical)
  {
    logical = Vector2.zero;
    UpdateHeldItemPointerOverlay(gameView, windowMouse);
    if (owner == null || gameView == null || owner.HasDosPointer
        || s_heldItemHotspotOverlay == null
        || s_heldItemPointerOverlay == null)
      return false;

    Rect pixelBounds = s_heldItemHotspotOverlay.worldBound;
    if (pixelBounds.width <= 0f || pixelBounds.height <= 0f)
      return false;
    // worldBound is in panel coordinates. Subtract the root's panel origin
    // to obtain the GameView-local position used by the mouse converter.
    Vector2 markerOnPanel = pixelBounds.center
        - gameView.rootVisualElement.worldBound.position;
    if (!owner.TryGetLogical320x200FromGameView(
            gameView, markerOnPanel, out logical))
      return false;
    return true;
  }

  private static void HideHeldItemPointerOverlay()
  {
    SetHeldItemNativeCursorHidden(false);
    if (s_heldItemPointerOverlay != null)
      s_heldItemPointerOverlay.RemoveFromHierarchy();
    s_heldItemPointerOverlay = null;
    s_heldItemHotspotOverlay = null;
    s_heldItemPointerOverlayWindow = null;
  }

  // Edit-mode overlay is the visible cursor. Balance every Win32 visibility
  // decrement exactly once; never decrement on each pointer event/editor tick.
  // No global cursor replacement, cursor confinement or input interception.
  private static void SetHeldItemNativeCursorHidden(bool hidden)
  {
#if UNITY_EDITOR_WIN
    if (hidden)
    {
      if (s_heldItemNativeHideCalls != 0) return;
      // Normally the first decrement hides the pointer. Account for an
      // existing positive display count without an unbounded loop.
      while (s_heldItemNativeHideCalls < 32)
      {
        int count = ShowNativeHeldItemCursor(false);
        ++s_heldItemNativeHideCalls;
        if (count < 0) return;
      }
      // Unexpected count: restore our changes rather than leaving a leak.
    }
    while (s_heldItemNativeHideCalls > 0)
    {
      ShowNativeHeldItemCursor(true);
      --s_heldItemNativeHideCalls;
    }
#endif
  }

  private static void PollHeldItemPointerPosition()
  {
    if (s_hookedGameView == null || Application.isPlaying)
    {
      HideHeldItemPointerOverlay();
      return;
    }
    ViewportLayoutEditor owner = FindOpenViewEditWindow();
    if (owner != null)
      owner.ClearStaleHeldTorchState();
    if (owner == null || (!owner.HasAnyItemOnCursor() && owner.partyFormationCursor == null
        && !owner.HasDosPointer))
    {
      if (owner != null) owner.SetChampionHeldItemOverEye(false);
      HideHeldItemPointerOverlay();
      return;
    }
#if UNITY_EDITOR_WIN
    if (!IsHeldItemCursorApplicationActive() || mouseOverWindow != s_hookedGameView
        || !TryGetHeldItemWindowPointer(s_hookedGameView, out Vector2 local))
    {
      SetHeldItemNativeCursorHidden(false);
      owner.SetChampionHeldItemOverEye(false);
      if (s_heldItemPointerOverlay != null)
        s_heldItemPointerOverlay.style.display = UnityEngine.UIElements.DisplayStyle.None;
      return;
    }
    Vector2 panelSize = s_hookedGameView.rootVisualElement.layout.size;
    if (local.x < 0f || local.y < 0f
        || local.x > panelSize.x || local.y > panelSize.y)
    {
      SetHeldItemNativeCursorHidden(false);
      if (s_heldItemPointerOverlay != null)
        s_heldItemPointerOverlay.style.display = UnityEngine.UIElements.DisplayStyle.None;
      owner.SetChampionHeldItemOverEye(false);
        return;
    }
    UpdateHeldItemPointerOverlay(s_hookedGameView, local);
#endif
  }

#if UNITY_EDITOR_WIN
  private static bool TryGetHeldItemWindowPointer(EditorWindow gameView, out Vector2 local)
  {
    local = default;
    if (!GetCursorPos(out NativeCursorPoint screen))
      return false;

    // EditorWindow and UITK coordinates use points; Win32 returns pixels.
    float ppp = EditorGUIUtility.pixelsPerPoint;
    if (ppp <= 0f) ppp = 1f;
    Rect windowRect = gameView.position;
    local = new Vector2(screen.x / ppp - windowRect.x, screen.y / ppp - windowRect.y);
    // Same correction as the rune tooltip: the held item's picture and clicks
    // sat below the mouse, most visibly at small scales (2026-12-12).
    local += s_nativePointerCorrection;
    return true;
  }
#endif

  private static void GameViewHeldItemPointerMove(
      UnityEngine.UIElements.PointerMoveEvent evt)
  {
    if (evt != null)
    {
      ViewportLayoutEditor owner = FindOpenViewEditWindow();
      if (owner != null) owner.UpdateDosDoorButtonPressPointer(s_hookedGameView, evt.position);
      UpdateHeldItemPointerOverlay(s_hookedGameView, evt.position);
    }
  }

  private static void GameViewHeldItemMouseMove(
      UnityEngine.UIElements.MouseMoveEvent evt)
  {
    if (evt != null)
    {
      ViewportLayoutEditor owner = FindOpenViewEditWindow();
      if (owner != null) owner.UpdateDosDoorButtonPressPointer(s_hookedGameView, evt.mousePosition);
      UpdateHeldItemPointerOverlay(s_hookedGameView, evt.mousePosition);
    }
  }

  private static void GameViewHeldItemPointerLeave(
      UnityEngine.UIElements.PointerLeaveEvent evt)
  {
    SetHeldItemNativeCursorHidden(false);
    ViewportLayoutEditor owner = FindOpenViewEditWindow();
    if (owner != null)
    {
      owner.CancelDosDoorButtonPress(true);
      owner.SetChampionHeldItemOverEye(false);
    }
    if (s_heldItemPointerOverlay != null)
      s_heldItemPointerOverlay.style.display = UnityEngine.UIElements.DisplayStyle.None;
  }

  private bool TryGetDroppedTorchFloorSlot(DroppedTorch item,
      out FloorItemDepth depth, out bool right)
  {
    depth = FloorItemDepth.SameTile;
    right = false;
    if (item == null || item.level != previewDungeonLevel)
      return false;
    FloorItemPlacement projection = new FloorItemPlacement
    {
      type = "Torch", x = item.x, y = item.y, cell = item.corner
    };
    return TryProjectFloorItem(projection, out depth, out right);
  }
}
