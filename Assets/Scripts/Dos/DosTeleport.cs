using System;
using System.IO;

// Moves the party in a DOS DMSAVE.DAT to another square of its level (owner
// 2027-01-02). The only code that writes a DOS file. The save as it was is
// first copied beside it. Facing is kept: DOS stores the champions' places
// with it. Pressure plates are not run.
namespace DM.Dos
{
  public static class DosTeleport
  {
    public const string BackupName = "DMSAVE before teleport.DAT";

    // Throws when the save cannot be read or the square is not free floor.
    public static void MoveParty(string path, int level, int x, int y)
    {
      byte[] file = File.ReadAllBytes(path);
      if (file.Length < 640) throw new InvalidDataException("Not a DOS save game: too short.");

      // Header: its second half is scrambled; the last word of the first half
      // checks it (CSBwin ScrambleAndWrite).
      int headerKey = Word(file, 20);
      byte[] header = Decode(file, 256, 256, headerKey, out _);
      if (Word(file, 254) != HeaderCheck(file, header))
        throw new InvalidDataException("The save header fails its checksum.");
      int blockKey = Word(header, 54);
      byte[] block = Decode(file, 512, 128, blockKey, out int blockSum);
      if (blockSum != Word(header, 86))
        throw new InvalidDataException("The save fails its checksum.");

      if (Word(block, 18) != level)
        throw new InvalidDataException("The DOS party is on level " + Word(block, 18)
            + ". Only a square of that level is possible.");
      CheckSquare(path, file, level, x, y);

      SetWord(block, 12, x);
      SetWord(block, 14, y);
      SetWord(header, 86, Encode(file, 512, block, blockKey));
      SetWord(file, 254, HeaderCheck(file, header));
      Encode(file, 256, header, headerKey);

      File.Copy(path, Path.Combine(Path.GetDirectoryName(path), BackupName), true);
      File.WriteAllBytes(path, file);
    }

    private static void CheckSquare(string path, byte[] file, int level, int x, int y)
    {
      int[] lists = new int[16], counts = new int[16];
      if (!DosItems.TryFindLists(file, 640, lists, counts, out int dungeon))
        throw new InvalidDataException("No dungeon found in the DOS save.");
      int map = dungeon + 44 + 16 * level;
      int columns = ((Word(file, map + 8) >> 6) & 31) + 1;
      int rows = ((Word(file, map + 8) >> 11) & 31) + 1;
      if (x < 0 || y < 0 || x >= columns || y >= rows)
        throw new InvalidDataException("That square is outside the level.");
      int squares = file.Length - 2 - Word(file, dungeon + 2);
      int square = file[squares + Word(file, map) + x * rows + y];
      // Type 1 is floor; type 4 a door, state 0 open.
      if (square >> 5 != 1 && !(square >> 5 == 4 && (square & 7) == 0))
        throw new InvalidDataException("Only a floor square or an open door is possible.");
      foreach (DosMonster monster in DosSave.ReadMonsters(path))
        if (monster.Level == level && monster.X == x && monster.Y == y)
          throw new InvalidDataException("Creatures stand on that square in DOS.");
    }

    private static int Word(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

    private static void SetWord(byte[] data, int offset, int value)
    {
      data[offset] = (byte)value;
      data[offset + 1] = (byte)(value >> 8);
    }

    private static byte[] Decode(byte[] file, int offset, int size, int key, out int sum)
    {
      var plain = new byte[size];
      int words = size / 2;
      sum = key;
      for (int i = 0; i < words; i++)
      {
        int cipher = Word(file, offset + i * 2);
        int value = cipher ^ key;
        SetWord(plain, i * 2, value);
        sum = (sum + cipher + value) & 0xffff;
        key = (key + words - i) & 0xffff;
      }
      return plain;
    }

    // Writes the scrambled bytes into the file and returns their checksum.
    private static int Encode(byte[] file, int offset, byte[] plain, int key)
    {
      int words = plain.Length / 2;
      int sum = key;
      for (int i = 0; i < words; i++)
      {
        int value = Word(plain, i * 2);
        int cipher = value ^ key;
        SetWord(file, offset + i * 2, cipher);
        sum = (sum + cipher + value) & 0xffff;
        key = (key + words - i) & 0xffff;
      }
      return sum;
    }

    private static int HeaderCheck(byte[] file, byte[] header)
    {
      int sum = 0;
      for (int i = 0; i < 256; i += 2) sum = (sum + Word(header, i)) & 0xffff;
      int mix = 0, at = 0;
      for (int group = 0; group < 32; group++)
      {
        mix = (mix + Word(file, at)) & 0xffff;
        mix ^= Word(file, at + 2);
        mix = (mix - Word(file, at + 4)) & 0xffff;
        at += 6;
        if (group == 31) break;
        mix ^= Word(file, at);
        at += 2;
      }
      return sum ^ mix;
    }
  }
}
