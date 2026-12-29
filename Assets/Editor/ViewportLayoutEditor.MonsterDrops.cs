using DM.Champions;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). The items a dead monster leaves
// on its tile.
public partial class ViewportLayoutEditor
{
  // Call before the dead member is taken out of the group.
  private void DropPreviewMonsterRemains(DosMonsterPlacementRow monster, int member)
  {
    int monsterCell = monster.cells == 255 ? -1 : (monster.cells >> (2 * member)) & 3;
    string[] corners = { "N", "E", "S", "W" }; // NW, NE, SE, SW
    foreach (var drop in MonsterDropRules.Roll(
        monster.type, monsterCell, (int)previewFacing, count => Random.Range(0, count)))
    {
      string id = "monster-drop:" + (++previewItemInstanceSerial);
      string corner = corners[drop.Value];
      if (EnsureWorldItemInstance(id, drop.Key, "Floor",
              monster.level, monster.x, monster.y, corner) == null) continue;
      previewMovedFloorItems.Add(id, new FloorItemPlacement {
        level = monster.level, type = drop.Key, x = monster.x, y = monster.y,
        cell = corner, instanceId = id
      });
      previewMovedFloorItemOrder.Add(id);
    }
  }
}
