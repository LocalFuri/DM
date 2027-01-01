using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Testing help, owner 2026-12-31:
// after a script recompile the tested weapon goes back into Wuuf's action hand.
// Owner 2027-01-01: the tested weapon is now the Dagger (before: Falchion, Club).
// Owner 2027-01-01: a thrown Leather Jerkin goes back to Wuuf too, into the slot
// it was thrown from, or else a free all-purpose slot.
// Every other item stays where it was.
public partial class ViewportLayoutEditor
{
  private void ReturnClubToWuuf()
  {
    if (this == null || Application.isPlaying) return;
    HeroDefinition wuuf = null;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero != null && NormalizeChampionAssetKey(hero.Name).StartsWith("WUUF",
          System.StringComparison.Ordinal)) wuuf = hero;
    }
    if (wuuf == null) return;

    int x = ChampionSheetRightHandX, y = ChampionSheetRightHandY; // action hand
    string dagger = LastMovedFloorItemId("DAGGER");
    if (dagger != null && IsChampionHandEmpty(wuuf.Name, x, y))
      ReturnFloorItemToChampion(dagger, wuuf, new Vector2Int(x, y));

    string jerkin = LastMovedFloorItemId("LEATHERJERKIN");
    if (jerkin == null) return;
    if (previewChampionFloorIds.TryGetValue(jerkin, out ChampionFloorIdentity before)
        && before.previousSlot.x >= 0
        && IsChampionHandEmpty(wuuf.Name, before.previousSlot.x, before.previousSlot.y))
      ReturnFloorItemToChampion(jerkin, wuuf, before.previousSlot);
    else if (TryFindFreeChampionBackpackSlot(wuuf, out Vector2Int packSlot))
      ReturnFloorItemToChampion(jerkin, wuuf, packSlot);
  }

  // The item of this kind that was put down or thrown last, or null.
  private string LastMovedFloorItemId(string typeKey)
  {
    for (int i = previewMovedFloorItemOrder.Count - 1; i >= 0; i--)
      if (previewMovedFloorItems.TryGetValue(previewMovedFloorItemOrder[i], out FloorItemPlacement moved)
          && NormalizeChampionAssetKey(moved.type) == typeKey) return moved.instanceId;
    return null;
  }

  private void ReturnFloorItemToChampion(string id, HeroDefinition wuuf, Vector2Int slot)
  {
    FloorItemPlacement item = previewMovedFloorItems[id];
    System.Action restorePointer = KeepPointerItem();
    ClearPointerItem();
    if (previewChampionFloorIds.TryGetValue(id, out ChampionFloorIdentity identity))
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
    if (TrySwapHeldItemWithSlot(wuuf, slot.x, slot.y))
    {
      previewMovedFloorItems.Remove(id);
      previewMovedFloorItemOrder.Remove(id);
      previewChampionFloorIds.Remove(id);
      SaveItemSession();
    }
    else Debug.LogWarning("KEEP WEAPON: could not return " + item.type + " to " + wuuf.Name + ".");
    restorePointer();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }
}
