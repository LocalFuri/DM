using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using DM.Dungeon;
using UnityEditor;
using UnityEngine;

// The save slot screen: fifteen slots with picture, date and time, over the whole
// Unity window (owner 2026-12-27). The game is frozen while it is open.
public sealed class DmSaveSlotsWindow : EditorWindow
{
  private const int Slots = 15, Columns = 5, Rows = Slots / Columns;
  private const string FontPath = "Assets/Art/Interface/Font/DOS_Interface_Font.bytes";

  // Not kept over a recompile: the window then closes itself.
  [NonSerialized] private ViewportLayoutEditor game;
  [NonSerialized] private Color32[] picture;
  [NonSerialized] private bool resumeOnClose;
  private int selected;
  private string note = string.Empty;
  private byte[] font;
  private readonly Texture2D[] pictures = new Texture2D[Slots];
  private readonly DateTime?[] times = new DateTime?[Slots];
  private readonly Dictionary<string, Texture2D> labels = new Dictionary<string, Texture2D>();

  public static void Open(ViewportLayoutEditor game, Color32[] picture)
  {
    var window = CreateInstance<DmSaveSlotsWindow>();
    window.game = game;
    window.picture = picture;
    if (!PausableClock.IsPaused)
    {
      PausableClock.Toggle(EditorApplication.timeSinceStartup);
      window.resumeOnClose = true;
    }
    for (int slot = 0; slot < Slots; slot++) window.ReadSlot(slot);
#if UNITY_EDITOR_WIN
    IntPtr unityWindow = GetActiveWindow();
#endif
    window.ShowPopup();
    window.position = EditorGUIUtility.GetMainWindowPosition();
    window.Focus();
#if UNITY_EDITOR_WIN
    // The popup has its own Windows handle only after this call.
    EditorApplication.delayCall += () => CoverMonitor(window, unityWindow);
#endif
  }

#if UNITY_EDITOR_WIN
  [StructLayout(LayoutKind.Sequential)]
  private struct NativeRect { public int left, top, right, bottom; }

  [StructLayout(LayoutKind.Sequential)]
  private struct MonitorInfo
  {
    public int size;
    public NativeRect monitor, work;
    public int flags;
  }

  [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
  [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
  [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
  [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
      int x, int y, int width, int height, uint flags);

  // The whole monitor, over title bar and taskbar (owner 2026-12-27). Two
  // pixels past every side, so no window edge shows. Not "always on top":
  // the confirm dialogs must be able to appear above it.
  private static void CoverMonitor(DmSaveSlotsWindow window, IntPtr unityWindow)
  {
    if (window == null) return;
    IntPtr popup = GetActiveWindow();
    var info = new MonitorInfo { size = Marshal.SizeOf(typeof(MonitorInfo)) };
    // Never resize the Unity window itself.
    if (popup == IntPtr.Zero || popup == unityWindow
        || !GetMonitorInfo(MonitorFromWindow(popup, 2), ref info)) // 2 = nearest
    {
      Debug.LogError("SAVE SCREEN: could not cover the whole monitor.");
      return;
    }
    const int edge = 2;
    NativeRect m = info.monitor;
    SetWindowPos(popup, IntPtr.Zero, m.left - edge, m.top - edge,
        m.right - m.left + 2 * edge, m.bottom - m.top + 2 * edge, 0x0040); // show
    window.Repaint();
  }
#endif

  private void ReadSlot(int slot)
  {
    if (pictures[slot] != null) DestroyImmediate(pictures[slot]);
    pictures[slot] = null;
    times[slot] = ViewportLayoutEditor.SaveSlotTime(slot);
    string path = ViewportLayoutEditor.SaveSlotPath(slot, ".png");
    if (times[slot] == null || !File.Exists(path)) return;
    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
    {
      filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
    };
    texture.LoadImage(File.ReadAllBytes(path));
    pictures[slot] = texture;
  }

  private void OnDisable()
  {
    if (resumeOnClose && game != null) game.ResumeAfterSaveSlots();
    resumeOnClose = false;
    for (int i = 0; i < Slots; i++)
      if (pictures[i] != null) DestroyImmediate(pictures[i]);
    foreach (Texture2D label in labels.Values)
      if (label != null) DestroyImmediate(label);
    labels.Clear();
  }

  private void OnGUI()
  {
    // A recompile loses the link to the game: close instead of staying empty.
    if (game == null) { Close(); return; }
    Event current = Event.current;
    if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
    {
      current.Use();
      Close();
      return;
    }

    float width = position.width, height = position.height;
    Fill(new Rect(0, 0, width, height), new Color32(109, 109, 109, 255));

    // Picture size in whole multiples of the screen's pixels, so it stays sharp.
    float perPoint = EditorGUIUtility.pixelsPerPoint;
    float fit = Mathf.Min((width - 16f * (Columns + 1)) / (Columns * 320f),
        (height - 300f) / (Rows * 200f)) * perPoint;
    float zoom = (fit >= 1f ? Mathf.Floor(fit) : Mathf.Max(0.2f, fit)) / perPoint;
    float cellWidth = 320f * zoom, cellHeight = 200f * zoom;
    const float textHeight = 52f, buttonHeight = 56f, gap = 16f;
    float gridWidth = Columns * cellWidth + (Columns - 1) * gap;
    float gridHeight = Rows * (cellHeight + textHeight) + (Rows - 1) * gap;
    float blockHeight = gridHeight + 40f + buttonHeight;
    float left = (width - gridWidth) / 2f;
    float top = Mathf.Max(8f, (height - blockHeight) / 2f);

    for (int slot = 0; slot < Slots; slot++)
    {
      var cell = new Rect(left + slot % Columns * (cellWidth + gap),
          top + slot / Columns * (cellHeight + textHeight + gap), cellWidth, cellHeight);
      Color32 frame = slot == selected ? new Color32(0, 219, 0, 255)
          : new Color32(0, 0, 0, 255);
      Fill(new Rect(cell.x - 4, cell.y - 4, cell.width + 8, cell.height + 8), frame);
      Fill(cell, new Color32(73, 73, 73, 255));
      if (pictures[slot] != null)
        GUI.DrawTexture(cell, pictures[slot], ScaleMode.StretchToFill, false);
      else
        Label((slot + 1).ToString(), cell.center.x, cell.center.y - 9f, 3f);
      if (times[slot] != null)
      {
        Label(times[slot].Value.ToString("dd'.'MM'.'yyyy"), cell.center.x, cell.yMax + 10f, 2f);
        Label(times[slot].Value.ToString("HH':'mm':'ss"), cell.center.x, cell.yMax + 28f, 2f);
      }
      if (GUI.Button(new Rect(cell.x, cell.y, cell.width, cell.height + textHeight),
          GUIContent.none, GUIStyle.none))
      {
        selected = slot;
        note = string.Empty;
        Repaint();
      }
    }

    float noteY = top + gridHeight + 8f;
    if (note.Length > 0) Label(note, width / 2f, noteY, 2f);
    string[] buttons = { "SAVE", "LOAD", "CANCEL", "QUIT" };
    float buttonWidth = Mathf.Min(240f, (gridWidth - 3 * gap) / 4f);
    float buttonsLeft = (width - 4 * buttonWidth - 3 * gap) / 2f;
    for (int i = 0; i < buttons.Length; i++)
      if (Button(new Rect(buttonsLeft + i * (buttonWidth + gap), noteY + 32f,
          buttonWidth, buttonHeight), buttons[i]))
        Press(buttons[i]);
  }

  private void Press(string button)
  {
    note = string.Empty;
    int slot = selected;
    if (button == "CANCEL")
    {
      Close();
      GUIUtility.ExitGUI();
    }
    if (button == "QUIT") note = "QUIT GAME IS NOT BUILT YET";
    else if (button == "LOAD" && times[slot] == null) note = "THIS SLOT IS EMPTY";
    else
      // Dialogs and loading must not run inside the drawing pass.
      EditorApplication.delayCall += () =>
      {
        if (this == null || game == null) return;
        if (button == "SAVE")
        {
          if (times[slot] != null && !EditorUtility.DisplayDialog("Save game",
              "Overwrite slot " + (slot + 1) + "?", "Overwrite", "Cancel")) return;
          game.WriteSaveSlot(slot, picture);
          ReadSlot(slot);
          Repaint();
        }
        else if (EditorUtility.DisplayDialog("Load game",
            "Load slot " + (slot + 1) + "? The current game is lost unless saved.",
            "Load", "Cancel"))
        {
          if (game.ReadSaveSlot(slot)) Close();
          else
          {
            note = "COULD NOT LOAD - SEE THE CONSOLE";
            Repaint();
          }
        }
      };
    Repaint();
  }

  private static void Fill(Rect rect, Color32 color) => EditorGUI.DrawRect(rect, color);

  // A button in the colours of the DOS save panel.
  private bool Button(Rect rect, string text)
  {
    Fill(new Rect(rect.x - 3, rect.y - 3, rect.width + 6, rect.height + 6),
        new Color32(0, 0, 0, 255));
    Fill(rect, new Color32(219, 146, 109, 255));
    Fill(new Rect(rect.x + 4, rect.y + 4, rect.width - 4, rect.height - 4),
        new Color32(109, 36, 0, 255));
    Fill(new Rect(rect.x + 4, rect.y + 4, rect.width - 8, rect.height - 8),
        new Color32(146, 73, 0, 255));
    Label(text, rect.center.x, rect.center.y - 9f, 3f);
    return GUI.Button(rect, GUIContent.none, GUIStyle.none);
  }

  // White DOS lettering, centred on centreX.
  private void Label(string text, float centreX, float y, float scale)
  {
    if (!labels.TryGetValue(text, out Texture2D texture) || texture == null)
    {
      if (font == null) font = File.ReadAllBytes(FontPath);
      texture = new Texture2D(text.Length * 6, 6, TextureFormat.RGBA32, false)
      {
        filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
      };
      var pixels = new Color32[text.Length * 36];
      for (int i = 0; i < text.Length; i++)
      {
        int character = char.ToUpperInvariant(text[i]) & 127;
        for (int row = 0; row < 6; row++)
          for (int x = 0; x < 5; x++)
            if ((font[row * 128 + character] & (16 >> x)) != 0)
              pixels[(5 - row) * text.Length * 6 + i * 6 + x] = new Color32(255, 255, 255, 255);
      }
      texture.SetPixels32(pixels);
      texture.Apply(false);
      labels[text] = texture;
    }
    GUI.DrawTexture(new Rect(Mathf.Round(centreX - texture.width * scale / 2f), Mathf.Round(y),
        texture.width * scale, 6 * scale), texture, ScaleMode.StretchToFill, true);
  }
}
