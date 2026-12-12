namespace DM.Champions
{
  // Potion, poison and shield formulas (CSBwin Character.cpp unless noted).
  // Plain C# for editor and build: no UnityEditor, no state.
  public static class PotionRules
  {
    public const int ManaCap = 900;
    public const int AttributeCap = 170;
    // Full poison bar = strongest creature poison, Giant Scorpion (dmweb).
    public const int PoisonFullBar = 240;
    // Owner rule 2026-12-12 (differs from DOS).
    public const int PoisonCuredPerPowerLevel = 40;
    public const int PoisonIntervalTicks = 36; // 6 seconds
    // Owner rule 2026-12-12: an attribute boost drops 1 point every 60 s.
    public const int AttributeDropTicks = 360;

    // Power of a newly made potion; roll is 0-15.
    public static int NewPotionPower(int spellPowerLevel, int roll)
    {
      return (40 * spellPowerLevel + roll) & 255;
    }

    // Power level 1-6 of a potion.
    public static int PowerLevel(int power)
    {
      return System.Math.Max(1, System.Math.Min(6, power / 40));
    }

    // Vi and Ma potions restore maximum / divisor.
    public static int RestoreDivisor(int power)
    {
      return System.Math.Max(1, ((511 - power) / (32 + (power + 1) / 8)) / 2);
    }

    public static int HealthAfterPotion(int health, int maximum, int power)
    {
      return System.Math.Min(maximum, health + maximum / RestoreDivisor(power));
    }

    // Stamina values in tenths, as in DOS.
    public static int StaminaRestored(int stamina, int maximum, int power)
    {
      return System.Math.Min(maximum - stamina, maximum / RestoreDivisor(power));
    }

    // Ee potion: may exceed the maximum, half of the excess is lost.
    public static int ManaAfterPotion(int mana, int maximum, int power)
    {
      int gain = power / 25 + 8;
      int result = System.Math.Min(ManaCap, mana + gain + gain - 8);
      if (result > maximum)
        result -= (result - System.Math.Max(mana, maximum)) / 2;
      return result;
    }

    public static int StrengthGain(int power)
    {
      return power / 35 + 5;
    }

    // Ros, Dane and Neta potions.
    public static int AttributeGain(int power)
    {
      return power / 25 + 8;
    }

    // CSBwin AdjustCurrentAttribute (increase): smaller above 120, limit 170.
    public static int BoostedAttribute(int current, int amount)
    {
      if (current > 120)
      {
        amount /= 2;
        if (current > 150) amount /= 2;
        amount++;
      }
      return current + System.Math.Min(AttributeCap - current, amount);
    }

    // Ya potion shield. It lasts gain * gain ticks.
    public static int ShieldGain(int power, int currentShield)
    {
      int gain = power / 25 + 8;
      gain += gain / 2;
      if (currentShield > 50) gain /= 4;
      return gain;
    }

    public static int PoisonCured(int power)
    {
      return PowerLevel(power) * PoisonCuredPerPowerLevel;
    }

    // Health lost per poison step.
    public static int PoisonDamage(int strength)
    {
      return System.Math.Max(1, strength / 64);
    }
  }
}
