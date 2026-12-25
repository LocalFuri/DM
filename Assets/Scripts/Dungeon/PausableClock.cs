namespace DM.Dungeon
{
  // Game time that stands still while the game is paused. Every game timer
  // reads Now, so nothing runs out or catches up across a pause.
  public static class PausableClock
  {
    private static double pausedTotal, pausedAt;

    public static bool IsPaused { get; private set; }

    public static double Now(double realSeconds) =>
        (IsPaused ? pausedAt : realSeconds) - pausedTotal;

    public static void Toggle(double realSeconds)
    {
      if (IsPaused) pausedTotal += realSeconds - pausedAt;
      else pausedAt = realSeconds;
      IsPaused = !IsPaused;
    }
  }
}
