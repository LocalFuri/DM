using System;
using System.Collections.Generic;
using System.IO;
using DM.Champions;
using DM.Dos;
using DM.Magic;
using UnityEditor;
using UnityEngine;

// Tools > Copy DOS to Unity (was "Dos Ref"): the DOS save next to Unity, per champion. Differences are
// red. Owner 2027-01-01: while the window is open, the DOS values are copied
// into Unity by themselves; the DOS save is only read.
public sealed class DosRefWindow : EditorWindow
{
  // Owner 2026-12-28: the DOS save is always this file.
  internal const string SavePath =
      @"C:\Users\Localghost\D-Fend Reloaded\VirtualHD\Dungeon Master\DMSAVE.DAT";
  private const float LabelWidth = 290f, CellWidth = 95f, ColumnWidth = 2f * CellWidth + 16f;
  private static readonly string[] Powers = { "Lo", "Um", "On", "Ee", "Pal", "Mon" };
  private static readonly string[] Attributes =
      { "Strength", "Dexterity", "Wisdom", "Vitality", "Anti-Magic", "Anti-Fire" };

  // The save time and party of the last copy. Kept over a script reload.
  private const string CopiedKey = "DM.DosRef.CopiedState";

  private const string CopiedAtKey = "DM.DosRef.CopiedAt";
  private static readonly string[] Places = { "Front left", "Front right", "Back right", "Back left" };
  // DOS slot numbers in the order they are listed, and their names.
  private static readonly int[] ItemSlots =
      { 0, 1, 2, 10, 3, 4, 5, 11, 6, 12, 7, 8, 9,
        13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 };
  private static readonly string[] ItemSlotNames =
      { "Ready hand", "Action hand", "Head", "Neck", "Torso", "Legs", "Feet",
        "Pouch 1", "Pouch 2", "Quiver 1", "Quiver 2", "Quiver 3", "Quiver 4" };

  private Vector2 scroll;
  // Where the header put each champion's column; the body colour follows it.
  private readonly Rect[] columns = new Rect[4];
  [NonSerialized] private bool drawingHeader;
  private int power = 1;
  [NonSerialized] private DosChampion[] dos;
  [NonSerialized] private DateTime readTime;
  [NonSerialized] private string error;
  [NonSerialized] private GUIStyle same, different, bold, heading;
  // Champion colours of the columns being drawn, as in Champion Overview.
  [NonSerialized] private readonly List<Color> tints = new List<Color>();

  // Owner 2027-01-01: Alt+D copies without showing this window. Only a copy that
  // did not happen is reported, in the Console.
  [MenuItem("Tools/Copy DOS to Unity &d", false, 104)]
  private static void CopySilently()
  {
    ViewportLayoutEditor.OpenBehindInspector(null);
    SessionState.EraseString(CopiedKey);
    // ViewEdit may only just have been opened.
    EditorApplication.delayCall += () =>
    {
      var copier = CreateInstance<DosRefWindow>();
      try
      {
        copier.CopyDoorsIfChanged();
        copier.CopyIfChanged();
        if (SessionState.GetString(CopiedKey, string.Empty).Length == 0)
          Debug.LogWarning("COPY DOS TO UNITY: " + (copier.error
              ?? "nothing copied. Leave Play mode or pause, put down an item on the mouse "
              + "pointer, and check that the DOS save has champions."));
      }
      finally { DestroyImmediate(copier); }
    };
  }

  // Owner 2027-01-02: puts the DOS party on Unity's square (same level). DOS
  // must then load the save again. Unity is not changed by this.
  [MenuItem("Tools/Teleport DOS Party to Unity Square", false, 106)]
  private static void TeleportDosParty()
  {
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    if (source == null)
    {
      EditorUtility.DisplayDialog("Teleport DOS party", "Open ViewEdit first.", "OK");
      return;
    }
    string[] pose = source.DosRefUnityPose.Split(' '); // level x y facing
    int level = int.Parse(pose[0]), x = int.Parse(pose[1]), y = int.Parse(pose[2]);
    if (!EditorUtility.DisplayDialog("Teleport DOS party",
            "Move the party in the DOS save to level " + level + ", square " + x + "," + y
            + "?\n\nSave and quit the game in DOS first. The save as it is now is kept as \""
            + DosTeleport.BackupName + "\".", "Teleport", "Cancel")) return;
    try
    {
      DosTeleport.MoveParty(SavePath, level, x, y);
    }
    catch (Exception exception) when (exception is IOException
        || exception is InvalidDataException || exception is UnauthorizedAccessException
        || exception is IndexOutOfRangeException)
    {
      EditorUtility.DisplayDialog("Teleport DOS party", exception.Message, "OK");
      return;
    }
    // Only the position is new: do not copy this save back over Unity's game.
    var reader = CreateInstance<DosRefWindow>();
    try
    {
      reader.ReadIfChanged(SavePath);
      SessionState.SetString(CopiedKey, reader.CopyState(source));
    }
    finally { DestroyImmediate(reader); }
    EditorUtility.DisplayDialog("Teleport DOS party",
        "Done. Start DOS and resume the saved game.", "OK");
  }

  [MenuItem("Tools/Copy DOS to Unity (show values)", false, 105)]
  private static void Open()
  {
    // Owner 2026-12-31: the champions come from ViewEdit, so it is started
    // when closed, as a click on the game does.
    ViewportLayoutEditor.OpenBehindInspector(null);
    // Choosing the menu item copies again, also when nothing has changed.
    SessionState.EraseString(CopiedKey);
    GetWindow<DosRefWindow>("Copy DOS to Unity").minSize = new Vector2(600f, 400f);
  }

  private void OnEnable() => readTime = default(DateTime);

  // Also picks up a new DOS save and changes made in ViewEdit.
  // Which save and which ViewEdit the doors were copied for. Not kept over a
  // recompile, which reloads the maps, so they are copied again then.
  [NonSerialized] private DateTime doorsRead;
  [NonSerialized] private ViewportLayoutEditor doorsSource;

  // Before the party moves: a level loaded by the move gets the doors too.
  private void CopyDoorsIfChanged()
  {
    ReadIfChanged(SavePath);
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    if (dos == null || source == null || Application.isPlaying
        || (doorsRead == readTime && doorsSource == source)) return;
    try
    {
      source.SetDosRefDoors(DosSave.ReadDoors(SavePath));
      doorsRead = readTime;
      doorsSource = source;
    }
    // Tried again at the next update: DOS may be writing the file.
    catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
    {
      error = exception.Message;
    }
  }

  private void OnInspectorUpdate()
  {
    CopyDoorsIfChanged();
    CopyIfChanged();
    Repaint();
  }

  private const string UndoPoseKey = "DM.DosRef.UndoPose"; // "level x y facing"

  private static void UndoPosition(ViewportLayoutEditor source)
  {
    string[] parts = SessionState.GetString(UndoPoseKey, string.Empty).Split(' ');
    if (parts.Length == 4
        && source.MoveDosRefParty(int.Parse(parts[0]), int.Parse(parts[1]),
            int.Parse(parts[2]), int.Parse(parts[3])))
      SessionState.EraseString(UndoPoseKey);
  }

  // A new DOS save or another champion in the Unity party starts a copy.
  private void CopyIfChanged()
  {
    ReadIfChanged(SavePath);
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    // An item on the mouse pointer is put down first, so it is not lost.
    if (dos == null || dos.Length == 0 || source == null || source.DosCopyMustWait) return;
    string state = CopyState(source);
    string copied = SessionState.GetString(CopiedKey, string.Empty);
    if (state == copied) return;
    // Champions are recruited once per save, so one dismissed in Unity stays out.
    bool recruit = !copied.StartsWith(readTime.Ticks.ToString(), StringComparison.Ordinal);
    // Owner 2027-01-01: Unity also goes to the level, square and facing of the
    // save. Not possible while paused; tried again.
    string before = source.DosRefUnityPose;
    if (!source.MoveDosRefParty(
            dos[0].PartyLevel, dos[0].PartyX, dos[0].PartyY, dos[0].PartyFacing)) return;
    if (source.DosRefUnityPose != before) SessionState.SetString(UndoPoseKey, before);
    try
    {
      source.CopyDosRefToUnity(dos, SavePath, recruit);
      KeepSaveCopy();
      SessionState.SetString(CopiedKey, CopyState(source));
      SessionState.SetString(CopiedAtKey, DateTime.Now.ToString("HH:mm:ss"));
      error = null;
    }
    // Tried again at the next update: DOS may be writing the file.
    catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
    {
      error = exception.Message;
    }
  }

  // The save that was just transferred, kept in the project folder.
  private static void KeepSaveCopy()
  {
    try
    {
      DosSaveCopy.Keep(SavePath, Path.GetDirectoryName(Application.dataPath));
    }
    catch (Exception exception) when (exception is IOException
        || exception is UnauthorizedAccessException)
    {
      Debug.LogWarning("COPY DOS TO UNITY: the save was not kept. " + exception.Message);
    }
  }

  // The save and which of its champions are in the Unity party.
  private string CopyState(ViewportLayoutEditor source)
  {
    string state = readTime.Ticks.ToString();
    for (int slot = 0; slot < 4; slot++)
    {
      ViewportLayoutEditor.OverviewChampion champion = source.GetOverviewChampion(slot);
      if (champion != null && dos != null && Array.Exists(dos,
              d => string.Equals(d.Name, champion.Name, StringComparison.OrdinalIgnoreCase)))
        state += " " + champion.Name;
    }
    return state;
  }

  private void ReadIfChanged(string path)
  {
    if (!File.Exists(path))
    {
      dos = null;
      error = "File not found: " + path;
      readTime = default(DateTime);
      return;
    }
    DateTime written = File.GetLastWriteTime(path);
    if (written == readTime) return;
    try
    {
      dos = DosSave.Read(path);
      readTime = written;
      error = null;
    }
    // Tried again at the next repaint: DOS may be writing the file.
    catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
    {
      dos = null;
      error = exception.Message;
    }
  }

  private void OnGUI()
  {
    // Owner 2026-12-28: Escape or the right mouse button closes the window.
    Event input = Event.current;
    if ((input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
        || (input.type == EventType.MouseDown && input.button == 1))
    {
      input.Use();
      Close();
      GUIUtility.ExitGUI();
    }
    // Owner 2026-12-28: arrow up jumps to the top, arrow down to the bottom.
    if (input.type == EventType.KeyDown
        && (input.keyCode == KeyCode.UpArrow || input.keyCode == KeyCode.DownArrow))
    {
      // The scroll view limits this to its own end.
      scroll.y = input.keyCode == KeyCode.UpArrow ? 0f : 100000f;
      input.Use();
      Repaint();
    }

    if (same == null)
    {
      // Black text: the column backgrounds are light, also in the dark editor theme.
      same = Coloured(new GUIStyle(EditorStyles.label), Color.black);
      bold = Coloured(new GUIStyle(EditorStyles.boldLabel), Color.black);
      different = Coloured(new GUIStyle(EditorStyles.boldLabel), new Color(0.8f, 0f, 0f));
      heading = new GUIStyle(bold) { alignment = TextAnchor.MiddleCenter };
      // Owner 2026-12-28: numbers right aligned, clear of the next column.
      foreach (GUIStyle number in new[] { same, different })
      {
        number.alignment = TextAnchor.MiddleRight;
        number.padding = new RectOffset(0, 12, number.padding.top, number.padding.bottom);
      }
    }

    GUILayout.Label(dos == null ? SavePath
        : SavePath + "   saved " + readTime.ToString("dd.MM.yyyy HH:mm:ss"));

    if (Event.current.type == EventType.Layout) ReadIfChanged(SavePath);
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
    if (source == null) EditorGUILayout.HelpBox("Open ViewEdit first (Alt+V).", MessageType.Info);
    if (dos == null || source == null) return;

    // Owner 2027-01-01: level and coordinates as in the CSBwin overlay; red if apart.
    if (dos.Length > 0)
    {
      string dosPosition = "LEVEL " + dos[0].PartyLevel + " - " + dos[0].PartyX + ","
          + dos[0].PartyY + " - " + new[] { "NORTH", "EAST", "SOUTH", "WEST" }[dos[0].PartyFacing];
      string unityPosition = source.DosRefUnityPosition;
      GUIStyle style = dosPosition == unityPosition ? bold
          : new GUIStyle(different) { alignment = TextAnchor.MiddleLeft };
      GUILayout.Label("DOS (last save): " + dosPosition, style);
      GUILayout.Label("Unity: " + unityPosition, style);
    }

    if (ViewportLayoutEditor.OverviewWizardLevel >= 0 || ViewportLayoutEditor.OverviewMaxSkillOn)
      EditorGUILayout.HelpBox("Tools > Wizard or Raise Skills is ON: Unity levels are overridden.",
          MessageType.Warning);

    // Champions are matched by name.
    var slots = new List<int>();
    var unity = new List<ViewportLayoutEditor.OverviewChampion>();
    var saved = new List<DosChampion>();
    string missing = string.Empty;
    for (int slot = 0; slot < 4; slot++)
    {
      ViewportLayoutEditor.OverviewChampion champion = source.GetOverviewChampion(slot);
      if (champion == null) continue;
      DosChampion match = Array.Find(dos,
          d => string.Equals(d.Name, champion.Name, StringComparison.OrdinalIgnoreCase));
      if (match == null)
      {
        missing += " " + champion.Name;
        continue;
      }
      slots.Add(slot);
      unity.Add(champion);
      saved.Add(match);
    }
    if (missing.Length > 0)
      EditorGUILayout.HelpBox("Not in the DOS save:" + missing, MessageType.Warning);
    int count = slots.Count;

    EditorGUILayout.BeginHorizontal();
    GUILayout.Label("Copies by itself while this window is open.", GUILayout.ExpandWidth(false));
    using (new EditorGUI.DisabledScope(!ViewportLayoutEditor.CanUndoDosRefCopy))
      if (GUILayout.Button("Undo copy", GUILayout.Width(100f)))
      {
        source.UndoDosRefCopy();
        UndoPosition(source);
        // The undone party must not start the copy again.
        SessionState.SetString(CopiedKey, CopyState(source));
        GUIUtility.ExitGUI();
      }
    EditorGUILayout.EndHorizontal();

    tints.Clear();
    foreach (ViewportLayoutEditor.OverviewChampion champion in unity) tints.Add(champion.Color);

    // Owner 2026-12-28: the header stays put; it only follows sideways.
    GUILayout.BeginScrollView(new Vector2(scroll.x, 0f), false, false,
        GUIStyle.none, GUIStyle.none, GUILayout.Height(2f * EditorGUIUtility.singleLineHeight + 8f));
    Header(count, i => unity[i].DisplayName);
    GUILayout.EndScrollView();
    // Owner 2026-12-28: no dark bar between champions. One block of colour per
    // column, up to the next one, instead of a tint per line.
    Rect body = EditorGUILayout.BeginVertical();
    if (Event.current.type == EventType.Repaint)
      for (int i = 0; i < count; i++)
      {
        float right = i < count - 1 ? columns[i + 1].x : columns[i].xMax;
        EditorGUI.DrawRect(new Rect(body.x + columns[i].x - scroll.x, body.y,
            right - columns[i].x, body.height), Color.Lerp(Color.white, tints[i], 0.18f));
      }
    scroll = EditorGUILayout.BeginScrollView(scroll);

    Title("Class experience (level)");
    for (int skill = 0; skill < 4; skill++)
      Row(ViewportLayoutEditor.OverviewClasses[skill], count,
          i => Skill(saved[i].Experience[skill], saved[i].Mastery(skill)),
          i => Skill(unity[i].ClassExperience[skill], source.GetDosRefMastery(slots[i], skill)));

    Title("Hidden skill experience (level)");
    for (int skill = 4; skill < 20; skill++)
      Row(ViewportLayoutEditor.OverviewClasses[(skill - 4) / 4] + "  "
              + ViewportLayoutEditor.OverviewSubskills[skill - 4], count,
          i => Skill(saved[i].Experience[skill], saved[i].Mastery(skill)),
          i => Skill(unity[i].SubExperience[skill - 4], source.GetDosRefMastery(slots[i], skill)));

    Title("Stats (current / maximum)");
    Row("Health", count, i => Pair(saved[i].Health, saved[i].MaximumHealth),
        i => Pair(unity[i].Health, unity[i].MaximumHealth));
    Row("Stamina", count, i => Pair(saved[i].Stamina, saved[i].MaximumStamina),
        i => Pair(unity[i].Stamina, unity[i].MaximumStamina));
    Row("Mana", count, i => Pair(saved[i].Mana, saved[i].MaximumMana),
        i => Pair(unity[i].Mana, unity[i].MaximumMana));
    for (int a = 0; a < Attributes.Length; a++)
      Row(Attributes[a], count, i => Pair(saved[i].Current[a + 1], saved[i].Maximum[a + 1]),
          i => Pair(unity[i].Attribute[a], unity[i].AttributeNormal[a]));
    Row("Food", count, i => saved[i].Food.ToString(), i => FoodWater(source, slots[i], true));
    Row("Water", count, i => saved[i].Water.ToString(), i => FoodWater(source, slots[i], false));

    // Owner 2027-01-01: what the copy moved, below Water.
    string copiedAt = SessionState.GetString(CopiedAtKey, string.Empty);
    Title("Status" + (copiedAt.Length > 0 ? "   (last copy " + copiedAt + ")" : string.Empty));
    int savedStage = source.GetDosRefSavedLightStage(dos);
    Row("Light level", count, i => savedStage > 0 ? "D" + savedStage : "-",
        i => "D" + source.DosRefUnityLightStage);
    Row("Place in party", count, i => Places[saved[i].Position],
        i => Places[source.GetDosRefPlace(slots[i])]);

    Title("Carried items");
    for (int line = 0; line < ItemSlots.Length; line++)
    {
      int dosSlot = ItemSlots[line];
      var dosNames = new string[count];
      var unityNames = new string[count];
      bool used = false;
      for (int i = 0; i < count; i++)
      {
        dosNames[i] = saved[i].Items?[dosSlot]?.Name ?? string.Empty;
        unityNames[i] = source.GetDosRefItemName(slots[i], dosSlot);
        // The same item spelled another way is not a difference.
        if (ViewportLayoutEditor.SameDosRefItem(dosNames[i], unityNames[i]))
          unityNames[i] = dosNames[i];
        used |= dosNames[i].Length > 0 || unityNames[i].Length > 0;
      }
      if (!used) continue;
      Row(line < ItemSlotNames.Length ? ItemSlotNames[line]
              : "Backpack " + (line - ItemSlotNames.Length + 1), count,
          i => dosNames[i].Length > 0 ? dosNames[i] : "-",
          i => unityNames[i].Length > 0 ? unityNames[i] : "-");
    }

    Title("Spell success chance");
    Cells(count, 0.18f, PowerButton, i => { });
    foreach (SpellRecipe recipe in SpellData.Recipes)
    {
      if (!ViewportLayoutEditor.TryGetDosRefSpell(recipe.EffectId, out int difficulty, out int skill))
        continue;
      int required = difficulty + power + 1;
      Row(recipe.Name, count,
          i => Chance(required - saved[i].Mastery(skill), saved[i].Current[3]),
          i => ViewportLayoutEditor.DosRefTestSpellOn ? "100%"
              : Chance(required - source.GetDosRefMastery(slots[i], skill), unity[i].Attribute[2]),
          "(" + string.Join(" ", recipe.Symbols) + ")");
    }

    GUILayout.Space(8f);
    GUILayout.Label("Levels and chances leave out item bonuses. Levels include temporary experience; "
        + "the experience numbers do not.", EditorStyles.wordWrappedMiniLabel);
    EditorGUILayout.EndScrollView();
    EditorGUILayout.EndVertical();
  }

  // Owner 2026-12-28: each power rune with its level right aligned. Unity's
  // own dropdown can't do that, so the list is drawn here.
  private void PowerButton()
  {
    Rect button = GUILayoutUtility.GetRect(LabelWidth, 18f, GUILayout.Width(LabelWidth));
    button.width = PowerList.Width;
    bool open = GUI.Button(button, Powers[power], EditorStyles.popup);
    // Kept clear of the dropdown arrow.
    GUI.Label(new Rect(button.x, button.y, button.width - 20f, button.height),
        PowerList.Level(power), PowerList.Right(EditorStyles.label));
    if (!open) return;
    PopupWindow.Show(button, new PowerList(power, chosen =>
    {
      power = chosen;
      Repaint();
    }));
    GUIUtility.ExitGUI();
  }

  private sealed class PowerList : PopupWindowContent
  {
    public const float Width = 100f;
    private const float Line = 20f;
    private readonly int selected;
    private readonly Action<int> choose;

    public PowerList(int selected, Action<int> choose)
    {
      this.selected = selected;
      this.choose = choose;
    }

    public static string Level(int index) => "(" + (index + 1) + ")";

    public static GUIStyle Right(GUIStyle style) =>
        new GUIStyle(style) { alignment = TextAnchor.MiddleRight };

    public override Vector2 GetWindowSize() => new Vector2(Width, Powers.Length * Line);

    // For the highlight under the mouse.
    public override void OnOpen() => editorWindow.wantsMouseMove = true;

    public override void OnGUI(Rect area)
    {
      if (Event.current.type == EventType.MouseMove) editorWindow.Repaint();
      GUIStyle level = Right(EditorStyles.label);
      for (int i = 0; i < Powers.Length; i++)
      {
        var line = new Rect(0f, i * Line, area.width, Line);
        if (i == selected || line.Contains(Event.current.mousePosition))
          EditorGUI.DrawRect(line, new Color(0.3f, 0.55f, 0.9f, i == selected ? 0.5f : 0.25f));
        bool clicked = GUI.Button(line, GUIContent.none, GUIStyle.none);
        GUI.Label(new Rect(8f, line.y, line.width - 16f, Line), Powers[i], EditorStyles.label);
        GUI.Label(new Rect(8f, line.y, line.width - 16f, Line), Level(i), level);
        if (!clicked) continue;
        choose(i);
        editorWindow.Close();
      }
    }
  }

  private static string Skill(long experience, int mastery) => experience + " (" + mastery + ")";

  private static string Pair(int current, int maximum) => current + "/" + maximum;

  private static string FoodWater(ViewportLayoutEditor source, int slot, bool food)
  {
    if (!source.TryGetDosRefFoodWater(slot, out int foodValue, out int waterValue)) return "-";
    int value = food ? foodValue : waterValue;
    return value == int.MinValue ? "-" : value.ToString();
  }

  // One check per missing level, each against Wisdom + 15 (at most 115) out of 128.
  private static string Chance(int missing, int wisdom)
  {
    double one = (Math.Min(wisdom + 15, 115) + 1) / 128.0;
    return Math.Round(100.0 * Math.Pow(one, Math.Max(0, missing))) + "%";
  }

  private static GUIStyle Coloured(GUIStyle style, Color colour)
  {
    style.normal.textColor = style.hover.textColor = colour;
    return style;
  }

  // One line: the label column, then one tinted column per champion.
  private void Cells(int count, float strength, Action label, Action<int> cell)
  {
    EditorGUILayout.BeginHorizontal();
    label();
    for (int i = 0; i < count; i++)
    {
      Rect column = EditorGUILayout.BeginHorizontal(GUILayout.Width(ColumnWidth));
      // Header only; drawn before the text. The extra width reaches the next
      // column, which paints over the overlap.
      if (drawingHeader && Event.current.type == EventType.Repaint)
      {
        columns[i] = column;
        EditorGUI.DrawRect(new Rect(column.x, column.y - 2f,
            column.width + (i < count - 1 ? 16f : 0f), column.height + 4f),
            Color.Lerp(Color.white, tints[i], strength));
      }
      cell(i);
      GUILayout.FlexibleSpace();
      EditorGUILayout.EndHorizontal();
      GUILayout.Space(6f);
    }
    GUILayout.FlexibleSpace();
    EditorGUILayout.EndHorizontal();
  }

  private void Title(string title)
  {
    Cells(tints.Count, 0.18f, () => GUILayout.Label(" ", GUILayout.Width(LabelWidth)),
        i => GUILayout.Label(" ", same));
    Cells(tints.Count, 0.18f,
        () => GUILayout.Label(title, EditorStyles.boldLabel, GUILayout.Width(LabelWidth)),
        i => GUILayout.Label(" ", same));
  }

  // Owner 2026-12-28: the name centred over "Dos" and "Unity", each centred
  // over its value column.
  private void Header(int count, Func<int, string> name)
  {
    drawingHeader = true;
    Cells(count, 0.65f, () => GUILayout.Label(" ", GUILayout.Width(LabelWidth)),
        i => GUILayout.Label(name(i), heading,
            GUILayout.Width(2f * CellWidth + heading.margin.right)));
    Cells(count, 0.18f, () => GUILayout.Label(" ", GUILayout.Width(LabelWidth)), i =>
    {
      GUILayout.Label("Dos", heading, GUILayout.Width(CellWidth));
      GUILayout.Label("Unity", heading, GUILayout.Width(CellWidth));
    });
    drawingHeader = false;
  }

  // "rightText" sits right aligned in the label column (the runes of a spell).
  private void Row(string label, int count, Func<int, string> dosValue, Func<int, string> unityValue,
      string rightText = null)
  {
    Cells(count, 0.18f, () =>
    {
      GUILayout.Label(label, GUILayout.Width(LabelWidth));
      if (rightText == null || Event.current.type != EventType.Repaint) return;
      Rect line = GUILayoutUtility.GetLastRect();
      line.width -= 8f;
      GUI.Label(line, rightText, PowerList.Right(EditorStyles.label));
    }, i =>
    {
      string left = dosValue(i), right = unityValue(i);
      GUIStyle style = left == right ? same : different;
      GUILayout.Label(left, style, GUILayout.Width(CellWidth));
      GUILayout.Label(right, style, GUILayout.Width(CellWidth));
    });

    // Owner 2026-12-28: a line under every row, out to the last champion.
    if (count == 0 || Event.current.type != EventType.Repaint) return;
    Rect row = GUILayoutUtility.GetLastRect();
    EditorGUI.DrawRect(new Rect(row.x, row.yMax, columns[count - 1].xMax - row.x, 1f),
        new Color(0.5f, 0.5f, 0.5f, 0.6f));
  }
}
