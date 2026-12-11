using System.Collections.Generic;
using System.IO;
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

  private enum PreviewSpellTimerKind { Light, PartyShield, FireShield }

  private sealed class PreviewSpellTimer
  {
    internal long dueTick;
    internal PreviewSpellTimerKind kind;
    internal int value;
  }

  // Not serialized: a script reload clears running spell effects.
  [System.NonSerialized] private long previewGameTick;
  [System.NonSerialized] private double previewGameClockLastTime = -1;
  [System.NonSerialized] private int previewMagicBrightness;
  [System.NonSerialized] private int previewPartyShield;
  [System.NonSerialized] private int previewFireShield;
  [System.NonSerialized] private List<PreviewSpellTimer> previewSpellTimers;
  [System.NonSerialized] private int[] dosLevelExperienceMultipliers;
  [System.NonSerialized] private HashSet<string> previewTorchStateErrors;

  // ---------------------------------------------------------------- clock

  // Called from OnInspectorUpdate (10 Hz). Advances whole DOS ticks
  // (PreviewDosClockTickSeconds), runs due spell timers and the torch burn,
  // then updates the automatic light stage.
  private void AdvancePreviewGameClock()
  {
    if (Application.isPlaying) return;
    double now = EditorApplication.timeSinceStartup;
    if (previewGameClockLastTime < 0) previewGameClockLastTime = now;
    int ticks = (int)((now - previewGameClockLastTime) / PreviewDosClockTickSeconds);
    if (ticks > 0)
    {
      previewGameClockLastTime += ticks * PreviewDosClockTickSeconds;
      for (int i = 0; i < ticks; i++)
      {
        previewGameTick++;
        RunDuePreviewSpellTimers();
        if (previewGameTick % DosTorchBurnIntervalTicks == 0)
          BurnPartyTorches();
      }
    }
    UpdateAutomaticLightStage();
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
        case PreviewSpellTimerKind.PartyShield: previewPartyShield -= timer.value; break;
        case PreviewSpellTimerKind.FireShield: previewFireShield -= timer.value; break;
      }
    }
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

  // CSBwin SelectPaletteForLightLevel: 0 = brightest, 5 = darkest.
  private int ComputeDosLightPalette()
  {
    int multiplier = GetDosLevelExperienceMultiplier(previewDungeonLevel);
    if (multiplier < 0) return -1;
    if (multiplier == 0) return 0;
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
    totalLight += previewMagicBrightness;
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

  // The "Auto" light setting lets the DOS model choose L1-L6 (palette + 1);
  // clicking L1-L6 is a manual override.
  private void UpdateAutomaticLightStage()
  {
    if (!previewDosLightAuto) return;
    int palette = ComputeDosLightPalette();
    if (palette < 0) return;
    int stage = palette + 1;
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
      level > 0 ? 250L << (System.Math.Min(level, 15) - 1) : 0;

  private static string ChampionSkillExperienceKey(string name, int skill) =>
      "ViewportLayoutEditor.SkillExperience." + skill + "." + NormalizeChampionAssetKey(name);

  // CSBwin DetermineMastery (without temporary adjustments and item bonuses,
  // which are not modelled yet). Base skill: class experience. Subskill:
  // (subskill + class experience) / 2. Then 1 + one level per doubling from 500.
  private static int GetDosSkillMastery(HeroDefinition hero, int skill)
  {
    int classIndex = GetSkillClassIndex(skill);
    int[] levels = GetHiddenSkillLevels(hero, classIndex);
    long classExperience = GetChampionEarnedClassExperience(hero.Name, SkillClassNames[classIndex]);
    if (levels != null)
      foreach (int level in levels) classExperience += HiddenLevelExperience(level);
    long experience = classExperience;
    if (skill > 3)
    {
      int sub = (skill - 4) % 4;
      long subExperience = EditorPrefs.GetInt(ChampionSkillExperienceKey(hero.Name, skill), 0)
          + (levels != null && sub < levels.Length ? HiddenLevelExperience(levels[sub]) : 0);
      experience = (subExperience + classExperience) >> 1;
    }
    int mastery = 1;
    for (; experience >= 500; mastery++) experience >>= 1;
    return mastery;
  }

  // DOS AdjustSkills without modifiers: the skill and its class both gain.
  private void AwardChampionSkillExperience(int partySlot, int skill, int amount)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(partySlot);
    if (hero == null || amount <= 0) return;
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

  // DOS spell table (Research_Results/12_DOS_Spell_Table.md): difficulty, skill,
  // subtype (bits 4-9) and recovery ticks for the spells implemented so far.
  private static readonly Dictionary<SpellEffect, (int difficulty, int skill, int recovery)> DosSpellTable =
      new Dictionary<SpellEffect, (int, int, int)>
  {
    { SpellEffect.Light, (4, 17, 22) },
    { SpellEffect.MagicTorch, (1, 16, 15) },
    { SpellEffect.Darkness, (1, 15, 12) },
    { SpellEffect.ShieldParty, (2, 15, 30) },
    { SpellEffect.FireShield, (4, 15, 28) },
  };

  // CSBwin CastSpell: success check, effect, experience, recovery.
  // Returns false when the spell has no DOS implementation yet.
  private bool CastDosSpell(HeroDefinition caster, SpellRecipe recipe, int power)
  {
    if (!DosSpellTable.TryGetValue(recipe.EffectId, out var spell)) return false;
    int slot = recruitedChampionNames?.IndexOf(caster.Name) ?? -1;
    int required = spell.difficulty + power;
    int experience = Random.Range(0, 8) + 16 * required
        + 8 * (power - 1) * spell.difficulty + required * required;
    int mastery = GetDosSkillMastery(caster, spell.skill);
    // "Test Spell" mode: no success check, the spell always works.
    if (mastery < required && !EditorPrefs.GetBool(PrefsTestSpellModeKey, false))
    {
      int wisdomLimit = Mathf.Min(caster.Attributes.Wisdom + 15, 115);
      for (int missing = required - mastery; missing-- > 0;)
      {
        if (Random.Range(0, 128) > wisdomLimit)
        {
          AwardChampionSkillExperience(slot, spell.skill, experience >> (required - mastery));
          ShowDosMessageAreaLine(GetPreviewChampionDisplayName(caster.Name).ToUpperInvariant()
              + " NEEDS MORE PRACTICE WITH THIS " + SkillClassNames[GetSkillClassIndex(spell.skill)]
              + " SPELL.", DungeonViewportLightPalettes[0][4]);
          return true;
        }
      }
    }

    int strength = 4 * (power + 1);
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
      case SpellEffect.ShieldParty:
      {
        int value = previewPartyShield > 50 ? strength >> 2 : strength;
        previewPartyShield += value;
        AddPreviewSpellTimer(PreviewSpellTimerKind.PartyShield, value, strength * strength);
        ShowInfo("PARTY SHIELD +" + value + " = " + previewPartyShield
            + " for " + strength * strength + " ticks (no frame art yet)");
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
            + " for " + shieldStrength + " ticks (no frame art yet)");
        break;
      }
    }
    UpdateAutomaticLightStage();
    AwardChampionSkillExperience(slot, spell.skill, experience);
    StartPreviewActionCooldown(caster.Name, spell.recovery);
    return true;
  }
}
