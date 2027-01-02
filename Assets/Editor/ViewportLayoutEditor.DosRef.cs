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
    public int undoLeader;
    public string undoCaster;
    public string[] undoParty, undoTaken;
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
      session.undoLeader = dosRefBackup.Leader;
      session.undoCaster = dosRefBackup.Caster;
      session.undoParty = dosRefBackup.Party;
      session.undoTaken = dosRefBackup.Taken;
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
      Light = session.undoLight,
      Leader = session.undoLeader,
      Caster = session.undoCaster,
      Party = session.undoParty,
      Taken = session.undoTaken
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
    public List<LevelState> Switches; // lost on a script reload too
    public string[] Torches; // emptied torch holders
    public int[] Formation;
    public int Light;
    public int Leader; // party slot
    public string Caster;
    public string[] Party, Taken; // who was in the party, whose mirror was used
    public List<PreviewSpellTimer> SpellTimers; // lost on a script reload
    public int[] Spells; // party, fire and spell shield, see through, invisible, footprints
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
  // recruit: also take the save's champions who are not in the Unity party.
  public void CopyDosRefToUnity(DosChampion[] champions, string path, bool recruit)
  {
    ChampionLiveState.Snapshot live = championState.Capture(previewGameTick);
    var values = new Dictionary<string, DosRefValues>(dosRefValues, StringComparer.OrdinalIgnoreCase);
    string carried = CaptureDosCarried();
    string floor = CaptureDosFloor();
    List<SavedMonster> monsters = CaptureMonsters();
    List<LevelState> switches = CaptureAllLevels();
    string[] torches = new List<string>(previewRemovedTorchHolderKeys).ToArray();
    int[] formation = (int[])partyFormationPositions.Clone();
    int light = previewMagicBrightness;
    List<PreviewSpellTimer> spellTimers = previewSpellTimers == null
        ? null : new List<PreviewSpellTimer>(previewSpellTimers);
    int[] spells = { previewPartyShield, previewFireShield, previewSpellShield,
        previewSeeThruWalls, previewInvisible, previewMagicFootprints };
    int leader = partyLeaderIndex;
    string caster = previewSpellcasterName;
    string[] party = recruitedChampionNames?.ToArray() ?? new string[0];
    string[] taken = new List<string>(resurrectedChampionNames).ToArray();
    // Before the experience, which is only read for the party.
    string recruited = recruit ? RecruitDosChampions(champions) : string.Empty;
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
      Switches = switches,
      Torches = torches,
      Formation = formation,
      Light = light,
      Leader = leader,
      Caster = caster,
      Party = party,
      Taken = taken,
      SpellTimers = spellTimers,
      Spells = spells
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
    CopyDosLeaderAndCaster(champions);
    if (champions.Length > 0)
    {
      // DOS's own light spells are already in the value, so Unity's stop.
      previewSpellTimers?.RemoveAll(timer => timer.kind == PreviewSpellTimerKind.Light);
      SetDosLight(champions[0].MagicLight);
    }
    string effectResult;
    try
    {
      effectResult = ", " + CopyDosEffects(DosSave.ReadTimers(path), champions)
          + " SPELL AND POISON EFFECTS";
    }
    catch (Exception exception) when (exception is System.IO.IOException
        || exception is System.IO.InvalidDataException || exception is IndexOutOfRangeException)
    {
      effectResult = ", EFFECTS NOT COPIED";
      Debug.LogWarning("COPY DOS TO UNITY: spells and poison not copied. " + exception.Message);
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
    string switchResult;
    try
    {
      switchResult = ", " + SetDosRefSwitches(DosSave.ReadSwitches(path)) + " SWITCHES AND LOCKS";
    }
    catch (Exception exception) when (exception is System.IO.IOException
        || exception is System.IO.InvalidDataException || exception is IndexOutOfRangeException)
    {
      switchResult = ", SWITCHES NOT COPIED";
      Debug.LogWarning("COPY DOS TO UNITY: switches not copied. " + exception.Message);
    }
    string torchResult;
    try
    {
      torchResult = ", " + SetDosRefTorches(DosSave.ReadWallTorches(path)) + " TORCHES TAKEN";
    }
    catch (Exception exception) when (exception is System.IO.IOException
        || exception is System.IO.InvalidDataException || exception is IndexOutOfRangeException)
    {
      torchResult = ", TORCHES NOT COPIED";
      Debug.LogWarning("COPY DOS TO UNITY: torch holders not copied. " + exception.Message);
    }
    ShowInfo((itemsCopied ? "DOS VALUES AND ITEMS COPIED" : "DOS VALUES COPIED, ITEMS NOT READABLE")
        + floorResult + monsterResult + switchResult + torchResult + effectResult
        + (recruited.Length > 0 ? ", RECRUITED" + recruited : string.Empty));
    RefreshEditModePreview();
    RepaintGameViews();
    RefreshOverviewSource();
  }

  // Owner 2027-01-02: a champion of the save who is not in the Unity party
  // joins it, as if resurrected at his mirror. His values and items are then
  // copied like the others'. Returns the names of those who joined.
  private string RecruitDosChampions(DosChampion[] champions)
  {
    string joined = string.Empty;
    recruitedChampionNames ??= new List<string>(4);
    foreach (DosChampion dos in champions)
    {
      HeroDefinition hero = HeroDatabase.GetByName(dos.Name);
      if (hero == null)
      {
        // Reincarnated under another name.
        Debug.LogWarning("COPY DOS TO UNITY: no champion called " + dos.Name + "; not recruited.");
        continue;
      }
      bool listed = recruitedChampionNames.Exists(
          n => string.Equals(n, hero.Name, StringComparison.OrdinalIgnoreCase));
      if (listed && IsPreviewChampionTaken(hero.Name)) continue;
      if (!listed && recruitedChampionNames.Count >= 4)
      {
        Debug.LogWarning("COPY DOS TO UNITY: the Unity party is full; " + hero.Name
            + " not recruited.");
        continue;
      }
      string key = NormalizeChampionAssetKey(hero.Name);
      EditorPrefs.DeleteKey(PrefsReincarnatedFlagPrefix + key);
      EditorPrefs.DeleteKey(PrefsReincarnatedNamePrefix + key);
      EditorPrefs.DeleteKey(PrefsReincarnatedTitlePrefix + key);
      resurrectedChampionNames.Add(key);
      RestoreChampionStartingItems(hero);
      DeleteChampionEarnedClassExperience(hero.Name);
      ClearDosRefValues(hero.Name);
      championState.ClearTemporaryExperience(hero.Name);
      if (!listed) recruitedChampionNames.Add(hero.Name);
      championSheetVisible = false;
      joined += " " + hero.Name.ToUpperInvariant();
    }
    if (joined.Length > 0) SaveChampionPartySession();
    return joined;
  }

  // The party leader and the champion whose spell panel is open, as in DOS.
  // One who is not in the Unity party leaves Unity's choice as it is.
  private void CopyDosLeaderAndCaster(DosChampion[] champions)
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      DosChampion dos = Array.Find(champions,
          c => string.Equals(c.Name, hero.Name, StringComparison.OrdinalIgnoreCase));
      if (dos == null) continue;
      if (dos.Leader) partyLeaderIndex = slot;
      if (dos.SpellCaster) previewSpellcasterName = hero.Name;
    }
    SaveChampionPartySession();
  }

  // Poison, shields and running spells as in the DOS save, each ending when it
  // does in DOS. DOS light timers make the copied light fade as there.
  private int CopyDosEffects(DosTimer[] timers, DosChampion[] champions)
  {
    previewSpellTimers?.Clear();
    previewPartyShield = previewFireShield = previewSpellShield = 0;
    previewSeeThruWalls = previewInvisible = previewMagicFootprints = 0;
    var party = new HeroDefinition[champions.Length];
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      int i = Array.FindIndex(champions,
          c => string.Equals(c.Name, hero.Name, StringComparison.OrdinalIgnoreCase));
      if (i < 0) continue;
      party[i] = hero;
      championState.ClearPoisonAndShield(hero.Name);
    }

    int copied = 0;
    foreach (DosTimer timer in timers)
    {
      long due = previewGameTick + timer.TicksLeft;
      HeroDefinition hero = timer.Champion < party.Length ? party[timer.Champion] : null;
      switch (timer.Function)
      {
        case 70:
          if (timer.Value == 0 || Math.Abs(timer.Value) >= DosLightPowerToLightAmount.Length)
            continue;
          AddPreviewSpellTimer(PreviewSpellTimerKind.Light, timer.Value, timer.TicksLeft);
          continue; // part of the light, not counted
        case 71:
          previewInvisible++;
          AddPreviewSpellTimer(PreviewSpellTimerKind.Invisibility, 1, timer.TicksLeft);
          break;
        case 72:
          if (hero == null) continue;
          championState.AddRunningShield(hero.Name, timer.Value, due);
          break;
        case 73:
          previewSeeThruWalls++;
          AddPreviewSpellTimer(PreviewSpellTimerKind.SeeThruWalls, 1, timer.TicksLeft);
          break;
        case 74:
          previewPartyShield += timer.Value;
          AddPreviewSpellTimer(PreviewSpellTimerKind.PartyShield, timer.Value, timer.TicksLeft);
          break;
        case 75:
          if (hero == null) continue;
          championState.AddRunningPoison(hero.Name, timer.Value, due);
          break;
        case 77:
          previewSpellShield += timer.Value;
          AddPreviewSpellTimer(PreviewSpellTimerKind.SpellShield, timer.Value, timer.TicksLeft);
          break;
        case 78:
          previewFireShield += timer.Value;
          AddPreviewSpellTimer(PreviewSpellTimerKind.FireShield, timer.Value, timer.TicksLeft);
          break;
        case 79:
          previewMagicFootprints++;
          AddPreviewSpellTimer(PreviewSpellTimerKind.MagicFootprints, 1, timer.TicksLeft);
          break;
        default: continue;
      }
      copied++;
    }
    return copied;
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
    RestoreDosRefSwitches(backup.Switches);
    if (backup.Torches != null)
    {
      previewRemovedTorchHolderKeys.Clear();
      foreach (string id in backup.Torches) previewRemovedTorchHolderKeys.Add(id);
    }
    SetFormation(backup.Formation);
    if (backup.Party != null && backup.Taken != null)
    {
      recruitedChampionNames = new List<string>(backup.Party);
      resurrectedChampionNames.Clear();
      foreach (string key in backup.Taken) resurrectedChampionNames.Add(key);
      championSheetVisible = false;
    }
    partyLeaderIndex = backup.Leader;
    previewSpellcasterName = backup.Caster;
    SaveChampionPartySession();
    previewSpellTimers?.Clear();
    if (backup.SpellTimers != null && backup.SpellTimers.Count > 0)
      (previewSpellTimers ??= new List<PreviewSpellTimer>()).AddRange(backup.SpellTimers);
    if (backup.Spells != null) // null after a script reload
      (previewPartyShield, previewFireShield, previewSpellShield, previewSeeThruWalls,
          previewInvisible, previewMagicFootprints) = (backup.Spells[0], backup.Spells[1],
          backup.Spells[2], backup.Spells[3], backup.Spells[4], backup.Spells[5]);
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
