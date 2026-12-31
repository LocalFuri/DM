using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;
using PreviewAttribute = DM.Champions.ChampionAttribute;

// Part of ViewportLayoutEditor (partial class). Damage of a monster's strike on
// the party. The formulas are in Assets/Scripts/Champions/MonsterAttackRules.cs.
// Screamer and Mummy are built. One hit per strike of a group; wounds, shields
// held in a hand and waking a sleeping party are not built.
public partial class ViewportLayoutEditor
{
  private void ApplyPreviewMonsterStrike(int level, int x, int y)
  {
    if (level != previewDungeonLevel) return;
    lastMonsterAttackTick = previewGameTick;
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(level, x, y);
    if (monster == null) return;
    bool mummy = monster.type == MonsterAttackRules.MummyType;
    if (!mummy && monster.type != MonsterAttackRules.ScreamerType) return;
    // Straight line only (the strike is not started otherwise).
    int directionToParty = previewY < y ? 0 : previewX > x ? 1 : previewY > y ? 2 : 3;
    int member = UnityEngine.Random.Range(0, monster.count);
    int monsterCell = monster.cells == 255 ? -1 : (monster.cells >> (2 * member)) & 3;

    int facing = (int)previewFacing;
    int hitSlot = -1;
    int cell = MonsterAttackRules.TargetCell(monsterCell, directionToParty, at =>
    {
      for (int slot = 0; slot < 4; slot++)
      {
        if (((partyFormationPositions[slot] + facing) & 3) != at) continue;
        HeroDefinition other = GetResurrectedPartyChampion(slot);
        if (other?.Resources == null || GetPreviewChampionHealth(other) <= 0) continue;
        hitSlot = slot;
        return true;
      }
      return false;
    }, count => UnityEngine.Random.Range(0, count));
    if (cell < 0) return;

    HeroDefinition hero = GetResurrectedPartyChampion(hitSlot);
    if (!TryBuildPreviewAttacker(hero, out MeleeDamageRules.Attacker champion)) return;
    int luck = champion.Luck;
    int attackBonus = aggressiveMonsterAi ? MonsterTuningStore.Get(monster.type).attackBonus : 0;
    // CSBwin gives the Parry experience for the blow, dodged or not.
    if (mummy)
      AwardChampionSkillExperience(hitSlot, 7, MonsterAttackRules.MummyParryExperience);
    int lost = mummy
        ? MonsterAttackRules.MummyDamage(champion, GetDosSkillMastery(hero, 7),
            MeleeDamageRules.LevelDifficulty(level), attackBonus, ref luck,
            part => GetPreviewArmourValue(hero, part),
            count => UnityEngine.Random.Range(0, count))
        : MonsterAttackRules.ScreamerDamage(champion,
            GetPreviewChampionAttribute(hero, PreviewAttribute.Wisdom),
            GetDosSkillMastery(hero, 7), MeleeDamageRules.LevelDifficulty(level),
            attackBonus, ref luck, count => UnityEngine.Random.Range(0, count));
    previewChampionLuck[hero.Name] = luck;
    if (aggressiveMonsterAi)
      lost = (lost * MonsterTuningStore.Get(monster.type).damagePercent + 50) / 100;
    if (lost <= 0) return;

    int health = GetPreviewChampionHealth(hero);
    previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
    // DOS removes the damage mark 5 ticks after the hit (CSBwin
    // DisplayCharacterDamage).
    ShowChampionDamage(hero.Name, lost, 5 * DosMessageAreaSecondsPerTick);
    damageSnapshotPending = false; // no screenshot for every monster hit
    if (previewChampionHealth[hero.Name] > 0) return;
    (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, hitSlot));
    DropPendingDeadChampions();
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
  }

  // CSBwin Character.cpp TAG01680a, without hand shields and wounds: random
  // vitality part, spell shields and, for head to feet, the worn item.
  private int GetPreviewArmourValue(HeroDefinition hero, int part)
  {
    int value = UnityEngine.Random.Range(0,
        GetPreviewChampionAttribute(hero, PreviewAttribute.Vitality) / 8 + 1);
    if (previewChampionShield != null
        && previewChampionShield.TryGetValue(hero.Name, out int shield)) value += shield;
    value += previewPartyShield;
    if (part > 1)
    {
      // Sheet cells of head, torso, legs and feet.
      string worn = GetActionHandItemName(hero, 33, 25 + 20 * (part - 2));
      if (!string.IsNullOrEmpty(worn)) value += GetArmourStrength(worn);
    }
    return Mathf.Clamp(value >> 1, 0, 100);
  }

  [System.Serializable] private class ArmourData { public int armourStrength; }
  [System.Serializable] private class ArmourRow
  {
    public string name, spriteKey;
    public string[] variants;
    public ArmourData armour;
  }
  [System.Serializable] private class ArmourTable { public ArmourRow[] items; }
  private static Dictionary<string, int> armourStrengths;

  private int GetArmourStrength(string item)
  {
    if (armourStrengths == null)
    {
      armourStrengths = new Dictionary<string, int>();
      TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
          "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      var rows = asset != null ? JsonUtility.FromJson<ArmourTable>(asset.text)?.items : null;
      if (rows != null)
        foreach (ArmourRow row in rows)
        {
          var names = new List<string> { row.name, row.spriteKey };
          if (row.variants != null) names.AddRange(row.variants);
          foreach (string name in names)
          {
            if (string.IsNullOrEmpty(name)) continue;
            int strength = row.armour != null ? row.armour.armourStrength : 0;
            armourStrengths.TryAdd(NormalizeChampionAssetKey(name), strength);
            int bracket = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (bracket > 0)
              armourStrengths.TryAdd(
                  NormalizeChampionAssetKey(name.Substring(0, bracket)), strength);
          }
        }
    }
    if (armourStrengths.TryGetValue(NormalizeChampionAssetKey(item), out int found)
        || armourStrengths.TryGetValue(
            NormalizeChampionAssetKey(ResolveChampionInventorySpriteKey(item)), out found))
      return found;
    Debug.LogError("ARMOUR: no item data for '" + item + "'.");
    return 0;
  }
}
