using DM.Champions;
using UnityEditor;
using UnityEngine;

// Tools > Champion Overview: one column per party champion, party buttons below.
public sealed class ChampionOverviewWindow : EditorWindow
{
  private static readonly string[] AttributeNames =
      { "Strength", "Dexterity", "Wisdom", "Vitality", "Anti-Magic", "Anti-Fire" };
  private static readonly string[] ClassNames = { "Fighter", "Ninja", "Priest", "Wizard" };
  private const float NameWidth = 95f, ValueWidth = 90f;

  private Vector2 scroll;
  private GUIStyle text, bold, small;

  [MenuItem("Tools/Champion Overview &c")]
  private static void Open()
  {
    // A utility window has no tab line above its content.
    ChampionOverviewWindow window = GetWindow<ChampionOverviewWindow>(true, "Champion Overview");
    window.minSize = new Vector2(1180f, 620f);
  }

  // Keeps the values up to date while playing in ViewEdit.
  private void OnInspectorUpdate() => Repaint();

  private void MakeStyles()
  {
    if (text != null) return;
    text = Black(new GUIStyle(EditorStyles.label));
    bold = Black(new GUIStyle(EditorStyles.boldLabel));
    small = Black(new GUIStyle(EditorStyles.miniLabel));
  }

  // The column backgrounds are light, also in the dark editor theme.
  private static GUIStyle Black(GUIStyle style)
  {
    style.normal.textColor = style.hover.textColor = Color.black;
    return style;
  }

  private void OnGUI()
  {
    MakeStyles();
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();
    if (source == null)
    {
      EditorGUILayout.HelpBox("Open ViewEdit first (Alt+V).", MessageType.Info);
      return;
    }
    if (ViewportLayoutEditor.OverviewWizardLevel >= 0)
      EditorGUILayout.HelpBox("Tools > Wizard is ON: wizard rank is "
          + ViewportLayoutEditor.OverviewWizardLevel + ".", MessageType.Warning);

    scroll = EditorGUILayout.BeginScrollView(scroll);
    float width = Mathf.Max(285f, (position.width - 30f) / 4f);
    EditorGUILayout.BeginHorizontal();
    for (int slot = 0; slot < 4; slot++) DrawChampion(source, slot, width);
    EditorGUILayout.EndHorizontal();

    GUILayout.Space(16f);
    GUILayout.Label("Party", EditorStyles.boldLabel);
    EditorGUILayout.BeginHorizontal();
    if (GUILayout.Button(ViewportLayoutEditor.OverviewMaxSkillOn ? "Max Skill (ON)" : "Max Skill"))
      Run(source.ToggleOverviewMaxSkill);
    if (GUILayout.Button("Reincarnate")) Run(() => source.ResetOverviewChampions(-1, true));
    if (GUILayout.Button("Resurrect")) Run(() => source.ResetOverviewChampions(-1, false));
    using (new EditorGUI.DisabledScope(!ViewportLayoutEditor.CanRestoreOverview))
      if (GUILayout.Button("Restore Last")) Run(source.RestoreOverview);
    EditorGUILayout.EndHorizontal();
    EditorGUILayout.EndScrollView();
  }

  // An action changes what is drawn, so this GUI pass ends here.
  private void Run(System.Action action)
  {
    GUIUtility.keyboardControl = 0;
    action();
    Repaint();
    GUIUtility.ExitGUI();
  }

  private void DrawChampion(ViewportLayoutEditor source, int slot, float width)
  {
    ViewportLayoutEditor.OverviewChampion champion = source.GetOverviewChampion(slot);
    Rect column = EditorGUILayout.BeginVertical(GUILayout.Width(width));
    if (Event.current.type == EventType.Repaint)
    {
      Color tint = champion == null ? Color.gray : (Color)champion.Color;
      EditorGUI.DrawRect(column, Color.Lerp(Color.white, tint, 0.18f));
      EditorGUI.DrawRect(new Rect(column.x, column.y, column.width, 20f),
          Color.Lerp(Color.white, tint, 0.65f));
    }
    if (champion == null)
    {
      GUILayout.Label("Slot " + (slot + 1) + ": empty", bold);
      EditorGUILayout.EndVertical();
      return;
    }

    GUILayout.Label(champion.DisplayName
        + (champion.Reincarnated ? "  (reincarnated)" : "  (resurrected)"), bold);
    GUILayout.Space(4f);

    for (int i = 0; i < 4; i++)
    {
      EditorGUILayout.BeginHorizontal();
      int rank = champion.ClassRank[i];
      GUILayout.Label(new GUIContent(ClassNames[i], champion.ClassExperience[i] + " XP"),
          text, GUILayout.Width(NameWidth));
      GUILayout.Label(rank > 0 ? ChampionRules.RankName(rank) : "-", text, GUILayout.Width(ValueWidth));
      GUILayout.FlexibleSpace();
      // Takes the value on Enter or when the box loses focus.
      int typed = EditorGUILayout.DelayedIntField(rank, GUILayout.Width(50f));
      EditorGUILayout.EndHorizontal();
      if (Mathf.Clamp(typed, 0, 15) != rank)
      {
        int classIndex = i;
        Run(() => source.SetOverviewClassRank(slot, classIndex, typed));
      }
    }

    Line();
    for (int i = 0; i < AttributeNames.Length; i++)
      Row(AttributeNames[i], champion.Attribute[i] + "/" + champion.AttributeNormal[i]);

    // Hidden skill n: the n-th subskill of Fighter, Ninja, Priest and Wizard.
    for (int sub = 0; sub < 4; sub++)
    {
      EditorGUILayout.BeginHorizontal();
      GUILayout.Label("Hidden Skill " + (sub + 1), text, GUILayout.Width(NameWidth));
      for (int i = 0; i < 4; i++)
      {
        int index = i * 4 + sub;
        string name = ViewportLayoutEditor.OverviewSubskills[index];
        int rank = ViewportLayoutEditor.OverviewMaxSkillOn ? 15 : champion.SubRank[index];
        GUILayout.Label(new GUIContent(name + " " + rank,
            ClassNames[i] + ": " + name + ", " + champion.SubExperience[index] + " XP"),
            small, GUILayout.Width((width - NameWidth - 25f) / 4f));
      }
      EditorGUILayout.EndHorizontal();
    }

    Line();
    Row("Load", champion.LoadTenths / 10 + "." + champion.LoadTenths % 10 + "/"
        + champion.MaximumLoadTenths / 10 + " KG");
    Line();
    Row("Health", champion.Health + "/" + champion.MaximumHealth);
    Row("Stamina", champion.Stamina + "/" + champion.MaximumStamina);
    Row("Mana", champion.Mana + "/" + champion.MaximumMana);
    Line();

    EditorGUILayout.BeginHorizontal();
    if (GUILayout.Button("Reincarnate", GUILayout.Width(110f)))
      Run(() => source.ResetOverviewChampions(slot, true));
    GUILayout.FlexibleSpace();
    if (GUILayout.Button("Resurrect", GUILayout.Width(110f)))
      Run(() => source.ResetOverviewChampions(slot, false));
    EditorGUILayout.EndHorizontal();
    GUILayout.Space(4f);
    EditorGUILayout.EndVertical();
  }

  private void Row(string name, string value)
  {
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label(name, text, GUILayout.Width(NameWidth));
    GUILayout.Label(value, text, GUILayout.Width(ValueWidth));
    EditorGUILayout.EndHorizontal();
  }

  private static void Line()
  {
    GUILayout.Space(6f);
    EditorGUI.DrawRect(GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true)), Color.gray);
    GUILayout.Space(6f);
  }
}
