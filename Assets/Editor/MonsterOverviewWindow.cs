using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public string attackSoundPath; // empty = silent type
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

  // Owner 2026-12-31: the Dos/CodeRed switch of the overview. Dos uses the DOS
  // values and leaves the saved ones untouched.
  private const string DosValuesKey = "DM.MonsterTuning.UseDosValues";
  // Owner 2027-01-01: Dos/CodeRed for each monster type. A type without its own
  // setting is Dos.
  private static readonly Dictionary<int, bool> dosTypes = new Dictionary<int, bool>();

  public static bool IsDos(int type)
  {
    if (!dosTypes.TryGetValue(type, out bool dos))
      dosTypes[type] = dos = EditorPrefs.GetBool(DosValuesKey + "." + type, true);
    return dos;
  }

  public static void SetDos(int type, bool dos)
  {
    dosTypes[type] = dos;
    EditorPrefs.SetBool(DosValuesKey + "." + type, dos);
  }

  public static bool AnyCodeRed
  {
    get
    {
      for (int type = 0; type < MonsterTuning.DosValues.Length; type++)
        if (!IsDos(type)) return true;
      return false;
    }
  }

  public static MonsterTuning.Row DefaultOf(int type) => MonsterTuning.Default(type);

  public static MonsterTuning.Row Get(int type)
  {
    if (saved == null) Reload();
    return !IsDos(type) && saved.TryGetValue(type, out MonsterTuning.Row row)
        ? row : DefaultOf(type);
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
  [Serializable] private sealed class TypeArt { public int type, graphicDescriptor, graphicFlags; }
  [Serializable] private sealed class Descriptor { public int index, frontGraphic; }
  [Serializable] private sealed class Artwork { public int graphic; public string path; }
  [Serializable] private sealed class ArtworkFile
  {
    public TypeArt[] types;
    public Descriptor[] descriptors;
    public Artwork[] artwork;
  }

  private Dictionary<int, Texture2D> icons;
  // Owner 2026-12-31: typed values wait here and do nothing until Apply.
  private readonly Dictionary<int, MonsterTuning.Row> pending =
      new Dictionary<int, MonsterTuning.Row>();

  private void PlayAttackSound(string path)
  {
    if (string.IsNullOrEmpty(path))
    {
      ShowNotification(new GUIContent("No attack sound"), 1.0);
      return;
    }
    AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    if (clip == null) Debug.LogError("MONSTER OVERVIEW: missing sound " + path);
    else ViewportLayoutEditor.PlayEditorPreviewClip(clip);
  }

  // The monsters placed in the dungeon, for the order of the rows.
  private const string PlacementsPath = "Assets/Data/Features/DungeonFeaturePlacements.json";
  [Serializable] private sealed class Thing { public int Type; }
  [Serializable] private sealed class Placement
  {
    public int level;
    public string recordType;
    public Thing thing;
  }
  [Serializable] private sealed class PlacementFile { public Placement[] placements; }

  private Dictionary<int, int> firstLevels;
  private int[] order; // monster types, by first level, then type number

  private void LoadOrder()
  {
    firstLevels = new Dictionary<int, int>();
    try
    {
      PlacementFile data = JsonUtility.FromJson<PlacementFile>(File.ReadAllText(PlacementsPath));
      foreach (Placement entry in data.placements)
        if (entry.recordType == "Creature"
            && (!firstLevels.TryGetValue(entry.thing.Type, out int level) || entry.level < level))
          firstLevels[entry.thing.Type] = entry.level;
    }
    catch (Exception ex)
    {
      Debug.LogError("MONSTER OVERVIEW: could not read the monster placements: " + ex.Message);
    }
    order = new int[MonsterTuning.DosValues.Length];
    for (int type = 0; type < order.Length; type++) order[type] = type;
    Array.Sort(order, (a, b) =>
    {
      int first = FirstLevelOf(a).CompareTo(FirstLevelOf(b));
      return first != 0 ? first : a.CompareTo(b);
    });
  }

  // Types that are placed nowhere sort last.
  private int FirstLevelOf(int type) =>
      firstLevels.TryGetValue(type, out int level) ? level : int.MaxValue;

  private const double AttackShownSeconds = 1.0;
  private Dictionary<int, Texture2D> attackIcons;
  private int attackShownType = -1;
  private double attackShownUntil;

  // Puts the normal picture back.
  private void Update()
  {
    if (pulseType >= 0)
    {
      if (EditorApplication.timeSinceStartup >= pulseUntil) pulseType = -1;
      Repaint();
    }
    if (attackShownType < 0 || EditorApplication.timeSinceStartup < attackShownUntil) return;
    attackShownType = -1;
    Repaint();
  }

  private void LoadIcons()
  {
    icons = new Dictionary<int, Texture2D>();
    attackIcons = new Dictionary<int, Texture2D>();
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
        // Same rule as the preview: flag 32 has an attack picture, stored after
        // front, side (flag 8) and back (flag 16).
        if (descriptor == null || (row.graphicFlags & 32) == 0) continue;
        int attackGraphic = descriptor.frontGraphic + 1
            + ((row.graphicFlags & 8) != 0 ? 1 : 0) + ((row.graphicFlags & 16) != 0 ? 1 : 0);
        Artwork attack = Array.Find(data.artwork, a => a.graphic == attackGraphic);
        if (attack != null && !string.IsNullOrEmpty(attack.path))
          attackIcons[row.type] = AssetDatabase.LoadAssetAtPath<Texture2D>(attack.path);
      }
    }
    catch (Exception ex)
    {
      Debug.LogError("MONSTER OVERVIEW: could not read the monster artwork: " + ex.Message);
    }
  }

  [MenuItem("Tools/Monster Overview &m", false, 114)]
  private static void Open()
  {
    MonsterTuningStore.Reload();
    // A utility window has no tab line above its content.
    MonsterOverviewWindow window = GetWindow<MonsterOverviewWindow>(true, "Monster Overview");
    window.minSize = new Vector2(1000f, 300f);
#if UNITY_EDITOR_WIN
    // Maximized by Windows itself, once the window exists.
    EditorApplication.delayCall += Maximize;
#endif
  }

#if UNITY_EDITOR_WIN
  [System.Runtime.InteropServices.DllImport("user32.dll",
      CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
  private static extern IntPtr FindWindow(string className, string windowName);

  [System.Runtime.InteropServices.DllImport("user32.dll")]
  private static extern bool ShowWindow(IntPtr handle, int command);

  private static void Maximize()
  {
    const int ShowMaximized = 3;
    IntPtr handle = FindWindow(null, "Monster Overview");
    if (handle == IntPtr.Zero) Debug.LogError("MONSTER OVERVIEW: window not found, not maximized.");
    else ShowWindow(handle, ShowMaximized);
  }
#endif

  // A copy of a style with pure white text in every state.
  private static GUIStyle White(GUIStyle source, TextAnchor? alignment = null)
  {
    var style = new GUIStyle(source);
    style.normal.textColor = style.hover.textColor = style.active.textColor =
        style.focused.textColor = Color.white;
    if (alignment.HasValue) style.alignment = alignment.Value;
    return style;
  }

  // A column title, centred over its column.
  private static void Header(string text, float width, string tip = "")
  {
    GUIStyle style = White(GUI.skin.label, TextAnchor.MiddleCenter);
    style.fontStyle = FontStyle.Bold;
    GUILayout.Label(new GUIContent(text, tip.Length > 0 ? tip + "\nCodeRed only." : ""), style, GUILayout.Width(width));
  }

  // What changing each value does, in column order. Shown on hovering the
  // column header or a field.
  private static readonly string[] Tips =
  {
    "Extra health for every monster of this type.\nHigher: it survives more hits. Max 999.",
    "Higher: harder to hurt with melee and direct spell hits\n(not explosions or poison clouds). Max 999.",
    "Higher: champions lose more health per hit.\nOnly Screamer and Mummy attack so far. Max 255.",
    "No effect yet: monsters cannot poison champions. Max 255.",
    "Squares the monster can see.\nHigher: it notices the party from farther away. Up to original + 6.",
    "Seconds between two steps.\nLower: the monster is faster. Changes in steps of about 0.26 s.",
    "Seconds between two attacks.\nLower: it attacks more often.",
    "Multiplies the damage of a hit: 200 is double, 0 is none.\nOnly Screamer and Mummy attack so far. Max 999.",
    "Health a closing door takes from each monster under it. 0 is none. Max 999.",
    "Yes: it leaves the doorway as soon as the door starts to close.\nNo: it stays and is hit."
  };

  // Hover text over the field drawn last; it does not take clicks.
  private static void Tip(int column) =>
      GUI.Label(GUILayoutUtility.GetLastRect(),
          new GUIContent("", Tips[column] + "\nCodeRed only."), GUIStyle.none);

  private static void Cell(string text, float width) =>
      GUILayout.Label(text, White(GUI.skin.label, TextAnchor.MiddleCenter), GUILayout.Width(width));

  // A value typed above its limit is cut to the limit; the field then pulses.
  private const double PulseSeconds = 1.5;
  private int pulseType = -1;
  private int pulseColumns; // one bit per editable column, left to right
  private double pulseUntil;

  // The editable values of a row in column order.
  private static int[] Columns(MonsterTuning.Row row) => new[]
  {
    row.healthBonus, row.defenseBonus, row.attackBonus, row.poisonBonus,
    row.sightBonus, row.moveWaitTicks, row.attackWaitTicks, row.damagePercent,
    row.doorDamageBonus, row.doorStays
  };

  private void StartPulse(int type, int[] typed, int[] kept)
  {
    int columns = 0;
    for (int i = 0; i < typed.Length; i++)
      if (typed[i] > kept[i]) columns |= 1 << i;
    if (columns == 0) return;
    pulseType = type;
    pulseColumns = columns;
    pulseUntil = EditorApplication.timeSinceStartup + PulseSeconds;
    GUI.FocusControl(null); // the field then shows the limit, not the typed number
    Repaint();
  }

  private bool Pulses(int type, int column) =>
      type == pulseType && (pulseColumns & (1 << column)) != 0;

  // An orange frame that fades in and out three times.
  private void DrawPulse(Rect r)
  {
    float passed = (float)(PulseSeconds - (pulseUntil - EditorApplication.timeSinceStartup));
    var color = new Color(1f, 0.6f, 0f, Mathf.Abs(Mathf.Sin(passed * Mathf.PI * 2f)));
    const float Thickness = 3f;
    EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, Thickness), color);
    EditorGUI.DrawRect(new Rect(r.x, r.y + r.height - Thickness, r.width, Thickness), color);
    EditorGUI.DrawRect(new Rect(r.x, r.y, Thickness, r.height), color);
    EditorGUI.DrawRect(new Rect(r.x + r.width - Thickness, r.y, Thickness, r.height), color);
  }

  private int fieldCount;
  private double ignoreEntriesUntil; // right after Reset
  private string refocusName;
  private string scrollToName;
  private const double PopPauseSeconds = 0.5;
  private static double lastPopAt = -PopPauseSeconds;

  private static void PlayPop() =>
      ViewportLayoutEditor.PlayEditorPreviewClip(
          AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Pop04.wav"));

  // Anything but a whole number keeps the last valid value and pops (Reject). Very
  // long numbers are cut here; the limits of the columns apply afterwards.
  private int ParseInteger(string text, int previous, string name)
  {
    const long Huge = 1000000;
    string trimmed = text.Trim();
    string digits = trimmed.StartsWith("-") ? trimmed.Substring(1) : trimmed;
    if (digits.Length > 0 && digits.All(c => c >= '0' && c <= '9'))
    {
      if (!long.TryParse(trimmed, out long number))
        number = trimmed.StartsWith("-") ? -Huge : Huge;
      return (int)Math.Max(-Huge, Math.Min(Huge, number));
    }
    Reject(name);
    return previous;
  }

  private void Reject(string name)
  {
    // Leaving the field drops the typed text; the focus returns on the next
    // repaint, then showing the last valid value.
    GUI.FocusControl(null);
    refocusName = name;
    Repaint();
    // The field can hand the same entry back a second time when it loses the
    // focus: one pop for one entry.
    double now = EditorApplication.timeSinceStartup;
    if (now - lastPopAt > PopPauseSeconds)
      PlayPop();
    lastPopAt = now;
  }

  // Owner 2026-12-31: white at the DOS value, red while it waits for Apply,
  // yellow once applied.
  private static Color ValueColor(int value, int standard, int applied) =>
      value == standard ? Color.white : value == applied ? Color.yellow : Color.red;

  private int Field(int value, int standard, int applied, float width, bool pulse)
  {
    string shown = value.ToString();
    string text = Entry(shown, ValueColor(value, standard, applied), width, pulse,
        out string name);
    return text == shown ? value : ParseInteger(text, value, name);
  }

  // Seconds with decimals (comma or point), stored as whole game ticks. 0 ticks
  // stands for the DOS wait.
  private int SecondsField(int ticks, int appliedTicks, int dosTicks, float tick,
      float width, bool pulse)
  {
    int current = ticks > 0 ? ticks : dosTicks;
    string shown = (current * tick).ToString("0.0");
    int applied = appliedTicks > 0 ? appliedTicks : dosTicks;
    string text = Entry(shown, ValueColor(current, dosTicks, applied), width, pulse,
        out string name);
    if (text == shown) return ticks;
    if (!double.TryParse(text.Trim().Replace(',', '.'),
            System.Globalization.NumberStyles.AllowDecimalPoint
                | System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out double seconds))
    {
      Reject(name);
      return ticks;
    }
    int typed = (int)Math.Max(1.0, Math.Min(1000000.0, Math.Round(seconds / tick)));
    return typed == dosTicks ? 0 : typed;
  }

  // The box itself; returns the confirmed text, or the shown one.
  private string Entry(string shown, Color color, float width, bool pulse, out string name)
  {
    GUIStyle style = White(EditorStyles.numberField, TextAnchor.MiddleCenter);
    style.normal.textColor = style.hover.textColor =
        style.active.textColor = style.focused.textColor = color;
    // A text field, so that something that is not a number can be reported.
    // Its name is its place in drawing order, to give it the focus again.
    name = "tune" + fieldCount++;
    GUI.SetNextControlName(name);
    string text = EditorGUILayout.DelayedTextField(shown, style, GUILayout.Width(width));
    if (pulse && Event.current.type == EventType.Repaint) DrawPulse(GUILayoutUtility.GetLastRect());
    if (name == scrollToName && Event.current.type == EventType.Repaint)
    {
      GUI.ScrollTo(GUILayoutUtility.GetLastRect()); // Tab may leave the screen
      scrollToName = null;
      Repaint();
    }
    return EditorApplication.timeSinceStartup < ignoreEntriesUntil ? shown : text;
  }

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
    // Home and End jump to the top and bottom; in a number being typed they
    // keep moving the text cursor.
    if (input.type == EventType.KeyDown && !EditorGUIUtility.editingTextField
        && (input.keyCode == KeyCode.Home || input.keyCode == KeyCode.End))
    {
      scroll.y = input.keyCode == KeyCode.Home ? 0f : float.MaxValue;
      input.Use();
      Repaint();
    }
    // Enter confirms a number; the focus stays in that field.
    if (input.type == EventType.KeyDown && EditorGUIUtility.editingTextField
        && (input.keyCode == KeyCode.Return || input.keyCode == KeyCode.KeypadEnter
            || input.character == '\n'))
    {
      string focused = GUI.GetNameOfFocusedControl();
      if (focused.StartsWith("tune")) refocusName = focused;
    }
    // Tab goes to the next field that can be changed, Shift+Tab to the one
    // before; after the last one comes the first.
    if (input.type == EventType.KeyDown && (input.keyCode == KeyCode.Tab || input.character == '\t'))
    {
      // Tab arrives as a key and as a character: act once, swallow both.
      if (input.keyCode == KeyCode.Tab && fieldCount > 0)
      {
        string focused = GUI.GetNameOfFocusedControl();
        int place;
        if (focused.StartsWith("tune") && int.TryParse(focused.Substring(4), out place))
          place = (place + (input.shift ? fieldCount - 1 : 1)) % fieldCount;
        else place = input.shift ? fieldCount - 1 : 0;
        refocusName = scrollToName = "tune" + place;
        Repaint();
      }
      input.Use();
    }
    if (icons == null || attackIcons == null) LoadIcons();
    if (order == null || firstLevels == null) LoadOrder();
    // The header line stays put; it only follows the sideways scrolling.
    EditorGUILayout.BeginScrollView(new Vector2(scroll.x, 0f), GUIStyle.none, GUIStyle.none,
        GUILayout.Height(EditorGUIUtility.singleLineHeight + 4f));
    EditorGUILayout.BeginHorizontal();
    Header("", IconWidth); Header("Monster", 120); Header("Mode", 70); Header("Level", 38); Header("Health", 45); Header("+Health", 55, Tips[0]); Header("Defense", 52); Header("+Defense", 62, Tips[1]); Header("Attack", 45); Header("+Attack", 52, Tips[2]);
    Header("Poison", 45); Header("+Poison", 52, Tips[3]); Header("Type", 48); Header("Sight", 38); Header("+Sight", 45, Tips[4]);
    Header("Move s", 52); Header("+Move s", 62, Tips[5]);
    Header("Attack s", 56); Header("+Attack s", 68, Tips[6]); Header("Damage %", 66); Header("+Damage %", 76, Tips[7]);
    Header("+Leaves door", 90, Tips[9]);
    EditorGUILayout.EndHorizontal();
    EditorGUILayout.EndScrollView();

    scroll = EditorGUILayout.BeginScrollView(scroll);
    fieldCount = 0;

    foreach (int type in order)
    {
      MonsterTuning.Dos dos = MonsterTuning.DosValues[type];
      MonsterTuningStore.Behaviour data = MonsterTuningStore.BehaviourOf(type);
      // In effect now. CodeRed shows its values as a proposal until Apply.
      MonsterTuning.Row applied = MonsterTuningStore.Get(type);
      MonsterTuning.Row tuned = pending.TryGetValue(type, out MonsterTuning.Row waiting)
          ? waiting
          : MonsterTuningStore.IsDos(type) || MonsterTuningStore.IsTuned(type)
              ? applied : MonsterTuning.CodeRed(type);
      MonsterTuning.Row standard = MonsterTuningStore.DefaultOf(type);
      float tick = MonsterTuningStore.SecondsPerTick;
      int moveTicks = data != null ? data.moveTicks : dos.MoveTicks == 255 ? 0 : dos.MoveTicks;
      int attackTicks = data != null ? data.attackTicks : dos.AttackTicks;

      EditorGUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
      Rect iconRect = GUILayoutUtility.GetRect(IconWidth, RowHeight,
          GUILayout.Width(IconWidth), GUILayout.Height(RowHeight));
      Texture2D icon;
      if (type != attackShownType || !attackIcons.TryGetValue(type, out icon))
        icons.TryGetValue(type, out icon);
      if (icon != null)
        GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, true);
      // A click shows the attack picture for a moment and plays the attack sound.
      EditorGUIUtility.AddCursorRect(iconRect, MouseCursor.Link);
      if (GUI.Button(iconRect, GUIContent.none, GUIStyle.none))
      {
        attackShownType = type;
        attackShownUntil = EditorApplication.timeSinceStartup + AttackShownSeconds;
        PlayAttackSound(data?.attackSoundPath);
      }
      Cell(dos.Name + (data == null ? " (idle)" : ""), 120);
      bool rowDos = MonsterTuningStore.IsDos(type);
      var rowStyle = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
      rowStyle.normal.textColor = rowStyle.hover.textColor = rowStyle.active.textColor =
          rowStyle.focused.textColor = rowDos ? Color.green : Color.red;
      if (GUILayout.Button(rowDos ? "Dos" : "CodeRed", rowStyle, GUILayout.Width(70)))
      {
        MonsterTuningStore.SetDos(type, !rowDos);
        pending.Remove(type);
        // A field still being edited would write its old number back.
        refocusName = null;
        EditorGUIUtility.editingTextField = false;
        GUIUtility.keyboardControl = 0;
        ignoreEntriesUntil = EditorApplication.timeSinceStartup + PopPauseSeconds;
        Repaint();
        GUIUtility.ExitGUI();
      }
      Cell(firstLevels.TryGetValue(type, out int firstLevel) ? firstLevel.ToString() : "-", 38);
      // The "+" fields show the value itself and are stored as the added part.
      // The column before each one always keeps the DOS value.
      EditorGUI.BeginDisabledGroup(rowDos); // Dos: read only
      EditorGUI.BeginChangeCheck();
      Cell(dos.Health.ToString(), 45);
      int health = Field(dos.Health + tuned.healthBonus, dos.Health + standard.healthBonus, dos.Health + applied.healthBonus, 55, Pulses(type, 0)) - dos.Health;
      Tip(0);
      Cell(dos.Defense.ToString(), 52);
      int defense = Field(dos.Defense + tuned.defenseBonus, dos.Defense + standard.defenseBonus, dos.Defense + applied.defenseBonus, 62, Pulses(type, 1)) - dos.Defense;
      Tip(1);
      Cell(dos.Attack.ToString(), 45);
      int attackValue = Field(dos.Attack + tuned.attackBonus, dos.Attack + standard.attackBonus, dos.Attack + applied.attackBonus, 52, Pulses(type, 2)) - dos.Attack;
      Tip(2);
      Cell(dos.Poison.ToString(), 45);
      int poison = Field(dos.Poison + tuned.poisonBonus, dos.Poison + standard.poisonBonus, dos.Poison + applied.poisonBonus, 52, Pulses(type, 3)) - dos.Poison;
      Tip(3);
      Cell(dos.AttackType < AttackTypes.Length ? AttackTypes[dos.AttackType] : "?", 48);
      int dosSight = data != null ? data.sightDistance : dos.Sight;
      Cell(dosSight.ToString(), 38);

      // Shown as the sight itself; stored as squares added to the DOS value.
      int sight = Field(dosSight + tuned.sightBonus, dosSight + standard.sightBonus, dosSight + applied.sightBonus, 45, Pulses(type, 4)) - dosSight;
      Tip(4);
      Cell(moveTicks > 0 ? (moveTicks * tick).ToString("0.0") : "-", 52);
      // "+Move s" starts at the DOS wait. A type that never moves has none.
      int move = 0;
      if (moveTicks > 0)
      {
        move = SecondsField(tuned.moveWaitTicks, applied.moveWaitTicks, moveTicks, tick, 62, Pulses(type, 5));
        Tip(5);
      }
      else Cell("-", 62);
      Cell((attackTicks * tick).ToString("0.0"), 56);
      // "+Attack s" starts at the DOS wait, like "+Move s".
      int attack = 0;
      if (attackTicks > 0)
      {
        attack = SecondsField(tuned.attackWaitTicks, applied.attackWaitTicks, attackTicks, tick, 68, Pulses(type, 6));
        Tip(6);
      }
      else Cell("-", 68);
      // The DOS damage is 100 % for every type.
      Cell("100", 66);
      int damage = Field(tuned.damagePercent, standard.damagePercent, applied.damagePercent, 76, Pulses(type, 7));
      Tip(7);
      // Dos: a monster never leaves at once.
      int stays = tuned.doorStays;
      GUIStyle leaveStyle = White(GUI.skin.button);
      leaveStyle.normal.textColor = leaveStyle.hover.textColor = leaveStyle.active.textColor =
          leaveStyle.focused.textColor = ValueColor(stays, standard.doorStays, applied.doorStays);
      string leaves = rowDos || stays != 0 ? "No" : "Yes";
      if (GUILayout.Button(leaves, leaveStyle, GUILayout.Width(90))) stays = 1 - stays;
      Tip(9);
      if (EditorGUI.EndChangeCheck())
      {
        var row = new MonsterTuning.Row {
          type = type, sightBonus = sight, moveWaitTicks = move,
          healthBonus = health, defenseBonus = defense, attackBonus = attackValue,
          poisonBonus = poison,
          attackWaitTicks = attack, damagePercent = damage,
          doorDamageBonus = tuned.doorDamageBonus, doorStays = stays
        };
        int[] typed = Columns(row);
        MonsterTuning.Clamp(row); // cuts the row down to the limits
        // Owner 2026-12-31: back at the original values there is nothing to
        // apply or reset, so they are restored at once and no button shows.
        if (Columns(row).SequenceEqual(Columns(standard)))
        {
          pending.Remove(type);
          MonsterTuningStore.Set(row);
        }
        else if (Columns(row).SequenceEqual(Columns(MonsterTuningStore.Get(type))))
          pending.Remove(type);
        else pending[type] = row;
        StartPulse(type, typed, Columns(row));
      }
      EditorGUI.EndDisabledGroup();

      // Only while at least one value is red or yellow.
      bool deviates = tuned.sightBonus != standard.sightBonus
          || tuned.healthBonus != standard.healthBonus
          || tuned.defenseBonus != standard.defenseBonus
          || tuned.attackBonus != standard.attackBonus
          || tuned.poisonBonus != standard.poisonBonus
          || tuned.moveWaitTicks != standard.moveWaitTicks
          || tuned.attackWaitTicks != standard.attackWaitTicks
          || tuned.damagePercent != standard.damagePercent
          || tuned.doorDamageBonus != standard.doorDamageBonus
          || tuned.doorStays != standard.doorStays;
      bool resetPressed = false;
      // Owner 2027-01-01: also on a CodeRed proposal; Reset applies the DOS values.
      if (deviates && !rowDos)
        resetPressed = GUILayout.Button("Reset", White(GUI.skin.button), GUILayout.Width(50));
      else if (deviates || pending.ContainsKey(type))
        GUILayout.Space(50 + GUI.skin.button.margin.horizontal); // Apply keeps its column
      // Owner 2026-12-31: only while a value is waiting; gone once applied.
      bool hasWaiting = !Columns(tuned).SequenceEqual(Columns(applied));
      if (hasWaiting)
      {
        GUIStyle applyStyle = White(GUI.skin.button);
        applyStyle.normal.textColor = applyStyle.hover.textColor =
            applyStyle.active.textColor = applyStyle.focused.textColor = Color.red;
        if (GUILayout.Button("Apply", applyStyle, GUILayout.Width(50)) && !resetPressed)
        {
          MonsterTuningStore.Set(tuned);
          pending.Remove(type);
          Repaint();
        }
      }
      if (resetPressed)
      {
        pending.Remove(type);
        MonsterTuningStore.Set(MonsterTuningStore.DefaultOf(type));
        // Owner 2027-01-01: Reset also switches a CodeRed type back to Dos.
        MonsterTuningStore.SetDos(type, true);
        // A field still being edited would write its old number back.
        refocusName = null;
        EditorGUIUtility.editingTextField = false;
        GUIUtility.keyboardControl = 0;
        ignoreEntriesUntil = EditorApplication.timeSinceStartup + PopPauseSeconds;
        PlayPop();
        Repaint();
      }
      EditorGUILayout.EndHorizontal();
      // Line between this monster and the next.
      EditorGUI.DrawRect(GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true)),
          new Color(0.45f, 0.45f, 0.45f));
    }

    // Room below the last monster so it scrolls fully into view.
    GUILayout.Space(RowHeight);
    EditorGUILayout.EndScrollView();

    if (refocusName != null && Event.current.type == EventType.Repaint)
    {
      EditorGUI.FocusTextInControl(refocusName);
      refocusName = null;
      Repaint();
    }
  }
}
