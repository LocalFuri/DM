using System.Collections.Generic;
using DM.Champions;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). The ViewEdit item picker:
// a green button that opens a search box with a scrolling item list.
// Picking an item drops a new copy on the floor in front of the party. Picking
// a monster puts one on the tile straight ahead (testing damage).
public partial class ViewportLayoutEditor
{
  private const string ItemTablePath = "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json";
  private const int ItemPickerButtonChars = 10;

  // Last pick of the list, kept over recompiles (owner 2026-12-30).
  private const string LastDroppedItemKey = "ViewportLayoutEditor.LastPickedItem";
  private string lastDroppedItemName
  {
    get => EditorPrefs.GetString(LastDroppedItemKey, string.Empty);
    set => EditorPrefs.SetString(LastDroppedItemKey, value);
  }
  private List<KeyValuePair<string, string>> itemPickerEntries; // category, name
  private static Texture2D itemPickerGreen;
  private static Texture2D itemPickerGreenHover;
  private static GUIStyle itemPickerButtonStyle;

  private static Texture2D MakeItemPickerTexture(Color color)
  {
    var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) {
      hideFlags = HideFlags.HideAndDontSave
    };
    texture.SetPixel(0, 0, color);
    texture.Apply();
    return texture;
  }

  private static GUIStyle GetItemPickerButtonStyle()
  {
    if (itemPickerGreen == null)
      itemPickerGreen = MakeItemPickerTexture(new Color(0f, 0.55f, 0f));
    if (itemPickerGreenHover == null)
      itemPickerGreenHover = MakeItemPickerTexture(new Color(0.1f, 0.7f, 0.1f));
    if (itemPickerButtonStyle == null)
    {
      itemPickerButtonStyle = new GUIStyle(EditorStyles.popup) {
        clipping = TextClipping.Clip, fontStyle = FontStyle.Bold
      };
      foreach (GUIStyleState state in new[] {
          itemPickerButtonStyle.normal, itemPickerButtonStyle.hover,
          itemPickerButtonStyle.active, itemPickerButtonStyle.focused })
        state.textColor = Color.white;
    }
    // Textures are rebuilt after a domain reload, so set them on every call.
    SetItemPickerBackground(itemPickerButtonStyle.normal, itemPickerGreen);
    SetItemPickerBackground(itemPickerButtonStyle.focused, itemPickerGreen);
    SetItemPickerBackground(itemPickerButtonStyle.hover, itemPickerGreenHover);
    SetItemPickerBackground(itemPickerButtonStyle.active, itemPickerGreenHover);
    return itemPickerButtonStyle;
  }

  // The built-in editor styles also carry high-DPI backgrounds that win over
  // "background", which left the resting button grey. Clear them.
  private static void SetItemPickerBackground(GUIStyleState state, Texture2D texture)
  {
    state.background = texture;
    state.scaledBackgrounds = new Texture2D[0];
  }

  private void DrawItemPicker()
  {
    using (new EditorGUI.DisabledScope(Application.isPlaying))
    {
      GUIStyle style = GetItemPickerButtonStyle();
      string label = string.IsNullOrEmpty(lastDroppedItemName)
          ? "Item..." : lastDroppedItemName;
      // Wide enough for ItemPickerButtonChars characters plus the arrow.
      float width = style.CalcSize(new GUIContent(
          new string('0', ItemPickerButtonChars))).x + 4f;
      var content = new GUIContent(label,
          string.IsNullOrEmpty(lastDroppedItemName)
              ? "Search or scroll for an item or monster and put it in front of the party."
              : lastDroppedItemName + " (double click: again)");
      Rect rect = GUILayoutUtility.GetRect(content, style, GUILayout.Width(width));
      // Owner 2026-12-29: a single click opens the list, a double click puts the
      // shown item or monster down at once. The popup would swallow a second
      // click, so the list opens only when the double click time has passed.
      Event e = Event.current;
      bool open = false;
      if (GUI.enabled && e.type == EventType.MouseDown && e.button == 0
          && rect.Contains(e.mousePosition))
      {
        e.Use();
        if (string.IsNullOrEmpty(lastDroppedItemName)) open = true;
        else if (itemPickerOpenAt > 0)
        {
          itemPickerOpenAt = 0;
          DropTestItem(lastDroppedItemName);
        }
        else
        {
          itemPickerOpenAt = EditorApplication.timeSinceStartup + ItemPickerDoubleClickSeconds;
          EditorApplication.update += WaitForItemPickerDoubleClick;
        }
      }
      EditorGUI.DropdownButton(rect, content, FocusType.Passive, style);
      if (e.type == EventType.Repaint && itemPickerOpenAt > 0
          && EditorApplication.timeSinceStartup >= itemPickerOpenAt)
      {
        itemPickerOpenAt = 0;
        open = true;
      }
      if (open)
        PopupWindow.Show(rect, new ItemPickerPopup(
            GetItemPickerEntries(), lastDroppedItemName, DropTestItem));
    }
  }

  private const double ItemPickerDoubleClickSeconds = 0.3;
  [System.NonSerialized] private double itemPickerOpenAt; // 0 = no single click waiting

  // Keeps the window drawing until the waiting single click has opened the list.
  private void WaitForItemPickerDoubleClick()
  {
    if (itemPickerOpenAt > 0) Repaint();
    else EditorApplication.update -= WaitForItemPickerDoubleClick;
  }

  private List<KeyValuePair<string, string>> GetItemPickerEntries()
  {
    if (itemPickerEntries != null) return itemPickerEntries;
    itemPickerEntries = new List<KeyValuePair<string, string>>();
    TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(ItemTablePath);
    var rows = asset != null ? JsonUtility.FromJson<PreviewItemWeightTable>(asset.text)?.items : null;
    if (rows == null)
    {
      Debug.LogError("DROP ITEM: could not read " + ItemTablePath);
      return itemPickerEntries;
    }
    foreach (var row in rows)
      if (!string.IsNullOrEmpty(row.name))
        itemPickerEntries.Add(new KeyValuePair<string, string>(
            string.IsNullOrEmpty(row.category) ? "Other" : row.category, row.name));
    for (int type = 0; type < MeleeDamageRules.MonsterTypeCount; type++)
      itemPickerEntries.Add(new KeyValuePair<string, string>(
          "Monster", DungeonFeatureEditor.GetMonsterMapName(type)));
    itemPickerEntries.Sort((a, b) =>
        string.Compare(a.Value, b.Value, System.StringComparison.OrdinalIgnoreCase));
    return itemPickerEntries;
  }

  // Drops a new item on the floor at the lower left of the view, as an
  // ordinary floor item.
  private void DropTestItem(string itemName)
  {
    if (string.IsNullOrEmpty(itemName)) return;
    lastDroppedItemName = itemName;
    for (int monsterType = 0; monsterType < MeleeDamageRules.MonsterTypeCount; monsterType++)
      if (DungeonFeatureEditor.GetMonsterMapName(monsterType) == itemName)
      {
        SpawnTestMonster(monsterType);
        return;
      }
    // Lower left of the view (drop slot 0, the near left corner of the party's
    // own tile). The forward-left corner is only a fallback.
    if (!TryResolveManualF1Drop(68f, 158f, out int x, out int y, out string corner)
        && !TryResolveManualF1Drop(76f, 135f, out x, out y, out corner))
    {
      Debug.LogWarning("DROP ITEM: close the inventory and stand on a loaded map.");
      return;
    }
    // The item table lists a torch by state; on the floor it is just "Torch".
    bool torch = NormalizeChampionAssetKey(itemName).StartsWith("TORCH");
    string type = torch ? "Torch" : itemName;
    string id = "test-item:" + (++previewItemInstanceSerial);
    ItemInstance instance = EnsureWorldItemInstance(id, type, "Floor",
        previewDungeonLevel, x, y, corner);
    if (instance == null) return;
    if (torch)
    {
      instance.HasTorchState = true;
      instance.RemainingFuel = 15;
    }
    // Owner 2026-12-22: a dropped test potion is made at power level 1.
    if (IsDosSpellPotionName(itemName) || IsStaminaPotionName(itemName))
    {
      previewPotionPower ??= new Dictionary<string, int>();
      previewPotionPower[id] = PotionRules.NewPotionPower(1, Random.Range(0, 16));
    }
    previewMovedFloorItems.Add(id, new FloorItemPlacement {
      level = previewDungeonLevel, type = type, x = x, y = y,
      cell = corner, instanceId = id
    });
    previewMovedFloorItemOrder.Add(id);
    RefreshEditModePreview();
    Repaint();
  }

  // Monsters made with the picker, so a new pick can replace one.
  [System.NonSerialized] private HashSet<DosMonsterPlacementRow> previewSpawnedMonsters;

  // One monster, centred on the tile straight ahead, facing the party. Kept in
  // memory only: a script recompile removes it. Health as a DOS monster
  // generator makes it; level 0 has multiplier 0, so 1 is used there.
  private void SpawnTestMonster(int type)
  {
    int facing = (int)previewFacing;
    int x = previewX + (facing == 1 ? 1 : facing == 3 ? -1 : 0);
    int y = previewY + (facing == 2 ? 1 : facing == 0 ? -1 : 0);
    previewSpawnedMonsters ??= new HashSet<DosMonsterPlacementRow>();
    // Owner 2026-12-25: a spawned monster ahead is replaced by the new pick.
    // Dungeon monsters are never replaced. It leaves nothing behind.
    DosMonsterPlacementRow old = FindPreviewMonsterAt(x, y);
    if (old != null && previewSpawnedMonsters.Contains(old)) DefeatPreviewMonster(old);
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)
        || previewMiniMap == null || !CanPreviewMonsterEnter(x, y))
    {
      Debug.LogWarning("SPAWN MONSTER: the tile ahead (" + x + "," + y + ") is not free.");
      ShowInfo("SPAWN: NO FREE TILE AHEAD");
      return;
    }
    int health = MeleeDamageRules.NewMonsterHealth(type,
        Mathf.Max(1, MeleeDamageRules.LevelDifficulty(previewDungeonLevel)),
        count => Random.Range(0, count));
    var monsters = new List<DosMonsterPlacementRow>(
        data.dungeonPlacements ?? new DosMonsterPlacementRow[0]);
    var spawned = new DosMonsterPlacementRow
    {
      name = DungeonFeatureEditor.GetMonsterMapName(type),
      level = previewDungeonLevel,
      x = x,
      y = y,
      type = type,
      facing = ((DM.Dungeon.DungeonFacing)((facing + 2) & 3)).ToString(),
      count = 1,
      cells = 255,
      health = new[] { health },
      originalLevel = previewDungeonLevel,
      originalPosition = new Vector2Int(x, y)
    };
    monsters.Add(spawned);
    previewSpawnedMonsters.Add(spawned);
    data.dungeonPlacements = monsters.ToArray();
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
    Repaint();
  }

  // Search box with the last item pre-filled and selected, so typing replaces
  // it. Enter drops the highlighted item; Up/Down move; Esc closes.
  private sealed class ItemPickerPopup : PopupWindowContent
  {
    private const string SearchControl = "ItemPickerSearch";
    private readonly List<KeyValuePair<string, string>> entries;
    private readonly string lastName;
    private readonly System.Action<string> onPick;
    private string query;
    private int highlight;
    private int focusFrames = 3; // focus, then select all, once the field exists
    private bool scrollToHighlight = true;
    private Vector2 scroll;

    public ItemPickerPopup(List<KeyValuePair<string, string>> entries,
        string lastName, System.Action<string> onPick)
    {
      this.entries = entries;
      this.lastName = lastName ?? string.Empty;
      this.onPick = onPick;
      query = this.lastName;
      highlight = Mathf.Max(0, IndexOf(this.lastName));
    }

    public override Vector2 GetWindowSize() => new Vector2(260f, 360f);

    private int IndexOf(string name)
    {
      for (int i = 0; i < entries.Count; i++)
        if (entries[i].Value == name) return i;
      return -1;
    }

    // While the pre-filled last item is untouched, show the whole list.
    private List<int> Filtered()
    {
      var result = new List<int>();
      bool all = string.IsNullOrWhiteSpace(query) || query == lastName;
      for (int i = 0; i < entries.Count; i++)
        if (all
            || entries[i].Value.IndexOf(query, System.StringComparison.OrdinalIgnoreCase) >= 0
            || entries[i].Key.IndexOf(query, System.StringComparison.OrdinalIgnoreCase) >= 0)
          result.Add(i);
      return result;
    }

    private void Pick(string name)
    {
      onPick?.Invoke(name);
      editorWindow.Close();
    }

    public override void OnGUI(Rect rect)
    {
      Event e = Event.current;
      List<int> shown = Filtered();
      int highlightPos = shown.IndexOf(highlight);
      if (highlightPos < 0) { highlightPos = 0; highlight = shown.Count > 0 ? shown[0] : -1; }

      if (e.type == EventType.KeyDown)
      {
        if (e.keyCode == KeyCode.Escape) { editorWindow.Close(); e.Use(); return; }
        if ((e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            && highlight >= 0)
        { Pick(entries[highlight].Value); e.Use(); return; }
        if (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow)
        {
          int next = Mathf.Clamp(highlightPos + (e.keyCode == KeyCode.DownArrow ? 1 : -1),
              0, Mathf.Max(0, shown.Count - 1));
          if (shown.Count > 0) highlight = shown[next];
          scrollToHighlight = true;
          e.Use();
        }
      }

      GUI.SetNextControlName(SearchControl);
      string before = query;
      query = EditorGUILayout.TextField(query);
      if (query != before) { highlight = -1; scroll = Vector2.zero; }

      if (focusFrames > 0)
      {
        EditorGUI.FocusTextInControl(SearchControl);
        if (e.type == EventType.Repaint)
        {
          focusFrames--;
          var editor = (TextEditor)GUIUtility.GetStateObject(
              typeof(TextEditor), GUIUtility.keyboardControl);
          if (editor != null && focusFrames == 0) editor.SelectAll();
          editorWindow.Repaint();
        }
      }

      scroll = EditorGUILayout.BeginScrollView(scroll);
      for (int n = 0; n < shown.Count; n++)
      {
        int index = shown[n];
        Rect row = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
        if (index == highlight)
        {
          EditorGUI.DrawRect(row, new Color(0.15f, 0.5f, 0.15f, 0.9f));
          if (scrollToHighlight && e.type == EventType.Repaint)
          {
            GUI.ScrollTo(row);
            scrollToHighlight = false;
          }
        }
        else if (row.Contains(e.mousePosition))
          EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.12f));
        GUI.Label(row, entries[index].Value + "  (" + entries[index].Key + ")");
        if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition))
        {
          Pick(entries[index].Value);
          e.Use();
        }
      }
      EditorGUILayout.EndScrollView();
      if (e.type == EventType.MouseMove) editorWindow.Repaint();
    }
  }
}
