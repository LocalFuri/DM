using System;
using System.Collections.Generic;
using DM.Champions;
using DM.Dos;
using DM.Heroes;
using DM.Magic;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Unity values for Tools > Dos
// Ref, and copying the DOS values into Unity (owner request 2026-12-28).
public partial class ViewportLayoutEditor
{
  // Maximums and attributes copied from DOS, in place of the champion's own.
  // Kept over a script reload, not over a Unity restart (owner 2026-12-28).
  [Serializable]
  private sealed class DosRefValues
  {
    public int Health, StaminaTenths, Mana, AntiMagic, AntiFire;
    public int[] Attribute = new int[4];
  }

  private static readonly Dictionary<string, DosRefValues> dosRefValues =
      new Dictionary<string, DosRefValues>(StringComparer.OrdinalIgnoreCase);

  private static int DosRefMaximumHealth(HeroDefinition hero) =>
      (dosRefValues.TryGetValue(hero.Name, out DosRefValues v) ? v.Health : hero.Resources.Health)
      + LevelGain(hero.Name, LevelGainHealth);
  private static int DosRefMaximumStaminaTenths(HeroDefinition hero) =>
      (dosRefValues.TryGetValue(hero.Name, out DosRefValues v) ? v.StaminaTenths : hero.Resources.Stamina)
      + LevelGain(hero.Name, LevelGainStamina);
  private static int DosRefBaseMana(HeroDefinition hero) =>
      (dosRefValues.TryGetValue(hero.Name, out DosRefValues v) ? v.Mana : hero.Resources.Mana)
      + LevelGain(hero.Name, LevelGainMana);
  private static int DosRefAntiMagic(HeroDefinition hero) =>
      (dosRefValues.TryGetValue(hero.Name, out DosRefValues v) ? v.AntiMagic : hero.Attributes.AntiMagic)
      + LevelGain(hero.Name, LevelGainAntiMagic);
  private static int DosRefAntiFire(HeroDefinition hero) =>
      (dosRefValues.TryGetValue(hero.Name, out DosRefValues v) ? v.AntiFire : hero.Attributes.AntiFire)
      + LevelGain(hero.Name, LevelGainAntiFire);

  private static void ClearDosRefValues(string name)
  {
    if (name != null) dosRefValues.Remove(name);
  }

  private const string DosRefSessionKey = "DM.DosRef.Copied";

  [Serializable]
  private sealed class DosRefEntry
  {
    public string name;
    public DosRefValues values;
  }

  [Serializable]
  private sealed class DosRefSession
  {
    public ChampionLiveState.Snapshot live, undoLive;
    public List<DosRefEntry> values, undoValues;
    public bool canUndo;
    public string undoExperience, undoItems, undoFloor;
    public int[] formation, undoFormation;
    public bool hasLight;
    public int light, undoLight;
  }

  private static List<DosRefEntry> ToDosRefList(Dictionary<string, DosRefValues> from)
  {
    var list = new List<DosRefEntry>();
    foreach (var pair in from) list.Add(new DosRefEntry { name = pair.Key, values = pair.Value });
    return list;
  }

  // Called when the window closes, also before a script reload. Without a
  // copy nothing is kept, so champion values behave as before.
  private void SaveDosRefSession()
  {
    if (dosRefBackup == null && dosRefValues.Count == 0)
    {
      SessionState.EraseString(DosRefSessionKey);
      return;
    }
    var session = new DosRefSession
    {
      live = championState.Capture(previewGameTick),
      values = ToDosRefList(dosRefValues),
      formation = (int[])partyFormationPositions.Clone(),
      hasLight = dosCopiedLight != int.MinValue,
      light = dosCopiedLight,
      canUndo = dosRefBackup != null
    };
    if (dosRefBackup != null)
    {
      session.undoExperience = dosRefBackup.Experience;
      session.undoLive = dosRefBackup.Live;
      session.undoValues = ToDosRefList(dosRefBackup.Values);
      session.undoItems = dosRefBackup.Items;
      session.undoFloor = dosRefBackup.Floor;
      session.undoFormation = dosRefBackup.Formation;
      session.undoLight = dosRefBackup.Light;
    }
    SessionState.SetString(DosRefSessionKey, JsonUtility.ToJson(session));
  }

  private void RestoreDosRefSession()
  {
    string json = SessionState.GetString(DosRefSessionKey, string.Empty);
    if (json.Length == 0) return;
    DosRefSession session = JsonUtility.FromJson<DosRefSession>(json);
    championState.Restore(session.live, previewGameTick);
    dosRefValues.Clear();
    foreach (DosRefEntry entry in session.values) dosRefValues[entry.name] = entry.values;
    dosRefBackup = null;
    SetFormation(session.formation);
    // After RestoreSessionPrefs, which puts back the light of a D1-D6 click.
    if (session.hasLight) SetDosLight(session.light);
    if (!session.canUndo) return;
    var before = new Dictionary<string, DosRefValues>(StringComparer.OrdinalIgnoreCase);
    foreach (DosRefEntry entry in session.undoValues) before[entry.name] = entry.values;
    dosRefBackup = new DosRefBackup
    {
      Experience = session.undoExperience,
      Live = session.undoLive,
      Values = before,
      Items = session.undoItems,
      Floor = session.undoFloor,
      Formation = session.undoFormation,
      Light = session.undoLight
    };
  }

  // What Undo Copy puts back.
  private sealed class DosRefBackup
  {
    public string Experience; // Champion Overview restore point
    public ChampionLiveState.Snapshot Live;
    public Dictionary<string, DosRefValues> Values;
    public string Items; // what the champions carried
    public string Floor; // what lay in the dungeon
    public List<SavedMonster> Monsters; // lost on a script reload, as the copy is
    public int[] Formation;
    public int Light;
    public List<PreviewSpellTimer> LightTimers; // lost on a script reload
  }

  // The spell light of the last copy, kept over a script reload.
  [System.NonSerialized] private int dosCopiedLight = int.MinValue;

  private void SetDosLight(int light)
  {
    dosCopiedLight = light;
    previewMagicBrightness = light;
    int palette = ComputeDosLightPalette();
    if (palette >= 0) previewDungeonLightStage = palette + 1;
  }

  private static DosRefBackup dosRefBackup;
  public static bool CanUndoDosRefCopy => dosRefBackup != null;

  // Experience, health, stamina, mana, attributes, food, water, carried items
  // the places in the party and the light from spells.
  public void CopyDosRefToUnity(DosChampion[] champions, string path)
  {
    ChampionLiveState.Snapshot live = championState.Capture(previewGameTick);
    var values = new Dictionary<string, DosRefValues>(dosRefValues, StringComparer.OrdinalIgnoreCase);
    string carried = CaptureDosCarried();
    string floor = CaptureDosFloor();
    List<SavedMonster> monsters = CaptureMonsters();
    int[] formation = (int[])partyFormationPositions.Clone();
    int light = previewMagicBrightness;
    List<PreviewSpellTimer> lightTimers = previewSpellTimers?.FindAll(
        timer => timer.kind == PreviewSpellTimerKind.Light);
    // Experience; it also makes the restore point.
    ImportDosSaveExperience(path);
    dosRefBackup = new DosRefBackup
    {
      Experience = SessionState.GetString(OverviewRestoreKey, string.Empty),
      Live = live,
      Values = values,
      Items = carried,
      Floor = floor,
      Monsters = monsters,
      Formation = formation,
      Light = light,
      LightTimers = lightTimers
    };
    previewRaisedValues = false;

    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      DosChampion dos = Array.Find(champions,
          c => string.Equals(c.Name, hero.Name, StringComparison.OrdinalIgnoreCase));
      if (dos == null) continue;
      previewRaisedHealth.Remove(hero.Name);
      // DOS maximum mana includes worn items; Unity adds them on top of the base.
      int itemMana = ItemManaRules.ActionHandBonus(
              NormalizeChampionAssetKey(GetActionHandItemName(hero)))
          + ItemManaRules.NeckBonus(NormalizeChampionAssetKey(GetActionHandItemName(hero, 5, 32)));
      var copy = new DosRefValues
      {
        Health = dos.MaximumHealth,
        StaminaTenths = dos.MaximumStamina * 10,
        Mana = dos.MaximumMana - itemMana,
        AntiMagic = dos.Current[5],
        AntiFire = dos.Current[6]
      };
      ClearPreviewAttributeBoosts(hero.Name);
      championState.ClearTemporaryExperience(hero.Name);
      for (int skill = 0; skill < 20; skill++)
        if (dos.Temporary[skill] > 0)
          championState.TemporaryExperience[(hero.Name, skill)] = dos.Temporary[skill];
      for (int i = 0; i < 4; i++)
      {
        // DOS attributes 1-4: strength, dexterity, wisdom, vitality.
        copy.Attribute[i] = dos.Maximum[i + 1];
        int difference = dos.Current[i + 1] - dos.Maximum[i + 1];
        if (difference != 0) championState.AttributeBonus[(hero.Name, (PreviewAttribute)i)] = difference;
      }
      dosRefValues[hero.Name] = copy;
      DeleteLevelGains(hero.Name); // DOS maximums already include its levels.
      championState.Health[hero.Name] = dos.Health;
      championState.Stamina[hero.Name] = dos.Stamina * 10;
      championState.Mana[hero.Name] = dos.Mana;
      championState.Food[hero.Name] = dos.Food;
      championState.Water[hero.Name] = dos.Water;
    }
    bool itemsCopied = CopyDosItemsAndPlaces(champions);
    if (champions.Length > 0)
    {
      // DOS's own light spells are already in the value, so Unity's stop.
      previewSpellTimers?.RemoveAll(timer => timer.kind == PreviewSpellTimerKind.Light);
      SetDosLight(champions[0].MagicLight);
    }
    string floorResult;
    try
    {
      floorResult = ", " + CopyDosFloorItems(DosSave.ReadFloorItems(path)) + " FLOOR ITEMS";
    }
    catch (Exception exception) when (exception is System.IO.IOException
        || exception is System.IO.InvalidDataException || exception is IndexOutOfRangeException)
    {
      floorResult = ", FLOOR ITEMS NOT COPIED";
      Debug.LogWarning("COPY DOS TO UNITY: floor items not copied. " + exception.Message);
    }
    string monsterResult;
    try
    {
      monsterResult = ", " + CopyDosMonsters(DosSave.ReadMonsters(path)) + " CREATURE GROUPS";
    }
    catch (Exception exception) when (exception is System.IO.IOException
        || exception is System.IO.InvalidDataException || exception is IndexOutOfRangeException)
    {
      monsterResult = ", CREATURES NOT COPIED";
      Debug.LogWarning("COPY DOS TO UNITY: creatures not copied. " + exception.Message);
    }
    ShowInfo((itemsCopied ? "DOS VALUES AND ITEMS COPIED" : "DOS VALUES COPIED, ITEMS NOT READABLE")
        + floorResult + monsterResult);
    RefreshEditModePreview();
    RepaintGameViews();
    RefreshOverviewSource();
  }

  public void UndoDosRefCopy()
  {
    if (dosRefBackup == null) return;
    DosRefBackup backup = dosRefBackup;
    dosRefBackup = null;
    SessionState.SetString(OverviewRestoreKey, backup.Experience);
    RestoreOverview();
    championState.Restore(backup.Live, previewGameTick);
    dosRefValues.Clear();
    foreach (var pair in backup.Values) dosRefValues[pair.Key] = pair.Value;
    RestoreDosCarried(backup.Items);
    RestoreDosFloor(backup.Floor);
    if (backup.Monsters != null && backup.Monsters.Count > 0) RestoreMonsters(backup.Monsters);
    SetFormation(backup.Formation);
    previewSpellTimers?.RemoveAll(timer => timer.kind == PreviewSpellTimerKind.Light);
    if (backup.LightTimers != null && backup.LightTimers.Count > 0)
      (previewSpellTimers ??= new List<PreviewSpellTimer>()).AddRange(backup.LightTimers);
    SetDosLight(backup.Light);
    ShowInfo("DOS COPY UNDONE");
    RefreshOverviewSource();
  }

  public static bool DosRefTestSpellOn => EditorPrefs.GetBool(PrefsTestSpellModeKey, false);

  // The level a cast uses now (Raise Skills and Tools > Wizard included).
  // -1 for an empty party slot.
  public int GetDosRefMastery(int slot, int skill)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    return hero == null ? -1 : GetDosSkillMastery(hero, skill);
  }

  public bool TryGetDosRefFoodWater(int slot, out int food, out int water)
  {
    food = water = 0;
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null) return false;
    // A champion without a stored food value is not initialised here.
    if (!previewChampionFood.TryGetValue(hero.Name, out food)) food = int.MinValue;
    water = GetChampionWater(hero.Name);
    return true;
  }

  public static bool TryGetDosRefSpell(SpellEffect effect, out int difficulty, out int skill)
  {
    bool found = DosSpellTable.TryGetValue(effect, out var spell);
    difficulty = spell.difficulty;
    skill = spell.skill;
    return found;
  }
}
