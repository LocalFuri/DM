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

  private void ResurrectPartyOnce()
  {
    DropClubOnce();
    if (this == null || EditorPrefs.GetBool(ResurrectOnceKey, false)
        || GetResurrectedPartyChampion(0) == null) return;
    EditorPrefs.SetBool(ResurrectOnceKey, true);
    ResetOverviewChampions(-1, false);
  }
}
