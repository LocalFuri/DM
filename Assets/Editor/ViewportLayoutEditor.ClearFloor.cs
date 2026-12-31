using System.Collections.Generic;
using DM.Champions;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Tools > Clear Floor Items,
// Alt+C (owner 2026-12-31): removes what lies on the floor, on every level,
// that was not there at the start of the game. Dungeon items that were moved go
// back to their original place. What champions carry is not touched.
public partial class ViewportLayoutEditor
{
  [MenuItem("Tools/Clear Floor Items &c", false, 106)]
  private static void ClearFloorItemsMenu()
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null)
    {
      EditorUtility.DisplayDialog("Clear Floor Items", "Open ViewEdit first.", "OK");
      return;
    }
    window.ClearFloorItems();
  }

  private void ClearFloorItems()
  {
    var original = new HashSet<string>();
    foreach (FloorItemPlacement item in HallOfChampionsFloorItems)
      original.Add(GetFloorItemInstanceId(item));

    var ids = new HashSet<string>(previewMovedFloorItems.Keys);
    ids.UnionWith(previewDroppedTorches.Keys);
    // What is on the mouse pointer is not on the floor.
    ids.Remove(previewHeldFloorItemId ?? string.Empty);
    ids.Remove(previewHeldTorchId ?? string.Empty);

    foreach (string id in ids)
    {
      RemoveItemEverywhere(id);
      if (original.Contains(id)) previewPickedFloorItemIds.Remove(id);
    }
    SaveItemSession();
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    ShowInfo("FLOOR CLEARED");
    Debug.Log("CLEAR FLOOR ITEMS: " + ids.Count + " item(s) cleared.");
  }
}
