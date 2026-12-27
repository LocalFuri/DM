using DM.Rendering;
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
      if (picture != null) AddMovementArrowsToPicture(picture);
    }
    finally
    {
      championSheetVisible = sheet;
      RefreshEditModePreview();
    }
    return picture;
  }

  // The arrows are a separate UI image above the preview, so add them here.
  private void AddMovementArrowsToPicture(Color32[] picture)
  {
    ViewportPiece piece = FindMovementArrowsPiece();
    Texture2D art = graphics != null
        ? graphics.GetTexture(DM.Rendering.DungeonGraphicType.MovementArrows) : null;
    if (piece == null || art == null) return;
    int width = (int)DM.Rendering.MovementArrowsLayout.Width;
    int height = (int)DM.Rendering.MovementArrowsLayout.Height;

    // Through a RenderTexture: the art need not be marked readable.
    RenderTexture target = RenderTexture.GetTemporary(width, height, 0);
    RenderTexture previous = RenderTexture.active;
    Graphics.Blit(art, target);
    RenderTexture.active = target;
    var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
    copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
    Color32[] pixels = copy.GetPixels32();
    RenderTexture.active = previous;
    RenderTexture.ReleaseTemporary(target);
    DestroyImmediate(copy);

    int top = PreviewHeight - piece.Y - height;
    for (int y = 0; y < height; y++)
      for (int x = 0; x < width; x++)
      {
        Color32 pixel = pixels[(height - 1 - y) * width + x];
        if (pixel.a != 0) SetChampionSheetPixel(picture, piece.X + x, top + y, pixel);
      }
  }
}
