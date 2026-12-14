namespace DM.Champions
{
  // Fire damage to champions, from CSBwin: CreateCloud, DamageAllCharacters and
  // DamageCharacter (damage type "fire"). random(n) returns 0..n-1.
  // Not built: armor and wounds.
  public static class FireDamageRules
  {
    // Damage of a fireball explosion with the missile's remaining energy.
    public static int ExplosionDamage(int energy, System.Func<int, int> random)
    {
      int damage = energy / 2 + 1;
      return damage + random(damage);
    }

    // Damage of a lightning explosion; energy is already half the bolt's
    // remaining energy. CSBwin CreateCloud halves the damage again.
    public static int LightningExplosionDamage(int energy, System.Func<int, int> random)
    {
      return ExplosionDamage(energy, random) / 2;
    }

    // Health one champion loses. shield = own shield plus party shield.
    public static int ChampionDamage(int damage, int antiFire, int vitality,
        int shield, int fireShield, System.Func<int, int> random)
    {
      // Each champion gets the explosion damage varied by about one eighth.
      int spread = damage / 8 + 1;
      int result = System.Math.Max(1, damage - spread + random(2 * spread));

      int factor = 170 - antiFire;
      result = factor < 16 ? result >> 3 : (result * factor) >> 7;
      result -= fireShield;
      if (result <= 0) return 0;

      // Average over the six body parts of the defense against this hit.
      int total = 0;
      for (int part = 0; part < 6; part++)
      {
        int defense = (random(vitality / 8 + 1) + shield) >> 1;
        total += System.Math.Max(0, System.Math.Min(defense, 100));
      }
      return System.Math.Max(0, (result * (130 - total / 6)) >> 6);
    }
  }
}
