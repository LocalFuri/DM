using System.Collections.Generic;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using UnityEditor;
using UnityEngine;
using PreviewAttribute = DM.Champions.ChampionAttribute;

// Part of ViewportLayoutEditor (partial class). Melee actions of the action menu
// against the monster straight ahead. The formulas are in
// Assets/Scripts/Champions/MeleeDamageRules.cs.
// Not built yet: monster reaction and fear, dropped monster possessions,
// breaking doors.
public partial class ViewportLayoutEditor
{
  // Luck changes as it is used (DOS). Not saved.
  [System.NonSerialized] private Dictionary<string, int> previewChampionLuck;

  // Returns false when there was no monster the champion could attack: DOS then
  // halves the action's experience and cooldown.
  private bool PerformPreviewMeleeAttack(HeroDefinition hero, int partySlot, string actionName,
      MeleeDamageRules.Action action)
  {
    int facing = (int)previewFacing;
    int x = previewX + (facing == 1 ? 1 : facing == 3 ? -1 : 0);
    int y = previewY + (facing == 2 ? 1 : facing == 0 ? -1 : 0);

    // DOS: the action's own stamina (+0 or 1) is paid even without a target.
    int staminaCost = action.Stamina + Random.Range(0, 2);
    try
    {
      // Formation place relative to the party facing: 0, 1 front; 2, 3 back.
      int place = partyFormationPositions[partySlot];
      if (place >= 2 && IsLivingChampionAtPlace(place == 2 ? 1 : 0))
      {
        ShowActionDamageBurst(-1); // DOS: -1 writes CAN'T REACH instead
        return false;
      }
      DosMonsterPlacementRow monster = FindPreviewMonsterAt(x, y);
      if (monster == null) return false;
      if (monster.health == null || monster.health.Length < monster.count
          || monster.type < 0 || monster.type >= MeleeDamageRules.MonsterTypeCount)
      {
        Debug.LogError("MELEE: no health or type data for the monster at " + x + "," + y + ".");
        return false;
      }
      MeleeDamageRules.Monster stats = TunedMonsterStats(monster.type);

      System.Enum.TryParse(monster.facing, true, out DungeonFacing monsterFacing);
      int member = MeleeDamageRules.TargetMember(monster.cells, monster.count,
          stats.HorizontalSize, (int)monsterFacing, facing, (place + facing) & 3);
      if (member < 0) return false;
      bool disrupt = actionName == "DISRUPT";
      if (disrupt && !stats.NonMaterial) return false;

      if (!TryBuildPreviewAttacker(hero, out MeleeDamageRules.Attacker attacker)) return false;
      MeleeDamageRules.Result result = MeleeDamageRules.Swing(attacker, action, stats,
          MeleeDamageRules.LevelDifficulty(previewDungeonLevel), disrupt,
          skill => GetDosSkillMastery(hero, skill), count => Random.Range(0, count));
      previewChampionLuck[hero.Name] = result.Luck;
      staminaCost += result.SwingStamina;

      int healthBefore = monster.health[member];
      if (result.HitExperience > 0)
        AwardChampionSkillExperience(partySlot, action.Skill, result.HitExperience);
      if (!stats.Invincible && healthBefore != ushort.MaxValue && result.Damage > 0)
      {
        if (healthBefore <= result.Damage) RemovePreviewMonsterMember(monster, member);
        else monster.health[member] = healthBefore - result.Damage;
      }
      if (result.Damage > 0) ShowActionDamageBurst(result.Damage);
      ShowInfo(result.Missed ? hero.Name + " MISSED" : hero.Name + ": " + result.Damage + " DAMAGE");
      return true;
    }
    finally
    {
      SpendPreviewChampionStamina(hero, staminaCost);
    }
  }

  // DOS FlashAttackDamage: a burst with the damage number covers the action
  // area (icons or menu), then the action icons come back. Owner 2027-01-02: time
  // and sizes as CSBwin (15 vertical blanks, about 0.25 s; three sizes).
  private const double ActionDamageBurstSeconds = 0.25;
  [System.NonSerialized] private Texture2D actionDamageBurstArt;
  [System.NonSerialized] private int actionDamageShown;
  [System.NonSerialized] private double actionDamageUntil;

  private bool IsActionDamageBurstShown =>
      GameTime < actionDamageUntil;

  private void ShowActionDamageBurst(int damage)
  {
    actionDamageShown = damage;
    actionDamageUntil = GameTime + ActionDamageBurstSeconds;
    EditorApplication.update -= ExpireActionDamageBurst;
    EditorApplication.update += ExpireActionDamageBurst;
  }

  private void ExpireActionDamageBurst()
  {
    if (IsActionDamageBurstShown) return;
    EditorApplication.update -= ExpireActionDamageBurst;
    PresentEditModePreviewToGameView();
    RepaintGameViews();
  }

  private void PaintActionDamageBurst(Color32[] pixels, Dictionary<char, Color32[]> glyphs)
  {
    Color32 cyan = DungeonViewportLightPalettes[0][4];
    if (actionDamageShown < 0)
    {
      // DOS _FlashAttackDamage: black action area, cyan text at 242,100.
      for (int y = 0; y < PreviewActionAreaHeight; y++)
        for (int x = 0; x < PreviewActionAreaWidth; x++)
          SetChampionSheetPixel(pixels, PreviewActionAreaX + x, PreviewActionAreaY + y,
              new Color32(0, 0, 0, 255));
      // NEED AMMO (-2) is two characters shorter, so it starts 6 px further right.
      DrawPreviewStatusLine(pixels, glyphs, actionDamageShown == -2 ? "NEED AMMO" : "CAN'T REACH",
          97, cyan, screenX: actionDamageShown == -2 ? 248 : 242);
      return;
    }
    Texture2D art = LoadSpellArt(ref actionDamageBurstArt,
        "Assets/Art/Effects/Damage_burst_outline_88x45.png");
    if (actionDamageShown > 40)
      // The art is 88 wide, one more than the menu: it starts one pixel further left.
      BlitPartyHudTexture(pixels, art, PreviewActionAreaX - 1, PreviewActionAreaY);
    else
      PaintShrunkDamageBurst(pixels, art, actionDamageShown > 15);
    string number = actionDamageShown.ToString();
    DrawPreviewStatusLine(pixels, glyphs, number, 97, cyan,
        screenX: 274 - 3 * number.Length);
  }

  // CSBwin shrinks the 96 x 45 burst to 64 x 37 (16 to 40 damage) or 42 x 37
  // (up to 15). The 88 wide art lacks the 8 black columns on the left.
  private void PaintShrunkDamageBurst(Color32[] pixels, Texture2D texture, bool medium)
  {
    if (texture == null || !texture.isReadable) return;
    const int sourceWidth = 96, sourceHeight = 45, leftMargin = 8, height = 37;
    int width = medium ? 64 : 42, left = medium ? 242 : 251, top = 81;
    Color32 black = new Color32(0, 0, 0, 255);
    for (int y = 0; y < PreviewActionAreaHeight; y++)
      for (int x = 0; x < PreviewActionAreaWidth; x++)
        SetChampionSheetPixel(pixels, PreviewActionAreaX + x, PreviewActionAreaY + y, black);
    Color32[] art = texture.GetPixels32();
    int stepX = DosSixBitStep(sourceWidth, width), stepY = DosSixBitStep(sourceHeight, height);
    for (int y = 0; y < height; y++)
    {
      int sourceY = DosSixBitSample(stepY, y, sourceHeight);
      for (int x = 0; x < width; x++)
      {
        int sourceX = DosSixBitSample(stepX, x, sourceWidth) - leftMargin;
        if (sourceX < 0) continue;
        Color32 pixel = art[(sourceHeight - 1 - sourceY) * texture.width + sourceX];
        if (pixel.a != 0) SetChampionSheetPixel(pixels, left + x, top + y, pixel);
      }
    }
  }

  private bool IsLivingChampionAtPlace(int place)
  {
    for (int slot = 0; slot < partyFormationPositions.Length; slot++)
    {
      if (partyFormationPositions[slot] != place) continue;
      HeroDefinition other = GetResurrectedPartyChampion(slot);
      return other != null && GetPreviewChampionHealth(other) > 0;
    }
    return false;
  }

  private bool TryBuildPreviewAttacker(HeroDefinition hero, out MeleeDamageRules.Attacker attacker)
  {
    if (previewChampionLuck == null) previewChampionLuck = new Dictionary<string, int>();
    int startingLuck = hero.Attributes.Luck;
    attacker = new MeleeDamageRules.Attacker
    {
      Strength = GetPreviewChampionAttribute(hero, PreviewAttribute.Strength),
      Dexterity = GetPreviewChampionAttribute(hero, PreviewAttribute.Dexterity),
      Stamina = GetChampionStaminaTenths(hero),
      MaximumStamina = GetPreviewChampionMaximumStamina(hero),
      Load = GetChampionCurrentLoadTenths(hero),
      MaximumLoad = GetChampionMaximumLoadTenths(hero),
      Luck = previewChampionLuck.TryGetValue(hero.Name, out int luck) ? luck : startingLuck,
      MinimumLuck = Mathf.Min(10, startingLuck),
      MaximumLuck = startingLuck
    };
    Vector2Int hand = GetPreviewActionSlot(hero);
    string item = GetActionHandItemName(hero, hand.x, hand.y);
    if (string.IsNullOrEmpty(item)) return true;
    // Loader names such as "Storm" are listed under their item-table name.
    string tableName = TryGetThrowWeaponData(item, out _)
        ? item : ResolveChampionInventorySpriteKey(item);
    // Dungeon names whose values are listed under another name: the same place
    // in the order of the 46 DOS weapon types.
    switch (NormalizeChampionAssetKey(item))
    {
      case "THEFIRESTAFFA": tableName = "The Firestaff"; break;
      case "DRAGONFANG": tableName = "The Inquisitor"; break;
      case "SERPENTSTAFF": tableName = "The Conduit"; break;
    }
    attacker.ItemWeight = GetWorldItemLoadTenths(tableName);
    if (!TryGetThrowWeaponData(tableName, out ThrowWeaponData data))
    {
      Debug.LogError("MELEE: no item data for '" + item + "'; no attack.");
      return false;
    }
    attacker.IsWeapon = data.isWeapon;
    attacker.WeaponStrength = data.strength;
    attacker.WeaponClass = data.itemClass;
    string key = NormalizeChampionAssetKey(item);
    attacker.DiamondEdge = key == "DIAMONDEDGE";
    attacker.Hardcleave = key == "HARDCLEAVE";
    attacker.VorpalBlade = key == "VORPALBLADE";
    return true;
  }

  private void RemovePreviewMonsterMember(DosMonsterPlacementRow monster, int dead)
  {
    int position = monster.cells == 255 ? dosMonsterPreviewData.centerPosition
        : (((monster.cells >> (2 * dead)) & 3) - (int)previewFacing) & 3;
    if (renderedDosLevel == previewDungeonLevel && renderedDosX == previewX
        && renderedDosY == previewY && renderedDosFacing == previewFacing
        && renderedMonsterCloudAnchors.TryGetValue((monster, position), out var anchor))
      SpawnMonsterDeathCloud(anchor);

    DropPreviewMonsterRemains(monster, dead);

    int survivors = 0, cells = 0;
    for (int member = 0; member < monster.count; member++)
    {
      if (member == dead) continue;
      monster.health[survivors] = monster.health[member];
      cells |= ((monster.cells >> (2 * member)) & 3) << (2 * survivors);
      survivors++;
    }
    if (monster.cells != 255) monster.cells = cells;
    monster.count = survivors;
    if (survivors == 0)
    {
      DefeatPreviewMonster(monster);
      DropPreviewMonsterCarried(monster);
    }
    lastDoorVisualSignature = null;
    RefreshEditModePreview();
  }

  // Action and swing costs are in the same tenths as the stored stamina
  // (CSBwin AdjustStamina). DOS: what is missing below zero comes off health at
  // half the amount.
  private void SpendPreviewChampionStamina(HeroDefinition hero, int tenths)
  {
    int left = GetChampionStaminaTenths(hero) - tenths;
    previewChampionStamina[hero.Name] = Mathf.Max(0, left);
    int lost = left < 0 ? -left / 2 : 0;
    if (lost <= 0) return;
    int health = GetPreviewChampionHealth(hero);
    // Exhaustion does not kill here: death handling for it is not built.
    previewChampionHealth[hero.Name] = Mathf.Max(1, health - lost);
  }
}
