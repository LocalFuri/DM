namespace DM.Champions
{
  // Party step timing. Plain C# for editor and build. One tick = 1/6 second.
  public static class PartyMovementRules
  {
    public const string BootsOfSpeedId = "boots_of_speed";

    // A champion's own step delay in ticks, before boots.
    // Loads are in tenths of a kilogram (see ChampionRules).
    //   load <= 5/8 of maximum      -> 2
    //   above that, under maximum   -> 3
    //   at or over maximum          -> 4, plus one per half-maximum of excess
    // legInjury: 0 none, 1 one leg wounded, 2 both legs wounded (+1 / +2).
    public static int BaseStepDelay(int loadTenths, int maximumLoadTenths, int legInjury)
    {
      int delay;
      if (loadTenths * 8 <= maximumLoadTenths * 5) delay = 2;
      else if (loadTenths < maximumLoadTenths) delay = 3;
      else
      {
        delay = 4;
        int half = maximumLoadTenths / 2;
        if (half > 0) delay += (loadTenths - maximumLoadTenths) / half;
      }
      if (legInjury > 0) delay += legInjury > 2 ? 2 : legInjury;
      return delay;
    }

    // Boots of Speed on the feet take 1 tick off that champion's delay.
    public static int StepDelay(int loadTenths, int maximumLoadTenths,
        int legInjury, bool wearsBootsOfSpeed)
    {
      int delay = BaseStepDelay(loadTenths, maximumLoadTenths, legInjury);
      return wearsBootsOfSpeed ? delay - 1 : delay;
    }

    // The party waits for its slowest living champion, at least 1 tick.
    // Pass one entry per living champion.
    public static int PartyStepDelay(int[] championDelays)
    {
      int slowest = 1;
      if (championDelays != null)
        foreach (int delay in championDelays)
          if (delay > slowest) slowest = delay;
      return slowest;
    }
  }
}
