using System;
using System.IO;
using System.Text;
using DM.Champions;

// Reads the champions of a DOS DMSAVE.DAT (read only). Used by
// Tools > Copy DOS to Unity.
namespace DM.Dos
{
  public sealed class DosChampion
  {
    public string Name;
    public readonly long[] Experience = new long[20];  // skills 0-3 classes, 4-19 hidden
    public readonly int[] Temporary = new int[20];
    public readonly int[] Current = new int[7];        // luck, str, dex, wis, vit, anti-magic, anti-fire
    public readonly int[] Maximum = new int[7];
    public int Health, MaximumHealth, Stamina, MaximumStamina, Mana, MaximumMana, Food, Water;

    // The party's light from spells (negative: darkness), without torches and
    // Illumulet. The same for all champions.
    public int MagicLight;
    public int PartyLevel; // dungeon level; the same for all champions
    public int PartyX, PartyY, PartyFacing;
    // Place in the party: 0 front left, 1 front right, 2 back right, 3 back left.
    public int Position;
    public bool Leader, SpellCaster; // the champion DOS has selected as such
    // DOS slots: 0 ready hand, 1 action hand, 2 head, 3 torso, 4 legs, 5 feet,
    // 6 pouch 2, 7-9 quiver 2-4, 10 neck, 11 pouch 1, 12 quiver 1, 13-29 backpack.
    // Null when the items could not be read.
    public DosItem[] Items;

    // CSBwin DetermineMastery without item bonuses.
    public int Mastery(int skill)
    {
      long experience = Experience[skill] + Temporary[skill];
      if (skill > 3)
      {
        int basic = (skill - 4) / 4;
        experience = (experience + Experience[basic] + Temporary[basic]) >> 1;
      }
      return ChampionRules.Mastery(experience);
    }
  }

  // One carried item of a DOS save.
  public sealed class DosItem
  {
    public string Name;
    public int Charges = -1;  // weapons; a torch's fuel. -1: none
    public bool Lit;          // torch
    public int PotionPower = -1;
    public int WaterServings = -1;
    public int Text = -1;     // scroll: number of its text in the dungeon
    public DosItem[] Contents; // chest: up to 8 items, in their order
  }

  // A door of the saved dungeon. State: 0 open, 4 closed, 5 destroyed.
  public struct DosDoor
  {
    public int Level, X, Y, State;
  }

  // One item lying in the saved dungeon. Type and Number are those of
  // DUNGEON.DAT; Cell is 0 north, 1 east, 2 south, 3 west.
  public struct DosWallTorch
  {
    public int Level, X, Y, Face; // face: 0 north, 1 east, 2 south, 3 west
    public bool Taken;
  }

  public struct DosFloorItem
  {
    public int Level, X, Y, Cell, Number;
    public string Type;
    public bool InWall;
    public DosItem Item; // charges, torch, potion and water state
  }

  // One creature group of the saved dungeon. Facing: 0 north, 1 east, 2 south,
  // 3 west. Cells: two bits per member, 255 is the centre of the square.
  public sealed class DosMonster
  {
    public int Level, X, Y, Type, Facing, Cells;
    public int[] Health; // one per living member
    public DosItem[] Carried; // what the group leaves when its last member dies
  }

  // Item names by the number DOS stores, and where the carried items are.
  // A wall side whose switches or lock DOS has changed since the dungeon began.
  public sealed class DosSwitch
  {
    public int Level, X, Y, Face; // face: 0 north, 1 east, 2 south, 3 west
    public bool Flipped; // another switch art is on top now (lever, button)
    public int[] UsedOrdinals; // wall art ordinals of used once-only switches and locks
  }

  // The open bit of a pit or teleporter square.
  public sealed class DosPit
  {
    public int Level, X, Y, OpenBit; // 0x08 open, 0 closed
  }

  public sealed class DosSwitches
  {
    public int Levels;
    public DosSwitch[] Walls;
    public DosPit[] Pits;
  }

  // A running effect of the DOS save. Function (CSBwin TIMER): 70 light, 71
  // invisibility, 72 champion shield, 73 see through walls, 74 party shield,
  // 75 poison, 77 spell shield, 78 fire shield, 79 magic footprints.
  public struct DosTimer
  {
    public int Function, Champion, Value; // Champion: for 72 and 75
    public long TicksLeft;
  }

  internal static class DosItems
  {
    private static readonly string[] Weapons = {
        "Eye Of Time (Full)", "Stormring (Full)", "Torch", "Flamitt (Full)",
        "Staff Of Claws (Full)", "Bolt Blade (Full)", "Fury (Full)", "The Firestaff", "Dagger",
        "Falchion", "Sword", "Rapier", "Sabre", "Samurai Sword", "Delta", "Diamond Edge",
        "Vorpal Blade", "The Inquisitor", "Axe", "Hardcleave", "Mace", "Mace Of Order",
        "Morningstar", "Club", "Stone Club", "Bow", "Crossbow", "Arrow", "Slayer", "Sling",
        "Rock", "Poison Dart", "Throwing Star", "Stick", "Staff", "Wand", "Teowand",
        "Yew Staff", "Staff Of Manar", "Snake Staff", "The Conduit", "Dragon Spit",
        "Sceptre Of Lyf", "Horn Of Fear", "Speedbow", "The Firestaff (Complete)"
    };
    private static readonly string[] Armour = {
        "Cape", "Cloak Of Night", "Barbarian Hide", "Sandals", "Leather Boots", "Robe (Body)",
        "Robe (Legs)", "Fine Robe (Body)", "Fine Robe (Legs)", "Kirtle", "Silk Shirt",
        "Tabard", "Gunna", "Elven Doublet", "Elven Huke", "Elven Boots", "Leather Jerkin",
        "Leather Pants", "Suede Boots", "Blue Pants", "Tunic", "Ghi", "Ghi Trousers",
        "Calista", "Crown Of Nerra", "Bezerker Helm", "Helmet", "Basinet", "Buckler",
        "Hide Shield", "Wooden Shield", "Small Shield", "Mail Aketon", "Leg Mail",
        "Mithral Aketon", "Mithral Mail", "Casque'n Coif", "Hosen", "Armet", "Torso Plate",
        "Leg Plate", "Foot Plate", "Large Shield", "Helm Of Lyte", "Plate Of Lyte",
        "Poleyn Of Lyte", "Greave Of Lyte", "Shield Of Lyte", "Helm Of Darc", "Plate Of Darc",
        "Poleyn Of Darc", "Greave Of Darc", "Shield Of Darc", "Dexhelm", "Flamebain",
        "Powertowers", "Boots Of Speed", "Halter"
    };
    private static readonly string[] Potions = {
        "Mon Potion", "Um Potion", "Des Potion", "Ven Potion", "Sar Potion", "Zo Potion",
        "Ros Potion", "Ku Potion", "Dane Potion", "Neta Potion", "Bro Potion", "Ma Potion",
        "Ya Potion", "Ee Potion", "Vi Potion", "Water Flask", "Kath Bomb", "Pew Bomb",
        "Ra Bomb", "Ful Bomb", "Empty Flask"
    };
    private static readonly string[] Junk = {
        "Compass", "Waterskin", "Jewel Symal", "Illumulet", "Ashes", "Bones", "Copper Coin",
        "Silver Coin", "Gold Coin", "Iron Key", "Key of B", "Solid Key", "Square Key",
        "Tourquoise Key", "Cross Key", "Onyx Key", "Skeleton Key", "Gold Key", "Winged Key",
        "Topaz Key", "Sapphire Key", "Emerald Key", "Ruby Key", "Ra Key", "Master Key",
        "Boulder", "Blue Gem", "Orange Gem", "Green Gem", "Apple", "Corn", "Bread", "Cheese",
        "Screamer Slice", "Worm Round", "Drumstick", "Dragon Steak", "Gem Of Ages",
        "Ekkhard Cross", "Moonstone", "The Hellion", "Pendant Feral", "Magical Box (Blue)",
        "Magical Box (Green)", "Mirror Of Dawn", "Rope", "Rabbit's Foot", "Corbamite",
        "Choker", "Lock Picks", "Magnifier", "Zokathra Spell", "Bones"
    };
    // Bytes of one record in each of the 16 object lists of the dungeon.
    private static readonly int[] RecordBytes = { 4, 6, 4, 8, 16, 4, 4, 4, 4, 8, 4, 0, 0, 0, 8, 4 };

    private static int Word(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

    // The dungeon closes the save, followed by the sum of its bytes. It starts
    // where that sum matches and its own sizes end exactly at the end of the file.
    // lists[t] = where list t starts, counts[t] = its records. False: not found.
    public static bool TryFindLists(byte[] file, int from, int[] lists, int[] counts,
        out int dungeon)
    {
      dungeon = 0;
      int end = file.Length - 2, stored = Word(file, end), sum = 0;
      for (int start = end - 1; start >= from; --start)
      {
        sum = (sum + file[start]) & 0xffff;
        if (sum != stored || start + 44 > end) continue;
        int levels = file[start + 4];
        int at = start + 44;
        if (levels == 0 || at + 16 * levels > end) continue;
        int columns = 0;
        for (int level = 0; level < levels; level++)
          columns += ((Word(file, at + 16 * level + 8) >> 6) & 31) + 1;
        at += 16 * levels + 2 * columns
            + 2 * Word(file, start + 10) + 2 * Word(file, start + 6);
        for (int t = 0; t < 16; t++)
        {
          lists[t] = at;
          counts[t] = Word(file, start + 12 + 2 * t);
          at += RecordBytes[t] * counts[t];
        }
        if (at + Word(file, start + 2) == end)
        {
          dungeon = start;
          return true;
        }
      }
      return false;
    }

    // Null for an empty slot.
    public static DosItem Read(byte[] file, int[] lists, int[] counts, int reference)
    {
      if (reference >= 0xff80) return null;
      int type = (reference >> 10) & 15, index = reference & 1023;
      if (type < 5 || type > 10 || index >= counts[type])
        throw new InvalidDataException("Unknown item in the DOS save: " + reference.ToString("X4"));
      int value = Word(file, lists[type] + RecordBytes[type] * index + 2);
      int number = value & 127;
      switch (type)
      {
        case 5:
          return new DosItem { Name = Name(Weapons, number), Charges = (value >> 10) & 15,
              Lit = (value & 0x8000) != 0 };
        case 6: return new DosItem { Name = Name(Armour, number) };
        case 7: return new DosItem { Name = "Scroll", Text = value & 1023 };
        case 8:
          return new DosItem { Name = Name(Potions, (value >> 8) & 127), PotionPower = value & 255 };
        case 9:
          // The chest's second word starts its list; each item's first word is
          // the next one. CSBwin ShowChestContents shows 8 places.
          var contents = new System.Collections.Generic.List<DosItem>();
          for (int next = value; next < 0xff80 && contents.Count < 8; )
          {
            int inside = (next >> 10) & 15, at = next & 1023;
            if (inside == 9) throw new InvalidDataException("A chest inside a chest in the DOS save.");
            contents.Add(Read(file, lists, counts, next));
            next = Word(file, lists[inside] + RecordBytes[inside] * at);
          }
          return new DosItem { Name = "Chest", Contents = contents.ToArray() };
        default:
          return new DosItem { Name = Name(Junk, number),
              WaterServings = Name(Junk, number) == "Waterskin" ? (value >> 14) & 3 : -1 };
      }
    }

    private static string Name(string[] names, int number) =>
        number < names.Length ? names[number]
        : throw new InvalidDataException("Unknown item number in the DOS save: " + number);
  }

  public static class DosSave
  {
    private const int RecordSize = 319, ChampionBytes = 1404;

    // Every door of the saved dungeon. The map squares close the file.
    public static DosDoor[] ReadDoors(string path)
    {
      byte[] file = ReadAll(path);
      int[] lists = new int[16], counts = new int[16];
      if (file.Length < 640 || !DosItems.TryFindLists(file, 640, lists, counts, out int dungeon))
        throw new InvalidDataException("No dungeon found in the DOS save.");
      var doors = new System.Collections.Generic.List<DosDoor>();
      int levels = file[dungeon + 4];
      int squares = file.Length - 2 - Word(file, dungeon + 2);
      for (int level = 0; level < levels; level++)
      {
        int map = dungeon + 44 + 16 * level;
        int columns = ((Word(file, map + 8) >> 6) & 31) + 1;
        int rows = ((Word(file, map + 8) >> 11) & 31) + 1;
        for (int x = 0; x < columns; x++)
          for (int y = 0; y < rows; y++)
          {
            // Column by column; type in the top three bits, 4 is a door.
            int square = file[squares + Word(file, map) + x * rows + y];
            if (square >> 5 == 4)
              doors.Add(new DosDoor { Level = level, X = x, Y = y, State = square & 7 });
          }
      }
      return doors.ToArray();
    }

    // Every item lying on a square of the saved dungeon, bottom of a pile first.
    // What champions and creatures carry and what is in a chest is not listed.
    public static DosFloorItem[] ReadFloorItems(string path) => ReadSquareItems(path, 640);

    // Owner 2027-01-02: torch holders. Every wall side that has a torch in the
    // starting dungeon (DATA\DUNGEON.DAT beside the save, read only), and
    // whether the save still has one there.
    public static DosWallTorch[] ReadWallTorches(string savePath)
    {
      string dungeonPath = Path.Combine(Path.GetDirectoryName(savePath), "DATA", "DUNGEON.DAT");
      bool Torch(DosFloorItem item) => item.InWall && item.Item != null && item.Item.Name == "Torch";
      var now = new System.Collections.Generic.HashSet<(int, int, int, int)>();
      foreach (DosFloorItem item in ReadSquareItems(savePath, 640))
        if (Torch(item)) now.Add((item.Level, item.X, item.Y, item.Cell));
      var sides = new System.Collections.Generic.List<DosWallTorch>();
      foreach (DosFloorItem item in ReadSquareItems(dungeonPath, 0))
        if (Torch(item))
          sides.Add(new DosWallTorch {
            Level = item.Level, X = item.X, Y = item.Y, Face = item.Cell,
            Taken = !now.Contains((item.Level, item.X, item.Y, item.Cell))
          });
      return sides.ToArray();
    }

    // from: where the search for the dungeon may start; 640 in a save game.
    private static DosFloorItem[] ReadSquareItems(string path, int from)
    {
      byte[] file = ReadAll(path);
      int[] lists = new int[16], counts = new int[16];
      if (file.Length < 640 || !DosItems.TryFindLists(file, from, lists, counts, out int dungeon))
        throw new InvalidDataException("No dungeon found in the DOS file.");
      string[] types = { "Weapon", "Armour", "Scroll", "Potion", "Container", "Junk" };
      // Bytes of one record in each object list, as in DosItems.
      int[] recordBytes = { 4, 6, 4, 8, 16, 4, 4, 4, 4, 8, 4, 0, 0, 0, 8, 4 };
      int levels = file[dungeon + 4];
      int squares = file.Length - 2 - Word(file, dungeon + 2);
      int columnTable = dungeon + 44 + 16 * levels;
      int allColumns = 0;
      for (int level = 0; level < levels; level++)
        allColumns += ((Word(file, dungeon + 44 + 16 * level + 8) >> 6) & 31) + 1;
      // For each square with objects: the first of them.
      int firstThings = columnTable + 2 * allColumns;

      var found = new System.Collections.Generic.List<DosFloorItem>();
      int column = 0;
      for (int level = 0; level < levels; level++)
      {
        int map = dungeon + 44 + 16 * level;
        int columns = ((Word(file, map + 8) >> 6) & 31) + 1;
        int rows = ((Word(file, map + 8) >> 11) & 31) + 1;
        for (int x = 0; x < columns; x++, column++)
        {
          int next = Word(file, columnTable + 2 * column);
          for (int y = 0; y < rows; y++)
          {
            int square = file[squares + Word(file, map) + x * rows + y];
            if ((square & 0x10) == 0) continue;
            int reference = Word(file, firstThings + 2 * next++);
            for (int guard = 0; reference < 0xfffe && guard < 1000; guard++)
            {
              int type = (reference >> 10) & 15, index = reference & 1023;
              if (recordBytes[type] == 0 || index >= counts[type])
                throw new InvalidDataException("Unknown object in the DOS save: "
                    + reference.ToString("X4"));
              int record = lists[type] + recordBytes[type] * index;
              if (type >= 5 && type <= 10)
              {
                int value = Word(file, record + 2);
                int number = type == 7 || type == 9 ? 0
                    : type == 8 ? (value >> 8) & 127 : value & 127;
                found.Add(new DosFloorItem {
                  Level = level, X = x, Y = y, Cell = reference >> 14,
                  Type = types[type - 5], Number = number, InWall = square >> 5 == 0,
                  Item = DosItems.Read(file, lists, counts, reference & 0x3fff)
                });
              }
              reference = Word(file, record);
            }
          }
        }
      }
      return found.ToArray();
    }

    // Every creature group of the saved dungeon. On the party's level the game
    // keeps positions and facings in its table of active groups, which follows
    // the 128-byte block (CSBwin ITEM16, 16 bytes each).
    public static DosMonster[] ReadMonsters(string path)
    {
      byte[] file = ReadAll(path);
      int[] lists = new int[16], counts = new int[16];
      if (file.Length < 640 || !DosItems.TryFindLists(file, 640, lists, counts, out int dungeon))
        throw new InvalidDataException("No dungeon found in the DOS save.");
      byte[] header = Unscramble(file, 256, 256, Word(file, 20), null);
      byte[] block = Unscramble(file, 512, 128, Word(header, 54), Word(header, 86));
      int activeCount = Word(block, 46), partyLevel = Word(block, 18);
      byte[] active = Unscramble(file, 640, 16 * activeCount, Word(header, 56), Word(header, 88));

      int levels = file[dungeon + 4];
      int squares = file.Length - 2 - Word(file, dungeon + 2);
      int columnTable = dungeon + 44 + 16 * levels;
      int allColumns = 0;
      for (int level = 0; level < levels; level++)
        allColumns += ((Word(file, dungeon + 44 + 16 * level + 8) >> 6) & 31) + 1;
      int firstThings = columnTable + 2 * allColumns;
      int[] recordBytes = { 4, 6, 4, 8, 16, 4, 4, 4, 4, 8, 4, 0, 0, 0, 8, 4 };

      var found = new System.Collections.Generic.List<DosMonster>();
      int column = 0;
      for (int level = 0; level < levels; level++)
      {
        int map = dungeon + 44 + 16 * level;
        int columns = ((Word(file, map + 8) >> 6) & 31) + 1;
        int rows = ((Word(file, map + 8) >> 11) & 31) + 1;
        for (int x = 0; x < columns; x++, column++)
        {
          int next = Word(file, columnTable + 2 * column);
          for (int y = 0; y < rows; y++)
          {
            if ((file[squares + Word(file, map) + x * rows + y] & 0x10) == 0) continue;
            int reference = Word(file, firstThings + 2 * next++);
            for (int guard = 0; reference < 0xfffe && guard < 1000; guard++)
            {
              int type = (reference >> 10) & 15, index = reference & 1023;
              if (recordBytes[type] == 0 || index >= counts[type])
                throw new InvalidDataException("Unknown object in the DOS save: "
                    + reference.ToString("X4"));
              int record = lists[type] + recordBytes[type] * index;
              if (type == 4)
              {
                int flags = Word(file, record + 14);
                var monster = new DosMonster {
                  Level = level, X = x, Y = y, Type = file[record + 4] & 31,
                  Cells = file[record + 5], Facing = (flags >> 8) & 3,
                  Health = new int[((flags >> 5) & 3) + 1]
                };
                if (level == partyLevel)
                {
                  int entry = 16 * file[record + 5];
                  if (file[record + 5] >= activeCount || Word(active, entry) != index)
                    throw new InvalidDataException("Active creature group not found in the DOS save.");
                  monster.Facing = active[entry + 2] & 3; // the first member's
                  monster.Cells = active[entry + 3];
                }
                for (int member = 0; member < monster.Health.Length; member++)
                  monster.Health[member] = Word(file, record + 6 + 2 * member);
                // The group's second word starts the list of what it carries.
                var carried = new System.Collections.Generic.List<DosItem>();
                int item = Word(file, record + 2);
                for (int n = 0; item < 0xfffe && n < 30; n++)
                {
                  int itemType = (item >> 10) & 15, at = item & 1023;
                  if (recordBytes[itemType] == 0 || at >= counts[itemType])
                    throw new InvalidDataException("Unknown creature item in the DOS save.");
                  if (itemType >= 5 && itemType <= 10)
                    carried.Add(DosItems.Read(file, lists, counts, item & 0x3fff));
                  item = Word(file, lists[itemType] + recordBytes[itemType] * at);
                }
                monster.Carried = carried.ToArray();
                found.Add(monster);
              }
              reference = Word(file, record);
            }
          }
        }
      }
      return found.ToArray();
    }

    // Owner 2027-01-02: switches, levers and used locks. The save is compared
    // with the starting dungeon (DATA\DUNGEON.DAT beside it, read only). DOS
    // sets the type of a used once-only actuator to 0 (CSBwin Timer.cpp) and
    // turns a switch by reordering the actuators of the wall side.
    public static DosSwitches ReadSwitches(string savePath)
    {
      string dungeonPath = Path.Combine(Path.GetDirectoryName(savePath), "DATA", "DUNGEON.DAT");
      var pits = new System.Collections.Generic.List<DosPit>();
      var now = ReadWallActuators(ReadAll(savePath), 640, pits, out int levels);
      var start = ReadWallActuators(ReadAll(dungeonPath), 0, null, out int startLevels);
      if (levels != startLevels)
        throw new InvalidDataException("DUNGEON.DAT is not the dungeon of the DOS save.");

      var walls = new System.Collections.Generic.List<DosSwitch>();
      foreach (var side in start)
      {
        if (!now.TryGetValue(side.Key, out var current) || current.Count == 0) continue;
        var used = new System.Collections.Generic.List<int>();
        foreach (var before in side.Value)
        {
          // 127 is a champion mirror; champions are copied on their own.
          if (before.type == 0 || before.type == 127) continue;
          foreach (var after in current)
            if (after.index == before.index && after.type == 0) used.Add(before.ordinal);
        }
        bool flipped = current[current.Count - 1].index != side.Value[side.Value.Count - 1].index;
        if (!flipped && used.Count == 0) continue;
        walls.Add(new DosSwitch {
          Level = side.Key.level, X = side.Key.x, Y = side.Key.y, Face = side.Key.face,
          Flipped = flipped, UsedOrdinals = used.ToArray()
        });
      }
      return new DosSwitches { Levels = levels, Walls = walls.ToArray(), Pits = pits.ToArray() };
    }

    // The actuators on each wall side in their list order; also every pit.
    private static System.Collections.Generic.Dictionary<(int level, int x, int y, int face),
        System.Collections.Generic.List<(int index, int type, int ordinal)>> ReadWallActuators(
        byte[] file, int from, System.Collections.Generic.List<DosPit> pits, out int levels)
    {
      int[] lists = new int[16], counts = new int[16];
      if (file.Length < 640 || !DosItems.TryFindLists(file, from, lists, counts, out int dungeon))
        throw new InvalidDataException("No dungeon found in the DOS file.");
      int[] recordBytes = { 4, 6, 4, 8, 16, 4, 4, 4, 4, 8, 4, 0, 0, 0, 8, 4 };
      var sides = new System.Collections.Generic.Dictionary<(int, int, int, int),
          System.Collections.Generic.List<(int, int, int)>>();
      levels = file[dungeon + 4];
      int squares = file.Length - 2 - Word(file, dungeon + 2);
      int columnTable = dungeon + 44 + 16 * levels;
      int allColumns = 0;
      for (int level = 0; level < levels; level++)
        allColumns += ((Word(file, dungeon + 44 + 16 * level + 8) >> 6) & 31) + 1;
      int firstThings = columnTable + 2 * allColumns;

      int column = 0;
      for (int level = 0; level < levels; level++)
      {
        int map = dungeon + 44 + 16 * level;
        int columns = ((Word(file, map + 8) >> 6) & 31) + 1;
        int rows = ((Word(file, map + 8) >> 11) & 31) + 1;
        for (int x = 0; x < columns; x++, column++)
        {
          int next = Word(file, columnTable + 2 * column);
          for (int y = 0; y < rows; y++)
          {
            int square = file[squares + Word(file, map) + x * rows + y];
            if (square >> 5 == 2 || square >> 5 == 5) // pit or teleporter
              pits?.Add(new DosPit { Level = level, X = x, Y = y, OpenBit = square & 8 });
            if ((square & 0x10) == 0) continue;
            int reference = Word(file, firstThings + 2 * next++);
            for (int guard = 0; reference < 0xfffe && guard < 1000; guard++)
            {
              int type = (reference >> 10) & 15, index = reference & 1023;
              if (recordBytes[type] == 0 || index >= counts[type])
                throw new InvalidDataException("Unknown object in the DOS file: "
                    + reference.ToString("X4"));
              int record = lists[type] + recordBytes[type] * index;
              if (type == 3 && square >> 5 == 0)
              {
                var key = (level, x, y, reference >> 14);
                if (!sides.TryGetValue(key, out var side))
                  sides.Add(key, side = new System.Collections.Generic.List<(int, int, int)>());
                side.Add((index, Word(file, record + 2) & 127, Word(file, record + 4) >> 12));
              }
              reference = Word(file, record);
            }
          }
        }
      }
      return sides;
    }

    // The running timers 70-79. The timer list and its order list follow the
    // champion data (CSBwin SaveGame.cpp), 10 bytes per timer.
    public static DosTimer[] ReadTimers(string path)
    {
      byte[] file = ReadAll(path);
      if (file.Length < 640) throw new InvalidDataException("Not a DOS save game: too short.");
      byte[] header = Unscramble(file, 256, 256, Word(file, 20), null);
      byte[] block = Unscramble(file, 512, 128, Word(header, 54), Word(header, 86));
      long time = BitConverter.ToInt32(block, 0) & 0xffffff;
      int running = Word(block, 24), maximum = Word(block, 28);
      int at = 640 + 16 * Word(block, 46) + ChampionBytes;
      byte[] timers = Unscramble(file, at, 10 * maximum, Word(header, 60), Word(header, 92));
      byte[] order = Unscramble(file, at + 10 * maximum, 2 * maximum,
          Word(header, 62), Word(header, 94));

      var found = new System.Collections.Generic.List<DosTimer>();
      for (int i = 0; i < running && i < maximum; i++)
      {
        int index = Word(order, 2 * i);
        if (index >= maximum) throw new InvalidDataException("Unknown timer in the DOS save.");
        int record = 10 * index;
        int function = timers[record + 4];
        if (function < 70 || function > 79) continue;
        found.Add(new DosTimer {
          Function = function,
          Champion = timers[record + 5],
          Value = (short)Word(timers, record + 6),
          TicksLeft = Math.Max(0,
              (BitConverter.ToInt32(timers, record) & 0xffffff) - time)
        });
      }
      return found.ToArray();
    }

    // The game may still have the file open.
    private static byte[] ReadAll(string path)
    {
      using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
      using (var copy = new MemoryStream())
      {
        stream.CopyTo(copy);
        return copy.ToArray();
      }
    }

    public static DosChampion[] Read(string path)
    {
      byte[] file = ReadAll(path);
      if (file.Length < 640) throw new InvalidDataException("Not a DOS save game: too short.");

      byte[] header = Unscramble(file, 256, 256, Word(file, 20), null);
      byte[] block = Unscramble(file, 512, 128, Word(header, 54), Word(header, 86));
      byte[] data = Unscramble(file, 640 + 16 * Word(block, 46), ChampionBytes,
          Word(header, 58), Word(header, 90));

      var champions = new DosChampion[Math.Min((int)Word(block, 10), 4)];
      int[] lists = new int[16], counts = new int[16];
      bool hasItems = DosItems.TryFindLists(file,
          640 + 16 * Word(block, 46) + ChampionBytes, lists, counts, out _);
      for (int i = 0; i < champions.Length; i++)
      {
        int at = i * RecordSize;
        var champion = new DosChampion
        {
          Name = Encoding.ASCII.GetString(data, at, 8).Split('\0')[0].Trim(),
          Health = Word(data, at + 52),
          MaximumHealth = Word(data, at + 54),
          Stamina = Word(data, at + 56) / 10,
          MaximumStamina = Word(data, at + 58) / 10,
          Mana = Word(data, at + 60),
          MaximumMana = Word(data, at + 62),
          Food = (short)Word(data, at + 66),
          Water = (short)Word(data, at + 68)
        };
        // Attributes: maximum, current, minimum.
        for (int k = 0; k < 7; k++)
        {
          champion.Maximum[k] = data[at + 70 + 3 * k];
          champion.Current[k] = data[at + 71 + 3 * k];
        }
        // 20 skills of 6 bytes: temporary (2), experience (4).
        for (int skill = 0; skill < 20; skill++)
        {
          champion.Temporary[skill] = (short)Word(data, at + 91 + 6 * skill);
          champion.Experience[skill] = BitConverter.ToInt32(data, at + 93 + 6 * skill);
        }
        // The first word after the four champion records (CSBwin A4-13282).
        champion.PartyLevel = Word(block, 18);
        champion.Leader = (short)Word(block, 20) == i;
        champion.SpellCaster = (short)Word(block, 22) == i;
        champion.PartyX = Word(block, 12);
        champion.PartyY = Word(block, 14);
        champion.PartyFacing = Word(block, 16) & 3; // 0 north, 1 east, 2 south, 3 west
        champion.MagicLight = (short)Word(data, 4 * RecordSize);
        // Map directions in DOS; kept relative to where the party faces.
        champion.Position = (data[at + 29] - Word(block, 16) + 4) & 3;
        if (hasItems)
        {
          champion.Items = new DosItem[30];
          for (int slot = 0; slot < 30; slot++)
            champion.Items[slot] = DosItems.Read(file, lists, counts,
                Word(data, at + 211 + 2 * slot));
        }
        champions[i] = champion;
      }
      return champions;
    }

    private static int Word(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

    private static byte[] Unscramble(byte[] file, int offset, int size, int key, int? checksum)
    {
      if (offset + size > file.Length) throw new InvalidDataException("Not a DOS save game: too short.");
      var plain = new byte[size];
      int words = size / 2;
      int sum = key;
      for (int i = 0; i < words; i++)
      {
        int cipher = Word(file, offset + i * 2);
        int value = cipher ^ key;
        plain[i * 2] = (byte)value;
        plain[i * 2 + 1] = (byte)(value >> 8);
        sum = (sum + cipher + value) & 0xffff;
        key = (key + words - i) & 0xffff;
      }
      if (checksum.HasValue && sum != checksum.Value)
        throw new InvalidDataException("Not a readable DOS save game (checksum).");
      return plain;
    }
  }
}
