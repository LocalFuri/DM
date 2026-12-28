using System;
using System.IO;
using System.Text;
using DM.Champions;

// Reads the champions of a DOS DMSAVE.DAT (read only). Used by Tools > Dos Ref.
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

  public static class DosSave
  {
    private const int RecordSize = 319, ChampionBytes = 1404;

    public static DosChampion[] Read(string path)
    {
      byte[] file;
      // The game may still have the file open.
      using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
      using (var copy = new MemoryStream())
      {
        stream.CopyTo(copy);
        file = copy.ToArray();
      }
      if (file.Length < 640) throw new InvalidDataException("Not a DOS save game: too short.");

      byte[] header = Unscramble(file, 256, 256, Word(file, 20), null);
      byte[] block = Unscramble(file, 512, 128, Word(header, 54), Word(header, 86));
      byte[] data = Unscramble(file, 640 + 16 * Word(block, 46), ChampionBytes,
          Word(header, 58), Word(header, 90));

      var champions = new DosChampion[Math.Min((int)Word(block, 10), 4)];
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
