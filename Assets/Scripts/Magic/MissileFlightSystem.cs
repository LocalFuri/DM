using System;
using System.Collections.Generic;
using DM.Dungeon;
using UnityEngine;

namespace DM.Magic
{
  /// <summary>
  /// The generic missile stepping/timer core shared by every spell missile
  /// (rune missiles like Lightning Bolt and Weaken Nonmaterial Beings,
  /// thrown weapons, monster missiles) — see Research_Results/Magic/
  /// Generic_Spell_and_Projectile_Research.md, section 3 ("Flight") and
  /// Timer.cpp's MissileTimer.
  ///
  /// This is only the flight core: it moves missiles tile-by-tile, applies
  /// range/decay/damage, and stops at walls, closed doors, map edges, and
  /// stairs-to-stairs — then reports what happened through events. It does
  /// NOT know about monsters, the party, or spell effects; there is no
  /// combat or monster system in this project yet. Hook
  /// <see cref="MissileEnteredTile"/> to test for an impact once that
  /// exists (party/monster presence, hit chance, damage application,
  /// triggering NonmaterialHitFlash, etc.) — call
  /// <see cref="Missile.IsAlive"/> = false from within the handler (or a
  /// future RemoveMissile call) to stop it there.
  ///
  /// There is no game-tick/timer loop in the project yet either, so this
  /// class does not drive itself: call <see cref="Tick"/> once per game
  /// tick from wherever that loop ends up living.
  /// </summary>
  public sealed class MissileFlightSystem
  {
    private readonly List<Missile> missiles = new List<Missile>();

    public IReadOnlyList<Missile> Missiles => missiles;

    /// <summary>Raised after a missile successfully moves into a new tile.</summary>
    public event Action<Missile> MissileEnteredTile;

    /// <summary>Raised when a missile is stopped by a closed door.</summary>
    public event Action<Missile> MissileBlockedByDoor;

    /// <summary>Raised when a missile is stopped by a wall, map edge, or stairs-to-stairs.</summary>
    public event Action<Missile> MissileBlockedByTerrain;

    /// <summary>Raised when a missile runs out of range.</summary>
    public event Action<Missile> MissileExpired;

    public Missile Launch(
        int x,
        int y,
        DungeonFacing direction,
        int range,
        int damage,
        int decay,
        SpellEffect effect,
        bool isNonMaterialMissile = false)
    {
      var missile = new Missile
      {
        X = x,
        Y = y,
        Direction = direction,
        RangeRemaining = Mathf.Clamp(range, 0, 255),
        Damage = Mathf.Clamp(damage, 0, 255),
        // The decay field is a signed 4-bit value in the original
        // (word8 bits 12-15); it is always used as a positive subtractor,
        // and a missile with 0 decay would never lose range, so clamp to
        // at least 1 here.
        Decay = Mathf.Max(1, decay),
        Effect = effect,
        IsNonMaterialMissile = isNonMaterialMissile
      };
      missiles.Add(missile);
      return missile;
    }

    public void RemoveMissile(Missile missile)
    {
      missile.IsAlive = false;
    }

    /// <summary>Advance every live missile by one tick.</summary>
    public void Tick(DungeonMap map)
    {
      for (int i = missiles.Count - 1; i >= 0; i--)
      {
        Missile missile = missiles[i];
        if (!missile.IsAlive)
        {
          missiles.RemoveAt(i);
          continue;
        }

        StepMissile(map, missile);

        if (!missile.IsAlive)
          missiles.RemoveAt(i);
      }
    }

    private void StepMissile(DungeonMap map, Missile missile)
    {
      if (missile.PendingFirstTick)
      {
        // DOS skips decay on the first step (MissileTimer function 48,
        // Timer.cpp 232-235).
        missile.PendingFirstTick = false;
      }
      else
      {
        if (missile.RangeRemaining <= missile.Decay)
        {
          Expire(missile);
          return;
        }
        missile.RangeRemaining -= missile.Decay;
        missile.Damage = Mathf.Max(0, missile.Damage - missile.Decay);
      }

      int nextX = missile.X;
      int nextY = missile.Y;
      switch (missile.Direction)
      {
        case DungeonFacing.North: nextY -= 1; break;
        case DungeonFacing.South: nextY += 1; break;
        case DungeonFacing.East: nextX += 1; break;
        case DungeonFacing.West: nextX -= 1; break;
      }

      // Map edge or solid wall (CanEnter already allows an open false
      // wall through, matching party movement rules).
      if (!map.IsInside(nextX, nextY) || !map.CanEnter(nextX, nextY))
      {
        BlockByTerrain(missile);
        return;
      }

      DungeonTile nextTile = map.GetTile(nextX, nextY);

      // "Stairs following stairs" is rejected (Timer.cpp 334-339).
      if (missile.LastTileSourceType == DungeonSourceTileType.Stairs
          && nextTile.SourceType == DungeonSourceTileType.Stairs)
      {
        BlockByTerrain(missile);
        return;
      }

      // A closed door stops the missile here. Bashing it open (as a
      // fireball or 0xff82 cloud would) is a combat-system concern, out
      // of scope for this flight core.
      if (map.TryGetDoorData(nextX, nextY, out DungeonMap.DoorData door)
          && door.CurrentState == 0 && !door.Opening)
      {
        MissileBlockedByDoor?.Invoke(missile);
        Expire(missile);
        return;
      }

      missile.X = nextX;
      missile.Y = nextY;
      missile.LastTileSourceType = nextTile.SourceType;
      MissileEnteredTile?.Invoke(missile);
    }

    private void BlockByTerrain(Missile missile)
    {
      MissileBlockedByTerrain?.Invoke(missile);
      Expire(missile);
    }

    private void Expire(Missile missile)
    {
      missile.IsAlive = false;
      MissileExpired?.Invoke(missile);
    }
  }
}
