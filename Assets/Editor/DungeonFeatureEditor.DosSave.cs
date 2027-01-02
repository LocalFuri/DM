using System.Collections.Generic;
using System.IO;
using DM.Dos;
using UnityEngine;

// Part of DungeonFeatureEditor (partial class). Owner 2027-01-02: the floor
// items and creature groups on the map are those of the DOS save (read only).
// A killed group is not in the save, so it is not shown. Without a readable
// save the map shows the starting dungeon.
public partial class DungeonFeatureEditor
{
  private System.DateTime dosSaveStamp;
  // Wall markers of the starting dungeon, and the wall sides that hold a torch
  // in the DOS save (null: no save read).
  private OriginalWallOrnamentMarker[] startingWallOrnaments;
  private HashSet<(int x, int y, WallSide side)> dosTorchFaces;
  private Texture2D emptyTorchHolderMapIcon;

  // A torch holder is shown once: full with its torch in DOS, else empty.
  private void ApplyDosTorchHolders()
  {
    if (startingWallOrnaments == null) return;
    resolvedWallOrnaments = dosTorchFaces == null ? startingWallOrnaments
        : System.Array.FindAll(startingWallOrnaments, marker =>
            !IsTorchHolderOrnamentType(marker.Type)
            || (marker.Type == "FullTorchHolder")
                == dosTorchFaces.Contains((marker.X, marker.Y, marker.Side)));
  }

  private static System.DateTime DosSaveTime() => File.Exists(DosRefWindow.SavePath)
      ? File.GetLastWriteTimeUtc(DosRefWindow.SavePath) : default(System.DateTime);

  private bool ReloadForNewDosSave()
  {
    if (map == null || DosSaveTime() == dosSaveStamp) return false;
    LoadFloorItemMapLayer();
    ApplyDosTorchHolders();
    RebuildFeatureSearch();
    return true;
  }

  private void ApplyDosSaveToMapLayer()
  {
    // DOS still writing the file changes its time again, which reloads.
    dosSaveStamp = DosSaveTime();
    dosTorchFaces = null;
    if (dosSaveStamp == default(System.DateTime)) return;
    DosFloorItem[] items;
    DosMonster[] monsters;
    try
    {
      items = DosSave.ReadFloorItems(DosRefWindow.SavePath);
      monsters = DosSave.ReadMonsters(DosRefWindow.SavePath);
    }
    catch (System.Exception exception) when (exception is IOException
        || exception is InvalidDataException || exception is System.IndexOutOfRangeException)
    {
      Debug.LogWarning("Dungeon Features: DOS save not read, starting dungeon shown. "
          + exception.Message);
      return;
    }

    // An item that has not moved keeps its original record and ID.
    string Key(int x, int y, string direction, string type, int number) =>
        x + ":" + y + ":" + direction + ":" + type + ":"
        + (type == "Scroll" || type == "Container" ? 0 : number);
    var originals = new Dictionary<string, Queue<FloorItemPlacementRecord>>();
    foreach (List<FloorItemPlacementRecord> list in resolvedFloorItems.Values)
      foreach (FloorItemPlacementRecord record in list)
      {
        string key = Key(record.localX, record.localY, record.direction, record.recordType,
            record.thing != null ? record.thing.Type : 0);
        if (!originals.TryGetValue(key, out var same))
          originals.Add(key, same = new Queue<FloorItemPlacementRecord>());
        same.Enqueue(record);
      }

    dosTorchFaces = new HashSet<(int x, int y, WallSide side)>();
    foreach (DosFloorItem item in items)
      if (item.Level == currentDungeonLevel && item.InWall && item.Item?.Name == "Torch"
          && TryParseWallSide("NESW".Substring(item.Cell, 1), out WallSide face))
        dosTorchFaces.Add((item.X, item.Y, face));

    resolvedFloorItems.Clear();
    monsterGroups.Clear();
    int serial = 0;
    foreach (DosFloorItem item in items)
    {
      // What lies in a wall (alcove) is not on the floor.
      if (item.Level != currentDungeonLevel || item.InWall || !map.IsInside(item.X, item.Y))
        continue;
      string direction = "NESW".Substring(item.Cell, 1);
      string key = Key(item.X, item.Y, direction, item.Type, item.Number);
      FloorItemPlacementRecord record;
      if (originals.TryGetValue(key, out var same) && same.Count > 0) record = same.Dequeue();
      else
        record = new FloorItemPlacementRecord {
          // A scroll's ID carries the number of its text, as in the DOS copy.
          id = "dos-map:" + (++serial)
              + (item.Item.Text >= 0 ? ":t" + item.Item.Text : string.Empty),
          level = item.Level, localX = item.X, localY = item.Y, recordType = item.Type,
          tileClass = "Floor", direction = direction,
          thing = new FloorThingRecord { Type = item.Number }
        };
      int tile = PackFloorFeatureTile(item.X, item.Y);
      if (!resolvedFloorItems.TryGetValue(tile, out List<FloorItemPlacementRecord> pile))
        resolvedFloorItems.Add(tile, pile = new List<FloorItemPlacementRecord>());
      pile.Add(record);
    }

    foreach (DosMonster monster in monsters)
    {
      if (monster.Level != currentDungeonLevel || !map.IsInside(monster.X, monster.Y))
        continue;
      monsterGroups[PackFloorFeatureTile(monster.X, monster.Y)] = new FloorItemPlacementRecord {
        id = "dos-group:" + (++serial), level = monster.Level, localX = monster.X,
        localY = monster.Y, recordType = "Creature", tileClass = "Floor",
        direction = "NESW".Substring(monster.Facing, 1),
        thing = new FloorThingRecord {
          Type = monster.Type, Count = monster.Health.Length - 1, Cells = monster.Cells,
          Direction = monster.Facing, Health = monster.Health
        }
      };
    }
  }
}
