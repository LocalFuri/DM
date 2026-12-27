using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). The diskette on the champion
// sheet opens the save slot screen (owner 2026-12-27).
public partial class ViewportLayoutEditor
{
  // Screen coordinates (320x200): the diskette, right of the dismiss icon.
  private bool TryHandleSaveMenuClick(float x, float y)
  {
    if (!championSheetVisible || reincarnationNaming
        || x < 179f || x >= 192f || y < 33f || y >= 46f)
      return false;
    if (HasAnyItemOnCursor())
      ShowInfo("PUT THE ITEM DOWN FIRST");
    else
      EditorApplication.delayCall += OpenSaveSlots; // not from inside the click
    return true;
  }

  // After a save the inventory closes too, without the exit sound (owner
  // 2026-12-27).
  public void CloseSheetAfterSave() => CloseChampionSheet(false);

  private void OpenSaveSlots()
  {
    if (this == null || EditorWindow.HasOpenInstances<DmSaveSlotsWindow>()) return;
    Color32[] view = CaptureGameViewPicture();
    Color32[][] inventories = CaptureInventoryPictures(out Color32[][] eyes);
    DmSaveSlotsWindow.Open(this, view, inventories, eyes);
  }

  // The game as it looks with the inventory closed, 320x200, bottom row first.
  private Color32[] CaptureGameViewPicture()
  {
    bool sheet = championSheetVisible;
    championSheetVisible = false;
    try
    {
      return ComposePicture();
    }
    finally
    {
      championSheetVisible = sheet;
      RefreshEditModePreview();
    }
  }

  // The inventory of each living champion, by status box from the left (0-3),
  // so a click on that box in a save slot can show it (owner 2026-12-27).
  // "eyes" holds the same inventory with the statistics the Eye shows.
  private Color32[][] CaptureInventoryPictures(out Color32[][] eyes)
  {
    var pictures = new Color32[4][];
    eyes = new Color32[4][];
    bool eyeStats = championEyeStatsVisible, eyeMoved = championEyeMoved,
        eyeMiddle = championEyeMiddle, eyePressed = championEyePressed;
    bool sheet = championSheetVisible;
    string name = championSheetName;
    try
    {
      for (int column = 0; column < pictures.Length; column++)
      {
        var hero = GetResurrectedPartyChampion(GetPartySlotAtStatusColumn(column));
        if (hero == null || GetPreviewChampionHealth(hero) <= 0) continue;
        championSheetVisible = true;
        championSheetName = hero.Name;
        championEyeStatsVisible = championEyeMoved = championEyePressed = false;
        championEyeMiddle = eyeMiddle;
        pictures[column] = ComposePicture();
        // As while the left button is held on the Eye.
        championEyeStatsVisible = championEyeMoved = championEyePressed = true;
        championEyeMiddle = false;
        eyes[column] = ComposePicture();
      }
    }
    finally
    {
      championSheetVisible = sheet;
      championSheetName = name;
      championEyeStatsVisible = eyeStats;
      championEyeMoved = eyeMoved;
      championEyeMiddle = eyeMiddle;
      championEyePressed = eyePressed;
      RefreshEditModePreview();
    }
    return pictures;
  }

  private Color32[] ComposePicture()
  {
    EnsureEditModePreviewTexture();
    ComposeEditModePreview();
    return editModePreviewTexture != null ? editModePreviewTexture.GetPixels32() : null;
  }
}
