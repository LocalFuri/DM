using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-27: in the panel
// left of the game view, a class line's level and experience pulsate for a few
// seconds after that champion gains experience in the class.
public partial class ViewportLayoutEditor
{
  private const double SkillPulseSeconds = 10.0; // ten pulses of one second
  private const double SkillPulsesPerSecond = 1.0;
  private const int SkillPulseFirstChar = 8; // after the padded class name

  // "NAME|CLASS" -> editor time at which the pulse ends.
  private static readonly Dictionary<string, double> s_skillPulseEnds =
      new Dictionary<string, double>();
  private static readonly Dictionary<int, double> s_infoPanelPulseLines =
      new Dictionary<int, double>(); // panel line -> pulse end time
  private static double s_skillPulseNextFrame;

  // A new level pulses longer (LevelUpFrameSeconds, owner 2026-12-30). Later
  // experience must not cut a running pulse short, so the later end wins.
  private void StartSkillPulse(string heroName, string className,
      double seconds = SkillPulseSeconds)
  {
    string key = heroName + "|" + className;
    double end = EditorApplication.timeSinceStartup + seconds;
    if (s_skillPulseEnds.TryGetValue(key, out double running) && running > end)
      end = running;
    s_skillPulseEnds[key] = end;
    EditorApplication.update -= UpdateSkillPulse;
    EditorApplication.update += UpdateSkillPulse;
  }

  // Call just before the class line is added to the panel.
  private static void NoteSkillPulseLine(string heroName, string className)
  {
    if (s_skillPulseEnds.TryGetValue(heroName + "|" + className, out double end)
        && EditorApplication.timeSinceStartup < end)
      s_infoPanelPulseLines[s_infoPanelOverviewLines.Count] = end;
  }

  private static void DrawSkillPulse(
      Color32[] pixels, Dictionary<char, Color32[]> glyphs, int left, int top, int lineIndex)
  {
    if (!s_infoPanelPulseLines.TryGetValue(lineIndex, out double end)) return;
    string line = s_infoPanelOverviewLines[lineIndex];
    if (line.Length <= SkillPulseFirstChar) return;
    float phase = 0.5f + 0.5f * Mathf.Cos((float)(
        (end - EditorApplication.timeSinceStartup) * SkillPulsesPerSecond * 2.0 * System.Math.PI));
    Color32 dim = Color32.Lerp(new Color32(0, 0, 0, 255), s_infoPanelOverviewColors[lineIndex], 0.35f);
    DrawInfoPanelText(pixels, glyphs, left + SkillPulseFirstChar * ChampionSheetGlyphAdvance, top,
        line.Substring(SkillPulseFirstChar), Color32.Lerp(dim, new Color32(255, 255, 255, 255), phase));
  }

  private void UpdateSkillPulse()
  {
    double now = EditorApplication.timeSinceStartup;
    if (this == null)
    {
      EditorApplication.update -= UpdateSkillPulse;
      return;
    }
    if (now < s_skillPulseNextFrame) return;
    s_skillPulseNextFrame = now + 0.05;

    var ended = new List<string>();
    foreach (var pair in s_skillPulseEnds)
      if (now >= pair.Value) ended.Add(pair.Key);
    foreach (string key in ended) s_skillPulseEnds.Remove(key);

    // The last pass, with nothing left pulsating, restores the normal colours.
    UpdateInfoPanelSkillOverview();
    if (s_skillPulseEnds.Count == 0) EditorApplication.update -= UpdateSkillPulse;
    EditorApplication.QueuePlayerLoopUpdate();
    RepaintGameViews();
  }

  // TEMPORARY TEST (owner 2026-12-27): remove once the pulse has been checked.
  [MenuItem("Tools/Temp Test Tiggy Fighter", false, 124)]
  private static void TempTestTiggyFighterMenu() { TempTestTiggyLevel("FIGHTER"); }

  [MenuItem("Tools/Temp Test Tiggy Wizard", false, 124)]
  private static void TempTestTiggyWizardMenu() { TempTestTiggyLevel("WIZARD"); }

  private static void TempTestTiggyLevel(string className)
  {
    ViewportLayoutEditor window = FindOverviewSource();
    for (int slot = 0; window != null && slot < 4; slot++)
      if (window.GetResurrectedPartyChampion(slot)?.Name == "TIGGY")
      {
        // Exactly what the next level needs, so every run gains one.
        var hero = window.GetResurrectedPartyChampion(slot);
        int[] levels = className == "WIZARD" ? hero.Skills?.Wizard : hero.Skills?.Fighter;
        int earned = GetChampionEarnedClassExperience(hero.Name, className);
        int rank = DM.Champions.ChampionRules.SkillRank(levels, earned);
        if (rank >= 15)
        {
          EditorUtility.DisplayDialog("Temp Test", "Tiggy already has the highest " + className + " level.", "OK");
          return;
        }
        window.AwardChampionClassExperience(slot, className,
            (int)((500L << rank) - OverviewExperience(levels, earned)));
        window.RefreshOverviewSource();
        return;
      }
    EditorUtility.DisplayDialog("Temp Test", "Open ViewEdit with Tiggy in the party.", "OK");
  }
}
