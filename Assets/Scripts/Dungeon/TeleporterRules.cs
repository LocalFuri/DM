namespace DM.Dungeon
{
  public struct Teleporter
  {
    public int Level, X, Y; // destination
    public int Rotation; // 0-3: quarter turns clockwise, or the facing itself
    public bool AbsoluteRotation, MovesParty, Audible;
  }

  // Owner 2027-01-02: teleporters move the party as in DOS.
  public static class TeleporterRules
  {
    // The exported maps lost the destination level. These teleporters, from
    // DATA\DUNGEON.DAT, lead to another level; all others stay on their own.
    private static readonly int[,] OtherLevel = { // level, x, y, destination
      { 2, 2, 11, 1 }, { 2, 8, 19, 1 }, { 2, 8, 20, 1 }, { 2, 19, 8, 1 },
      { 3, 11, 26, 2 }, { 3, 12, 26, 2 }, { 3, 21, 16, 2 }, { 3, 25, 24, 2 },
      { 4, 2, 3, 3 }, { 5, 15, 5, 4 }, { 6, 15, 26, 5 }, { 8, 23, 21, 7 },
      { 9, 20, 14, 7 }, { 12, 1, 11, 11 }, { 12, 9, 2, 11 }, { 13, 23, 1, 12 }
    };

    public static int TargetLevel(int level, int x, int y)
    {
      for (int i = 0; i < OtherLevel.GetLength(0); i++)
        if (OtherLevel[i, 0] == level && OtherLevel[i, 1] == x && OtherLevel[i, 2] == y)
          return OtherLevel[i, 3];
      return level;
    }

    public static DungeonFacing FacingAfter(DungeonFacing facing, Teleporter teleporter) =>
        (DungeonFacing)(((teleporter.AbsoluteRotation ? 0 : (int)facing) + teleporter.Rotation) & 3);
  }
}
