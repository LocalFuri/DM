using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;
using PreviewAttribute = DM.Champions.ChampionAttribute;

// Part of ViewportLayoutEditor (partial class). Damage of a monster's strike on
// the party. The formulas are in Assets/Scripts/Champions/MonsterAttackRules.cs.
// Only the Screamer is built. One hit per strike of a group; wounds and waking
// a sleeping party are not built.
public partial class ViewportLayoutEditor
{
  private void ApplyPreviewMonsterStrike(int level, int x, int y)
  {
    if (level != previewDungeonLevel) return;
    lastMonsterAttackTick = previewGameTick;
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(level, x, y);
    if (monster == null || monster.type != MonsterAttackRules.ScreamerType) return;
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
    int lost = MonsterAttackRules.ScreamerDamage(champion,
        GetPreviewChampionAttribute(hero, PreviewAttribute.Wisdom),
        GetDosSkillMastery(hero, 7), MeleeDamageRules.LevelDifficulty(level),
        aggressiveMonsterAi ? MonsterTuningStore.Get(monster.type).attackBonus : 0,
        ref luck, count => UnityEngine.Random.Range(0, count));
    previewChampionLuck[hero.Name] = luck;
    if (aggressiveMonsterAi)
      lost = (lost * MonsterTuningStore.Get(monster.type).damagePercent + 50) / 100;
    if (lost <= 0) return;

    int health = GetPreviewChampionHealth(hero);
    previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
    ShowChampionDamage(hero.Name, lost);
    damageSnapshotPending = false; // no screenshot for every monster hit
    if (previewChampionHealth[hero.Name] > 0) return;
    (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, hitSlot));
    DropPendingDeadChampions();
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
  }
}
