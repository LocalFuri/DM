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

  private void OpenSaveSlots()
  {
    if (this == null || EditorWindow.HasOpenInstances<DmSaveSlotsWindow>()) return;
    DmSaveSlotsWindow.Open(this, CaptureGameViewPicture());
  }

  // The game as it looks with the inventory closed, 320x200, bottom row first.
  private Color32[] CaptureGameViewPicture()
  {
    bool sheet = championSheetVisible;
    championSheetVisible = false;
    Color32[] picture = null;
    try
    {
      EnsureEditModePreviewTexture();
      ComposeEditModePreview();
      if (editModePreviewTexture != null) picture = editModePreviewTexture.GetPixels32();
    }
    finally
    {
      championSheetVisible = sheet;
      RefreshEditModePreview();
    }
    return picture;
  }
}
