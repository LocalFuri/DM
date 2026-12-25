using System.Collections.Generic;
using UnityEngine;

namespace DM.Champions
{
  // Where every item is, in a form JsonUtility can write. Keeps what champions
  // carry and what was moved on the floor across a script recompile.
  [System.Serializable]
  public sealed class SavedItemState
  {
    [System.Serializable] public struct Number { public string key; public int value; }
    [System.Serializable] public struct Text { public string key; public string value; }

    // A champion item: index of a starting item, its owner and its slot.
    [System.Serializable]
    public struct Carried
    {
      public string key;    // source key, floor id or world item id
      public string hero;   // source champion
      public int index;     // starting item index
      public string owner;  // champion who carries it
      public int x, y;      // sheet slot
    }

    [System.Serializable]
    public struct World
    {
      public string itemId, owner;
      public int x, y;
      public bool hasFloor;
      public FloorItemPlacement floor;
    }

    public int instanceSerial;
    public List<ItemInstance> instances = new List<ItemInstance>();
    public List<Text> startingIds = new List<Text>();
    public List<Carried> removed = new List<Carried>();
    public List<Carried> moved = new List<Carried>();
    public List<Carried> received = new List<Carried>();
    public List<World> world = new List<World>();

    // Floor side. The editor preview fills these.
    public List<string> pickedFloorIds = new List<string>();
    public List<FloorItemPlacement> floorItems = new List<FloorItemPlacement>(); // in drop order
    public List<Carried> floorChampionItems = new List<Carried>();
    public int championFloorSerial;
    public List<string> emptiedTorchHolders = new List<string>();
    public List<FloorItemPlacement> droppedTorches = new List<FloorItemPlacement>();
    public List<Number> charges = new List<Number>();
    public List<Number> potionPowers = new List<Number>();

    public void CaptureCarried(ChampionItemState items)
    {
      instanceSerial = items.InstanceSerial;
      instances.AddRange(items.Instances.Values);
      foreach (var pair in items.StartingItemIds)
        startingIds.Add(new Text { key = pair.Key, value = pair.Value });
      foreach (var pair in items.RemovedStartingItems)
        foreach (int i in pair.Value)
          removed.Add(new Carried { hero = pair.Key, index = i });
      foreach (var pair in items.StartingItemSlots)
        foreach (var slot in pair.Value)
          moved.Add(new Carried {
            hero = pair.Key, index = slot.Key, x = slot.Value.x, y = slot.Value.y });
      foreach (var pair in items.ReceivedItems)
        received.Add(new Carried {
          key = pair.Key, hero = pair.Value.sourceHero, index = pair.Value.sourceIndex,
          owner = pair.Value.ownerHero, x = pair.Value.slot.x, y = pair.Value.slot.y });
      foreach (var item in items.WorldItems.Values)
        world.Add(new World {
          itemId = item.itemId, owner = item.ownerHero, x = item.slot.x, y = item.slot.y,
          hasFloor = item.originalFloor != null, floor = item.originalFloor });
    }

    public void RestoreCarried(ChampionItemState items)
    {
      items.InstanceSerial = instanceSerial;
      items.Instances.Clear();
      items.StartingItemIds.Clear();
      items.RemovedStartingItems.Clear();
      items.StartingItemSlots.Clear();
      items.ReceivedItems.Clear();
      items.WorldItems.Clear();
      foreach (ItemInstance item in instances)
      {
        // JsonUtility writes null text as empty text.
        if (string.IsNullOrEmpty(item.OwnerChampion)) item.OwnerChampion = null;
        if (string.IsNullOrEmpty(item.FloorCorner)) item.FloorCorner = null;
        if (string.IsNullOrEmpty(item.SourceChampion)) item.SourceChampion = null;
        items.Instances[item.InstanceId] = item;
      }
      foreach (Text id in startingIds)
      {
        // A starting item that was on the pointer or in the air is back to
        // untouched: the editor forgets both on a recompile.
        if (items.Instances.TryGetValue(id.value, out ItemInstance item)
            && (item.Location == "Cursor" || item.Location == "Flight"))
          items.Instances.Remove(id.value);
        else items.StartingItemIds[id.key] = id.value;
      }
      foreach (Carried c in removed) items.TakeStartingItem(c.hero, c.index);
      foreach (Carried c in moved)
      {
        if (!items.StartingItemSlots.TryGetValue(c.hero, out var slots))
          items.StartingItemSlots[c.hero] = slots = new Dictionary<int, Vector2Int>();
        slots[c.index] = new Vector2Int(c.x, c.y);
      }
      foreach (Carried c in received)
        items.ReceivedItems[c.key] = new ChampionReceivedItem {
          sourceHero = c.hero, sourceIndex = c.index, ownerHero = c.owner,
          slot = new Vector2Int(c.x, c.y) };
      foreach (World w in world)
        items.PlaceWorldItem(w.itemId, w.owner, new Vector2Int(w.x, w.y),
            w.hasFloor ? w.floor : null);
    }
  }
}
