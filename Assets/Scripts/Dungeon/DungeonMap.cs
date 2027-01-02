using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace DM.Dungeon
{
  public class DungeonMap
  {
    private static readonly Regex TileRegex = new Regex(
        "\\{\\s*\"x\"\\s*:\\s*(?<x>\\d+)\\s*,\\s*\"y\"\\s*:\\s*(?<y>\\d+)\\s*," +
        "\\s*\"raw\"\\s*:\\s*(?<raw>\\d+)\\s*,\\s*\"hex\"\\s*:\\s*\"[^\"]*\"\\s*," +
        "\\s*\"type\"\\s*:\\s*\"(?<type>[^\"]+)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly DungeonTile[,] _tiles;
    private readonly bool _restrictHallEntrance;
    private const int GoldKeyIconIndex = 184;
    private int _originalDungeonLevel;
    private readonly Dictionary<Vector2Int, DoorData> _doors = new Dictionary<Vector2Int, DoorData>();

    private readonly Dictionary<Vector2Int, DoorExportLocation> _openingKeySensors =
        new Dictionary<Vector2Int, DoorExportLocation>();
    private Vector2Int? _lastOpenedDoor;
    private DoorExportLocation _lastOpeningKeySensor;

    public sealed class DoorData
    {
      public int Type { get; internal set; }
      public int GraphicSet { get; internal set; }
      public int InitialState { get; internal set; }
      public int CurrentState { get; internal set; }
      internal bool Opening;
      internal bool Closing;
      public bool IsClosing => Closing;
      // Read-only movement status for input gating across assemblies.
      public bool IsMoving => Opening || Closing;
      internal double OpeningElapsedSeconds;
      // Fraction toward the next logical state; presentation only.
      public double GetOpeningStepFraction(int[] stepMilliseconds)
      {
        if (!Opening || CurrentState < 1 || CurrentState > 4 || stepMilliseconds == null
            || stepMilliseconds.Length != 4 || stepMilliseconds[4 - CurrentState] <= 0) return 0;
        return Math.Max(0, Math.Min(1, OpeningElapsedSeconds * 1000.0 / stepMilliseconds[4 - CurrentState]));
      }
      // Closing retraces the opening intervals in reverse order.
      public double GetClosingStepFraction(int[] stepMilliseconds)
      {
        if (!Closing || CurrentState < 0 || CurrentState > 3 || stepMilliseconds == null
            || stepMilliseconds.Length != 4 || stepMilliseconds[3 - CurrentState] <= 0) return 0;
        return Math.Max(0, Math.Min(1, OpeningElapsedSeconds * 1000.0 / stepMilliseconds[3 - CurrentState]));
      }
      public bool OpensVertically { get; internal set; }
      public bool HasButton { get; internal set; }
      public int OrnamentOrdinal { get; internal set; }
      public bool MeleeDestructible { get; internal set; }
      public bool MagicDestructible { get; internal set; }
    }

    public bool TryGetDoorData(int x, int y, out DoorData door)
    {
      return _doors.TryGetValue(new Vector2Int(x, y), out door);
    }

    // A DOS save says how far each door stands (0 open, 4 closed, 5 destroyed).
    public bool SetDoorState(int x, int y, int state)
    {
      if (state < 0 || state > 5 || !TryGetDoorData(x, y, out DoorData door)) return false;
      door.CurrentState = state;
      door.Opening = false;
      door.Closing = false;
      door.OpeningElapsedSeconds = 0;
      return true;
    }

    // Remembered game state: put a door straight into the open state.
    public bool SetDoorOpen(int x, int y)
    {
      if (!TryGetDoorData(x, y, out DoorData door)) return false;
      door.CurrentState = 0;
      door.Opening = false;
      door.Closing = false;
      door.OpeningElapsedSeconds = 0;
      return true;
    }

    // ---------------------------------------------------------------- save game

    [Serializable] public struct SavedDoor { public int x, y, state; }
    [Serializable] public struct SavedPit { public int x, y, openBit; }
    [Serializable] public struct SavedLock { public int x, y, cell, ordinal; }

    // Everything on this map that play can change.
    [Serializable] public sealed class Snapshot
    {
      public List<SavedDoor> doors = new List<SavedDoor>();
      public List<SavedPit> pits = new List<SavedPit>();
      public List<SavedLock> usedLocks = new List<SavedLock>();
      public bool onPlate;
      public int plateX, plateY;
    }

    public Snapshot Capture()
    {
      var saved = new Snapshot();
      foreach (var entry in _doors)
      {
        DoorData door = entry.Value;
        // A moving door is saved where it was heading.
        int state = door.Opening ? 0 : door.Closing ? 4 : door.CurrentState;
        saved.doors.Add(new SavedDoor { x = entry.Key.x, y = entry.Key.y, state = state });
      }
      foreach (Vector2Int pit in _initialSwitchPitOpenBits.Keys)
        saved.pits.Add(new SavedPit
          { x = pit.x, y = pit.y, openBit = GetTile(pit.x, pit.y).Raw & 0x08 });
      foreach (DoorExportLocation used in _usedKeyDoorSensors)
        saved.usedLocks.Add(new SavedLock
          { x = used.x, y = used.y, cell = used.cell, ordinal = used.thing.OrnamentOrdinal });
      saved.onPlate = _lastPortcullisPlate.HasValue;
      if (saved.onPlate)
      {
        saved.plateX = _lastPortcullisPlate.Value.x;
        saved.plateY = _lastPortcullisPlate.Value.y;
      }
      return saved;
    }

    // Which key locks of this level have been used (Copy DOS to Unity).
    public void SetUsedKeyLocks(Func<int, int, int, int, bool> used)
    {
      _usedKeyDoorSensors.Clear();
      foreach (var sensors in _keyDoorSensors.Values)
        foreach (DoorExportLocation record in sensors)
          if (used(record.x, record.y, record.cell, record.thing.OrnamentOrdinal))
            _usedKeyDoorSensors.Add(record);
    }

    // A pit or teleporter; other squares are left alone.
    public void SetSwitchPit(int x, int y, int openBit)
    {
      var position = new Vector2Int(x, y);
      if (!_initialSwitchPitOpenBits.ContainsKey(position)) return;
      DungeonTile pit = GetTile(x, y);
      pit.Raw = (pit.Raw & ~0x08) | openBit;
    }

    public void Restore(Snapshot saved)
    {
      _openingKeySensors.Clear();
      _lastOpenedDoor = null;
      _lastOpeningKeySensor = null;
      foreach (SavedDoor entry in saved.doors)
      {
        if (!TryGetDoorData(entry.x, entry.y, out DoorData door)) continue;
        door.CurrentState = entry.state;
        door.Opening = false;
        door.Closing = false;
        door.OpeningElapsedSeconds = 0;
      }
      foreach (SavedPit entry in saved.pits)
      {
        DungeonTile pit = GetTile(entry.x, entry.y);
        pit.Raw = (pit.Raw & ~0x08) | entry.openBit;
      }
      _usedKeyDoorSensors.Clear();
      foreach (SavedLock entry in saved.usedLocks)
        if (_keyDoorSensors.TryGetValue(new Vector2Int(entry.x, entry.y), out var sensors))
          foreach (DoorExportLocation record in sensors)
            if (record.cell == entry.cell && record.thing.OrnamentOrdinal == entry.ordinal)
              _usedKeyDoorSensors.Add(record);
      _lastPortcullisPlate = saved.onPlate
          ? new Vector2Int(saved.plateX, saved.plateY) : (Vector2Int?)null;
    }

    // D19: player-operated native door button; reuse the existing opening scheduler.
    public bool TryOpenDoorFromButton(int x, int y)
    {
      if (!TryGetDoorData(x, y, out DoorData door) || !door.HasButton
          || door.IsMoving
          || door.CurrentState < 1 || door.CurrentState > 4) return false;
      BeginDoorOpening(new Vector2Int(x, y), door);
      return true;
    }

    private void BeginDoorOpening(Vector2Int position, DoorData door, DoorExportLocation keySensor = null)
    {
      door.Opening = true; // sideways doors animate through the same states (2026-12-16)
      door.OpeningElapsedSeconds = 0;
      if (keySensor != null) _openingKeySensors.Add(position, keySensor);
      if (!door.Opening)
      {
        door.CurrentState = 0;
        RecordOpenedDoor(position);
      }
    }

    private void RecordOpenedDoor(Vector2Int position)
    {
      _lastOpenedDoor = position;
      _openingKeySensors.TryGetValue(position, out _lastOpeningKeySensor);
      _openingKeySensors.Remove(position);
    }

    // D19K: stationary open door closes; otherwise use the existing open action.
    public bool TryToggleDoorFromButton(int x, int y)
    {
      return TryGetDoorData(x, y, out DoorData door) && door.HasButton
          && TryToggleVerticalDoor(new Vector2Int(x, y), door);
    }

    public bool TryToggleDoorFromWallSwitch(Vector2Int wall, DungeonFacing face)
    {
      if (!_wallSwitchToggleDoors.TryGetValue((wall.x, wall.y, (int)face), out Vector2Int? target)
          || !target.HasValue || !_doors.TryGetValue(target.Value, out DoorData door)
          || (door.CurrentState == 0 && PlayerX == target.Value.x && PlayerY == target.Value.y))
        return false;
      return TryToggleVerticalDoor(target.Value, door);
    }

    public bool TryTogglePitFromWallSwitch(Vector2Int wall, DungeonFacing face)
    {
      if (!_wallSwitchTogglePits.TryGetValue((wall.x, wall.y, (int)face), out Vector2Int? target)
          || !target.HasValue)
        return false;

      // The raw open bit drives both pit rendering and fall-through checks.
      GetTile(target.Value.x, target.Value.y).Raw ^= 0x08;
      return true;
    }

    public void ResetWallSwitchTargets(int x, int y, DungeonFacing face)
    {
      var switchFace = (x, y, (int)face);
      if (_wallSwitchToggleDoors.TryGetValue(switchFace, out Vector2Int? doorPosition)
          && doorPosition.HasValue && _doors.TryGetValue(doorPosition.Value, out DoorData door))
      {
        door.CurrentState = door.InitialState;
        door.Opening = false;
        door.Closing = false;
        door.OpeningElapsedSeconds = 0;
        _openingKeySensors.Remove(doorPosition.Value);
        if (_lastOpenedDoor == doorPosition)
        {
          _lastOpenedDoor = null;
          _lastOpeningKeySensor = null;
        }
      }

      if (_wallSwitchTogglePits.TryGetValue(switchFace, out Vector2Int? pitPosition)
          && pitPosition.HasValue && _initialSwitchPitOpenBits.TryGetValue(pitPosition.Value, out int openBit))
      {
        DungeonTile pit = GetTile(pitPosition.Value.x, pitPosition.Value.y);
        pit.Raw = (pit.Raw & ~0x08) | openBit;
      }
    }

    private bool TryToggleVerticalDoor(Vector2Int position, DoorData door)
    {
      if (door.IsMoving || door.CurrentState < 0 || door.CurrentState > 4)
        return false;
      if (door.CurrentState != 0)
      {
        BeginDoorOpening(position, door);
        return true;
      }
      door.Closing = true;
      door.OpeningElapsedSeconds = 0;
      return true;
    }

    // Editor research toggle: independent of native buttons and sensors.
    // Preserve destroyed/special states and leave moving doors alone.
    public bool ToggleDoorsForPreview()
    {
      bool changed = false;
      foreach (var entry in _doors)
      {
        var door = entry.Value;
        if (door.IsMoving || door.CurrentState < 0 || door.CurrentState > 4) continue;
        if (door.CurrentState != 0)
          BeginDoorOpening(entry.Key, door);
        else
        {
          door.Closing = true;
          door.OpeningElapsedSeconds = 0;
        }
        changed = true;
      }
      return changed;
    }

    // Editor test reset: restore map-defined states, not a forced closed state.
    public void ResetDoorsToInitialState()
    {
      _openingKeySensors.Clear();
      _lastOpenedDoor = null;
      _lastOpeningKeySensor = null;
      _lastPortcullisPlate = null;
      foreach (var door in _doors.Values)
      {
        door.CurrentState = door.InitialState;
        door.Opening = false;
        door.Closing = false;
        door.OpeningElapsedSeconds = 0;
      }
    }

    [Serializable] private sealed class DoorExportRoot
    {
      public DoorExportMapInfo map_info;
      public DoorExportLocation[] located_things;
    }
    [Serializable] private sealed class DoorExportMapInfo { public int DoorSet0, DoorSet1, Level; }
    [Serializable] private sealed class DoorExportLocation
    {
      public int x, y, cell;
      public string type;
      public DoorExportThing thing;
    }
    [Serializable] private sealed class DoorExportThing
    {
      public int Type, Vertical, Button, OrnamentOrdinal, MeleeDestructible, MagicDestructible;
      public int Direction;
      public int Type_Data, LocalEffect, Value, Audible, RevertEffect, Effect, OnceOnly, TargetMapX, TargetMapY, TargetCell;
      public int Scope, Rotation, AbsoluteRotation; // teleporters
    }

    // Immediate party-entry door effects. SET opens, CLEAR closes, and TOGGLE reverses.
    // Other sensor modes, release effects and delayed events are not implemented.
    private readonly Dictionary<Vector2Int, List<(DoorExportThing sensor, bool alternate)>> _partyEntrySensors =
        new Dictionary<Vector2Int, List<(DoorExportThing sensor, bool alternate)>>();
    private Vector2Int? _lastPortcullisPlate;

    // D24P: consuming wall-object sensors (type 4), limited to keys and
    // immediate non-reverting door-open effects. Match the exact wall face,
    // level-local ornament ordinal and DOS inventory object icon, not floor art.
    private readonly Dictionary<Vector2Int, List<DoorExportLocation>> _keyDoorSensors =
        new Dictionary<Vector2Int, List<DoorExportLocation>>();
    private readonly HashSet<DoorExportLocation> _usedKeyDoorSensors =
        new HashSet<DoorExportLocation>();

    public bool TryGetLastOpenedDoorKeyLock(out Vector2Int doorPosition,
        out Vector2Int wall, out DungeonFacing face, out int keyIcon)
    {
      doorPosition = default;
      wall = default;
      face = default;
      keyIcon = -1;
      if (!_lastOpenedDoor.HasValue) return false;

      doorPosition = _lastOpenedDoor.Value;

      DoorExportLocation match = _lastOpeningKeySensor;
      if (match == null)
      {
        foreach (var sensors in _keyDoorSensors.Values)
        foreach (var record in sensors)
        {
          if (record.thing.TargetMapX != doorPosition.x || record.thing.TargetMapY != doorPosition.y)
            continue;
          if (match != null) return false;
          match = record;
        }
      }
      if (match == null) return false;

      wall = new Vector2Int(match.x, match.y);
      face = (DungeonFacing)match.cell;
      keyIcon = match.thing.Type_Data >> 7;
      return true;
    }

    private readonly Dictionary<(int x, int y, int face, int ordinal), bool> _wallSwitchPressRules =
        new Dictionary<(int x, int y, int face, int ordinal), bool>();

    private readonly Dictionary<(int x, int y, int face), Vector2Int?> _wallSwitchToggleDoors =
        new Dictionary<(int x, int y, int face), Vector2Int?>();

    private readonly Dictionary<(int x, int y, int face), Vector2Int?> _wallSwitchTogglePits =
        new Dictionary<(int x, int y, int face), Vector2Int?>();

    private readonly Dictionary<Vector2Int, int> _initialSwitchPitOpenBits =
        new Dictionary<Vector2Int, int>();

    public bool TryGetWallSwitchPressRule(int x, int y, DungeonFacing face, int ordinal, out bool onceOnly)
    {
      return _wallSwitchPressRules.TryGetValue((x, y, (int)face, ordinal), out onceOnly);
    }

    public bool TryGetKeyForLock(int x, int y, int face, int ornamentOrdinal,
        out Vector2Int doorPosition, out int keyIcon)
    {
      doorPosition = default;
      keyIcon = -1;
      if (!_keyDoorSensors.TryGetValue(new Vector2Int(x, y), out var sensors))
        return false;

      DoorExportLocation match = null;
      foreach (var record in sensors)
      {
        if (record.cell != face || record.thing.OrnamentOrdinal != ornamentOrdinal
            || _usedKeyDoorSensors.Contains(record)) continue;
        if (match != null) return false;
        match = record;
      }
      if (match == null) return false;

      int doorX = match.thing.TargetMapX, doorY = match.thing.TargetMapY;
      if (!TryGetDoorData(doorX, doorY, out DoorData door)
          || door.IsMoving || door.CurrentState < 1 || door.CurrentState > 4)
        return false;
      doorPosition = new Vector2Int(doorX, doorY);
      keyIcon = match.thing.Type_Data >> 7;
      return true;
    }

    public bool TryActivateKeyDoorSensor(int x, int y, int face, int ornamentOrdinal,
        int keyIconIndex, out bool audible, out Func<bool, bool> undo)
    {
      audible = false;
      undo = null;
      if (keyIconIndex < 176 || keyIconIndex > 191 || face < 0 || face > 3
          || !_keyDoorSensors.TryGetValue(new Vector2Int(x, y), out var sensors)) return false;
      bool isLevelGoldPasskey = _originalDungeonLevel == 1 && keyIconIndex == GoldKeyIconIndex;
      DoorExportLocation match = null;
      foreach (var record in sensors)
      {
        var sensor = record.thing;
        if (record.cell != face || sensor.OrnamentOrdinal != ornamentOrdinal
            || _usedKeyDoorSensors.Contains(record)) continue;
        if (!isLevelGoldPasskey && (sensor.Type_Data >> 7) != keyIconIndex) continue;
        if (match != null) return false; // ambiguous target: do not consume the key
        match = record;
      }
      if (match == null) return false;
      var action = match.thing;
      if (!TryGetDoorData(action.TargetMapX, action.TargetMapY, out DoorData door)
          || door.IsMoving
          || door.CurrentState < 1 || door.CurrentState > 4) return false;
      // Same scheduler and sound steps as a door button; no button required.
      BeginDoorOpening(new Vector2Int(action.TargetMapX, action.TargetMapY), door, match);
      if (action.OnceOnly != 0) _usedKeyDoorSensors.Add(match);
      audible = action.Audible != 0;
      // D24Q: capture the exact sensor and door, not a second lookup by key type.
      // false = eligibility check; true = commit once.
      bool undone = false;
      undo = commit =>
      {
        if (undone || HasMovingDoors || door.CurrentState < 0 || door.CurrentState > 4
            || (PlayerX == action.TargetMapX && PlayerY == action.TargetMapY)) return false;
        if (!commit) return true;
        _usedKeyDoorSensors.Remove(match);
        if (door.CurrentState < 4)
        {
          door.Opening = false;
          door.Closing = true;
          door.OpeningElapsedSeconds = 0;
        }
        undone = true;
        return true;
      };
      return true;
    }

    public bool ActivatePartyEntrySensors(int x, int y)
    {
      bool audible = false;
      var plate = new Vector2Int(x, y);
      if (!_partyEntrySensors.TryGetValue(plate, out var sensors)) return false;
      foreach (var (sensor, alternate) in sensors)
      {
        if (!TryGetDoorData(sensor.TargetMapX, sensor.TargetMapY, out var door)) continue;
        var target = new Vector2Int(sensor.TargetMapX, sensor.TargetMapY);
        audible |= sensor.Audible != 0;
        if (alternate)
        {
          if (_lastPortcullisPlate != plate && TryToggleVerticalDoor(target, door))
            _lastPortcullisPlate = plate;
          continue;
        }
        if (!door.IsMoving && door.CurrentState >= 0 && door.CurrentState <= 4)
        {
          bool open = sensor.Effect == 0 || (sensor.Effect == 2 && door.CurrentState != 0);
          if (open && door.CurrentState != 0)
            BeginDoorOpening(target, door);
          else if (!open && door.CurrentState < 4)
          {
            door.Closing = true;
            door.OpeningElapsedSeconds = 0;
          }
        }
      }
      return audible;
    }

    // Advance one visible state per update; do not skip intermediate frames.
    // The host supplies elapsed time and the preview tick duration.
    public bool AdvanceDoorOpeningAnimations(double elapsedSeconds, int[] stepMilliseconds,
        Action onDoorStep = null, bool smoothVisual = false, Func<Vector2Int, DoorData, bool> tryCrushMonster = null)
    {
      if (elapsedSeconds <= 0 || stepMilliseconds == null || stepMilliseconds.Length != 4) return false;
      for (int i = 0; i < 4; i++)
        if (stepMilliseconds[i] <= 0) throw new ArgumentOutOfRangeException(nameof(stepMilliseconds));
      bool changed = false;
      foreach (var entry in _doors)
      {
        var door = entry.Value;
        if (!door.IsMoving) continue;
        bool closing = door.Closing;
        if (closing ? (door.CurrentState < 0 || door.CurrentState > 3)
                    : (door.CurrentState < 1 || door.CurrentState > 4))
        {
          door.Opening = false;
          door.Closing = false;
          _openingKeySensors.Remove(entry.Key);
          continue;
        }
        door.OpeningElapsedSeconds += elapsedSeconds;
        if (smoothVisual) changed = true;
        do
        {
          double secondsPerStep = stepMilliseconds[closing ? 3 - door.CurrentState : 4 - door.CurrentState] / 1000.0;
          if (door.OpeningElapsedSeconds < secondsPerStep) break;
          door.OpeningElapsedSeconds -= secondsPerStep;
          if (closing && tryCrushMonster?.Invoke(entry.Key, door) == true)
          {
            door.CurrentState = Math.Max(0, door.CurrentState - 1);
            door.OpeningElapsedSeconds = 0;
            changed = true;
            break;
          }
          door.CurrentState += closing ? 1 : -1;
          changed = true;
          if (closing && door.CurrentState == 4) door.Closing = false;
          if (!closing && door.CurrentState == 0)
          {
            door.Opening = false;
            RecordOpenedDoor(entry.Key);
          }
          onDoorStep?.Invoke();
        } while (smoothVisual && door.IsMoving);
      }
      return changed;
    }

    private readonly Dictionary<Vector2Int, DungeonFacing> _originalMonsterFacings =
        new Dictionary<Vector2Int, DungeonFacing>();

    public IReadOnlyDictionary<Vector2Int, DungeonFacing> OriginalMonsterFacings => _originalMonsterFacings;

    private readonly Dictionary<Vector2Int, DoorExportThing> _teleporters =
        new Dictionary<Vector2Int, DoorExportThing>();

    // The open teleporter on a square. False: none, or it is closed.
    public bool TryGetTeleporter(int x, int y, out Teleporter teleporter)
    {
      teleporter = default(Teleporter);
      DungeonTile tile = IsInside(x, y) ? GetTile(x, y) : null;
      if (tile == null || tile.SourceType != DungeonSourceTileType.Teleporter || (tile.Raw & 0x08) == 0
          || !_teleporters.TryGetValue(new Vector2Int(x, y), out DoorExportThing thing))
        return false;
      teleporter = new Teleporter {
        Level = TeleporterRules.TargetLevel(_originalDungeonLevel, x, y),
        X = thing.TargetMapX, Y = thing.TargetMapY, Rotation = thing.Rotation & 3,
        AbsoluteRotation = thing.AbsoluteRotation != 0,
        MovesParty = (thing.Scope & 2) != 0, Audible = thing.Audible != 0
      };
      return true;
    }

    // Owner 2027-01-02: floor plates that work pits, as in DOS.
    private sealed class PitPlate
    {
      public Vector2Int At, Pit;
      public DoorExportThing Sensor;
      public bool Known, Weighted;
    }

    private readonly List<PitPlate> _pitPlates = new List<PitPlate>();
    public bool HasPitPlates => _pitPlates.Count > 0;

    // What lies on a plate.
    public const int PlateParty = 1, PlateCreature = 2, PlateItem = 4;

    // Sensor types: 1 party, creature or item; 2 party or creature; 3 party.
    // Effects: 0 open, 1 close, 2 toggle, 3 hold (open while the plate is
    // weighted, closed when it is freed; "revert" swaps the two).
    // True: a pit changed. click: one of those plates is audible.
    public bool UpdatePitPlates(Func<Vector2Int, int> weightAt, out bool click)
    {
      click = false;
      bool changed = false;
      foreach (PitPlate plate in _pitPlates)
      {
        int type = plate.Sensor.Type_Data & 127;
        int on = weightAt(plate.At);
        bool weighted = (on & (type == 3 ? PlateParty
            : type == 2 ? PlateParty | PlateCreature
            : PlateParty | PlateCreature | PlateItem)) != 0;
        // Things already lying there when the level loads do not act again,
        // except on a hold plate, where that changes nothing.
        bool settled = !plate.Known && weighted && (on & PlateParty) == 0
            && plate.Sensor.Effect != 3;
        bool moved = weighted != plate.Weighted;
        plate.Known = true;
        plate.Weighted = weighted;
        if (!moved || settled) continue;
        bool trigger = weighted != (plate.Sensor.RevertEffect != 0);
        int effect = plate.Sensor.Effect;
        if (effect == 3) effect = trigger ? 0 : 1;
        else if (!trigger) continue;
        int now = GetTile(plate.Pit.x, plate.Pit.y).Raw & 0x08;
        int next = effect == 0 ? 0x08 : effect == 1 ? 0 : now ^ 0x08;
        if (next == now) continue;
        SetSwitchPit(plate.Pit.x, plate.Pit.y, next);
        changed = true;
        click |= plate.Sensor.Audible != 0;
      }
      return changed;
    }

    private void LoadOriginalDoorData(string json)
    {
      var root = JsonUtility.FromJson<DoorExportRoot>(json);
      if (root == null || root.map_info == null || root.located_things == null) return;
      _originalDungeonLevel = root.map_info.Level;
      // The open bit of every pit and teleporter is saved with the level.
      for (int x = 0; x < Width; x++)
        for (int y = 0; y < Height; y++)
          if (_tiles[x, y]?.SourceType == DungeonSourceTileType.Pit
              || _tiles[x, y]?.SourceType == DungeonSourceTileType.Teleporter)
            _initialSwitchPitOpenBits[new Vector2Int(x, y)] = _tiles[x, y].Raw & 0x08;
      foreach (var record in root.located_things)
      {
        if (record == null) continue;
        if (record.type == "Teleporter" && record.thing != null && IsInside(record.x, record.y))
          _teleporters[new Vector2Int(record.x, record.y)] = record.thing;
        if (record.type == "Creature" && record.thing != null && IsInside(record.x, record.y))
          _originalMonsterFacings[new Vector2Int(record.x, record.y)] =
              (DungeonFacing)(record.thing.Direction & 3);
        if (record.type != "Door") continue;
        if (record.thing == null || !IsInside(record.x, record.y))
          throw new InvalidOperationException("Invalid original door record.");
        var tile = GetTile(record.x, record.y);
        var thing = record.thing;
        if (tile == null || tile.SourceType != DungeonSourceTileType.Door || thing.Type < 0 || thing.Type > 1)
          throw new InvalidOperationException("Invalid original door tile/type at " + record.x + "," + record.y);
        var key = new Vector2Int(record.x, record.y);
        if (_doors.ContainsKey(key)) throw new InvalidOperationException("Duplicate original door record at " + key);
        _doors.Add(key, new DoorData
        {
          Type = thing.Type,
          GraphicSet = thing.Type == 0 ? root.map_info.DoorSet0 : root.map_info.DoorSet1,
          InitialState = tile.Raw & 7,
          CurrentState = tile.Raw & 7,
          OpensVertically = thing.Vertical != 0,
          HasButton = thing.Button != 0,
          OrnamentOrdinal = thing.OrnamentOrdinal,
          MeleeDestructible = thing.MeleeDestructible != 0,
          MagicDestructible = thing.MagicDestructible != 0
        });
      }
      foreach (var record in root.located_things)
      {
        if (record == null || record.type != "Sensor" || record.thing == null || !IsInside(record.x, record.y)) continue;
        int plateType = record.thing.Type_Data & 127;
        var pit = new Vector2Int(record.thing.TargetMapX, record.thing.TargetMapY);
        if (plateType >= 1 && plateType <= 3 && IsInside(pit.x, pit.y)
            && GetTile(record.x, record.y).SourceType != DungeonSourceTileType.Wall
            && GetTile(pit.x, pit.y).SourceType == DungeonSourceTileType.Pit)
          _pitPlates.Add(new PitPlate {
            At = new Vector2Int(record.x, record.y), Pit = pit, Sensor = record.thing });
      }
      foreach (var record in root.located_things)
      {
        if (record == null || record.type != "Sensor" || record.thing == null || !IsInside(record.x, record.y)) continue;
        var sensor = record.thing;
        // Type 1 permits a direct click, except for constant-pressure effects.
        if (GetTile(record.x, record.y).SourceType == DungeonSourceTileType.Wall
            && (sensor.Type_Data & 127) == 1 && sensor.Effect != 3 && sensor.OrnamentOrdinal > 0)
        {
          var ruleKey = (record.x, record.y, record.cell, sensor.OrnamentOrdinal);
          _wallSwitchPressRules.TryGetValue(ruleKey, out bool existingOnceOnly);
          _wallSwitchPressRules[ruleKey] = existingOnceOnly || sensor.OnceOnly != 0;
          if (sensor.LocalEffect == 0 && sensor.RevertEffect == 0 && sensor.Effect == 2
              && TryGetDoorData(sensor.TargetMapX, sensor.TargetMapY, out DoorData switchDoor))
          {
            var switchFace = (record.x, record.y, record.cell);
            var doorPosition = new Vector2Int(sensor.TargetMapX, sensor.TargetMapY);
            // Several independent targets on one face are outside the single-door preview action.
            _wallSwitchToggleDoors[switchFace] =
                _wallSwitchToggleDoors.TryGetValue(switchFace, out Vector2Int? existing) && existing != doorPosition
                ? (Vector2Int?)null : doorPosition;
          }
          else if (sensor.LocalEffect == 0 && sensor.RevertEffect == 0 && sensor.Effect == 2
              && IsInside(sensor.TargetMapX, sensor.TargetMapY)
              && GetTile(sensor.TargetMapX, sensor.TargetMapY).SourceType == DungeonSourceTileType.Pit)
          {
            var switchFace = (record.x, record.y, record.cell);
            var pitPosition = new Vector2Int(sensor.TargetMapX, sensor.TargetMapY);
            _initialSwitchPitOpenBits[pitPosition] = GetTile(pitPosition.x, pitPosition.y).Raw & 0x08;
            _wallSwitchTogglePits[switchFace] =
                _wallSwitchTogglePits.TryGetValue(switchFace, out Vector2Int? existing) && existing != pitPosition
                ? (Vector2Int?)null : pitPosition;
          }
        }
        // A key sensor is not a pressure plate. Retain the original packed
        // type/data and target only for the supported consuming open effect.
        int requiredIcon = sensor.Type_Data >> 7;
        if (GetTile(record.x, record.y).SourceType == DungeonSourceTileType.Wall
            && (sensor.Type_Data & 127) == 4 && requiredIcon >= 176 && requiredIcon <= 191
            && record.cell >= 0 && record.cell <= 3 && sensor.OrnamentOrdinal > 0
            && sensor.Value == 1 && sensor.LocalEffect == 0
            && sensor.RevertEffect == 0 && sensor.Effect == 0
            && TryGetDoorData(sensor.TargetMapX, sensor.TargetMapY, out DoorData target))
        {
          var wallKey = new Vector2Int(record.x, record.y);
          if (!_keyDoorSensors.TryGetValue(wallKey, out var keySensors))
            _keyDoorSensors.Add(wallKey, keySensors = new List<DoorExportLocation>());
          keySensors.Add(record);
        }
        // Load immediate, reusable party-entry door effects.
        if (GetTile(record.x, record.y).SourceType != DungeonSourceTileType.Floor
            || sensor.Type_Data != 3 || sensor.Value != 1 || sensor.LocalEffect != 0
            || sensor.RevertEffect != 0 || sensor.Effect < 0 || sensor.Effect > 2 || sensor.OnceOnly != 0
            || !TryGetDoorData(sensor.TargetMapX, sensor.TargetMapY, out _)) continue;
        var key = new Vector2Int(record.x, record.y);
        if (!_partyEntrySensors.TryGetValue(key, out var list))
          _partyEntrySensors.Add(key, list = new List<(DoorExportThing sensor, bool alternate)>());
        // Only the two Level 1 plates for this portcullis must alternate.
        bool alternate = _originalDungeonLevel == 1 && record.y == 15
            && (record.x == 2 || record.x == 3) && sensor.TargetMapX == 5 && sensor.TargetMapY == 15;
        list.Add((sensor, alternate));
      }
    }

    public string Name { get; private set; }

    public int Width { get; }
    public int Height { get; }

    public int PlayerX { get; private set; }
    public int PlayerY { get; private set; }
    public DungeonFacing PlayerFacing { get; private set; }

    public int StartX { get; private set; }
    public int StartY { get; private set; }
    public DungeonFacing StartFacing { get; private set; }

    public int EntranceX { get; private set; }
    public int EntranceY { get; private set; }

    public bool ExitRevealed { get; private set; }
    public int ExitX { get; private set; }
    public int ExitY { get; private set; }

    private DungeonMap(string name, int width, int height, bool restrictHallEntrance)
    {
      Name = name;
      _restrictHallEntrance = restrictHallEntrance;
      Width = width;
      Height = height;
      _tiles = new DungeonTile[width, height];
      // Only a Hall map has these special markers. Initialize from its data
      // after tiles and the party start have been loaded.
      EntranceX = -1;
      EntranceY = -1;
      ExitX = -1;
      ExitY = -1;
      ExitRevealed = false;
    }

    public static DungeonMap LoadFromJson(TextAsset mapJson)
    {
      if (mapJson == null)
      {
        throw new ArgumentNullException(nameof(mapJson));
      }

      return LoadFromJsonText(mapJson.text);
    }

    public static DungeonMap LoadFromJsonText(string json)
    {
      if (string.IsNullOrEmpty(json))
      {
        throw new ArgumentException(
            "Map JSON text is empty.",
            nameof(json)
        );
      }

      MapHeader header = JsonUtility.FromJson<MapHeader>(json);

      if (header == null
          || header.width <= 0
          || header.height <= 0)
      {
        DungeonMap rawGridMap = TryLoadRawTileGridMap(json);
        if (rawGridMap != null)
          return rawGridMap;

        throw new InvalidOperationException(
            "Map JSON is missing a valid width/height."
        );
      }

      string mapName = string.IsNullOrEmpty(header.name)
          ? "(unnamed)"
          : header.name;

      DungeonMap map = new DungeonMap(
          mapName,
          header.width,
          header.height,
        true // Legacy Hall JSON format.
      );

      map.LoadTiles(json);
      map.LoadOriginalDoorData(json);
      map.ApplyPlayerStartFromHeader(header);

      return map;
    }

    public DungeonTile GetTile(int x, int y)
    {
      return _tiles[x, y];
    }

    public bool IsInside(int x, int y)
    {
      return x >= 0 && y >= 0 && x < Width && y < Height;
    }

    public bool CanEnter(int x, int y)
    {
      if (!IsInside(x, y))
        return false;

      if (_restrictHallEntrance && x == EntranceX && y == EntranceY)
        return false;

      DungeonTile tile = _tiles[x, y];
      // A closed imaginary wall looks solid but accepts party movement.
      return tile.Type != DungeonTileType.Wall
          || (tile.SourceType == DungeonSourceTileType.FalseWall
              && (tile.Raw & 0x01) != 0);
    }

    // Owner 2027-01-01: moving doors no longer stop the party (D21 removed);
    // only the moving door's own square cannot be entered.
    public bool HasMovingDoors
    {
      get
      {
        foreach (var door in _doors.Values)
          if (door.IsMoving) return true;
        return false;
      }
    }

    // D20: gameplay movement uses live door state, not the original tile byte.
    // CanEnter remains geometric for explicit editor poses and map loading.
    public bool CanTraverseTo(int x, int y)
    {
      if (!CanEnter(x, y)) return false;
      if (GetTile(x, y).SourceType != DungeonSourceTileType.Door) return true;
      // Missing door data is not permission to walk through a door.
      if (!TryGetDoorData(x, y, out DoorData door)) return false;
      return !door.IsMoving && (door.CurrentState == 0 || door.CurrentState == 5);
    }

    public bool TryMoveBy(int deltaX, int deltaY)
    {
      int nextX = PlayerX + deltaX;
      int nextY = PlayerY + deltaY;

      if (!CanTraverseTo(nextX, nextY))
        return false;

      bool moved = nextX != PlayerX || nextY != PlayerY;
      PlayerX = nextX;
      PlayerY = nextY;
      if (moved) ActivatePartyEntrySensors(nextX, nextY);
      return true;
    }

    public bool TryGetStairsAtPlayer(out bool isUp)
    {
      isUp = false;

      if (!IsInside(PlayerX, PlayerY))
        return false;

      DungeonTile tile = GetTile(PlayerX, PlayerY);
      return tile != null && tile.TryGetStairsDirection(out isUp);
    }

    public void TurnLeft()
    {
      PlayerFacing = PlayerFacing switch
      {
        DungeonFacing.North => DungeonFacing.West,
        DungeonFacing.West => DungeonFacing.South,
        DungeonFacing.South => DungeonFacing.East,
        DungeonFacing.East => DungeonFacing.North,
        _ => PlayerFacing
      };
    }

    public void TurnRight()
    {
      PlayerFacing = PlayerFacing switch
      {
        DungeonFacing.North => DungeonFacing.East,
        DungeonFacing.East => DungeonFacing.South,
        DungeonFacing.South => DungeonFacing.West,
        DungeonFacing.West => DungeonFacing.North,
        _ => PlayerFacing
      };
    }

    // localX: -1 strafe left, +1 strafe right
    // localY: +1 forward, -1 backward
    public void GetWorldOffset(
        int localX,
        int localY,
        out int worldDx,
        out int worldDy)
    {
      GetForwardOffset(PlayerFacing, out int forwardX, out int forwardY);
      GetRightOffset(PlayerFacing, out int rightX, out int rightY);

      worldDx = forwardX * localY + rightX * localX;
      worldDy = forwardY * localY + rightY * localX;
    }

    // JSON maps use top-left origin with Y increasing downward.
    public static void GetForwardOffset(
        DungeonFacing facing,
        out int dx,
        out int dy)
    {
      switch (facing)
      {
        case DungeonFacing.North:
          dx = 0;
          dy = -1;
          break;
        case DungeonFacing.East:
          dx = 1;
          dy = 0;
          break;
        case DungeonFacing.South:
          dx = 0;
          dy = 1;
          break;
        case DungeonFacing.West:
          dx = -1;
          dy = 0;
          break;
        default:
          dx = 0;
          dy = 0;
          break;
      }
    }

    public static void GetRightOffset(
        DungeonFacing facing,
        out int dx,
        out int dy)
    {
      switch (facing)
      {
        case DungeonFacing.North:
          dx = 1;
          dy = 0;
          break;
        case DungeonFacing.East:
          dx = 0;
          dy = 1;
          break;
        case DungeonFacing.South:
          dx = -1;
          dy = 0;
          break;
        case DungeonFacing.West:
          dx = 0;
          dy = -1;
          break;
        default:
          dx = 0;
          dy = 0;
          break;
      }
    }

    public string BuildDebugMap()
    {
      string result = "";

      // Print top row (y = 0) first to match JSON top-left origin.
      for (int y = 0; y < Height; y++)
      {
        for (int x = 0; x < Width; x++)
        {
          result += _tiles[x, y].Type == DungeonTileType.Wall
              ? "#"
              : ".";
        }

        result += "\n";
      }

      return result;
    }

    // DUNGEON.DAT exports store an integer tile_grid instead of the
    // Hall width/height/tiles objects. Each cell is the original raw byte.
    // Bits 7-5 are the tile type, matching the Hall JSON "raw" field.
    private static DungeonMap TryLoadRawTileGridMap(string json)
    {
      List<int[]> rows = TryParseTileGrid(json);
      if (rows == null || rows.Count == 0 || rows[0].Length == 0)
        return null;

      int height = rows.Count;
      int width = 0;
      for (int y = 0; y < rows.Count; y++)
      {
        if (rows[y].Length > width)
          width = rows[y].Length;
      }

      int level = TryReadTopLevelInt(json, "level");
      string mapName = level > 0 ? "Level " + level : "Dungeon Level";
      DungeonMap map = new DungeonMap(mapName, width, height, level == 0);

      for (int y = 0; y < height; y++)
      {
        int[] row = rows[y];
        for (int x = 0; x < width; x++)
        {
          int raw = x < row.Length ? row[x] : 0;
          string typeName = RawTileTypeName(raw);
          map._tiles[x, y] = new DungeonTile
          {
            Type = ResolveTileGeometry(typeName, raw),
            SourceType = ParseSourceType(typeName),
            Raw = raw
          };
        }
      }

      map.LoadOriginalDoorData(json);

      // InitialPartyLocation belongs to the dungeon header, not each map.
      // The export repeats that header on all levels; only Level 0 uses it.
      if (level == 0)
      {
        Match location = Regex.Match(json, @"""InitialPartyLocation""\s*:\s*(\d+)");
        if (!location.Success || !ushort.TryParse(location.Groups[1].Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out ushort packed))
          throw new InvalidOperationException("DungeonMap: missing or invalid InitialPartyLocation.");
        int x = packed & 0x1F;
        int y = (packed >> 5) & 0x1F;
        DungeonFacing facing;
        switch ((packed >> 10) & 3)
        {
          case 0: facing = DungeonFacing.North; break;
          case 1: facing = DungeonFacing.East; break;
          case 2: facing = DungeonFacing.South; break;
          default: facing = DungeonFacing.West; break;
        }
        map.ApplyInitialPose(x, y, facing);
        return map;
      }

      // Direct level selection is an editor convenience, not a DOS game
      // start. Use the first usable stair in row-major order, facing out.
      // A real transition always overrides this with its exact linked stair.
      for (int y = 0; y < map.Height; y++)
        for (int x = 0; x < map.Width; x++)
          if (map.CanEnter(x, y) && map.TryResolveStairExitFacing(x, y, out DungeonFacing editorStartFacing))
          {
            map.ApplyInitialPose(x, y, editorStartFacing);
            return map;
          }
      throw new InvalidOperationException("DungeonMap: no usable staircase for direct level selection.");
    }

    private void ApplyInitialPose(int x, int y, DungeonFacing facing)
    {
      SetPlayerStart(x, y, facing);
      StartX = x;
      StartY = y;
      StartFacing = facing;
      if (!_restrictHallEntrance) return;

      // Preserve the Hall's entrance restriction without a global coordinate.
      // Its entrance door is immediately behind the authored starting pose.
      ExitX = x;
      ExitY = y;
      GetForwardOffset(facing, out int dx, out int dy);
      int entranceX = x - dx;
      int entranceY = y - dy;
      if (IsInside(entranceX, entranceY)
          && GetTile(entranceX, entranceY).SourceType == DungeonSourceTileType.Door)
      {
        EntranceX = entranceX;
        EntranceY = entranceY;
      }
    }

    // Stair axis comes from bit 3. The reconstructed DM routine tests the
    // north or east neighbour first, reversing for a wall or another stair.
    // Reject invalid/outside exits; do not guess a nearest stair or direction.
    public bool TryResolveStairExitFacing(int x, int y, out DungeonFacing facing)
    {
      facing = DungeonFacing.North;
      if (!IsInside(x, y) || !GetTile(x, y).TryGetStairsDirection(out _))
        return false;
      bool northSouth = (GetTile(x, y).Raw & 0x08) != 0;
      facing = northSouth ? DungeonFacing.North : DungeonFacing.East;
      GetForwardOffset(facing, out int dx, out int dy);
      if (IsStairExitWallOrStair(x + dx, y + dy))
      {
        facing = northSouth ? DungeonFacing.South : DungeonFacing.West;
        dx = -dx;
        dy = -dy;
      }
      return !IsStairExitWallOrStair(x + dx, y + dy);
    }

    private bool IsStairExitWallOrStair(int x, int y)
    {
      if (!IsInside(x, y)) return true;
      DungeonSourceTileType type = GetTile(x, y).SourceType;
      return type == DungeonSourceTileType.Wall || type == DungeonSourceTileType.Stairs;
    }

    private static string RawTileTypeName(int raw)
    {
      switch ((raw >> 5) & 7)
      {
        case 0: return "Wall";
        case 1: return "Floor";
        case 2: return "Pit";
        case 3: return "Stairs";
        case 4: return "Door";
        case 5: return "Teleporter";
        case 6: return "FalseWall";
        default: return "Unknown";
      }
    }

    private static int TryReadTopLevelInt(string json, string fieldName)
    {
      string token = "\"" + fieldName + "\"";
      int key = json.IndexOf(token, StringComparison.Ordinal);
      if (key < 0)
        return 0;

      int colon = json.IndexOf(':', key + token.Length);
      if (colon < 0)
        return 0;

      int i = colon + 1;
      while (i < json.Length && char.IsWhiteSpace(json[i]))
        i++;

      int start = i;
      if (i < json.Length && json[i] == '-')
        i++;
      while (i < json.Length && char.IsDigit(json[i]))
        i++;
      if (i == start || (json[start] == '-' && i == start + 1))
        return 0;

      return int.Parse(
          json.Substring(start, i - start),
          CultureInfo.InvariantCulture);
    }

    private static List<int[]> TryParseTileGrid(string json)
    {
      int key = json.IndexOf("\"tile_grid\"", StringComparison.Ordinal);
      if (key < 0)
        return null;

      int start = json.IndexOf('[', key);
      if (start < 0)
        return null;

      List<int[]> rows = new List<int[]>();
      int i = start + 1;
      int length = json.Length;
      while (i < length)
      {
        while (i < length && char.IsWhiteSpace(json[i]))
          i++;
        if (i >= length)
          return null;
        if (json[i] == ']')
          return rows;
        if (json[i] == ',')
        {
          i++;
          continue;
        }
        if (json[i] != '[')
          return null;

        i++;
        List<int> row = new List<int>();
        while (i < length)
        {
          while (i < length && char.IsWhiteSpace(json[i]))
            i++;
          if (i >= length)
            return null;
          if (json[i] == ']')
          {
            i++;
            break;
          }
          if (json[i] == ',')
          {
            i++;
            continue;
          }

          int numStart = i;
          if (json[i] == '-')
            i++;
          while (i < length && char.IsDigit(json[i]))
            i++;
          if (i == numStart || (json[numStart] == '-' && i == numStart + 1))
            return null;

          row.Add(int.Parse(
              json.Substring(numStart, i - numStart),
              CultureInfo.InvariantCulture));
        }

        rows.Add(row.ToArray());
      }

      return null;
    }

    private void LoadTiles(string json)
    {
      for (int y = 0; y < Height; y++)
      {
        for (int x = 0; x < Width; x++)
        {
          _tiles[x, y] = new DungeonTile
          {
            Type = DungeonTileType.Wall,
            SourceType = DungeonSourceTileType.Wall,
            Raw = 0
          };
        }
      }

      MatchCollection matches = TileRegex.Matches(json);

      foreach (Match match in matches)
      {
        int x = int.Parse(match.Groups["x"].Value);
        int y = int.Parse(match.Groups["y"].Value);
        int raw = int.Parse(match.Groups["raw"].Value);
        string typeName = match.Groups["type"].Value;

        if (!IsInside(x, y))
        {
          Debug.LogWarning(
              $"DungeonMap: Tile ({x},{y}) is outside " +
              $"{Width}x{Height}; skipped."
          );
          continue;
        }

        _tiles[x, y] = new DungeonTile
        {
          Type = ResolveTileGeometry(typeName, raw),
          SourceType = ParseSourceType(typeName),
          Raw = raw
        };
      }
    }

    private void ApplyPlayerStartFromHeader(MapHeader header)
    {
      // Explicit authored-map support remains; the old Hall fallback pose
      // is removed. Missing or invalid start data must fail visibly.
      if (!TryParsePlayerStart(header, out int x, out int y, out DungeonFacing facing))
        throw new InvalidOperationException("DungeonMap: missing or invalid authored playerStart.");
      ApplyInitialPose(x, y, facing);
    }

    private bool TryParsePlayerStart(
        MapHeader header,
        out int startX,
        out int startY,
        out DungeonFacing startFacing)
    {
      startX = 0;
      startY = 0;
      startFacing = DungeonFacing.North;

      if (header == null || header.playerStart == null)
        return false;

      PlayerStartData start = header.playerStart;
      if (!TryParseFacing(start.facing, out startFacing))
        return false;

      startX = start.x;
      startY = start.y;

      if (!CanEnter(startX, startY))
        return false;

      return true;
    }

    private static bool TryParseFacing(
        string facingName,
        out DungeonFacing facing)
    {
      facing = DungeonFacing.North;

      if (string.IsNullOrEmpty(facingName))
        return false;

      switch (facingName)
      {
        case "North":
          facing = DungeonFacing.North;
          return true;
        case "East":
          facing = DungeonFacing.East;
          return true;
        case "South":
          facing = DungeonFacing.South;
          return true;
        case "West":
          facing = DungeonFacing.West;
          return true;
        default:
          return false;
      }
    }

    private void SetPlayerStart(
        int x,
        int y,
        DungeonFacing facing)
    {
      if (!CanEnter(x, y))
      {
        throw new InvalidOperationException(
            $"DungeonMap: Start tile ({x},{y}) is not enterable."
        );
      }

      PlayerX = x;
      PlayerY = y;
      PlayerFacing = facing;
    }

    public void SetPlayerPose(
        int x,
        int y,
        DungeonFacing facing)
    {
      SetPlayerStart(x, y, facing);
    }

    public void SetExitRevealed(bool revealed)
    {
      ExitRevealed = revealed;
    }

    private static DungeonTileType ResolveTileGeometry(string typeName, int raw)
    {
      // Original false-wall open bit (0x04) exposes corridor geometry.
      // Preserve the original SourceType and raw flags for future sensors.
      if (typeName == "FalseWall" && (raw & 0x04) != 0)
        return DungeonTileType.Floor;
      return ConvertTileType(typeName);
    }

    private static DungeonTileType ConvertTileType(string typeName)
    {
      switch (typeName)
      {
        case "Wall":
        case "FalseWall":
        case "Special":
        case "Unknown":
          return DungeonTileType.Wall;

        case "Floor":
        case "Door":
        case "Teleporter":
        case "Stairs":
        case "Pit":
          return DungeonTileType.Floor;

        default:
          return DungeonTileType.Wall;
      }
    }

    private static DungeonSourceTileType ParseSourceType(string typeName)
    {
      switch (typeName)
      {
        case "Wall":
          return DungeonSourceTileType.Wall;
        case "Floor":
          return DungeonSourceTileType.Floor;
        case "Door":
          return DungeonSourceTileType.Door;
        case "Teleporter":
          return DungeonSourceTileType.Teleporter;
        case "Stairs":
          return DungeonSourceTileType.Stairs;
        case "Pit":
          return DungeonSourceTileType.Pit;
        case "FalseWall":
          return DungeonSourceTileType.FalseWall;
        case "Special":
          return DungeonSourceTileType.Special;
        case "Unknown":
          return DungeonSourceTileType.Unknown;
        default:
          return DungeonSourceTileType.Unknown;
      }
    }

    [Serializable]
    private class MapHeader
    {
      public string name;
      public int width;
      public int height;
      public PlayerStartData playerStart;
    }

    [Serializable]
    private class PlayerStartData
    {
      public int x;
      public int y;
      public string facing;
    }
  }
}
