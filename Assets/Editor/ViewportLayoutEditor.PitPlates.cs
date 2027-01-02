using DM.Champions;
using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Tells the map what lies on the
// floor plates that work pits (owner 2027-01-02).
public partial class ViewportLayoutEditor
{
  private double nextPitPlateCheck;

  private void UpdatePreviewPitPlates()
  {
    if (!previewMiniMap.HasPitPlates || GameTime < nextPitPlateCheck) return;
    nextPitPlateCheck = GameTime + 0.1;
    FloorItemPlacement[] items = null;
    if (!previewMiniMap.UpdatePitPlates(at =>
        {
          int on = at.x == previewX && at.y == previewY ? DungeonMap.PlateParty : 0;
          if (FindPreviewMonsterAt(at.x, at.y) != null) on |= DungeonMap.PlateCreature;
          items ??= GetCurrentFloorItems();
          foreach (FloorItemPlacement item in items)
            if (!item.inWallRecess && item.x == at.x && item.y == at.y) on |= DungeonMap.PlateItem;
          foreach (var torch in previewDroppedTorches.Values)
            if (torch.level == previewDungeonLevel && torch.x == at.x && torch.y == at.y)
              on |= DungeonMap.PlateItem;
          return on;
        }, out bool click))
      return;
    if (click) PlayPressureSwitchSound();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }
}
