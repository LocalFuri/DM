using System;

namespace DM.Champions
{
  // CSBwin, party falling into a pit: DamageAllCharacters(20, legs and feet, 2),
  // then DamageCharacter. Wounds are not built.
  public static class PitFallRules
  {
    private const int Attack = 20;
    private const int Legs = 4, Feet = 5;

    // Health one champion loses for one level fallen.
    public static int Damage(Func<int, int> armourOfPart, Func<int, int> random)
    {
      int spread = Attack / 8 + 1;
      int damage = Math.Max(1, Attack - spread + random(2 * spread));
      // This kind of attack counts only half of the armour.
      int armour = (armourOfPart(Legs) + armourOfPart(Feet)) / 2 / 2;
      return Math.Max(0, (damage * (130 - armour)) >> 6);
    }
  }
}
