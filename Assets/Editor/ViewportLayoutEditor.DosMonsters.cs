using System.Collections.Generic;
using DM.Dos;
using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Copy DOS to Unity: the creatures
// where the DOS save has them, with their health (owner 2027-01-02).
public partial class ViewportLayoutEditor
{
  // Returns the number of groups copied. Level 0 has no creatures in ViewEdit.
  private int CopyDosMonsters(DosMonster[] monsters)
  {
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data))
      throw new System.IO.InvalidDataException("The monster data could not be read.");

    // Start from the dungeon's own groups: one not in the save is dead.
    var rows = new List<DosMonsterPlacementRow>(LoadDungeonMonsterPlacements());
    var unused = new List<DosMonsterPlacementRow>(rows);
    foreach (DosMonsterPlacementRow row in rows)
    {
      row.defeated = true;
      row.carried = null;
    }

    int copied = 0;
    foreach (DosMonster monster in monsters)
    {
      if (monster.Level < 1 || monster.Level >= PreviewLevelMapPaths.Length) continue;
      // The nearest unused group of this kind, so that one keeps its map marker.
      DosMonsterPlacementRow match = null;
      int best = int.MaxValue;
      foreach (DosMonsterPlacementRow row in unused)
      {
        if (row.level != monster.Level || row.type != monster.Type) continue;
        int distance = Mathf.Abs(row.x - monster.X) + Mathf.Abs(row.y - monster.Y);
        if (distance >= best) continue;
        best = distance;
        match = row;
      }
      if (match != null) unused.Remove(match);
      else
      {
        match = new DosMonsterPlacementRow {
          name = DungeonFeatureEditor.GetMonsterMapName(monster.Type), type = monster.Type,
          originalLevel = monster.Level, originalPosition = new Vector2Int(-1, -1)
        };
        rows.Add(match);
      }
      match.level = monster.Level;
      match.x = monster.X;
      match.y = monster.Y;
      match.facing = ((DungeonFacing)monster.Facing).ToString();
      match.cells = monster.Cells;
      match.count = monster.Health.Length;
      match.health = (int[])monster.Health.Clone();
      match.carried = monster.Carried;
      match.defeated = false;
      // DOS health is the whole value: the CodeRed health bonus is not added.
      match.healthBonus = aggressiveMonsterAi ? MonsterTuningStore.Get(monster.Type).healthBonus : 0;
      copied++;
    }

    data.dungeonPlacements = rows.ToArray();
    pendingStairPursuers.Clear();
    monsterDeathClouds.Clear();
    DosMonsterBehaviourPreview.Reset();
    return copied;
  }
}
