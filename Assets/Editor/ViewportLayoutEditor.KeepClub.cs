using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Testing help, owner 2026-12-31:
// after a script recompile the tested weapon goes back into Wuuf's action hand.
// Owner 2027-01-01: the tested weapon is now the Falchion (before: the Club).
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
    int x = ChampionSheetRightHandX, y = ChampionSheetRightHandY; // action hand
    if (wuuf == null || !IsChampionHandEmpty(wuuf.Name, x, y)) return;

    // The Falchion that was put down or thrown last.
    string id = null;
    for (int i = previewMovedFloorItemOrder.Count - 1; i >= 0 && id == null; i--)
      if (previewMovedFloorItems.TryGetValue(previewMovedFloorItemOrder[i], out FloorItemPlacement moved)
          && NormalizeChampionAssetKey(moved.type) == "FALCHION") id = moved.instanceId;
    if (id == null) return;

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
    if (TrySwapHeldItemWithSlot(wuuf, x, y))
    {
      previewMovedFloorItems.Remove(id);
      previewMovedFloorItemOrder.Remove(id);
      previewChampionFloorIds.Remove(id);
      SaveItemSession();
    }
    else Debug.LogWarning("KEEP WEAPON: could not return the Falchion to " + wuuf.Name + ".");
    restorePointer();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }
}
