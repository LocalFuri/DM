using System.IO;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-18: save the exact
// 224x136 dungeon viewport of the ViewEdit preview as a PNG in C:\download.
// Menu: Tools/DM/Save Viewport Screenshot (224x136), hotkey F12.
// The viewport sits at screen X=0, Y=33 of the 320x200 frame (same as the
// click area test in the items code); texture rows run bottom to top.

public partial class ViewportLayoutEditor
{
  private const string ViewportScreenshotFolder = "C:/download";
  private const int ViewportScreenshotScreenTop = 33;

  [MenuItem("Tools/DM/Save Viewport Screenshot (224x136) _F12")]
  private static void SaveViewportScreenshotMenu()
  {
    ViewportLayoutEditor[] windows = Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    if (windows == null || windows.Length == 0)
    {
      Debug.LogError("SCREENSHOT: ViewEdit window is not open; nothing saved.");
      return;
    }
    windows[0].SaveViewportScreenshot();
  }

  // Tools/DM/Capture Throw Frames: one 224x136 PNG per flight stage of every
  // throw, in C:/download/throw (for measuring flight sprites).
  private const string CaptureThrowFramesPref = "DM.CaptureThrowFrames";
  private readonly System.Collections.Generic.Dictionary<string, int> capturedThrowStages
      = new System.Collections.Generic.Dictionary<string, int>();

  [MenuItem("Tools/Capture Throw Frames &c")]
  private static void ToggleCaptureThrowFrames()
  {
    EditorPrefs.SetBool(CaptureThrowFramesPref, !EditorPrefs.GetBool(CaptureThrowFramesPref, false));
  }

  [MenuItem("Tools/Capture Throw Frames &c", true)]
  private static bool ToggleCaptureThrowFramesValidate()
  {
    Menu.SetChecked("Tools/Capture Throw Frames", EditorPrefs.GetBool(CaptureThrowFramesPref, false));
    return true;
  }

  private void CaptureThrowFrame(SuspendedThrownItem item)
  {
    if (item == null || item.silentWallDrop || !EditorPrefs.GetBool(CaptureThrowFramesPref, false)) return;
    if (capturedThrowStages.TryGetValue(item.id, out int done) && done == item.flightStage) return;
    capturedThrowStages[item.id] = item.flightStage;
    string name = "Throw_" + (item.itemType ?? "item").Replace(' ', '_') + "_"
        + (item.right ? "R" : "L") + "_" + item.id + "_s" + item.flightStage.ToString("00") + ".png";
    SaveViewportScreenshot("throw/" + name, true);
  }

  private void SaveViewportScreenshot(string customName = null, bool quiet = false)
  {
    if (editModePreviewTexture == null
        || editModePreviewTexture.width != PreviewWidth
        || editModePreviewTexture.height != PreviewHeight)
    {
      Debug.LogError("SCREENSHOT: no ViewEdit preview frame yet; nothing saved.");
      return;
    }
    try
    {
      Color32[] frame = editModePreviewTexture.GetPixels32();
      var shot = new Color32[DungeonViewportWidth * DungeonViewportHeight];
      int transparentCount = 0, cyanCount = 0, cyanMinX = 9999, cyanMaxX = -1, cyanMinY = 9999, cyanMaxY = -1;
      string transparentSample = "";
      // Output row r (bottom first) is frame row (PreviewHeight - 1 - top - (H - 1 - r)).
      int firstRow = PreviewHeight - ViewportScreenshotScreenTop - DungeonViewportHeight;
      for (int r = 0; r < DungeonViewportHeight; r++)
        for (int x = 0; x < DungeonViewportWidth; x++)
        {
          Color32 c = frame[(firstRow + r) * PreviewWidth + x];
          if (c.a != 255)
          {
            transparentCount++;
            if (transparentCount <= 3)
              transparentSample += " (" + x + "," + (DungeonViewportHeight - 1 - r) + ")=" + c.r + "," + c.g + "," + c.b + "," + c.a;
          }
          c.a = 255;
          if (c.r == 0 && c.g == 255 && c.b == 255)
          {
            cyanCount++;
            int sy = DungeonViewportHeight - 1 - r;
            cyanMinX = Mathf.Min(cyanMinX, x); cyanMaxX = Mathf.Max(cyanMaxX, x);
            cyanMinY = Mathf.Min(cyanMinY, sy); cyanMaxY = Mathf.Max(cyanMaxY, sy);
          }
          shot[r * DungeonViewportWidth + x] = c;
        }

      var texture = new Texture2D(DungeonViewportWidth, DungeonViewportHeight,
          TextureFormat.RGBA32, false);
      texture.SetPixels32(shot);
      texture.Apply(false);
      byte[] png = texture.EncodeToPNG();
      Object.DestroyImmediate(texture);

      Directory.CreateDirectory(ViewportScreenshotFolder);
      string name = customName ?? "DM_L" + previewDungeonLevel + "_" + previewX + "_" + previewY + "_"
          + previewFacing + "_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
      string path = ViewportScreenshotFolder + "/" + name;
      Directory.CreateDirectory(Path.GetDirectoryName(path));
      File.WriteAllBytes(path, png);
      if (!quiet) Debug.Log("SCREENSHOT: saved " + DungeonViewportWidth + "x" + DungeonViewportHeight
          + " viewport to " + path + " | pixels with alpha<255: " + transparentCount + transparentSample
          + " | pure cyan pixels: " + cyanCount + (cyanCount > 0 ? " x " + cyanMinX + ".." + cyanMaxX + " y " + cyanMinY + ".." + cyanMaxY : ""));
    }
    catch (System.Exception ex)
    {
      Debug.LogError("SCREENSHOT: could not save: " + ex.Message);
    }
  }
}
