using DM.Dungeon;
using UnityEditor;

// Part of ViewportLayoutEditor (partial class). What the game remembers once the
// party has gone west through the Hall of Champions portcullis at level 0 (5,9):
// the portcullis stays open and dungeon items are not reset to original again
// (owner 2026-12-27). Tools > Reset Items starts over.
public partial class ViewportLayoutEditor
{
  private const string HallPortcullisKey = "ViewportLayoutEditor.HallPortcullisPassed";
  private const int HallPortcullisX = 5, HallPortcullisY = 9;

  private static bool HallPortcullisPassed => EditorPrefs.GetBool(HallPortcullisKey, false);

  // Call for a party step, before the position changes.
  private void NoteHallPortcullisPassage(int fromX, int fromY, int toX, int toY)
  {
    if (previewDungeonLevel != 0 || HallPortcullisPassed) return;
    if (fromX == HallPortcullisX + 1 && fromY == HallPortcullisY
        && toX == HallPortcullisX && toY == HallPortcullisY)
      EditorPrefs.SetBool(HallPortcullisKey, true);
  }

  private void ApplyRememberedDoors(DungeonMap map, int level)
  {
    ApplyDosRefDoors(map, level);
    if (level != 0 || !HallPortcullisPassed) return;
    if (!map.SetDoorOpen(HallPortcullisX, HallPortcullisY))
      UnityEngine.Debug.LogError("GAME STATE: no door at the Hall portcullis square.");
  }

  [MenuItem("Tools/Reset Items", false, 119)]
  private static void ResetItemsMenu()
  {
    ViewportLayoutEditor window = FindOverviewSource();
    if (window == null)
    {
      EditorUtility.DisplayDialog("Reset Items", "Open ViewEdit first.", "OK");
      return;
    }
    string question = "Put every item on every level, and everything the champions carry, "
        + "back to the original?";
    if (HallPortcullisPassed)
      question += " The party has already left the Hall: this also forgets that "
          + "and starts over.";
    if (!EditorUtility.DisplayDialog("Reset Items", question, "Reset", "Cancel")) return;

    bool wasPassed = HallPortcullisPassed;
    EditorPrefs.DeleteKey(HallPortcullisKey);
    if (wasPassed && window.previewDungeonLevel == 0)
      window.previewMiniMap?.ResetDoorsToInitialState();
    if (wasPassed) window.rememberedLevels.Remove(0);
    window.ResetAllItems();
    ShowInfo("ITEMS RESET");
    window.RefreshOverviewSource();
  }
}
