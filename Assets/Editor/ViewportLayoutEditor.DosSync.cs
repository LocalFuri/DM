using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Puts the party where the DOS
// save has it (Copy DOS to Unity, owner 2027-01-01).
public partial class ViewportLayoutEditor
{
  // Saved doors of the levels not loaded since the copy.
  [System.NonSerialized] private System.Collections.Generic.List<DM.Dos.DosDoor> dosRefDoors;

  // Doors as the DOS save has them: on the loaded level, on the remembered
  // levels, and once on a level when it is first loaded.
  public void SetDosRefDoors(DM.Dos.DosDoor[] doors)
  {
    dosRefDoors = new System.Collections.Generic.List<DM.Dos.DosDoor>(doors);
    foreach (DM.Dos.DosDoor door in doors)
    {
      if (!rememberedLevels.TryGetValue(door.Level, out LevelState state)) continue;
      for (int i = 0; i < state.map.doors.Count; i++)
        if (state.map.doors[i].x == door.X && state.map.doors[i].y == door.Y)
          state.map.doors[i] = new DungeonMap.SavedDoor { x = door.X, y = door.Y, state = door.State };
    }
    if (previewMiniMap == null) return;
    ApplyDosRefDoors(previewMiniMap, previewDungeonLevel);
    ApplyCurrentPoseVisibilityToLayout();
    ResetEditModeViewportLogCache();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private void ApplyDosRefDoors(DungeonMap map, int level)
  {
    if (dosRefDoors == null) return;
    foreach (DM.Dos.DosDoor door in dosRefDoors)
      if (door.Level == level) map.SetDoorState(door.X, door.Y, door.State);
    // Later changes in Unity stay.
    dosRefDoors.RemoveAll(door => door.Level == level);
  }

  public string DosRefUnityPose =>
      previewDungeonLevel + " " + previewX + " " + previewY + " " + (int)previewFacing;

  // False: not possible now. facing: 0 north, 1 east, 2 south, 3 west. A jump:
  // no pressure plates, stairs, pits or teleporters are run.
  public bool MoveDosRefParty(int level, int x, int y, int facing)
  {
    if (Application.isPlaying || IsGamePaused) return false;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null) return false;
    var direction = (DungeonFacing)(facing & 3);
    if (level == previewDungeonLevel && x == previewX && y == previewY
        && direction == previewFacing) return true;

    bool moved = level != previewDungeonLevel || x != previewX || y != previewY;
    if (level != previewDungeonLevel && !TryLoadPreviewLevel(level)) return false;
    if (!previewMiniMap.IsInside(x, y)) return false;

    previewX = x;
    previewY = y;
    previewFacing = direction;
    previewLevelJumpText = previewDungeonLevel.ToString();
    if (moved)
    {
      reincarnationNaming = false;
      championSheetVisible = false;
    }
    previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);
    SaveSessionPrefs();
    ApplyCurrentPoseVisibilityToLayout();
    ResetEditModeViewportLogCache();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
    return true;
  }
}
