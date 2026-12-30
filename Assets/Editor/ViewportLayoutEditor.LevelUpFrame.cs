using System.Collections.Generic;
using DM.Heroes;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-30: after a new
// Fighter, Ninja, Wizard or Priest level, the frame around the eye on that
// champion's sheet shows for 60 seconds. Not in DOS. Game time, so a frozen
// game does not use up the 60 seconds. Not stored over a script reload.
public partial class ViewportLayoutEditor
{
  private const double LevelUpFrameSeconds = 60.0;

  // Champion name -> game time at which the frame ends, and its colour.
  private static readonly Dictionary<string, (double end, Color32 color)> s_levelUpFrames =
      new Dictionary<string, (double, Color32)>();
  private static bool s_levelUpFramesChanged;
  private static double s_levelUpNextFrame;

  // Champion name -> the sheet values before the level, shown as "old" next to
  // the new ones for the same time (owner 2026-12-30). Order: strength,
  // dexterity, wisdom, vitality, anti-magic, anti-fire.
  private static readonly Dictionary<string, (double end, int[] values)> s_levelUpOldValues =
      new Dictionary<string, (double, int[])>();

  // Call before the gains are stored. A second level while the first is still
  // shown keeps the older values.
  private static void NoteLevelUpOldValues(HeroDefinition hero)
  {
    string key = NormalizeChampionAssetKey(hero.Name);
    int[] values = s_levelUpOldValues.TryGetValue(key, out var running) && GameTime < running.end
        ? running.values
        : new[]
        {
          GetChampionBaseAttribute(hero, PreviewAttribute.Strength),
          GetChampionBaseAttribute(hero, PreviewAttribute.Dexterity),
          GetChampionBaseAttribute(hero, PreviewAttribute.Wisdom),
          GetChampionBaseAttribute(hero, PreviewAttribute.Vitality),
          DosRefAntiMagic(hero),
          DosRefAntiFire(hero)
        };
    s_levelUpOldValues[key] = (GameTime + LevelUpFrameSeconds, values);
  }

  // The number after the slash: the old value while a new level is shown.
  private static int LevelUpShownNormal(HeroDefinition hero, int row, int normal)
  {
    return !previewRaisedValues
        && s_levelUpOldValues.TryGetValue(NormalizeChampionAssetKey(hero.Name), out var old)
        && GameTime < old.end && old.values[row] < normal
        ? old.values[row] : normal;
  }

  private void StartLevelUpFrame(string heroName, Color32 color)
  {
    s_levelUpFrames[NormalizeChampionAssetKey(heroName)] = (GameTime + LevelUpFrameSeconds, color);
    s_levelUpFramesChanged = true;
    EditorApplication.update -= UpdateLevelUpFrames;
    EditorApplication.update += UpdateLevelUpFrames;
  }

  // The name in the champion's status box pulses every 5 seconds, between its own
  // colour and green, while the frame shows (owner 2026-12-30).
  private static Color32 LevelUpNameInk(string heroName, Color32 ink)
  {
    if (!s_levelUpFrames.TryGetValue(NormalizeChampionAssetKey(heroName), out var frame)
        || GameTime >= frame.end)
      return ink;
    float phase = 0.5f + 0.5f * Mathf.Cos((float)((frame.end - GameTime) / 5.0 * 2.0 * System.Math.PI));
    return Color32.Lerp(ink, new Color32(0, 255, 0, 255), phase);
  }

  // The 1 px border of the 18x18 eye box around the 16x16 eye at (12,46).
  private void PaintChampionLevelUpFrame(Color32[] pixels)
  {
    if (string.IsNullOrEmpty(championSheetName)
        || !s_levelUpFrames.TryGetValue(NormalizeChampionAssetKey(championSheetName), out var frame)
        || GameTime >= frame.end)
      return;
    FillChampionSheetRect(pixels, 11, 45, 18, 1, frame.color);
    FillChampionSheetRect(pixels, 11, 62, 18, 1, frame.color);
    FillChampionSheetRect(pixels, 11, 45, 1, 18, frame.color);
    FillChampionSheetRect(pixels, 28, 45, 1, 18, frame.color);
  }

  // Redraws after a new level, ten times a second for the pulsing name, and
  // once when the time runs out. A frozen game is left as it is.
  private void UpdateLevelUpFrames()
  {
    if (this == null)
    {
      EditorApplication.update -= UpdateLevelUpFrames;
      return;
    }

    var ended = new List<string>();
    foreach (var pair in s_levelUpFrames)
      if (GameTime >= pair.Value.end) ended.Add(pair.Key);
    foreach (string key in ended) s_levelUpFrames.Remove(key);

    double now = EditorApplication.timeSinceStartup;
    bool pulseStep = !IsGamePaused && s_levelUpFrames.Count > 0 && now >= s_levelUpNextFrame;
    if (!s_levelUpFramesChanged && ended.Count == 0 && !pulseStep) return;
    s_levelUpNextFrame = now + 0.1;
    s_levelUpFramesChanged = false;
    if (s_levelUpFrames.Count == 0) EditorApplication.update -= UpdateLevelUpFrames;
    PresentEditModePreviewToGameView();
    Repaint();
    RepaintGameViews();
  }
}
