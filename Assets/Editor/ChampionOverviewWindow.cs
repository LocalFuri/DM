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
  // Rank input boxes are named "Rank <slot> <class>". The typed text is held
  // here until Enter, Tab, an arrow key or a click elsewhere applies it.
  private const string RankBox = "Rank ";
  [System.NonSerialized] private string refocus, editName, editText;
  // Not kept over a script reload, so MakeStyles builds all of them again.
  [System.NonSerialized] private GUIStyle text, bold, input, number;

  [MenuItem("Tools/Champion Overview", false, 103)]
  private static void Open()
  {
    // A utility window has no tab line above its content.
    ChampionOverviewWindow window = GetWindow<ChampionOverviewWindow>(true, "Champion Overview");
    window.minSize = new Vector2(1180f, 700f);
#if UNITY_EDITOR_WIN
    // Maximized by Windows itself, once the window exists.
    EditorApplication.delayCall += Maximize;
#endif
  }

#if UNITY_EDITOR_WIN
  [System.Runtime.InteropServices.DllImport("user32.dll",
      CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
  private static extern System.IntPtr FindWindow(string className, string windowName);

  [System.Runtime.InteropServices.DllImport("user32.dll")]
  private static extern bool ShowWindow(System.IntPtr handle, int command);

  private static void Maximize()
  {
    const int ShowMaximized = 3;
    System.IntPtr handle = FindWindow(null, "Champion Overview");
    if (handle == System.IntPtr.Zero) Debug.LogError("CHAMPION OVERVIEW: window not found, not maximized.");
    else ShowWindow(handle, ShowMaximized);
  }
#endif

  // Keeps the values up to date while playing in ViewEdit.
  private void OnInspectorUpdate() => Repaint();

  private void MakeStyles()
  {
    if (text != null) return;
    text = Black(new GUIStyle(EditorStyles.label));
    bold = Black(new GUIStyle(EditorStyles.boldLabel));
    number = new GUIStyle(text) { alignment = TextAnchor.MiddleRight };
    input = WhiteBox(new GUIStyle(EditorStyles.numberField));
  }

  // The column backgrounds are light, also in the dark editor theme.
  private static GUIStyle Black(GUIStyle style)
  {
    style.normal.textColor = style.hover.textColor = Color.black;
    return style;
  }

  // Rank input box: white with black digits, in every state.
  private static GUIStyle WhiteBox(GUIStyle style)
  {
    foreach (GUIStyleState state in new[] { style.normal, style.hover, style.active,
        style.focused, style.onNormal, style.onHover, style.onActive, style.onFocused })
    {
      state.background = Texture2D.whiteTexture;
      // The editor's own high-DPI pictures would otherwise still be drawn.
      state.scaledBackgrounds = new Texture2D[0];
      state.textColor = Color.black;
    }
    style.alignment = TextAnchor.MiddleCenter;
    return style;
  }

  private void OnGUI()
  {
    MakeStyles();
    ViewportLayoutEditor source = ViewportLayoutEditor.FindOverviewSource();

    // A right click closes the window; a rank still being typed is applied.
    Event click = Event.current;
    if ((click.type == EventType.MouseDown && click.button == 1) || click.type == EventType.ContextClick)
    {
      click.Use();
      if (source != null) Commit(source);
      ViewportLayoutEditor.PlayEditorPreviewClip(
          AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Pop04.wav"));
      Close();
      GUIUtility.ExitGUI();
    }

    if (source == null)
    {
      EditorGUILayout.HelpBox("Open ViewEdit first (Alt+V).", MessageType.Info);
      return;
    }
    HandleRankBoxes(source);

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

    // Focuses the box again and selects its number, ready for the next one.
    if (refocus != null && Event.current.type == EventType.Repaint)
    {
      Focus();
      EditorGUI.FocusTextInControl(refocus);
      refocus = null;
      Repaint();
    }
  }

  // Runs before the boxes are drawn, so it gets the keys first.
  private void HandleRankBoxes(ViewportLayoutEditor source)
  {
    Event input = Event.current;
    string focused = GUI.GetNameOfFocusedControl();
    bool inBox = focused.StartsWith(RankBox, System.StringComparison.Ordinal);

    // Clicked somewhere else: apply what was typed.
    if (input.type == EventType.Layout && editName != null && refocus == null && focused != editName)
      Commit(source);

    if (input.type != EventType.KeyDown) return;
    // Tab and Enter also arrive as characters; Unity must not act on those.
    if ((inBox || refocus != null) && (input.character == '\t' || input.character == '\n'))
    {
      input.Use();
      return;
    }
    if (!inBox) return;

    string[] part = focused.Substring(RankBox.Length).Split(' ');
    int slot = int.Parse(part[0]), classIndex = int.Parse(part[1]);
    switch (input.keyCode)
    {
      case KeyCode.Return:
      case KeyCode.KeypadEnter:
        break;
      case KeyCode.Tab: // next champion to the right, Shift+Tab to the left
        int step = input.shift ? 3 : 1;
        do slot = (slot + step) % 4;
        while (source.GetOverviewChampion(slot) == null);
        break;
      case KeyCode.UpArrow:
        classIndex = Mathf.Max(0, classIndex - 1);
        break;
      case KeyCode.DownArrow:
        classIndex = Mathf.Min(3, classIndex + 1);
        break;
      default:
        return;
    }
    input.Use();
    refocus = RankBox + slot + " " + classIndex;
    GUIUtility.keyboardControl = 0;
    EditorGUIUtility.editingTextField = false;
    Commit(source);
    Repaint();
    GUIUtility.ExitGUI();
  }

  // Applies the typed rank, if it is a number and differs from the shown one.
  private void Commit(ViewportLayoutEditor source)
  {
    if (editName == null) return;
    string[] part = editName.Substring(RankBox.Length).Split(' ');
    int slot = int.Parse(part[0]), classIndex = int.Parse(part[1]);
    editName = null;
    ViewportLayoutEditor.OverviewChampion champion = source.GetOverviewChampion(slot);
    if (champion != null && int.TryParse(editText, out int typed)
        && Mathf.Clamp(typed, 0, 15) != champion.ClassRank[classIndex])
      source.SetOverviewClassRank(slot, classIndex, typed);
  }

  // An action changes what is drawn, so this GUI pass ends here.
  private void Run(System.Action action)
  {
    GUIUtility.keyboardControl = 0;
    editName = null;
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
      // A black text cursor, so it shows on white.
      Color cursor = GUI.skin.settings.cursorColor;
      GUI.skin.settings.cursorColor = Color.black;
      string box = RankBox + slot + " " + i;
      GUI.SetNextControlName(box);
      string typed = EditorGUILayout.TextField(editName == box ? editText : rank.ToString(),
          input, GUILayout.Width(26f));
      GUI.skin.settings.cursorColor = cursor;
      if (GUI.GetNameOfFocusedControl() == box)
      {
        editName = box;
        editText = typed.Length > 2 ? typed.Substring(0, 2) : typed;
      }
      EditorGUILayout.EndHorizontal();
    }

    Line();
    for (int i = 0; i < AttributeNames.Length; i++)
      Row(AttributeNames[i], champion.Attribute[i] + "/" + champion.AttributeNormal[i]);

    // The hidden skills, four under each class.
    for (int i = 0; i < 4; i++)
    {
      GUILayout.Space(4f);
      GUILayout.Label(ClassNames[i] + " hidden skills", bold);
      for (int sub = 0; sub < 4; sub++)
      {
        int index = i * 4 + sub;
        int rank = ViewportLayoutEditor.OverviewMaxSkillOn ? 15 : champion.SubRank[index];
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(ViewportLayoutEditor.OverviewSubskills[index], text,
            GUILayout.Width(NameWidth));
        GUILayout.Label(rank > 0 ? rank + "  " + ChampionRules.RankName(rank) : "0  -", text,
            GUILayout.Width(ValueWidth + 20f));
        GUILayout.Label(champion.SubExperience[index] + " XP", number, GUILayout.Width(ValueWidth));
        EditorGUILayout.EndHorizontal();
      }
    }

    Line();
    Row("Load", champion.LoadTenths / 10 + "." + champion.LoadTenths % 10 + "/"
        + champion.MaximumLoadTenths / 10 + " KG");
    Line();
    Row("Health", champion.Health + "/" + champion.MaximumHealth);
    Row("Stamina", champion.Stamina + "/" + champion.MaximumStamina);
    Row("Mana", champion.Mana + "/" + champion.MaximumMana);
    Row("Food", champion.Food.ToString());
    Row("Water", champion.Water.ToString());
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
    GUILayout.Label(value, number, GUILayout.Width(ValueWidth));
    EditorGUILayout.EndHorizontal();
  }

  private static void Line()
  {
    GUILayout.Space(6f);
    EditorGUI.DrawRect(GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true)), Color.gray);
    GUILayout.Space(6f);
  }
}
