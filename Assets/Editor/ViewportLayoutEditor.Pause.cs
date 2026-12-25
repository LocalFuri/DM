using DM.Dungeon;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Escape freezes and resumes the
// game, as in the original (owner 2026-12-25).
public partial class ViewportLayoutEditor
{
  private const string PauseMenuPath = "Tools/Pause Game";

  private static double GameTime => PausableClock.Now(EditorApplication.timeSinceStartup);

  private static bool IsGamePaused => PausableClock.IsPaused;

  private static double s_lastEscapeTime = -1.0;

  // Escape, in this order: resume a frozen game; put down the formation pointer
  // or close the champion sheet; freeze the game.
  private static bool TryHandleViewEditEscape()
  {
    // Two editor event paths can deliver the same key press.
    double now = EditorApplication.timeSinceStartup;
    if (now - s_lastEscapeTime < 0.2) return true;

    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (!IsGamePaused && window != null
        && (window.partyFormationCursor != null || window.championSheetVisible))
    {
      s_lastEscapeTime = now;
      if (!window.TryReleasePartyFormationCursor()) window.CloseChampionSheetByPlayer();
      return true;
    }

    // Freeze only from the game itself, not from other editor windows.
    EditorWindow focused = EditorWindow.focusedWindow;
    if (Application.isPlaying || window == null || focused == null
        || (focused != window && focused.GetType().FullName != "UnityEditor.GameView"))
      return false;
    s_lastEscapeTime = now;
    TogglePauseMenu();
    return true;
  }

  [MenuItem(PauseMenuPath, false, 133)]
  private static void TogglePauseMenu()
  {
    PausableClock.Toggle(EditorApplication.timeSinceStartup);
    Menu.SetChecked(PauseMenuPath, IsGamePaused);
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
    {
      window.PresentEditModePreviewToGameView();
      window.Repaint();
    }
    RepaintGameViews();
  }

  [MenuItem(PauseMenuPath, true)]
  private static bool CanTogglePauseMenu() => !Application.isPlaying;

  // CSBwin "GAME FROZEN": black viewport, cyan text.
  private void PaintGameFrozen(Color32[] pixels)
  {
    if (!IsGamePaused) return;
    FillChampionSheetRect(pixels, 0, 33, 224, 136, new Color32(0, 0, 0, 255));
    PaintDosCasterName(pixels, "GAME FROZEN", 81, 99,
        DungeonViewportLightPalettes[0][4], maxLength: 11);
  }
}
