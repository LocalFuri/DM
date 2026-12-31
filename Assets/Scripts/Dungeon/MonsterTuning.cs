using System;

namespace DM.Dungeon
{
  // Monster overview values and the owner's tuning of the Aggressive monster AI.
  // Plain C# for editor and build. DOSReference is never changed by tuning.
  public static class MonsterTuning
  {
    public readonly struct Dos
    {
      public readonly string Name;
      public readonly int Health, Defense, Attack, Poison, AttackType, Sight, MoveTicks, AttackTicks;

      public Dos(string name, int health, int defense, int attack, int poison, int attackType,
          int sight, int moveTicks, int attackTicks)
      {
        Name = name; Health = health; Defense = defense; Attack = attack; Poison = poison;
        AttackType = attackType; Sight = sight; MoveTicks = moveTicks; AttackTicks = attackTicks;
      }
    }

    // DOS monster descriptors: FIRES_UNPACKED.EXE offset 163941, 27 x 26 bytes.
    // Move ticks 255 = does not move.
    public static readonly Dos[] DosValues =
    {
      new Dos("Giant Scorpion", 150, 55, 150, 240, 4, 3, 8, 20),
      new Dos("Swamp Slime", 110, 20, 80, 15, 3, 2, 15, 32),
      new Dos("Giggler", 10, 50, 10, 0, 0, 6, 3, 5),
      new Dos("Wizard Eye", 40, 30, 58, 0, 5, 10, 10, 21),
      new Dos("Pain Rat", 101, 45, 90, 0, 4, 4, 9, 8),
      new Dos("Ruster", 60, 100, 30, 0, 3, 2, 20, 18),
      new Dos("Screamer", 165, 5, 5, 0, 6, 1, 120, 10),
      new Dos("Rockpile", 50, 170, 40, 5, 4, 3, 185, 15),
      new Dos("Ghost", 30, 15, 55, 0, 6, 3, 11, 16),
      new Dos("Stone Golem", 120, 240, 219, 0, 3, 3, 21, 14),
      new Dos("Mummy", 33, 25, 20, 0, 3, 4, 17, 12),
      new Dos("Black Flame", 80, 45, 105, 0, 1, 2, 255, 8),
      new Dos("Skeleton", 20, 22, 22, 0, 4, 3, 7, 7),
      new Dos("Couatl", 39, 42, 90, 100, 4, 3, 5, 10),
      new Dos("Vexirk", 44, 47, 75, 0, 5, 5, 10, 20),
      new Dos("Magenta Worm", 70, 72, 45, 35, 4, 1, 18, 19),
      new Dos("Trolin", 20, 28, 25, 0, 3, 3, 13, 8),
      new Dos("Giant Wasp", 8, 180, 28, 20, 4, 2, 1, 16),
      new Dos("Animated Armour", 60, 140, 105, 0, 4, 5, 14, 6),
      new Dos("Materializer", 33, 15, 61, 0, 5, 8, 5, 18),
      new Dos("Water Elemental", 144, 75, 66, 0, 3, 1, 25, 25),
      new Dos("Oitu", 77, 33, 130, 0, 4, 2, 7, 15),
      new Dos("Demon", 100, 68, 100, 0, 3, 4, 10, 14),
      new Dos("Lord Chaos", 180, 255, 210, 0, 5, 9, 12, 22),
      new Dos("Red Dragon", 255, 110, 255, 0, 4, 5, 13, 28),
      new Dos("Lord Order", 180, 255, 210, 0, 5, 9, 12, 22),
      new Dos("Grey Lord", 180, 255, 210, 0, 5, 9, 255, 255),
    };

    [Serializable] public sealed class Row
    {
      public int type;
      public int sightBonus;        // squares added to sight
      public int healthBonus;       // added to every member's health
      public int defenseBonus;      // added to the DOS value
      public int attackBonus;       // added to the DOS value
      public int poisonBonus;       // added to the DOS value; not used yet
      public int moveWaitTicks;     // wait between moves; 0 = the DOS wait
      public int attackWaitTicks;   // wait between attacks; 0 = the DOS wait
      public int damagePercent;     // of the DOS damage
      // Owner 2026-12-31. 0 = DOS / as before, so older saved rows stay valid.
      public int doorDamageBonus;   // added to the DOS door damage
      public int doorStays;         // CodeRed: 1 = stays under a closing door
    }

    // Damage of a closing door to every monster under it.
    public const int DosDoorDamage = 5;

    // Every type starts at the DOS values: no extra sight, 100 % everywhere.
    public static Row Default(int type) => new Row
    {
      type = type,
      sightBonus = 0,
      healthBonus = 0,
      defenseBonus = 0,
      attackBonus = 0,
      poisonBonus = 0,
      moveWaitTicks = 0,
      attackWaitTicks = 0,
      damagePercent = 100
    };

    // Owner 2026-12-31: the hard "CodeRed" values. Only the Mummy has some so
    // far; every other type stays at the DOS values. Health 120, defense 40,
    // attack 35, sight 6, move and attack 8 ticks (2.0 s), damage 200 %.
    public static Row CodeRed(int type)
    {
      Row row = Default(type);
      if (type != 10) return row;
      row.healthBonus = 87;
      row.defenseBonus = 15;
      row.attackBonus = 15;
      row.sightBonus = 2;
      row.moveWaitTicks = 8;
      row.attackWaitTicks = 8;
      row.damagePercent = 200;
      return row;
    }

    // Raises or lowers the living members by the change of the health bonus.
    // 65535 marks a member that cannot be hurt.
    public static void ChangeHealth(int[] health, int count, int change)
    {
      for (int member = 0; member < count && member < health.Length; member++)
        if (health[member] != ushort.MaxValue)
          health[member] = Math.Max(1, Math.Min(ushort.MaxValue - 1, health[member] + change));
    }

    public static void Clamp(Row row)
    {
      row.sightBonus = Math.Max(0, Math.Min(6, row.sightBonus));
      row.healthBonus = Math.Max(0, Math.Min(999 - DosValues[row.type].Health, row.healthBonus));
      // Limits: health, defense and percentages 999; attack and poison 255.
      Dos dos = DosValues[row.type];
      row.defenseBonus = Math.Max(0, Math.Min(999 - dos.Defense, row.defenseBonus));
      row.attackBonus = Math.Max(0, Math.Min(255 - dos.Attack, row.attackBonus));
      row.poisonBonus = Math.Max(0, Math.Min(255 - dos.Poison, row.poisonBonus));
      // 3917 ticks of 0.255 s are the 999 seconds limit.
      row.moveWaitTicks = Math.Max(0, Math.Min(3917, row.moveWaitTicks));
      row.attackWaitTicks = Math.Max(0, Math.Min(3917, row.attackWaitTicks));
      row.damagePercent = Math.Max(0, Math.Min(999, row.damagePercent));
      row.doorDamageBonus = Math.Max(-DosDoorDamage,
          Math.Min(999 - DosDoorDamage, row.doorDamageBonus));
      row.doorStays = Math.Max(0, Math.Min(1, row.doorStays));
    }
  }
}
