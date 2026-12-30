using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
  private const string PanelPath = "Assets/Art/HUD/Menu_panel_background_224x136.png";

  // Not kept over a recompile: the window then closes itself.
  [NonSerialized] private ViewportLayoutEditor game;
  [NonSerialized] private Color32[] picture;
  [NonSerialized] private Color32[][] inventories, eyes;
  private Texture2D viewingEye; // the same inventory with the Eye held, or null
  private bool eyeHeld;
  private Texture2D viewing; // a saved inventory shown large, or null
  [NonSerialized] private bool resumeOnClose;
  private int selected;
  private string note = string.Empty;
  private string asking; // the pressed button while its question is open
  private Texture2D panel;
  // The description typed when saving (owner 2026-12-30), kept beside each slot.
  private const int DescriptionLength = 24, KeyColumns = 10;
  private const string DescriptionKeys = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,- ";
  private bool naming; // the description panel is open
  private int namingSlot;
  private string description = string.Empty;
  private readonly string[] descriptions = new string[Slots];
  private Texture2D preview; // the picture SAVE would store now
  private byte[] font;
  private readonly Texture2D[] pictures = new Texture2D[Slots];
  private readonly DateTime?[] times = new DateTime?[Slots];
  private readonly string[] places = new string[Slots];
  private readonly Dictionary<string, Texture2D> labels = new Dictionary<string, Texture2D>();

  public static void Open(ViewportLayoutEditor game, Color32[] picture,
      Color32[][] inventories, Color32[][] eyes)
  {
    var window = CreateInstance<DmSaveSlotsWindow>();
    window.game = game;
    window.picture = picture;
    window.inventories = inventories;
    window.eyes = eyes;
    if (!PausableClock.IsPaused)
    {
      PausableClock.Toggle(EditorApplication.timeSinceStartup);
      window.resumeOnClose = true;
    }
    for (int slot = 0; slot < Slots; slot++) window.ReadSlot(slot);
    window.SelectNewSlot();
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
    places[slot] = times[slot] == null ? null : ViewportLayoutEditor.SaveSlotPlace(slot);
    string notePath = ViewportLayoutEditor.SaveSlotPath(slot, ".txt");
    descriptions[slot] = times[slot] != null && File.Exists(notePath)
        ? File.ReadAllText(notePath) : string.Empty;
    string path = ViewportLayoutEditor.SaveSlotPath(slot, ".png");
    if (times[slot] == null || !File.Exists(path)) return;
    pictures[slot] = LoadPicture(path);
  }

  // The slots on screen, in screen order: the newest save first (owner
  // 2026-12-27), then the one empty slot the next new save goes into. The files
  // keep their numbers; only the order on screen changes.
  private List<int> ShownSlots()
  {
    var shown = new List<int>();
    for (int slot = 0; slot < Slots; slot++)
      if (times[slot] != null) shown.Add(slot);
    shown.Sort((a, b) => times[b].Value.CompareTo(times[a].Value));
    int free = Array.FindIndex(times, time => time == null); // -1 when all are used
    if (free >= 0) shown.Add(free);
    return shown;
  }

  // SAVE goes to the next free slot unless another one is clicked (owner
  // 2026-12-27). With all slots used, the newest save is selected.
  private void SelectNewSlot()
  {
    int free = Array.FindIndex(times, time => time == null);
    selected = free >= 0 ? free : ShownSlots()[0];
  }

  // The number of a slot as the player sees it.
  private int ScreenNumber(int slot) => ShownSlots().IndexOf(slot) + 1;

  private void OnDisable()
  {
    if (resumeOnClose && game != null) game.ResumeAfterSaveSlots();
    resumeOnClose = false;
    for (int i = 0; i < Slots; i++)
      if (pictures[i] != null) DestroyImmediate(pictures[i]);
    foreach (Texture2D label in labels.Values)
      if (label != null) DestroyImmediate(label);
    labels.Clear();
    if (panel != null) DestroyImmediate(panel);
    if (preview != null) DestroyImmediate(preview);
    CloseInventory();
  }

  private void OnGUI()
  {
    // A recompile loses the link to the game: close instead of staying empty.
    if (game == null) { Close(); return; }
    Event current = Event.current;
    if (naming) HandleNamingInput(current);
    if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
    {
      current.Use();
      if (viewing != null)
      {
        CloseInventory();
        Repaint();
      }
      else if (asking == null) Close();
      else
      {
        asking = null;
        Repaint();
      }
      return;
    }

    // Right mouse is Cancel (owner 2026-12-27): it closes the question, else the
    // screen. Over a shown inventory DrawInventory closes that one.
    if (current.type == EventType.MouseDown && current.button == 1 && viewing == null)
    {
      current.Use();
      PlayCancelSound();
      if (asking == null)
      {
        Close();
        GUIUtility.ExitGUI();
      }
      asking = null;
      Repaint();
      return;
    }

    float width = position.width, height = position.height;
    Fill(new Rect(0, 0, width, height), Black);

    // Picture size in whole multiples of the screen's pixels, so it stays sharp.
    // Based on all rows and columns, so it does not change as slots fill up.
    const float pad = 16f, gap = 12f, titleHeight = 44f, textHeight = 52f, buttonHeight = 48f;
    float perPoint = EditorGUIUtility.pixelsPerPoint;
    float fit = Mathf.Min((width - 2 * pad - gap * (Columns + 1)) / (Columns * 320f),
        (height - 330f) / (Rows * 200f)) * perPoint;
    float zoom = (fit >= 1f ? Mathf.Floor(fit) : Mathf.Max(0.2f, fit)) / perPoint;
    float cellWidth = 320f * zoom, cellHeight = 200f * zoom;

    // Unused slots are hidden, except the one for the next new save.
    List<int> shown = ShownSlots();
    // The panel is only as big as the slots shown, but at least three wide.
    int rows = (shown.Count - 1) / Columns + 1;
    int columns = rows > 1 ? Columns : shown.Count;
    float gridWidth = Mathf.Max(columns, 3) * (cellWidth + gap) - gap;
    float gridHeight = rows * (cellHeight + textHeight + gap) - gap;
    var box = new Rect(0, 0, gridWidth + 2 * pad,
        pad + titleHeight + gap + gridHeight + gap + buttonHeight + pad);
    box.x = Mathf.Round((width - box.width) / 2f);
    box.y = Mathf.Round((height - box.height) / 2f);
    Raised(box);

    var title = new Rect(box.x + pad, box.y + pad, gridWidth, titleHeight);
    Recessed(title);
    Label(note.Length > 0 ? note : "SAVE AND LOAD", title.center.x, title.center.y - 9f, 3f);

    // Nothing behind the question panel takes clicks.
    bool live = asking == null && viewing == null && !naming;
    float gridTop = title.yMax + gap;
    float left = box.x + pad
        + (gridWidth - (columns * (cellWidth + gap) - gap)) / 2f;
    for (int i = 0; i < shown.Count; i++)
    {
      int slot = shown[i];
      var cell = new Rect(left + i % Columns * (cellWidth + gap),
          gridTop + i / Columns * (cellHeight + textHeight + gap), cellWidth, cellHeight);
      Fill(new Rect(cell.x - 3, cell.y - 3, cell.width + 6, cell.height + 6),
          slot == selected ? new Color32(0, 219, 0, 255) : Black);
      Fill(cell, Black);
      if (pictures[slot] != null)
        GUI.DrawTexture(cell, pictures[slot], ScaleMode.StretchToFill, false);
      else if (times[slot] == null && picture != null)
      {
        // The next new save shows what SAVE would store (owner 2026-12-27).
        GUI.DrawTexture(cell, Preview(), ScaleMode.StretchToFill, false);
        var field = new Rect(cell.x, cell.yMax + 6f, cell.width, textHeight - 6f);
        Recessed(field);
        // The field's face pulses; black lettering stays readable on yellow.
        Fill(new Rect(field.x + 3f, field.y + 3f, field.width - 6f, field.height - 6f),
            Color.Lerp(Orange, new Color32(255, 255, 0, 255), Pulse));
        Color tint = GUI.color; // the lettering is white, so this colours it
        GUI.color = Color.black;
        Label("NOT SAVED YET", field.center.x, field.center.y - 6f, 2f);
        GUI.color = tint;
      }
      else
        Label((i + 1).ToString(), cell.center.x, cell.center.y - 9f, 3f);
      if (places[slot] != null)
      {
        // Big white place name over the picture's small line, not bold
        // (owner 2026-12-27).
        Fill(new Rect(cell.x, cell.y + 170f * zoom, cell.width, 30f * zoom), Black);
        Label(places[slot], cell.center.x, cell.y + 177f * zoom, 2f * zoom);
      }
      if (times[slot] != null)
      {
        var field = new Rect(cell.x, cell.yMax + 6f, cell.width, textHeight - 6f);
        Recessed(field);
        // Date and time in one row, the description under it (owner 2026-12-30).
        FieldLine(times[slot].Value.ToString("dd'.'MM'.'yyyy HH':'mm':'ss"), field, 8f);
        FieldLine(descriptions[slot], field, 26f);
      }
      // A double click on a saved picture or its date loads it at once (owner
      // 2026-12-27). The champion boxes keep opening the inventory.
      Vector2 mouse = current.mousePosition;
      if (live && times[slot] != null && current.type == EventType.MouseDown
          && current.button == 0 && current.clickCount == 2
          && new Rect(cell.x, cell.y, cell.width, cell.height + textHeight).Contains(mouse)
          && (mouse.y >= cell.y + 29f * zoom || mouse.x >= cell.x + 276f * zoom))
      {
        current.Use();
        selected = slot;
        note = string.Empty;
        Carry(false, slot);
      }
      // A double click on the empty slot's picture or "NOT SAVED YET" saves at
      // once (owner 2026-12-27).
      if (live && times[slot] == null && current.type == EventType.MouseDown
          && current.button == 0 && current.clickCount == 2
          && new Rect(cell.x, cell.y, cell.width, cell.height + textHeight)
              .Contains(current.mousePosition))
      {
        current.Use();
        selected = slot;
        note = string.Empty;
        StartNaming(slot);
      }
      // Before the slot's own button, so a champion box takes the click first.
      if (live && times[slot] != null) ChampionBoxes(slot, cell, zoom);
      if (live && GUI.Button(new Rect(cell.x, cell.y, cell.width, cell.height + textHeight),
          GUIContent.none, GUIStyle.none))
      {
        selected = slot;
        note = string.Empty;
        Repaint();
      }
    }

    string[] buttons = { "SAVE", "LOAD", "DELETE", "DELETE ALL", "RESET" };
    // Each button is as wide as its caption plus an equal share of the rest, so
    // every caption stays inside (owner 2026-12-30). A letter is 6 font pixels.
    float room = gridWidth - (buttons.Length - 1) * gap;
    int letters = buttons.Sum(text => text.Length);
    float captionScale = letters * 6f * 3f + buttons.Length * 18f <= room ? 3f : 2f;
    float spare = (room - letters * 6f * captionScale) / buttons.Length;
    float buttonLeft = box.x + pad;
    for (int i = 0; i < buttons.Length; i++)
    {
      float buttonWidth = buttons[i].Length * 6f * captionScale + spare;
      if (Button(new Rect(buttonLeft, box.yMax - pad - buttonHeight,
          buttonWidth, buttonHeight), buttons[i], captionScale, live))
        Press(buttons[i]);
      buttonLeft += buttonWidth + gap;
    }

    if (asking != null) DrawQuestion(width, height);
    if (viewing != null) DrawInventory(width, height);
    if (naming) DrawNaming(width, height);
  }

  // One line in a slot's field, made smaller if the field is too narrow.
  private void FieldLine(string text, Rect field, float top)
  {
    if (string.IsNullOrEmpty(text)) return;
    float scale = Mathf.Min(2f, (field.width - 8f) / (text.Length * 6f));
    Label(text, field.center.x, field.y + top, scale);
  }

  // Saving asks for a description first, like the reincarnation name panel
  // (owner 2026-12-30). An overwritten slot starts with its old text.
  private void StartNaming(int slot)
  {
    namingSlot = slot;
    description = descriptions[slot] ?? string.Empty;
    naming = true;
    Repaint();
  }

  private void TypeDescription(char character)
  {
    char upper = char.ToUpperInvariant(character);
    if (DescriptionKeys.IndexOf(upper) < 0 || description.Length >= DescriptionLength
        || (upper == ' ' && description.Length == 0)) return;
    description += upper;
  }

  private void EraseDescription()
  {
    if (description.Length > 0) description = description.Substring(0, description.Length - 1);
  }

  private void ConfirmNaming()
  {
    naming = false;
    description = description.Trim();
    Carry(true, namingSlot);
  }

  private void CancelNaming()
  {
    PlayCancelSound();
    naming = false;
  }

  // The keyboard types, Enter saves, Esc and the right mouse button cancel.
  private void HandleNamingInput(Event current)
  {
    if (current.type == EventType.MouseDown && current.button == 1) CancelNaming();
    else if (current.type != EventType.KeyDown) return;
    else if (current.keyCode == KeyCode.Escape) CancelNaming();
    else if (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter)
      ConfirmNaming();
    else if (current.keyCode == KeyCode.Backspace) EraseDescription();
    else if (current.character != 0) TypeDescription(current.character);
    current.Use();
    Repaint();
  }

  // Measured in DOS pixels, in the colours of the reincarnation panel.
  private void DrawNaming(float width, float height)
  {
    Fill(new Rect(0, 0, width, height), new Color32(0, 0, 0, 170));
    const float wide = 156f, high = 90f;
    float perPoint = EditorGUIUtility.pixelsPerPoint;
    float zoom = Mathf.Max(1f, Mathf.Floor(
        Mathf.Min(width / wide, height / high) * perPoint * 0.55f)) / perPoint;
    var box = new Rect(Mathf.Round((width - wide * zoom) / 2f),
        Mathf.Round((height - high * zoom) / 2f), wide * zoom, high * zoom);
    Rect At(float x, float y, float w, float h) =>
        new Rect(box.x + x * zoom, box.y + y * zoom, w * zoom, h * zoom);

    Color32 face = new Color32(73, 73, 73, 255), line = new Color32(182, 182, 182, 255);
    Color32 amber = new Color32(255, 182, 0, 255);
    Fill(box, face);
    Color tint = GUI.color;
    GUI.color = amber;
    Label("DESCRIPTION", box.center.x, box.y + 4f * zoom, zoom);
    GUI.color = tint;

    float textLeft = (wide - DescriptionLength * 6f) / 2f;
    bool lit = EditorApplication.timeSinceStartup % 1.0 < 0.5;
    for (int i = description.Length; i < DescriptionLength; i++)
      Fill(At(textLeft + i * 6f, 21f, 5f, 1f), lit && i == description.Length ? amber : line);
    if (description.Length > 0)
      Label(description, box.x + (textLeft + description.Length * 3f) * zoom,
          box.y + 15f * zoom, zoom);

    const float cell = 12f;
    float keysLeft = (wide - KeyColumns * cell) / 2f;
    for (int i = 0; i < DescriptionKeys.Length; i++)
    {
      Rect key = At(keysLeft + i % KeyColumns * cell, 27f + i / KeyColumns * 11f, cell, 11f);
      Fill(key, line);
      Fill(new Rect(key.x + zoom, key.y + zoom, key.width - zoom, key.height - zoom),
          new Color32(109, 109, 109, 255));
      Label(DescriptionKeys[i].ToString(), key.center.x, key.y + 3f * zoom, zoom);
      if (GUI.Button(key, GUIContent.none, GUIStyle.none)) TypeDescription(DescriptionKeys[i]);
    }

    bool NamingButton(Rect rect, string text, Color32 edge, Color32 fill)
    {
      Fill(rect, edge);
      Fill(new Rect(rect.x + zoom, rect.y + zoom, rect.width - 2f * zoom,
          rect.height - 2f * zoom), fill);
      Label(text, rect.center.x, rect.center.y - 3f * zoom, zoom);
      return GUI.Button(rect, GUIContent.none, GUIStyle.none);
    }

    Color32 brown = new Color32(146, 73, 0, 255);
    if (NamingButton(At(keysLeft, 75f, 59f, 11f), "BACKSPACE",
        new Color32(255, 0, 0, 255), brown)) EraseDescription();
    if (NamingButton(At(keysLeft + 61f, 75f, 20f, 11f), "OK",
        new Color32(0, 219, 0, 255), new Color32(0, 146, 0, 255))) ConfirmNaming();
    if (NamingButton(At(keysLeft + 83f, 75f, 37f, 11f), "CANCEL",
        line, new Color32(109, 109, 109, 255))) CancelNaming();
  }

  // The field behind "NOT SAVED YET" pulses every 3 seconds from orange to yellow
  // (owner 2026-12-27).
  private static float Pulse => 0.5f
      + 0.5f * Mathf.Cos((float)(EditorApplication.timeSinceStartup % 3.0 / 3.0 * 2.0 * Math.PI));
  private double nextPulseFrame;

  private void Update()
  {
    if (EditorApplication.timeSinceStartup < nextPulseFrame) return;
    nextPulseFrame = EditorApplication.timeSinceStartup + 0.05;
    Repaint();
  }

  private Texture2D Preview()
  {
    if (preview == null)
    {
      preview = new Texture2D(320, 200, TextureFormat.RGBA32, false)
      {
        filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
      };
      preview.SetPixels32(picture);
      preview.Apply(false);
    }
    return preview;
  }

  // The four champion boxes at the top of a slot picture (69 apart, 67x29).
  private void ChampionBoxes(int slot, Rect cell, float zoom)
  {
    for (int column = 0; column < 4; column++)
    {
      var box = new Rect(cell.x + column * 69f * zoom, cell.y, 67f * zoom, 29f * zoom);
      if (!GUI.Button(box, GUIContent.none, GUIStyle.none)) continue;
      selected = slot;
      note = string.Empty;
      string path = ViewportLayoutEditor.InventoryPicturePath(slot, column);
      if (File.Exists(path))
      {
        viewing = LoadPicture(path);
        string eyePath = ViewportLayoutEditor.EyePicturePath(slot, column);
        if (File.Exists(eyePath)) viewingEye = LoadPicture(eyePath);
      }
      else if (!Enumerable.Range(0, 4).Any(
          other => File.Exists(ViewportLayoutEditor.InventoryPicturePath(slot, other))))
        note = "SAVE AGAIN TO SEE INVENTORIES";
      Repaint();
    }
  }

  // The saved inventory, large over the slots. As in the game, the Eye shows the
  // statistics while the left button is held on it; a click elsewhere closes.
  private void DrawInventory(float width, float height)
  {
    Fill(new Rect(0, 0, width, height), new Color32(0, 0, 0, 200));
    float perPoint = EditorGUIUtility.pixelsPerPoint;
    float zoom = Mathf.Max(1f, Mathf.Floor(
        Mathf.Min(width / 320f, height / 200f) * perPoint * 0.9f)) / perPoint;
    var shown = new Rect(Mathf.Round((width - 320f * zoom) / 2f),
        Mathf.Round((height - 200f * zoom) / 2f), 320f * zoom, 200f * zoom);
    GUI.DrawTexture(shown, eyeHeld && viewingEye != null ? viewingEye : viewing,
        ScaleMode.StretchToFill, false);
    var eye = new Rect(shown.x + 12f * zoom, shown.y + 46f * zoom, 16f * zoom, 16f * zoom);
    if (eyeHeld && viewingEye == null)
      Label("SAVE AGAIN TO SEE THE STATS", width / 2f, shown.yMax + 8f, 2f);

    Event current = Event.current;
    if (current.type == EventType.MouseDown)
    {
      current.Use();
      if (current.button == 0 && eye.Contains(current.mousePosition)) eyeHeld = true;
      else CloseInventory();
      Repaint();
    }
    else if (current.rawType == EventType.MouseUp && eyeHeld)
    {
      eyeHeld = false;
      Repaint();
    }
  }

  private void CloseInventory()
  {
    if (viewing != null) DestroyImmediate(viewing);
    viewing = null;
    if (viewingEye != null) DestroyImmediate(viewingEye);
    viewingEye = null;
    eyeHeld = false;
  }

  private static Texture2D LoadPicture(string path)
  {
    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
    {
      filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
    };
    texture.LoadImage(File.ReadAllBytes(path));
    return texture;
  }

  // The question before overwriting or loading, on the DOS menu panel. Its long
  // middle button is not needed, so that strip of the picture is left out.
  private void DrawQuestion(float width, float height)
  {
    if (panel == null)
    {
      panel = new Texture2D(2, 2, TextureFormat.RGBA32, false)
      {
        filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
      };
      panel.LoadImage(File.ReadAllBytes(PanelPath));
    }
    Fill(new Rect(0, 0, width, height), new Color32(0, 0, 0, 170));

    float perPoint = EditorGUIUtility.pixelsPerPoint;
    float zoom = Mathf.Max(1f, Mathf.Floor(
        Mathf.Min(width / 224f, height / 136f) * perPoint * 0.45f)) / perPoint;
    const float upper = 58f, lower = 41f; // picture rows 0-57 and 95-135
    var box = new Rect(Mathf.Round((width - 224f * zoom) / 2f),
        Mathf.Round((height - (upper + lower) * zoom) / 2f), 224f * zoom, (upper + lower) * zoom);
    GUI.DrawTextureWithTexCoords(new Rect(box.x, box.y, box.width, upper * zoom),
        panel, new Rect(0f, 1f - upper / 136f, 1f, upper / 136f));
    GUI.DrawTextureWithTexCoords(new Rect(box.x, box.y + upper * zoom, box.width, lower * zoom),
        panel, new Rect(0f, 0f, 1f, lower / 136f));

    bool saving = asking == "SAVE", resetting = asking == "RESET",
        deleting = asking == "DELETE", deletingAll = asking == "DELETE ALL";
    Label(resetting ? "RESET SAVES ?"
        : deletingAll ? "DELETE ALL SAVES ?"
        : saving ? "OVERWRITE SLOT " + ScreenNumber(selected) + " ?"
        : deleting ? "DELETE SLOT " + ScreenNumber(selected) + " ?"
        : "LOAD SLOT " + ScreenNumber(selected) + " ?", box.center.x, box.y + 21f * zoom, zoom);
    Label(resetting ? "ONLY THIS GAME STAYS SAVED"
        : deleting || deletingAll ? "THIS CANNOT BE UNDONE"
        : saving ? "THE OLD SAVE WILL BE LOST" : "UNSAVED PROGRESS WILL BE LOST",
        box.center.x, box.y + 35f * zoom, zoom);

    // The two lower buttons of the picture.
    var yes = new Rect(box.x + 11f * zoom, box.y + 63f * zoom, 96f * zoom, 24f * zoom);
    var no = new Rect(box.x + 118f * zoom, yes.y, yes.width, yes.height);
    Label(resetting ? "RESET" : deletingAll ? "DELETE ALL" : saving ? "OVERWRITE" : deleting ? "DELETE" : "LOAD", yes.center.x, yes.center.y - 3f * zoom, zoom);
    Label("CANCEL", no.center.x, no.center.y - 3f * zoom, zoom);
    if (GUI.Button(yes, GUIContent.none, GUIStyle.none))
    {
      asking = null;
      if (resetting) ResetSaves();
      else if (deletingAll) DeleteAllSaves();
      else if (deleting) DeleteSave(selected);
      else if (saving) StartNaming(selected);
      else Carry(false, selected);
      Repaint();
    }
    else if (GUI.Button(no, GUIContent.none, GUIStyle.none))
    {
      PlayCancelSound();
      asking = null;
      Repaint();
    }
  }

  private void Press(string button)
  {
    note = string.Empty;
    int slot = selected;
    if ((button == "LOAD" || button == "DELETE") && times[slot] == null) note = "THIS SLOT IS EMPTY";
    else if (button == "SAVE" && times[slot] == null) StartNaming(slot);
    else if (button == "DELETE ALL" && times.All(time => time == null)) note = "NOTHING TO DELETE";
    else asking = button; // SAVE over a used slot, LOAD, DELETE, DELETE ALL or RESET
    Repaint();
  }

  private static void PlayCancelSound() => ViewportLayoutEditor.PlayEditorPreviewClip(
      AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Pop04.wav"));

  // RESET (owner 2026-12-27): every slot's data and pictures are deleted, then the
  // game being played is saved into the first slot and the screen closes.
  private void ResetSaves()
  {
    DeleteAllSaves();
    description = string.Empty; // RESET saves at once, without a description
    Carry(true, 0);
  }

  // DELETE ALL (owner 2026-12-30): every slot, nothing is saved, the screen
  // stays open.
  private void DeleteAllSaves()
  {
    // Without the folder nothing was ever saved.
    if (Directory.Exists(ViewportLayoutEditor.SaveSlotFolder))
      for (int slot = 0; slot < Slots; slot++) DeleteSlotFiles(slot);
    for (int slot = 0; slot < Slots; slot++) ReadSlot(slot);
    SelectNewSlot();
  }

  // DELETE (owner 2026-12-27): only the selected slot; the screen stays open.
  private void DeleteSave(int slot)
  {
    DeleteSlotFiles(slot);
    ReadSlot(slot);
    SelectNewSlot();
  }

  private static void DeleteSlotFiles(int slot)
  {
    File.Delete(ViewportLayoutEditor.SaveSlotPath(slot, ".json"));
    File.Delete(ViewportLayoutEditor.SaveSlotPath(slot, ".png"));
    File.Delete(ViewportLayoutEditor.SaveSlotPath(slot, ".txt"));
    for (int column = 0; column < 4; column++)
    {
      File.Delete(ViewportLayoutEditor.InventoryPicturePath(slot, column));
      File.Delete(ViewportLayoutEditor.EyePicturePath(slot, column));
    }
  }

  private void Carry(bool saving, int slot)
  {
    // Saving and loading must not run inside the drawing pass.
    EditorApplication.delayCall += () =>
    {
      if (this == null || game == null) return;
      if (saving)
      {
        game.WriteSaveSlot(slot, picture, inventories, eyes);
        File.WriteAllText(ViewportLayoutEditor.SaveSlotPath(slot, ".txt"), description);
        game.CloseSheetAfterSave();
        Close(); // owner 2026-12-27: every save closes the screen
        return;
      }
      else if (game.ReadSaveSlot(slot))
      {
        Close();
        return;
      }
      else note = "COULD NOT LOAD - SEE THE CONSOLE";
      Repaint();
    };
  }

  private static void Fill(Rect rect, Color32 color) => EditorGUI.DrawRect(rect, color);

  // The bevels of the DOS menu picture: grey panel, sunken orange field, button.
  private static readonly Color32 Black = new Color32(0, 0, 0, 255),
      Edge = new Color32(73, 73, 73, 255), Grey = new Color32(109, 109, 109, 255),
      Shine = new Color32(146, 146, 146, 255), Orange = new Color32(146, 73, 0, 255),
      Shadow = new Color32(109, 36, 0, 255), Highlight = new Color32(219, 146, 109, 255);

  private static void Bevel(Rect rect, Color32 topLeft, Color32 bottomRight, Color32 face)
  {
    const float u = 3f;
    Fill(rect, bottomRight);
    Fill(new Rect(rect.x, rect.y, rect.width - u, rect.height - u), topLeft);
    Fill(new Rect(rect.x + u, rect.y + u, rect.width - 2 * u, rect.height - 2 * u), face);
  }

  private static void Raised(Rect rect) => Bevel(rect, Shine, Edge, Grey);

  private static void Recessed(Rect rect) => Bevel(rect, Shadow, Shine, Orange);

  private bool Button(Rect rect, string text, float scale, bool live)
  {
    Fill(rect, Black);
    Bevel(new Rect(rect.x + 3, rect.y + 3, rect.width - 6, rect.height - 6),
        Highlight, Shadow, Orange);
    Label(text, rect.center.x, rect.center.y - 3f * scale, scale);
    return live && GUI.Button(rect, GUIContent.none, GUIStyle.none);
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
