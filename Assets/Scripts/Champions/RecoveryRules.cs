namespace DM.Champions
{
  // CSBwin TenSecondUpdate (Code17818.cpp): health, stamina and mana come back
  // and food and water are used. Stamina is in tenths. Plain C#.
  public static class RecoveryRules
  {
    public const int AwakeIntervalTicks = 64;
    public const int SleepingIntervalTicks = 16;
    private const int LowestFoodWater = -1024;
    private const int StarvingFoodWater = -512;

    public sealed class Champion
    {
      public int Health, MaximumHealth, Stamina, MaximumStamina, Mana, MaximumMana;
      public int Food, Water, Wisdom, Vitality;
      public int MagicMastery; // wizard plus priest
      public bool EkkhardCross;
    }

    public static void Update(Champion c, long tick, bool sleeping, long ticksSinceMove)
    {
      // 0, 16 ... 112, from three bits of the game time.
      int chance = (int)((tick & 0x40) | ((tick & 0x80) >> 2) | ((tick & 0x100) >> 4));
      RecoverMana(c, chance, sleeping);
      RecoverStamina(c, sleeping, ticksSinceMove);
      RecoverHealth(c, chance, sleeping);
    }

    private static void RecoverMana(Champion c, int chance, bool sleeping)
    {
      if (c.Mana >= c.MaximumMana)
      {
        if (c.Mana > c.MaximumMana) c.Mana--;
        return;
      }
      if (chance >= c.MagicMastery + c.Wisdom) return;
      int gain = c.MaximumMana / 40;
      if (sleeping) gain *= 2;
      gain++;
      SpendStamina(c, gain * System.Math.Max(7, 16 - c.MagicMastery));
      c.Mana += System.Math.Min(gain, c.MaximumMana - c.Mana);
    }

    private static void RecoverStamina(Champion c, bool sleeping, long ticksSinceMove)
    {
      // The more tired, the more steps: more stamina, more food and water used.
      int steps = 4;
      for (int part = c.MaximumStamina; c.Stamina < (part >>= 1); ) steps += 2;

      int amount = System.Math.Max(1, System.Math.Min((c.MaximumStamina >> 8) - 1, 6));
      if (sleeping) amount *= 2;
      if (ticksSinceMove > 80) amount++;
      if (ticksSinceMove > 250) amount++;

      int cost = 0; // negative: stamina gained
      do
      {
        bool few = steps <= 4;
        if (c.Food < StarvingFoodWater)
        {
          if (few) { cost += amount; c.Food -= 2; }
        }
        else
        {
          if (c.Food >= 0) cost -= amount;
          c.Food -= few ? 2 : steps / 2;
        }
        if (c.Water < StarvingFoodWater)
        {
          if (few) { cost += amount; c.Water--; }
        }
        else
        {
          if (c.Water >= 0) cost -= amount;
          c.Water -= few ? 1 : steps / 2;
        }
        steps--;
      }
      while (steps > 0 && c.Stamina < c.MaximumStamina + cost);

      SpendStamina(c, cost);
      c.Food = System.Math.Max(LowestFoodWater, c.Food);
      c.Water = System.Math.Max(LowestFoodWater, c.Water);
    }

    private static void RecoverHealth(Champion c, int chance, bool sleeping)
    {
      if (c.Health >= c.MaximumHealth || c.Stamina < c.MaximumStamina / 4
          || chance >= c.Vitality + 12) return;
      int gain = (c.MaximumHealth >> 7) + 1;
      if (sleeping) gain *= 2;
      if (c.EkkhardCross) gain += gain / 2 + 1;
      c.Health += System.Math.Min(gain, c.MaximumHealth - c.Health);
    }

    // CSBwin AdjustStamina: what is missing below zero comes off health at half
    // the amount. Exhaustion does not kill here: that death is not built.
    private static void SpendStamina(Champion c, int tenths)
    {
      int left = c.Stamina - tenths;
      if (left > 0)
      {
        c.Stamina = System.Math.Min(left, c.MaximumStamina);
        return;
      }
      c.Stamina = 0;
      if (-left / 2 > 0) c.Health = System.Math.Max(1, c.Health + left / 2);
    }
  }
}
