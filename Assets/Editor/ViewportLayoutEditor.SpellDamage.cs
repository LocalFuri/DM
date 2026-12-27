using System;
using DM.Champions;
using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Fire, lightning and poison spell
// damage against monsters. The formulas are in
// Assets/Scripts/Champions/SpellDamageRules.cs.
// Not built yet: monster reaction and fear.
public partial class ViewportLayoutEditor
{
  private static int SpellRandom(int count) => UnityEngine.Random.Range(0, count);

  private bool TryGetSpellTarget(int level, int x, int y,
      out DosMonsterPlacementRow monster, out MeleeDamageRules.Monster stats)
  {
    stats = default;
    monster = level == previewDungeonLevel ? FindPreviewMonsterAt(level, x, y) : null;
    if (monster == null) return false;
    if (monster.health == null || monster.health.Length < monster.count
        || monster.type < 0 || monster.type >= MeleeDamageRules.MonsterTypeCount)
    {
      Debug.LogError("SPELL DAMAGE: no health or type data for the monster at " + x + "," + y + ".");
      return false;
    }
    stats = TunedMonsterStats(monster.type);
    return true;
  }

  // TEMPORARY diagnostic (2026-12-27, fireball passes the screamer): one line
  // per square the spell flies over. Remove when the cause is known.
  private static string lastSpellTrace;

  private void TraceSpellFlight(SpellMissile missile, int x, int y)
  {
    string key = missile.GetHashCode() + ":" + x + "," + y;
    if (key == lastSpellTrace) return;
    lastSpellTrace = key;
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(missile.level, x, y);
    Debug.Log("SPELL TRACE: level " + missile.level + " square " + x + "," + y + ", flying "
        + missile.direction + ", " + (missile.right ? "right" : "left") + " side, "
        + (monster == null ? "no monster" : monster.name + " count " + monster.count
            + " cells " + monster.cells));
  }

  // A flying fireball, lightning bolt, poison bolt or poison cloud that reaches
  // a monster in its own column: damages that monster and bursts there.
  private bool TryHitMonsterWithSpell(SpellMissile missile, double now)
  {
    if (missile.weaken || missile.openDoor || IsOnLaunchSquare(missile)) return false;
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    int x = missile.originX + fx * (missile.halfSteps / 2);
    int y = missile.originY + fy * (missile.halfSteps / 2);
    TraceSpellFlight(missile, x, y);
    if (!TryGetSpellTarget(missile.level, x, y, out var monster, out var stats)) return false;

    Enum.TryParse(monster.facing, true, out DungeonFacing monsterFacing);
    // Cells relative to the flight direction: near then far in the caster's column.
    int member = -1;
    foreach (int relative in missile.right ? new[] { 2, 1 } : new[] { 3, 0 })
    {
      member = SpellDamageRules.MemberAtCell(monster.cells, monster.count,
          stats.HorizontalSize, (int)monsterFacing, (relative + (int)missile.direction) & 3);
      if (member >= 0) break;
    }
    if (member < 0) return false;

    int missileDamage = Mathf.Max(0,
        SpellDamageRules.LaunchDamage - (missile.launchRange - missile.range));
    bool fireball = !missile.poison && !missile.lightning;
    if (fireball && monster.type == SpellDamageRules.BlackFlameType)
    {
      // A Black Flame swallows the fireball and grows stronger.
      monster.health[member] = Mathf.Min(SpellDamageRules.BlackFlameMaximumHealth,
          monster.health[member] + SpellDamageRules.ImpactStrength(
              false, missile.range, missileDamage, SpellRandom));
      missile.level = -1; // not drawn, removed on the next update
      missile.nextTime = now;
      return true;
    }
    if (stats.NonMaterial) return false; // the spell flies through

    // Burst in the monster's square (the measured views need the odd half step).
    missile.halfSteps |= 1;
    int damage = 0;
    if (!missile.cloud)
      damage = missile.poison
          ? SpellDamageRules.PoisonBoltDamage(monster.type, missile.range, stats.Defense, SpellRandom)
          : SpellDamageRules.DirectDamage(missile.lightning, missile.range, missileDamage,
              stats.Defense, SpellRandom);
    if (damage > 0)
    {
      bool killed = DamageSpellTargetMember(monster, stats, member, damage);
      ShowInfo("SPELL HIT: " + damage + " DAMAGE" + (killed ? ", KILLED" : ""));
    }
    ExplodeSpellMissile(missile, now);
    return true;
  }

  // Fireball and lightning explosions damage every member of the group.
  private void DamageMonstersByExplosion(SpellMissile missile)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    if (!TryGetSpellTarget(missile.level, missile.originX + fx * (missile.halfSteps / 2),
            missile.originY + fy * (missile.halfSteps / 2), out var monster, out var stats))
      return;
    int explosion = missile.lightning
        ? FireDamageRules.LightningExplosionDamage(missile.range, SpellRandom)
        : FireDamageRules.ExplosionDamage(missile.range, SpellRandom);
    if (explosion <= 0) return;
    DamageSpellTargetGroup(monster, stats, SpellDamageRules.ExplosionGroupDamage(
        monster.type, stats.NonMaterial, explosion, SpellRandom), "EXPLOSION");
  }

  private void DamageMonstersByPoisonCloud(SpellMissile missile)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    if (!TryGetSpellTarget(missile.level, missile.originX + fx * (missile.halfSteps / 2),
            missile.originY + fy * (missile.halfSteps / 2), out var monster, out var stats))
      return;
    DamageSpellTargetGroup(monster, stats,
        SpellDamageRules.PoisonCloudDamage(monster.type, missile.range, SpellRandom), "POISON CLOUD");
  }

  // From the last member down, so a death does not move the ones still to hit.
  private void DamageSpellTargetGroup(DosMonsterPlacementRow monster,
      MeleeDamageRules.Monster stats, int damage, string source)
  {
    if (damage <= 0) return;
    string hits = "";
    int killed = 0;
    for (int member = monster.count - 1; member >= 0; member--)
    {
      int own = SpellDamageRules.GroupMemberDamage(damage, SpellRandom);
      if (own <= 0) continue;
      if (DamageSpellTargetMember(monster, stats, member, own)) killed++;
      hits += " " + own;
    }
    if (hits.Length > 0)
      ShowInfo(source + ":" + hits + " DAMAGE" + (killed > 0 ? ", " + killed + " KILLED" : ""));
  }

  private bool DamageSpellTargetMember(DosMonsterPlacementRow monster,
      MeleeDamageRules.Monster stats, int member, int damage)
  {
    int health = monster.health[member];
    if (stats.Invincible || health == ushort.MaxValue) return false;
    // TEMPORARY diagnostic, remove with TraceSpellFlight.
    Debug.Log("SPELL TRACE: " + monster.name + " takes " + damage + " damage, health "
        + health + " -> " + System.Math.Max(0, health - damage));
    if (health > damage)
    {
      monster.health[member] = health - damage;
      return false;
    }
    RemovePreviewMonsterMember(monster, member);
    return true;
  }
}
