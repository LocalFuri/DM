using System;

namespace DM.Champions
{
  // Monster melee attacks on champions. Plain C# for editor and build. From
  // CSBwin: Monster.cpp MonsterDamagesCharacter, CSBCode.cpp
  // GetCharacterToDamage, Character.cpp DetermineAttackOrder and DamageCharacter
  // (attack type 6, reduced by Wisdom). Only the Screamer is built. Not yet
  // compared with DOS. random(n) returns 0..n-1.
  public static class MonsterAttackRules
  {
    public const int ScreamerType = 6;
    public const int MummyType = 10;
    // DOS monster descriptor of the Screamer: attack 5, dexterity 5, attack
    // type 6, no poison, no Parry experience.
    private const int ScreamerAttack = 5;
    private const int ScreamerDexterity = 5;

    // Health the champion loses; 0 = dodged or no damage. luck is updated.
    public static int ScreamerDamage(MeleeDamageRules.Attacker champion, int wisdom,
        int parryMastery, int levelDifficulty, int attackBonus, ref int luck,
        Func<int, int> random)
    {
      // Dodge check.
      int quickness = MeleeDamageRules.Quickness(champion, random);
      int needed = random(32) + ScreamerDexterity + 2 * levelDifficulty - 16;
      if (quickness >= needed && random(4) != 0) return 0;
      if (MeleeDamageRules.IsLucky(champion, 60, ref luck, random)) return 0;

      int damage = 2 * levelDifficulty + random(16) + ScreamerAttack + attackBonus
          - 2 * parryMastery;
      if (damage <= 1)
      {
        if (random(2) != 0) return 0;
        damage = random(4) + 2;
      }
      damage /= 2;
      damage += random(damage) + random(4);
      damage += random(damage);
      damage /= 4;
      damage += random(4) + 1;
      if (random(2) != 0) damage -= random(damage / 2 + 1) - 1;

      int factor = 115 - wisdom;
      return damage <= 0 || factor <= 0 ? 0 : (damage * factor) >> 6;
    }

    // The absolute cell (0 NW, 1 NE, 2 SE, 3 SW) of the champion who is hit, or
    // -1. directionToParty is the way from the monster to the party; monsterCell
    // is -1 for a monster in the middle of its square.
    public static int TargetCell(int monsterCell, int directionToParty,
        Func<int, bool> livingChampionAt, Func<int, int> random)
    {
      int right = monsterCell < 0 ? random(2) : ((monsterCell + 5 - directionToParty) & 2) / 2;
      int origin = (right + directionToParty) & 3;
      int from = (directionToParty + 2) & 3;
      if ((from & 1) == 0) origin++;
      int row = 2 * from + ((origin / 2) & 1);
      for (int i = 0; i < 4; i++)
      {
        int cell = MeleeDamageRules.AttackOrder[row, i];
        if (livingChampionAt(cell)) return cell;
      }
      return -1;
    }
  }
}
