using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Data and actions for
// Tools > Champion Overview (owner request and layout 2026-12-27).
public partial class ViewportLayoutEditor
{
  public static readonly string[] OverviewClasses = { "FIGHTER", "NINJA", "PRIEST", "WIZARD" };
  // DOS skills 4-19, four per class.
  public static readonly string[] OverviewSubskills =
  {
    "Swing", "Thrust", "Club", "Parry", "Steal", "Fight", "Throw", "Shoot",
    "Identify", "Heal", "Influence", "Defend", "Fire", "Air", "Earth", "Water"
  };

  public sealed class OverviewChampion
  {
    public string Name, DisplayName;
    public bool Reincarnated;
    public Color32 Color;
    public readonly int[] ClassRank = new int[4];
    public readonly long[] ClassExperience = new long[4];
    public readonly int[] SubRank = new int[16];
    public readonly long[] SubExperience = new long[16];
    public readonly int[] Attribute = new int[6];
    public readonly int[] AttributeNormal = new int[6];
    public int LoadTenths, MaximumLoadTenths;
    public int Health, MaximumHealth, Stamina, MaximumStamina, Mana, MaximumMana;
    public int Food, Water;
  }

  public static ViewportLayoutEditor FindOverviewSource()
  {
    var windows = UnityEngine.Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>();
    return windows.Length > 0 ? windows[0] : null;
  }

  public static bool OverviewMaxSkillOn => previewRaisedSkills;
  public static int OverviewWizardLevel => previewWizardLevel;

  // Null for an empty party slot.
  public OverviewChampion GetOverviewChampion(int slot)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero?.Resources == null || hero.Attributes == null) return null;
    var result = new OverviewChampion
    {
      Name = hero.Name,
      DisplayName = GetPreviewChampionDisplayName(hero.Name),
      Reincarnated = IsPreviewChampionReincarnated(hero.Name),
      Color = GetDosChampionColor(slot),
      LoadTenths = GetChampionCurrentLoadTenths(hero),
      MaximumLoadTenths = GetChampionMaximumLoadTenths(hero),
      Health = GetPreviewChampionHealth(hero),
      MaximumHealth = GetPreviewChampionMaximumHealth(hero),
      Stamina = GetChampionStaminaTenths(hero) / 10,
      MaximumStamina = GetPreviewChampionMaximumStamina(hero) / 10,
      Mana = GetPreviewChampionMana(hero),
      MaximumMana = GetPreviewChampionMaximumMana(hero),
      // A champion without a stored value was resurrected with full food.
      Food = previewChampionFood.TryGetValue(hero.Name, out int food) ? food : ChampionMaximumFood,
      Water = GetChampionWater(hero.Name)
    };

    for (int i = 0; i < 4; i++)
    {
      // What the game uses now, Max Skill and Tools > Wizard included.
      int[] levels = GetHiddenSkillLevels(hero, i);
      int earned = GetChampionEarnedClassExperience(hero.Name, OverviewClasses[i]);
      result.ClassExperience[i] = OverviewExperience(levels, earned);
      result.ClassRank[i] = i == 3 && previewWizardLevel >= 0
          ? previewWizardLevel : GetChampionSkillRank(levels, earned);
      for (int sub = 0; sub < 4; sub++)
      {
        int index = i * 4 + sub;
        long experience = EditorPrefs.GetInt(ChampionSkillExperienceKey(hero.Name, index + 4), 0);
        if (levels != null && sub < levels.Length)
          experience += ChampionRules.HiddenLevelExperience(levels[sub]);
        result.SubExperience[index] = experience;
        result.SubRank[index] = GetChampionSkillRank(null, (int)experience);
      }
    }

    for (int i = 0; i < 4; i++)
    {
      var attribute = (PreviewAttribute)i;
      result.Attribute[i] = GetPreviewChampionAttribute(hero, attribute);
      result.AttributeNormal[i] = previewRaisedValues
          ? RaisedValue : GetChampionBaseAttribute(hero, attribute)
              + WornItemAttributeBonus(hero, attribute);
    }
    result.Attribute[4] = result.AttributeNormal[4] =
        previewRaisedValues ? RaisedValue : DosRefAntiMagic(hero);
    result.Attribute[5] = result.AttributeNormal[5] =
        previewRaisedValues ? RaisedValue : DosRefAntiFire(hero);
    return result;
  }

  private static long OverviewExperience(int[] levels, int earned)
  {
    long experience = earned;
    if (levels != null)
      foreach (int level in levels) experience += ChampionRules.HiddenLevelExperience(level);
    return experience;
  }

  // Input box: gives the class exactly the experience where this rank starts.
  // The earned part is negative when the rank is below the starting skills.
  public void SetOverviewClassRank(int slot, int classIndex, int rank)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null) return;
    SaveOverviewRestorePoint();
    previewRaisedSkills = false;
    if (classIndex == 3) previewWizardLevel = -1;
    rank = Mathf.Clamp(rank, 0, 15);
    long target = rank > 0 ? 500L << (rank - 1) : 0;
    long earned = target - OverviewExperience(GetHiddenSkillLevels(hero, classIndex), 0);
    EditorPrefs.SetInt(ChampionClassExperienceKey(hero.Name, OverviewClasses[classIndex]),
        (int)earned);
    RefreshOverviewSource();
  }

  // slot -1 = the whole party. A fresh champion: starting skills, no earned
  // experience, own health, stamina, mana and attributes.
  public void ResetOverviewChampions(int slot, bool reincarnated)
  {
    SaveOverviewRestorePoint();
    previewRaisedSkills = false;
    previewWizardLevel = -1;
    previewRaisedValues = false;
    for (int i = 0; i < 4; i++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(i);
      if (hero == null || (slot >= 0 && slot != i)) continue;
      bool wasDead = GetPreviewChampionHealth(hero) <= 0;
      // The stored reincarnation name is kept, so switching back restores it.
      EditorPrefs.SetBool(PrefsReincarnatedFlagPrefix + NormalizeChampionAssetKey(hero.Name),
          reincarnated);
      DeleteChampionEarnedClassExperience(hero.Name);
      ClearDosRefValues(hero.Name);
      championState.ClearTemporaryExperience(hero.Name);
      previewRaisedHealth.Remove(hero.Name);
      previewChampionHealth.Remove(hero.Name);
      previewChampionStamina.Remove(hero.Name);
      previewChampionMana.Remove(hero.Name);
      ClearPreviewAttributeBoosts(hero.Name);
      CurePreviewPoison(hero.Name);
      // Owner 2026-12-31: everything as when resurrected.
      previewChampionFood[hero.Name] = ChampionMaximumFood;
      previewChampionWater[hero.Name] = ChampionMaximumWater;
      previewChampionLuck?.Remove(hero.Name);
      previewChampionShield?.Remove(hero.Name);
      if (wasDead) ReturnDeadChampionItems(hero);
    }
    // Once the party has left the Hall, dungeon items are never reset (owner 2026-12-27).
    if (!HallPortcullisPassed) ResetAllItems();
    // The sounds ViewEdit plays for a mirror; once for the whole party.
    if (reincarnated)
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Harpup.wav"));
    else
      PlayChampionResurrectSound();
    ShowInfo("CHAMPIONS " + (reincarnated ? "REINCARNATED" : "RESURRECTED"));
    RefreshOverviewSource();
  }

  // Same switch as Alt+S.
  public void ToggleOverviewMaxSkill()
  {
    SaveOverviewRestorePoint();
    RaiseSkillsMenu();
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Magic03.wav"));
  }

  private void RefreshOverviewSource()
  {
    RefreshEditModePreview();
    Repaint();
  }

  // ---------------------------------------------------------------- restore last

  // One step back. SessionState survives a script reload, not an editor restart.
  private const string OverviewRestoreKey = "DM.ChampionOverview.Restore";

  [System.Serializable] private sealed class OverviewSaved
  {
    public string key;
    public bool value;
    public int number;
  }

  [System.Serializable] private sealed class OverviewRestore
  {
    public bool raisedSkills, raisedValues;
    public int wizardLevel;
    public int liveValues; // per champion; 0 = saved before food and water (3)
    public List<OverviewSaved> prefs = new List<OverviewSaved>();
    public List<OverviewSaved> live = new List<OverviewSaved>();
    public List<string> raisedHealth = new List<string>();
  }

  public static bool CanRestoreOverview =>
      !string.IsNullOrEmpty(SessionState.GetString(OverviewRestoreKey, string.Empty));

  private IEnumerable<(string key, bool flag)> OverviewPrefKeys(string name)
  {
    yield return (PrefsReincarnatedFlagPrefix + NormalizeChampionAssetKey(name), true);
    foreach (string className in OverviewClasses)
      yield return (ChampionClassExperienceKey(name, className), false);
    for (int skill = 4; skill < 20; skill++)
      yield return (ChampionSkillExperienceKey(name, skill), false);
    foreach (string key in LevelGainKeys(name))
      yield return (key, false);
  }

  private Dictionary<string, int>[] OverviewLiveValues() =>
      new[] { previewChampionHealth, previewChampionStamina, previewChampionMana,
          previewChampionFood, previewChampionWater };

  // Not restored: poison, potion boosts and items returned to a revived champion.
  private void SaveOverviewRestorePoint()
  {
    var data = new OverviewRestore
    {
      raisedSkills = previewRaisedSkills,
      raisedValues = previewRaisedValues,
      wizardLevel = previewWizardLevel,
      liveValues = OverviewLiveValues().Length
    };
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      foreach (var (key, flag) in OverviewPrefKeys(hero.Name))
        if (EditorPrefs.HasKey(key))
          data.prefs.Add(new OverviewSaved
          {
            key = key,
            value = flag && EditorPrefs.GetBool(key),
            number = flag ? 0 : EditorPrefs.GetInt(key)
          });
        else
          data.prefs.Add(new OverviewSaved { key = key, number = int.MinValue });
      var values = OverviewLiveValues();
      for (int i = 0; i < values.Length; i++)
        data.live.Add(new OverviewSaved
        {
          key = hero.Name,
          number = values[i].TryGetValue(hero.Name, out int stored) ? stored : int.MinValue
        });
      if (previewRaisedHealth.Contains(hero.Name)) data.raisedHealth.Add(hero.Name);
    }
    SessionState.SetString(OverviewRestoreKey, JsonUtility.ToJson(data));
  }

  public void RestoreOverview()
  {
    if (!CanRestoreOverview) return;
    var data = JsonUtility.FromJson<OverviewRestore>(
        SessionState.GetString(OverviewRestoreKey, string.Empty));
    SessionState.EraseString(OverviewRestoreKey);
    previewRaisedSkills = data.raisedSkills;
    previewRaisedValues = data.raisedValues;
    previewWizardLevel = data.wizardLevel;
    foreach (OverviewSaved saved in data.prefs)
      if (saved.number == int.MinValue) EditorPrefs.DeleteKey(saved.key);
      else if (saved.key.StartsWith(PrefsReincarnatedFlagPrefix, System.StringComparison.Ordinal))
        EditorPrefs.SetBool(saved.key, saved.value);
      else EditorPrefs.SetInt(saved.key, saved.number);
    var values = OverviewLiveValues();
    int perChampion = data.liveValues > 0 ? data.liveValues : 3;
    for (int i = 0; i < data.live.Count; i++)
    {
      OverviewSaved saved = data.live[i];
      if (saved.number == int.MinValue) values[i % perChampion].Remove(saved.key);
      else values[i % perChampion][saved.key] = saved.number;
      previewRaisedHealth.Remove(saved.key);
    }
    foreach (string name in data.raisedHealth) previewRaisedHealth.Add(name);
    ShowInfo("CHAMPIONS RESTORED");
    RefreshOverviewSource();
  }
}
