namespace DM.Champions
{
  // DOS PC 3.4 experience rules (FIRES AddSkillExperience; same as CSBwin
  // AdjustSkills). Skills 0-3 are the classes, 4-19 the hidden skills.
  public static class ExperienceRules
  {
    public const int TemporaryDecayTicks = 64;
    public const long NoRecentAttack = -200;

    // What the skill and its class really gain.
    public static int Adjusted(int skill, int amount, long tick, long lastAttackTick,
        int levelMultiplier)
    {
      // Fighter and ninja skills: half without a monster strike in 150 ticks.
      if (skill >= 4 && skill <= 11 && lastAttackTick < tick - 150) amount >>= 1;
      if (amount <= 0) return 0;
      if (levelMultiplier > 0) amount *= levelMultiplier;
      // Every hidden skill: double within 25 ticks of a monster strike.
      if (skill >= 4 && lastAttackTick > tick - 25) amount *= 2;
      return amount;
    }

    public static int TemporaryGain(int current, int experience)
    {
      if (current >= 32000) return 0;
      return System.Math.Max(1, System.Math.Min(100, experience >> 3));
    }
  }
}
