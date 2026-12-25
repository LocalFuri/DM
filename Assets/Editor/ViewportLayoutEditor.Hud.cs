using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Magic;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Message area, spell runes, caster name, action icons.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void ShowDosMessageAreaLine(string text, Color32 ink, bool partySleeping = false,
      Color32? background = null)
  {
    double now = GameTime;
    dosMessageAreaLines.RemoveAll(line => line.expiresAt <= now);
    if (dosMessageAreaLines.Count == DosMessageAreaCapacity)
      dosMessageAreaLines.RemoveAt(0);
    int expiryTicks = partySleeping ? DosMessageAreaSleepingRowExpiryTicks : DosMessageAreaRowExpiryTicks;
    double expiresAt = now + expiryTicks * DosMessageAreaSecondsPerTick;
    if (dosMessageAreaLines.Count > 0)
      expiresAt = System.Math.Max(expiresAt, dosMessageAreaLines[dosMessageAreaLines.Count - 1].expiresAt);
    dosMessageAreaLines.Add((text, ink, background ?? DungeonViewportLightPalettes[0][0], expiresAt));
    EditorApplication.update -= ExpireDosMessageAreaLines;
    EditorApplication.update += ExpireDosMessageAreaLines;
  }

  private void ExpireDosMessageAreaLines()
  {
    double now = GameTime;
    int removed = dosMessageAreaLines.RemoveAll(line => line.expiresAt <= now);
    if (dosMessageAreaLines.Count == 0) EditorApplication.update -= ExpireDosMessageAreaLines;
    if (removed > 0) PresentEditModePreviewToGameView();
  }

  private void DrawDosMessageArea(Color32[] pixels)
  {
    if (pixels == null || dosMessageAreaLines.Count == 0) return;
    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();
    int top = DosMessageAreaLastRowTop - (dosMessageAreaLines.Count - 1) * DosMessageAreaRowHeight;
    foreach (var line in dosMessageAreaLines)
    {
      FillChampionSheetRect(pixels, 0, top, PreviewWidth, DosMessageAreaRowHeight, line.background);
      DrawPreviewStatusLine(pixels, glyphs, line.text, top + 1, line.ink, screenX: 0);
      top += DosMessageAreaRowHeight;
    }
  }

  // Action area menu (DOS layout measured from the owner's screenshot, 2026-12-09):
  // area x 233..319, y 77..121 cyan; header y 77..84 with the champion name in
  // black at (235,79) and a black PASS box x 278..319 with cyan "PASS" at (291,78);
  // three black action rows x 234..318, 11 px high from y 86 every 12 px, with
  // cyan action names at x 241, y 89 + 12 * row.
  // Owner rule 2026-12-09 (DOS manual: blank button for a non-action object):
  // nothing in the weapon hand -> empty hand icon and the hand menu;
  // a weapon or an item with its own menu -> its icon (and its menu);
  // any other item (apple, ...) -> blank cyan box, not clickable.
  // Owner rule 2026-12-15: a Ven Potion (poison bomb) held in EITHER hand is
  // offered in the action box with THROW. An item with its own menu in the action
  // (right) hand keeps priority; otherwise a Ven Potion in the ready (left) hand
  // is the action item. Every other case is the action hand, as before.
  private static bool IsVenPotionName(string name) =>
      NormalizeChampionAssetKey(name) == "VENPOTION";

  private Vector2Int GetPreviewActionSlot(HeroDefinition hero)
  {
    var right = new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
    if (hero == null) return right;
    string rightName = GetActionHandItemName(hero, right.x, right.y);
    if (!string.IsNullOrEmpty(rightName)
        && (IsVenPotionName(rightName) || IsActionIconItem(rightName)))
      return right;
    var left = new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY);
    return IsVenPotionName(GetActionHandItemName(hero, left.x, left.y)) ? left : right;
  }

  private string GetPreviewActionItemName(HeroDefinition hero)
  {
    Vector2Int slot = GetPreviewActionSlot(hero);
    return GetActionHandItemName(hero, slot.x, slot.y);
  }

  private bool IsPreviewActionHandEmpty(HeroDefinition hero)
  {
    return string.IsNullOrEmpty(GetPreviewActionItemName(hero));
  }

  private bool IsPreviewActionHandBlank(HeroDefinition hero, out string itemName)
  {
    itemName = GetPreviewActionItemName(hero);
    return !string.IsNullOrEmpty(itemName) && !IsActionIconItem(itemName);
  }

  private Texture2D GetPreviewActionIcon(HeroDefinition hero, out string itemName)
  {
    itemName = GetPreviewActionItemName(hero);
    if (string.IsNullOrEmpty(itemName))
      return AssetDatabase.LoadAssetAtPath<Texture2D>(ActionEmptyHandAssetPath);
    Vector2Int slot = GetPreviewActionSlot(hero);
    return GetPartyHandIcon(hero, slot.x, slot.y, weaponsOnly: true);
  }

  private HeroDefinition GetPreviewActingChampion()
  {
    if (previewActingChampionSlot < 0) return null;
    HeroDefinition hero = GetResurrectedPartyChampion(previewActingChampionSlot);
    if (hero == null || hero.Resources == null || GetPreviewChampionHealth(hero) <= 0)
    {
      previewActingChampionSlot = -1;
      return null;
    }
    return hero;
  }

  // Actions offered for the champion's action hand: the hand menu for an empty hand
  // (or a non-weapon), a weapon's menu from PreviewWeaponActionMenus, else none.
  private string[] GetPreviewActionMenuActions(HeroDefinition hero)
  {
    if (IsPreviewActionHandEmpty(hero)) return PreviewEmptyHandActions;
    string key = NormalizeChampionAssetKey(GetPreviewActionItemName(hero));
    if (!PreviewWeaponActionMenus.TryGetValue(key, out string[] actions)) return null;
    // DOS: a row appears once the champion's mastery in that action's skill
    // reaches the row's level; the rows below move up.
    var offered = new List<string>(actions.Length);
    for (int row = 0; row < actions.Length; row++)
    {
      // LIGHTNING is left out once the charges are used up (owner 2026-12-24).
      if (actions[row] == "LIGHTNING" && !HasActionHandItemCharge(hero, key)) continue;
      int needed = GetPreviewActionMinimumMastery(actions, row);
      if (needed == 0 || GetDosSkillMastery(hero, PreviewActionSkill[actions[row]]) >= needed)
        offered.Add(actions[row]);
    }
    return offered.ToArray();
  }

  // False only for an item with a known charge count that has none left.
  private bool HasActionHandItemCharge(HeroDefinition hero, string key)
  {
    if (!PreviewItemInitialCharges.TryGetValue(key, out int initial)) return true;
    string id = GetHandItemInstanceId(hero);
    int charges = id != null && previewItemCharges.TryGetValue(id, out int left) ? left : initial;
    return charges > 0;
  }

  private static int GetPreviewActionMinimumMastery(string[] menu, int row)
  {
    return PreviewActionMinimumMastery.TryGetValue(string.Join(",", menu), out int[] needed)
        ? needed[row] : 0;
  }

  private void PaintPreviewActionMenu(Color32[] pixels)
  {
    HeroDefinition hero = GetPreviewActingChampion();
    string[] actions = hero != null ? GetPreviewActionMenuActions(hero) : null;
    if (actions == null) return;
    // Copy of the sheet font with the DOS action-menu K measured from the screenshot;
    // the shared sheet font K (#...# / #..#. / ###..) is left unchanged.
    var glyphs = new Dictionary<char, Color32[]>(BuildChampionSheetStatusGlyphs());
    AddChampionSheetPatternGlyph(glyphs, 'K', "#..#." + "#.#.." + "##..." + "#.#.." + "#..#.");
    Color32 cyan = DungeonViewportLightPalettes[0][4];
    Color32 black = DungeonViewportLightPalettes[0][0];
    // DOS (owner screenshot, TIGGY THROW/BASH): the cyan panel ends one line below the
    // last offered action; rows that are not available stay black (blank).
    FillChampionSheetRect(pixels, PreviewActionAreaX, PreviewActionAreaY,
        PreviewActionAreaWidth, 9 + 12 * actions.Length, cyan);
    FillChampionSheetRect(pixels, 278, 77, 42, 8, black);
    DrawChampionSheetTextWithInk(pixels, glyphs, 235, 79,
        GetPreviewChampionDisplayName(hero.Name).ToUpperInvariant(), black, preserveBackground: true);
    DrawChampionSheetTextWithInk(pixels, glyphs, 291, 78, "PASS", cyan, preserveBackground: true);
    for (int row = 0; row < actions.Length; row++)
    {
      FillChampionSheetRect(pixels, 234, 86 + row * 12, 85, 11, black);
      DrawChampionSheetTextWithInk(pixels, glyphs, 241, 89 + row * 12,
          actions[row], cyan, preserveBackground: true);
    }
  }

  private bool IsPreviewActionDisabled(string championName)
  {
    return previewActionDisabledUntil.TryGetValue(championName, out double until)
        && GameTime < until;
  }

  private void StartPreviewActionCooldown(string championName, int ticks)
  {
    if (ticks <= 0) return;
    previewActionDisabledUntil[championName] =
        GameTime + ticks * PreviewDosClockTickSeconds;
    EditorApplication.update -= UpdatePreviewActionCooldowns;
    EditorApplication.update += UpdatePreviewActionCooldowns;
  }

  // Redraws when a cooldown ends, then unregisters once none is running.
  private void UpdatePreviewActionCooldowns()
  {
    double now = GameTime;
    List<string> expired = null;
    foreach (var entry in previewActionDisabledUntil)
      if (now >= entry.Value)
      {
        if (expired == null) expired = new List<string>();
        expired.Add(entry.Key);
      }
    if (expired == null) return;
    foreach (string name in expired) previewActionDisabledUntil.Remove(name);
    if (previewActionDisabledUntil.Count == 0)
      EditorApplication.update -= UpdatePreviewActionCooldowns;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  // Disabled action box: black checkerboard over the 20x35 box (DOS shading;
  // exact DOS shaded area still to be compared with a screenshot).
  private void ShadePreviewActionBox(Color32[] pixels, int left)
  {
    Color32 black = DungeonViewportLightPalettes[0][0];
    for (int y = 86; y < 121; y++)
      for (int x = left; x < left + 20; x++)
        if (((x + y) & 1) == 0) SetChampionSheetPixel(pixels, x, y, black);
  }

  // Action THROW (owner 2026-12-10): the item in the action hand flies forward
  // exactly like an item thrown from the cursor (apple etc.): same flight,
  // landing, throw sound and impact sound. Left formation side (positions 0, 3)
  // throws on the left flight path, right side (1, 2) on the right one.
  // fromReadyHand: SHOOT launches the ammunition from the ready hand instead.
  private bool TryThrowActionHandItem(HeroDefinition acting, int partySlot,
      bool fromReadyHand = false, bool awardThrowingExperience = true)
  {
    Vector2Int actionSlot = GetPreviewActionSlot(acting);
    string thrownKey = fromReadyHand ? null
        : NormalizeChampionAssetKey(GetActionHandItemName(acting, actionSlot.x, actionSlot.y));
    // Owner rule 2026-12-15: a Ven Potion thrown from the action menu acts like
    // casting Oh Ven: the flask is used up and the poison missile flies at once,
    // lands as the standing Poison Cloud. Its range is the potion's power.
    if (!fromReadyHand && thrownKey == "VENPOTION")
    {
      string bombId = GetHandItemInstanceId(acting, actionSlot.x, actionSlot.y);
      int bombPower = 120; // power level 3 if the record is missing
      if (bombId != null && previewPotionPower != null
          && previewPotionPower.TryGetValue(bombId, out int storedBombPower))
        bombPower = storedBombPower;
      UseUpActionHandItem(acting, actionSlot);
      if (HasAnyItemOnCursor()) return false;
      PlayItemThrowSound(); // the usual starting sound of a thrown item
      LaunchFireball(partySlot, Mathf.Clamp(bombPower, 21, 255),
          GetPreviewChampionMaximumMana(acting), PotionRules.PowerLevel(bombPower),
          poison: true, cloud: true);
      if (awardThrowingExperience)
        AwardThrowingExperience(partySlot, "Ven Potion", fromActionMenu: true);
      return true;
    }
    if (!(fromReadyHand
        ? TryPickActionHandItemOntoCursor(acting, ChampionSheetLeftHandX, ChampionSheetLeftHandY)
        : TryPickActionHandItemOntoCursor(acting, actionSlot.x, actionSlot.y))) return false;
    int position = partySlot >= 0 && partySlot < partyFormationPositions.Length
        ? partyFormationPositions[partySlot] : 1;
    float throwX = position == 1 || position == 2 ? 160f : 80f;
    if (!TryThrowHeldItemFromViewport(throwX, 100f))
    {
      Debug.LogWarning("ACTION THROW: " + acting.Name
          + " could not throw; the item is on the cursor.");
      PresentEditModePreviewToGameView();
      return false;
    }
    // A throw against the front wall drops silently and is already released.
    CaptureSuspendedThrowRelease(100f, partySlot, awardThrowingExperience);
    if (thrownKey != null && ChampionAutoAmmoItems.Contains(thrownKey))
      ReloadAttackHandFromAmmoSlots(acting, thrownKey);
    return true;
  }

  // Owner 2026-12-10: after throwable ammunition (star, dart, arrow, dagger,
  // rock) has left the attack hand by THROW, the next throwable item from the
  // six ammunition slots replaces it: the same item type first, otherwise any
  // throwable item; last slot first (reverse of the auto-placement order).
  private void ReloadAttackHandFromAmmoSlots(HeroDefinition thrower, string thrownKey)
  {
    if (thrower == null || HasAnyItemOnCursor()
        || !IsChampionHandEmpty(thrower.Name, ChampionSheetRightHandX, ChampionSheetRightHandY))
      return;
    for (int pass = 0; pass < 2; pass++)
      for (int i = ChampionAutoAmmoSlots.Length - 1; i >= 0; i--)
      {
        Vector2Int slot = ChampionAutoAmmoSlots[i];
        string key = NormalizeChampionAssetKey(GetActionHandItemName(thrower, slot.x, slot.y));
        if (!ChampionAutoAmmoItems.Contains(key) || (pass == 0 && key != thrownKey)) continue;
        if (!TryPickActionHandItemOntoCursor(thrower, slot.x, slot.y)) return;
        if (!TryAutoPlaceHeldAmmo(thrower.Name,
                new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY)))
          Debug.LogWarning("ATTACK HAND RELOAD: " + thrower.Name
              + " could not reload; the item is on the cursor.");
        return;
      }
  }

  // SHOOT (sling, owner 2026-12-10): fires the ammunition from the ready hand
  // (left hand on screen) forward on the THROW flight; the ammunition leaves
  // the hand. Without suitable ammunition 'NEED AMMO' appears in the action
  // area (owner 2026-12-25), nothing flies and no cooldown starts.
  private bool ShootWithActionHandWeapon(HeroDefinition acting, int partySlot)
  {
    string weapon = NormalizeChampionAssetKey(GetActionHandItemName(acting));
    string ammo = NormalizeChampionAssetKey(GetActionHandItemName(acting,
        ChampionSheetLeftHandX, ChampionSheetLeftHandY));
    if (!PreviewShootAmmunition.TryGetValue(weapon, out string[] allowed)
        || System.Array.IndexOf(allowed, ammo) < 0)
    {
      // Owner 2026-12-25: in the action area, not in the message lines.
      ShowActionDamageBurst(-2); // DOS: -2 writes NEED AMMO
      return false;
    }
    // DOS: a shot gains SHOOT experience (Hud action click), not throwing experience.
    if (!TryThrowActionHandItem(acting, partySlot, fromReadyHand: true,
        awardThrowingExperience: false)) return false;
    ReloadReadyHandFromPouches(acting, allowed);
    return true;
  }

  // Owner 2026-12-10: after a shot the ready hand reloads automatically from
  // the ammunition slots (ChampionAutoAmmoSlots) with matching ammunition,
  // last slot first, so the slots empty in the reverse order of the
  // auto-placement. Uses the normal pickup and the ammo auto-placement, which
  // puts launcher ammunition into the empty ready hand first.
  private void ReloadReadyHandFromPouches(HeroDefinition shooter, string[] allowed)
  {
    if (shooter == null || HasAnyItemOnCursor()
        || !IsChampionHandEmpty(shooter.Name, ChampionSheetLeftHandX, ChampionSheetLeftHandY))
      return;
    for (int i = ChampionAutoAmmoSlots.Length - 1; i >= 0; i--)
    {
      Vector2Int pouch = ChampionAutoAmmoSlots[i];
      string ammo = NormalizeChampionAssetKey(GetActionHandItemName(shooter, pouch.x, pouch.y));
      if (System.Array.IndexOf(allowed, ammo) < 0) continue;
      if (!TryPickActionHandItemOntoCursor(shooter, pouch.x, pouch.y)) return;
      if (!TryAutoPlaceHeldAmmo(shooter.Name))
        Debug.LogWarning("AMMO RELOAD: " + shooter.Name
            + " could not reload; the ammunition is on the cursor.");
      return;
    }
  }

  // FREEZE LIFE (magical boxes): the box in the action hand is used up, like
  // eaten food (Location "Consumed"); the action box then shows the empty hand.
  // The caller plays Magic03.wav (owner 2026-12-10). The freeze effect on
  // creatures (blue 30, green 125 ticks) is not implemented yet.
  private void UseUpActionHandItem(HeroDefinition acting, Vector2Int? fromSlot = null)
  {
    if (!(fromSlot.HasValue
        ? TryPickActionHandItemOntoCursor(acting, fromSlot.Value.x, fromSlot.Value.y)
        : TryPickActionHandItemOntoCursor(acting))) return;
    ItemInstance physical = null;
    if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0)
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source != null && source.StartingItems != null
          && previewHeldChampionItemIndex < source.StartingItems.Count)
        physical = EnsureChampionItemInstance(previewHeldChampionName,
            previewHeldChampionItemIndex,
            GetChampionStartingItemName(source.StartingItems[previewHeldChampionItemIndex]),
            previewHeldChampionSourceSlot);
      if (physical != null)
        previewReceivedChampionItems.Remove(ChampionItemSourceKey(
            previewHeldChampionName, previewHeldChampionItemIndex));
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    else if (!string.IsNullOrEmpty(previewHeldFloorItemId))
    {
      previewItemInstances.TryGetValue(previewHeldFloorItemId, out physical);
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    if (physical != null)
      MoveItemInstance(physical, "Consumed");
    else
      Debug.LogError("FREEZE LIFE: item instance not found; the box was removed from the hand.");
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
  }

  private bool TryHandlePreviewActionAreaClick(float x, float y)
  {
    if (championSheetVisible || HasAnyItemOnCursor()
        || x < PreviewActionAreaX || x >= PreviewActionAreaX + PreviewActionAreaWidth
        || y < PreviewActionAreaY || y >= PreviewActionAreaY + PreviewActionAreaHeight)
      return false;
    // The damage burst covers the action area: nothing under it can be clicked.
    if (IsActionDamageBurstShown) return true;

    HeroDefinition acting = GetPreviewActingChampion();
    string[] actingActions = acting != null ? GetPreviewActionMenuActions(acting) : null;
    if (acting != null && actingActions == null) previewActingChampionSlot = -1;
    else if (acting != null)
    {
      if (x >= 278f && y < 85f)
        previewActingChampionSlot = -1;
      else
        for (int row = 0; row < actingActions.Length; row++)
        {
          float top = 86 + row * 12;
          if (x < 234f || x >= 319f || y < top || y >= top + 11f) continue;
          // Melee actions hurt the monster ahead (PerformPreviewMeleeAttack). Actions without
          // an effect yet play the sound, start the cooldown and close the menu.
          // THROW launches the action-hand item forward and uses the throw sound instead.
          string action = actingActions[row];
          bool performed = true;
          int healedSteps = 0;
          bool noTarget = false; // melee with nothing to hit: half cooldown and experience
          if (action == "THROW" && TryThrowActionHandItem(acting, previewActingChampionSlot)) { }
          else if (action == "SHOOT")
            performed = ShootWithActionHandWeapon(acting, previewActingChampionSlot);
          // Wand (owner 2026-12-10): HEAL turns the user's mana into his own
          // health (no charges); SPELLSHIELD uses one wand charge (no shield
          // effect yet); CALM has no effect yet. Nothing spent = no cooldown.
          else if (action == "HEAL")
            performed = HealChampionWithMana(acting, out healedSteps);
          // Only items with a known charge count (Wand) spend a charge.
          else if (action == "SPELLSHIELD" && PreviewItemInitialCharges.ContainsKey(
              NormalizeChampionAssetKey(GetPreviewActionItemName(acting))))
            performed = UsePartySpellShieldAction(acting);
          // Only items with a known charge count (Storm Ring) fire the bolt.
          else if (action == "LIGHTNING" && PreviewItemInitialCharges.ContainsKey(
              NormalizeChampionAssetKey(GetPreviewActionItemName(acting))))
            performed = ShootActionHandLightning(acting, previewActingChampionSlot);
          // Flamitt (other FIREBALL weapons have no known charge count yet).
          else if (action == "FIREBALL" && PreviewItemInitialCharges.ContainsKey(
              NormalizeChampionAssetKey(GetPreviewActionItemName(acting))))
            performed = ShootActionHandFireball(acting, previewActingChampionSlot);
          // Firestaff only: other FIRESHIELD items use charges, not set up yet.
          else if (action == "FIRESHIELD" && NormalizeChampionAssetKey(
              GetPreviewActionItemName(acting)).StartsWith("THEFIRESTAFF", System.StringComparison.Ordinal))
            performed = UsePartyFireShieldAction(acting);
          else if (action == "LIGHT" && PreviewItemInitialCharges.ContainsKey(
              NormalizeChampionAssetKey(GetPreviewActionItemName(acting))))
            performed = UseLightAction(acting);
          else if (action == "INVOKE")
            InvokeFirestaffAction(acting, previewActingChampionSlot);
          else if (action == "FUSE")
            FuseFirestaffAction();
          else if (action == "FLUXCAGE")
            UseFluxcageAction();
          else if (action == "WINDOW")
            UseWindowAction();
          else if (action == "FREEZE LIFE")
          {
            // Only a magical box is used up; the Eye of Time stays in the hand.
            string freezeKey = NormalizeChampionAssetKey(GetPreviewActionItemName(acting));
            AddPreviewFreezeLife(freezeKey);
            if (freezeKey.Contains("MAGICALBOX"))
              UseUpActionHandItem(acting);
            // Owner 2026-12-10: using a magical box plays Magic03.wav.
            PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Magic03.wav"));
          }
          else if (action == "WAR CRY")
            PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/War_Cry.wav"));
          else if (MeleeDamageRules.TryGetAction(action, out MeleeDamageRules.Action melee))
          {
            PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Combat_Attack.wav"));
            noTarget = !PerformPreviewMeleeAttack(acting, previewActingChampionSlot, action, melee);
          }
          else if (PreviewCombatAttackSoundActions.Contains(action))
            PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Combat_Attack.wav"));
          if (performed && PreviewActionFatigueTicks.TryGetValue(action, out int ticks))
            StartPreviewActionCooldown(acting.Name, noTarget ? ticks / 2 : ticks);
          // DOS class experience goes only to the champion who acted.
          if (noTarget && PreviewActionExperience.TryGetValue(action, out (string className, int amount) half))
            AwardChampionSkillExperience(previewActingChampionSlot, PreviewActionSkill[action], half.amount / 2);
          else if (performed)
            AwardPreviewActionExperience(previewActingChampionSlot, action, healedSteps);
          previewActingChampionSlot = -1;
          break;
        }
      PresentEditModePreviewToGameView();
      Repaint();
      return true;
    }

    if (previewActingChampionSlot >= 0) return true;
    if (y < 86f || y >= 121f) return false;
    int column = ((int)x - PreviewActionAreaX) / 22;
    if (column > 3 || ((int)x - PreviewActionAreaX) % 22 >= 20) return false;
    int slot = GetPartySlotAtStatusColumn(column);
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null || hero.Resources == null || GetPreviewChampionHealth(hero) <= 0) return false;
    if (IsPreviewActionDisabled(hero.Name)) return true;
    if (GetPreviewActionMenuActions(hero) == null) return true;
    previewActingChampionSlot = slot;
    // Owner rule 2026-12-09: spell panel tab and action menu show the same champion.
    previewSpellcasterName = hero.Name;
    SaveChampionPartySession();
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private void PaintPartyActionIcon(Color32[] pixels, HeroDefinition hero, int left)
  {
    FillChampionSheetRect(pixels, left, 86, 20, 35, DungeonViewportLightPalettes[0][4]);
    if (IsPreviewActionHandBlank(hero, out _)) return;
    Texture2D icon = GetPreviewActionIcon(hero, out string itemName);
    if (icon == null || !icon.isReadable)
    {
      // No fallback art: report once per champion/item, draw nothing.
      if (PreviewActionIconMissingLogged.Add(hero.Name + "|" + itemName))
        LogMissingArtworkCyan("Action icon: no readable icon for " + hero.Name
            + " holding '" + (itemName ?? "nothing") + "'");
      return;
    }
    // Owner rule 2026-12-09: centre every icon horizontally in the 20 px box
    // (16 px weapon icons at +2, the 14 px empty hand at +3); top stays at +10.
    BlitPartyHudTexture(pixels, icon, left + (20 - icon.width) / 2, 96,
        DungeonViewportLightPalettes[0][0]);
    if (IsPreviewActionDisabled(hero.Name)) ShadePreviewActionBox(pixels, left);
  }

  private int GetPreviewSpellcasterSlot()
  {
    int firstLiving = -1;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || GetPreviewChampionHealth(hero) <= 0) continue;
      if (firstLiving < 0) firstLiving = slot;
      if (string.Equals(hero.Name, previewSpellcasterName, System.StringComparison.OrdinalIgnoreCase))
        return slot;
    }
    return firstLiving;
  }

  private IEnumerable<(int slot, HeroDefinition hero, RectInt rect)> GetPreviewCasterTabs(int casterSlot)
  {
    int x = 233;
    for (int column = 0; column < partyFormationPositions.Length; column++)
    {
      int slot = GetPartySlotAtStatusColumn(column);
      if (slot < 0) break;
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      bool active = slot == casterSlot;
      int width = active ? 45 : 12;
      yield return (slot, hero, new RectInt(x, 42, width, active ? 8 : 7));
      x += width + 2;
    }
  }

  private HeroDefinition GetPreviewSpellPanelChampion(int casterSlot)
  {
    return casterSlot >= 0
        ? GetResurrectedPartyChampion(casterSlot)
        : reincarnationNaming ? GetPreviewChampionDefinition(championSheetName) : null;
  }

  private static int GetPreviewSpellRuneButton(float x, float y)
  {
    return x >= 233f && x < 317f && y >= 50f && y < 62f
        ? ((int)x - 233) / 14 : -1;
  }

  // Hover uses the same position, conversion and hit test as a rune click.
  private void UpdateSpellRuneHover(EditorWindow gameView, Vector2 windowMouse)
  {
    int button = -1;
    if (!HasAnyItemOnCursor()
        && TryGetLogical320x200FromGameView(gameView, windowMouse, out Vector2 logical))
      button = GetPreviewSpellRuneButton(logical.x, logical.y);
    SetHoveredSpellRune(button);
  }

  private void SetHoveredSpellRune(int button)
  {
    if (hoveredSpellRuneButton == button) return;
    hoveredSpellRuneButton = button;
    PresentEditModePreviewToGameView();
  }

  private bool TryHandlePreviewSpellClick(float x, float y)
  {
    if (HasAnyItemOnCursor()
        || x < 233f || x >= 320f || y < 42f || y >= 75f)
      return false;
    int casterSlot = GetPreviewSpellcasterSlot();
    HeroDefinition caster = GetPreviewSpellPanelChampion(casterSlot);
    if (caster == null) return false;

    if (y < 50f)
    {
      foreach (var tab in GetPreviewCasterTabs(casterSlot))
      {
        if (!tab.rect.Contains(new Vector2Int((int)x, (int)y))) continue;
        if (tab.slot == casterSlot || tab.hero.Resources == null || GetPreviewChampionHealth(tab.hero) <= 0)
          return true;
        previewSpellcasterName = tab.hero.Name;
        // Owner rule 2026-12-09: spell panel tab and action menu show the same champion.
        if (previewActingChampionSlot >= 0)
          previewActingChampionSlot = IsPreviewActionDisabled(tab.hero.Name)
              || GetPreviewActionMenuActions(tab.hero) == null ? -1 : tab.slot;
        // Owner rule 2026-12-09: an open party champion sheet follows the caster tab.
        if (championSheetVisible && !reincarnationNaming && !string.IsNullOrEmpty(championSheetName)
            && resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championSheetName)))
        {
          championSheetName = tab.hero.Name;
          championEyeMoved = false;
          championHeldItemOverEye = false;
          championEyeMiddle = false;
          championEyeStatsVisible = false;
          championEyePressed = false;
          championMouthPressed = false;
          Repaint();
        }
        SaveChampionPartySession();
        PresentEditModePreviewToGameView();
        return true;
      }
      return false;
    }

    previewSpellDrafts.TryGetValue(caster.Name, out List<int> draft);
    int runeButton = GetPreviewSpellRuneButton(x, y);
    if (runeButton >= 0)
    {
      if (draft == null)
      {
        draft = new List<int>(SpellData.MaximumRunes);
        previewSpellDrafts.Add(caster.Name, draft);
      }
      if (draft.Count < SpellData.MaximumRunes)
      {
        int rune = draft.Count * SpellData.RunesPerGroup + runeButton;
        // DOS (CSBwin TAG01b990): each rune costs its mana when clicked; a rune
        // the caster cannot pay for is ignored.
        int cost = SpellData.GetRuneManaCost(rune, draft.Count == 0 ? rune : draft[0]);
        int mana = GetPreviewChampionMana(caster);
        if (cost <= mana)
        {
          draft.Add(rune);
          previewChampionMana[caster.Name] = mana - cost;
          PresentEditModePreviewToGameView();
        }
      }
    }
    else if (y >= 62f)
    {
      if (x < 305f)
        TryCastPreviewSpell(caster, draft);
      else if (draft != null && draft.Count > 0)
      {
        draft.RemoveAt(draft.Count - 1);
        PresentEditModePreviewToGameView();
      }
    }
    return true;
  }

  private static HashSet<int> GetLearnedPreviewSpellRecipes()
  {
    var learned = new HashSet<int>();
    foreach (string value in EditorPrefs.GetString(PrefsLearnedSpellRecipesKey, string.Empty).Split(','))
      if (int.TryParse(value, out int id)) learned.Add(id);
    return learned;
  }

  private static void LearnPreviewSpellsFromScroll(string text)
  {
    var learned = GetLearnedPreviewSpellRecipes();
    int previousCount = learned.Count;
    var words = Regex.Matches(text, "[A-Z]+");
    var runes = new List<int>(SpellData.MaximumRunes);
    for (int i = 0; i < words.Count; i++)
    {
      if (!SpellData.TryGetRuneIndex(words[i].Value, 1, out int element)) continue;
      runes.Clear();
      runes.Add((int)SpellRune.Lo); // Scrolls teach the recipe, independently of power.
      runes.Add(element);
      for (int group = 2; group < SpellData.MaximumRunes && i + group - 1 < words.Count; group++)
      {
        if (!SpellData.TryGetRuneIndex(words[i + group - 1].Value, group, out int rune)) break;
        runes.Add(rune);
      }
      if (SpellData.TryGetSpell(runes, out SpellRecipe recipe, out _))
        learned.Add(recipe.Id);
    }

    if (learned.Count == previousCount) return;
    var ids = new List<int>(learned);
    ids.Sort();
    EditorPrefs.SetString(PrefsLearnedSpellRecipesKey, string.Join(",", ids));
  }

  private void TryCastPreviewSpell(HeroDefinition caster, List<int> draft)
  {
    // Mana was already spent rune by rune (DOS); casting costs nothing more.
    bool valid = SpellData.TryGetSpell(draft, out SpellRecipe recipe, out _);
    if (!valid)
      ShowDosMessageAreaLine("Invalid spell.", new Color32(255, 255, 255, 255),
          background: new Color32(255, 0, 0, 255));
    else
    {
      int slot = recruitedChampionNames?.IndexOf(caster.Name) ?? -1;
      Color32 ink = GetDosChampionColor(slot);
      string displayName = GetPreviewChampionDisplayName(caster.Name);
      // "Hard Spell" mode only: the spell must have been learned from a scroll.
      if (EditorPrefs.GetBool(PrefsHardSpellModeKey, false)
          && !GetLearnedPreviewSpellRecipes().Contains(recipe.Id))
        ShowDosMessageAreaLine(displayName + " HAS NOT LEARNED THIS SPELL YET.", ink);
      // DOS success check, effect, XP and recovery (ViewportLayoutEditor.Magic.cs);
      // spells without a DOS implementation yet fall through to ExecuteSpell.
      else if (!CastDosSpell(caster, recipe, draft[0] + 1))
        ExecuteSpell(caster, recipe, draft[0] + 1);
    }

    if (!keepSpellDraftAfterCast && (valid || ClearInvalidSpellDraftOnCast))
      draft?.Clear();
    keepSpellDraftAfterCast = false;
    PresentEditModePreviewToGameView();
  }

  private void ExecuteSpell(HeroDefinition caster, SpellRecipe recipe, int powerLevel)
  {
    // Spell effects and their feedback are implemented separately.
  }

  private void PaintPartySpellRunes(Color32[] pixels, int casterSlot)
  {
    HeroDefinition caster = GetPreviewSpellPanelChampion(casterSlot);
    if (caster == null) return;
    const int left = 233;
    const int top = 50;
    Texture2D panel = AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Interface/Spell_rune_selection_panel_87x25.png");
    if (panel == null || panel.width != 87 || panel.height != 25 || !panel.isReadable) return;
    BlitPartyHudTexture(pixels, panel, left, top);
    Color32 cyan = DungeonViewportLightPalettes[0][4];
    if (casterSlot < 0)
    {
      // The first candidate can enter a rune draft while being named.
      FillChampionSheetRect(pixels, left, 42, 45, 8, cyan);
      string draftName = reincarnationFirstName.Trim();
      PaintDosCasterName(pixels, draftName.Length > 0 ? draftName : caster.Name, left + 2, 44);
    }

    foreach (var tab in GetPreviewCasterTabs(casterSlot))
    {
      if (tab.hero.Resources == null || GetPreviewChampionHealth(tab.hero) <= 0) continue;
      // Owner rule 2026-12-13, not in DOS: a narrow tab shows the champion's first
      // letter, as a clue who is behind it.
      FillChampionSheetRect(pixels, tab.rect.x, tab.rect.y, tab.rect.width, tab.rect.height,
          cyan);
      string name = GetPreviewChampionDisplayName(tab.hero.Name);
      if (tab.slot == casterSlot)
        PaintDosCasterName(pixels, name, tab.rect.x + 2, tab.rect.y + 2);
      else if (name.Length > 0)
        PaintDosCasterName(pixels, name.Substring(0, 1), tab.rect.x + 4, tab.rect.y + 1);
    }

    DungeonBitmapFont font = FindEditModeBitmapFont();
    if (font == null) return;
    previewSpellDrafts.TryGetValue(caster.Name, out List<int> draft);
    int count = draft?.Count ?? 0;
    int group = count % SpellData.MaximumRunes;
    for (int rune = 0; rune < SpellData.RunesPerGroup; rune++)
      font.DrawRune(pixels, PreviewWidth, PreviewHeight, group * SpellData.RunesPerGroup + rune, left + 5 + rune * 14,
          PreviewHeight - (top + 3) - 6, cyan);
    for (int i = 0; i < count; i++)
      font.DrawRune(pixels, PreviewWidth, PreviewHeight, draft[i], 241 + i * 9,
          PreviewHeight - 65 - 6, cyan);

    // Names for all four rune groups (power runes included since 2026-12-15).
    if (hoveredSpellRuneButton >= 0)
    {
      string name = ((SpellRune)(group * SpellData.RunesPerGroup + hoveredSpellRuneButton))
          .ToString().ToUpperInvariant();
      int width = name.Length * 6 + 4;
      // Centered under the hovered rune (14 px cells), kept on screen.
      int tooltipLeft = Mathf.Min(left + 7 + hoveredSpellRuneButton * 14 - width / 2, PreviewWidth - width);
      FillChampionSheetRect(pixels, tooltipLeft, 76, width, 9, cyan);
      PaintDosCasterName(pixels, name, tooltipLeft + 2, 77);
    }

  }

  private void PaintDosCasterName(Color32[] pixels, string name, int left, int top,
      Color32? color = null, int maxLength = 7)
  {
    // I34E resource 695: six scanlines of 128 ASCII glyph bytes.
    // DOS uses the low five ink bits followed by one spacing pixel.
    const int glyphCount = 128;
    const int glyphRows = 6;
    const int characterAdvance = 6;
    TextAsset font = AssetDatabase.LoadAssetAtPath<TextAsset>(
        "Assets/Art/Interface/Font/DOS_Interface_Font.bytes");
    if (font == null)
    {
      LogMissingArtworkCyan("DOS caster tab: missing interface font resource 695.");
      return;
    }
    byte[] data = font.bytes;
    if (data.Length != glyphCount * glyphRows)
    {
      LogMissingArtworkCyan("DOS caster tab: invalid interface font resource 695.");
      return;
    }
    Color32 ink = color ?? DungeonViewportLightPalettes[0][0];
    for (int i = 0; i < name.Length && i < maxLength; i++)
    {
      int character = char.ToUpperInvariant(name[i]);
      if (character >= glyphCount) continue;
      for (int y = 0; y < glyphRows; y++)
      {
        int bits = data[y * glyphCount + character];
        for (int x = 0; x < 5; x++)
          if ((bits & (16 >> x)) != 0)
            SetChampionSheetPixel(pixels, left + i * characterAdvance + x, top + y, ink);
      }
    }
  }

  private void BlitPartyHudTexture(Color32[] pixels, Texture2D texture, int left, int top,
      Color32? ink = null)
  {
    if (texture == null || !texture.isReadable) return;
    Color32[] art = texture.GetPixels32();
    for (int y = 0; y < texture.height; y++)
      for (int x = 0; x < texture.width; x++)
      {
        Color32 pixel = art[(texture.height - 1 - y) * texture.width + x];
        if (pixel.a != 0) SetChampionSheetPixel(pixels, left + x, top + y, ink ?? pixel);
      }
  }

  private void DrawPreviewMiniMapWithoutScrollbars()
  {
    if (previewMiniMap == null)
      return;

    // ViewEdit map overview is deliberately non-scrollable. Keep every map
    // cell visible at once; scrolling is reserved for the wall/feature editor
    // controls below the overview.
    const float CellSize = 14f;
    const float AxisSize = 18f;

    float gridWidth = previewMiniMap.Width * CellSize;
    float gridHeight = previewMiniMap.Height * CellSize;
    float totalWidth = AxisSize + gridWidth;
    float totalHeight = AxisSize + gridHeight;

    Rect outer = GUILayoutUtility.GetRect(
        totalWidth,
        totalHeight,
        GUILayout.Width(totalWidth),
        GUILayout.Height(totalHeight),
        GUILayout.ExpandWidth(false),
        GUILayout.ExpandHeight(false));
    NoteContentRight(outer);

    Rect grid = new Rect(
        outer.x + AxisSize,
        outer.y + AxisSize,
        gridWidth,
        gridHeight);

    GUIStyle axisStyle = new GUIStyle(EditorStyles.miniLabel)
    {
      alignment = TextAnchor.MiddleCenter,
      fontSize = 9,
      clipping = TextClipping.Overflow
    };

    GUIStyle cellTextStyle = new GUIStyle(EditorStyles.miniBoldLabel)
    {
      alignment = TextAnchor.MiddleCenter,
      fontSize = 9,
      clipping = TextClipping.Clip
    };

    for (int x = 0; x < previewMiniMap.Width; x++)
    {
      GUI.Label(
          new Rect(
              grid.x + x * CellSize,
              outer.y,
              CellSize,
              AxisSize),
          x.ToString(),
          axisStyle);
    }

    for (int y = 0; y < previewMiniMap.Height; y++)
    {
      GUI.Label(
          new Rect(
              outer.x,
              grid.y + y * CellSize,
              AxisSize,
              CellSize),
          y.ToString(),
          axisStyle);
    }

    Event current = Event.current;
    Dictionary<Vector2Int, DungeonFacing> monsterFacings = null;
    if (current.type == EventType.Repaint)
      monsterFacings = GetPreviewMinimapMonsterFacings();

    for (int y = 0; y < previewMiniMap.Height; y++)
    {
      for (int x = 0; x < previewMiniMap.Width; x++)
      {
        Rect cellRect = new Rect(
            grid.x + x * CellSize,
            grid.y + y * CellSize,
            CellSize,
            CellSize);

        DungeonTile tile = previewMiniMap.GetTile(x, y);
        bool wall = tile == null || tile.Type == DungeonTileType.Wall;

        EditorGUI.DrawRect(cellRect, new Color(0.07f, 0.07f, 0.07f, 1f));
        Rect fillRect = new Rect(
            cellRect.x + 1f,
            cellRect.y + 1f,
            cellRect.width - 1f,
            cellRect.height - 1f);
        EditorGUI.DrawRect(
            fillRect,
            wall
                ? new Color(0.22f, 0.22f, 0.22f, 1f)
                : new Color(0.78f, 0.78f, 0.78f, 1f));

        string marker = null;
        Color markerColor = Color.black;
        bool drawFacingTriangle = false;

        if (x == previewX && y == previewY)
        {
          drawFacingTriangle = true;
          markerColor = new Color(0f, 1f, 0f, 1f);
        }
        else if (tile != null && tile.TryGetStairsDirection(out bool stairsUp))
        {
          marker = stairsUp ? "U" : "D";
          markerColor = stairsUp ? Color.blue : new Color(0.65f, 0f, 0f, 1f);
        }
        else if (x == previewMiniMap.EntranceX && y == previewMiniMap.EntranceY)
        {
          marker = "E";
          markerColor = Color.red;
        }

        if (drawFacingTriangle)
        {
          DrawPreviewFacingTriangle(fillRect, previewFacing, markerColor);
        }
        else if (monsterFacings != null
            && monsterFacings.TryGetValue(new Vector2Int(x, y), out DungeonFacing monsterFacing))
        {
          DrawPreviewFacingTriangle(fillRect, monsterFacing, Color.red);
        }
        else if (!string.IsNullOrEmpty(marker))
        {
          Color saved = GUI.contentColor;
          GUI.contentColor = markerColor;
          GUI.Label(cellRect, marker, cellTextStyle);
          GUI.contentColor = saved;
        }

        if (current.type == EventType.MouseDown
            && current.button == 0
            && cellRect.Contains(current.mousePosition)
            && previewMiniMap.CanEnter(x, y))
        {
          ApplyPreviewPoseFromMiniMapClick(x, y);
          current.Use();
          GUI.changed = true;
          Repaint();
        }
      }
    }
  }
}
