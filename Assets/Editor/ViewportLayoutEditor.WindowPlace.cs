using UnityEditor;

// Part of ViewportLayoutEditor (partial class). A script recompile moves the
// floating ViewEdit window to the middle of the screen; closing and opening it
// puts it back (owner 2026-12-30), so do that after each recompile.
public partial class ViewportLayoutEditor
{
  [UnityEditor.Callbacks.DidReloadScripts]
  private static void ReopenViewEditAfterRecompile()
  {
    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
    // One editor tick later, when Unity has restored its windows.
    EditorApplication.delayCall += () =>
    {
      ViewportLayoutEditor window = FindOpenViewEditWindow();
      if (window == null) return; // it was not open: leave it closed
      window.Close();
      EditorApplication.delayCall += () =>
      {
        Open();
        ViewportLayoutEditor reopened = FindOpenViewEditWindow();
        // TESTING (owner 2026-12-30): start in "Monster +" (a new window starts in "Monster Dos").
        if (reopened != null) reopened.aggressiveMonsterAi = true;
      };
    };
  }
}
