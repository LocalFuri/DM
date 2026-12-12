namespace DM.Champions
{
  // Champion load, rank and mastery formulas. Plain C# for editor and build.
  public static class ChampionRules
  {
    // Tenths of a kilogram: 8 * Strength + 100, reduced below half stamina,
    // rounded up to a whole kilogram.
    public static int MaximumLoadTenths(int strength, int stamina, int maximumStamina)
    {
      int capacity = strength * 8 + 100;
      int halfStamina = maximumStamina / 2;
      if (stamina < halfStamina)
      {
        capacity /= 2;
        capacity += capacity * stamina / halfStamina;
      }
      return (capacity + 9) / 10 * 10;
    }

    // Item table weight in kilograms to tenths.
    public static int WeightTenths(float kilograms)
    {
      return (int)System.Math.Round(kilograms * 10f);
    }

    // A stack weighs one item times its charges; no charges counts as one.
    public static int ItemLoadTenths(int weightTenths, int chargeCount)
    {
      return weightTenths * (chargeCount > 0 ? chargeCount : 1);
    }

    // Starting experience of a hidden skill level: 0 -> 0, n -> 250 * 2^(n-1).
    public static long HiddenLevelExperience(int level)
    {
      return level > 0 ? 250L << (System.Math.Min(level, 15) - 1) : 0;
    }

    // Visible class rank (0-15): the hidden levels' experience plus what was
    // earned. Ranks start at 500 and double.
    public static int SkillRank(int[] hiddenLevels, int earnedExperience)
    {
      long experience = earnedExperience;
      if (hiddenLevels != null)
        foreach (int hidden in hiddenLevels) experience += HiddenLevelExperience(hidden);
      int level = 0;
      for (long threshold = 500; experience >= threshold && level < 15; threshold *= 2)
        level++;
      return level;
    }

    public static string RankName(int level)
    {
      switch (level)
      {
        case 1: return "NEOPHYTE";
        case 2: return "NOVICE";
        case 3: return "APPRENTICE";
        case 4: return "JOURNEYMAN";
        case 5: return "CRAFTSMAN";
        case 6: return "ARTISAN";
        case 7: return "ADEPT";
        case 8: return "EXPERT";
        case 9: return "LO MASTER";
        case 10: return "UM MASTER";
        case 11: return "ON MASTER";
        case 12: return "EE MASTER";
        case 13: return "PAL MASTER";
        case 14: return "MON MASTER";
        default: return "ARCHMASTER";
      }
    }

    // CSBwin DetermineMastery: 1 + one level per doubling from 500.
    public static int Mastery(long experience)
    {
      int mastery = 1;
      for (; experience >= 500; mastery++) experience >>= 1;
      return mastery;
    }
  }
}
