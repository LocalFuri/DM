using System;
using System.Collections.Generic;

namespace DM.Magic
{
  // These values are the indices of the 6 x 4 rune atlas.
  public enum SpellRune
  {
    Lo, Um, On, Ee, Pal, Mon,
    Ya, Vi, Oh, Ful, Des, Zo,
    Ven, Ew, Kath, Ir, Bro, Gor,
    Ku, Ros, Dain, Neta, Ra, Sar
  }

  public enum SpellClass { Priest, Wizard }

  public enum SpellEffect
  {
    HealthPotion, StaminaPotion, CurePoisonPotion, ShieldPotion, ShieldParty,
    StrengthPotion, DexterityPotion, WisdomPotion, VitalityPotion, MagicFootprints,
    PoisonCloud, MagicVision, Invisibility, LightningBolt, Light, MagicTorch,
    Fireball, FireShield, PoisonMissile, WeakenNonmaterial, Darkness, OpenDoor,
    PoisonPotion, ManaPotion, Zokathra
  }

  public sealed class SpellRecipe
  {
    public IReadOnlyList<SpellRune> Symbols { get; }
    public SpellClass Class { get; }
    public string Name { get; }
    public SpellEffect EffectId { get; }
    public int Id { get; }

    internal SpellRecipe(SpellClass spellClass, string name, SpellEffect effectId, params SpellRune[] symbols)
    {
      Symbols = Array.AsReadOnly(symbols);
      Class = spellClass;
      Name = name;
      EffectId = effectId;
      for (int i = 0; i < symbols.Length; i++)
        Id |= (96 + (int)symbols[i]) << (16 - i * 8);
    }
  }

  public static class SpellData
  {
    public const int RunesPerGroup = 6;
    public const int MaximumRunes = 4;
    private const int SymbolStart = (int)SpellRune.Ya;

    // Rows follow SpellRune.Ya through SpellRune.Sar. Columns are power levels 1–6.
    private static readonly int[,] SymbolManaCosts =
    {
      { 2, 3,  4,  5,  6,  7 }, // Ya
      { 3, 4,  6,  7,  9, 10 }, // Vi
      { 4, 6,  8, 10, 12, 14 }, // Oh
      { 5, 7, 10, 12, 15, 17 }, // Ful
      { 6, 9, 12, 15, 18, 21 }, // Des
      { 7,10, 14, 17, 21, 24 }, // Zo
      { 4, 6,  8, 10, 12, 14 }, // Ven
      { 5, 7, 10, 12, 15, 17 }, // Ew
      { 6, 9, 12, 15, 18, 21 }, // Kath
      { 7,10, 14, 17, 21, 24 }, // Ir
      { 7,10, 14, 17, 21, 24 }, // Bro
      { 9,13, 18, 22, 27, 31 }, // Gor
      { 2, 3,  4,  5,  6,  7 }, // Ku
      { 2, 3,  4,  5,  6,  7 }, // Ros
      { 3, 4,  6,  7,  9, 10 }, // Dain
      { 4, 6,  8, 10, 12, 14 }, // Neta
      { 6, 9, 12, 15, 18, 21 }, // Ra
      { 7,10, 14, 17, 21, 24 }  // Sar
    };

    // The 25 original symbol sequences. Classes follow their original skill indices.
    public static IReadOnlyList<SpellRecipe> Recipes { get; } = Array.AsReadOnly(new SpellRecipe[]
    {
      new(SpellClass.Priest, "Health Potion", SpellEffect.HealthPotion, SpellRune.Vi),
      new(SpellClass.Priest, "Stamina Potion", SpellEffect.StaminaPotion, SpellRune.Ya),
      new(SpellClass.Priest, "Cure Poison Potion", SpellEffect.CurePoisonPotion, SpellRune.Vi, SpellRune.Bro),
      new(SpellClass.Priest, "Shield Potion", SpellEffect.ShieldPotion, SpellRune.Ya, SpellRune.Bro),
      new(SpellClass.Priest, "Party Shield", SpellEffect.ShieldParty, SpellRune.Ya, SpellRune.Ir),
      new(SpellClass.Priest, "Strength Potion", SpellEffect.StrengthPotion, SpellRune.Ful, SpellRune.Bro, SpellRune.Ku),
      new(SpellClass.Priest, "Dexterity Potion", SpellEffect.DexterityPotion, SpellRune.Oh, SpellRune.Bro, SpellRune.Ros),
      new(SpellClass.Priest, "Wisdom Potion", SpellEffect.WisdomPotion, SpellRune.Ya, SpellRune.Bro, SpellRune.Dain),
      new(SpellClass.Priest, "Vitality Potion", SpellEffect.VitalityPotion, SpellRune.Ya, SpellRune.Bro, SpellRune.Neta),
      new(SpellClass.Priest, "Darkness", SpellEffect.Darkness, SpellRune.Des, SpellRune.Ir, SpellRune.Sar),
      new(SpellClass.Priest, "Mana Potion", SpellEffect.ManaPotion, SpellRune.Zo, SpellRune.Bro, SpellRune.Ra),
      new(SpellClass.Wizard, "Magic Footprints", SpellEffect.MagicFootprints, SpellRune.Ya, SpellRune.Bro, SpellRune.Ros),
      new(SpellClass.Wizard, "Poison Cloud", SpellEffect.PoisonCloud, SpellRune.Oh, SpellRune.Ven),
      new(SpellClass.Wizard, "Magic Vision", SpellEffect.MagicVision, SpellRune.Oh, SpellRune.Ew, SpellRune.Ra),
      new(SpellClass.Wizard, "Invisibility", SpellEffect.Invisibility, SpellRune.Oh, SpellRune.Ew, SpellRune.Sar),
      new(SpellClass.Wizard, "Lightning Bolt", SpellEffect.LightningBolt, SpellRune.Oh, SpellRune.Kath, SpellRune.Ra),
      new(SpellClass.Wizard, "Light", SpellEffect.Light, SpellRune.Oh, SpellRune.Ir, SpellRune.Ra),
      new(SpellClass.Wizard, "Magic Torch", SpellEffect.MagicTorch, SpellRune.Ful),
      new(SpellClass.Wizard, "Fireball", SpellEffect.Fireball, SpellRune.Ful, SpellRune.Ir),
      new(SpellClass.Priest, "Fire Shield", SpellEffect.FireShield, SpellRune.Ful, SpellRune.Bro, SpellRune.Neta), // DOS skill 15 (Research_Results/12_DOS_Spell_Table.md)
      new(SpellClass.Wizard, "Poison Missile", SpellEffect.PoisonMissile, SpellRune.Des, SpellRune.Ven),
      new(SpellClass.Wizard, "Weaken Nonmaterial Beings", SpellEffect.WeakenNonmaterial, SpellRune.Des, SpellRune.Ew),
      new(SpellClass.Wizard, "Open Door", SpellEffect.OpenDoor, SpellRune.Zo),
      new(SpellClass.Wizard, "Poison Potion", SpellEffect.PoisonPotion, SpellRune.Zo, SpellRune.Ven),
      new(SpellClass.Wizard, "Zokathra", SpellEffect.Zokathra, SpellRune.Zo, SpellRune.Kath, SpellRune.Ra)
    });

    private static readonly Dictionary<int, SpellRecipe> RecipesById = BuildRecipeIndex();
    private static readonly string[] RuneNames = Enum.GetNames(typeof(SpellRune));

    private static Dictionary<int, SpellRecipe> BuildRecipeIndex()
    {
      var index = new Dictionary<int, SpellRecipe>(Recipes.Count);
      foreach (SpellRecipe recipe in Recipes)
        index.Add(recipe.Id, recipe);
      return index;
    }

    public static bool TryGetRuneIndex(string name, int group, out int index)
    {
      index = -1;
      if (group < 0 || group >= MaximumRunes) return false;
      int first = group * RunesPerGroup;
      for (int i = first; i < first + RunesPerGroup; i++)
      {
        if (string.Equals(name, RuneNames[i], StringComparison.OrdinalIgnoreCase))
        {
          index = i;
          return true;
        }
      }
      return false;
    }

    public static int GetRuneManaCost(int rune, int powerIndex)
    {
      if (rune < 0 || rune >= MaximumRunes * RunesPerGroup
          || powerIndex < 0 || powerIndex >= RunesPerGroup)
        return 0;
      return rune < RunesPerGroup ? rune + 1 : SymbolManaCosts[rune - SymbolStart, powerIndex];
    }

    public static bool TryGetSpell(IReadOnlyList<int> runes, out SpellRecipe recipe, out int manaCost)
    {
      recipe = null;
      manaCost = 0;
      if (runes == null || runes.Count < 2 || runes.Count > MaximumRunes
          || runes[0] < 0 || runes[0] >= RunesPerGroup)
        return false;

      int powerIndex = runes[0];
      int total = GetRuneManaCost(powerIndex, powerIndex);
      int id = 0;
      for (int i = 1; i < runes.Count; i++)
      {
        int rune = runes[i];
        if (rune < i * RunesPerGroup || rune >= (i + 1) * RunesPerGroup)
          return false;
        id |= (96 + rune) << ((MaximumRunes - 1 - i) * 8);
        total += GetRuneManaCost(rune, powerIndex);
      }

      if (!RecipesById.TryGetValue(id, out recipe))
        return false;
      manaCost = total;
      return true;
    }
  }
}
