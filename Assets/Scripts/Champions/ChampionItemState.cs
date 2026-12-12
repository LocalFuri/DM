using System.Collections.Generic;
using UnityEngine;

namespace DM.Champions
{
  // Who carries which item, placing and taking items (move step 4c).
  // Not saved yet.
  public sealed class ChampionItemState
  {
    // Every physical item, by instance id.
    public readonly Dictionary<string, ItemInstance> Instances =
        new Dictionary<string, ItemInstance>(System.StringComparer.Ordinal);
    // Instance id of a champion's starting item.
    public readonly Dictionary<string, string> StartingItemIds =
        new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    public int InstanceSerial;
    // Starting items that left their original place.
    public readonly Dictionary<string, HashSet<int>> RemovedStartingItems =
        new Dictionary<string, HashSet<int>>(System.StringComparer.OrdinalIgnoreCase);
    // Starting items moved to another slot of their own champion.
    public readonly Dictionary<string, Dictionary<int, Vector2Int>> StartingItemSlots =
        new Dictionary<string, Dictionary<int, Vector2Int>>(System.StringComparer.OrdinalIgnoreCase);
    // Items received from another champion.
    public readonly Dictionary<string, ChampionReceivedItem> ReceivedItems =
        new Dictionary<string, ChampionReceivedItem>(System.StringComparer.OrdinalIgnoreCase);
    // Items from the dungeon carried by a champion (any slot).
    public readonly Dictionary<string, WorldWeaponInHand> WorldItems =
        new Dictionary<string, WorldWeaponInHand>(System.StringComparer.Ordinal);

    // Taking an item out of a slot: from the dungeon, received, or starting.
    public void TakeWorldItem(string itemId) => WorldItems.Remove(itemId);

    public void TakeReceivedItem(string sourceKey) => ReceivedItems.Remove(sourceKey);

    public void TakeStartingItem(string heroName, int itemIndex)
    {
      if (!RemovedStartingItems.TryGetValue(heroName, out var removed))
      {
        removed = new HashSet<int>();
        RemovedStartingItems.Add(heroName, removed);
      }
      removed.Add(itemIndex);
    }

    // Puts an item from the dungeon into a champion's slot.
    public void PlaceWorldItem(string itemId, string ownerHero, Vector2Int slot,
        FloorItemPlacement originalFloor)
    {
      WorldItems[itemId] = new WorldWeaponInHand {
        itemId = itemId, ownerHero = ownerHero, slot = slot,
        originalFloor = originalFloor
      };
    }

    // Puts a champion's starting item into a slot: of its own champion, or of
    // another one.
    public void PlaceStartingItem(string sourceHero, int sourceIndex, string sourceKey,
        string ownerHero, Vector2Int slot)
    {
      if (!string.Equals(sourceHero, ownerHero, System.StringComparison.OrdinalIgnoreCase))
      {
        PlaceReceivedItem(sourceHero, sourceIndex, sourceKey, ownerHero, slot);
        return;
      }
      if (!StartingItemSlots.TryGetValue(sourceHero, out var slots))
      {
        slots = new Dictionary<int, Vector2Int>();
        StartingItemSlots.Add(sourceHero, slots);
      }
      slots[sourceIndex] = slot;
      if (RemovedStartingItems.TryGetValue(sourceHero, out var removed))
        removed.Remove(sourceIndex);
      ReceivedItems.Remove(sourceKey);
    }

    // Records a starting item as held through the received-item list.
    public void PlaceReceivedItem(string sourceHero, int sourceIndex, string sourceKey,
        string ownerHero, Vector2Int slot)
    {
      ReceivedItems[sourceKey] = new ChampionReceivedItem {
        sourceHero = sourceHero, sourceIndex = sourceIndex,
        ownerHero = ownerHero, slot = slot
      };
      if (!RemovedStartingItems.TryGetValue(sourceHero, out var removed))
      {
        removed = new HashSet<int>();
        RemovedStartingItems.Add(sourceHero, removed);
      }
      removed.Add(sourceIndex);
    }
  }
}
