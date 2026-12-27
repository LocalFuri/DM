using System;
using System.IO;
using System.Text;
using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Tools > Import DOS Save
// (owner request 2026-12-27): copies the party's class and hidden-skill
// experience from a DOS DMSAVE.DAT, for step-by-step comparison. Nothing else
// is changed. DOS temporary experience is not modelled here, so not imported.
public partial class ViewportLayoutEditor
{
  private const string DosSaveFolderKey = "ViewportLayoutEditor.DosSaveFolder";

  [MenuItem("Tools/Import DOS Save", false, 110)]
  private static void ImportDosSaveMenu()
  {
    ViewportLayoutEditor window = FindOverviewSource();
    if (window == null)
    {
      EditorUtility.DisplayDialog("Import DOS Save", "Open ViewEdit first.", "OK");
      return;
    }
    string path = EditorUtility.OpenFilePanel("DOS save game",
        EditorPrefs.GetString(DosSaveFolderKey, string.Empty), "DAT");
    if (string.IsNullOrEmpty(path)) return;
    EditorPrefs.SetString(DosSaveFolderKey, Path.GetDirectoryName(path));
    try
    {
      window.ImportDosSaveExperience(path);
    }
    catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
    {
      EditorUtility.DisplayDialog("Import DOS Save", exception.Message, "OK");
    }
  }

  // PC save: 512-byte header (second half scrambled), a 128-byte block, the
  // 16-byte items, then four champion records of 319 bytes and 128 more bytes.
  private void ImportDosSaveExperience(string path)
  {
    const int recordSize = 319, championBytes = 1404;
    byte[] file = File.ReadAllBytes(path);
    if (file.Length < 640) throw new InvalidDataException("Not a DOS save game: too short.");
    int Word(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

    // Returns null when the checksum does not match.
    byte[] Unscramble(int offset, int size, int key, int? checksum)
    {
      if (offset + size > file.Length) return null;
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
      return checksum.HasValue && sum != checksum.Value ? null : plain;
    }

    // header[n] is file byte 256 + n.
    byte[] header = Unscramble(256, 256, Word(file, 20), null);
    byte[] block = Unscramble(512, 128, Word(header, 310 - 256), Word(header, 342 - 256));
    if (block == null) throw new InvalidDataException("Not a readable DOS save game (checksum).");
    byte[] champions = Unscramble(640 + 16 * Word(block, 46), championBytes,
        Word(header, 314 - 256), Word(header, 346 - 256));
    if (champions == null) throw new InvalidDataException("The champion data fails its checksum.");

    SaveOverviewRestorePoint(); // Champion Overview > Restore Last undoes the import.
    previewRaisedSkills = false;
    previewWizardLevel = -1;
    var done = new StringBuilder();
    var missing = new StringBuilder();
    int partySize = Mathf.Clamp(Word(block, 10), 0, 4);
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      int record = -1;
      for (int i = 0; i < partySize; i++)
      {
        string name = Encoding.ASCII.GetString(champions, i * recordSize, 8).Split('\0')[0].Trim();
        if (string.Equals(name, hero.Name, StringComparison.OrdinalIgnoreCase)) record = i;
      }
      if (record < 0)
      {
        missing.Append(' ').Append(hero.Name);
        continue;
      }
      // 20 skills of 6 bytes from byte 91: temporary (2), experience (4).
      int Experience(int skill) =>
          BitConverter.ToInt32(champions, record * recordSize + 93 + skill * 6);

      // Stored values are what was earned on top of the starting skills.
      for (int i = 0; i < 4; i++)
      {
        int[] levels = GetHiddenSkillLevels(hero, i);
        EditorPrefs.SetInt(ChampionClassExperienceKey(hero.Name, OverviewClasses[i]),
            (int)(Experience(i) - OverviewExperience(levels, 0)));
        for (int sub = 0; sub < 4; sub++)
        {
          int skill = 4 + i * 4 + sub;
          long start = levels != null && sub < levels.Length
              ? ChampionRules.HiddenLevelExperience(levels[sub]) : 0;
          EditorPrefs.SetInt(ChampionSkillExperienceKey(hero.Name, skill),
              (int)(Experience(skill) - start));
        }
      }
      done.Append(' ').Append(hero.Name);
    }
    string message = "DOS EXPERIENCE IMPORTED:" + (done.Length > 0 ? done.ToString() : " NOBODY");
    if (missing.Length > 0) message += "   NOT IN SAVE:" + missing;
    ShowInfo(message);
    RefreshOverviewSource();
  }
}
