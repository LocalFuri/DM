using System;

namespace DM.Champions
{
  // Fire, lightning and poison spell damage against monsters. Plain C# for
  // editor and build. From CSBwin: Code11f52.cpp ProcessMissileEncounter,
  // DetermineMagicDamage, CreateCloud, DamageMonsterGroup,
  // DeterminePoisonDamage, OrdinalOfMonsterAtPosition; Timer.cpp ProcessTT_25.
  // random(n) returns 0..n-1. Not yet compared with DOS.
  public static class SpellDamageRules
  {
    // CSBwin CharacterThrowsSpell: missile damage at launch.
    public const int LaunchDamage = 90;
    public const int BlackFlameType = 11;
    public const int BlackFlameMaximumHealth = 1000;
    private const int Immune = 15;

    // DOS monster descriptors: FIRES_UNPACKED.EXE offset 163941, 27 x 26 bytes,
    // word at byte 18: fire resistance bits 4-7, poison resistance bits 8-11.
    private static readonly int[] FireResistance =
        { 7, 4, 3, 3, 3, 8, 6, 14, 12, 15, 1, 15, 6, 3, 5, 9, 2, 0, 15, 5, 10, 5, 5, 11, 12, 11, 11 };
    private static readonly int[] PoisonResistance =
        { 8, 14, 2, 11, 10, 5, 7, 6, 15, 15, 15, 15, 15, 6, 3, 11, 3, 0, 15, 15, 14, 8, 10, 15, 6, 15, 15 };

    // CSBwin DetermineMagicDamage for a fireball or lightning bolt that hits.
    public static int ImpactStrength(bool lightning, int energy, int missileDamage,
        Func<int, int> random)
    {
      int value = random(16) + random(16) + 10;
      if (lightning) value *= 5;
      value = (value + energy) / 16 + 1;
      int extra = random(value / 2 + 1);
      value += random(4) + extra;
      return Math.Max(value / 2, value - (32 - missileDamage / 8));
    }

    // Damage to the one monster hit by a fireball or lightning bolt.
    public static int DirectDamage(bool lightning, int energy, int missileDamage,
        int defense, Func<int, int> random) =>
        ((64 * ImpactStrength(lightning, energy, missileDamage, random)) & 0xffff)
            / Math.Max(1, defense);

    // Poison Bolt: impact strength 1, plus poison only when that part gets past
    // the defense.
    public static int PoisonBoltDamage(int type, int energy, int defense,
        Func<int, int> random)
    {
      int physical = 64 / Math.Max(1, defense);
      return physical == 0 ? 0 : physical + PoisonDamage(type, energy, random);
    }

    public static int PoisonDamage(int type, int strength, Func<int, int> random)
    {
      if (strength == 0 || PoisonResistance[type] == Immune) return 0;
      return 8 * (strength + random(4)) / (PoisonResistance[type] + 1);
    }

    // One step of a Poison Cloud on a monster square.
    public static int PoisonCloudDamage(int type, int energy, Func<int, int> random)
    {
      int strength = Math.Max(1, Math.Min(energy / 32, 4) + random(2));
      return PoisonDamage(type, strength, random);
    }

    // Fireball or lightning explosion on a monster group. explosion is the
    // value from FireDamageRules. 0 = no damage.
    public static int ExplosionGroupDamage(int type, bool nonMaterial, int explosion,
        Func<int, int> random)
    {
      int resistance = FireResistance[type];
      if (resistance == Immune) return 0;
      if (nonMaterial) explosion >>= 2;
      return Math.Max(0, explosion - random(2 * resistance + 1));
    }

    // DamageMonsterGroup: the damage one member takes from a group hit.
    public static int GroupMemberDamage(int damage, Func<int, int> random)
    {
      int spread = damage / 8 + 1;
      return damage - spread + random(2 * spread);
    }

    // The member at an absolute cell (0 NW, 1 NE, 2 SE, 3 SW), or -1.
    public static int MemberAtCell(int cells, int count, int horizontalSize,
        int monsterFacing, int cell)
    {
      if (count <= 0) return -1;
      if (cells == 255) return 0;
      if (horizontalSize == 1 && (monsterFacing & 1) == (cell & 1)) cell = (cell + 3) & 3;
      for (int member = count - 1; member >= 0; member--)
      {
        int own = (cells >> (2 * member)) & 3;
        if (own == cell || (horizontalSize == 1 && own == ((cell + 1) & 3))) return member;
      }
      return -1;
    }
  }
}
