using System;

namespace DM.Champions
{
  // Champion melee damage against monsters. Plain C# for editor and build.
  // Ported from CSBwin: Attack.cpp _Attack, AttackWithPhysicalForce,
  // DeterminePhysicalAttackDamage; Character.cpp DetermineThrowingDistance,
  // Quickness, IsCharacterLucky, DetermineAttackOrder; Code11f52.cpp
  // OrdinalOfMonsterAtPosition. Monster values, level difficulty and attack
  // order were read from the DOS files (see the tables below).
  // Not modelled: wounded hand, mastery bonuses from worn items.
  public static class MeleeDamageRules
  {
    public struct Monster
    {
      public int Defense, Dexterity, HitExperience, HorizontalSize;
      public bool NonMaterial, Invincible;
    }

    public struct Action
    {
      public int TableExperience, Skill, Stamina, HitLuck, Power;
    }

    public struct Attacker
    {
      // Current values; Load and MaximumLoad in tenths of a kilogram.
      public int Strength, Dexterity, Stamina, MaximumStamina, Load, MaximumLoad;
      public int Luck, MinimumLuck, MaximumLuck;
      // Item in the weapon hand (weight 0 when empty).
      public int ItemWeight;
      public bool IsWeapon;
      public int WeaponStrength, WeaponClass;
      public bool DiamondEdge, Hardcleave, VorpalBlade;
    }

    public struct Result
    {
      public int Damage;
      public bool Missed;        // the swing did not connect
      public int SwingStamina;   // paid on top of the action's own cost
      public int HitExperience;  // 0 when the swing did not connect
      public int Luck;           // the champion's luck afterwards
    }

    // DOS monster descriptors: FIRES_UNPACKED.EXE offset 163941, 27 x 26 bytes.
    // defense, dexterity, hit experience (word16 bits 8-11), horizontal size,
    // non-material, invincible.
    private static readonly int[,] Monsters =
    {
      { 55, 55, 9, 2, 0, 0 },   { 20, 20, 3, 0, 0, 0 },   { 50, 110, 1, 0, 0, 0 },
      { 30, 80, 6, 0, 0, 0 },   { 45, 65, 8, 1, 0, 0 },   { 100, 30, 3, 1, 0, 0 },
      { 5, 5, 0, 0, 0, 0 },     { 170, 10, 5, 0, 0, 0 },  { 15, 80, 6, 0, 1, 0 },
      { 240, 35, 11, 2, 0, 0 }, { 25, 40, 4, 0, 0, 0 },   { 45, 60, 5, 2, 1, 0 },
      { 22, 80, 5, 0, 0, 0 },   { 42, 88, 7, 2, 0, 0 },   { 47, 90, 9, 0, 0, 0 },
      { 72, 35, 5, 1, 0, 0 },   { 28, 41, 1, 0, 0, 0 },   { 180, 150, 9, 0, 0, 0 },
      { 140, 70, 10, 0, 0, 0 }, { 15, 65, 12, 0, 1, 0 },  { 75, 50, 6, 2, 1, 0 },
      { 33, 60, 9, 2, 0, 0 },   { 68, 75, 13, 0, 0, 0 },  { 255, 130, 15, 2, 0, 1 },
      { 110, 70, 15, 2, 0, 0 }, { 255, 130, 15, 2, 0, 1 },{ 255, 130, 15, 2, 0, 1 }
    };

    // Experience multiplier of each level, from DUNGEON.DAT.
    private static readonly int[] LevelDifficulties =
        { 0, 1, 1, 2, 2, 2, 3, 3, 3, 4, 5, 5, 6, 6 };

    // DOS attack order: FIRES_UNPACKED.EXE offset 167316.
    internal static readonly int[,] AttackOrder =
    {
      { 0, 1, 3, 2 }, { 1, 0, 2, 3 }, { 1, 2, 0, 3 }, { 2, 1, 3, 0 },
      { 3, 2, 0, 1 }, { 2, 3, 1, 0 }, { 0, 3, 1, 2 }, { 3, 0, 2, 1 }
    };

    // Base health per monster type (same descriptors).
    private static readonly int[] BaseHealth =
    {
      150, 110, 10, 40, 101, 60, 165, 50, 30, 120, 33, 80, 20, 39,
      44, 70, 20, 8, 60, 33, 144, 77, 100, 180, 255, 180, 180
    };

    // CSBwin CreateMonster: base * multiplier + random(base / 4 + 1).
    public static int NewMonsterHealth(int type, int multiplier, Func<int, int> random) =>
        BaseHealth[type] * multiplier + random(BaseHealth[type] / 4 + 1);

    public static int MonsterTypeCount => Monsters.GetLength(0);

    public static Monster MonsterOfType(int type) => new Monster
    {
      Defense = Monsters[type, 0], Dexterity = Monsters[type, 1],
      HitExperience = Monsters[type, 2], HorizontalSize = Monsters[type, 3],
      NonMaterial = Monsters[type, 4] != 0, Invincible = Monsters[type, 5] != 0
    };

    public static int LevelDifficulty(int level) =>
        level >= 0 && level < LevelDifficulties.Length ? LevelDifficulties[level] : 0;

    // The physical actions of the action menu. Values: DOS action tables
    // (Research_Results/07_Combat_Mechanics.md). STAB is action 9.
    public static bool TryGetAction(string name, out Action action)
    {
      switch (name)
      {
        case "PUNCH": action = Make(8, 9, 1, 38, 32); return true;
        case "KICK": action = Make(13, 9, 3, 28, 48); return true;
        case "STAB": action = Make(15, 9, 3, 30, 48); return true;
        case "SWING": action = Make(6, 4, 2, 32, 16); return true;
        case "THRUST": action = Make(19, 5, 13, 57, 66); return true;
        case "JAB": action = Make(11, 5, 3, 70, 8); return true;
        case "PARRY": action = Make(17, 7, 1, 18, 8); return true;
        case "BERZERK": action = Make(40, 4, 26, 46, 96); return true;
        case "DISRUPT": action = Make(10, 17, 5, 46, 55); return true;
        case "MELEE": action = Make(24, 6, 17, 64, 60); return true;
        case "SLASH": action = Make(9, 4, 2, 26, 16); return true;
        case "CLEAVE": action = Make(12, 4, 10, 40, 48); return true;
        case "BASH": action = Make(11, 6, 9, 32, 50); return true;
        case "STUN": action = Make(10, 6, 2, 50, 16); return true;
        case "CHOP": action = Make(10, 6, 8, 48, 48); return true;
        default: action = default; return false;
      }
    }

    private static Action Make(int experience, int skill, int stamina, int hitLuck, int power) =>
        new Action { TableExperience = experience, Skill = skill, Stamina = stamina,
                     HitLuck = hitLuck, Power = power };

    // cells: two bits per member (absolute corner), 255 = one centred monster.
    // Returns the group member hit, or -1.
    public static int TargetMember(int cells, int count, int horizontalSize, int monsterFacing,
        int partyFacing, int championCorner)
    {
      if (count <= 0) return -1;
      // The attacker stands in the direction opposite to the party facing.
      int from = (partyFacing + 2) & 3;
      int corner = (from & 1) == 0 ? championCorner + 1 : championCorner;
      int row = 2 * from + ((corner / 2) & 1);
      for (int i = 0; i < 4; i++)
      {
        int position = AttackOrder[row, i];
        if (cells == 255) return 0;
        if (horizontalSize == 1)
        {
          if ((monsterFacing & 1) == (position & 1)) position = (position - 1) & 3;
          for (int member = count - 1; member >= 0; member--)
          {
            int cell = (cells >> (2 * member)) & 3;
            if (cell == position || cell == ((position + 1) & 3)) return member;
          }
        }
        else
          for (int member = count - 1; member >= 0; member--)
            if (((cells >> (2 * member)) & 3) == position) return member;
      }
      return -1;
    }

    // Damage seed, 0-100. random(n) returns 0..n-1.
    private static int Seed(Attacker a, Func<int, int> mastery, Func<int, int> random)
    {
      int value = a.Strength + random(16);
      int light = a.MaximumLoad / 16;
      if (a.ItemWeight <= light) value += a.ItemWeight - 12;
      else
      {
        int heavy = (light - 12) / 2 + light;
        if (a.ItemWeight <= heavy) value += (a.ItemWeight - light) / 2;
        else value -= 2 * (a.ItemWeight - heavy);
      }
      if (a.IsWeapon)
      {
        value += a.WeaponStrength;
        int bonus = 0;
        if (a.WeaponClass == 0 || a.WeaponClass == 2) bonus += mastery(4);
        if (a.WeaponClass != 0 && a.WeaponClass < 16) bonus += mastery(10);
        if (a.WeaponClass >= 16 && a.WeaponClass < 112) bonus += mastery(11);
        value += 2 * bonus;
      }
      int half = a.MaximumStamina / 2;
      if (a.Stamina < half && half > 0)
        value = value / 2 + (value / 2) * a.Stamina / half;
      return Math.Max(0, Math.Min(100, value / 2));
    }

    internal static int Quickness(Attacker a, Func<int, int> random)
    {
      int quickness = a.Dexterity + random(8);
      if (a.MaximumLoad > 0) quickness -= (quickness / 2) * a.Load / a.MaximumLoad;
      quickness /= 2;
      int low = random(8) + 1;
      int high = 100 - random(8);
      return quickness < low ? low : quickness > high ? high : quickness;
    }

    internal static bool IsLucky(Attacker a, int needed, ref int luck, Func<int, int> random)
    {
      if (random(2) != 0 && random(100) > needed) return true;
      bool lucky = (luck == 0 ? 0 : random(luck)) > needed;
      luck = Math.Max(a.MinimumLuck,
          Math.Min(a.MaximumLuck, luck + (lucky ? -2 : 2)));
      return lucky;
    }

    public static Result Swing(Attacker a, Action action, Monster monster, int levelDifficulty,
        bool disrupt, Func<int, int> mastery, Func<int, int> random)
    {
      var result = new Result { Luck = a.Luck };
      // Non-material monsters are only hurt by Vorpal Blade or Disrupt.
      if (monster.NonMaterial && !a.VorpalBlade && !disrupt)
      {
        result.SwingStamina = 2 + random(2);
        return result;
      }

      // Hit check.
      int quickness = Quickness(a, random);
      int needed = random(32) + monster.Dexterity + levelDifficulty - 16;
      if (quickness <= needed && random(4) != 0
          && !IsLucky(a, 75 - action.HitLuck, ref result.Luck, random))
        return Miss(result, random);

      int seed = Seed(a, mastery, random);
      int score = 0;
      int damage = 0;
      if (seed != 0)
      {
        damage = seed + random(seed / 2 + 1);
        damage = damage * action.Power / 32;
        int armor = random(32) + monster.Defense + levelDifficulty;
        if (a.DiamondEdge) armor -= armor / 4;
        else if (a.Hardcleave) armor -= armor / 8;
        damage += random(32) - armor;
        score = damage;
      }
      if (seed == 0 || score <= 1)
      {
        damage = random(4);
        if (damage == 0) return Miss(result, random);
        score += random(16);
        if (score > 0 || random(2) != 0)
        {
          damage += random(4);
          if (random(4) == 0) damage += Math.Max(0, random(16) + score);
        }
      }
      damage /= 2;
      int extra = damage == 0 ? 0 : random(damage);
      damage += random(4) + extra;
      if (damage != 0) damage += random(damage);
      damage /= 4;
      damage += random(4) + 1;
      if (a.VorpalBlade && !monster.NonMaterial)
      {
        damage /= 2;
        if (damage == 0) return Miss(result, random);
      }
      if (random(64) < mastery(action.Skill)) damage += 10;
      result.Damage = Math.Max(0, damage);
      result.HitExperience = result.Damage * monster.HitExperience / 16 + 3;
      result.SwingStamina = 4 + random(4);
      return result;
    }

    private static Result Miss(Result result, Func<int, int> random)
    {
      result.Missed = true;
      result.SwingStamina = 2 + random(2);
      return result;
    }
  }
}
