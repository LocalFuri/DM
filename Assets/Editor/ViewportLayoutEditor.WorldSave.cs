using System;
using System.Collections.Generic;
using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). What play changes in the
// dungeon (owner 2026-12-27): doors, pits, used locks and wall switches are
// remembered per level while the game runs, as in the original, and go into the
// save slots together with all monsters.
public partial class ViewportLayoutEditor
{
  [Serializable] private struct SavedSwitch
  {
    public int x, y, ordinal;
    public string wall;
    public bool active, spent;
  }

  [Serializable] private sealed class LevelState
  {
    public int level;
    public DungeonMap.Snapshot map;
    public List<SavedSwitch> switches = new List<SavedSwitch>();
  }

  [Serializable] private struct SavedCarried
  {
    public string name;
    public int charges, potionPower, water, text;
    public bool lit;
  }

  [Serializable] private struct SavedMonster
  {
    public string name, facing;
    public int type, level, x, y, count, cells, healthBonus, originalLevel, originalX, originalY;
    public bool attacking, stationary, defeated;
    public int[] health;
    public List<SavedCarried> carried;
  }

  private readonly Dictionary<int, LevelState> rememberedLevels = new Dictionary<int, LevelState>();

  // A script reload reads the dungeon's own creature groups again, so the
  // current ones are kept while the editor runs (owner 2027-01-02).
  private const string MonsterSessionKey = "DM.ViewEdit.Monsters";

  [Serializable] private sealed class MonsterSession
  {
    public List<SavedMonster> monsters;
  }

  private void SaveMonsterSession()
  {
    List<SavedMonster> monsters = CaptureMonsters();
    if (monsters.Count > 0)
      UnityEditor.SessionState.SetString(MonsterSessionKey,
          JsonUtility.ToJson(new MonsterSession { monsters = monsters }));
  }

  private void RestoreMonsterSession()
  {
    string json = UnityEditor.SessionState.GetString(MonsterSessionKey, string.Empty);
    if (json.Length == 0) return;
    MonsterSession session = JsonUtility.FromJson<MonsterSession>(json);
    if (session?.monsters != null && session.monsters.Count > 0)
      RestoreMonsters(session.monsters);
  }

  // Call before the map and ornaments of the current level are replaced.
  private void LeaveLevelForLoad(int newLevel)
  {
    if (previewMiniMap == null) return;
    // Loading the level one is already on starts that level over, as before.
    if (newLevel == previewDungeonLevel) rememberedLevels.Remove(newLevel);
    else rememberedLevels[previewDungeonLevel] = CaptureCurrentLevel();
  }

  private void ReturnToLevel(int level)
  {
    if (rememberedLevels.TryGetValue(level, out LevelState state)) ApplyLevelState(state);
    ApplyDosRefSwitches(level); // newer than what is remembered
  }

  private LevelState CaptureCurrentLevel()
  {
    var state = new LevelState { level = previewDungeonLevel, map = previewMiniMap.Capture() };
    foreach (WallOrnamentPlacement control in previewWallOrnaments)
      if (control.alternateSwitchState != null)
        state.switches.Add(new SavedSwitch
        {
          x = control.x, y = control.y, ordinal = control.ornamentOrdinal, wall = control.wall,
          active = control.switchStateActive, spent = control.switchSpent
        });
    return state;
  }

  private void ApplyLevelState(LevelState state)
  {
    previewMiniMap.Restore(state.map);
    foreach (WallOrnamentPlacement control in previewWallOrnaments)
    {
      if (control.alternateSwitchState == null) continue;
      foreach (SavedSwitch saved in state.switches)
        if (saved.x == control.x && saved.y == control.y && saved.wall == control.wall
            && saved.ordinal == control.ornamentOrdinal)
        {
          control.switchStateActive = saved.active;
          control.switchSpent = saved.spent;
        }
    }
  }

  private List<LevelState> CaptureAllLevels()
  {
    var all = new Dictionary<int, LevelState>(rememberedLevels);
    if (previewMiniMap != null) all[previewDungeonLevel] = CaptureCurrentLevel();
    return new List<LevelState>(all.Values);
  }

  private List<SavedMonster> CaptureMonsters()
  {
    var saved = new List<SavedMonster>();
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)
        || data.dungeonPlacements == null) return saved;
    foreach (DosMonsterPlacementRow m in data.dungeonPlacements)
      if (m != null)
        saved.Add(new SavedMonster
        {
          name = m.name, facing = m.facing, type = m.type, level = m.level, x = m.x, y = m.y,
          count = m.count, cells = m.cells, healthBonus = m.healthBonus,
          originalLevel = m.originalLevel,
          originalX = m.originalPosition.x, originalY = m.originalPosition.y,
          attacking = m.attacking, stationary = m.stationary, defeated = m.defeated,
          health = m.health == null ? null : (int[])m.health.Clone(),
          carried = m.carried == null ? null : new List<DM.Dos.DosItem>(m.carried).ConvertAll(
              i => new SavedCarried { name = i.Name, charges = i.Charges, lit = i.Lit,
                  potionPower = i.PotionPower, water = i.WaterServings, text = i.Text })
        });
    return saved;
  }

  private void RestoreMonsters(List<SavedMonster> saved)
  {
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data))
    {
      Debug.LogError("SAVE SLOT: the monster data could not be read; monsters not restored.");
      return;
    }
    var rows = new DosMonsterPlacementRow[saved.Count];
    for (int i = 0; i < rows.Length; i++)
    {
      SavedMonster m = saved[i];
      rows[i] = new DosMonsterPlacementRow
      {
        name = m.name, facing = m.facing, type = m.type, level = m.level, x = m.x, y = m.y,
        count = m.count, cells = m.cells, healthBonus = m.healthBonus,
        originalLevel = m.originalLevel,
        originalPosition = new Vector2Int(m.originalX, m.originalY),
        attacking = m.attacking, stationary = m.stationary, defeated = m.defeated,
        health = m.health,
        carried = m.carried == null ? null : m.carried.ConvertAll(
            c => new DM.Dos.DosItem { Name = c.name, Charges = c.charges, Lit = c.lit,
                PotionPower = c.potionPower, WaterServings = c.water, Text = c.text }).ToArray()
      };
    }
    data.dungeonPlacements = rows;
    pendingStairPursuers.Clear();
    monsterDeathClouds.Clear();
    DosMonsterBehaviourPreview.Reset();
  }
}
