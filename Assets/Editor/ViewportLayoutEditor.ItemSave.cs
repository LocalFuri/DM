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
    s_pickupFloorCorner.Clear();
    lastKeyUndo = null;
    SaveItemSession();
    lastDoorVisualSignature = null;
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
  }
}
