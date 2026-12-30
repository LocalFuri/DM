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

  [MenuItem("Tools/DM/Save Viewport Screenshot (224x136) _F12", false, 105)]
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

  // Owner 2026-12-23: the whole native 320x200 ViewEdit frame, Shift+F12.
  [MenuItem("Tools/Save Native Screenshot (320x200) #F12", false, 122)]
  private static void SaveNativeScreenshotMenu()
  {
    ViewportLayoutEditor[] windows = Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    if (windows == null || windows.Length == 0)
    {
      Debug.LogError("SCREENSHOT: ViewEdit window is not open; nothing saved.");
      return;
    }
    windows[0].SaveNativeScreenshot();
  }

  private void SaveNativeScreenshot()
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
      for (int i = 0; i < frame.Length; i++)
        frame[i].a = 255;
      var texture = new Texture2D(PreviewWidth, PreviewHeight, TextureFormat.RGBA32, false);
      texture.SetPixels32(frame);
      texture.Apply(false);
      byte[] png = texture.EncodeToPNG();
      Object.DestroyImmediate(texture);

      Directory.CreateDirectory(ViewportScreenshotFolder);
      string path = ViewportScreenshotFolder + "/DM_Native_"
          + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
      File.WriteAllBytes(path, png);
      Debug.Log("SCREENSHOT: saved " + PreviewWidth + "x" + PreviewHeight + " frame to " + path);
    }
    catch (System.Exception ex)
    {
      Debug.LogError("SCREENSHOT: could not save: " + ex.Message);
    }
  }

  // Tools/Capture Throw Frames (Alt+T): toggles an AVI recording of the 224x136
  // dungeon viewport, 70 fps (as the DOS clips), uncompressed 24-bit, saved in C:/download as
  // DM_Throw_<time>.avi when switched off.
  private const int ThrowAviFps = 70;
  private static System.IO.FileStream s_aviStream;
  private static string s_aviPath;
  private static int s_aviFrames;
  private static double s_aviStart;
  private static readonly System.Collections.Generic.List<int> s_aviOffsets
      = new System.Collections.Generic.List<int>();

  [MenuItem("Tools/Capture Throw Frames &t", false, 102)]
  private static void ToggleCaptureThrowFrames()
  {
    if (s_aviStream != null) { StopThrowAvi(); return; }
    Directory.CreateDirectory(ViewportScreenshotFolder);
    s_aviPath = ViewportScreenshotFolder + "/DM_Throw_"
        + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".avi";
    s_aviStream = new FileStream(s_aviPath, FileMode.Create, FileAccess.ReadWrite);
    s_aviFrames = 0;
    s_aviOffsets.Clear();
    s_aviStart = EditorApplication.timeSinceStartup;
    WriteAviHeader();
    EditorApplication.update += AviUpdate;
    AssemblyReloadEvents.beforeAssemblyReload += StopThrowAvi;
  }

  [MenuItem("Tools/Capture Throw Frames &t", true, 135)]
  private static bool ToggleCaptureThrowFramesValidate()
  {
    Menu.SetChecked("Tools/Capture Throw Frames", s_aviStream != null);
    return true;
  }

  private static void AviUpdate()
  {
    if (s_aviStream == null) return;
    // Frames the file should hold by now. A late editor update repeats the
    // current picture, so playback time stays equal to real time.
    int due = (int)((EditorApplication.timeSinceStartup - s_aviStart) * ThrowAviFps) + 1;
    if (s_aviFrames >= due) return;
    ViewportLayoutEditor[] windows = Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    if (windows == null || windows.Length == 0) return;
    Texture2D tex = windows[0].editModePreviewTexture;
    if (tex == null || tex.width != PreviewWidth || tex.height != PreviewHeight) return;
    Color32[] frame = tex.GetPixels32();
    int w = DungeonViewportWidth, h = DungeonViewportHeight;
    int firstRow = PreviewHeight - ViewportScreenshotScreenTop - h;
    byte[] data = new byte[w * h * 3];
    for (int r = 0; r < h; r++)          // bottom-up rows, as AVI stores them
      for (int x = 0; x < w; x++)
      {
        Color32 c = frame[(firstRow + r) * PreviewWidth + x];
        int i = (r * w + x) * 3;
        data[i] = c.b; data[i + 1] = c.g; data[i + 2] = c.r;
      }
    var bw = new BinaryWriter(s_aviStream);
    while (s_aviFrames < due)
    {
      s_aviOffsets.Add((int)s_aviStream.Position - 220);
      bw.Write(new byte[] { (byte)'0', (byte)'0', (byte)'d', (byte)'b' });
      bw.Write(data.Length);
      bw.Write(data);
      s_aviFrames++;
    }
  }

  private static void AviFourCC(BinaryWriter bw, string cc)
  {
    bw.Write(System.Text.Encoding.ASCII.GetBytes(cc));
  }

  private static void WriteAviHeader()
  {
    int w = DungeonViewportWidth, h = DungeonViewportHeight, size = w * h * 3;
    var bw = new BinaryWriter(s_aviStream);
    AviFourCC(bw, "RIFF"); bw.Write(0); AviFourCC(bw, "AVI ");
    AviFourCC(bw, "LIST"); bw.Write(192); AviFourCC(bw, "hdrl");
    AviFourCC(bw, "avih"); bw.Write(56);
    bw.Write(1000000 / ThrowAviFps); bw.Write(size * ThrowAviFps); bw.Write(0);
    bw.Write(0x10); bw.Write(0); bw.Write(0); bw.Write(1); bw.Write(size);
    bw.Write(w); bw.Write(h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
    AviFourCC(bw, "LIST"); bw.Write(116); AviFourCC(bw, "strl");
    AviFourCC(bw, "strh"); bw.Write(56);
    AviFourCC(bw, "vids"); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
    bw.Write(1); bw.Write(ThrowAviFps); bw.Write(0); bw.Write(0); bw.Write(size);
    bw.Write(-1); bw.Write(0); bw.Write((short)0); bw.Write((short)0);
    bw.Write((short)w); bw.Write((short)h);
    AviFourCC(bw, "strf"); bw.Write(40);
    bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24);
    bw.Write(0); bw.Write(size); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
    AviFourCC(bw, "LIST"); bw.Write(0); AviFourCC(bw, "movi");
  }

  private static void StopThrowAvi()
  {
    if (s_aviStream == null) return;
    EditorApplication.update -= AviUpdate;
    AssemblyReloadEvents.beforeAssemblyReload -= StopThrowAvi;
    try
    {
      var bw = new BinaryWriter(s_aviStream);
      int idxPos = (int)s_aviStream.Position;
      AviFourCC(bw, "idx1"); bw.Write(16 * s_aviFrames);
      int size = DungeonViewportWidth * DungeonViewportHeight * 3;
      foreach (int off in s_aviOffsets)
      { AviFourCC(bw, "00db"); bw.Write(0x10); bw.Write(off); bw.Write(size); }
      int end = (int)s_aviStream.Position;
      s_aviStream.Position = 4; bw.Write(end - 8);
      s_aviStream.Position = 48; bw.Write(s_aviFrames);
      s_aviStream.Position = 140; bw.Write(s_aviFrames);
      s_aviStream.Position = 216; bw.Write(idxPos - 220);
      bw.Flush();
      Debug.Log("THROW AVI: saved " + s_aviFrames + " frames to " + s_aviPath);
    }
    catch (System.Exception ex) { Debug.LogError("THROW AVI: could not save: " + ex.Message); }
    finally { s_aviStream.Dispose(); s_aviStream = null; }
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
