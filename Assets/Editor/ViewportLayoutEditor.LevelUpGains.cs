using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using UnityEditor;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-30: a new class
// level raises the champion's maximums (LevelUpRules). What levels have added
// is stored per champion, like the earned experience, and goes into save slots.
public partial class ViewportLayoutEditor
{
  private const string LevelGainStrength = "STRENGTH", LevelGainDexterity = "DEXTERITY",
      LevelGainWisdom = "WISDOM", LevelGainVitality = "VITALITY",
      LevelGainAntiMagic = "ANTIMAGIC", LevelGainAntiFire = "ANTIFIRE",
      LevelGainHealth = "HEALTH", LevelGainStamina = "STAMINA", LevelGainMana = "MANA";

  private static readonly string[] LevelGainStats =
  {
    LevelGainStrength, LevelGainDexterity, LevelGainWisdom, LevelGainVitality,
    LevelGainAntiMagic, LevelGainAntiFire, LevelGainHealth, LevelGainStamina, LevelGainMana
  };

  private static readonly System.Random s_levelUpRandom = new System.Random();

  private static string LevelGainKey(string name, string stat) =>
      "ViewportLayoutEditor.LevelGain." + stat + "." + NormalizeChampionAssetKey(name);

  private static int LevelGain(string name, string stat) =>
      EditorPrefs.GetInt(LevelGainKey(name, stat), 0);

  private static int LevelGain(string name, PreviewAttribute attribute) =>
      LevelGain(name, LevelGainStats[(int)attribute]);

  private static IEnumerable<string> LevelGainKeys(string name)
  {
    foreach (string stat in LevelGainStats) yield return LevelGainKey(name, stat);
  }

  private static void DeleteLevelGains(string name)
  {
    foreach (string key in LevelGainKeys(name)) EditorPrefs.DeleteKey(key);
  }

  private void ApplyLevelUpGains(HeroDefinition hero, int classIndex, int newRank)
  {
    NoteLevelUpOldValues(hero);
    // A higher maximum does not refill: keep what the champion has now.
    int health = GetPreviewChampionHealth(hero);
    int stamina = GetChampionStaminaTenths(hero);
    int mana = GetPreviewChampionMana(hero);

    LevelUpRules.Gains gains = LevelUpRules.Roll(classIndex, newRank + 1,
        DosRefMaximumHealth(hero), DosRefMaximumStaminaTenths(hero), DosRefBaseMana(hero),
        s_levelUpRandom);

    previewChampionHealth[hero.Name] = health;
    previewChampionStamina[hero.Name] = stamina;
    previewChampionMana[hero.Name] = mana;

    int[] added =
    {
      gains.Strength, gains.Dexterity, gains.Wisdom, gains.Vitality,
      gains.AntiMagic, gains.AntiFire, gains.Health, gains.StaminaTenths, gains.Mana
    };
    for (int i = 0; i < added.Length; i++)
      if (added[i] != 0)
        EditorPrefs.SetInt(LevelGainKey(hero.Name, LevelGainStats[i]),
            LevelGain(hero.Name, LevelGainStats[i]) + added[i]);
  }
}
