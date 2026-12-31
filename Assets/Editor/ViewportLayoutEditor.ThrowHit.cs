using DM.Champions;
using DM.Dungeon;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). A thrown object that reaches a
// monster hits it and drops there. The formulas are in
// Assets/Scripts/Champions/ThrownHitRules.cs. Not built yet: weapons staying
// stuck in a monster, monster reaction.
public partial class ViewportLayoutEditor
{
  // Called for each flight step after the first. True: the flight ends here.
  private bool TryHitMonsterWithThrownItem(SuspendedThrownItem item)
  {
    if (item.strikePower <= 0) return false;
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(item.level, item.tileX, item.tileY);
    if (monster?.health == null || monster.health.Length < monster.count
        || monster.type < 0 || monster.type >= MeleeDamageRules.MonsterTypeCount)
      return false;
    MeleeDamageRules.Monster stats = TunedMonsterStats(monster.type);
    if (stats.NonMaterial) return false; // flies through
    System.Enum.TryParse(monster.facing, true, out DungeonFacing facing);
    int member = ThrownHitRules.MemberAt(monster.cells, monster.count, stats.HorizontalSize,
        (int)facing, ThrowCornerIndex(item.landingCorner));
    if (member < 0) return false;

    // Loader names such as "Storm" are listed under their item-table name.
    string table = TryGetThrowWeaponData(item.itemType, out _)
        ? item.itemType : ResolveChampionInventorySpriteKey(item.itemType);
    int kinetic = TryGetThrowWeaponData(table, out ThrowWeaponData data) && data.isWeapon
        ? data.kineticEnergy : -1;
    int damage = ThrownHitRules.Damage(kinetic, GetWorldItemLoadTenths(table),
        item.flightEnergy, item.strikePower, stats.Defense,
        count => Random.Range(0, count));
    ShowInfo("THROWN " + item.itemType + ": " + damage + " DAMAGE");
    // Owner 2026-12-31: the same damage burst in the action area as for melee.
    if (damage > 0) ShowActionDamageBurst(damage);

    int health = monster.health[member];
    if (!stats.Invincible && health != ushort.MaxValue && damage > 0)
    {
      if (health <= damage) RemovePreviewMonsterMember(monster, member);
      else monster.health[member] = health - damage;
    }
    return true;
  }
}
