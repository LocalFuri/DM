using System.Collections.Generic;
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

  private void StartLevelUpFrame(string heroName, Color32 color)
  {
    s_levelUpFrames[NormalizeChampionAssetKey(heroName)] = (GameTime + LevelUpFrameSeconds, color);
    s_levelUpFramesChanged = true;
    EditorApplication.update -= UpdateLevelUpFrames;
    EditorApplication.update += UpdateLevelUpFrames;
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

  // Redraws once after a new level and once when a frame runs out.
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

    if (!s_levelUpFramesChanged && ended.Count == 0) return;
    s_levelUpFramesChanged = false;
    if (s_levelUpFrames.Count == 0) EditorApplication.update -= UpdateLevelUpFrames;
    PresentEditModePreviewToGameView();
    Repaint();
    RepaintGameViews();
  }
}
