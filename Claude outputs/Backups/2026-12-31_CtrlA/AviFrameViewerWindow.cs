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
    public AudioClip sound;
    public bool playing;
    public double playStart;
    public int playFrom;
  }

  private Side[] sides;
  private int active;
  private bool linked;
  private bool dungeonOnly = true;

  [MenuItem("Tools/AVI Frame Viewer &a", false, 103)]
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
      if (side.sound != null) DestroyImmediate(side.sound);
    }
  }

  // The newest Ctrl+T recording goes to the Unity side.
  private void OpenLatestRecording()
  {
    if (!Directory.Exists(RecordingFolder)) return;
    string latest = new DirectoryInfo(RecordingFolder).GetFiles("DM_Throw_*.avi")
        .OrderByDescending(file => file.LastWriteTimeUtc)
        .Select(file => file.FullName).FirstOrDefault();
    if (latest != null) Load(1, latest);
  }

  private void Load(int which, string path)
  {
    Side side = sides[which];
    StopSound();
    if (side.sound != null) DestroyImmediate(side.sound);
    side.playing = false;
    side.clip = null;
    side.error = null;
    side.path = path;
    side.index = 0;
    side.shown = -1;
    try
    {
      side.clip = DmAviClip.Load(path);
      side.sound = MakeSound(side.clip);
      EditorPrefs.SetString(PathKey + which, path);
    }
    catch (Exception exception)
    {
      // For example a recording that is still running.
      side.error = exception.Message;
    }
    Repaint();
  }

  private void OnGUI()
  {
    HandleKeys();
    using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
    {
      linked = GUILayout.Toggle(linked, "Step both together", EditorStyles.toolbarButton);
      dungeonOnly = GUILayout.Toggle(dungeonOnly, "Dungeon view only", EditorStyles.toolbarButton);
      if (GUILayout.Button("Latest Ctrl+T recording", EditorStyles.toolbarButton)) OpenLatestRecording();
      if (GUILayout.Button("Full screen (F)", EditorStyles.toolbarButton)) maximized = !maximized;
      GUILayout.FlexibleSpace();
    }
    using (new EditorGUILayout.HorizontalScope())
      for (int i = 0; i < 2; i++) DrawSide(i);
    EditorGUILayout.LabelField("Left/Right: 1 frame (Shift: 10)   Up/Down: previous/next change"
        + "   Space: play   Home/End   Click a side to select it", EditorStyles.miniLabel);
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

  private static AudioClip MakeSound(DmAviClip clip)
  {
    if (clip.Sound.Length == 0) return null;
    var samples = new float[clip.Sound.Length];
    for (int i = 0; i < samples.Length; i++) samples[i] = clip.Sound[i] / 32768f;
    AudioClip sound = AudioClip.Create("AviSound", samples.Length / clip.SoundChannels,
        clip.SoundChannels, clip.SoundRate, false);
    sound.hideFlags = HideFlags.HideAndDontSave;
    sound.SetData(samples, 0);
    return sound;
  }

  // The editor's preview player: one sound at a time.
  private static void CallAudioUtil(string method, Type[] types, object[] values)
  {
    Type audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
    audioUtil?.GetMethod(method, System.Reflection.BindingFlags.Static
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
        null, types, null)?.Invoke(null, values);
  }

  private static void StopSound() =>
      CallAudioUtil("StopAllPreviewClips", Type.EmptyTypes, new object[0]);

  private static void PlaySound(Side side)
  {
    if (side.sound == null)
    {
      Debug.Log("AVI SOUND: " + side.title + " has no sound; samples in file " + side.clip.Sound.Length);
      return;
    }
    int start = (int)(side.index / side.clip.Fps * side.sound.frequency);
    if (start < side.sound.samples)
      CallAudioUtil("PlayPreviewClip", new[] { typeof(AudioClip), typeof(int), typeof(bool) },
          new object[] { side.sound, start, false });

    // Temporary diagnostics: remove when the viewer sound works.
    var data = new float[side.sound.samples * side.sound.channels];
    float peak = 0f;
    if (side.sound.GetData(data, 0))
      foreach (float value in data) peak = Mathf.Max(peak, Mathf.Abs(value));
    Type util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
    var isPlaying = util?.GetMethod("IsPreviewClipPlaying", System.Reflection.BindingFlags.Static
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
    Debug.Log("AVI SOUND: " + side.title + " | start sample " + start + " of " + side.sound.samples
        + " | peak " + peak.ToString("0.000") + " | playing " + (isPlaying?.Invoke(null, null) ?? "unknown")
        + " | editor muted " + EditorUtility.audioMasterMute);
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
