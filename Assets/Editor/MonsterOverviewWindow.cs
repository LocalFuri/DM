using System;
using System.Collections.Generic;
using System.IO;
using DM.Dungeon;
using UnityEditor;
using UnityEngine;

// The saved tuning of the Aggressive monster AI (Assets/Editor/MonsterTuning.json).
public static class MonsterTuningStore
{
  private const string TuningPath = "Assets/Editor/MonsterTuning.json";
  private const string BehaviourPath = "Assets/Editor/DosMonsterBehaviourData.json";

  [Serializable] private sealed class TuningFile { public MonsterTuning.Row[] rows; }
  [Serializable] public sealed class Behaviour
  {
    public int type, moveTicks, attackTicks, sightDistance;
    public float aggressiveMoveSpeedMultiplier;
  }
  [Serializable] private sealed class BehaviourFile
  {
    public float secondsPerTick;
    public Behaviour[] types;
  }

  private static Dictionary<int, MonsterTuning.Row> saved;
  private static Dictionary<int, Behaviour> behaviour;
  public static float SecondsPerTick { get; private set; }

  public static void Reload()
  {
    saved = new Dictionary<int, MonsterTuning.Row>();
    behaviour = new Dictionary<int, Behaviour>();
    try
    {
      BehaviourFile data = JsonUtility.FromJson<BehaviourFile>(File.ReadAllText(BehaviourPath));
      SecondsPerTick = data.secondsPerTick;
      foreach (Behaviour row in data.types) behaviour[row.type] = row;
      if (!File.Exists(TuningPath)) return; // nothing tuned yet
      TuningFile file = JsonUtility.FromJson<TuningFile>(File.ReadAllText(TuningPath));
      foreach (MonsterTuning.Row row in file.rows) saved[row.type] = row;
    }
    catch (Exception ex)
    {
      Debug.LogError("MONSTER TUNING: " + ex.Message);
    }
  }

  // Null for a type without behaviour data: it does not move or attack in ViewEdit.
  public static Behaviour BehaviourOf(int type)
  {
    if (behaviour == null) Reload();
    return behaviour.TryGetValue(type, out Behaviour row) ? row : null;
  }

  private static MonsterTuning.Row DefaultOf(int type) =>
      MonsterTuning.Default(type, BehaviourOf(type)?.aggressiveMoveSpeedMultiplier ?? 0f);

  public static MonsterTuning.Row Get(int type)
  {
    if (saved == null) Reload();
    return saved.TryGetValue(type, out MonsterTuning.Row row) ? row : DefaultOf(type);
  }

  public static bool IsTuned(int type)
  {
    if (saved == null) Reload();
    return saved.ContainsKey(type);
  }

  public static void Set(MonsterTuning.Row row)
  {
    if (saved == null) Reload();
    MonsterTuning.Clamp(row);
    saved[row.type] = row;
    Save();
  }

  public static void Reset(int type)
  {
    if (saved == null) Reload();
    if (saved.Remove(type)) Save();
  }

  public static void ResetAll()
  {
    if (saved == null) Reload();
    saved.Clear();
    Save();
  }

  private static void Save()
  {
    var file = new TuningFile { rows = new List<MonsterTuning.Row>(saved.Values).ToArray() };
    File.WriteAllText(TuningPath, JsonUtility.ToJson(file, true));
  }
}

// Tools > Monster Overview: every monster type with its DOS values and the
// Aggressive tuning.
public sealed class MonsterOverviewWindow : EditorWindow
{
  private static readonly string[] AttackTypes =
      { "Plain", "Fire", "Self", "Blunt", "Sharp", "Magic", "Mental" };
  private Vector2 scroll;
  private const float IconWidth = 40f, RowHeight = 34f;
  private const string ArtworkPath = "Assets/Editor/DosMonsterPreviewData.json";

  // The front graphic of each type, as on the Dungeon Features map.
  [Serializable] private sealed class TypeArt { public int type, graphicDescriptor; }
  [Serializable] private sealed class Descriptor { public int index, frontGraphic; }
  [Serializable] private sealed class Artwork { public int graphic; public string path; }
  [Serializable] private sealed class ArtworkFile
  {
    public TypeArt[] types;
    public Descriptor[] descriptors;
    public Artwork[] artwork;
  }

  private Dictionary<int, Texture2D> icons;

  private void LoadIcons()
  {
    icons = new Dictionary<int, Texture2D>();
    try
    {
      ArtworkFile data = JsonUtility.FromJson<ArtworkFile>(File.ReadAllText(ArtworkPath));
      foreach (TypeArt row in data.types)
      {
        Descriptor descriptor = Array.Find(data.descriptors, d => d.index == row.graphicDescriptor);
        Artwork art = descriptor == null ? null
            : Array.Find(data.artwork, a => a.graphic == descriptor.frontGraphic);
        if (art != null && !string.IsNullOrEmpty(art.path))
          icons[row.type] = AssetDatabase.LoadAssetAtPath<Texture2D>(art.path);
      }
    }
    catch (Exception ex)
    {
      Debug.LogError("MONSTER OVERVIEW: could not read the monster artwork: " + ex.Message);
    }
  }

  [MenuItem("Tools/Monster Overview &m")]
  private static void Open()
  {
    MonsterTuningStore.Reload();
    GetWindow<MonsterOverviewWindow>("Monster Overview").minSize = new Vector2(960f, 300f);
  }

  private static void Cell(string text, float width) =>
      GUILayout.Label(text, GUILayout.Width(width));

  private static int Field(int value, float width) =>
      EditorGUILayout.DelayedIntField(value, GUILayout.Width(width));

  private void OnGUI()
  {
    // Escape or a right click closes the window.
    Event input = Event.current;
    if ((input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
        || (input.type == EventType.MouseDown && input.button == 1)
        || input.type == EventType.ContextClick)
    {
      input.Use();
      Close();
      GUIUtility.ExitGUI();
    }
    EditorGUILayout.HelpBox(
        "White columns are DOS values. Tuning works only with MonsterAI: Aggressive. "
        + "Waits are in percent of DOS: below 100 is faster. Damage is built for the Screamer only.",
        MessageType.Info);
    scroll = EditorGUILayout.BeginScrollView(scroll);

    if (icons == null) LoadIcons();
    EditorGUILayout.BeginHorizontal();
    Cell("", IconWidth); Cell("Monster", 120); Cell("Health", 45); Cell("Defense", 52); Cell("Attack", 45);
    Cell("Poison", 45); Cell("Type", 48); Cell("Sight", 38); Cell("+Sight", 45);
    Cell("Move s", 52); Cell("Move %", 52); Cell("= s", 52);
    Cell("Attack s", 56); Cell("Attack %", 58); Cell("= s", 52); Cell("Damage %", 66);
    EditorGUILayout.EndHorizontal();

    for (int type = 0; type < MonsterTuning.DosValues.Length; type++)
    {
      MonsterTuning.Dos dos = MonsterTuning.DosValues[type];
      MonsterTuningStore.Behaviour data = MonsterTuningStore.BehaviourOf(type);
      MonsterTuning.Row tuned = MonsterTuningStore.Get(type);
      float tick = MonsterTuningStore.SecondsPerTick;
      int moveTicks = data != null ? data.moveTicks : dos.MoveTicks == 255 ? 0 : dos.MoveTicks;
      int attackTicks = data != null ? data.attackTicks : dos.AttackTicks;

      EditorGUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
      Rect iconRect = GUILayoutUtility.GetRect(IconWidth, RowHeight,
          GUILayout.Width(IconWidth), GUILayout.Height(RowHeight));
      if (icons.TryGetValue(type, out Texture2D icon) && icon != null)
        GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, true);
      Cell(dos.Name + (data == null ? " (idle)" : ""), 120);
      Cell(dos.Health.ToString(), 45); Cell(dos.Defense.ToString(), 52);
      Cell(dos.Attack.ToString(), 45); Cell(dos.Poison.ToString(), 45);
      Cell(dos.AttackType < AttackTypes.Length ? AttackTypes[dos.AttackType] : "?", 48);
      Cell((data != null ? data.sightDistance : dos.Sight).ToString(), 38);

      EditorGUI.BeginChangeCheck();
      int sight = Field(tuned.sightBonus, 45);
      Cell(moveTicks > 0 ? (moveTicks * tick).ToString("0.0") : "-", 52);
      int move = Field(tuned.moveWaitPercent, 52);
      Cell(moveTicks > 0
          ? (Mathf.Max(1f, moveTicks * tuned.moveWaitPercent / 100f) * tick).ToString("0.0") : "-", 52);
      Cell((attackTicks * tick).ToString("0.0"), 56);
      int attack = Field(tuned.attackWaitPercent, 58);
      Cell((attackTicks * tuned.attackWaitPercent / 100f * tick).ToString("0.0"), 52);
      int damage = Field(tuned.damagePercent, 66);
      if (EditorGUI.EndChangeCheck())
        MonsterTuningStore.Set(new MonsterTuning.Row {
          type = type, sightBonus = sight, moveWaitPercent = move,
          attackWaitPercent = attack, damagePercent = damage
        });

      if (MonsterTuningStore.IsTuned(type) && GUILayout.Button("Reset", GUILayout.Width(50)))
      {
        MonsterTuningStore.Reset(type);
        GUI.FocusControl(null);
      }
      EditorGUILayout.EndHorizontal();
    }

    EditorGUILayout.EndScrollView();
    if (GUILayout.Button("Reset all tuning", GUILayout.Width(150))
        && EditorUtility.DisplayDialog("Monster Overview", "Reset the tuning of all monsters?", "Reset", "Cancel"))
    {
      MonsterTuningStore.ResetAll();
      GUI.FocusControl(null);
    }
  }
}
