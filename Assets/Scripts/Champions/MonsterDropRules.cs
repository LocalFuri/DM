using System;
using System.Collections.Generic;

namespace DM.Champions
{
  // What a monster leaves behind when it dies. Table from the DOS PC 3.4 program
  // (FIRES_UNPACKED.EXE offsets 164679-164756), same layout as CSBwin
  // MonsterDroppings. A "maybe" item is left out half of the time.
  public static class MonsterDropRules
  {
    private struct Drop
    {
      public string Item;
      public bool Maybe;
    }

    private static Drop Always(string item) => new Drop { Item = item };
    private static Drop Maybe(string item) => new Drop { Item = item, Maybe = true };

    private static Drop[] DropsOf(int monsterType)
    {
      switch (monsterType)
      {
        case 4: return new[] { Always("Drumstick"), Maybe("Drumstick") }; // Pain Rat
        case 6: return new[] { Always("Screamer Slice"), Maybe("Screamer Slice") };
        case 7: return new[] { // Rockpile
            Always("Boulder"), Maybe("Boulder"), Maybe("Rock"), Maybe("Rock") };
        case 9: return new[] { Always("Stone Club") }; // Stone Golem
        case 12: return new[] { Always("Falchion"), Always("Wooden Shield") }; // Skeleton
        case 15: return new[] { // Magenta Worm
            Always("Worm Round"), Maybe("Worm Round"), Maybe("Worm Round") };
        case 16: return new[] { Always("Club") }; // Trolin
        case 18: return new[] { // Animated Armour
            Always("Foot Plate"), Always("Leg Plate"), Always("Torso Plate"),
            Always("Sword"), Always("Armet"), Always("Sword") };
        case 24: return new[] { // Red Dragon
            Always("Dragon Steak"), Always("Dragon Steak"), Always("Dragon Steak"),
            Always("Dragon Steak"), Always("Dragon Steak"), Always("Dragon Steak"),
            Always("Dragon Steak"), Always("Dragon Steak"),
            Maybe("Dragon Steak"), Maybe("Dragon Steak") };
        default: return new Drop[0];
      }
    }

    // The items one dead monster leaves, each with its floor cell (0..3,
    // clockwise from north-west). CSBwin CreateAndDropObject: the monster's own
    // cell, but one time in four (always for a centred monster) a random one.
    public static List<KeyValuePair<string, int>> Roll(
        int monsterType, int monsterCell, int partyFacing, Func<int, int> random)
    {
      var result = new List<KeyValuePair<string, int>>();
      foreach (Drop drop in DropsOf(monsterType))
      {
        if (drop.Maybe && random(2) != 0) continue;
        int cell = monsterCell < 0 || random(4) == 0 ? random(4) : monsterCell;
        result.Add(new KeyValuePair<string, int>(drop.Item, cell));
      }
      // Owner 2026-12-29, differs from DOS: two screamer slices lie left and
      // right as the party sees the tile (near corners). partyFacing 0..3 = NESW.
      if (monsterType == 6 && result.Count == 2)
      {
        result[0] = new KeyValuePair<string, int>(result[0].Key, (partyFacing + 3) & 3);
        result[1] = new KeyValuePair<string, int>(result[1].Key, (partyFacing + 2) & 3);
      }
      return result;
    }
  }
}
