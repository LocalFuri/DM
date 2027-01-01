using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using DM.Dungeon;

// ViewEdit-only near-party behaviour for stationary DOS monster test placements.
// Scope: near-party attacks and timing data for editor pursuit. No
// corner shifts, no damage. One attack sound per strike (data-driven). Behaviour values come from
// DosMonsterBehaviourData.json (CSBwin-derived research report 08); nothing
// is hard-coded per creature and missing data disables the animation (cyan,
// no fallback). Pure logic: the caller supplies time and party position.
public static class DosMonsterBehaviourPreview
{
  public const string DataPath = "Assets/Editor/DosMonsterBehaviourData.json";

  [Serializable] private sealed class Root
  {
    public int schemaVersion;
    public float secondsPerTick;
    public TypeRow[] types;
    public RestlessPatrolRow[] restlessPatrols;
  }

  [Serializable] private sealed class RestlessPatrolRow
  {
    public int type, level, x, y, otherX, otherY, gateX, gateY;
  }

  [Serializable] private sealed class TypeRow
  {
    public int type;
    public string name;
    public int sightDistance;      // MONSTERDESC "see"
    public int smell;              // MONSTERDESC scent strength
    public int aggressiveScentBonus; // Extra tiles when Aggressive is selected.
    public float aggressiveMoveSpeedMultiplier;
    public bool aggressiveAdjacentAwareness;
    public bool see360;            // flag "360"
    public bool canSeeInDark;
    public int attackRange;        // word14 bits 12-15 ("Shoot if >1" column)
    public int moveTicks;          // Zero keeps the creature stationary.
    public int attackTicks;        // "Atk ticks"
    public int moveToAttackDelay;  // "Delays" first value
    public int attackToMoveDelay;  // "Delays" second value
    public string attackSoundPath; // played once per strike; empty = silent type
    public string moveSoundPath;
  }

  private enum Phase { Idle, WaitingToAttack, ShowingAttack, Recovering }

  private sealed class State
  {
    public Phase phase = Phase.Idle;
    public double nextTick;
    public bool attacking;
    public bool frontMirrored;
    public double nextFrontMirrorTick;
  }

  private static Root data;
  private static DateTime? dataWriteTime;
  private static string dataError;
  private static readonly HashSet<string> reportedDiagnostics = new HashSet<string>();
  private static readonly Dictionary<string, State> states = new Dictionary<string, State>();
  private static readonly System.Random random = new System.Random();
  private static readonly System.Random frontMirrorRandom = new System.Random();
  private static double tickClock;      // fractional DM ticks since first update
  private static double lastRealTime = -1;

  public static string LastDiagnostic { get; private set; }

  // Set before Update: the tuned wait between attacks applies only then.
  public static bool Aggressive;

  // Sound assets for strikes that happened during the last Update call.
  // The caller plays them (it owns the editor audio helper). The list is
  // rebuilt on every Update call.
  private static readonly List<(string path, int level, int x, int y)> pendingStrikeSounds =
      new List<(string path, int level, int x, int y)>();
  public static IReadOnlyList<(string path, int level, int x, int y)> StrikeSoundsThisUpdate => pendingStrikeSounds;

  public static string Key(int level, int x, int y, int type)
  {
    return level + ":" + x + ":" + y + ":" + type;
  }

  // Forget all poses (level change, map reload, window disable).
  public static void Reset()
  {
    states.Clear();
    pendingStrikeSounds.Clear();
    lastRealTime = -1;
    tickClock = 0;
  }

  // Freeze Life: the frozen time must not be caught up afterwards.
  public static void Pause(double realTimeSeconds)
  {
    pendingStrikeSounds.Clear();
    if (lastRealTime >= 0) lastRealTime = realTimeSeconds;
  }

  public static void ReloadData()
  {
    dataWriteTime = null;
    data = null;
    dataError = null;
    LastDiagnostic = null;
    Reset();
  }

  // lightPaletteIndex: DM CurrentPalette (0 = brightest, 5 = darkest).
  public static bool TryGetPursuitSettings(int type, bool aggressive, int lightPaletteIndex,
      out int sightDistance, out int scentRange,
      out bool see360, out bool adjacentAwareness, out double moveDelay)
  {
    sightDistance = 0;
    scentRange = 0;
    see360 = false;
    adjacentAwareness = false;
    moveDelay = 0;
    if (!TryLoad()) return false;
    TypeRow row = Array.Find(data.types, r => r != null && r.type == type);
    if (row == null || row.moveTicks <= 0) return false;
    sightDistance = row.sightDistance;
    scentRange = (Mathf.Clamp(row.smell, 0, 15) + 1) / 2;
    see360 = row.see360;
    moveDelay = row.moveTicks * (double)data.secondsPerTick;
    if (aggressive)
    {
      DM.Dungeon.MonsterTuning.Row tuned = MonsterTuningStore.Get(type);
      sightDistance += tuned.sightBonus;
      adjacentAwareness = row.aggressiveAdjacentAwareness;
      if (scentRange > 0) scentRange += Mathf.Clamp(row.aggressiveScentBonus, 0, 3);
      if (tuned.moveWaitTicks > 0 && row.moveTicks > 0)
        moveDelay = tuned.moveWaitTicks * (double)data.secondsPerTick;
    }
    // CSBwin: darkness shortens sight by palette / 2, never below 1, unless the
    // creature sees in the dark. Scent is not affected.
    if (!row.canSeeInDark)
      sightDistance = Math.Max(1, sightDistance - lightPaletteIndex / 2);
    return true;
  }

  public static void ForgetAttack(int level, int x, int y, int type)
  {
    states.Remove(Key(level, x, y, type));
  }

  public static bool TryGetTurnDelay(out double delay)
  {
    delay = 0;
    if (!TryLoad()) return false;
    delay = UnityEngine.Random.Range(2, 6) * (double)data.secondsPerTick;
    return true;
  }

  public static string GetMoveSoundPath(int type)
  {
    return TryLoad() ? Array.Find(data.types, row => row != null && row.type == type)?.moveSoundPath : null;
  }

  public static bool TryGetRestlessPatrol(int type, int level, Vector2Int origin,
      out Vector2Int otherTile, out Vector2Int gate, out double secondsPerTick)
  {
    otherTile = default;
    gate = default;
    secondsPerTick = 0;
    if (!TryLoad() || data.restlessPatrols == null) return false;
    foreach (RestlessPatrolRow row in data.restlessPatrols)
    {
      if (row == null || row.type != type || row.level != level || row.x != origin.x || row.y != origin.y)
        continue;
      otherTile = new Vector2Int(row.otherX, row.otherY);
      gate = new Vector2Int(row.gateX, row.gateY);
      secondsPerTick = data.secondsPerTick;
      return Math.Abs(otherTile.x - origin.x) + Math.Abs(otherTile.y - origin.y) == 1;
    }
    return false;
  }

  // Pose to draw. Placements without behaviour data keep their authored flag.
  public static bool IsAttacking(int level, int x, int y, int type, bool authoredAttacking)
  {
    return states.TryGetValue(Key(level, x, y, type), out State s) ? s.attacking : authoredAttacking;
  }

  public static bool IsFrontMirrored(int level, int x, int y, int type)
  {
    return states.TryGetValue(Key(level, x, y, type), out State s) && s.frontMirrored;
  }

  // Advance all placements on the party's level. Returns true when any drawn
  // pose changed, so the caller recomposes the viewport only then.
  // placements: (level, x, y, type, facing) of single-creature placements.
  // lightPaletteIndex: DM CurrentPalette (0 = brightest); pass 0 when unknown.
  public static bool Update(double realTimeSeconds, int partyLevel, int partyX, int partyY,
      IEnumerable<(int level, int x, int y, int type, DungeonFacing facing, bool canAttack)> placements, int lightPaletteIndex,
      bool partyCanBeAttacked)
  {
    pendingStrikeSounds.Clear();
    if (!TryLoad()) return false;
    if (lastRealTime < 0) lastRealTime = realTimeSeconds;
    double elapsed = Math.Max(0, realTimeSeconds - lastRealTime);
    lastRealTime = realTimeSeconds;
    tickClock += elapsed / data.secondsPerTick;

    bool changed = false;
    foreach (var p in placements)
    {
      if (p.level != partyLevel) continue;
      TypeRow t = Array.Find(data.types, r => r != null && r.type == p.type);
      if (t == null) continue; // no behaviour data: authored pose stays, no fallback
      string key = Key(p.level, p.x, p.y, p.type);
      if (!states.TryGetValue(key, out State s)) states[key] = s = new State();
      bool was = s.attacking;
      bool inReach = partyCanBeAttacked && p.canAttack
          && CanAttackParty(t, p.x, p.y, p.facing, partyX, partyY, lightPaletteIndex);
      Step(s, t, inReach);
      if (!was && s.attacking && !string.IsNullOrEmpty(t.attackSoundPath))
        pendingStrikeSounds.Add((t.attackSoundPath, p.level, p.x, p.y));
      changed |= was != s.attacking;
      if (s.attacking)
      {
        s.frontMirrored = false;
        s.nextFrontMirrorTick = 0;
      }
      else if (tickClock >= s.nextFrontMirrorTick)
      {
        if (s.nextFrontMirrorTick > 0)
        {
          bool mirrored = frontMirrorRandom.Next(2) != 0;
          if (mirrored != s.frontMirrored && Math.Abs(p.x - partyX) + Math.Abs(p.y - partyY) <= 4)
            changed = true;
          s.frontMirrored = mirrored;
        }
        s.nextFrontMirrorTick = tickClock + Math.Max(1, t.moveToAttackDelay + frontMirrorRandom.Next(2));
      }
    }
    return changed;
  }

  private static void Step(State s, TypeRow t, bool inReach)
  {
    if (!inReach)
    {
      // Party left: drop back to the standing pose immediately.
      s.phase = Phase.Idle;
      s.attacking = false;
      return;
    }
    if (s.phase == Phase.Idle)
    {
      // First contact: move-to-attack delay before the first strike.
      // Owner 2026-12-31: none in CodeRed mode (Monster + only).
      s.phase = Phase.WaitingToAttack;
      s.nextTick = Aggressive && !MonsterTuningStore.IsDos(t.type) ? tickClock
          : tickClock + Math.Max(1, t.moveToAttackDelay + random.Next(2)) * AttackWaitFactor(t);
      return;
    }
    // At most one transition per editor frame keeps poses visible.
    if (tickClock < s.nextTick) return;
    switch (s.phase)
    {
      case Phase.WaitingToAttack:
      case Phase.Recovering:
        // B-phase: attackRange <= random(16)+1 decides the strike, evaluated
        // only at the B moment (never per editor frame).
        if (t.attackRange > random.Next(16) + 1)
        {
          s.phase = Phase.Recovering;
          s.nextTick = tickClock + AttackPeriod(t) * AttackWaitFactor(t);
          break;
        }
        s.attacking = true;
        s.phase = Phase.ShowingAttack;
        s.nextTick = tickClock + Math.Max(1, t.attackToMoveDelay + random.Next(2));
        break;
      case Phase.ShowingAttack:
        // A-phase: pose update clears the attack bit.
        s.attacking = false;
        s.phase = Phase.Recovering;
        s.nextTick = tickClock + AttackPeriod(t) * AttackWaitFactor(t);
        break;
    }
  }

  // Report 08 sections 5 and 7 (CSBwin Blocked + B-timer attack test).
  private static bool CanAttackParty(TypeRow t, int mx, int my, DungeonFacing facing, int px, int py, int light)
  {
    int dx = px - mx, dy = py - my;
    if (dx != 0 && dy != 0) return false;                 // same row or column only
    int distance = Math.Abs(dx) + Math.Abs(dy);
    if (distance == 0) return false;
    int sight = t.canSeeInDark ? t.sightDistance : t.sightDistance - light / 2;
    sight = Math.Max(1, sight);
    if (distance > sight) return false;
    if (distance > t.attackRange) return false;
    // Distance <= 1 is always an open path; longer ranges would need the
    // TestDirectPathOpen walk, which this helper does not implement.
    if (distance > 1) return false;
    if (t.see360) return true;
    switch (facing)
    {
      case DungeonFacing.North: return dy < 0;
      case DungeonFacing.East: return dx > 0;
      case DungeonFacing.South: return dy > 0;
      case DungeonFacing.West: return dx < 0;
      default: return false;
    }
  }

  // The tuned wait as a share of the DOS wait, so the random spread stays.
  private static double AttackWaitFactor(TypeRow t)
  {
    int ticks = Aggressive ? MonsterTuningStore.Get(t.type).attackWaitTicks : 0;
    return ticks > 0 && t.attackTicks > 0 ? ticks / (double)t.attackTicks : 1.0;
  }

  // attackTicks + random(0..3) - 1, plus (random&7)-2 when attackTicks > 15.
  private static int AttackPeriod(TypeRow t)
  {
    int delay = t.attackTicks + random.Next(4) - 1;
    if (t.attackTicks > 15) delay += random.Next(8) - 2;
    return Math.Max(1, delay);
  }

  private static bool TryLoad()
  {
    try
    {
      DateTime stamp = File.GetLastWriteTimeUtc(DataPath);
      if (dataWriteTime != stamp)
      {
        ReloadData();
        dataWriteTime = stamp;
      }
      if (data != null) return true;
      if (dataError != null) return false;
      if (!File.Exists(DataPath)) throw new FileNotFoundException("missing", DataPath);
      Root loaded = JsonUtility.FromJson<Root>(File.ReadAllText(DataPath));
      if (loaded == null || loaded.schemaVersion != 1 || loaded.types == null
          || loaded.secondsPerTick <= 0f || float.IsNaN(loaded.secondsPerTick) || float.IsInfinity(loaded.secondsPerTick))
        throw new InvalidDataException("invalid schema");
      foreach (TypeRow r in loaded.types)
        if (r == null || r.sightDistance < 0 || r.attackRange < 1 || r.attackTicks < 1
            || r.moveToAttackDelay < 0 || r.attackToMoveDelay < 0)
          throw new InvalidDataException("invalid type row " + (r == null ? "null" : r.name));
      data = loaded;
      return true;
    }
    catch (Exception e)
    {
      dataError = e.Message;
      LastDiagnostic = "MONSTER BEHAVIOUR: " + DataPath + " — " + e.Message + " (animation disabled, no fallback)";
      if (reportedDiagnostics.Add(LastDiagnostic))
        Debug.Log("<color=cyan>" + LastDiagnostic + "</color>");
      return false;
    }
  }
}
