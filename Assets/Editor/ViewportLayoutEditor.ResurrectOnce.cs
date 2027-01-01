using DM.Heroes;
using UnityEditor;

// TEMPORARY (owner 2026-12-31): presses Champion Overview > Resurrect once, so
// the party has its own values again instead of the copied DOS ones. Delete
// this file and its delayCall in ViewportLayoutEditor.cs afterwards.
public partial class ViewportLayoutEditor
{
  private const string ResurrectOnceKey = "DM.ResurrectPartyOnce.2026-12-31";

  private const string DropClubOnceKey = "DM.DropClubOnce.2026-12-31";

  // Owner 2026-12-31: one new Club on the floor in front of the party.
  private void DropClubOnce()
  {
    if (this == null || EditorPrefs.GetBool(DropClubOnceKey, false)) return;
    int before = previewMovedFloorItemOrder.Count;
    DropTestItem("Club");
    if (previewMovedFloorItemOrder.Count == before) return; // try at the next opening
    EditorPrefs.SetBool(DropClubOnceKey, true);
    SaveItemSession();
  }

  private const string DropFlaskOnceKey = "DM.DropFlaskOnce.2027-01-01";

  // Owner 2027-01-01: one new Empty Flask on the floor in front of the party.
  private void DropFlaskOnce()
  {
    if (this == null || EditorPrefs.GetBool(DropFlaskOnceKey, false)) return;
    int before = previewMovedFloorItemOrder.Count;
    DropTestItem("Empty Flask");
    if (previewMovedFloorItemOrder.Count == before) return; // try at the next opening
    EditorPrefs.SetBool(DropFlaskOnceKey, true);
    SaveItemSession();
  }

  private const string RestoreItemsOnceKey = "DM.RestoreLostItemsOnce.2027-01-01";

  // Owner 2027-01-01: starting items whose record was deleted go back to the
  // party champions. Items that still exist anywhere are not copied.
  private void RestoreLostStartingItemsOnce()
  {
    if (this == null || EditorPrefs.GetBool(RestoreItemsOnceKey, false)
        || GetResurrectedPartyChampion(0) == null) return;
    EditorPrefs.SetBool(RestoreItemsOnceKey, true);
    int restored = 0;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.StartingItems == null
          || !previewRemovedChampionItemIndexes.TryGetValue(hero.Name, out var removed)) continue;
      for (int index = 0; index < hero.StartingItems.Count; index++)
      {
        string source = ChampionItemSourceKey(hero.Name, index);
        if (!removed.Contains(index)
            || !previewChampionItemInstanceIds.TryGetValue(source, out string id)
            || previewItemInstances.ContainsKey(id)) continue;
        removed.Remove(index);
        previewChampionItemInstanceIds.Remove(source);
        HeroStartingItem item = hero.StartingItems[index];
        if (GetChampionStartingItemName(item).EndsWith(" Potion", System.StringComparison.OrdinalIgnoreCase))
          item.ObjectType = "Empty Flask";
        restored++;
      }
    }
    UnityEngine.Debug.LogWarning("RESTORE ITEMS: " + restored + " starting items returned to the party.");
    SaveItemSession();
    RefreshEditModePreview();
    Repaint();
  }

  private void ResurrectPartyOnce()
  {
    RestoreLostStartingItemsOnce();
    DropClubOnce();
    DropFlaskOnce();
    if (this == null || EditorPrefs.GetBool(ResurrectOnceKey, false)
        || GetResurrectedPartyChampion(0) == null) return;
    EditorPrefs.SetBool(ResurrectOnceKey, true);
    ResetOverviewChampions(-1, false);
  }
}
