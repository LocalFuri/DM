using System;
using System.Collections.Generic;
using System.IO;
using DM.Champions;
using DM.Dos;
using DM.Magic;
using UnityEditor;
using UnityEngine;

// Tools > Dos Ref: the DOS save next to Unity, per champion. Differences are
// red. "Copy DOS to Unity" changes Unity; the DOS save is only read.
public sealed class DosRefWindow : EditorWindow
{
  // Owner 2026-12-28: the DOS save is always this file.
  private const string SavePath =
      @"C:\Users\Localghost\D-Fend Reloaded\VirtualHD\Dungeon Master\DMSAVE.DAT";
  private const float LabelWidth = 190f, CellWidth = 95f, ColumnWidth = 2f * CellWidth + 16f;
  private static readonly string[] Powers = { "Lo", "Um", "On", "Ee", "Pal", "Mon" };
  private static readonly string[] Attributes =
      { "Strength", "Dexterity", "Wisdom", "Vitality", "Anti-Magic", "Anti-Fire" };

  private Vector2 scroll;
  private int power = 1;
  [NonSerialized] private DosChampion[] dos;
  [NonSerialized] private DateTime readTime;
  [NonSerialized] private string error;
  [NonSerialized] private GUIStyle same, different, bold, heading;
  // Champion colours of the columns being drawn, as in Champion Overview.
  [NonSerialized] private readonly List<Color> tints = new List<Color>();

  [MenuItem("Tools/Dos Ref &d", false, 104)]
  private static void Open() => GetWindow<DosRefWindow>("Dos Ref").minSize = new Vector2(600f, 400f);

  private void OnEnable() => readTime = default(DateTime);

  // Also picks up a new DOS save and changes made in ViewEdit.
  private void OnInspectorUpdate() => Repaint();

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

    if (same == null)
    {
      // Black text: the column backgrounds are light, also in the dark editor theme.
      same = Coloured(new GUIStyle(EditorStyles.label), Color.black);
      bold = Coloured(new GUIStyle(EditorStyles.boldLabel), Color.black);
      different = Coloured(new GUIStyle(EditorStyles.boldLabel), new Color(0.8f, 0f, 0f));
      heading = new GUIStyle(bold) { alignment = TextAnchor.MiddleCenter };
    }

    GUILayout.Label(dos == null ? SavePath
        : SavePath + "   saved " + readTime.ToString("dd.MM.yyyy HH:mm:ss"));

    if (Event.current.type == EventType.Layout) ReadIfChanged(SavePath);
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
    if (source == null) EditorGUILayout.HelpBox("Open ViewEdit first (Alt+V).", MessageType.Info);
    if (dos == null || source == null) return;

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
    if (GUILayout.Button("Copy DOS to Unity", GUILayout.Width(160f)))
    {
      try
      {
        source.CopyDosRefToUnity(dos, SavePath);
      }
      catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
      {
        error = exception.Message;
      }
      GUIUtility.ExitGUI();
    }
    using (new EditorGUI.DisabledScope(!ViewportLayoutEditor.CanUndoDosRefCopy))
      if (GUILayout.Button("Undo copy", GUILayout.Width(100f)))
      {
        source.UndoDosRefCopy();
        GUIUtility.ExitGUI();
      }
    EditorGUILayout.EndHorizontal();

    tints.Clear();
    foreach (ViewportLayoutEditor.OverviewChampion champion in unity) tints.Add(champion.Color);

    scroll = EditorGUILayout.BeginScrollView(scroll);
    Header(count, i => unity[i].DisplayName);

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

    Title("Spell success chance");
    Cells(count, 0.18f,
        () => power = EditorGUILayout.Popup(power, Powers, GUILayout.Width(LabelWidth)), i => { });
    foreach (SpellRecipe recipe in SpellData.Recipes)
    {
      if (!ViewportLayoutEditor.TryGetDosRefSpell(recipe.EffectId, out int difficulty, out int skill))
        continue;
      int required = difficulty + power + 1;
      Row(recipe.Name + "  (" + string.Join(" ", recipe.Symbols) + ")", count,
          i => Chance(required - saved[i].Mastery(skill), saved[i].Current[3]),
          i => ViewportLayoutEditor.DosRefTestSpellOn ? "100%"
              : Chance(required - source.GetDosRefMastery(slots[i], skill), unity[i].Attribute[2]));
    }

    GUILayout.Space(8f);
    GUILayout.Label("Levels and chances leave out item bonuses. Experience is without DOS temporary "
        + "experience; DOS levels include it.", EditorStyles.wordWrappedMiniLabel);
    EditorGUILayout.EndScrollView();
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
      // Drawn before the text; 2 px more closes the gap between lines.
      if (Event.current.type == EventType.Repaint)
        EditorGUI.DrawRect(new Rect(column.x, column.y - 2f, column.width, column.height + 4f),
            Color.Lerp(Color.white, tints[i], strength));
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
    Cells(count, 0.65f, () => GUILayout.Label(" ", GUILayout.Width(LabelWidth)),
        i => GUILayout.Label(name(i), heading,
            GUILayout.Width(2f * CellWidth + heading.margin.right)));
    Cells(count, 0.18f, () => GUILayout.Label(" ", GUILayout.Width(LabelWidth)), i =>
    {
      GUILayout.Label("Dos", heading, GUILayout.Width(CellWidth));
      GUILayout.Label("Unity", heading, GUILayout.Width(CellWidth));
    });
  }

  private void Row(string label, int count, Func<int, string> dosValue, Func<int, string> unityValue)
  {
    Cells(count, 0.18f, () => GUILayout.Label(label, GUILayout.Width(LabelWidth)), i =>
    {
      string left = dosValue(i), right = unityValue(i);
      GUIStyle style = left == right ? same : different;
      GUILayout.Label(left, style, GUILayout.Width(CellWidth));
      GUILayout.Label(right, style, GUILayout.Width(CellWidth));
    });
  }
}
