using System;

namespace DM.Champions
{
  // A thrown object hitting a monster, from CSBwin: Mouse.cpp ThrowByCharacter
  // (strike power), Code11f52.cpp OrdinalOfMonsterAtPosition,
  // DetermineMagicDamage and ProcessMissileEncounter. Not yet compared with
  // DOS. random(n) returns 0..n-1.
  public static class ThrownHitRules
  {
    // Set at the throw and reduced on the way like the range. Low power costs
    // damage. mastery is the throwing skill (10).
    public static int StrikePower(int mastery, Func<int, int> random) =>
        Math.Max(40, Math.Min(200, 8 * mastery + random(32)));

    // The group member on an absolute corner (0 NW, 1 NE, 2 SE, 3 SW), or -1.
    public static int MemberAt(int cells, int count, int horizontalSize,
        int monsterFacing, int corner)
    {
      if ((cells & 255) == 255) return 0;
      if (horizontalSize != 1)
      {
        for (int member = count - 1; member >= 0; member--)
          if (((cells >> (2 * member)) & 3) == corner) return member;
        return -1;
      }
      // Each member covers two corners.
      if ((monsterFacing & 1) == (corner & 1)) corner = (corner - 1) & 3;
      for (int member = count - 1; member >= 0; member--)
      {
        int place = (cells >> (2 * member)) & 3;
        if (place == corner || place == ((corner + 1) & 3)) return member;
      }
      return -1;
    }

    // kineticEnergy is the weapon table value, -1 for anything not a weapon.
    public static int Damage(int kineticEnergy, int weightTenths, int flightEnergy,
        int strikePower, int defense, Func<int, int> random)
    {
      int hit = (kineticEnergy >= 0 ? kineticEnergy : random(4)) + weightTenths / 2;
      hit = (hit + Math.Max(0, flightEnergy)) / 16 + 1;
      hit += random(hit / 2 + 1) + random(4);
      hit = Math.Max(hit / 2, hit - (32 - strikePower / 8));
      return 64 * hit / Math.Max(1, defense);
    }
  }
}
