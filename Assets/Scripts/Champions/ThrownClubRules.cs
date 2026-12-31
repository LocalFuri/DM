namespace DM.Champions
{
  // Which picture a flying Club shows (CSBwin Code51a4.cpp, missile drawing).
  // Verified against DOS for one case only: thrown by the right-hand side,
  // flying away, far half of the square, picture A flipped top to bottom.
  public static class ThrownClubRules
  {
    public const int AngledA = 0, AngledB = 1, Side = 2;

    // Time each flight picture stays on screen: 16 frames at 70 per second,
    // measured in the DOS clip (owner 2026-12-31).
    public const double PictureSeconds = 16.0 / 70.0;

    // Directions are 0 N, 1 E, 2 S, 3 W. relativeCorner: 0 far left,
    // 1 far right, 2 near right, 3 near left, as the party sees the square.
    // lane: -1 left of the party, 0 ahead, 1 right.
    public static void Choose(int partyFacing, int flightDirection, int mapX, int mapY,
        int relativeCorner, int lane, out int picture, out bool flipVertical, out bool mirror)
    {
      bool oddSquare = ((mapX + mapY) & 1) != 0;
      if ((flightDirection & 1) == (partyFacing & 1))
      {
        // Away from or toward the party.
        picture = oddSquare ? AngledA : AngledB;
        flipVertical = relativeCorner < 2;
        mirror = lane != 0 || !(relativeCorner == 1 || relativeCorner == 2);
      }
      else
      {
        // Across the view.
        picture = Side;
        flipVertical = oddSquare;
        mirror = relativeCorner == 0 || relativeCorner == 3;
        if (!flipVertical) mirror = !mirror;
      }
    }
  }
}
