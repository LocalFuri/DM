using DM.Heroes;
using UnityEditor;

// Part of ViewportLayoutEditor (partial class). Owner 2027-01-01: when all
// champions are dead, the save and load screen opens.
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
    // Revived in the meantime: no menu.
    if (this != null && IsWholePartyDead()) OpenSaveSlots();
  }
}
