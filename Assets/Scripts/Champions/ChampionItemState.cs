using System.Collections.Generic;
using UnityEngine;
using DM.Heroes;

namespace DM.Champions
{
  // What a slot holds: at most one of the three is set (none: empty).
  public struct SlotItem
  {
    public WorldWeaponInHand World;
    public ChampionReceivedItem Received;
    public int StartingIndex; // -1 when not a starting item
  }

  // Who carries which item, placing, taking and load (move steps 4c, 4d).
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

    public bool IsStartingItemRemoved(string heroName, int itemIndex) =>
        RemovedStartingItems.TryGetValue(heroName, out var removed)
        && removed.Contains(itemIndex);

    // Weight of what is inside the chests the champion carries (CSBwin
    // GetObjectWeight: a chest weighs itself plus its contents).
    public int ChestContentsLoadTenths(string heroName,
        System.Func<string, int> worldWeightTenths)
    {
      int total = 0;
      foreach (ItemInstance item in Instances.Values)
        if (item.Location == "Chest" && !string.IsNullOrEmpty(item.ContainerId)
            && Instances.TryGetValue(item.ContainerId, out ItemInstance chest)
            && chest.Location == "ChampionSlot"
            && string.Equals(chest.OwnerChampion, heroName,
                System.StringComparison.OrdinalIgnoreCase))
          total += worldWeightTenths(item.ItemType);
      return total;
    }

    // Weight of everything the champion carries, in tenths of a kilogram.
    public int CurrentLoadTenths(HeroDefinition hero,
        System.Func<string, int, string> sourceKeyOf,
        System.Func<string, int> worldWeightTenths, System.Action<string> logError)
    {
      if (hero == null || hero.StartingItems == null) return 0;
    int total = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      HeroStartingItem item = hero.StartingItems[i];
      if (item == null || IsStartingItemRemoved(hero.Name, i)) continue;
      string sourceKey = sourceKeyOf(hero.Name, i);
      if (StartingItemIds.TryGetValue(sourceKey, out string id))
      {
        if (!Instances.TryGetValue(id, out ItemInstance physical))
        {
          logError("CHAMPION LOAD: Missing item instance " + id);
          continue;
        }
        if (physical.Location != "ChampionSlot"
            || !string.Equals(physical.OwnerChampion, hero.Name,
                System.StringComparison.OrdinalIgnoreCase)) continue;
      }
      // An untouched starting item may not yet have an ItemInstance; it is
      // still carried until an actual pickup/transfer removes it.
      total += ChampionRules.ItemLoadTenths(item.WeightTenths, item.ChargeCount);
    }
    foreach (ChampionReceivedItem received in ReceivedItems.Values)
    {
      if (!string.Equals(received.ownerHero, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroDefinition source = HeroDatabase.GetByName(received.sourceHero);
      if (source == null || source.StartingItems == null
          || received.sourceIndex < 0
          || received.sourceIndex >= source.StartingItems.Count)
      {
        logError("CHAMPION LOAD: Invalid transferred item source for " + hero.Name);
        continue;
      }
      string key = sourceKeyOf(received.sourceHero, received.sourceIndex);
      if (!StartingItemIds.TryGetValue(key, out string id)
          || !Instances.TryGetValue(id, out ItemInstance physical))
      {
        logError("CHAMPION LOAD: Missing transferred item instance " + key);
        continue;
      }
      if (physical.Location != "ChampionSlot"
          || !string.Equals(physical.OwnerChampion, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroStartingItem item = source.StartingItems[received.sourceIndex];
      if (item == null)
      {
        logError("CHAMPION LOAD: Null transferred item " + key);
        continue;
      }
      total += ChampionRules.ItemLoadTenths(item.WeightTenths, item.ChargeCount);
    }
    foreach (var item in WorldItems.Values)
      if (string.Equals(item.ownerHero, hero.Name, System.StringComparison.OrdinalIgnoreCase))
        total += worldWeightTenths(item.originalFloor.type);
      return total;
    }

    // Filled slots of a champion: starting items still carried (at their moved
    // slot, if any), items received from others, and items from the dungeon.
    public HashSet<Vector2Int> OccupiedSlots(string heroName,
        IEnumerable<KeyValuePair<int, Vector2Int>> defaultStartingSlots)
    {
      var occupied = new HashSet<Vector2Int>();
      StartingItemSlots.TryGetValue(heroName, out var moved);
      foreach (var starting in defaultStartingSlots)
        if (!IsStartingItemRemoved(heroName, starting.Key))
          occupied.Add(moved != null && moved.TryGetValue(starting.Key, out var slot)
              ? slot : starting.Value);
      foreach (var received in ReceivedItems.Values)
        if (string.Equals(received.ownerHero, heroName, System.StringComparison.OrdinalIgnoreCase))
          occupied.Add(received.slot);
      foreach (var world in WorldItems.Values)
        if (string.Equals(world.ownerHero, heroName, System.StringComparison.OrdinalIgnoreCase))
          occupied.Add(world.slot);
      return occupied;
    }

    // The item in one slot. Same order everywhere: dungeon item, received
    // item, then starting item.
    public SlotItem ItemAt(string heroName, Vector2Int slot,
        IEnumerable<KeyValuePair<int, Vector2Int>> defaultStartingSlots)
    {
      foreach (var world in WorldItems.Values)
        if (world.slot == slot
            && string.Equals(world.ownerHero, heroName, System.StringComparison.OrdinalIgnoreCase))
          return new SlotItem { World = world, StartingIndex = -1 };
      foreach (var received in ReceivedItems.Values)
        if (received.slot == slot
            && string.Equals(received.ownerHero, heroName, System.StringComparison.OrdinalIgnoreCase))
          return new SlotItem { Received = received, StartingIndex = -1 };
      StartingItemSlots.TryGetValue(heroName, out var moved);
      foreach (var starting in defaultStartingSlots)
        if (!IsStartingItemRemoved(heroName, starting.Key)
            && (moved != null && moved.TryGetValue(starting.Key, out var changed)
                ? changed : starting.Value) == slot)
          return new SlotItem { StartingIndex = starting.Key };
      return new SlotItem { StartingIndex = -1 };
    }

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
