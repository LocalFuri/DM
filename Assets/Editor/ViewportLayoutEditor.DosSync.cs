using DM.Champions;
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

  // The switches of the last copy and the levels not given them yet.
  [System.NonSerialized] private DM.Dos.DosSwitches dosRefSwitches;
  [System.NonSerialized] private System.Collections.Generic.HashSet<int> dosRefSwitchLevels;

  // Wall switches, levers, used locks and switch pits as the DOS save has them:
  // on the loaded level now, on another level when it is next entered.
  private int SetDosRefSwitches(DM.Dos.DosSwitches switches)
  {
    dosRefSwitches = switches;
    dosRefSwitchLevels = new System.Collections.Generic.HashSet<int>();
    for (int level = 0; level < switches.Levels; level++) dosRefSwitchLevels.Add(level);
    if (previewMiniMap != null) ApplyDosRefSwitches(previewDungeonLevel);
    return switches.Walls.Length;
  }

  private void ApplyDosRefSwitches(int level)
  {
    if (dosRefSwitchLevels == null || !dosRefSwitchLevels.Remove(level)) return;
    foreach (WallOrnamentPlacement control in previewWallOrnaments)
    {
      if (control.alternateSwitchState == null
          || !System.Enum.TryParse(control.wall, out DungeonFacing face)) continue;
      DM.Dos.DosSwitch dos = System.Array.Find(dosRefSwitches.Walls, w => w.Level == level
          && w.X == control.x && w.Y == control.y && w.Face == (int)face);
      bool used = dos != null && dos.UsedOrdinals.Length > 0;
      control.switchSpent = used;
      // A pressed once-only button shows the alcove behind it.
      control.switchStateActive = dos != null
          && (dos.Flipped || used && control.alternateSwitchState.type == "SquareAlcove");
    }
    previewMiniMap.SetUsedKeyLocks((x, y, cell, ordinal) => System.Array.Exists(
        dosRefSwitches.Walls, w => w.Level == level && w.X == x && w.Y == y && w.Face == cell
            && System.Array.IndexOf(w.UsedOrdinals, ordinal) >= 0));
    foreach (DM.Dos.DosPit pit in dosRefSwitches.Pits)
      if (pit.Level == level) previewMiniMap.SetSwitchPit(pit.X, pit.Y, pit.OpenBit);
  }

  // Torch holders as in DOS (owner 2027-01-02). Returns the number emptied.
  private int SetDosRefTorches(DM.Dos.DosWallTorch[] torches)
  {
    string[] faces = { "NORTH", "EAST", "SOUTH", "WEST" };
    int taken = 0;
    foreach (DM.Dos.DosWallTorch torch in torches)
    {
      // Same key as MakeTorchHolderInstanceKey, for any level.
      string id = torch.Level + ":" + torch.X + ":" + torch.Y + ":" + faces[torch.Face]
          + ":Weapon:2";
      if (previewHeldTorchId == id)
      {
        previewHeldTorchId = null;
        previewHeldTorchCursor = null;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        HideHeldItemPointerOverlay();
      }
      if (torch.Taken)
      {
        previewRemovedTorchHolderKeys.Add(id);
        taken++;
        continue;
      }
      previewRemovedTorchHolderKeys.Remove(id);
      // A torch Unity had taken from here goes back into the holder.
      if (previewItemInstances.TryGetValue(id, out ItemInstance old)
          && (old.Location == "Cursor" || old.Location == "Consumed"))
        previewItemInstances.Remove(id);
    }
    return taken;
  }

  // Undo Copy: switches, locks and pits as before. Doors are left as they are.
  private void RestoreDosRefSwitches(System.Collections.Generic.List<LevelState> before)
  {
    dosRefSwitchLevels = null;
    if (before == null) return;
    foreach (LevelState old in before)
    {
      bool loaded = previewMiniMap != null && old.level == previewDungeonLevel;
      LevelState target;
      if (loaded) target = CaptureCurrentLevel();
      else if (!rememberedLevels.TryGetValue(old.level, out target)) continue;
      target.switches = old.switches;
      target.map.pits = old.map.pits;
      target.map.usedLocks = old.map.usedLocks;
      if (loaded) ApplyLevelState(target);
    }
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
