using System.Collections.Generic;
using DM.Champions;
using UnityEditor;
using UnityEngine;

// TEMPORARY (owner 2026-12-30): one-time removal of everything killed monsters
// left behind, before the parallel DOS / Unity run. Delete this file afterwards.
// Items that belong to the dungeon or came from the item list are kept.
public partial class ViewportLayoutEditor
{
  [MenuItem("Tools/Reset Monster Drops (once)", false, 126)]
  private static void ResetMonsterDropsMenu()
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null) Debug.LogWarning("RESET MONSTER DROPS: open ViewEdit first.");
    else window.ResetMonsterDrops();
  }

  private void ResetMonsterDrops()
  {
    if (previewHeldFloorItemId != null)
    {
      Debug.LogWarning("RESET MONSTER DROPS: put down the item on the mouse pointer first.");
      return;
    }
    const string prefix = "monster-drop:";
    var ids = new HashSet<string>();
    foreach (string id in previewItemInstances.Keys)
      if (id.StartsWith(prefix, System.StringComparison.Ordinal)) ids.Add(id);
    foreach (string id in previewMovedFloorItems.Keys)
      if (id.StartsWith(prefix, System.StringComparison.Ordinal)) ids.Add(id);

    foreach (string id in ids)
    {
      previewItemInstances.Remove(id);
      itemState.WorldItems.Remove(id); // carried by a champion
      previewMovedFloorItems.Remove(id);
      previewMovedFloorItemOrder.Remove(id);
      previewPickedFloorItemIds.Remove(id);
      previewItemCharges.Remove(id);
    }
    SaveItemSession();
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    Debug.Log("RESET MONSTER DROPS: removed " + ids.Count + " item(s).");
  }
}
