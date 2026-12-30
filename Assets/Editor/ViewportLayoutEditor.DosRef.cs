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
    public string undoExperience;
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
      canUndo = dosRefBackup != null
    };
    if (dosRefBackup != null)
    {
      session.undoExperience = dosRefBackup.Experience;
      session.undoLive = dosRefBackup.Live;
      session.undoValues = ToDosRefList(dosRefBackup.Values);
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
    if (!session.canUndo) return;
    var before = new Dictionary<string, DosRefValues>(StringComparer.OrdinalIgnoreCase);
    foreach (DosRefEntry entry in session.undoValues) before[entry.name] = entry.values;
    dosRefBackup = new DosRefBackup
    {
      Experience = session.undoExperience,
      Live = session.undoLive,
      Values = before
    };
  }

  // What Undo Copy puts back.
  private sealed class DosRefBackup
  {
    public string Experience; // Champion Overview restore point
    public ChampionLiveState.Snapshot Live;
    public Dictionary<string, DosRefValues> Values;
  }

  private static DosRefBackup dosRefBackup;
  public static bool CanUndoDosRefCopy => dosRefBackup != null;

  // Experience, health, stamina, mana, attributes, food and water.
  public void CopyDosRefToUnity(DosChampion[] champions, string path)
  {
    ChampionLiveState.Snapshot live = championState.Capture(previewGameTick);
    var values = new Dictionary<string, DosRefValues>(dosRefValues, StringComparer.OrdinalIgnoreCase);
    // Same as Tools > Import DOS Save; it also makes the restore point.
    ImportDosSaveExperience(path);
    dosRefBackup = new DosRefBackup
    {
      Experience = SessionState.GetString(OverviewRestoreKey, string.Empty),
      Live = live,
      Values = values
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
    ShowInfo("DOS VALUES COPIED");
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
