using System.IO;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2027-01-01: when all
// champions are dead, DOS's "The End" screen appears. Restart opens the save and
// load screen, Quit closes ViewEdit.
public partial class ViewportLayoutEditor
{
  // Long enough to see the last dead panel appear.
  private const double RestoreMenuDelaySeconds = 1.5;
  [System.NonSerialized] private double restoreMenuTime;

  private bool IsWholePartyDead()
  {
    bool hasChampion = false;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      if (GetPreviewChampionHealth(hero) > 0) return false;
      hasChampion = true;
    }
    return hasChampion;
  }

  private void OpenRestoreMenuIfPartyDead()
  {
    if (!IsWholePartyDead()) return;
    restoreMenuTime = GameTime + RestoreMenuDelaySeconds;
    EditorApplication.update -= OpenPendingRestoreMenu;
    EditorApplication.update += OpenPendingRestoreMenu;
  }

  private void OpenPendingRestoreMenu()
  {
    if (this != null && GameTime < restoreMenuTime) return;
    EditorApplication.update -= OpenPendingRestoreMenu;
    // Revived in the meantime: no end.
    if (this == null || !IsWholePartyDead()) return;
    theEndShown = true;
    championSheetVisible = false;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private const string TheEndPath = "Assets/Art/Interface/TheEnd_320x200.png";
  // The two buttons in the picture, in 320x200 screen coordinates.
  private static readonly Rect RestartButton = new Rect(103f, 140f, 115f, 15f);
  private static readonly Rect QuitButton = new Rect(127f, 165f, 67f, 15f);
  [System.NonSerialized] private bool theEndShown;
  [System.NonSerialized] private Color32[] theEndPixels;

  // A loaded save or anything else that revives the party ends the screen.
  private bool TheEndVisible => theEndShown && (theEndShown = IsWholePartyDead());

  private bool ComposeTheEnd()
  {
    if (!TheEndVisible) return false;
    if (theEndPixels == null)
    {
      var picture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
      if (File.Exists(TheEndPath) && picture.LoadImage(File.ReadAllBytes(TheEndPath))
          && picture.width == PreviewWidth && picture.height == PreviewHeight)
        theEndPixels = picture.GetPixels32();
      DestroyImmediate(picture);
      if (theEndPixels == null)
      {
        LogMissingArtworkCyan("THE END: missing picture " + TheEndPath);
        theEndShown = false;
        return false;
      }
    }
    editModePreviewTexture.SetPixels32(theEndPixels);
    editModePreviewTexture.Apply(false);
    return true;
  }

  private void ClickTheEnd(Vector2 point)
  {
    if (RestartButton.Contains(point)) EditorApplication.delayCall += OpenSaveSlots;
    else if (QuitButton.Contains(point))
      EditorApplication.delayCall += () =>
      {
        if (this != null) Close();
      };
  }
}
