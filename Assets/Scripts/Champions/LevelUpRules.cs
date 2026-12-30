namespace DM.Champions
{
  // What a new class level adds to a champion (CSBwin Magic.cpp LevelUp).
  // Not confirmed against DOS. Stamina is in tenths, as in the game data.
  public static class LevelUpRules
  {
    public const int MaximumHealth = 999, MaximumStaminaTenths = 9999, MaximumMana = 900;

    public struct Gains
    {
      public int Strength, Dexterity, Wisdom, Vitality, AntiMagic, AntiFire;
      public int Health, StaminaTenths, Mana;
    }

    // classIndex: 0 Fighter, 1 Ninja, 2 Priest, 3 Wizard. mastery: the new
    // class rank + 1. The other values are the champion's maximums before this
    // level; mana without item bonuses.
    public static Gains Roll(int classIndex, int mastery, int maximumHealth,
        int maximumStaminaTenths, int maximumMana, System.Random random)
    {
      var gains = new Gains();
      int minor = random.Next(2);
      int major = random.Next(2) + 1;

      gains.Vitality = random.Next(2);
      if (classIndex != 2) gains.Vitality &= mastery; // only on odd masteries
      gains.AntiFire = random.Next(2) & ~mastery;     // only on even masteries

      int mana = maximumMana;
      int staminaDivisor = 16;
      int healthBase = mastery;
      switch (classIndex)
      {
        case 0:
          healthBase = mastery * 3;
          gains.Strength = major;
          gains.Dexterity = minor;
          break;
        case 1:
          staminaDivisor = 21;
          healthBase = mastery * 2;
          gains.Strength = minor;
          gains.Dexterity = major;
          break;
        case 2:
          staminaDivisor = 25;
          mana = System.Math.Min(mana + mastery, MaximumMana);
          healthBase = mastery + (mastery + 1) / 2;
          gains.Wisdom = minor;
          break;
        default:
          staminaDivisor = 32;
          mana = System.Math.Min(mana + mastery + mastery / 2, MaximumMana);
          gains.Wisdom = major;
          break;
      }
      if (classIndex >= 2)
      {
        mana = System.Math.Min(mana + System.Math.Min(random.Next(4), mastery - 1), MaximumMana);
        gains.AntiMagic = random.Next(3);
      }
      gains.Mana = System.Math.Max(0, mana - maximumMana);

      int health = healthBase + random.Next(healthBase / 2 + 1);
      gains.Health = System.Math.Max(0,
          System.Math.Min(health, MaximumHealth - maximumHealth));

      int stamina = maximumStaminaTenths / staminaDivisor;
      if (stamina == 0) stamina = 1;
      else stamina += (stamina / 2 > 0 ? random.Next(stamina / 2) : 0) + 1;
      gains.StaminaTenths = System.Math.Max(0,
          System.Math.Min(stamina, MaximumStaminaTenths - maximumStaminaTenths));
      return gains;
    }
  }
}
