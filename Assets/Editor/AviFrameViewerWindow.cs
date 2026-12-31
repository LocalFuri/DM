using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Tools > AVI Frame Viewer (owner 2026-12-31): two clips side by side (DOS and
// Unity), one frame at a time.
public class AviFrameViewerWindow : EditorWindow
{
  private const string RecordingFolder = "C:/download";
  private const string PathKey = "DmAviFrameViewer.Path";

  private sealed class Side
  {
    public string title, path, error;
    public DmAviClip clip;
    public Texture2D texture;
    public int index, shown = -1;
    public bool playing;
    public double playStart;
    public int playFrom;
  }

  private Side[] sides;
  private int active;
  private bool linked;
  private bool dungeonOnly = true;

  [MenuItem("Tools/AVI Frame Viewer %a", false, 103)]
  private static void Open()
  {
    var window = GetWindow<AviFrameViewerWindow>("AVI Frame Viewer");
    window.minSize = new Vector2(640, 360);
    window.OpenLatestRecording();
  }

  private void OnEnable()
  {
    sides = new[] { new Side { title = "DOS" }, new Side { title = "Unity" } };
    for (int i = 0; i < 2; i++)
    {
      string path = EditorPrefs.GetString(PathKey + i, "");
      if (File.Exists(path)) Load(i, path);
    }
    EditorApplication.update += Tick;
  }

  private void OnDisable()
  {
    EditorApplication.update -= Tick;
    StopSound();
    foreach (Side side in sides)
    {
      if (side.texture != null) DestroyImmediate(side.texture);
    }
  }

  // The newest Alt+T recording goes to the Unity side.
  private void OpenLatestRecording()
  {
    if (!Directory.Exists(RecordingFolder)) return;
    string latest = new DirectoryInfo(RecordingFolder).GetFiles("DM_Throw_*.avi")
        .OrderByDescending(file => file.LastWriteTimeUtc)
        .Select(file => file.FullName).FirstOrDefault();
    if (latest != null) Load(1, latest);
  }

  private static byte[] DecodeJpeg(byte[] jpeg, int width, int height)
  {
    var picture = new Texture2D(2, 2);
    try
    {
      if (!picture.LoadImage(jpeg) || picture.width != width || picture.height != height)
        throw new InvalidDataException("A JPEG frame could not be read.");
      Color32[] pixels = picture.GetPixels32(); // bottom row first
      var frame = new byte[width * height * 4];
      for (int i = 0; i < pixels.Length; i++)
      {
        frame[i * 4] = pixels[i].r;
        frame[i * 4 + 1] = pixels[i].g;
        frame[i * 4 + 2] = pixels[i].b;
        frame[i * 4 + 3] = 255;
      }
      return frame;
    }
    finally { DestroyImmediate(picture); }
  }

  private void Load(int which, string path)
  {
    Side side = sides[which];
    StopSound();
    side.playing = false;
    side.clip = null;
    side.error = null;
    side.path = path;
    side.index = 0;
    side.shown = -1;
    try
    {
      DmAviClip.DecodeJpeg = DecodeJpeg;
      side.clip = DmAviClip.Load(path);
      if (which == 0) path = side.path = CutBeforeThrow(side, path);
      EditorPrefs.SetString(PathKey + which, path);
    }
    catch (Exception exception)
    {
      // For example a recording that is still running.
      side.error = exception.Message;
    }
    Repaint();
  }

  // Owner 2026-12-31: a DOS capture is saved again as "<name> cut.avi", starting
  // 20 frames before the first change in the dungeon view. The original is kept.
  private static string CutBeforeThrow(Side side, string path)
  {
    DmAviClip clip = side.clip;
    string name = Path.GetFileNameWithoutExtension(path);
    if (clip.Width != 320 || clip.Height != 200 || name.EndsWith(" cut")) return path;
    int first = FirstViewChange(clip) - 20;
    if (first <= 0) return path;
    string cut = Path.Combine(Path.GetDirectoryName(path), name + " cut.avi");
    DmAviSound.SaveFrom(cut, clip, first);
    side.clip = DmAviClip.Load(cut);
    Debug.Log("AVI VIEWER: cut " + first + " frames before the throw, saved " + cut);
    return cut;
  }

  // First frame whose dungeon view (224x136 at screen (0,33), rows bottom up)
  // differs from the first frame; 0 when none does.
  private static int FirstViewChange(DmAviClip clip)
  {
    byte[] start = clip.Frames[0];
    for (int k = 1; k < clip.Frames.Count; k++)
    {
      byte[] frame = clip.Frames[k];
      for (int y = 31; y < 167; y++)
        for (int i = y * 320 * 4; i < (y * 320 + 224) * 4; i++)
          if (frame[i] != start[i]) return k;
    }
    return 0;
  }

  private void OnGUI()
  {
    HandleKeys();
    using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
    {
      linked = GUILayout.Toggle(linked, "Step both together", EditorStyles.toolbarButton);
      dungeonOnly = GUILayout.Toggle(dungeonOnly, "Dungeon view only", EditorStyles.toolbarButton);
      if (GUILayout.Button("Latest Alt+T recording", EditorStyles.toolbarButton)) OpenLatestRecording();
      if (GUILayout.Button("Full screen (F)", EditorStyles.toolbarButton)) maximized = !maximized;
      GUILayout.FlexibleSpace();
    }
    using (new EditorGUILayout.HorizontalScope())
      for (int i = 0; i < 2; i++) DrawSide(i);
    EditorGUILayout.LabelField("Left/Right: 1 frame (Shift: 10)   Up/Down: previous/next change"
        + "   Space: play   Home/End   Click a side to select it   Esc/right click: close", EditorStyles.miniLabel);
  }

  private void DrawSide(int which)
  {
    Side side = sides[which];
    Rect column = EditorGUILayout.BeginVertical(EditorStyles.helpBox,
        GUILayout.Width(position.width * 0.5f - 4), GUILayout.ExpandHeight(true));
    if (Event.current.type == EventType.MouseDown && column.Contains(Event.current.mousePosition))
    {
      active = which;
      Repaint();
    }
    using (new EditorGUILayout.HorizontalScope())
    {
      GUILayout.Label((which == active ? "> " : "") + side.title, EditorStyles.boldLabel, GUILayout.Width(60));
      if (GUILayout.Button("Open...", GUILayout.Width(70)))
      {
        string folder = string.IsNullOrEmpty(side.path) ? RecordingFolder : Path.GetDirectoryName(side.path);
        string chosen = EditorUtility.OpenFilePanel("Open " + side.title + " clip", folder, "avi");
        if (!string.IsNullOrEmpty(chosen)) Load(which, chosen);
        GUIUtility.ExitGUI();
      }
      GUILayout.Label(string.IsNullOrEmpty(side.path) ? "" : Path.GetFileName(side.path));
    }

    Rect area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
    DmAviClip clip = side.clip;
    if (clip == null)
    {
      EditorGUI.HelpBox(area, side.error ?? "No clip loaded.",
          side.error == null ? MessageType.Info : MessageType.Error);
      EditorGUILayout.EndVertical();
      return;
    }

    DrawFrame(side, area);
    int moved = Mathf.RoundToInt(GUILayout.HorizontalSlider(side.index, 0, clip.Frames.Count - 1));
    GUILayout.Space(12);
    if (moved != side.index) Show(side, moved);
    // Owner 2026-12-31: skip to where the picture changes (as Up/Down).
    using (new EditorGUILayout.HorizontalScope())
    {
      if (GUILayout.Button("<< Change")) { active = which; Jump(-1); }
      if (GUILayout.Button("Change >>")) { active = which; Jump(1); }
    }
    using (new EditorGUILayout.HorizontalScope())
    {
      if (GUILayout.Button("< Frame")) { active = which; Step(-1); }
      if (GUILayout.Button("Frame >")) { active = which; Step(1); }
      if (GUILayout.Button(side.playing ? "Pause" : "Play")) { active = which; Play(); }
    }
    GUILayout.Label($"frame {side.index + 1} / {clip.Frames.Count}   {side.index / clip.Fps:0.000} s");
    EditorGUILayout.EndVertical();
  }

  private bool Cropped(DmAviClip clip) => dungeonOnly && clip.Width == 320 && clip.Height == 200;

  private void DrawFrame(Side side, Rect area)
  {
    DmAviClip clip = side.clip;
    if (side.texture == null || side.texture.width != clip.Width || side.texture.height != clip.Height)
    {
      if (side.texture != null) DestroyImmediate(side.texture);
      side.texture = new Texture2D(clip.Width, clip.Height, TextureFormat.RGBA32, false)
      {
        filterMode = FilterMode.Point,
        hideFlags = HideFlags.HideAndDontSave
      };
      side.shown = -1;
    }
    if (side.shown != side.index)
    {
      side.texture.LoadRawTextureData(clip.Frames[side.index]);
      side.texture.Apply(false);
      side.shown = side.index;
    }

    // The dungeon view is 224x136 at screen (0,33) of a 320x200 DOS frame.
    bool crop = Cropped(clip);
    float width = crop ? 224 : clip.Width, height = crop ? 136 : clip.Height;
    Rect source = crop ? new Rect(0, 31f / 200f, 224f / 320f, 136f / 200f) : new Rect(0, 0, 1, 1);
    float scale = Mathf.Min(area.width / width, area.height / height);
    var target = new Rect(area.x + (area.width - width * scale) * 0.5f, area.y,
        width * scale, height * scale);
    GUI.DrawTextureWithTexCoords(target, side.texture, source, false);
  }

  private static void Show(Side side, int index)
  {
    if (side.clip != null) side.index = Mathf.Clamp(index, 0, side.clip.Frames.Count - 1);
  }

  // Windows plays the sound itself, so Unity's Mute Audio does not silence it.
#if UNITY_EDITOR_WIN
  [System.Runtime.InteropServices.DllImport("winmm.dll",
      CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "PlaySoundW")]
  private static extern bool PlayWaveFile(string path, IntPtr module, uint flags);
#endif

  private const uint WaveAsync = 0x0001, WaveNoDefault = 0x0002, WaveFromFile = 0x00020000;

  private static void StopSound()
  {
#if UNITY_EDITOR_WIN
    PlayWaveFile(null, IntPtr.Zero, 0);
#endif
  }

  // Plays the clip's sound from the current frame.
  private static void PlaySound(Side side)
  {
    DmAviClip clip = side.clip;
    if (clip.Sound.Length == 0) return;
    int start = (int)(side.index / clip.Fps * clip.SoundRate) * clip.SoundChannels;
    if (start >= clip.Sound.Length) return;
#if UNITY_EDITOR_WIN
    string path = Path.GetFullPath("Library/AviFrameViewer.wav");
    try
    {
      WriteWave(path, clip, start);
      if (!PlayWaveFile(path, IntPtr.Zero, WaveFromFile | WaveAsync | WaveNoDefault))
        Debug.LogError("AVI VIEWER: Windows could not play " + path);
    }
    catch (IOException exception) { Debug.LogError("AVI VIEWER: no sound: " + exception.Message); }
#else
    Debug.LogWarning("AVI VIEWER: sound playback works on Windows only.");
#endif
  }

  private static void WriteWave(string path, DmAviClip clip, int start)
  {
    int bytes = (clip.Sound.Length - start) * 2;
    var data = new byte[bytes];
    Buffer.BlockCopy(clip.Sound, start * 2, data, 0, bytes);
    using (var writer = new BinaryWriter(File.Create(path)))
    {
      writer.Write(new[] { 'R', 'I', 'F', 'F' });
      writer.Write(36 + bytes);
      writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
      writer.Write(16);
      writer.Write((short)1);
      writer.Write((short)clip.SoundChannels);
      writer.Write(clip.SoundRate);
      writer.Write(clip.SoundRate * clip.SoundChannels * 2);
      writer.Write((short)(clip.SoundChannels * 2));
      writer.Write((short)16);
      writer.Write(new[] { 'd', 'a', 't', 'a' });
      writer.Write(bytes);
      writer.Write(data);
    }
  }

  private void Step(int frames)
  {
    StopSound();
    for (int i = 0; i < 2; i++)
    {
      if (!linked && i != active) continue;
      sides[i].playing = false;
      Show(sides[i], sides[i].index + frames);
    }
    Repaint();
  }

  // Only the visible area counts, so the champion boxes are ignored when cropped.
  private bool Differs(DmAviClip clip, int index)
  {
    byte[] a = clip.Frames[index], b = clip.Frames[index - 1];
    if (a == b) return false;
    bool crop = Cropped(clip);
    int bottom = crop ? 31 : 0, rows = crop ? 136 : clip.Height, width = crop ? 224 : clip.Width;
    for (int y = bottom; y < bottom + rows; y++)
      for (int i = y * clip.Width * 4; i < (y * clip.Width + width) * 4; i++)
        if (a[i] != b[i]) return true;
    return false;
  }

  private void Jump(int direction)
  {
    Side side = sides[active];
    if (side.clip == null) return;
    for (int k = side.index + direction; k > 0 && k < side.clip.Frames.Count; k += direction)
      if (Differs(side.clip, k)) { Step(k - side.index); return; }
  }

  private void Play()
  {
    bool stop = sides.Where((side, i) => linked || i == active).Any(side => side.playing);
    StopSound();
    for (int i = 0; i < 2; i++)
    {
      Side side = sides[i];
      if ((!linked && i != active) || side.clip == null) continue;
      side.playing = !stop;
      if (stop) continue;
      if (side.index >= side.clip.Frames.Count - 1) side.index = 0;
      side.playFrom = side.index;
      side.playStart = EditorApplication.timeSinceStartup;
      if (i == active) PlaySound(side); // sound of the selected side
    }
  }

  private void Tick()
  {
    foreach (Side side in sides)
    {
      if (!side.playing || side.clip == null) continue;
      Show(side, side.playFrom
          + (int)((EditorApplication.timeSinceStartup - side.playStart) * side.clip.Fps));
      if (side.index >= side.clip.Frames.Count - 1) side.playing = false;
      Repaint();
    }
  }

  private void HandleKeys()
  {
    Event e = Event.current;
    // Owner 2026-12-31: Escape or a right click closes the viewer.
    if ((e.type == EventType.MouseDown && e.button == 1)
        || (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
    {
      e.Use();
      maximized = false;
      EditorApplication.delayCall += Close;
      return;
    }
    if (e.type != EventType.KeyDown) return;
    int many = e.shift ? 10 : 1;
    switch (e.keyCode)
    {
      case KeyCode.LeftArrow: Step(-many); break;
      case KeyCode.RightArrow: Step(many); break;
      case KeyCode.UpArrow: Jump(-1); break;
      case KeyCode.DownArrow: Jump(1); break;
      case KeyCode.Home: Step(-1000000); break;
      case KeyCode.End: Step(1000000); break;
      case KeyCode.Space:
        if (e.shift) return; // Shift+Space is Unity's own maximize
        Play();
        break;
      case KeyCode.F: maximized = !maximized; break;
      default: return;
    }
    e.Use();
    Repaint();
  }
}
