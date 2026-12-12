using System.Collections.Generic;
using UnityEngine;

namespace DM.Champions
{
  // Who carries which item. Rules still live in ViewEdit (move step 4b on).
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
  }
}
