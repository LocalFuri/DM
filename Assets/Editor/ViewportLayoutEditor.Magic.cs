using System.Collections.Generic;
using System.IO;
using DM.Champions;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using DM.Dungeon;
using DM.Heroes;
using DM.Magic;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). DOS spell casting, the preview
// game clock (6 ticks per second), spell timers and the DOS light model.
// Sources: CSBwin Magic.cpp CastSpell, Timer.cpp ProcessLightLevelTimer,
// CSBCode.cpp SelectPaletteForLightLevel / torch burn, Attack.cpp MagicShield,
// Code17818.cpp DetermineMastery; DOS tables in Research_Results/12_DOS_Spell_Table.md
// and Research_Results/02_Lighting_and_Darkness.md. Owner 2026-12-11.
public partial class ViewportLayoutEditor
{
  // DOS light tables (FIRES_UNPACKED.EXE offsets 167650 and 167682).
  private static readonly int[] DosLightPowerToLightAmount =
      { 0, 5, 12, 24, 33, 40, 46, 51, 59, 68, 76, 82, 89, 94, 97, 100 };
  private static readonly int[] DosPaletteBrightnessThresholds = { 99, 75, 50, 25, 1, 0 };
  private const string DungeonDatPath = "Assets/Data/Extraction/DUNGEON.DAT";
  private const int DosTorchBurnIntervalTicks = 512;

  private enum PreviewSpellTimerKind { Poison, Light, PartyShield, FireShield, SeeThruWalls, Invisibility, MagicFootprints, SpellShield }

  private sealed class PreviewSpellTimer
  {
    internal long dueTick;
    internal PreviewSpellTimerKind kind;
    internal int value;
  }

  // Not serialized: a script reload clears running spell effects.
  [System.NonSerialized] private long previewGameTick;
  // Game tick of the last monster strike; decides combat experience as DOS.
  [System.NonSerialized] private long lastMonsterAttackTick = ExperienceRules.NoRecentAttack;
  [System.NonSerialized] private double previewGameClockLastTime = -1;
  [System.NonSerialized] private int previewMagicBrightness;
  [System.NonSerialized] private int previewPartyShield;
  [System.NonSerialized] private int previewFireShield;
  [System.NonSerialized] private int previewSpellShield; // no damage effect yet
  [System.NonSerialized] private List<PreviewSpellTimer> previewSpellTimers;
  [System.NonSerialized] private int[] dosLevelExperienceMultipliers;
  [System.NonSerialized] private HashSet<string> previewTorchStateErrors;

  // ------------------------------------------------------ magic footprints

  // Tiles walked on while Magic Footprints was active, per dungeon level.
  [System.NonSerialized] private HashSet<long> previewFootprintTiles;
  [System.NonSerialized] private int footprintLastX = int.MinValue;
  [System.NonSerialized] private int footprintLastY;
  [System.NonSerialized] private int footprintLastLevel;
  [System.NonSerialized] private HashSet<string> footprintArtWarned;

  private static long FootprintKey(int level, int x, int y) =>
      ((long)level << 32) | ((long)(y & 0xFFFF) << 16) | (long)(x & 0xFFFF);

  // Records the tile the party stands on and, after a one-tile step, the one
  // it left. Runs on every preview redraw while the spell is active.
  private void TrackPreviewFootprints()
  {
    if (previewMagicFootprints <= 0)
    {
      footprintLastX = int.MinValue;
      return;
    }

    previewFootprintTiles ??= new HashSet<long>();
    bool hasLast = footprintLastX != int.MinValue && footprintLastLevel == previewDungeonLevel;
    if (hasLast && footprintLastX == previewX && footprintLastY == previewY) return;

    if (hasLast && Mathf.Abs(footprintLastX - previewX) + Mathf.Abs(footprintLastY - previewY) == 1)
      previewFootprintTiles.Add(FootprintKey(previewDungeonLevel, footprintLastX, footprintLastY));
    previewFootprintTiles.Add(FootprintKey(previewDungeonLevel, previewX, previewY));
    footprintLastX = previewX;
    footprintLastY = previewY;
    footprintLastLevel = previewDungeonLevel;
  }

  private Texture2D LoadFootprintSprite(MagicFootprints.Sprite sprite)
  {
    string path = MagicFootprints.ArtFolder + sprite.File + ".png";
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture != null && texture.isReadable
        && texture.width == sprite.Width && texture.height == sprite.Height)
      return texture;

    footprintArtWarned ??= new HashSet<string>();
    if (footprintArtWarned.Add(path))
      Debug.LogWarning("MAGIC FOOTPRINTS: missing or unreadable " + sprite.Width + "x" + sprite.Height + " artwork " + path);
    return null;
  }

  // Floor layer: composed after the walls like the pits and pressure pads, so
  // IsFloorPixelOccluded hides footprints behind nearer walls.
  private void BlitMagicFootprintsIntoPreview(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    TrackPreviewFootprints();
    if (pixels == null || previewMagicFootprints <= 0
        || previewFootprintTiles == null || previewMiniMap == null) return;

    // Centre sprites follow the floor's phase; side sprites never flip.
    bool mirrorCentre = DM.Rendering.StraightF1WallLogic.IsEnvironmentPhaseB(
        previewFacing, previewX, previewY);

    for (int depth = 3; depth >= 1; depth--)
    {
      for (int lane = -1; lane <= 1; lane++)
      {
        Viewport17Cell cell = SampleViewport17Cell(lane, depth);
        if (!cell.IsInside) continue;
        if (!previewFootprintTiles.Contains(FootprintKey(previewDungeonLevel, cell.MapX, cell.MapY))) continue;

        MagicFootprints.Sprite sprite = lane == 0
            ? MagicFootprints.Centre[depth - 1] : MagicFootprints.Side[depth - 1];
        Texture2D texture = LoadFootprintSprite(sprite);
        if (texture == null) continue;

        int left = lane > 0 ? sprite.RightX : sprite.LeftX;
        bool mirror = lane == 0 ? mirrorCentre : lane > 0;
        // The viewport starts 33 rows down the 200-row frame.
        BlitGroundDecoration(pixels, texture, left, 33 + sprite.Y, mirror, depth);
      }
    }
  }

  // ---------------------------------------------------------------- clock

  // Called from OnInspectorUpdate (10 Hz). Advances whole DOS ticks
  // (PreviewDosClockTickSeconds), runs due spell timers and the torch burn,
  // then updates the automatic light stage.
  private void AdvancePreviewGameClock()
  {
    if (Application.isPlaying) return;
    double now = GameTime;
    if (previewGameClockLastTime < 0) previewGameClockLastTime = now;
    int ticks = (int)((now - previewGameClockLastTime) / PreviewDosClockTickSeconds);
    if (ticks > 0)
    {
      previewGameClockLastTime += ticks * PreviewDosClockTickSeconds;
      for (int i = 0; i < ticks; i++)
      {
        previewGameTick++;
        if (previewFreezeLifeTicks > 0) previewFreezeLifeTicks--;
        RunDuePreviewSpellTimers();
        // Poison, attribute boosts and champion shields (rule 18).
        if (championState.RunDueTimers(previewGameTick, GetPreviewChampionMaximumHealth))
        {
          PresentEditModePreviewToGameView();
          Repaint();
        }
        if (previewGameTick % DosTorchBurnIntervalTicks == 0)
          BurnPartyTorches();
        if (previewGameTick % ExperienceRules.TemporaryDecayTicks == 0)
          championState.DecayTemporaryExperience();
        if (previewGameTick % RecoveryRules.AwakeIntervalTicks == 0)
          RecoverPreviewParty();
      }
    }
    AdvancePreviewShieldFrames();
    UpdateAutomaticLightStage();
  }

  // FREEZE LIFE (CSBwin atk_FREEZELIFE): Eye of Time 70 ticks, Magical Box A
  // (blue) 30, B (green) 125; uses add up to at most 200. Monsters skip their
  // actions while it runs. The Eye has unlimited charges (owner 2026-12-24).
  [System.NonSerialized] private int previewFreezeLifeTicks;

  private void AddPreviewFreezeLife(string itemKey)
  {
    int ticks = 70;
    if (itemKey.Contains("MAGICALBOX"))
      ticks = itemKey.Contains("GREEN") || itemKey.EndsWith("BOXB") ? 125 : 30;
    previewFreezeLifeTicks = Mathf.Min(200, previewFreezeLifeTicks + ticks);
    ShowInfo("FREEZE LIFE: " + previewFreezeLifeTicks + " TICKS");
  }

  private void AddPreviewSpellTimer(PreviewSpellTimerKind kind, int value, long delayTicks)
  {
    previewSpellTimers ??= new List<PreviewSpellTimer>();
    previewSpellTimers.Add(new PreviewSpellTimer
      { dueTick = previewGameTick + delayTicks, kind = kind, value = value });
  }

  private void RunDuePreviewSpellTimers()
  {
    if (previewSpellTimers == null || previewSpellTimers.Count == 0) return;
    for (int i = 0; i < previewSpellTimers.Count; i++)
    {
      PreviewSpellTimer timer = previewSpellTimers[i];
      if (timer.dueTick > previewGameTick) continue;
      previewSpellTimers.RemoveAt(i--);
      switch (timer.kind)
      {
        case PreviewSpellTimerKind.Light: ProcessPreviewLightTimer(timer.value); break;
        case PreviewSpellTimerKind.PartyShield: previewPartyShield -= timer.value; PresentEditModePreviewToGameView(); break;
        case PreviewSpellTimerKind.FireShield: previewFireShield -= timer.value; PresentEditModePreviewToGameView(); break;
        case PreviewSpellTimerKind.SpellShield: previewSpellShield -= timer.value; PresentEditModePreviewToGameView(); break;
        case PreviewSpellTimerKind.SeeThruWalls: previewSeeThruWalls -= timer.value; PresentEditModePreviewToGameView(); break;
        case PreviewSpellTimerKind.Invisibility: previewInvisible -= timer.value; break;
        case PreviewSpellTimerKind.MagicFootprints: previewMagicFootprints -= timer.value; break;
      }
    }
  }

  // Ya Potion shield per champion (CSBwin shieldStrength). Not saved.
  private Dictionary<string, int> previewChampionShield => championState.Shield;

  // CSBwin: the frame shows while the party, own or fire shield is up.
  private bool HasPreviewShieldFrame(HeroDefinition hero)
  {
    // Frozen game: no shield frames at all (owner 2026-12-25).
    if (IsGamePaused) return false;
    return previewFireShield > 0 || previewSpellShield > 0 || HasPreviewShield(hero);
  }

  // Moving shield frames (owner 2026-12-12). Stepped by the 10 Hz editor update,
  // not the 6 Hz game tick, so the steps are evenly spaced: 1 px per 2 updates.
  [System.NonSerialized] private int previewShieldFrameUpdates;

  private void AdvancePreviewShieldFrames()
  {
    if (IsGamePaused) return;
    if (previewPartyShield <= 0 && previewFireShield <= 0 && previewSpellShield <= 0
        && !HasAnyPreviewChampionShield())
      return;
    if (++previewShieldFrameUpdates % 2 == 0)
      PresentEditModePreviewToGameView();
  }

  private bool HasAnyPreviewChampionShield()
  {
    if (previewChampionShield == null) return false;
    foreach (int shield in previewChampionShield.Values)
      if (shield > 0) return true;
    return false;
  }

  private bool HasPreviewShield(HeroDefinition hero)
  {
    if (previewPartyShield > 0) return true;
    return previewChampionShield != null
        && previewChampionShield.TryGetValue(hero.Name, out int shield) && shield > 0;
  }

  // CSBwin ProcessLightLevelTimer: one table step every 4 ticks back to 0.
  // Negative steps (Light, Magic Torch) lower the brightness, positive steps
  // (Darkness) raise it again.
  private void ProcessPreviewLightTimer(int steps)
  {
    if (steps == 0) return;
    bool negative = steps < 0;
    int oldSteps = Mathf.Abs(steps);
    int newSteps = oldSteps - 1;
    int change = DosLightPowerToLightAmount[oldSteps] - DosLightPowerToLightAmount[newSteps];
    if (negative) { change = -change; newSteps = -newSteps; }
    previewMagicBrightness += change;
    if (newSteps != 0) AddPreviewSpellTimer(PreviewSpellTimerKind.Light, newSteps, 4);
  }

  // ---------------------------------------------------------------- poison

  // Full bar = strongest creature poison, Giant Scorpion 240 (dmweb).
  private const int PreviewPoisonFullBar = PotionRules.PoisonFullBar;

  private int GetPreviewChampionMaximumHealth(string championName)
  {
    HeroDefinition champion = GetPreviewChampionDefinition(championName);
    return champion?.Resources == null ? 0 : GetPreviewChampionMaximumHealth(champion);
  }

  private void PoisonPreviewChampion(string championName, int strength)
  {
    HeroDefinition hero = GetPreviewChampionDefinition(championName);
    if (hero?.Resources == null) return;
    if (championState.PoisonStep(hero.Name, strength, GetPreviewChampionMaximumHealth(hero), previewGameTick))
      PresentEditModePreviewToGameView();
  }

  private int GetPreviewPoisonStrength(string championName)
  {
    return championState.PoisonStrength(championName);
  }

  // Returns the poison strength still left after a partial cure.
  private int ReducePreviewPoison(string championName, int amount)
  {
    return championState.ReducePoison(championName, amount);
  }

  private bool CurePreviewPoison(string championName)
  {
    return championState.CurePoison(championName);
  }

  // ---------------------------------------------------------------- light model

  private int GetDosLevelExperienceMultiplier(int level)
  {
    if (dosLevelExperienceMultipliers == null)
    {
      // DUNGEON.DAT: 44-byte header, then 16 bytes per map; bits 12-15 of the
      // word at +12 (CSBwin LEVELDESC word12) are the experience multiplier.
      if (!File.Exists(DungeonDatPath))
      {
        Debug.LogError("DOS light: " + DungeonDatPath + " missing; level multiplier unknown.");
        return -1;
      }
      byte[] data = File.ReadAllBytes(DungeonDatPath);
      int maps = data.Length > 4 ? data[4] : 0;
      dosLevelExperienceMultipliers = new int[maps];
      for (int m = 0; m < maps && 44 + m * 16 + 14 <= data.Length; m++)
        dosLevelExperienceMultipliers[m] = (data[44 + m * 16 + 12] | data[44 + m * 16 + 13] << 8) >> 12;
    }
    return level >= 0 && level < dosLevelExperienceMultipliers.Length
        ? dosLevelExperienceMultipliers[level] : -1;
  }

  // Light from the torches in the champions' hands.
  private int ComputeDosTorchLight()
  {
    // Eight slots: per champion the action hand (Possession 1), then the ready
    // hand (Possession 0); a torch stores its charges, anything else 0.
    int[] slots = new int[8];
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      if (TryGetHandTorch(hero, new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY),
          out ItemInstance right))
        slots[slot * 2] = Mathf.Clamp(right.RemainingFuel, 0, 15);
      if (TryGetHandTorch(hero, new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY),
          out ItemInstance left))
        slots[slot * 2 + 1] = Mathf.Clamp(left.RemainingFuel, 0, 15);
    }
    return DosLightOfTorches(slots);
  }

  // Light from the charges of the eight hand places; 0 where no torch is held.
  private static int DosLightOfTorches(int[] slots)
  {
    // "Find four brightest torches": four selection passes only, as in DOS.
    for (int i = 0; i < 4; i++)
      for (int j = i + 1; j < 8; j++)
        if (slots[j] > slots[i]) { int swap = slots[j]; slots[j] = slots[i]; slots[i] = swap; }
    int totalLight = 0;
    int shift = 6;
    for (int i = 0; i < 5; i++)
    {
      if (slots[i] == 0) continue;
      totalLight += ((DosLightPowerToLightAmount[slots[i]] << shift) >> 6) & 0x3ff;
      shift = Mathf.Max(0, shift - 1);
    }
    return totalLight;
  }

  // CSBwin: each Illumulet worn around the neck adds Word1074[2] = 12, with no
  // timer, until it is taken off.
  private int ComputeDosIllumuletLight()
  {
    int light = 0;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero != null
          && NormalizeChampionAssetKey(GetActionHandItemName(hero, 5, 32))
              .StartsWith("ILLUMULET", System.StringComparison.Ordinal))
        light += DosLightPowerToLightAmount[2];
    }
    return light;
  }

  // CSBwin SelectPaletteForLightLevel: 0 = brightest, 5 = darkest.
  private int ComputeDosLightPalette()
  {
    int multiplier = GetDosLevelExperienceMultiplier(previewDungeonLevel);
    if (multiplier < 0) return -1;
    if (multiplier == 0) return 0;
    int totalLight = ComputeDosTorchLight() + ComputeDosIllumuletLight()
        + previewMagicBrightness;
    return DosPaletteForLight(totalLight);
  }

  private static int DosPaletteForLight(int totalLight)
  {
    if (totalLight <= 0) return 5;
    int palette = 0;
    while (DosPaletteBrightnessThresholds[palette] > totalLight) palette++;
    return palette;
  }

  private bool TryGetHandTorch(HeroDefinition hero, Vector2Int hand, out ItemInstance torch)
  {
    torch = null;
    if (NormalizeChampionAssetKey(GetActionHandItemName(hero, hand.x, hand.y)) != "TORCH")
      return false;
    string id = GetHandItemInstanceId(hero, hand.x, hand.y);
    if (!string.IsNullOrEmpty(id) && previewItemInstances.TryGetValue(id, out torch)
        && torch.HasTorchState)
      return true;
    previewTorchStateErrors ??= new HashSet<string>();
    if (previewTorchStateErrors.Add(hero.Name + "|" + hand))
      Debug.LogError("DOS light: torch in " + hero.Name + "'s hand has no fuel state (" + id + "); it gives no light.");
    torch = null;
    return false;
  }

  // CSBwin: every 512 ticks each torch in a champion's hand loses one charge.
  private void BurnPartyTorches()
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      foreach (Vector2Int hand in new[] {
          new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY),
          new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY) })
        if (TryGetHandTorch(hero, hand, out ItemInstance torch) && torch.RemainingFuel > 0)
          torch.RemainingFuel--;
    }
  }

  private const string PrefsLightBrightnessKey = "ViewportLayoutEditor.LightBrightness";
  private const string PrefsLightStageKey = "ViewportLayoutEditor.LightStage";
  private const string PrefsLevelZeroStageKey = "ViewportLayoutEditor.LevelZeroLightStage";

  // Puts back the level of the last D1-D6 click (called on enable). Without a
  // stored click the level is D1. The brightness is recomputed from the level in
  // the same way as the click does, so it also fits the current party.
  private void RestoreStoredLightLevel()
  {
    int stage = Mathf.Clamp(EditorPrefs.GetInt(PrefsLightStageKey, 1), 1, 6);
    previewSpellTimers?.RemoveAll(timer => timer.kind == PreviewSpellTimerKind.Light);
    previewMagicBrightness = Mathf.Max(0,
        DosPaletteBrightnessThresholds[stage - 1] - ComputeDosIllumuletLight());
    previewDungeonLightStage = stage;
  }

  // Owner 2026-12-27/28: going from level 0 to any of levels 1-13 (stairs, pit
  // or level jump) is D6 unless a torch is in a hand. The light a D1-D6
  // click left is removed; torches, Illumulet and running light or darkness
  // spells still count.
  private void DropClickLightOnEnteringLevelOne()
  {
    int spellLight = 0;
    if (previewSpellTimers != null)
      foreach (PreviewSpellTimer timer in previewSpellTimers)
        if (timer.kind == PreviewSpellTimerKind.Light)
          spellLight -= System.Math.Sign(timer.value)
              * DosLightPowerToLightAmount[Mathf.Abs(timer.value)];
    previewMagicBrightness = spellLight;
    dosCopiedLight = int.MinValue;
    int palette = ComputeDosLightPalette();
    if (palette >= 0) previewDungeonLightStage = palette + 1;
    // Stage 6 stored = no click light after a recompile.
    EditorPrefs.SetInt(PrefsLightBrightnessKey, previewMagicBrightness);
    EditorPrefs.SetInt(PrefsLightStageKey, 6);
  }

  // Testing aid for a D1-D6 click: cancels all light and darkness timers, puts
  // held torches into the backpack and sets the level. The light it leaves does
  // not fade; later spells and torches add to it.
  private void SetDarknessLevelByClick(int stage)
  {
    previewSpellTimers?.RemoveAll(timer => timer.kind == PreviewSpellTimerKind.Light);
    StowHeldTorches();
    dosCopiedLight = int.MinValue;
    previewMagicBrightness = Mathf.Max(0,
        DosPaletteBrightnessThresholds[stage - 1] - ComputeDosIllumuletLight());
    if (GetDosLevelExperienceMultiplier(previewDungeonLevel) == 0)
      EditorPrefs.SetInt(PrefsLevelZeroStageKey, stage);
    UpdateAutomaticLightStage();
    // Owner 2026-12-18: the level set by a D1-D6 click survives script recompiles.
    EditorPrefs.SetInt(PrefsLightBrightnessKey, previewMagicBrightness);
    EditorPrefs.SetInt(PrefsLightStageKey, previewDungeonLightStage);
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  // Tools > Light (Alt+L): same as clicking the D1 button in ViewEdit.
  [MenuItem("Tools/Light &l", false, 112)]
  private static void LightMenu()
  {
    bool done = false;
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
    {
      window.SetDarknessLevelByClick(1);
      done = true;
    }
    if (!done) ShowInfo("LIGHT: open ViewEdit first");
  }

  [MenuItem("Tools/Light &l", true, 134)]
  private static bool CanLightMenu() => !Application.isPlaying;

  // Moves every torch in a champion's hand to that champion's first free
  // backpack slot. It keeps its fuel. With a full backpack it stays in the hand.
  private void StowHeldTorches()
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      foreach (Vector2Int hand in new[] {
          new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY),
          new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY) })
      {
        if (NormalizeChampionAssetKey(GetActionHandItemName(hero, hand.x, hand.y)) != "TORCH")
          continue;
        if (!TryFindFreeChampionBackpackSlot(hero, out Vector2Int pack))
        {
          Debug.LogWarning("DARKNESS CLICK: " + hero.Name
              + " has a full backpack; the torch stays in the hand.");
          continue;
        }
        string id = GetHandItemInstanceId(hero, hand.x, hand.y);
        if (string.IsNullOrEmpty(id)
            || !previewItemInstances.TryGetValue(id, out ItemInstance physical))
        {
          Debug.LogError("DARKNESS CLICK: missing torch instance for " + hero.Name);
          continue;
        }
        SlotItem item = GetChampionSlotItem(hero, hand.x, hand.y);
        if (item.World != null)
          itemState.PlaceWorldItem(id, hero.Name, pack, item.World.originalFloor);
        else
        {
          string source = item.Received != null ? item.Received.sourceHero : hero.Name;
          int index = item.Received != null ? item.Received.sourceIndex : item.StartingIndex;
          itemState.PlaceStartingItem(source, index,
              ChampionItemSourceKey(source, index), hero.Name, pack);
        }
        MoveItemInstance(physical, "ChampionSlot", hero.Name, pack.x, pack.y);
      }
    }
  }

  // The DOS light model chooses the darkness level D1-D6 (palette + 1).
  private void UpdateAutomaticLightStage()
  {
    int palette = ComputeDosLightPalette();
    if (palette < 0) return;
    int stage = palette + 1;
    // Testing aid (owner 2026-12-25): DOS keeps level 0 fully lit. After a D2-D6
    // click made on level 0 it is lit by torches and spells like the levels
    // below, until D1 is clicked there.
    if (GetDosLevelExperienceMultiplier(previewDungeonLevel) == 0
        && EditorPrefs.GetInt(PrefsLevelZeroStageKey, 1) > 1)
      stage = DosPaletteForLight(ComputeDosTorchLight() + ComputeDosIllumuletLight()
          + previewMagicBrightness) + 1;
    if (stage == previewDungeonLightStage) return;
    previewDungeonLightStage = stage;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  // ---------------------------------------------------------------- casting

  private static int GetSkillClassIndex(int skill) => skill < 4 ? skill : (skill - 4) / 4;
  private static readonly string[] SkillClassNames = { "FIGHTER", "NINJA", "PRIEST", "WIZARD" };

  private static int[] GetHiddenSkillLevels(HeroDefinition hero, int classIndex)
  {
    switch (classIndex)
    {
      case 0: return hero.Skills?.Fighter;
      case 1: return hero.Skills?.Ninja;
      case 2: return hero.Skills?.Priest;
      default: return hero.Skills?.Wizard;
    }
  }

  private static long HiddenLevelExperience(int level) =>
      ChampionRules.HiddenLevelExperience(level);

  private static string ChampionSkillExperienceKey(string name, int skill) =>
      "ViewportLayoutEditor.SkillExperience." + skill + "." + NormalizeChampionAssetKey(name);

  // Tools > Raise Skills, Alt+S (testing tool, owner 2026-12-13) is a toggle since
  // 2026-12-15. ON: every skill of every champion counts as mastery 15, so spells
  // reach their full strength, as with the owner's levelled DOS save. OFF: the
  // skills the champion had when he was resurrected, plus experience earned since.
  // Stored experience is never changed; a script reload switches it off.
  // Mana is already 999 in the preview. Health, stamina, mana and attributes stay
  // as they are when it is switched off.
  private const int RaisedSkillMastery = 15;
  private static bool previewRaisedSkills;

  [MenuItem("Tools/Raise Skills &s", false, 117)]
  private static void RaiseSkillsMenu()
  {
    previewRaisedSkills = !previewRaisedSkills;
    string message;
    if (previewRaisedSkills)
    {
      previewRaisedValues = true;
      message = "RAISE SKILLS ON: mastery " + RaisedSkillMastery + ", attributes " + RaisedValue;
    }
    else
      message = "RAISE SKILLS OFF: skills as earned since the resurrection";
    Debug.Log(message + ".");
    // ShowInfo is static; call it before the refresh so the picture includes it.
    ShowInfo(message);
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
    {
      if (previewRaisedSkills) window.RefillRaisedChampions();
      window.RefreshEditModePreview();
      window.Repaint();
    }
  }

  // Check mark in the Tools menu while the raised skills are on.
  [MenuItem("Tools/Raise Skills &s", true, 131)]
  private static bool RaiseSkillsMenuValidate()
  {
    Menu.SetChecked("Tools/Raise Skills", previewRaisedSkills);
    return true;
  }

  // DOS DetermineMastery, with temporary experience (item bonuses are not
  // modelled yet). Base skill: class experience. Subskill:
  // (subskill + class experience) / 2. Then 1 + one level per doubling from 500.
  private int GetDosSkillMastery(HeroDefinition hero, int skill)
  {
    // Tools > Wizard: chosen wizard level; CSBwin mastery = rank + 1.
    if (previewWizardLevel >= 0 && GetSkillClassIndex(skill) == 3) return previewWizardLevel + 1;
    if (previewRaisedSkills) return RaisedSkillMastery;
    int classIndex = GetSkillClassIndex(skill);
    int[] levels = GetHiddenSkillLevels(hero, classIndex);
    long classExperience = GetChampionEarnedClassExperience(hero.Name, SkillClassNames[classIndex]);
    if (levels != null)
      foreach (int level in levels) classExperience += HiddenLevelExperience(level);
    classExperience += championState.GetTemporaryExperience(hero.Name, classIndex);
    long experience = classExperience;
    if (skill > 3)
    {
      int sub = (skill - 4) % 4;
      long subExperience = EditorPrefs.GetInt(ChampionSkillExperienceKey(hero.Name, skill), 0)
          + (levels != null && sub < levels.Length ? HiddenLevelExperience(levels[sub]) : 0)
          + championState.GetTemporaryExperience(hero.Name, skill);
      experience = (subExperience + classExperience) >> 1;
    }
    return ChampionRules.Mastery(experience);
  }

  // DOS AdjustSkills (ExperienceRules): the skill and its class both gain.
  private void AwardChampionSkillExperience(int partySlot, int skill, int amount)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(partySlot);
    if (hero == null || amount <= 0) return;
    amount = ExperienceRules.Adjusted(skill, amount, previewGameTick, lastMonsterAttackTick,
        GetDosLevelExperienceMultiplier(previewDungeonLevel));
    if (amount <= 0) return;
    championState.AddTemporaryExperience(hero.Name, skill, amount);
    if (skill > 3)
    {
      string key = ChampionSkillExperienceKey(hero.Name, skill);
      EditorPrefs.SetInt(key, EditorPrefs.GetInt(key, 0) + amount);
    }
    AwardChampionClassExperience(partySlot, SkillClassNames[GetSkillClassIndex(skill)], amount);
  }

  private static void DeleteChampionSkillExperience(string name)
  {
    for (int skill = 4; skill < 20; skill++)
      EditorPrefs.DeleteKey(ChampionSkillExperienceKey(name, skill));
  }

  // DOS spell table (Research_Results/12_DOS_Spell_Table.md): difficulty,
  // skill, recovery ticks, type (1 potion, 2 missile, 3 other) and subtype.
  private static readonly Dictionary<SpellEffect, (int difficulty, int skill, int recovery, int type, int subtype)> DosSpellTable =
      new Dictionary<SpellEffect, (int, int, int, int, int)>
  {
    { SpellEffect.ShieldParty, (2, 15, 30, 3, 4) },
    { SpellEffect.MagicFootprints, (1, 18, 18, 3, 6) },
    { SpellEffect.Invisibility, (3, 17, 45, 3, 3) },
    { SpellEffect.PoisonCloud, (3, 19, 27, 2, 7) },
    { SpellEffect.MagicVision, (3, 18, 33, 3, 2) },
    { SpellEffect.LightningBolt, (4, 17, 30, 2, 2) },
    { SpellEffect.Light, (4, 17, 22, 3, 0) },
    { SpellEffect.MagicTorch, (1, 16, 15, 3, 5) },
    { SpellEffect.Fireball, (3, 16, 42, 2, 0) },
    { SpellEffect.StrengthPotion, (4, 13, 15, 1, 7) },
    { SpellEffect.FireShield, (4, 15, 28, 3, 8) },
    { SpellEffect.WeakenNonmaterial, (1, 18, 20, 2, 3) },
    { SpellEffect.PoisonMissile, (1, 19, 16, 2, 6) },
    { SpellEffect.Darkness, (1, 15, 12, 3, 1) },
    { SpellEffect.OpenDoor, (1, 17, 15, 2, 4) },
    { SpellEffect.ShieldPotion, (2, 15, 25, 1, 12) },
    { SpellEffect.StaminaPotion, (2, 13, 15, 1, 11) },
    { SpellEffect.WisdomPotion, (4, 13, 15, 1, 8) },
    { SpellEffect.VitalityPotion, (4, 13, 15, 1, 9) },
    { SpellEffect.HealthPotion, (1, 13, 32, 1, 14) },
    { SpellEffect.CurePoisonPotion, (1, 13, 26, 1, 10) },
    { SpellEffect.DexterityPotion, (4, 13, 15, 1, 6) },
    { SpellEffect.ManaPotion, (3, 2, 63, 1, 13) },
    { SpellEffect.PoisonPotion, (2, 19, 30, 1, 3) },
    { SpellEffect.Zokathra, (0, 3, 15, 3, 7) },
  };

  [System.NonSerialized] private int previewSeeThruWalls;
  [System.NonSerialized] private int previewInvisible;
  // DOS d.Invisible > 0. The monster sight check (Blocked) will read this later;
  // smell must NOT consult it. Monsters with seesInvisible ignore it.
  private bool PreviewPartyIsInvisible => previewInvisible > 0;
  [System.NonSerialized] private int previewMagicFootprints;

  // Magic Vision (DOS see-through-wall spell): the wall directly ahead shows a
  // stone ring with a hole into the square behind it. Ring position (64,52 on
  // screen) measured from a DOS screenshot (owner, 2026-12-12).
  private const string MagicVisionRingAssetPath = "Assets/Art/Spells/Circular_stone_ring_96x95.png";
  private const int MagicVisionRingX = 64;
  private const int MagicVisionRingDisplayY = 52;
  [System.NonSerialized] private Color32[] magicVisionRing;
  [System.NonSerialized] private bool composingBehindFrontWall;

  private Color32[] RenderBehindFrontWallForMagicVision()
  {
    if (composingBehindFrontWall || previewSeeThruWalls <= 0 || championSheetVisible
        || previewMiniMap == null)
      return null;
    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int x = previewX + forwardX;
    int y = previewY + forwardY;
    if (!previewMiniMap.IsInside(x, y))
      return null;
    DungeonTile front = previewMiniMap.GetTile(x, y);
    if (front.Type != DungeonTileType.Wall)
      return null;

    composingBehindFrontWall = true;
    front.Type = DungeonTileType.Floor;
    try
    {
      ComposeEditModePreview();
      return editModePreviewTexture != null ? editModePreviewTexture.GetPixels32() : null;
    }
    finally
    {
      front.Type = DungeonTileType.Wall;
      composingBehindFrontWall = false;
    }
  }

  // In the art: transparent pink = hole, transparent orange = leave the wall,
  // every solid pixel = ring.
  private void PaintMagicVisionHole(Color32[] pixels, Color32[] behind)
  {
    if (behind == null)
      return;
    if (magicVisionRing == null)
    {
      if (!File.Exists(MagicVisionRingAssetPath))
      {
        Debug.LogError("Magic Vision art missing: " + MagicVisionRingAssetPath);
        return;
      }
      Texture2D art = new Texture2D(2, 2, TextureFormat.RGBA32, false);
      if (art.LoadImage(File.ReadAllBytes(MagicVisionRingAssetPath))
          && art.width == 96 && art.height == 95)
        magicVisionRing = art.GetPixels32();
      else
        Debug.LogError("Magic Vision art must be 96x95: " + MagicVisionRingAssetPath);
      DestroyImmediate(art);
      if (magicVisionRing == null)
        return;
    }

    int bottom = DisplayYToUnityY(MagicVisionRingDisplayY, 95);
    for (int y = 0; y < 95; y++)
      for (int x = 0; x < 96; x++)
      {
        Color32 art = magicVisionRing[y * 96 + x];
        int at = (bottom + y) * PreviewWidth + MagicVisionRingX + x;
        if (art.a > 0)
          pixels[at] = art;
        else if (art.r == 219 && art.g == 146 && art.b == 109)
          pixels[at] = behind[at];
      }
  }

  // Fireball flight, first version (owner 2026-12-12): flies forward in half
  // tiles, explodes on a wall or closed door. No damage yet. Size and path
  // follow the measured DOS apple flight until a fireball is measured.
  private const string FireballArtPath = "Assets/Art/Spells/Fireball_32x28.png";
  private const string FireballExplosionArtPath = "Assets/Art/Spells/Fireball_Explosion_145x111.png";
  private const string FireballExplosionSoundPath = "Assets/Audio/Explosion.wav";
  private const double FireballExplosionSeconds = 0.5; // by eye, not measured
  // An explosion on the party's own square fills the whole view (owner's
  // CSBwin recording, 2026-12-12: a still pattern; duration set by the owner below).
  // Three densities (DOS graphics 489-491), chosen by the explosion's energy as
  // in CSBwin DrawClouds: below 32, 32 to 127, 128 and more.
  private static readonly string[] FireballFireTileArtPaths = {
      "Assets/Art/Spells/Fire_effect_tile_489_48x31.png",
      "Assets/Art/Spells/Fire_effect_tile_490_48x31.png",
      "Assets/Art/Spells/Fire_effect_tile_491_48x31.png" };
  // Own-square explosion and damage display time of every explosive spell, set
  // in the field right of the spell mode dropdown (owner 2026-12-14).
  private const string PrefsOwnSquareSecondsKey = "ViewportLayoutEditor.OwnSquareSeconds.v2";
  private static double OwnSquareSeconds => EditorPrefs.GetFloat(PrefsOwnSquareSecondsKey, 0.27f);

  // Apple flight widths, with the last step made smaller so that no two
  // steps draw the ball in the same place (it looked stalled). The last
  // two steps (third square) are estimates, not measured.
  private static readonly int[] FireballPathW = { 15, 13, 10, 8, 6, 5, 4, 3 };

  // Poison Bolt (DOS Des Ven). Owner 2026-12-13: drawn by the fireball
  // algorithm with its own flight and explosion art; the burst is scaled so
  // level 6 two squares ahead is about 27 x 17, as in the DOS clip.
  private const string PoisonBoltArtPath = "Assets/Art/Explosion/Poison_Spell_Bolt_28x24.png";
  private const string PoisonExplosionArtPath = "Assets/Art/Explosion/Poison_Spell_Explosion_147x91.png";
  private const string PoisonExplosionSoundPath = "Assets/Audio/Spell.wav"; // best match to the clip
  private const float PoisonBurstScale = 0.195f;
  // Own square (F1): green tiles 495-497, a 29-row strip. Level 6 shows 496
  // for about 17 frames (owner's DOS clip); no champion damage seen there.
  private static readonly string[] PoisonTileArtPaths = {
      "Assets/Art/Spells/Green_effect_tile_495_48x31.png",
      "Assets/Art/Spells/Green_effect_tile_496_48x31.png",
      "Assets/Art/Spells/Green_effect_tile_497_48x31.png" };
  private const int PoisonRingPixels = 48 * 29;
  private readonly Texture2D[] poisonTileArt = new Texture2D[3];

  // Poison Cloud (DOS Oh Ven), owner's DOS clip "poison cloud at F1 level 6":
  // flies like Poison Bolt, then stays on its square. Strength = remaining
  // energy, 3 less per step until below 6; tile 497 from 128, 496 from 32,
  // else 495 (CSBwin ProcessTT_25). Only the own-square view is built.
  private const double PoisonCloudFirstStepSeconds = 0.3;
  private const double PoisonCloudStepSeconds = 0.222;
  private const double PoisonCloudChangesPerSecond = 6.0; // owner 2026-12-14

  // Lightning Bolt (DOS Oh Kath Ra): flies and explodes like the fireball
  // (CSBwin DrawClouds uses the same explosion art). DOS graphic 463, the view
  // along the line of flight; 464 (side view) is not drawn yet.
  private const string LightningBoltArtPath = "Assets/Art/Spells/Lightning_bolt_short_45x15.png";
  [System.NonSerialized] private Texture2D lightningBoltArt;
  // Owner's DOS clip, level 6 at F2: the burst is seen for 12 frames at 70 Hz.
  private const double LightningExplosionSeconds = 12.0 / 70.0;

  private sealed class SpellMissile
  {
    internal bool lightning; // Lightning Bolt instead of Fireball
    internal bool weaken; // Weaken Nonmaterial Beings (DOS 0xff83): unseen, hurts only nonmaterial monsters
    internal bool openDoor; // Open Door (DOS 0xff84): weaken art, works a door with a button
    internal bool cloud; // Poison Cloud: stays after impact
    internal bool spent; // cloud did its last hit, removed on the next step
    internal double nextPattern; // when the standing cloud's pattern moves again
    internal bool poison; // Poison Bolt instead of Fireball
    internal int level, originX, originY, halfSteps, range, decay;
    internal int launchRange; // for the missile damage that falls with range
    internal int power; // spell power level 1-6
    internal double dropAt; // own square: when the dead drop their items (0 = not pending)
    internal int fireOffset; // where the own-square fire pattern starts
    internal DungeonFacing direction;
    internal bool right, exploding;
    internal bool flipX, flipY; // random explosion mirroring (CSBwin DrawClouds)
    internal double nextTime;
  }

  [System.NonSerialized] private List<SpellMissile> spellMissiles;
  [System.NonSerialized] private Texture2D fireballArt;
  [System.NonSerialized] private Texture2D fireballExplosionArt;
  private readonly Texture2D[] fireballFireTileArt = new Texture2D[3];
  [System.NonSerialized] private Texture2D poisonBoltArt;
  [System.NonSerialized] private Texture2D poisonExplosionArt;

  private void LaunchFireball(int partySlot, int range, int maximumMana, int power,
      bool poison = false, bool cloud = false, bool lightning = false, bool weaken = false,
      bool openDoor = false)
  {
    int cell = partySlot >= 0 && partySlot < partyFormationPositions.Length
        ? partyFormationPositions[partySlot] : 0;
    // CSBwin CharacterThrowsSpell: energy lost per step depends on maximum mana.
    int decay = 10 - Mathf.Min(8, maximumMana / 8);
    if (range < 4 * decay)
    {
      range += 3;
      decay -= 1;
    }
    spellMissiles ??= new List<SpellMissile>();
    trackedPartyX = previewX;
    trackedPartyY = previewY;
    spellMissiles.Add(new SpellMissile {
      level = previewDungeonLevel, originX = previewX, originY = previewY,
      direction = previewFacing, range = range, launchRange = range, decay = decay,
      power = power, poison = poison, cloud = cloud, lightning = lightning, weaken = weaken, openDoor = openDoor, fireOffset = UnityEngine.Random.Range(0, FireRingPixels),
      right = cell == 1 || cell == 2, // cells clockwise from top left
      nextTime = GameTime + GenericThrowStepSeconds
    });
    EditorApplication.update -= UpdateSpellMissiles;
    EditorApplication.update += UpdateSpellMissiles;
    PresentEditModePreviewToGameView();
  }

  // LIGHTNING action of a charged weapon (owner 2026-12-24), CSBwin
  // AttackWithSpell: one charge, mana 7 - min(6, Air mastery), range 180; short
  // of mana the bolt still flies, with less range. False = no charge left.
  private bool ShootActionHandLightning(HeroDefinition hero, int partySlot)
  {
    if (!TryUseActionHandItemCharge(hero))
    {
      ShowInfo("LIGHTNING: NO CHARGES LEFT");
      return false;
    }
    int needed = 7 - Mathf.Min(6, GetDosSkillMastery(hero, 17));
    int mana = GetPreviewChampionMana(hero);
    int range = 180;
    if (mana < needed)
    {
      range = Mathf.Max(2, range * mana / needed);
      needed = mana;
    }
    previewChampionMana[hero.Name] = mana - needed;
    // Power 6: only decides how far the explosion is heard.
    LaunchFireball(partySlot, range, GetPreviewChampionMaximumMana(hero), 6, lightning: true);
    return true;
  }

  // FIREBALL action of a charged weapon: as LIGHTNING, but Fire mastery and
  // range 150 (CSBwin AttackWithSpell, not yet checked against DOS).
  private bool ShootActionHandFireball(HeroDefinition hero, int partySlot)
  {
    if (!TryUseActionHandItemCharge(hero))
    {
      ShowInfo("FIREBALL: NO CHARGES LEFT");
      return false;
    }
    int needed = 7 - Mathf.Min(6, GetDosSkillMastery(hero, 16));
    int mana = GetPreviewChampionMana(hero);
    int range = 150;
    if (mana < needed)
    {
      range = Mathf.Max(2, range * mana / needed);
      needed = mana;
    }
    previewChampionMana[hero.Name] = mana - needed;
    LaunchFireball(partySlot, range, GetPreviewChampionMaximumMana(hero), 6);
    return true;
  }

  // FIRESHIELD action of a weapon: the party fire shield of the spell for 280
  // ticks, 4 mana; with less mana half as long, with none it fails. From CSBwin
  // as remembered, not yet checked against DOS.
  private bool UsePartyFireShieldAction(HeroDefinition hero)
  {
    int mana = GetPreviewChampionMana(hero);
    if (mana <= 0)
    {
      ShowInfo("FIRESHIELD: NO MANA");
      return false;
    }
    int ticks = mana < 4 ? 140 : 280;
    previewChampionMana[hero.Name] = Mathf.Max(0, mana - 4);
    int value = ticks / 32;
    if (previewFireShield > 50) value /= 4;
    previewFireShield += value;
    AddPreviewSpellTimer(PreviewSpellTimerKind.FireShield, value, ticks);
    ShowInfo("FIRE SHIELD +" + value + " = " + previewFireShield + " for " + ticks + " ticks");
    return true;
  }

  // SPELLSHIELD action of a wand: one charge and 4 mana for the party spell
  // shield, timed and stacked like the Fire Shield. From CSBwin as remembered,
  // not yet checked against DOS.
  private bool UsePartySpellShieldAction(HeroDefinition hero)
  {
    int mana = GetPreviewChampionMana(hero);
    if (mana <= 0 || !TryUseActionHandItemCharge(hero))
    {
      ShowInfo(mana <= 0 ? "SPELLSHIELD: NO MANA" : "SPELLSHIELD: NO CHARGES LEFT");
      return false;
    }
    int ticks = mana < 4 ? 140 : 280;
    previewChampionMana[hero.Name] = Mathf.Max(0, mana - 4);
    int value = ticks / 32;
    if (previewSpellShield > 50) value /= 4;
    previewSpellShield += value;
    AddPreviewSpellTimer(PreviewSpellTimerKind.SpellShield, value, ticks);
    ShowInfo("SPELL SHIELD +" + value + " = " + previewSpellShield + " for " + ticks + " ticks");
    return true;
  }

  // INVOKE action of the complete Firestaff: poison bolt, poison cloud or
  // dispell (the weaken missile) one time in six each, otherwise a fireball;
  // range 100-227, mana 7 - min(6, Wizard mastery), no charges; short of mana
  // it still fires, with less range. From research the owner gave (2026-12-25),
  // not yet checked against DOS.
  private void InvokeFirestaffAction(HeroDefinition hero, int partySlot)
  {
    int needed = 7 - Mathf.Min(6, GetDosSkillMastery(hero, 3));
    int mana = GetPreviewChampionMana(hero);
    int range = 100 + UnityEngine.Random.Range(0, 128);
    if (mana < needed)
    {
      range = Mathf.Max(2, range * mana / needed);
      needed = mana;
    }
    previewChampionMana[hero.Name] = mana - needed;
    int roll = UnityEngine.Random.Range(0, 6);
    LaunchFireball(partySlot, range, GetPreviewChampionMaximumMana(hero), 6,
        poison: roll == 0 || roll == 1, cloud: roll == 1, weaken: roll == 2);
  }

  // FUSE action of the complete Firestaff: a full-power Dispell burst (the
  // weaken missile) on the square ahead, no mana, no charges; nothing on a wall
  // or closed door. From research the owner gave (2026-12-25), not yet checked
  // against DOS. The Lord Chaos ending is not built.
  private void FuseFirestaffAction()
  {
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    if (!IsOpenForSpellMissile(previewX + fx, previewY + fy)) return;
    var burst = new SpellMissile {
      level = previewDungeonLevel, originX = previewX, originY = previewY,
      direction = previewFacing, halfSteps = 2, range = 255, power = 6, weaken = true
    };
    spellMissiles ??= new List<SpellMissile>();
    trackedPartyX = previewX;
    trackedPartyY = previewY;
    spellMissiles.Add(burst);
    ExplodeSpellMissile(burst, GameTime);
    EditorApplication.update -= UpdateSpellMissiles;
    EditorApplication.update += UpdateSpellMissiles;
    PresentEditModePreviewToGameView();
  }

  // FLUXCAGE action of the complete Firestaff: a cage on the square ahead, not
  // on stone or stairs, for 100 ticks (research the owner gave, 2026-12-25).
  // The nine front frames and the 18 side frames were cut from the owner's two
  // DOS videos (same day). A cage is drawn directly ahead or directly
  // beside the party; no other view is drawn. Holding Lord Chaos is not built.
  private const string FluxcageArtPath = "Assets/Art/Spells/Fluxcage_frames_160x999.png";
  private const int FluxcageFrames = 9, FluxcageWidth = 160, FluxcageHeight = 111;
  private const int FluxcageX = 32, FluxcageDisplayY = 42;
  // Cage beside the party: a strip at the screen edge, the full view high.
  private const string FluxcageSideArtPath = "Assets/Art/Spells/Fluxcage_side_frames_33x2448.png";
  private const int FluxcageSideWidth = 33, FluxcageSideHeight = 136, FluxcageSideDisplayY = 33;
  private const int FluxcageSideFrames = 18;
  private const double FluxcageSeconds = 100.0 / 6.0;
  private const double FluxcageFrameSeconds = 0.22; // 15-16 video frames at 70 Hz
  // Cage two squares ahead (F3): seven frames from the owner's DOS video.
  private const string FluxcageFarArtPath = "Assets/Art/Spells/Fluxcage_f3_frames_106x518.png";
  private const int FluxcageFarFrames = 7, FluxcageFarWidth = 106, FluxcageFarHeight = 74;
  private const int FluxcageFarX = 59, FluxcageFarDisplayY = 52;
  [System.NonSerialized] private Color32[] fluxcageFarArt;
  // Cage two squares ahead and one to the side (F3): 12 frames from the owner's
  // DOS video of the right side; the left side mirrors them.
  // Cage three squares ahead and one to the side (F4): 7 frames from the owner's
  // DOS video of the right side; the left side mirrors them.
  private const string FluxcageFarthestSideArtPath = "Assets/Art/Spells/Fluxcage_f4_side_frames_83x343.png";
  private const int FluxcageFarthestSideFrames = 7, FluxcageFarthestSideWidth = 83;
  private const int FluxcageFarthestSideX = 134;  // right side, in the viewport
  [System.NonSerialized] private Color32[] fluxcageFarthestSideArt;
  private const string FluxcageFarSideArtPath = "Assets/Art/Spells/Fluxcage_f3_side_frames_78x888.png";
  private const int FluxcageFarSideFrames = 12, FluxcageFarSideWidth = 78;
  [System.NonSerialized] private Color32[] fluxcageFarSideArt;
  // Cage three squares ahead (F4): nine frames from the owner's DOS video.
  private const string FluxcageFarthestArtPath = "Assets/Art/Spells/Fluxcage_f4_frames_70x441.png";
  private const int FluxcageFarthestFrames = 9, FluxcageFarthestWidth = 70, FluxcageFarthestHeight = 49;
  private const int FluxcageFarthestX = 77, FluxcageFarthestDisplayY = 58;
  [System.NonSerialized] private Color32[] fluxcageFarthestArt;
  // Party inside a cage (F1): one DOS picture from the owner, the whole view.
  private const string FluxcageOwnArtPath = "Assets/Art/Spells/Fluxcage_own_square_224x136.png";
  [System.NonSerialized] private Color32[] fluxcageOwnArt;
  // Cage ahead and to one side (F2 left or right): a DOS picture from the owner
  // each with and without a wall ahead; colours set to those of the other frames.
  private const string FluxcageDiagonalArtPath = "Assets/Art/Spells/Fluxcage_front_side_32x111.png";
  private const string FluxcageDiagonalOpenArtPath =
      "Assets/Art/Spells/Fluxcage_front_side_open_60x111.png";
  private const int FluxcageDiagonalWidth = 32, FluxcageDiagonalOpenWidth = 60;
  [System.NonSerialized] private Color32[] fluxcageArt, fluxcageSideArt, fluxcageDiagonalArt,
      fluxcageDiagonalOpenArt;
  [System.NonSerialized] private List<(int level, int x, int y, double until)> fluxcages;
  [System.NonSerialized] private long fluxcageShownFrame;

  private void UseFluxcageAction()
  {
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    int x = previewX + fx, y = previewY + fy;
    if (previewMiniMap == null || !previewMiniMap.IsInside(x, y)) return;
    DungeonSourceTileType type = previewMiniMap.GetTile(x, y).SourceType;
    if (type == DungeonSourceTileType.Wall || type == DungeonSourceTileType.Stairs) return;
    fluxcages ??= new List<(int level, int x, int y, double until)>();
    fluxcages.Add((previewDungeonLevel, x, y, GameTime + FluxcageSeconds));
    EditorApplication.update -= UpdateFluxcages;
    EditorApplication.update += UpdateFluxcages;
    PresentEditModePreviewToGameView();
  }

  // Redraws for each new frame and when a cage vanishes.
  private void UpdateFluxcages()
  {
    double now = GameTime;
    int removed = fluxcages == null ? 0 : fluxcages.RemoveAll(cage => now >= cage.until);
    if (fluxcages == null || fluxcages.Count == 0)
      EditorApplication.update -= UpdateFluxcages;
    long frame = (long)(now / FluxcageFrameSeconds);
    if (removed == 0 && frame == fluxcageShownFrame) return;
    fluxcageShownFrame = frame;
    PresentEditModePreviewToGameView();
    RepaintGameViews();
  }

  private void PaintFluxcage(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (fluxcages == null || championSheetVisible) return;
    GetFloorItemViewBasis(previewFacing, out int fx, out int fy, out int rx, out int ry);
    long tick = (long)(GameTime / FluxcageFrameSeconds);
    // Farthest first. A wall or closed door hides the squares behind it.
    if (HasFluxcageAt(previewX + 3 * fx, previewY + 3 * fy)
        && IsOpenForSpellMissile(previewX + fx, previewY + fy)
        && IsOpenForSpellMissile(previewX + 2 * fx, previewY + 2 * fy))
      PaintFluxcageDistant(pixels, tick, ref fluxcageFarthestArt, FluxcageFarthestArtPath,
          FluxcageFarthestFrames, FluxcageFarthestWidth, FluxcageFarthestHeight,
          FluxcageFarthestX, FluxcageFarthestDisplayY);
    // F4 to the side: hidden like the F3 side below, one square deeper.
    for (int side = -1; side <= 1; side += 2)
    {
      int nearX = previewX + 2 * fx + side * rx, nearY = previewY + 2 * fy + side * ry;
      if (HasFluxcageAt(nearX + fx, nearY + fy)
          && IsOpenForSpellMissile(previewX + fx, previewY + fy)
          && IsOpenForSpellMissile(previewX + 2 * fx, previewY + 2 * fy)
          && IsOpenForSpellMissile(nearX, nearY))
        PaintFluxcageFarthestSide(pixels, tick, side < 0);
    }
    // The square before it, to the same side, must not hide it.
    for (int side = -1; side <= 1; side += 2)
    {
      int nearX = previewX + fx + side * rx, nearY = previewY + fy + side * ry;
      if (HasFluxcageAt(nearX + fx, nearY + fy)
          && IsOpenForSpellMissile(previewX + fx, previewY + fy)
          && IsOpenForSpellMissile(nearX, nearY))
        PaintFluxcageFarSide(pixels, tick, side < 0);
    }
    if (HasFluxcageAt(previewX + 2 * fx, previewY + 2 * fy)
        && IsOpenForSpellMissile(previewX + fx, previewY + fy))
      PaintFluxcageDistant(pixels, tick, ref fluxcageFarArt, FluxcageFarArtPath,
          FluxcageFarFrames, FluxcageFarWidth, FluxcageFarHeight,
          FluxcageFarX, FluxcageFarDisplayY);
    if (HasFluxcageAt(previewX + fx, previewY + fy)
        && LoadFluxcageArt(ref fluxcageArt, FluxcageArtPath,
            FluxcageWidth, FluxcageHeight * FluxcageFrames))
    {
      // Texture rows run bottom up, so the first frame is the last block.
      int first = (FluxcageFrames - 1 - (int)(tick % FluxcageFrames))
          * FluxcageHeight * FluxcageWidth;
      int bottom = DisplayYToUnityY(FluxcageDisplayY, FluxcageHeight);
      for (int row = 0; row < FluxcageHeight; row++)
        for (int column = 0; column < FluxcageWidth; column++)
        {
          Color32 dot = fluxcageArt[first + row * FluxcageWidth + column];
          if (dot.a > 0)
            pixels[(bottom + row) * PreviewWidth + FluxcageX + column] = dot;
        }
    }
    // A wall beside the party hides the square ahead of it.
    for (int side = -1; side <= 1; side += 2)
    {
      int besideX = previewX + side * rx, besideY = previewY + side * ry;
      if (HasFluxcageAt(besideX + fx, besideY + fy) && previewMiniMap != null
          && previewMiniMap.IsInside(besideX, besideY)
          && previewMiniMap.GetTile(besideX, besideY).Type != DungeonTileType.Wall)
        PaintFluxcageDiagonal(pixels, tick, side > 0);
    }
    if (HasFluxcageAt(previewX - rx, previewY - ry)) PaintFluxcageSide(pixels, tick, false);
    if (HasFluxcageAt(previewX + rx, previewY + ry)) PaintFluxcageSide(pixels, tick, true);
    if (HasFluxcageAt(previewX, previewY)) PaintFluxcageOwnSquare(pixels, tick);
  }

  // The right side is the left one mirrored (no DOS recording of it yet).
  private void PaintFluxcageSide(Color32[] pixels, long tick, bool rightSide)
  {
    if (!LoadFluxcageArt(ref fluxcageSideArt, FluxcageSideArtPath,
        FluxcageSideWidth, FluxcageSideHeight * FluxcageSideFrames)) return;
    int first = (FluxcageSideFrames - 1 - (int)(tick % FluxcageSideFrames))
        * FluxcageSideHeight * FluxcageSideWidth;
    int bottom = DisplayYToUnityY(FluxcageSideDisplayY, FluxcageSideHeight);
    for (int row = 0; row < FluxcageSideHeight; row++)
      for (int column = 0; column < FluxcageSideWidth; column++)
      {
        Color32 dot = fluxcageSideArt[first + row * FluxcageSideWidth + column];
        if (dot.a > 0)
          pixels[(bottom + row) * PreviewWidth
              + (rightSide ? DungeonViewportWidth - 1 - column : column)] = dot;
      }
  }

  // It shimmers by its four mirrorings; the right side mirrors the left.
  private void PaintFluxcageDiagonal(Color32[] pixels, long tick, bool rightSide)
  {
    // Without a wall ahead more of the cage shows.
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    bool wallAhead = !previewMiniMap.IsInside(previewX + fx, previewY + fy)
        || previewMiniMap.GetTile(previewX + fx, previewY + fy).Type == DungeonTileType.Wall;
    int width = wallAhead ? FluxcageDiagonalWidth : FluxcageDiagonalOpenWidth;
    if (wallAhead
        ? !LoadFluxcageArt(ref fluxcageDiagonalArt, FluxcageDiagonalArtPath, width, FluxcageHeight)
        : !LoadFluxcageArt(ref fluxcageDiagonalOpenArt, FluxcageDiagonalOpenArtPath,
            width, FluxcageHeight))
      return;
    Color32[] art = wallAhead ? fluxcageDiagonalArt : fluxcageDiagonalOpenArt;
    // The open strip has a shaped edge, so its pattern slides down inside each
    // column instead of being mirrored.
    bool flipX = wallAhead && (tick & 1) != 0;
    bool flipY = wallAhead && (tick & 2) != 0;
    int bottom = DisplayYToUnityY(FluxcageDisplayY, FluxcageHeight);
    for (int column = 0; column < width; column++)
    {
      int low = 0, high = FluxcageHeight - 1;
      if (!wallAhead) // the rows this column of the picture covers
      {
        while (low < high && art[low * width + column].a == 0) low++;
        while (high > low && art[high * width + column].a == 0) high--;
      }
      int span = high - low + 1;
      int slide = wallAhead ? 0 : (int)(tick % 97 * 37 % span);
      for (int row = low; row <= high; row++)
      {
        int from = flipY ? FluxcageHeight - 1 - row : low + (row - low + slide) % span;
        Color32 dot = art[from * width + (flipX ? width - 1 - column : column)];
        if (dot.a > 0)
          pixels[(bottom + row) * PreviewWidth
              + (rightSide ? DungeonViewportWidth - 1 - column : column)] = dot;
      }
    }
  }

  // Drawn over everything else; it shimmers by its four mirrorings.
  private void PaintFluxcageOwnSquare(Color32[] pixels, long tick)
  {
    if (!LoadFluxcageArt(ref fluxcageOwnArt, FluxcageOwnArtPath,
        DungeonViewportWidth, FluxcageSideHeight)) return;
    bool flipX = (tick & 1) != 0, flipY = (tick & 2) != 0;
    int bottom = DisplayYToUnityY(FluxcageSideDisplayY, FluxcageSideHeight);
    for (int row = 0; row < FluxcageSideHeight; row++)
      for (int column = 0; column < DungeonViewportWidth; column++)
      {
        Color32 dot = fluxcageOwnArt[
            (flipY ? FluxcageSideHeight - 1 - row : row) * DungeonViewportWidth
            + (flipX ? DungeonViewportWidth - 1 - column : column)];
        if (dot.a > 0) pixels[(bottom + row) * PreviewWidth + column] = dot;
      }
  }

  // A cage straight ahead at F3 or F4.
  private void PaintFluxcageDistant(Color32[] pixels, long tick, ref Color32[] art, string path,
      int frames, int width, int height, int left, int displayY)
  {
    if (!LoadFluxcageArt(ref art, path, width, height * frames)) return;
    int first = (frames - 1 - (int)(tick % frames)) * height * width;
    int bottom = DisplayYToUnityY(displayY, height);
    for (int row = 0; row < height; row++)
      for (int column = 0; column < width; column++)
      {
        Color32 dot = art[first + row * width + column];
        if (dot.a > 0)
          pixels[(bottom + row) * PreviewWidth + left + column] = dot;
      }
  }

  private void PaintFluxcageFarSide(Color32[] pixels, long tick, bool leftSide)
  {
    if (!LoadFluxcageArt(ref fluxcageFarSideArt, FluxcageFarSideArtPath,
        FluxcageFarSideWidth, FluxcageFarHeight * FluxcageFarSideFrames)) return;
    int first = (FluxcageFarSideFrames - 1 - (int)(tick % FluxcageFarSideFrames))
        * FluxcageFarHeight * FluxcageFarSideWidth;
    int bottom = DisplayYToUnityY(FluxcageFarDisplayY, FluxcageFarHeight);
    for (int row = 0; row < FluxcageFarHeight; row++)
      for (int column = 0; column < FluxcageFarSideWidth; column++)
      {
        Color32 dot = fluxcageFarSideArt[first + row * FluxcageFarSideWidth + column];
        if (dot.a > 0)
          pixels[(bottom + row) * PreviewWidth + (leftSide
              ? FluxcageFarSideWidth - 1 - column
              : DungeonViewportWidth - FluxcageFarSideWidth + column)] = dot;
      }
  }

  private void PaintFluxcageFarthestSide(Color32[] pixels, long tick, bool leftSide)
  {
    if (!LoadFluxcageArt(ref fluxcageFarthestSideArt, FluxcageFarthestSideArtPath,
        FluxcageFarthestSideWidth, FluxcageFarthestHeight * FluxcageFarthestSideFrames)) return;
    int first = (FluxcageFarthestSideFrames - 1 - (int)(tick % FluxcageFarthestSideFrames))
        * FluxcageFarthestHeight * FluxcageFarthestSideWidth;
    int bottom = DisplayYToUnityY(FluxcageFarthestDisplayY, FluxcageFarthestHeight);
    for (int row = 0; row < FluxcageFarthestHeight; row++)
      for (int column = 0; column < FluxcageFarthestSideWidth; column++)
      {
        Color32 dot = fluxcageFarthestSideArt[first + row * FluxcageFarthestSideWidth + column];
        int x = FluxcageFarthestSideX + column;
        if (dot.a > 0)
          pixels[(bottom + row) * PreviewWidth
              + (leftSide ? DungeonViewportWidth - 1 - x : x)] = dot;
      }
  }

  private bool HasFluxcageAt(int x, int y) =>
      fluxcages.Exists(cage => cage.level == previewDungeonLevel
          && cage.x == x && cage.y == y && GameTime < cage.until);

  private bool LoadFluxcageArt(ref Color32[] target, string path, int width, int height)
  {
    if (target != null) return true;
    if (!File.Exists(path))
    {
      Debug.LogError("Fluxcage art missing: " + path);
      return false;
    }
    Texture2D art = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    if (art.LoadImage(File.ReadAllBytes(path)) && art.width == width && art.height == height)
      target = art.GetPixels32();
    else
      Debug.LogError("Fluxcage art must be " + width + "x" + height + ": " + path);
    DestroyImmediate(art);
    return target != null;
  }

  // Window (The Conduit): see through the wall ahead, as Magic Vision does.
  // Duration is the owner's Magic Vision time at power 6 (60 s); the DOS
  // duration of this action is unconfirmed.
  private void UseWindowAction()
  {
    previewSeeThruWalls++;
    AddPreviewSpellTimer(PreviewSpellTimerKind.SeeThruWalls, 1, 360);
    PresentEditModePreviewToGameView();
  }

  // LIGHT action of a charged staff: one charge, then two steps of the light
  // table that fade after 2500 ticks. From CSBwin as remembered, not yet
  // checked against DOS.
  private bool UseLightAction(HeroDefinition hero)
  {
    if (!TryUseActionHandItemCharge(hero))
    {
      ShowInfo("LIGHT: NO CHARGES LEFT");
      return false;
    }
    previewMagicBrightness += DosLightPowerToLightAmount[2];
    AddPreviewSpellTimer(PreviewSpellTimerKind.Light, -2, 2500);
    UpdateAutomaticLightStage();
    return true;
  }

  private void ExplodeSpellMissile(SpellMissile missile, double now)
  {
    if (missile.weaken)
    {
      ExplodeWeakenMissile(missile, now);
      return;
    }
    if (missile.lightning)
    {
      // CSBwin ProcessMissileEncounter: the explosion gets half the remaining
      // energy; with none left there is no explosion.
      missile.range /= 2;
      if (missile.range == 0)
      {
        missile.level = -1; // not drawn, removed on the next update
        missile.nextTime = now;
        return;
      }
    }
    missile.exploding = true;
    damageSnapshotPending = true; // testing aid: one screenshot per explosion
    missile.flipX = UnityEngine.Random.value < 0.5f;
    missile.flipY = UnityEngine.Random.value < 0.5f;
    // Owner 2026-12-27: fireball and lightning bursts away from the party last
    // as long as in DOS. Own square and poison bolt keep the ViewEdit seconds.
    missile.nextTime = now + (IsOnPartySquare(missile) || missile.poison ? OwnSquareSeconds
        : missile.lightning ? LightningExplosionSeconds : MeasuredExplosionSeconds);
    // Owner rule 2026-12-13: an explosion sounds, also a weak one away from
    // the party, except far away (see FireballExplosionVolume).
    float volume = FireballExplosionVolume(missile);
    if (volume > 0f)
      PlayEditorPreviewClip(
          AssetDatabase.LoadAssetAtPath<AudioClip>(
              missile.poison ? PoisonExplosionSoundPath : FireballExplosionSoundPath), volume);
    if (missile.cloud)
    {
      missile.nextTime = now + PoisonCloudFirstStepSeconds;
      return;
    }
    if (missile.poison && IsOnPartySquare(missile))
    {
      missile.nextTime = now + OwnSquareSeconds; // damage not built
      return;
    }
    if (IsOnPartySquare(missile))
    {
      DamagePreviewPartyByFire(missile.range, missile.lightning);
      missile.dropAt = now + 0.05;
    }
    else if (!missile.poison)
      DamageMonstersByExplosion(missile);
  }

  // Weaken Nonmaterial Beings (DOS missile 0xff83, cloud 0xff82). The missile is
  // not drawn and the burst is half a fireball's; only nonmaterial monsters are
  // hurt (Research_Results/Magic/Generic_Spell_and_Projectile_Research.md, 4-5).
  // Owner 2026-12-27: the burst lasts as in the DOS clip (15 frames at 70 Hz).
  private const double WeakenExplosionSeconds = 15.0 / 70.0;
  private const string WeakenProjectileArtPath = "Assets/Art/Spells/Blue_magical_projectile_16x8.png";
  private const string WeakenBurstArtPath = "Assets/Art/Spells/Multicolor_magical_burst_112x97.png";
  [System.NonSerialized] private Texture2D weakenProjectileArt, weakenBurstArt;

  private void ExplodeWeakenMissile(SpellMissile missile, double now)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    int x = missile.originX + fx * (missile.halfSteps / 2);
    int y = missile.originY + fy * (missile.halfSteps / 2);
    int level = missile.level;
    // The burst is drawn for a moment (as the hit flash holds), then removed.
    missile.exploding = true;
    missile.flipX = UnityEngine.Random.value < 0.5f;
    missile.flipY = UnityEngine.Random.value < 0.5f;
    missile.nextTime = now + (IsOnPartySquare(missile) ? OwnSquareSeconds : WeakenExplosionSeconds);
    damageSnapshotPending = true; // testing aid: one screenshot per explosion
    // Like every explosion it sounds, quieter with distance (owner: no sound before).
    float burstVolume = FireballExplosionVolume(missile);
    if (burstVolume > 0f)
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>(PoisonExplosionSoundPath), burstVolume);
    if (missile.openDoor) return; // the door was already worked; no damage built
    // Stopped at the edge of a square (odd half step): the target is the next one.
    DosMonsterPlacementRow monster = FindPreviewMonsterAt(level, x + fx * (missile.halfSteps % 2), y + fy * (missile.halfSteps % 2))
        ?? FindPreviewMonsterAt(level, x, y);
    if (monster == null || monster.health == null || monster.health.Length < monster.count) return;
    DosMonsterTypeRow type = System.Array.Find(dosMonsterPreviewData.types,
        row => row != null && row.type == monster.type);
    if (type == null || !type.nonMaterial || type.invincible) return;

    int baseDamage = missile.range / 2 + 1;
    baseDamage += UnityEngine.Random.Range(0, baseDamage);
    int damage = baseDamage / 2;
    int survivors = 0, survivorCells = 0;
    for (int member = 0; member < monster.count; member++)
    {
      int health = monster.health[member];
      int remaining = health == ushort.MaxValue ? health : health - damage;
      if (remaining <= 0) continue;
      monster.health[survivors] = remaining;
      if (monster.cells != 255)
        survivorCells |= ((monster.cells >> (2 * member)) & 3) << (2 * survivors);
      survivors++;
    }
    if (monster.cells != 255) monster.cells = survivorCells;
    monster.count = survivors;
    monster.defeated = survivors == 0;
    if (monster.defeated) DropPreviewMonsterCarried(monster);
    DosMonsterBehaviourPreview.ForgetAttack(monster.level, monster.x, monster.y, monster.type);
    ShowInfo("WEAKEN NONMATERIAL hit for " + damage + (survivors == 0 ? ", destroyed" : ""));
    // The hit flash is a play-mode overlay; edit-mode preview only shows the message.
    if (Application.isPlaying) NonmaterialHitFlash.Instance.Play();
    lastDoorVisualSignature = null;
  }

  private void UpdateSpellMissiles()
  {
    if (spellMissiles == null || spellMissiles.Count == 0)
    {
      EditorApplication.update -= UpdateSpellMissiles;
      return;
    }
    double now = GameTime;
    bool changed = false;
    bool partyMoved = previewX != trackedPartyX || previewY != trackedPartyY;
    int movedX = previewX - trackedPartyX, movedY = previewY - trackedPartyY;
    if (partyMoved)
    {
      trackedPartyX = previewX;
      trackedPartyY = previewY;
      trackedPartyMoveTime = now;
    }
    // Running: the last step is no older than a slow step takes.
    bool partyStanding = now - trackedPartyMoveTime > 5 * GenericThrowStepSeconds;
    for (int i = spellMissiles.Count - 1; i >= 0; --i)
    {
      SpellMissile missile = spellMissiles[i];
      // The dead drop their items one update after fire and damage were drawn:
      // dropping takes a while and would hold the picture back.
      if (missile.dropAt > 0 && now >= missile.dropAt)
      {
        missile.dropAt = 0;
        DropPendingDeadChampions();
        changed = true;
      }
      // Contact (CSBwin MissileTimer): a fireball that reaches a standing party,
      // or that the party steps into from the side or head-on, explodes on
      // them. Following it never does (owner 2026-12-13: it cannot be caught).
      // On its launch square it is only leaving the casters.
      if (!missile.exploding && missile.level == previewDungeonLevel
          && ((partyMoved && !IsFollowing(missile, movedX, movedY)) || partyStanding)
          && IsOnPartySquare(missile) && !IsOnLaunchSquare(missile))
      {
        ExplodeSpellMissile(missile, now);
        changed = true;
        continue;
      }
      if (!missile.exploding && missile.level == previewDungeonLevel
          && TryHitMonsterWithSpell(missile, now))
      {
        changed = true;
        continue;
      }
      // Owner 2026-12-14: the standing cloud's pattern moves 6 times a second.
      if (missile.cloud && missile.exploding && missile.level == previewDungeonLevel
          && (IsOnPartySquare(missile) || CloudSquaresAhead(missile) > 0)
          && now >= missile.nextPattern)
      {
        missile.nextPattern = now + 1.0 / PoisonCloudChangesPerSecond;
        missile.fireOffset = UnityEngine.Random.Range(0, PoisonRingPixels);
        // Always another of the four mirrorings, so the picture never stands still.
        int turn = UnityEngine.Random.Range(1, 4);
        missile.flipX ^= (turn & 1) != 0;
        missile.flipY ^= (turn & 2) != 0;
        changed = true;
      }
      if (now < missile.nextTime) continue;
      changed = true;
      if (missile.cloud && missile.exploding)
      {
        if (!StepPoisonCloud(missile, now)) spellMissiles.RemoveAt(i);
        continue;
      }
      if (missile.exploding || missile.level != previewDungeonLevel)
      {
        spellMissiles.RemoveAt(i);
        continue;
      }
      DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
      int next = missile.halfSteps + 1;
      bool hit = missile.range <= missile.decay;
      bool expired = hit;
      if (!hit && next / 2 != missile.halfSteps / 2)
      {
        int tx = missile.originX + fx * (next / 2), ty = missile.originY + fy * (next / 2);
        hit = !IsOpenForSpellMissile(tx, ty);
        // A spell missile explodes on the first monster it reaches.
        if (!hit && missile.weaken && FindPreviewMonsterAt(missile.level, tx, ty) != null)
        hit = true;
      }
      // Open Door bursts on any door square it reaches, open or closed (CSBwin
      // ProcessMissileEncounter), unless the spell has run out of range.
      if (!expired && missile.openDoor && next / 2 != missile.halfSteps / 2
          && TryHitDoorWithOpenDoorSpell(missile.originX + fx * (next / 2),
              missile.originY + fy * (next / 2)))
        hit = true;
      if (hit)
      {
        ExplodeSpellMissile(missile, now);
        continue;
      }
      missile.range -= missile.decay;
      missile.halfSteps = next;
      missile.nextTime = now + GenericThrowStepSeconds;
    }
    if (changed)
    {
      PresentEditModePreviewToGameView();
      RepaintGameViews();
    }
  }

  // A fireball exploding on the party square hits every champion. At health 0
  // the champion is dead.
  // Champions killed by the same hit get their dead panel one after the other,
  // in party order (owner 2026-12-13; about 10 frames at 70 Hz in his DOS
  // recording).
  private const double DeadPanelStepSeconds = 0.15;
  [System.NonSerialized] private Dictionary<string, double> pendingDeadPanels;

  private void DelayDeadPanel(string championName, int deathsBefore)
  {
    if (deathsBefore == 0) { pendingDeadPanels?.Remove(championName); return; }
    pendingDeadPanels ??= new Dictionary<string, double>();
    pendingDeadPanels[championName] =
        GameTime + deathsBefore * DeadPanelStepSeconds;
    EditorApplication.update -= ShowPendingDeadPanels;
    EditorApplication.update += ShowPendingDeadPanels;
  }

  private bool IsDeadPanelPending(string championName)
  {
    return pendingDeadPanels != null && pendingDeadPanels.ContainsKey(championName);
  }

  private void ShowPendingDeadPanels()
  {
    var due = new List<string>();
    if (pendingDeadPanels != null)
      foreach (var entry in pendingDeadPanels)
        if (GameTime >= entry.Value) due.Add(entry.Key);
    foreach (string name in due) pendingDeadPanels.Remove(name);
    if (pendingDeadPanels == null || pendingDeadPanels.Count == 0)
      EditorApplication.update -= ShowPendingDeadPanels;
    if (due.Count == 0) return;
    PresentEditModePreviewToGameView();
    RepaintGameViews();
  }

  [System.NonSerialized] private List<(HeroDefinition hero, int slot)> pendingDeadDrops;

  private void DropPendingDeadChampions()
  {
    if (pendingDeadDrops == null || pendingDeadDrops.Count == 0) return;
    for (int i = 0; i < pendingDeadDrops.Count; i++)
      DropDeadChampionItems(pendingDeadDrops[i].hero, pendingDeadDrops[i].slot);
    // Time the panels from now, after all items have been dropped.
    for (int i = 0; i < pendingDeadDrops.Count; i++)
      DelayDeadPanel(pendingDeadDrops[i].hero.Name, i);
    pendingDeadDrops.Clear();
    PassLeadershipFromDeadChampion();
    OpenRestoreMenuIfPartyDead();
  }

  private void DamagePreviewPartyByFire(int energy, bool lightning = false)
  {
    System.Func<int, int> random = limit => UnityEngine.Random.Range(0, limit);
    int damage = lightning
        ? FireDamageRules.LightningExplosionDamage(energy, random)
        : FireDamageRules.ExplosionDamage(energy, random);
    if (damage == 0) return;
    bool anyoneDied = false;
    var dead = new List<string>();
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      int health = GetPreviewChampionHealth(hero);
      if (health <= 0) continue;
      previewChampionShield.TryGetValue(hero.Name, out int shield);
      int lost = FireDamageRules.ChampionDamage(damage,
          previewRaisedValues ? RaisedValue : DosRefAntiFire(hero),
          GetPreviewChampionAttribute(hero, PreviewAttribute.Vitality),
          shield + previewPartyShield, previewFireShield, random);
      previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
      if (lost > 0) ShowChampionDamage(hero.Name, lost);
      Debug.Log(hero.Name + " hurt by " + lost + " fire damage (health " + health + " -> "
          + previewChampionHealth[hero.Name] + (lightning ? ", lightning" : ", fireball")
          + " energy " + energy + ")");
      if (previewChampionHealth[hero.Name] == 0)
      {
        anyoneDied = true;
        DelayDeadPanel(hero.Name, dead.Count);
        dead.Add(hero.Name);
        (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, slot));
      }
    }
    // One scream per explosion, however many champions it killed.
    if (anyoneDied)
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
  }

  // Red splash with the health lost, on the champion's status box. Positions
  // from CSBwin DisplayCharacterDamage; time set by the owner.
  [System.NonSerialized] private Texture2D damageStrip, damageBurst;
  [System.NonSerialized] private Dictionary<string, (int lost, double until)> shownDamage;

  // Testing aid: saves the 320x200 frame in which champions are first shown
  // hurt, to compare with the DOS recording.
  [System.NonSerialized] private bool damageSnapshotPending;

  private static string DamageSnapshotFolder => System.IO.Path.GetFullPath(
      System.IO.Path.Combine(Application.dataPath, "../Logs/DamageSnapshots"));

  // Each recompile starts with no old snapshots (owner 2026-12-25).
  [InitializeOnLoadMethod]
  private static void DeleteDamageSnapshotsOnRecompile()
  {
    UnityEditor.Compilation.CompilationPipeline.compilationStarted += _ =>
    {
      if (!System.IO.Directory.Exists(DamageSnapshotFolder)) return;
      // Only the files: the folder itself may be open in another program.
      foreach (string file in System.IO.Directory.GetFiles(DamageSnapshotFolder))
        try { System.IO.File.Delete(file); }
        catch (System.Exception ex) when (ex is System.IO.IOException
            || ex is System.UnauthorizedAccessException)
        {
          Debug.LogWarning("DAMAGE SNAPSHOT not deleted, file in use: " + file);
        }
    };
  }

  private void SaveDamageSnapshotIfPending()
  {
    if (!damageSnapshotPending) return;
    damageSnapshotPending = false;
    string folder = DamageSnapshotFolder;
    System.IO.Directory.CreateDirectory(folder);
    string path = System.IO.Path.Combine(folder,
        "damage_" + System.DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".png");
    System.IO.File.WriteAllBytes(path, editModePreviewTexture.EncodeToPNG());
    Debug.Log("DAMAGE SNAPSHOT saved: " + path);
  }

  // seconds 0 = the own-square time of the explosive spells.
  private void ShowChampionDamage(string championName, int lost, double seconds = 0)
  {
    damageSnapshotPending = true;
    if (shownDamage == null) shownDamage = new Dictionary<string, (int, double)>();
    shownDamage[championName] = (lost, GameTime + (seconds > 0 ? seconds : OwnSquareSeconds));
    EditorApplication.update -= ExpireChampionDamage;
    EditorApplication.update += ExpireChampionDamage;
  }

  private void ExpireChampionDamage()
  {
    var expired = new List<string>();
    if (shownDamage != null)
      foreach (var entry in shownDamage)
        if (GameTime >= entry.Value.until) expired.Add(entry.Key);
    foreach (string name in expired) shownDamage.Remove(name);
    if (shownDamage == null || shownDamage.Count == 0)
      EditorApplication.update -= ExpireChampionDamage;
    if (expired.Count == 0) return;
    PresentEditModePreviewToGameView();
    RepaintGameViews();
  }

  // A small strip over the name, or the big burst while the inventory is open.
  private void PaintChampionDamage(Color32[] pixels, Dictionary<char, Color32[]> glyphs,
      HeroDefinition hero, int left, bool inventoryOfHero)
  {
    if (shownDamage == null || !shownDamage.TryGetValue(hero.Name, out var shown)) return;
    // As in DOS, a champion killed by the hit shows no damage strip.
    if (!inventoryOfHero && GetPreviewChampionHealth(hero) <= 0) return;
    int digits = shown.lost.ToString().Length;
    if (inventoryOfHero)
      BlitPartyHudTexture(pixels, LoadSpellArt(ref damageBurst,
          "Assets/Art/UI/Damage_burst_filled_32x29.png"), left + 7, 0);
    else
      BlitPartyHudTexture(pixels, LoadSpellArt(ref damageStrip,
          "Assets/Art/UI/Damage_effect_strip_45x7.png"), left, 0);
    int x = left + (inventoryOfHero ? 21 : 19) - 3 * (System.Math.Min(digits, 3) - 1);
    DrawPreviewStatusLine(pixels, glyphs, shown.lost.ToString(), inventoryOfHero ? 12 : 1,
        new Color32(255, 255, 255, 255), screenX: x);
  }

  // One step of a standing cloud; false when it is used up.
  private bool StepPoisonCloud(SpellMissile missile, double now)
  {
    // Owner 2026-12-14: the damage stripes go together with the cloud.
    if (missile.spent)
    {
      if (missile.level == previewDungeonLevel && IsOnPartySquare(missile))
        shownDamage?.Clear();
      return false;
    }
    if (missile.level == previewDungeonLevel && IsOnPartySquare(missile))
    {
      DamagePreviewPartyByPoisonCloud(missile.range);
      missile.dropAt = now + 0.05;
    }
    else
      DamageMonstersByPoisonCloud(missile);
    missile.nextTime = now + PoisonCloudStepSeconds;
    // Last hit: it is seen for one step, then the cloud is removed.
    if (missile.range < 6)
    {
      missile.spent = true;
      return true;
    }
    missile.range -= 3;
    return true;
  }

  // CSBwin ProcessTT_25 and DamageAllCharacters: no armor or shield applies.
  private void DamagePreviewPartyByPoisonCloud(int strength)
  {
    int damage = Mathf.Max(1, Mathf.Min(strength / 32, 4) + UnityEngine.Random.Range(0, 2));
    int spread = damage / 8 + 1;
    bool anyoneDied = false;
    int deadCount = 0;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null) continue;
      int health = GetPreviewChampionHealth(hero);
      if (health <= 0) continue;
      int lost = Mathf.Max(1, damage - spread + UnityEngine.Random.Range(0, 2 * spread));
      previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
      ShowChampionDamage(hero.Name, lost);
      if (previewChampionHealth[hero.Name] == 0)
      {
        anyoneDied = true;
        DelayDeadPanel(hero.Name, deadCount++);
        (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, slot));
      }
    }
    damageSnapshotPending = false; // no screenshot for every cloud step
    if (anyoneDied)
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
  }

  private bool IsOpenForSpellMissile(int x, int y)
  {
    if (previewMiniMap == null || !previewMiniMap.CanEnter(x, y)) return false;
    if (previewMiniMap.GetTile(x, y).SourceType != DungeonSourceTileType.Door) return true;
    // Door state 0 = open, 5 = destroyed.
    return previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door)
        && (door.CurrentState == 0 || door.CurrentState == 5);
  }

  // CSBwin: a door that is not destroyed stops the spell; with a button it is
  // toggled, like pressing the button. A door already moving is left alone.
  private bool TryHitDoorWithOpenDoorSpell(int x, int y)
  {
    if (previewMiniMap == null
        || !previewMiniMap.TryGetDoorData(x, y, out DungeonMap.DoorData door)
        || door.CurrentState == 5)
      return false;
    if (previewMiniMap.TryToggleDoorFromButton(x, y))
    {
      lastDoorOpeningPreviewTime = GameTime;
      lastDoorVisualSignature = null;
    }
    return true;
  }

  // Quieter with distance. The steps are the owner's choice, not measured from DOS.
  private float FireballExplosionVolume(SpellMissile missile)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    int dx = missile.originX + fx * (missile.halfSteps / 2) - previewX;
    int dy = missile.originY + fy * (missile.halfSteps / 2) - previewY;
    int distance = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
    // Owner 2026-12-13: from F6 (five squares) on, chance decides the lowest
    // level still heard: F6 level 2 or 3, F7 3 or 4, F8 4 or 5; beyond F8
    // nothing. The caster must also have made it strong (energy over 80).
    if (distance >= 5)
    {
      int lowestHeard = distance - 3 + UnityEngine.Random.Range(0, 2);
      if (distance > 7 || missile.power < lowestHeard || missile.range <= 80) return 0f;
    }
    // Own square, then F2 ... F8 (owner 2026-12-13: smoother than DOS).
    float[] volumes = { 1f, 0.6f, 0.4f, 0.28f, 0.2f, 0.14f, 0.1f, 0.07f };
    return volumes[Mathf.Min(distance, volumes.Length - 1)];
  }

  // Fireball against a wall two or three squares ahead, level 1 values taken from the owner's
  // DOS recording (2026-12-13): 27 x 20 at (127, 80) from the right-hand
  // caster side (left side mirrored), 19 frames at 70 Hz.
  private const double MeasuredExplosionSeconds = 0.27;

  // Squares ahead of an exploding missile that has a DOS measurement:
  // 1 = F2, 2 = F3, 3 = F4, 4 = F5, 0 = no measurement.
  private int MeasuredExplosionSquares(SpellMissile missile)
  {
    if (missile.halfSteps % 2 != 1) return 0;
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    int dx = missile.originX + fx * (missile.halfSteps / 2) - previewX;
    int dy = missile.originY + fy * (missile.halfSteps / 2) - previewY;
    for (int squares = 1; squares <= 4; squares++)
      if (dx == fx * squares && dy == fy * squares) return squares;
    return 0;
  }

  [System.NonSerialized] private int trackedPartyX, trackedPartyY;
  [System.NonSerialized] private double trackedPartyMoveTime;

  // True when the party's last step went the way the missile flies.
  private static bool IsFollowing(SpellMissile missile, int movedX, int movedY)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    return movedX == fx && movedY == fy;
  }

  private static bool IsOnLaunchSquare(SpellMissile missile) => missile.halfSteps < 2;

  private bool IsOnPartySquare(SpellMissile missile)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    return missile.originX + fx * (missile.halfSteps / 2) == previewX
        && missile.originY + fy * (missile.halfSteps / 2) == previewY;
  }

  // 48 x 30. Matches all pixels of the owner's CSBwin recording (2026-12-13,
  // graphic 491); the random start position is assumed to cover the whole strip.
  private const int FireRingPixels = 1440;

  private void PaintOwnSquareFire(Color32[] pixels, int energy, int offset,
      bool poison = false)
  {
    int size = energy >> 5;
    int density = size == 0 ? 0 : size > 3 ? 2 : 1;
    Texture2D tile = poison
        ? LoadSpellArt(ref poisonTileArt[density], PoisonTileArtPaths[density])
        : LoadSpellArt(ref fireballFireTileArt[density], FireballFireTileArtPaths[density]);
    int ring = poison ? PoisonRingPixels : FireRingPixels;
    if (tile == null) return;
    Color32[] source = tile.GetPixels32();
    for (int y = 0; y < 136; y++)
      for (int x = 0; x < 224; x++)
      {
        // Not a rectangular tile: the graphic's first 30 rows are read as one
        // endless strip, one screen line (224) after the other.
        int at = (224 * y + x + offset) % ring;
        Color32 color = source[(tile.height - 1 - at / tile.width) * tile.width + at % tile.width];
        if (color.a != 0)
          pixels[(PreviewHeight - 1 - 33 - y) * PreviewWidth + x] = color;
      }
  }

  // Drawn only when the party looks along the missile's own line.
  private void BlitSpellMissiles(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    if (spellMissiles == null) return;
    foreach (SpellMissile missile in spellMissiles)
    {
      if (missile.level != previewDungeonLevel) continue;
      if (missile.weaken && missile.exploding && IsOnPartySquare(missile))
      {
        PaintWeakenOwnSquare(pixels, missile); // F1: handled apart
        continue;
      }
      if (missile.cloud && missile.exploding)
      {
        if (IsOnPartySquare(missile))
          PaintOwnSquareFire(pixels, missile.range, missile.fireOffset, poison: true);
        else if (CloudSquaresAhead(missile) > 0)
          PaintCloudAhead(pixels, missile, CloudSquaresAhead(missile));
        continue;
      }
      if (missile.exploding && IsOnPartySquare(missile))
      {
        if (missile.poison)
        {
          // Same energy scale as the burst, so level 6 picks tile 496.
          PaintOwnSquareFire(pixels, Mathf.RoundToInt(missile.range * PoisonBurstScale),
              missile.fireOffset, poison: true);
          continue;
        }
        // Owner rule 2026-12-13, differs from CSBwin: a level 1 fireball always
        // shows the thinnest pattern (489), whatever its energy.
        PaintOwnSquareFire(pixels, missile.power == 1 && !missile.lightning ? 0 : missile.range,
            missile.fireOffset);
        continue;
      }
      if (missile.direction != previewFacing) continue;
      DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
      int dx = missile.originX + fx * (missile.halfSteps / 2) - previewX;
      int dy = missile.originY + fy * (missile.halfSteps / 2) - previewY;
      if (dx * fy - dy * fx != 0) continue; // other lane
      int stage = (dx * fx + dy * fy) * 2 + missile.halfSteps % 2;
      // Eight visible steps (through the third square ahead).
      if (stage < 0 || stage > (missile.exploding ? 7 : FireballPathW.Length - 1))
      {
        if (!missile.exploding || MeasuredExplosionSquares(missile) != 4) continue;
      }

      Texture2D art = missile.weaken
          ? missile.exploding
              ? LoadSpellArt(ref weakenBurstArt, WeakenBurstArtPath)
              : LoadSpellArt(ref weakenProjectileArt, WeakenProjectileArtPath)
          : missile.poison
          ? missile.exploding
              ? LoadSpellArt(ref poisonExplosionArt, PoisonExplosionArtPath)
              : LoadSpellArt(ref poisonBoltArt, PoisonBoltArtPath)
          : missile.exploding
              ? LoadSpellArt(ref fireballExplosionArt, FireballExplosionArtPath)
              : missile.lightning
                  ? LoadSpellArt(ref lightningBoltArt, LightningBoltArtPath)
                  : LoadSpellArt(ref fireballArt, FireballArtPath);
      if (art == null) continue;
      float scale = FireballPathW[Mathf.Min(stage, FireballPathW.Length - 1)]
          / (float)FireballPathW[0];
      float centerX = DosAppleVanishingX + (DosAppleStartCenterX - DosAppleVanishingX) * scale;
      float centerY = DosAppleVanishingY + (DosAppleStartCenterY - DosAppleVanishingY) * scale;
      if (!missile.right) centerX = 224f - centerX;

      // Original rule (from memory of ReDMCSB, not verified): the ball's size
      // follows its remaining energy, never below 96/256. Owner 2026-12-12.
      // CSBwin DrawClouds: an explosion's size follows its energy, never below
      // 48/256.
      if (!missile.weaken) // the weaken burst and bolt keep their art size
        scale *= Mathf.Max(missile.exploding ? 48 : 96, missile.range + 1) / 256f;
      int width = Mathf.Max(1, Mathf.RoundToInt(art.width * scale));
      int height = Mathf.Max(1, Mathf.RoundToInt(art.height * scale));
      if (missile.poison && missile.exploding) ShrinkPoisonBurst(ref width, ref height);
      int left = Mathf.RoundToInt(centerX - width * 0.5f);
      int top = Mathf.RoundToInt(centerY - height * 0.5f);
      int measured = missile.exploding ? MeasuredExplosionSquares(missile) : 0;
      if (measured > 0)
      {
        // Level 1 as in DOS: F2 27 x 20, F3 and F4 18 x 13 (energy floor 48,
        // includes the art's thin transparent edge). Stronger: scaled by
        // energy as CSBwin, same centre.
        // Levels 2-6: art * energy / 256 at F2, two thirds of that at F3 and
        // 0.39 at F4 and 0.263 at F5 (level 6 DOS recordings: 137 x 105, 90 x 70,
        // 54 x 41, 36 x 27), never smaller than level 1. Level 1 at F5 is
        // scaled the same way: estimated, no DOS recording.
        if (missile.weaken)
        {
          // DOS level 6 clips (opaque size of the 112 x 97 art): F3 62 x 54 = 0.56,
          // F4 41 x 36 = 0.37, F5 20 x 17 = 0.185. F2 (0.84) is estimated from the ratios.
          float factor = measured == 1 ? 0.84f : measured == 2 ? 0.56f : measured == 3 ? 0.37f : 0.185f;
          width = Mathf.Max(1, Mathf.RoundToInt(art.width * factor));
          height = Mathf.Max(1, Mathf.RoundToInt(art.height * factor));
        }
        else if (missile.power == 1 && !missile.lightning && measured < 4)
        {
          width = measured == 1 ? 27 : 18;
          height = measured == 1 ? 20 : 13;
        }
        else
        {
          float size = Mathf.Max(48, missile.range + 1) / 256f
              * (measured == 1 ? 1f : measured == 2 ? 2f / 3f : measured == 3 ? 0.39f : 0.263f);
          int floorWidth = measured == 1 ? 27 : measured < 4 ? 18 : 0;
          int floorHeight = measured == 1 ? 20 : measured < 4 ? 13 : 0;
          width = Mathf.Max(floorWidth, Mathf.RoundToInt(art.width * size));
          height = Mathf.Max(floorHeight, Mathf.RoundToInt(art.height * size));
        }
        if (missile.poison) ShrinkPoisonBurst(ref width, ref height);
        float centerRight = measured == 1 ? 141f : measured == 2 ? 132.5f
            : measured == 4 ? (missile.weaken ? 124.5f : 122f) // DOS F5 clip centre 99.5 from the left
            : missile.weaken ? 130f // DOS F4 clip centre 94 from the left
            : missile.power == 1 ? 129.5f : 127.5f;
        left = Mathf.FloorToInt(centerRight - width * 0.5f);
        if (!missile.right) left = 224 - left - width;
        float centerY2 = measured == 1 ? 90.5f : measured == 2 ? 81f
            : measured == 3 ? 83f : 79.5f;
        top = Mathf.FloorToInt(centerY2 - height * 0.5f);
      }
      // DOS: a wall beside the party hides that edge of an explosion ahead.
      int clipLeft = 0, clipRight = 224;
      if (measured > 0 && previewMiniMap != null)
      {
        DungeonMap.GetRightOffset(previewFacing, out int rx, out int ry);
        if (!previewMiniMap.CanEnter(previewX - rx, previewY - ry)) clipLeft = 33;
        if (!previewMiniMap.CanEnter(previewX + rx, previewY + ry)) clipRight = 191;
        // From F3 on the wall one square ahead (60 wide) hides more of it.
        if (measured >= 2)
        {
          DungeonMap.GetForwardOffset(previewFacing, out int ax, out int ay);
          if (!previewMiniMap.CanEnter(previewX + ax - rx, previewY + ay - ry)) clipLeft = 60;
          if (!previewMiniMap.CanEnter(previewX + ax + rx, previewY + ay + ry)) clipRight = 164;
          // At F4 the wall two squares ahead (78 wide) hides still more.
          if (measured >= 3)
          {
            if (!previewMiniMap.CanEnter(previewX + 2 * ax - rx, previewY + 2 * ay - ry)) clipLeft = 78;
            if (!previewMiniMap.CanEnter(previewX + 2 * ax + rx, previewY + 2 * ay + ry)) clipRight = 146;
          }
          // At F5 the wall three squares ahead (90 wide).
          if (measured == 4)
          {
            if (!previewMiniMap.CanEnter(previewX + 3 * ax - rx, previewY + 3 * ay - ry)) clipLeft = 90;
            if (!previewMiniMap.CanEnter(previewX + 3 * ax + rx, previewY + 3 * ay + ry)) clipRight = 134;
          }
        }
      }
      Color32[] source = art.GetPixels32();
      // Darker with distance (DOS object palettes): half tiles 2-3 medium,
      // 4 and farther dark. The explosion keeps its colours.
      // Poison and lightning keep their bright colours at every distance (DOS clips).
      int[] depthMap = missile.poison || missile.lightning || missile.exploding || stage < 2 ? null
          : GetFloorDepthPalette(stage >= 4, allowCustom: false);
      if (depthMap != null)
        for (int i = 0; i < source.Length; i++)
          source[i] = MapSpellColor(source[i], depthMap);
      for (int y = 0; y < height; y++)
      {
        int screenY = top + height - 1 - y;
        if (screenY < 33 || screenY >= 169) continue; // dungeon view only
        for (int x = 0; x < width; x++)
        {
          int screenX = left + x;
          if (screenX < clipLeft || screenX >= clipRight) continue;
          // CSBwin: the bolt is mirrored for a caster on the left.
          int flightX = missile.lightning && !missile.exploding && !missile.right
              ? width - 1 - x : x;
          Color32 color = source[y * art.height / height * art.width + flightX * art.width / width];
          if (measured > 0)
          {
            // Sampling fitted to the DOS frames; source rows run bottom-up.
            int column = missile.flipX ? width - 1 - x : x;
            int row = height - 1 - y; // screen row from the top
            int sourceX = (column * 20 + (measured == 1 ? 9 : 10)) * art.width
                / (width * 20);
            int sourceRow = (row * 2 + 1) * art.height / (height * 2);
            if (!missile.flipY) sourceRow = art.height - 1 - sourceRow;
            color = source[sourceRow * art.width + sourceX];
          }
          if (color.a != 0)
            pixels[(PreviewHeight - 1 - screenY) * PreviewWidth + screenX] = color;
        }
      }
    }
  }

  // F1: the burst is on the party's own square. Like the fireball it is one of three
  // 48 x 30 tiles (492 thin, 493 medium, 494 dense by energy >> 5, as the fire tiles)
  // read as an endless strip, 224 pixels per screen line. The owner's DOS clip
  // (level 6) matches tile 494 exactly with a strip length of 1408 pixels, not 1440.
  // Only the level 6 tile is measured; the lower tiles are assumed like the fireball's.
  private const int WeakenRingPixels = 1408;
  private static readonly string[] WeakenTileArtPaths =
  {
    "Assets/Art/Spells/Multicolor_effect_tile_492_48x31.png",
    "Assets/Art/Spells/Multicolor_effect_tile_493_48x30.png",
    "Assets/Art/Spells/Multicolor_effect_tile_494_48x31.png",
  };
  private readonly Texture2D[] weakenTileArt = new Texture2D[3];

  private void PaintWeakenOwnSquare(Color32[] pixels, SpellMissile missile)
  {
    // Owner 2026-12-14: the tile follows the spell level, not the caster's energy, so
    // level 6 always looks like the DOS clip (494). Levels 1-2 thin, 3-4 medium, 5-6
    // dense is an assumption; only level 6 is measured.
    int density = missile.power <= 2 ? 0 : missile.power <= 4 ? 1 : 2;
    Texture2D tile = LoadSpellArt(ref weakenTileArt[density], WeakenTileArtPaths[density]);
    if (tile == null) return;
    int ring = Mathf.Min(WeakenRingPixels, tile.width * tile.height);
    int offset = missile.fireOffset % ring;
    Color32[] source = tile.GetPixels32();
    for (int y = 0; y < 136; y++)
      for (int x = 0; x < 224; x++)
      {
        int at = (224 * y + x + offset) % ring;
        Color32 color = source[(tile.height - 1 - at / tile.width) * tile.width + at % tile.width];
        if (color.a != 0)
          pixels[(PreviewHeight - 1 - 33 - y) * PreviewWidth + x] = color;
      }
  }

  // Squares straight ahead of the party, 1 (F2) to 4 (F5), else 0.
  private int CloudSquaresAhead(SpellMissile missile)
  {
    DungeonMap.GetForwardOffset(missile.direction, out int fx, out int fy);
    DungeonMap.GetForwardOffset(previewFacing, out int ax, out int ay);
    int dx = missile.originX + fx * (missile.halfSteps / 2) - previewX;
    int dy = missile.originY + fy * (missile.halfSteps / 2) - previewY;
    for (int squares = 1; squares <= 4; squares++)
      if (dx == ax * squares && dy == ay * squares) return squares;
    return 0;
  }

  // Poison cloud at F2 (owner DOS clip 2026-12-14, level 6): width, height, left
  // and top (screen) for size 6, 8, ... 28 thirty-seconds of the 147 x 91 art.
  private static readonly int[,] PoisonCloudAheadRects =
  {
    { 27, 17, 98, 81 }, { 36, 22, 94, 79 }, { 46, 28, 89, 76 }, { 55, 34, 84, 73 },
    { 64, 40, 80, 70 }, { 73, 45, 75, 67 }, { 83, 51, 71, 64 }, { 92, 57, 66, 61 },
    { 101, 63, 61, 59 }, { 111, 68, 57, 56 }, { 119, 75, 52, 53 }, { 130, 81, 47, 49 },
  };

  private void PaintCloudAhead(Color32[] pixels, SpellMissile missile, int squares)
  {
    Texture2D art = LoadSpellArt(ref poisonExplosionArt, PoisonExplosionArtPath);
    if (art == null) return;
    int size = Mathf.Clamp((missile.range + 1) / 16 * 2, 6, 32);
    int width, height, left, top;
    if (size <= 28)
    {
      int row = (size - 6) / 2;
      width = PoisonCloudAheadRects[row, 0];
      height = PoisonCloudAheadRects[row, 1];
      left = PoisonCloudAheadRects[row, 2];
      top = PoisonCloudAheadRects[row, 3];
    }
    else
    {
      // Sizes 30 and 32 are not in the DOS clip: art * size / 32, same centre.
      width = art.width * size / 32;
      height = art.height * size / 32;
      left = 112 - width / 2;
      top = 90 - height / 2;
    }
    // Owner 2026-12-14: F3 to F5 use the Poison Bolt's distance factors and
    // heights (the fireball explosion's). Not compared with DOS.
    if (squares > 1)
    {
      float factor = squares == 2 ? 2f / 3f : squares == 3 ? 0.39f : 0.263f;
      width = Mathf.Max(1, Mathf.RoundToInt(width * factor));
      height = Mathf.Max(1, Mathf.RoundToInt(height * factor));
      float centerY = squares == 2 ? 81f : squares == 3 ? 83f : 79.5f;
      left = 112 - width / 2;
      top = Mathf.FloorToInt(centerY - height * 0.5f);
    }
    Color32[] source = art.GetPixels32();
    for (int y = 0; y < height; y++) // y counts from the top, source rows from the bottom
    {
      int sourceY = (y * 2 + 1) * art.height / (height * 2);
      if (!missile.flipY) sourceY = art.height - 1 - sourceY;
      for (int x = 0; x < width; x++)
      {
        int sourceX = (x * 2 + 1) * art.width / (width * 2);
        if (missile.flipX) sourceX = art.width - 1 - sourceX;
        Color32 color = source[sourceY * art.width + sourceX];
        if (color.a != 0)
          pixels[(PreviewHeight - 1 - top - y) * PreviewWidth + left + x] = color;
      }
    }
  }

  private static void ShrinkPoisonBurst(ref int width, ref int height)
  {
    width = Mathf.Max(1, Mathf.RoundToInt(width * PoisonBurstScale));
    height = Mathf.Max(1, Mathf.RoundToInt(height * PoisonBurstScale));
  }

  private static Color32 MapSpellColor(Color32 color, int[] depthMap)
  {
    if (color.a == 0) return color;
    Color32[] palette = DungeonViewportLightPalettes[0];
    for (int i = 0; i < depthMap.Length; i++)
      if (palette[i].r == color.r && palette[i].g == color.g && palette[i].b == color.b)
        return palette[depthMap[i]];
    return color;
  }

  private static Texture2D LoadSpellArt(ref Texture2D art, string path)
  {
    if (art != null) return art;
    if (!File.Exists(path))
    {
      Debug.LogError("Spell art missing: " + path);
      return null;
    }
    art = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    art.LoadImage(File.ReadAllBytes(path));
    return art;
  }

  private bool HasEmptyFlaskInHand(HeroDefinition hero)
  {
    foreach (Vector2Int hand in new[] {
        new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY),
        new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY) })
    {
      string key = NormalizeChampionAssetKey(GetActionHandItemName(hero, hand.x, hand.y));
      if (key == "EMPTYFLASK" || key == "POTIONEMPTY" || key == "EMPTYPOTION" || key == "EMPTYPOTIONFLASK")
        return true;
    }
    return false;
  }

  // Potion item names; their inventory art is Assets/Art/Potions/<Name>_16x16.png.
  private static readonly Dictionary<SpellEffect, string> DosPotionItemNames =
      new Dictionary<SpellEffect, string>
  {
    { SpellEffect.HealthPotion, "Vi Potion" },
    { SpellEffect.StaminaPotion, "Ma Potion" }, // DOS Mon Potion (type 11); art file Ma_Potion
    { SpellEffect.ManaPotion, "Ee Potion" },
    { SpellEffect.StrengthPotion, "Ku Potion" },
    { SpellEffect.DexterityPotion, "Ros Potion" },
    { SpellEffect.WisdomPotion, "Dane Potion" },
    { SpellEffect.VitalityPotion, "Neta Potion" },
    { SpellEffect.CurePoisonPotion, "Bro Potion" },
    { SpellEffect.ShieldPotion, "Ya Potion" }, // DOS type 12
    { SpellEffect.PoisonPotion, "Ven Potion" },
  };

  // Owner 2026-12-22: "Mon Potion" drinks as the stamina potion, like "Ma Potion"
  // (DOS Mon Potion).
  private static bool IsStaminaPotionName(string itemName)
  {
    return string.Equals(itemName, "Ma Potion", System.StringComparison.OrdinalIgnoreCase)
        || string.Equals(itemName, "Mon Potion", System.StringComparison.OrdinalIgnoreCase);
  }

  private static bool IsDosSpellPotionName(string itemName)
  {
    if (string.IsNullOrEmpty(itemName)) return false;
    foreach (string potion in DosPotionItemNames.Values)
      if (string.Equals(potion, itemName.Trim(), System.StringComparison.OrdinalIgnoreCase))
        return true;
    return false;
  }

  // DOS potion names (CSBwin Objects.h POTIONTYPE; spell subtype = potion type).
  private static readonly Dictionary<SpellEffect, string> DosPotionDisplayNames =
      new Dictionary<SpellEffect, string>
  {
    { SpellEffect.HealthPotion, "VI POTION" },          // 14
    { SpellEffect.StaminaPotion, "MA POTION" },         // 11, DOS name (owner 2026-12-12)
    { SpellEffect.ManaPotion, "EE POTION" },            // 13
    { SpellEffect.StrengthPotion, "KU POTION" },        // 7
    { SpellEffect.DexterityPotion, "ROS POTION" },      // 6
    { SpellEffect.WisdomPotion, "DANE POTION" },        // 8
    { SpellEffect.VitalityPotion, "NETA POTION" },      // 9
    { SpellEffect.CurePoisonPotion, "ANTI-VENIN" },     // 10
    { SpellEffect.ShieldPotion, "YA POTION" },          // 12
    { SpellEffect.PoisonPotion, "VEN POTION" },         // 3
  };

  // Poison bomb (owner rule 2026-12-12): a Ven Potion appears in the caster's
  // first free all-purpose slot. It can only be thrown and is gone on impact.
  private bool TryCreatePoisonBomb(HeroDefinition hero, int power)
  {
    // Owner rule 2026-12-15: no empty flask needed. The Ven Potion goes into a
    // free hand of the caster (action hand first, then ready hand), else a free
    // all-purpose (backpack) slot (owner 2026-12-15).
    Vector2Int slot;
    if (IsChampionHandEmpty(hero.Name, ChampionSheetRightHandX, ChampionSheetRightHandY))
      slot = new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
    else if (IsChampionHandEmpty(hero.Name, ChampionSheetLeftHandX, ChampionSheetLeftHandY))
      slot = new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY);
    else if (!TryFindFreeChampionBackpackSlot(hero, out slot))
      return false; // both hands and all backpack slots are full
    string id = "poison-bomb:" + (++previewItemInstanceSerial);
    ItemInstance bomb = EnsureWorldItemInstance(id, "Ven Potion", "Floor",
        previewDungeonLevel, previewX, previewY, "N");
    if (bomb == null) return false;
    itemState.PlaceWorldItem(id, hero.Name, slot, new FloorItemPlacement {
      level = previewDungeonLevel, type = "Ven Potion", x = previewX,
      y = previewY, cell = "N", instanceId = id
    });
    MoveItemInstance(bomb, "ChampionSlot", hero.Name, slot.x, slot.y);
    previewPotionPower ??= new Dictionary<string, int>();
    previewPotionPower[id] = power;
    ShowInfo("VEN POTION = POISON BOMB, POWER " + power);
    PresentEditModePreviewToGameView();
    return true;
  }

  // ZO KATH RA (owner 2026-12-14, differs from DOS): every power level puts the
  // same ZOKATHRA spell on a front corner of the party square (the lower left or
  // right floor spot of the view), on the caster's side of the formation.
  private void CreateZokathraSpellOnFloor(int partySlot)
  {
    EnsurePreviewMiniMapLoaded();
    int position = partyFormationPositions[partySlot];
    string corner = FloorCornerForFacing(previewFacing, position == 1 || position == 2);
    int x = previewX;
    int y = previewY;
    string id = "zokathra:" + (++previewItemInstanceSerial);
    var placement = new FloorItemPlacement {
      level = previewDungeonLevel, type = ItemSlotRules.ZokathraSpellType,
      x = x, y = y, cell = corner, instanceId = id
    };
    if (GetFloorItemTexture(placement) == null)
    {
      LogMissingArtworkCyan("ZO KATH RA: missing floor artwork; no spell created.");
      return;
    }
    if (EnsureWorldItemInstance(id, placement.type, "Floor",
            previewDungeonLevel, x, y, corner) == null) return;
    previewMovedFloorItems.Add(id, placement);
    previewMovedFloorItemOrder.Add(id);
    RefreshEditModePreview();
  }

  // DOS GetFlaskInHand: action hand first, then ready hand. The flask item in
  // that hand becomes the potion (same item, same slot). Not saved: a script
  // reload turns it back into an empty flask.
  // Potion power per item instance (DOS DB8 strength). Not saved.
  [System.NonSerialized] private Dictionary<string, int> previewPotionPower;

  // A potion made or picked in play has its power stored; a dungeon potion has
  // the power of its original DOS record.
  private bool TryGetPotionPower(string id, out int power)
  {
    power = 0;
    if (id == null) return false;
    if (previewPotionPower != null && previewPotionPower.TryGetValue(id, out power)) return true;
    var record = System.Array.Find(DungeonOriginalItemLoader.Load(),
        item => item.id == id && item.recordType == "Potion"
            && item.thing.Type != 20); // a dungeon Empty Flask has no power
    if (record == null) return false;
    power = record.thing.Power;
    return true;
  }

  private bool TryTurnFlaskIntoPotion(HeroDefinition hero, string potionName, int power = -1)
  {
    foreach (Vector2Int hand in new[] {
        new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY),
        new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY) })
    {
      string key = NormalizeChampionAssetKey(GetActionHandItemName(hero, hand.x, hand.y));
      if (key != "EMPTYFLASK" && key != "POTIONEMPTY" && key != "EMPTYPOTION" && key != "EMPTYPOTIONFLASK")
        continue;
      string id = GetHandItemInstanceId(hero, hand.x, hand.y);
      if (string.IsNullOrEmpty(id) || !previewItemInstances.TryGetValue(id, out ItemInstance flask))
      {
        Debug.LogError("Potion spell: no item instance for the flask in " + hero.Name + "'s hand.");
        return false;
      }
      HeroDefinition source = HeroDatabase.GetByName(flask.SourceChampion);
      if (source?.StartingItems == null || flask.SourceIndex < 0
          || flask.SourceIndex >= source.StartingItems.Count)
      {
        Debug.LogError("Potion spell: flask " + id + " is not a champion item (floor flasks are not supported yet).");
        return false;
      }
      // Keep the item where it is: its starting slot is derived from its name.
      if (string.Equals(source.Name, hero.Name, System.StringComparison.OrdinalIgnoreCase))
      {
        if (!previewChampionItemSlots.TryGetValue(source.Name, out var slots))
        {
          slots = new Dictionary<int, Vector2Int>();
          previewChampionItemSlots[source.Name] = slots;
        }
        if (!slots.ContainsKey(flask.SourceIndex)) slots[flask.SourceIndex] = hand;
      }
      source.StartingItems[flask.SourceIndex].ObjectType = potionName;
      flask.ItemType = potionName;
      if (power >= 0)
      {
        previewPotionPower ??= new Dictionary<string, int>();
        previewPotionPower[flask.InstanceId] = power;
      }
      return true;
    }
    return false;
  }

  // Drinking a held potion at the champion sheet mouth (CSBwin Character.cpp
  // potion branch). Vi Potion: HP += MaxHP / w, w = ((511 - power) / (32 +
  // (power + 1) / 8)) / 2, capped at MaxHP. The potion becomes an Empty Flask
  // and stays on the cursor. Mana (Ee) Potion: mana + 2 * (power / 25 + 8) - 8,
  // half of the excess over maximum is lost, cap 900. Stamina (Ma) Potion: stamina += min(missing,
  // maximum / w), same w. Cure Poison (Bro): removes 40 poison per power level.
  // Other potions are not built yet.
  private bool TryDrinkHeldPotionAtMouth(float x, float y)
  {
    if (!championSheetVisible || reincarnationNaming
        || x < ChampionMouthX || x >= ChampionMouthX + ChampionMouthSize
        || y < ChampionMouthY || y >= ChampionMouthY + ChampionMouthSize)
      return false;
    if (string.IsNullOrEmpty(championSheetName)) return false;
    // A potion picked up from the dungeon is held as a floor item and has no
    // champion starting-item entry.
    bool fromFloor = previewHeldChampionCursor == null && previewFloorPickupCompleted
        && previewHeldFloorItem != null && !string.IsNullOrEmpty(previewHeldFloorItemId);
    HeroStartingItem item = null;
    string name;
    if (fromFloor)
    {
      name = previewHeldFloorItem.type;
    }
    else
    {
      if (previewHeldChampionCursor == null || previewHeldChampionItemIndex < 0
          || string.IsNullOrEmpty(previewHeldChampionName))
        return false;
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source?.StartingItems == null || previewHeldChampionItemIndex >= source.StartingItems.Count)
        return false;
      item = source.StartingItems[previewHeldChampionItemIndex];
      name = GetChampionStartingItemName(item);
    }
    bool isStamina = IsStaminaPotionName(name);
    if (!isStamina && !IsDosSpellPotionName(name)) return false;
    bool isCurePoison = string.Equals(name, "Bro Potion", System.StringComparison.OrdinalIgnoreCase);
    bool isMana = string.Equals(name, "Ee Potion", System.StringComparison.OrdinalIgnoreCase);
    bool isShield = string.Equals(name, "Ya Potion", System.StringComparison.OrdinalIgnoreCase);
    PreviewAttribute? boost = null;
    switch (name.ToUpperInvariant())
    {
      case "KU POTION": boost = PreviewAttribute.Strength; break;
      case "ROS POTION": boost = PreviewAttribute.Dexterity; break;
      case "DANE POTION": boost = PreviewAttribute.Wisdom; break;
      case "NETA POTION": boost = PreviewAttribute.Vitality; break;
    }
    if (!isStamina && !isCurePoison && !isMana && !isShield && boost == null
        && !string.Equals(name, "Vi Potion", System.StringComparison.OrdinalIgnoreCase))
    {
      ShowInfo(name.ToUpperInvariant() + ": drinking this potion is not built yet");
      return true;
    }
    ItemInstance physical = null;
    if (fromFloor) previewItemInstances.TryGetValue(previewHeldFloorItemId, out physical);
    else physical = EnsureChampionItemInstance(previewHeldChampionName,
        previewHeldChampionItemIndex, name, previewHeldChampionSourceSlot);
    if (physical == null || !TryGetPotionPower(physical.InstanceId, out int power))
    {
      Debug.LogError("Potion: no power stored for the held " + name + "; not drunk.");
      return true;
    }
    HeroDefinition drinker = GetPreviewChampionDefinition(championSheetName);
    if (drinker?.Resources == null) return true;
    Texture2D emptyFlaskCursor = GetChampionInventoryItemTexture("Empty Flask");
    if (emptyFlaskCursor == null) return true;

    if (isCurePoison)
    {
      int before = GetPreviewPoisonStrength(drinker.Name);
      int left = ReducePreviewPoison(drinker.Name, PotionRules.PoisonCured(power));
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) poison {before} -> {left}");
    }
    else if (boost != null)
    {
      // CSBwin: Ku adds power / 35 + 5; Ros, Dane, Neta add power / 25 + 8.
      PreviewAttribute attribute = boost.Value;
      int gain = attribute == PreviewAttribute.Strength
          ? PotionRules.StrengthGain(power) : PotionRules.AttributeGain(power);
      int before = GetPreviewChampionAttribute(drinker, attribute);
      int after = BoostPreviewChampionAttribute(drinker, attribute, gain);
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) {attribute} +{after - before}, "
          + $"{before} -> {after} of {GetChampionBaseAttribute(drinker, attribute)}");
    }
    else if (isShield)
    {
      // CSBwin potion_YaPotion: w = power / 25 + 8, w += w / 2, quartered when
      // the shield is above 50; lasts w * w ticks.
      previewChampionShield.TryGetValue(drinker.Name, out int shield);
      int gain = championState.DrinkShield(drinker.Name, power, previewGameTick);
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) shield +{gain}, "
          + $"{shield} -> {shield + gain} for {gain * gain} ticks");
    }
    else if (isMana)
    {
      // CSBwin Character.cpp potion_EEPotion.
      int maximumMana = GetPreviewChampionMaximumMana(drinker);
      int mana = GetPreviewChampionMana(drinker);
      int newMana = PotionRules.ManaAfterPotion(mana, maximumMana, power);
      previewChampionMana[drinker.Name] = newMana;
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) mana +{newMana - mana}, "
          + $"{mana} -> {newMana} of {maximumMana}");
    }
    else if (isStamina)
    {
      // Stamina is stored in tenths, as in DOS.
      int maximumStamina = GetPreviewChampionMaximumStamina(drinker);
      int stamina = GetChampionStaminaTenths(drinker);
      int restored = PotionRules.StaminaRestored(stamina, maximumStamina, power);
      previewChampionStamina[drinker.Name] = stamina + restored;
      // Owner 2026-12-12: report what a potion gives. Shown values are tenths / 10.
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) stamina +{restored / 10}, "
          + $"{stamina / 10} -> {(stamina + restored) / 10} of {maximumStamina / 10}");
    }
    else
    {
      int maximum = GetPreviewChampionMaximumHealth(drinker);
      int health = GetPreviewChampionHealth(drinker);
      int healed = PotionRules.HealthAfterPotion(health, maximum, power);
      previewChampionHealth[drinker.Name] = healed;
      Debug.Log($"POTION {drinker.Name}: {name} (power {power}) health +{healed - health}, "
          + $"{health} -> {healed} of {maximum}");
    }
    previewPotionPower?.Remove(physical.InstanceId);
    physical.ItemType = "Empty Flask";
    if (fromFloor)
    {
      // A new record: the source placement must not change.
      previewHeldFloorItem = new FloorItemPlacement {
        level = previewHeldFloorItem.level, type = "Empty Flask",
        x = previewHeldFloorItem.x, y = previewHeldFloorItem.y,
        cell = previewHeldFloorItem.cell, instanceId = previewHeldFloorItemId,
        inWallRecess = previewHeldFloorItem.inWallRecess
      };
      previewHeldFloorItemCursor = emptyFlaskCursor;
    }
    else
    {
      item.ObjectType = "Empty Flask";
      previewHeldChampionCursor = emptyFlaskCursor;
    }
    DungeonAudioSettings audio = GetDungeonAudioSettings();
    if (audio != null && audio.swallowEatingSound != null)
      PlayEditorPreviewClip(audio.swallowEatingSound, audio.swallowEatingVolume);
    championMouthPressed = true;
    championEatAnimationDurationSeconds = System.Math.Max(ChampionMinimumChewSeconds,
        audio != null && audio.swallowEatingSound != null ? audio.swallowEatingSound.length : 0f);
    championEatAnimationStarted = GameTime;
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  // CSBwin CastSpell for all 25 spells: success check, effect, experience,
  // recovery. Effects that need systems the preview does not have yet
  // (missile flight, potion items, see-through/invisible/footprint rendering,
  // Zokathra item) keep their DOS state where possible and report in the
  // info panel what is missing.
  // Set when a cast must leave its runes in place (no empty flask in hand).
  [System.NonSerialized] private bool keepSpellDraftAfterCast;

  // Owner rule 2026-12-13: every successful cast sounds like a rocket start,
  // full volume at power level 6, each lower level (down to 1)
  // is 20% quieter than the one above.
  private static readonly float[] SpellCastVolumeByPower = { 0.33f, 0.41f, 0.51f, 0.64f, 0.8f, 1f };

  private void PlaySpellCastSound(int power)
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings == null || settings.spellCastSound == null)
    {
      Debug.LogError("SPELL CAST SOUND: assign Fireball_Snd.wav to AudioSettings > Spell Cast.");
      return;
    }
    PlayEditorPreviewClip(settings.spellCastSound, settings.spellCastVolume
        * SpellCastVolumeByPower[Mathf.Clamp(power, 1, 6) - 1]);
  }

  private bool CastDosSpell(HeroDefinition caster, SpellRecipe recipe, int power)
  {
    if (!DosSpellTable.TryGetValue(recipe.EffectId, out var spell))
    {
      Debug.LogError("DOS spell table: no entry for " + recipe.EffectId);
      return false;
    }
    int slot = recruitedChampionNames?.IndexOf(caster.Name) ?? -1;
    string casterName = GetPreviewChampionDisplayName(caster.Name).ToUpperInvariant();
    Color32 spellInk = DungeonViewportLightPalettes[0][4];
    int required = spell.difficulty + power;
    int experience = Random.Range(0, 8) + 16 * required
        + 8 * (power - 1) * spell.difficulty + required * required;
    int mastery = GetDosSkillMastery(caster, spell.skill);
    // "Test Spell" mode: no success check, the spell always works.
    if (mastery < required && !EditorPrefs.GetBool(PrefsTestSpellModeKey, false))
    {
      int wisdomLimit = Mathf.Min(GetPreviewChampionAttribute(caster, PreviewAttribute.Wisdom) + 15, 115);
      for (int missing = required - mastery; missing-- > 0;)
      {
        if (Random.Range(0, 128) > wisdomLimit)
        {
          AwardChampionSkillExperience(slot, spell.skill, experience >> (required - mastery));
          ShowDosMessageAreaLine(casterName + " NEEDS MORE PRACTICE WITH THIS "
              + SkillClassNames[GetSkillClassIndex(spell.skill)] + " SPELL.", spellInk);
          return true;
        }
      }
    }

    int strength = 4 * (power + 1);
    switch (spell.type)
    {
      case 1: // potion: needs an empty flask in a hand
      {
        // Owner rules 2026-12-12 and 2026-12-15: the poison bomb needs no flask, only a free hand.
        if (recipe.EffectId == SpellEffect.PoisonPotion)
        {
          if (!TryCreatePoisonBomb(caster, PotionRules.NewPotionPower(power, Random.Range(0, 16))))
          {
            ShowDosMessageAreaLine(casterName + " NEEDS A FREE HAND OR SLOT FOR POISON BOMB.", spellInk);
            keepSpellDraftAfterCast = true;
            return true;
          }
          break;
        }
        if (!HasEmptyFlaskInHand(caster))
        {
          ShowDosMessageAreaLine(casterName + " NEEDS AN EMPTY FLASK IN HAND FOR POTION.", spellInk);
          keepSpellDraftAfterCast = true; // owner 2026-12-12: runes remain
          return true; // DOS: no experience, no recovery
        }
        int potionStrength = PotionRules.NewPotionPower(power, Random.Range(0, 16));
        if (DosPotionItemNames.TryGetValue(recipe.EffectId, out string potionName)
            && TryTurnFlaskIntoPotion(caster, potionName, potionStrength))
          // Owner 2026-12-11: name the potion's kind, not "strength" (DOS potion power).
          ShowInfo(DosPotionDisplayNames[recipe.EffectId] + " = " + recipe.Name.ToUpperInvariant()
              + ", POWER " + potionStrength
              + (recipe.EffectId == SpellEffect.HealthPotion || recipe.EffectId == SpellEffect.StaminaPotion
                  || recipe.EffectId == SpellEffect.CurePoisonPotion
                  || recipe.EffectId == SpellEffect.ManaPotion
                  || recipe.EffectId == SpellEffect.StrengthPotion
                  || recipe.EffectId == SpellEffect.DexterityPotion
                  || recipe.EffectId == SpellEffect.WisdomPotion
                  || recipe.EffectId == SpellEffect.VitalityPotion
                  || recipe.EffectId == SpellEffect.ShieldPotion
                  ? string.Empty : " (drinking not built yet)"));
        break;
      }
      case 2: // missile
      {
        int missileMastery = recipe.EffectId == SpellEffect.OpenDoor ? mastery * 2 : mastery;
        int range = Mathf.Clamp((2 * missileMastery + 4) * (power + 2), 21, 255);
        ShowInfo(recipe.Name.ToUpperInvariant() + " missile, range " + range
            + (recipe.EffectId == SpellEffect.Fireball || recipe.EffectId == SpellEffect.PoisonMissile
                || recipe.EffectId == SpellEffect.PoisonCloud
                || recipe.EffectId == SpellEffect.LightningBolt
                || recipe.EffectId == SpellEffect.WeakenNonmaterial
                || recipe.EffectId == SpellEffect.OpenDoor
                ? "" : ": spell missile flight not built yet"));
        if (recipe.EffectId == SpellEffect.Fireball || recipe.EffectId == SpellEffect.PoisonMissile
            || recipe.EffectId == SpellEffect.PoisonCloud
            || recipe.EffectId == SpellEffect.LightningBolt
            || recipe.EffectId == SpellEffect.WeakenNonmaterial
            || recipe.EffectId == SpellEffect.OpenDoor)
          LaunchFireball(slot, range, GetPreviewChampionMaximumMana(caster), power,
              recipe.EffectId == SpellEffect.PoisonMissile
                  || recipe.EffectId == SpellEffect.PoisonCloud,
              recipe.EffectId == SpellEffect.PoisonCloud,
              recipe.EffectId == SpellEffect.LightningBolt,
              recipe.EffectId == SpellEffect.WeakenNonmaterial
                  || recipe.EffectId == SpellEffect.OpenDoor,
              recipe.EffectId == SpellEffect.OpenDoor);
        break;
      }
      default:
        switch (recipe.EffectId)
        {
          case SpellEffect.Light:
          {
            int delay = 10000 + (strength - 8) * 512;
            int steps = strength / 2 - 1;
            previewMagicBrightness += DosLightPowerToLightAmount[steps];
            AddPreviewSpellTimer(PreviewSpellTimerKind.Light, -steps, delay);
            break;
          }
          case SpellEffect.MagicTorch:
          {
            int delay = 4000 + 128 * (strength - 3);
            int steps = strength / 4 + 1;
            previewMagicBrightness += DosLightPowerToLightAmount[steps];
            AddPreviewSpellTimer(PreviewSpellTimerKind.Light, -steps, delay);
            break;
          }
          case SpellEffect.Darkness:
          {
            int steps = strength / 4;
            previewMagicBrightness -= DosLightPowerToLightAmount[steps];
            AddPreviewSpellTimer(PreviewSpellTimerKind.Light, steps, 98);
            break;
          }
          case SpellEffect.MagicVision:
          {
            // Owner rule, differs from DOS (2026-12-12): 60 s at power 6 (360 ticks),
            // lower powers in the DOS proportion (DOS: 196 ticks at power 6).
            int duration = (strength / 2) * (strength / 2) * 360 / 196;
            previewSeeThruWalls++;
            AddPreviewSpellTimer(PreviewSpellTimerKind.SeeThruWalls, 1, duration);
            ShowInfo("SEE THROUGH WALLS for " + duration + " ticks");
            PresentEditModePreviewToGameView();
            break;
          }
          case SpellEffect.Invisibility:
          {
            previewInvisible++;
            AddPreviewSpellTimer(PreviewSpellTimerKind.Invisibility, 1, strength);
            ShowInfo("INVISIBILITY for " + strength + " ticks (monsters ignore it yet)");
            break;
          }
          case SpellEffect.MagicFootprints:
          {
            previewMagicFootprints++;
            AddPreviewSpellTimer(PreviewSpellTimerKind.MagicFootprints, 1, strength * strength);
            ShowInfo("MAGIC FOOTPRINTS for " + strength * strength + " ticks");
            break;
          }
          case SpellEffect.ShieldParty:
          {
            int value = previewPartyShield > 50 ? strength >> 2 : strength;
            previewPartyShield += value;
            AddPreviewSpellTimer(PreviewSpellTimerKind.PartyShield, value, strength * strength);
            ShowInfo("PARTY SHIELD +" + value + " = " + previewPartyShield
                + " for " + strength * strength + " ticks");
            break;
          }
          case SpellEffect.FireShield:
          {
            int shieldStrength = strength * strength + 100;
            int value = shieldStrength / 32;
            if (previewFireShield > 50) value /= 4;
            previewFireShield += value;
            AddPreviewSpellTimer(PreviewSpellTimerKind.FireShield, value, shieldStrength);
            ShowInfo("FIRE SHIELD +" + value + " = " + previewFireShield
                + " for " + shieldStrength + " ticks");
            break;
          }
          case SpellEffect.Zokathra:
            CreateZokathraSpellOnFloor(slot);
            break;
        }
        break;
    }
    PlaySpellCastSound(power);
    UpdateAutomaticLightStage();
    AwardChampionSkillExperience(slot, spell.skill, experience);
    StartPreviewActionCooldown(caster.Name, spell.recovery);
    return true;
  }
}
