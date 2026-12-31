using System.Collections.Generic;
using UnityEngine;

namespace DM.Champions
{
  // Which item fits which champion slot. Slot positions are the DOS sheet's
  // inventory-local coordinates. Called by ViewEdit and the future game.
  public static class ItemSlotRules
  {
    public const int ChampionSheetRightHandX = 61;
    public const int ChampionSheetRightHandY = 52;
    public const int ChampionSheetLeftHandX = 5;
    public const int ChampionSheetLeftHandY = 52;

    [System.Flags]
    public enum ChampionAllowedSlots
    {
      None = 0,
      LeftHand = 1 << 0,
      RightHand = 1 << 1,
      Backpack = 1 << 2,
      OriginalEquippedSlot = 1 << 3,
      LeftLeatherBag = 1 << 4,
      Quiver = 1 << 5,
      Neck = 1 << 6
    }

    // Four quiver cells, read in original reload priority (row-major).
    // Inventory-local coordinates; do NOT include the independent leather bag.
    public static readonly Vector2Int[] ChampionQuiverSlots =
    {
      new Vector2Int(61, 72), new Vector2Int(78, 72),
      new Vector2Int(61, 89), new Vector2Int(78, 89)
    };

    // Explicitly verified against the original Dungeon Master. Extend this
    // mapping only after testing additional item categories in the original.
    private static readonly System.Collections.Generic.Dictionary<string,
        ChampionAllowedSlots> VerifiedChampionItemSlotRules =
        new System.Collections.Generic.Dictionary<string, ChampionAllowedSlots>(
            System.StringComparer.OrdinalIgnoreCase)
    {
      // Neck eligibility must be explicitly assigned per item, never inferred
      // from item category or the slot where the item was first found.
      { "MOONSTONE", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "ILLUMULET", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "ILLUMULETLIT", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "ILLUMULETUNLIT", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "CLOAKOFNIGHT", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "CHOKER", ChampionAllowedSlots.Neck | ChampionAllowedSlots.Backpack },
      { "SAMURAISWORD", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack },
      { "TORCH", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack },
      // Throwing Stars fit both hands, both side pouches, the four quiver
      // slots, and the unrestricted backpack. The upper pouch is already
      // unrestricted; LeftLeatherBag grants access to the lower pouch.
      { "THROWINGSTAR", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag | ChampionAllowedSlots.Quiver },
      // Dagger uses the same verified slot permissions as Throwing Star.
      { "DAGGER", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag | ChampionAllowedSlots.Quiver },
      // Empty potion flasks fit both lower-left side pouch slots.
      { "POTIONEMPTY", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag },
      // Both Magical Box variants follow weapon hand/backpack permissions.
      // Keep separate item identities and artwork; only slot eligibility changes.
      { "MAGICALBOXBLUE", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag },
      { "BLUEMAGICALBOX", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag },
      { "MAGICALBOXGREEN", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag },
      { "GREENMAGICALBOX", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag },
      { "MAGICALBOX", ChampionAllowedSlots.LeftHand
          | ChampionAllowedSlots.RightHand | ChampionAllowedSlots.Backpack
          | ChampionAllowedSlots.LeftLeatherBag }
    };

    public static string NormalizeChampionAssetKey(string value)
    {
      if (string.IsNullOrEmpty(value))
        return string.Empty;

      System.Text.StringBuilder builder = new System.Text.StringBuilder();
      for (int i = 0; i < value.Length; i++)
      {
        char c = value[i];
        if (char.IsLetterOrDigit(c))
          builder.Append(char.ToUpperInvariant(c));
      }

      return builder.ToString();
    }

    // Source: CSBwin graphic 0x22F, signed big-endian FoodValue[8].
    // Original objNI_Shank is displayed in this Unity project as Drumstick.
    public static bool TryGetOriginalFoodNutrition(string name, out int value)
    {
      value = 0;
      switch ((name ?? string.Empty).Trim().ToUpperInvariant())
      {
        case "APPLE": value = 500; return true;
        case "CORN": value = 600; return true;
        case "BREAD": value = 650; return true;
        case "CHEESE": value = 820; return true;
        case "SCREAMER SLICE": value = 550; return true;
        case "WORM ROUND": value = 350; return true;
        case "SHANK":
        case "DRUMSTICK": value = 990; return true;
        case "DRAGON STEAK": value = 1400; return true;
        default: return false;
      }
    }

    public const int ChampionFeetSlotX = 33;
    public const int ChampionFeetSlotY = 85;

    // Same footwear test TryGetChampionSheetEquipSlot uses for the feet slot.
    public static bool IsChampionFootwear(string name)
    {
      string upper = (name ?? string.Empty).ToUpperInvariant();
      return upper.Contains("BOOT") || upper.Contains("SANDAL")
          || upper.Contains("HOSEN");
    }

    public static bool IsChampionBackpackSlot(int x, int y)
    {
      // Eight columns by two rows on the 320x200 champion sheet.
      // Coordinates are local to Inventory_224x136 (screen Y = local Y + 33).
      return (y == 15 || y == 32)
          && x >= 82 && x <= 201 && (x - 82) % 17 == 0;
    }

    public static bool IsChampionHandSlot(int x, int y)
    {
      return (x == ChampionSheetRightHandX && y == ChampionSheetRightHandY)
          || (x == ChampionSheetLeftHandX && y == ChampionSheetLeftHandY);
    }

    public static bool IsChampionQuiverSlot(int x, int y)
    {
      foreach (Vector2Int slot in ChampionQuiverSlots)
        if (slot.x == x && slot.y == y) return true;
      return false;
    }

    // Based on verified throw-capable inventory types; separate from damage
    // category and bow-compatible ammunition.
    public static bool IsChampionQuiverItem(string name)
    {
      switch (NormalizeChampionAssetKey(name))
      {
        case "ARROW": case "SLAYER": case "SLAYERARROW":
        case "THROWINGSTAR": case "KNIFE": case "DAGGER":
        case "POISONDART": case "DART": case "SMALLSTONE":
        case "STONE":
          return true;
        default: return false;
      }
    }

    // Owner rule 2026-12-15: no dual wielding (the original game had none).
    // Items used to attack in melee, and bows and slings, go in the right
    // (action) hand only. Torches, ammunition, potions, boxes and everything
    // else keep both hands.
    public static bool IsRightHandOnlyWeapon(string name)
    {
      switch (NormalizeChampionAssetKey(name))
      {
        case "SWORD": case "SAMURAISWORD": case "FALCHION": case "RAPIER":
        case "SABRE": case "SABER": case "AXE": case "HARDCLEAVE":
        case "CLUB": case "STONECLUB": case "MACE": case "FLAIL":
        case "MORNINGSTAR": case "STAFF": case "WAND": case "BOW":
        case "SLING": case "DELTA": case "DIAMONDEDGE": case "VORPALBLADE":
        case "EXECUTIONER": case "BOLTBLADE": case "FURY": case "INQUISITOR":
        case "DRAGONFANG":
          return true;
        default: return false;
      }
    }

    // ZO KATH RA (owner 2026-12-14): the created spell lies on the floor or is on
    // the mouse pointer; no slot takes it, hands included.
    public const string ZokathraSpellType = "Zokathra Spell";

    public static bool IsNeverStorable(string itemName) =>
        NormalizeChampionAssetKey(itemName) == NormalizeChampionAssetKey(ZokathraSpellType);

    public static bool IsPermittedChampionItemSlot(
        string itemName, int originalX, int originalY, int targetX, int targetY)
    {
      if (IsNeverStorable(itemName)) return false;
      string itemKey = NormalizeChampionAssetKey(itemName);
      // Every item is permitted in either hand, except right-hand-only weapons.
      // Other inventory slots retain their own eligibility restrictions.
      if (IsChampionHandSlot(targetX, targetY))
        return !(targetX == ChampionSheetLeftHandX && targetY == ChampionSheetLeftHandY
            && IsRightHandOnlyWeapon(itemName));
      // Restricted neck cell: only explicitly neck-authorized items qualify.
      // Check before the original-slot exception so no item can bypass it.
      if (targetX == 5 && targetY == 32)
        return VerifiedChampionItemSlotRules.TryGetValue(itemKey,
            out ChampionAllowedSlots neckAllowed)
            && (neckAllowed & ChampionAllowedSlots.Neck) != 0;
      // Cloak of Night is also body armour in the original: torso (33,45).
      if (targetX == 33 && targetY == 45 && itemKey == "CLOAKOFNIGHT")
        return true;
      // Feet slot (inventory-local 33,85): footwear only, including Boots of Speed.
      if (targetX == ChampionFeetSlotX && targetY == ChampionFeetSlotY)
        return IsChampionFootwear(itemName);
      // Only verified quiver-compatible types can be stored in these four
      // squares. The leather bag is a separate, unrelated slot.
      if (IsChampionQuiverSlot(targetX, targetY))
        return IsChampionQuiverItem(itemName);
      // Both side pouches, diagnostic slots #25 (5,72) and #26 (5,89),
      // accept Poison Darts and all edible items recognized by the existing
      // CSBwin food-nutrition table. Keep food eligibility in one place.
      if (targetX == 5 && (targetY == 72 || targetY == 89)
          && (itemKey == "POISONDART"
              || TryGetOriginalFoodNutrition(itemName, out _)))
        return true;
      // The bottom-left side pouch also accepts Potion Empty.
      // This is NOT one of the four automatic-reload Quiver cells.
      if (targetX == 5 && targetY == 89
          && (itemKey == "THROWINGSTAR" || itemKey == "DAGGER"
              || itemKey == "POTIONEMPTY"))
        return true;
      // The upper-right pouch retains its existing unrestricted rule.
      if (targetX == 65 && targetY == 32)
        return true;
      if (!VerifiedChampionItemSlotRules.TryGetValue(itemKey,
              out ChampionAllowedSlots allowed))
      {
        // No guessed equipment-category permissions for unverified items.
        // The backpack is unrestricted in the original game. Returning an
        // item to its original worn slot is always permitted.
        allowed = ChampionAllowedSlots.Backpack
            | ChampionAllowedSlots.OriginalEquippedSlot;
      }

      // The left leather bag is the distinct 5,72 inventory slot.
      if (targetX == 5 && targetY == 72)
        return (allowed & ChampionAllowedSlots.LeftLeatherBag) != 0
            || ((allowed & ChampionAllowedSlots.OriginalEquippedSlot) != 0
                && originalX == targetX && originalY == targetY);
      if (IsChampionBackpackSlot(targetX, targetY))
        return (allowed & ChampionAllowedSlots.Backpack) != 0;
      if (targetX == ChampionSheetLeftHandX
          && targetY == ChampionSheetLeftHandY
          && (allowed & ChampionAllowedSlots.LeftHand) != 0)
        return true;
      if (targetX == ChampionSheetRightHandX
          && targetY == ChampionSheetRightHandY
          && (allowed & ChampionAllowedSlots.RightHand) != 0)
        return true;
      return (allowed & ChampionAllowedSlots.OriginalEquippedSlot) != 0
          && originalX == targetX && originalY == targetY;
    }

    public static bool TryGetChampionSheetEquipSlot(
        string objectType,
        ref bool handUsed,
        ref bool quiverUsed,
        out int localX,
        out int localY)
    {
      localX = 0;
      localY = 0;
      string name = objectType.ToUpperInvariant();
      string slot = "pack";
      if (name.Contains("HELM"))
        slot = "head";
      else if (name.Contains("CHOKER") || name.Contains("CLOAK") || name == "MOONSTONE"
          || name.StartsWith("ILLUMULET", System.StringComparison.Ordinal))
        slot = "neck";
      else if (NormalizeChampionAssetKey(objectType) == "RABBITSFOOT")
        slot = "pouchUpper";
      else if (name.Contains("HOSEN"))
        slot = "feet";
      else if (name.Contains("BARBARIAN") && name.Contains("HIDE"))
        slot = "legs";
      else if (name.Contains("TROUSER")
          || name.Contains("PANTS")
          || name.Contains("HUKE")
          || name.Contains("GUNNA")
          || name.Contains("TABARD")
          || (name.Contains("ROBE") && name.Contains("LEG")))
        slot = "legs";
      else if (NormalizeChampionAssetKey(objectType) == "LEATHERBOOTS"
          || name.Contains("BOOT") || name.Contains("SANDAL"))
        slot = "feet";
      else if (name.Contains("ARROW")
          || name.Contains("STAR")
          || name.Contains("DART"))
        slot = "quiver";
      else if (NormalizeChampionAssetKey(objectType) == "EMPTYFLASK"
          || NormalizeChampionAssetKey(objectType) == "POTIONEMPTY"
          || NormalizeChampionAssetKey(objectType) == "EMPTYPOTION"
          || NormalizeChampionAssetKey(objectType) == "EMPTYPOTIONFLASK"
          || name.Contains("SWORD")
          || name.Contains("AXE")
          || name.Contains("CLUB")
          || name.Contains("TORCH")
          || name.Contains("DAGGER")
          || name.Contains("STAFF")
          || name.Contains("WAND")
          || name.Contains("BOW")
          || name.Contains("SLING")
          || name.Contains("SHIELD"))
        slot = "hand";
      else if (name.Contains("SHIRT")
          || name.Contains("TUNIC")
          || name.Contains("JERKIN")
          || name.Contains("DOUBLET")
          || name.Contains("KIRTLE")
          || name.Contains("HALTER")
          || name.Contains("AKETON")
          || name.Contains("HIDE")
          || name.Contains("GHI")
          || (name.Contains("ROBE") && !name.Contains("LEG")))
        slot = "torso";
      else if (name.Contains("BOX"))
        slot = "magicbox";

      if (slot == "head")
      {
        // Actual upper-center head slot (matches PaintChampionHeadSlotMarker).
        localX = 33;
        localY = 25;
        return true;
      }

      if (slot == "neck")
      {
        // GIMP-measured neck location: screen (5,65), inventory-local (5,32).
        localX = 5;
        localY = 32;
        return true;
      }

      if (slot == "pouchUpper")
      {
        // Upper pouch uses its measured authored slot origin.
        localX = 65;
        localY = 32;
        return true;
      }

      if (slot == "torso")
      {
        localX = 33;
        localY = 45;
        return true;
      }

      if (slot == "legs")
      {
        localX = 33;
        localY = 65;
        return true;
      }

      if (slot == "feet")
      {
        localX = 33;
        localY = 85;
        return true;
      }

      if (slot == "magicbox")
      {
        // Magic Box occupies the measured upper-right pouch slot.
        localX = 65;
        localY = 32;
        return true;
      }

      if (slot == "hand")
      {
        if (!handUsed)
        {
          handUsed = true;
          localX = 61;
          localY = 52;
        }
        else
        {
          // The second hand is the lower left-side slot, not the quiver.
          localX = ChampionSheetLeftHandX;
          localY = ChampionSheetLeftHandY;
        }

        return true;
      }

      if (slot == "quiver")
      {
        if (!quiverUsed)
        {
          quiverUsed = true;
          localX = 5;
          localY = 32;
        }
        else
        {
          localX = 5;
          localY = 72;
        }

        return true;
      }

      return false;
    }
  }
}
