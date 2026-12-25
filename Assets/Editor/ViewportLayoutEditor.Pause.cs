using DM.Dungeon;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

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

  private static double s_lastUnfreezeClickTime = -1.0;

  // A left click on the game picture resumes a frozen game and does nothing
  // else (owner 2026-12-25). Returns true when the click is used up here.
  private static bool TryHandleFrozenGameClick(EditorWindow gameView, Vector2 windowMouse)
  {
    // Two editor event paths can deliver the same click.
    double now = EditorApplication.timeSinceStartup;
    if (now - s_lastUnfreezeClickTime < 0.2) return true;
    if (!IsGamePaused) return false;

    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window != null
        && window.TryGetLogical320x200FromGameView(gameView, windowMouse, out Vector2 logical)
        && logical.x >= -InfoPanelWidth && logical.x < PreviewWidth
        && logical.y >= 0f && logical.y < PreviewHeight)
    {
      s_lastUnfreezeClickTime = now;
      TogglePauseMenu();
    }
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
      window.UpdateFrozenArrowShade(FindMovementArrowsImage());
      window.Repaint();
    }
    RepaintGameViews();
  }

  [MenuItem(PauseMenuPath, true)]
  private static bool CanTogglePauseMenu() => !Application.isPlaying;

  private const string FrozenArrowShadeName = "FrozenChequer";

  // The movement arrows are a UI Image above the preview picture, so they need
  // their own chequer, laid on top while frozen and removed otherwise.
  private void UpdateFrozenArrowShade(Image arrows)
  {
    if (arrows == null) return;
    Transform old = arrows.transform.Find(FrozenArrowShadeName);
    if (old != null)
    {
      RawImage shown = old.GetComponent<RawImage>();
      if (shown != null && shown.texture != null) DestroyImmediate(shown.texture);
      DestroyImmediate(old.gameObject);
    }
    ViewportPiece piece = FindMovementArrowsPiece();
    if (!IsGamePaused || piece == null) return;

    int width = (int)DM.Rendering.MovementArrowsLayout.Width;
    int height = (int)DM.Rendering.MovementArrowsLayout.Height;
    int left = piece.X, top = PreviewHeight - piece.Y - height;
    var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) {
      filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
    };
    var dots = new Color32[width * height];
    for (int row = 0; row < height; row++) // texture rows run bottom up
      for (int column = 0; column < width; column++)
        if (((left + column + top + height - 1 - row) & 1) == 0)
          dots[row * width + column] = new Color32(0, 0, 0, 255);
    texture.SetPixels32(dots);
    texture.Apply(false);

    var shade = new GameObject(FrozenArrowShadeName, typeof(RectTransform), typeof(RawImage)) {
      hideFlags = HideFlags.DontSave
    };
    var rect = (RectTransform)shade.transform;
    rect.SetParent(arrows.transform, false);
    rect.anchorMin = Vector2.zero;
    rect.anchorMax = Vector2.one;
    rect.offsetMin = rect.offsetMax = Vector2.zero;
    var image = shade.GetComponent<RawImage>();
    image.texture = texture;
    image.raycastTarget = false;
  }

  // Black viewport with cyan text (CSBwin "GAME FROZEN"); the panel on the right
  // is chequered (owner's picture of the original, x 233..319, y 42..168).
  private void PaintGameFrozen(Color32[] pixels)
  {
    if (!IsGamePaused) return;
    FillChampionSheetRect(pixels, 0, 33, 224, 136, new Color32(0, 0, 0, 255));
    PaintDosCasterName(pixels, "GAME FROZEN", 81, 99,
        DungeonViewportLightPalettes[0][4], maxLength: 11);
    Color32 black = new Color32(0, 0, 0, 255);
    for (int y = 42; y < 169; y++)
      for (int x = 233; x < 320; x++)
        if (((x + y) & 1) == 0) SetChampionSheetPixel(pixels, x, y, black);
  }
}
