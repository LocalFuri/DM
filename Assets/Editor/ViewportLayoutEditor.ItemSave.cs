using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Keeps items where they are
// across a script recompile, saved like the party position (owner 2026-12-25).
public partial class ViewportLayoutEditor
{
  private const string PrefsItemStateKey = "ViewportLayoutEditor.ItemState";

  // Owner 2026-12-27: a Champion Overview reset puts every item on every
  // level back to the start of the game: dungeon items where they were, each
  // champion with the original items only.
  private void ResetAllItems()
  {
    ClearPointerItem();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    itemState.Instances.Clear();
    itemState.StartingItemIds.Clear();
    itemState.RemovedStartingItems.Clear();
    itemState.StartingItemSlots.Clear();
    itemState.ReceivedItems.Clear();
    itemState.WorldItems.Clear();
    previewPickedFloorItemIds.Clear();
    previewMovedFloorItems.Clear();
    previewMovedFloorItemOrder.Clear();
    previewChampionFloorIds.Clear();
    previewRemovedTorchHolderKeys.Clear();
    previewDroppedTorches.Clear();
    previewDroppedTorchOrder.Clear();
    previewItemCharges.Clear();
    previewPotionPower?.Clear();
    suspendedThrownItems.Clear();
    genericThrowsInFlight.Clear();
    deadChampionDrops.Clear();
    deadChampionDropPlace.Clear();
    SaveDeadDrops();
    foreach (HeroDefinition hero in HeroDatabase.Heroes) EmptyStartingFlasks(hero);
    s_pickupFloorCorner.Clear();
    lastKeyUndo = null;
    SaveItemSession();
    lastDoorVisualSignature = null;
  }

  // No champion starts with a potion, so a potion among the starting items is a
  // flask filled in play: a reset empties it again.
  private void EmptyStartingFlasks(HeroDefinition hero)
  {
    if (hero?.StartingItems == null) return;
    foreach (HeroStartingItem item in hero.StartingItems)
      if (GetChampionStartingItemName(item).EndsWith(" Potion", System.StringComparison.OrdinalIgnoreCase))
        item.ObjectType = "Empty Flask";
  }

  // A champion's flask named as a potion but with no power stored cannot be
  // drunk or filled: it is an Empty Flask again.
  private void EmptyFlasksWithoutPower()
  {
    foreach (ItemInstance item in previewItemInstances.Values)
    {
      if (string.IsNullOrEmpty(item.SourceChampion)
          || !item.ItemType.EndsWith(" Potion", System.StringComparison.OrdinalIgnoreCase)
          || TryGetPotionPower(item.InstanceId, out _)) continue;
      item.ItemType = "Empty Flask";
      HeroDefinition source = HeroDatabase.GetByName(item.SourceChampion);
      if (source?.StartingItems != null && item.SourceIndex >= 0
          && item.SourceIndex < source.StartingItems.Count)
        source.StartingItems[item.SourceIndex].ObjectType = "Empty Flask";
      if (previewMovedFloorItems.TryGetValue(item.InstanceId, out FloorItemPlacement lying))
        lying.type = "Empty Flask";
    }
  }

  private void SaveItemSession()
  {
    var saved = new SavedItemState();
    saved.CaptureCarried(itemState);
    saved.pickedFloorIds.AddRange(previewPickedFloorItemIds);
    foreach (string id in previewMovedFloorItemOrder)
      if (previewMovedFloorItems.TryGetValue(id, out FloorItemPlacement item))
        saved.floorItems.Add(item);
    foreach (var pair in previewChampionFloorIds)
      saved.floorChampionItems.Add(new SavedItemState.Carried {
        key = pair.Key, hero = pair.Value.heroName, index = pair.Value.itemIndex,
        x = pair.Value.previousSlot.x, y = pair.Value.previousSlot.y });
    saved.championFloorSerial = previewChampionFloorSerial;
    saved.emptiedTorchHolders.AddRange(previewRemovedTorchHolderKeys);
    foreach (string id in previewDroppedTorchOrder)
      if (previewDroppedTorches.TryGetValue(id, out DroppedTorch torch))
        saved.droppedTorches.Add(new FloorItemPlacement {
          instanceId = torch.id, level = torch.level, x = torch.x, y = torch.y,
          cell = torch.corner });
    foreach (var pair in previewItemCharges)
      saved.charges.Add(new SavedItemState.Number { key = pair.Key, value = pair.Value });
    if (previewPotionPower != null)
      foreach (var pair in previewPotionPower)
        saved.potionPowers.Add(new SavedItemState.Number { key = pair.Key, value = pair.Value });

    // A dungeon item on the mouse pointer cannot stay there over a recompile:
    // it is saved as lying on the party's tile.
    string heldId = previewHeldFloorItemId ?? previewHeldTorchId;
    if (heldId != null && previewItemInstances.TryGetValue(heldId, out ItemInstance held)
        && held.Location == "Cursor")
    {
      string corner = FloorCornerForFacing(previewFacing, false);
      saved.floorItems.Add(new FloorItemPlacement {
        instanceId = heldId, type = held.ItemType, level = previewDungeonLevel,
        x = previewX, y = previewY, cell = corner });
    }

    string json = JsonUtility.ToJson(saved);
    // Change the held item's record in a copy, not in the live one.
    if (heldId != null)
    {
      SavedItemState copy = JsonUtility.FromJson<SavedItemState>(json);
      foreach (ItemInstance item in copy.instances)
        if (item.InstanceId == heldId && item.Location == "Cursor")
        {
          item.Location = "Floor";
          item.Level = previewDungeonLevel;
          item.TileX = previewX;
          item.TileY = previewY;
          item.FloorCorner = FloorCornerForFacing(previewFacing, false);
        }
      json = JsonUtility.ToJson(copy);
    }
    EditorPrefs.SetString(PrefsItemStateKey, json);
  }

  // The item records survive a recompile but HeroDatabase starts again with the
  // original names. Put back the names that changed in play, e.g. an Empty Flask
  // made into a potion, so the hand and a throw show the same item.
  private void RestoreChampionItemNames()
  {
    foreach (ItemInstance item in previewItemInstances.Values)
    {
      if (string.IsNullOrEmpty(item.SourceChampion)) continue;
      HeroDefinition source = HeroDatabase.GetByName(item.SourceChampion);
      if (source?.StartingItems == null || item.SourceIndex < 0
          || item.SourceIndex >= source.StartingItems.Count) continue;
      HeroStartingItem starting = source.StartingItems[item.SourceIndex];
      if (NormalizeChampionAssetKey(GetChampionStartingItemName(starting))
          != NormalizeChampionAssetKey(item.ItemType))
        starting.ObjectType = item.ItemType;
    }
  }

  private void RestoreItemSession()
  {
    string json = EditorPrefs.GetString(PrefsItemStateKey, string.Empty);
    if (string.IsNullOrEmpty(json)) return;
    SavedItemState saved = JsonUtility.FromJson<SavedItemState>(json);
    if (saved == null)
    {
      Debug.LogError("ITEM SAVE: could not read the saved items.");
      return;
    }
    saved.RestoreCarried(itemState);
    RestoreChampionItemNames();
    previewPickedFloorItemIds.Clear();
    foreach (string id in saved.pickedFloorIds) previewPickedFloorItemIds.Add(id);
    previewMovedFloorItems.Clear();
    previewMovedFloorItemOrder.Clear();
    foreach (FloorItemPlacement item in saved.floorItems)
    {
      previewMovedFloorItems[item.instanceId] = item;
      previewMovedFloorItemOrder.Add(item.instanceId);
    }
    previewChampionFloorIds.Clear();
    foreach (var c in saved.floorChampionItems)
      previewChampionFloorIds[c.key] = new ChampionFloorIdentity {
        heroName = c.hero, itemIndex = c.index, previousSlot = new Vector2Int(c.x, c.y) };
    previewChampionFloorSerial = saved.championFloorSerial;
    previewRemovedTorchHolderKeys.Clear();
    foreach (string id in saved.emptiedTorchHolders) previewRemovedTorchHolderKeys.Add(id);
    previewDroppedTorches.Clear();
    previewDroppedTorchOrder.Clear();
    foreach (FloorItemPlacement torch in saved.droppedTorches)
    {
      previewDroppedTorches[torch.instanceId] = new DroppedTorch {
        id = torch.instanceId, level = torch.level, x = torch.x, y = torch.y,
        corner = torch.cell };
      previewDroppedTorchOrder.Add(torch.instanceId);
    }
    previewItemCharges.Clear();
    foreach (var n in saved.charges) previewItemCharges[n.key] = n.value;
    previewPotionPower = new Dictionary<string, int>();
    foreach (var n in saved.potionPowers) previewPotionPower[n.key] = n.value;
    EmptyFlasksWithoutPower();
    RemoveFloorBones();
    ReturnDeadItemsAfterReload();
  }

  // Owner 2027-01-01: after a recompile no champion's bones stay on the ground.
  private void RemoveFloorBones()
  {
    foreach (string id in new List<string>(previewMovedFloorItemOrder))
      if (previewMovedFloorItems.TryGetValue(id, out FloorItemPlacement item)
          && IsChampionBones(item.type))
        RemoveItemEverywhere(id);
  }

  // Owner 2027-01-01: after a recompile every dead champion lives again, with
  // full health (also when a saved Dos Ref state still had him dead).
  private void ReviveDeadChampionsAfterReload()
  {
    foreach (string name in new List<string>(previewChampionHealth.Keys))
    {
      if (previewChampionHealth[name] > 0) continue;
      previewChampionHealth.Remove(name);
      CurePreviewPoison(name);
    }
  }

  private const string PrefsDeadDropsKey = "ViewportLayoutEditor.DeadDrops";

  // One line per dropped item: id, x, y, level, hero, slot x, slot y.
  private void SaveDeadDrops()
  {
    var lines = new List<string>();
    foreach (var pair in deadChampionDrops)
    {
      Vector3Int place = deadChampionDropPlace[pair.Key];
      foreach (var (id, slot) in pair.Value)
        lines.Add(id + "\t" + place.x + "\t" + place.y + "\t" + place.z + "\t"
            + pair.Key + "\t" + slot.x + "\t" + slot.y);
    }
    EditorPrefs.SetString(PrefsDeadDropsKey, string.Join("\n", lines));
  }

  // Owner 2027-01-01: after a recompile the dead champion is alive again, so
  // what still lies where he died goes back to him, as on Revive. Nothing he
  // carried is deleted.
  private void ReturnDeadItemsAfterReload()
  {
    string text = EditorPrefs.GetString(PrefsDeadDropsKey, string.Empty);
    if (string.IsNullOrEmpty(text)) return;
    deadChampionDrops.Clear();
    deadChampionDropPlace.Clear();
    foreach (string line in text.Split('\n'))
    {
      string[] part = line.Split('\t');
      if (part.Length != 7 || !int.TryParse(part[1], out int x) || !int.TryParse(part[2], out int y)
          || !int.TryParse(part[3], out int level) || !int.TryParse(part[5], out int slotX)
          || !int.TryParse(part[6], out int slotY)) continue;
      if (!deadChampionDrops.TryGetValue(part[4], out var dropped))
        deadChampionDrops[part[4]] = dropped = new List<(string id, Vector2Int slot)>();
      dropped.Add((part[0], new Vector2Int(slotX, slotY)));
      deadChampionDropPlace[part[4]] = new Vector3Int(x, y, level);
    }
    EditorApplication.delayCall += () =>
    {
      if (this == null) return;
      foreach (string name in new List<string>(deadChampionDrops.Keys))
      {
        HeroDefinition hero = HeroDatabase.GetByName(name);
        if (hero != null) ReturnDeadChampionItems(hero);
      }
      SaveItemSession();
      RefreshEditModePreview();
      Repaint();
    };
  }
}
