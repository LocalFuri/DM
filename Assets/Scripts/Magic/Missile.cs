namespace DM.Magic
{
  using DM.Dungeon;

  /// <summary>
  /// A flying spell missile (rune missile, thrown weapon, or monster
  /// missile) as described in Research_Results/Magic/
  /// Generic_Spell_and_Projectile_Research.md, section 3 ("Flight").
  ///
  /// This project's dungeon model has no sub-tile "corner" concept (see
  /// DungeonMap: positions are plain tile X/Y with a DungeonFacing), so
  /// flight here is simplified to one whole tile per tick in Direction,
  /// instead of the original's quarter-tile corner stepping. Range/decay/
  /// damage bookkeeping follows the original exactly.
  /// </summary>
  public sealed class Missile
  {
    public int X;
    public int Y;
    public DungeonFacing Direction;

    // Both clamped to 0..255, matching the DOS fields they come from.
    public int RangeRemaining;
    public int Damage;

    // Subtracted from RangeRemaining and Damage each tick after the first.
    public int Decay;

    public SpellEffect Effect;

    // Set true for a missile whose research-doc type is explicitly marked
    // "non-material" (e.g. Weaken Nonmaterial Beings, 0xff83). Informs
    // damage rules later; this system does not apply damage itself.
    public bool IsNonMaterialMissile;

    public bool IsAlive { get; internal set; } = true;

    // DOS skips decay on the first step (MissileTimer function 48).
    internal bool PendingFirstTick = true;

    // Used to detect "stairs following stairs", which blocks movement.
    internal DungeonSourceTileType? LastTileSourceType;

    // Free for the caller to use, e.g. to remember who cast it.
    public object UserData;
  }
}
