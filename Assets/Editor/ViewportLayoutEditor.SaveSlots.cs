using System;
using System.Collections.Generic;
using System.IO;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Writing and reading the save
// slots (owner 2026-12-27). A slot is slotNN.json plus slotNN.png. Saved: party,
// champion values and experience, items, party position, and per level the doors,
// pits, used locks and wall switches, and all monsters. Running spells are not.
public partial class ViewportLayoutEditor
{
  [Serializable] private sealed class SavedPref
  {
    public string key, text;
    public int type, number; // type: 0 yes/no, 1 number, 2 text
    public bool exists;
  }

  [Serializable] private sealed class SavedGame
  {
    public long savedAt; // local time, DateTime ticks
    public int level, x, y, facing, leader, lightStage;
    public bool portcullisPassed;
    public string spellcaster, items;
    public List<string> party = new List<string>();
    public List<string> resurrected = new List<string>();
    public int[] formation;
    public ChampionLiveState.Snapshot champions;
    public List<ChampionLiveState.Value> luck = new List<ChampionLiveState.Value>();
    // Maximums and attributes copied from DOS (Tools > Dos Ref).
    public List<DosRefEntry> dosValues = new List<DosRefEntry>();
    public List<SavedPref> prefs = new List<SavedPref>();
    public List<LevelState> levels = new List<LevelState>();
    public List<SavedMonster> monsters = new List<SavedMonster>();
  }

  public static string SaveSlotFolder =>
      Path.Combine(Application.persistentDataPath, "SaveSlots");

  public static string SaveSlotPath(int slot, string extension) =>
      Path.Combine(SaveSlotFolder, "slot" + (slot + 1).ToString("00") + extension);

  // When the slot was saved, or null for an empty slot.
  public static DateTime? SaveSlotTime(int slot)
  {
    string path = SaveSlotPath(slot, ".json");
    if (!File.Exists(path)) return null;
    SavedGame saved = JsonUtility.FromJson<SavedGame>(File.ReadAllText(path));
    return saved == null ? (DateTime?)null : new DateTime(saved.savedAt);
  }

  // Where the party stood in a used slot, as the game view words it.
  public static string SaveSlotPlace(int slot)
  {
    SavedGame saved = JsonUtility.FromJson<SavedGame>(File.ReadAllText(SaveSlotPath(slot, ".json")));
    return saved == null ? null : "LEVEL " + saved.level + " - " + saved.x + "," + saved.y
        + " - " + (DungeonFacing)saved.facing;
  }

  // Every stored setting that belongs to the saved champions.
  private IEnumerable<(string key, int type)> SaveGamePrefKeys(IEnumerable<string> heroes)
  {
    foreach (string name in heroes)
    {
      string champion = NormalizeChampionAssetKey(name);
      yield return (PrefsReincarnatedFlagPrefix + champion, 0);
      yield return (PrefsReincarnatedNamePrefix + champion, 2);
      yield return (PrefsReincarnatedTitlePrefix + champion, 2);
      foreach (string className in OverviewClasses)
        yield return (ChampionClassExperienceKey(name, className), 1);
      for (int skill = 4; skill < 20; skill++)
        yield return (ChampionSkillExperienceKey(name, skill), 1);
      foreach (string key in LevelGainKeys(name))
        yield return (key, 1);
    }
    yield return (PrefsLearnedSpellRecipesKey, 2);
  }

  public void WriteSaveSlot(int slot, Color32[] picture, Color32[][] inventories,
      Color32[][] eyes)
  {
    SaveItemSession();
    var saved = new SavedGame
    {
      savedAt = DateTime.Now.Ticks,
      level = previewDungeonLevel, x = previewX, y = previewY, facing = (int)previewFacing,
      leader = partyLeaderIndex, spellcaster = previewSpellcasterName,
      lightStage = EditorPrefs.GetInt(PrefsLightStageKey, 1),
      portcullisPassed = HallPortcullisPassed,
      items = EditorPrefs.GetString(PrefsItemStateKey, string.Empty),
      formation = (int[])partyFormationPositions.Clone(),
      champions = championState.Capture(previewGameTick),
      dosValues = ToDosRefList(dosRefValues)
    };
    if (recruitedChampionNames != null) saved.party.AddRange(recruitedChampionNames);
    saved.resurrected.AddRange(resurrectedChampionNames);
    if (previewChampionLuck != null)
      foreach (var pair in previewChampionLuck)
        saved.luck.Add(new ChampionLiveState.Value { name = pair.Key, value = pair.Value });
    foreach (var (key, type) in SaveGamePrefKeys(saved.party))
    {
      var pref = new SavedPref { key = key, type = type, exists = EditorPrefs.HasKey(key) };
      if (pref.exists && type == 0) pref.number = EditorPrefs.GetBool(key) ? 1 : 0;
      if (pref.exists && type == 1) pref.number = EditorPrefs.GetInt(key);
      if (pref.exists && type == 2) pref.text = EditorPrefs.GetString(key);
      saved.prefs.Add(pref);
    }

    saved.levels = CaptureAllLevels();
    saved.monsters = CaptureMonsters();

    Directory.CreateDirectory(SaveSlotFolder);
    WriteSlotPicture(SaveSlotPath(slot, ".png"), picture);
    for (int column = 0; column < inventories.Length; column++)
    {
      WriteSlotPicture(InventoryPicturePath(slot, column), inventories[column]);
      WriteSlotPicture(EyePicturePath(slot, column), eyes[column]);
    }
    File.WriteAllText(SaveSlotPath(slot, ".json"), JsonUtility.ToJson(saved, true));
    ShowInfo("GAME SAVED");
  }

  // The save slot screen froze the game while it was open.
  public void ResumeAfterSaveSlots()
  {
    if (!IsGamePaused) return;
    PausableClock.Toggle(EditorApplication.timeSinceStartup);
    PresentEditModePreviewToGameView();
    Repaint();
  }

  public static string InventoryPicturePath(int slot, int column) =>
      SaveSlotPath(slot, "_hero" + (column + 1) + ".png");

  public static string EyePicturePath(int slot, int column) =>
      SaveSlotPath(slot, "_eye" + (column + 1) + ".png");

  // Without a picture, a file left by the save this one replaces is removed.
  private static void WriteSlotPicture(string path, Color32[] picture)
  {
    if (picture == null)
    {
      File.Delete(path);
      return;
    }
    var texture = new Texture2D(PreviewWidth, PreviewHeight, TextureFormat.RGBA32, false);
    texture.SetPixels32(picture);
    texture.Apply(false);
    File.WriteAllBytes(path, texture.EncodeToPNG());
    DestroyImmediate(texture);
  }

  // False when nothing was loaded.
  public bool ReadSaveSlot(int slot)
  {
    string path = SaveSlotPath(slot, ".json");
    // A dead party cannot put an item down, and loading replaces all items.
    if (File.Exists(path) && IsWholePartyDead()) ClearPointerItem();
    if (!File.Exists(path) || HasAnyItemOnCursor()) return false;
    SavedGame saved = JsonUtility.FromJson<SavedGame>(File.ReadAllText(path));
    if (saved == null || saved.champions == null || string.IsNullOrEmpty(saved.items))
    {
      Debug.LogError("SAVE SLOT: cannot read " + path);
      return false;
    }

    // The map first: if it cannot be loaded, nothing else changes. The
    // portcullis flag must be set before, because loading the map uses it.
    bool passedBefore = HallPortcullisPassed;
    EditorPrefs.SetBool(HallPortcullisKey, saved.portcullisPassed);
    // What this session remembers about other levels must not leak into the load.
    var rememberedBefore = new Dictionary<int, LevelState>(rememberedLevels);
    rememberedLevels.Clear();
    if (!TryLoadPreviewLevel(saved.level))
    {
      rememberedLevels.Clear();
      foreach (var pair in rememberedBefore) rememberedLevels[pair.Key] = pair.Value;
      EditorPrefs.SetBool(HallPortcullisKey, passedBefore);
      Debug.LogError("SAVE SLOT: level " + saved.level + " could not be loaded.");
      return false;
    }

    // Saves from before the dungeon was stored have no levels and no monsters.
    rememberedLevels.Clear();
    foreach (LevelState state in saved.levels) rememberedLevels[state.level] = state;
    ReturnToLevel(saved.level);
    if (saved.monsters.Count > 0) RestoreMonsters(saved.monsters);

    // An older slot has no level gains, so none of the current ones may stay.
    foreach (string name in saved.party) DeleteLevelGains(name);
    foreach (SavedPref pref in saved.prefs)
      if (!pref.exists) EditorPrefs.DeleteKey(pref.key);
      else if (pref.type == 0) EditorPrefs.SetBool(pref.key, pref.number != 0);
      else if (pref.type == 1) EditorPrefs.SetInt(pref.key, pref.number);
      else EditorPrefs.SetString(pref.key, pref.text);

    ResetAllItems();
    EditorPrefs.SetString(PrefsItemStateKey, saved.items);
    RestoreItemSession();

    championSheetVisible = false;
    championSheetName = null;
    if (recruitedChampionNames == null) recruitedChampionNames = new List<string>(4);
    recruitedChampionNames.Clear();
    recruitedChampionNames.AddRange(saved.party);
    resurrectedChampionNames.Clear();
    foreach (string name in saved.resurrected) resurrectedChampionNames.Add(name);
    partyLeaderIndex = saved.leader;
    previewSpellcasterName = saved.spellcaster;
    previewSpellDrafts.Clear();
    for (int i = 0; i < partyFormationPositions.Length && i < saved.formation.Length; i++)
      partyFormationPositions[i] = saved.formation[i];
    championState.Restore(saved.champions, previewGameTick);
    lastMonsterAttackTick = ExperienceRules.NoRecentAttack;
    // An older slot has none: the champions then have their own values. Undo
    // Copy would no longer fit the loaded game.
    dosRefValues.Clear();
    foreach (DosRefEntry entry in saved.dosValues) dosRefValues[entry.name] = entry.values;
    dosRefBackup = null;
    dosRefSwitchLevels = null; // the slot's switches stay
    previewChampionLuck = new Dictionary<string, int>();
    foreach (ChampionLiveState.Value luck in saved.luck) previewChampionLuck[luck.name] = luck.value;

    // Testing switches and running spell effects do not belong to a saved game.
    previewRaisedSkills = false;
    previewRaisedValues = false;
    previewWizardLevel = -1;
    previewRaisedHealth.Clear();
    previewSpellTimers?.Clear();
    spellMissiles?.Clear();
    previewPartyShield = previewFireShield = previewSpellShield = 0;
    previewFreezeLifeTicks = previewSeeThruWalls = previewInvisible = previewMagicFootprints = 0;
    EditorPrefs.SetInt(PrefsLightStageKey, saved.lightStage);
    RestoreStoredLightLevel();

    previewX = saved.x;
    previewY = saved.y;
    previewFacing = (DungeonFacing)saved.facing;
    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);
    previewLevelJumpText = previewDungeonLevel.ToString();
    SaveSessionPrefs();
    ApplyCurrentPoseVisibilityToLayout();
    ResetEditModeViewportLogCache();
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    ShowInfo("GAME LOADED");
    return true;
  }
}
